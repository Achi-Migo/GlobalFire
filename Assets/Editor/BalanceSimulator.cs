using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Runtime;

namespace GlobalFire.EditorTools
{
    [Serializable]
    public sealed class BalanceConfig
    {
        public string[] FactionIds;
        public int SeedsPerMatchup = 2;
        public ulong BaseSeed = 1000;
        public int MaxTicks = 1200;
        public int SampleIntervalTicks = 100;
        public bool UseNavigation;
        public int AiDifficulty = 1;
    }

    [Serializable]
    public sealed class MatchupCell
    {
        public string factionA;
        public string factionB;
        public int matches;
        public int winsA;
        public int winsB;
        public int draws;
        public float winRateA;
        public float avgDurationSec;
    }

    [Serializable]
    public sealed class FactionSummary
    {
        public string factionId;
        public int matchesPlayed;
        public int wins;
        public int losses;
        public int draws;
        public float winRate;
        public float avgDurationSec;
        public float avgFinalResources;
    }

    [Serializable]
    public sealed class FactionResourceCurve
    {
        public string factionId;
        public List<int> sampleTicks = new();
        public List<float> avgResources = new();
    }

    [Serializable]
    public sealed class BalanceReport
    {
        public string generatedUtc;
        public List<string> factionIds = new();
        public int seedsPerMatchup;
        public int maxTicks;
        public int totalMatches;
        public float averageDurationSec;
        public float drawRate;
        public List<FactionSummary> factionStats = new();
        public List<MatchupCell> winRateMatrix = new();
        public List<FactionResourceCurve> resourceCurves = new();

        public float GetWinRate(string factionA, string factionB)
        {
            for (int i = 0; i < winRateMatrix.Count; i++)
            {
                var cell = winRateMatrix[i];
                if (cell.factionA == factionA && cell.factionB == factionB)
                    return cell.winRateA;
            }
            return 0f;
        }
    }

    /// <summary>
    /// 8×8 阵营无头自对弈平衡模拟工具（Editor 批跑入口 + 纯静态可测入口）。
    /// 输出胜率矩阵、资源曲线与平均对局时长 JSON 报告。
    /// </summary>
    public static class BalanceSimulator
    {
        public const string DefaultReportPath = "Reports/balance_report.json";

        [MenuItem("GlobalFire/运行 8x8 阵营平衡自对弈模拟")]
        public static void RunMenu()
        {
            var data = DataManager.Boot(Path.Combine(Directory.GetCurrentDirectory(), "Assets/Data"), useResources: false);
            var report = RunAndSave(data, DefaultReportPath, new BalanceConfig { SeedsPerMatchup = 2, MaxTicks = 1200 });
            Debug.Log($"BalanceSimulator 完成: {report.totalMatches} 场, 平均时长 {report.averageDurationSec:F1}s, 报告 -> {DefaultReportPath}");
        }

        public static void RunBatch()
        {
            var args = Environment.GetCommandLineArgs();
            int seeds = 2;
            int maxTicks = 1200;
            int aiDiff = 1;
            string outPath = DefaultReportPath;

            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-gfseeds" && int.TryParse(args[i + 1], out var s) && s > 0) seeds = s;
                else if (args[i] == "-gfmaxticks" && int.TryParse(args[i + 1], out var m) && m > 0) maxTicks = m;
                else if (args[i] == "-gfai" && int.TryParse(args[i + 1], out var a)) aiDiff = Mathf.Clamp(a, 0, 2);
                else if (args[i] == "-gfout" && !string.IsNullOrWhiteSpace(args[i + 1])) outPath = args[i + 1];
            }

            var data = DataManager.Boot(Path.Combine(Directory.GetCurrentDirectory(), "Assets/Data"), useResources: false);
            var report = RunAndSave(data, outPath, new BalanceConfig { SeedsPerMatchup = seeds, MaxTicks = maxTicks, AiDifficulty = aiDiff });
            Debug.Log($"BALANCE_REPORT total={report.totalMatches} avgDuration={report.averageDurationSec:F2}s path={outPath}");

            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }

        public static BalanceReport RunAndSave(DataManager data, string outputJsonPath, BalanceConfig config = null)
        {
            var report = RunMatrix(data, config);
            string json = ToJson(report);
            string dir = Path.GetDirectoryName(outputJsonPath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(outputJsonPath, json + "\n");
            return report;
        }

        public static string ToJson(BalanceReport report) =>
            report == null ? "{}" : JsonUtility.ToJson(report, prettyPrint: true);

        public static BalanceReport RunMatrix(DataManager data, BalanceConfig config = null)
        {
            if (data == null || !data.IsLoaded)
                throw new InvalidOperationException("BalanceSimulator 需要已加载有效的 DataManager");

            config ??= new BalanceConfig();
            int seedsPerMatchup = Math.Max(1, config.SeedsPerMatchup);
            int maxTicks = Math.Max(10, config.MaxTicks);
            int sampleInterval = Math.Max(10, config.SampleIntervalTicks);

            string[] factions = ResolveFactions(data, config.FactionIds);
            int n = factions.Length;
            var sharedNav = config.UseNavigation ? MapBuilder.BuildNav() : null;

            var report = new BalanceReport
            {
                generatedUtc = DateTime.UtcNow.ToString("O"),
                seedsPerMatchup = seedsPerMatchup,
                maxTicks = maxTicks
            };
            report.factionIds.AddRange(factions);

            var factionSummaries = new Dictionary<string, FactionSummary>(n);
            var factionTotalDuration = new Dictionary<string, double>(n);
            var factionTotalRes = new Dictionary<string, double>(n);
            var resourceBuckets = new Dictionary<string, Dictionary<int, (double sum, int count)>>(n);

            for (int i = 0; i < n; i++)
            {
                string fid = factions[i];
                factionSummaries[fid] = new FactionSummary { factionId = fid };
                factionTotalDuration[fid] = 0.0;
                factionTotalRes[fid] = 0.0;
                resourceBuckets[fid] = new Dictionary<int, (double, int)>();
            }

            double totalDuration = 0.0;
            int totalDraws = 0;
            ulong seedCursor = config.BaseSeed == 0 ? 1UL : config.BaseSeed;

            for (int a = 0; a < n; a++)
            {
                for (int b = 0; b < n; b++)
                {
                    string fa = factions[a];
                    string fb = factions[b];
                    var cell = new MatchupCell { factionA = fa, factionB = fb, matches = seedsPerMatchup };
                    double cellDuration = 0.0;

                    for (int s = 0; s < seedsPerMatchup; s++)
                    {
                        var result = SimulateMatch(
                            data, fa, fb, seedCursor++, maxTicks, sampleInterval, config.AiDifficulty, sharedNav,
                            resourceBuckets[fa], resourceBuckets[fb]);

                        report.totalMatches++;
                        totalDuration += result.DurationSec;
                        cellDuration += result.DurationSec;

                        var sumA = factionSummaries[fa];
                        var sumB = factionSummaries[fb];
                        sumA.matchesPlayed++;
                        sumB.matchesPlayed++;
                        factionTotalDuration[fa] += result.DurationSec;
                        factionTotalDuration[fb] += result.DurationSec;
                        factionTotalRes[fa] += result.FinalResourcesA;
                        factionTotalRes[fb] += result.FinalResourcesB;

                        if (result.WinnerId == 0)
                        {
                            cell.winsA++;
                            sumA.wins++;
                            sumB.losses++;
                        }
                        else if (result.WinnerId == 1)
                        {
                            cell.winsB++;
                            sumB.wins++;
                            sumA.losses++;
                        }
                        else
                        {
                            cell.draws++;
                            sumA.draws++;
                            sumB.draws++;
                            totalDraws++;
                        }
                    }

                    cell.winRateA = cell.matches > 0 ? (float)cell.winsA / cell.matches : 0f;
                    cell.avgDurationSec = cell.matches > 0 ? (float)(cellDuration / cell.matches) : 0f;
                    report.winRateMatrix.Add(cell);
                }
            }

            report.averageDurationSec = report.totalMatches > 0 ? (float)(totalDuration / report.totalMatches) : 0f;
            report.drawRate = report.totalMatches > 0 ? (float)totalDraws / report.totalMatches : 0f;

            for (int i = 0; i < n; i++)
            {
                string fid = factions[i];
                var fs = factionSummaries[fid];
                if (fs.matchesPlayed > 0)
                {
                    fs.winRate = (float)fs.wins / fs.matchesPlayed;
                    fs.avgDurationSec = (float)(factionTotalDuration[fid] / fs.matchesPlayed);
                    fs.avgFinalResources = (float)(factionTotalRes[fid] / fs.matchesPlayed);
                }
                report.factionStats.Add(fs);

                var curve = new FactionResourceCurve { factionId = fid };
                var ticks = new List<int>(resourceBuckets[fid].Keys);
                ticks.Sort();
                for (int t = 0; t < ticks.Count; t++)
                {
                    int tick = ticks[t];
                    var (sum, count) = resourceBuckets[fid][tick];
                    curve.sampleTicks.Add(tick);
                    curve.avgResources.Add(count > 0 ? (float)(sum / count) : 0f);
                }
                report.resourceCurves.Add(curve);
            }

            return report;
        }

        static string[] ResolveFactions(DataManager data, string[] requested)
        {
            if (requested != null && requested.Length > 0)
                return requested;
            var list = new List<string>(data.Factions.Keys);
            list.Sort(StringComparer.Ordinal);
            return list.ToArray();
        }

        struct MatchOutcome
        {
            public int WinnerId;
            public float DurationSec;
            public int FinalResourcesA;
            public int FinalResourcesB;
        }

        static MatchOutcome SimulateMatch(
            DataManager data,
            string factionA,
            string factionB,
            ulong seed,
            int maxTicks,
            int sampleInterval,
            int aiDifficulty,
            Nav.NavigationGrid sharedNav,
            Dictionary<int, (double sum, int count)> curveA,
            Dictionary<int, (double sum, int count)> curveB)
        {
            var world = new GameWorld(data, seed);
            world.AddPlayer(0, factionA, "SimA", isAi: true);
            world.AddPlayer(1, factionB, "SimB", isAi: true);
            world.MatchTimeLimit = maxTicks * world.Clock.FixedStep;

            MapBuilder.Build(world);
            if (sharedNav != null) world.EnableNavigation(sharedNav);

            world.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0), world.FindPlayer(0).HpBonus);
            world.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1), world.FindPlayer(1).HpBonus);

            for (int p = 0; p < 2; p++)
            {
                var spawn = MapBuilder.PlayerSpawn(p);
                world.RegisterRefinery(p, spawn);
                float hpBonus = world.FindPlayer(p).HpBonus;
                world.Combat.Spawn("miner", p, spawn + new Vector2(-12f, 0f), hpBonus);
                for (int i = 0; i < 4; i++)
                {
                    string unitId = i % 3 == 0 ? "tank" : (i == 3 ? "sniper" : "rifle");
                    float dir = p == 0 ? 1f : -1f;
                    var offset = new Vector2((i - 1.5f) * 24f * dir, 40f * dir);
                    world.Combat.Spawn(unitId, p, spawn + offset, hpBonus);
                }
            }

            var ai = new SkirmishAiDirector { DifficultyLevel = aiDifficulty };
            var exec = new CommandExecutor(world);
            var cmdBuffer = new List<PlayerCommand>(8);

            RecordSample(curveA, 0, world.Economy.Resources[0]);
            RecordSample(curveB, 0, world.Economy.Resources[1]);

            for (int tick = 1; tick <= maxTicks && !world.IsOver; tick++)
            {
                if (tick % 20 == 1)
                {
                    cmdBuffer.Clear();
                    ai.CollectCommands(world, true, true, cmdBuffer);
                    for (int c = 0; c < cmdBuffer.Count; c++)
                        exec.Execute(cmdBuffer[c]);
                }

                if (tick % 50 == 1)
                {
                    TryAiTrainAndSkill(world, exec, 0, tick);
                    TryAiTrainAndSkill(world, exec, 1, tick);
                }

                world.Step();

                if (tick % sampleInterval == 0 || world.IsOver)
                {
                    RecordSample(curveA, tick, world.Economy.Resources[0]);
                    RecordSample(curveB, tick, world.Economy.Resources[1]);
                }
            }

            int winner = world.WinnerId;
            if (!world.IsOver)
            {
                float s0 = world.Economy.Score.TryGetValue(0, out var sc0) ? sc0 : 0f;
                float s1 = world.Economy.Score.TryGetValue(1, out var sc1) ? sc1 : 0f;
                if (Mathf.Abs(s0 - s1) > 0.01f)
                    winner = s0 > s1 ? 0 : 1;
                else
                {
                    int c0 = world.Combat.CountAlive(0, includeBuildings: true);
                    int c1 = world.Combat.CountAlive(1, includeBuildings: true);
                    winner = c0 == c1 ? -1 : (c0 > c1 ? 0 : 1);
                }
            }

            return new MatchOutcome
            {
                WinnerId = winner,
                DurationSec = world.Time,
                FinalResourcesA = world.Economy.Resources[0],
                FinalResourcesB = world.Economy.Resources[1]
            };
        }

        static void TryAiTrainAndSkill(GameWorld world, CommandExecutor exec, int playerId, int tick)
        {
            var spawn = MapBuilder.PlayerSpawn(playerId);
            string unitDef = (tick / 50) % 3 == 0 ? "tank" : "rifle";
            exec.Execute(new PlayerCommand
            {
                Kind = CommandKind.Train,
                PlayerId = playerId,
                Tick = world.Tick,
                StrA = unitDef,
                X = spawn.x,
                Y = spawn.y
            });
            world.TriggerActiveSkill(playerId, Vector2.zero);
        }

        static void RecordSample(Dictionary<int, (double sum, int count)> buckets, int tick, int resources)
        {
            if (buckets.TryGetValue(tick, out var cur))
                buckets[tick] = (cur.sum + resources, cur.count + 1);
            else
                buckets[tick] = (resources, 1);
        }
    }
}
