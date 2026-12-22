using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.EditorTools;
using GlobalFire.Intel;
using GlobalFire.Nav;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Runtime;
using GlobalFire.UI;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    public class Phase1ContractsAndBalanceTests : GameTestBase
    {
        [TearDown]
        public void CleanupStaticContracts()
        {
            BattleView.Reset();
            Loc.ResetForTest();
            DataManager.Boot(TestPaths.DataDir, useResources: false);
        }

        // ==================== 1. 表现层战争迷雾裁剪 ====================

        [Test]
        public void 战争迷雾裁剪_未探测敌军隐身_进入视野或有效情报现身_过期隐藏()
        {
            var w = NewWorld(401, (0, "china"), (1, "italy"));
            var scout = w.Combat.Spawn("rifle", 0, new Vector2(0f, 0f));      // view = 16
            var building = w.Combat.Spawn("bunker", 0, new Vector2(-200f, 0f)); // view = 20
            var farEnemy = w.Combat.Spawn("tank", 1, new Vector2(120f, 0f));
            var nearBunkerEnemy = w.Combat.Spawn("rifle", 1, new Vector2(-185f, 0f)); // dist 15 <= 20

            var frame = new PresentationFrame();
            frame.Capture(w, 0);

            Assert.IsTrue(ContainsUnit(frame, scout.Id), "己方单位应始终可见");
            Assert.IsTrue(ContainsUnit(frame, building.Id), "己方建筑应始终可见");
            Assert.IsTrue(ContainsUnit(frame, nearBunkerEnemy.Id), "进入己方建筑视野内的敌军应现身");
            Assert.IsFalse(ContainsUnit(frame, farEnemy.Id), "视野外且未探测敌军必须被战争迷雾裁剪");

            // 关闭战争迷雾（旁观/回放/调试）应可见全部存活单位
            frame.Capture(w, 0, fogOfWar: false);
            Assert.IsTrue(ContainsUnit(frame, farEnemy.Id), "fogOfWar=false 时应返回全量敌军");

            // 敌军进入己方单位 view 视野内现身
            farEnemy.Position = new Vector2(14f, 0f);
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsTrue(ContainsUnit(frame, farEnemy.Id), "进入己方单位视野后敌军应现身");

            // 再次离开视野后隐身
            farEnemy.Position = new Vector2(300f, 300f);
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsFalse(ContainsUnit(frame, farEnemy.Id), "离开己方视野后敌军应重新隐藏");

            // 购买有效真实高阶情报（god_view，若随机判假则换用确定性注入包验证真/假/过期语义）
            w.Intel.Issued.Clear();
            var realPkg = BuildIntelPkg(0, "god_view", isFake: false, expiresAt: w.Time + 5f,
                (farEnemy.Id, farEnemy.Position, farEnemy.DefId, true));
            w.Intel.Issued.Add(realPkg);

            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsTrue(ContainsUnit(frame, farEnemy.Id), "有效真实情报期间敌军应进入 Frame.Units");

            // 假情报不得把真实敌军位置泄入 Frame.Units
            w.Intel.Issued.Clear();
            var fakePkg = BuildIntelPkg(0, "heat_scan", isFake: true, expiresAt: w.Time + 5f,
                (farEnemy.Id, new Vector2(-10f, -10f), "rifle", false));
            w.Intel.Issued.Add(fakePkg);

            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsFalse(ContainsUnit(frame, farEnemy.Id), "假情报不得泄漏真实敌军进 Frame.Units");

            // 签名篡改的情报也不得放行
            w.Intel.Issued.Clear();
            realPkg.PayloadHash ^= 0x1234UL;
            w.Intel.Issued.Add(realPkg);
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsFalse(ContainsUnit(frame, farEnemy.Id), "签名非法的情报不得揭露敌军");

            // 情报过期后隐藏
            w.Intel.Issued.Clear();
            var expiredPkg = BuildIntelPkg(0, "god_view", isFake: false, expiresAt: w.Time - 0.1f,
                (farEnemy.Id, farEnemy.Position, farEnemy.DefId, true));
            w.Intel.Issued.Add(expiredPkg);
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsFalse(ContainsUnit(frame, farEnemy.Id), "过期情报应恢复隐藏");
        }

        static IntelSystem.IntelPackage BuildIntelPkg(
            int ownerId, string cardId, bool isFake, float expiresAt,
            params (int id, Vector2 pos, string defId, bool isReal)[] contacts)
        {
            var pkg = new IntelSystem.IntelPackage
            {
                OwnerId = ownerId,
                CardId = cardId,
                Tier = 2,
                IsFake = isFake,
                ExpiresAt = expiresAt
            };
            foreach (var c in contacts)
            {
                pkg.Contacts.Add(new IntelSystem.IntelContact
                {
                    UnitId = c.id,
                    ReportedPosition = c.pos,
                    ReportedDefId = c.defId,
                    IsReal = c.isReal
                });
            }
            pkg.PayloadHash = IntelSystem.Hash(pkg);
            return pkg;
        }

        // ==================== 2. 朝向/炮塔角与动态玩家计分 ====================

        [Test]
        public void UnitView朝向与炮塔角独立计算且多玩家动态计分不越界()
        {
            var w = new GameWorld(Data, 402);
            w.AddPlayer(0, "china", "P0");
            w.AddPlayer(2, "france", "P2");
            w.AddPlayer(5, "germany", "P5");
            w.Economy.Score[0] = 120f;
            w.Economy.Score[2] = 450f;
            w.Economy.Score[5] = 880f;

            var tank = w.Combat.Spawn("tank", 0, Vector2.zero);
            tank.Velocity = new Vector2(0f, 5f); // 向北 0°
            var enemy = w.Combat.Spawn("tank", 5, new Vector2(10f, 0f)); // 位于正东 90°
            tank.TargetUnitId = enemy.Id;

            var idleRifle = w.Combat.Spawn("rifle", 2, new Vector2(5f, 0f));
            idleRifle.HasMoveOrder = true;
            idleRifle.MoveTarget = new Vector2(-10f, 0f); // 朝西 270°

            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);

            Assert.AreEqual(120f, frame.Score, 0.01f);
            Assert.AreEqual(880f, frame.EnemyScore, 0.01f, "EnemyScore 应取所有对手最高分");
            Assert.AreEqual(3, frame.PlayerScores.Count);
            Assert.AreEqual(450f, frame.GetPlayerScore(2), 0.01f);
            Assert.AreEqual(880f, frame.GetPlayerScore(5), 0.01f);
            Assert.AreEqual(0f, frame.GetPlayerScore(99), 0.01f);

            var tankView = FindUnitView(frame, tank.Id);
            Assert.AreEqual(0f, tankView.FacingAngle, 0.1f, "向北移动车体朝向应为 0 度");
            Assert.AreEqual(90f, tankView.TurretAngle, 0.1f, "瞄准正东目标炮塔角应为 90 度");

            var rifleView = FindUnitView(frame, idleRifle.Id);
            Assert.AreEqual(270f, rifleView.FacingAngle, 0.1f, "朝西移动指令应产生 270 度朝向");

            // 单人测试世界（无对手）不应因 Score[1 - player] 抛 KeyNotFoundException
            var solo = new GameWorld(Data, 403);
            solo.AddPlayer(3, "uk", "Solo");
            solo.Economy.Score[3] = 77f;
            frame.Capture(solo, 3);
            Assert.AreEqual(77f, frame.Score, 0.01f);
            Assert.AreEqual(0f, frame.EnemyScore, 0.01f);
        }

        // ==================== 3. PlacementRules 与逻辑层一致校验 ====================

        [Test]
        public void PlacementRules与GameWorld建造判定完全一致()
        {
            var w = NewWorld(404, (0, "china"), (1, "italy"));
            MapBuilder.BuildWithNav(w, out var nav);
            var hq = w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));

            var frame = new PresentationFrame();
            frame.Capture(w, 0);

            var validPos = new Vector2(-200f, -680f);
            Assert.IsTrue(PlacementRules.CanBuildAt(frame, validPos, nav, "bunker", Data));
            Assert.IsTrue(BattleView.CanPlaceBuilding(frame, validPos));
            Assert.IsTrue(PlacementRules.CanBuildAt(w, 0, "bunker", validPos));
            Assert.IsTrue(w.CanBuildAt(0, "bunker", validPos));

            // 1. 静态障碍区（(-260, 260) 山脉中心）
            var obstaclePos = new Vector2(-260f, 260f);
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, obstaclePos, nav));
            Assert.IsFalse(BattleView.CanPlaceBuilding(frame, obstaclePos));
            Assert.IsFalse(w.CanBuildAt(0, "bunker", obstaclePos));

            // 2. 导航网格额外阻挡格（即使静态矩形未覆盖也必须一致拒绝）
            var customBlockedPos = new Vector2(-200f, -520f);
            var (cx, cy) = nav.WorldToCell(customBlockedPos);
            nav.SetBlocked(cx, cy, true);
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, customBlockedPos, nav));
            Assert.IsFalse(w.CanBuildAt(0, "bunker", customBlockedPos));

            // 3. 靠近据点（<24m）
            var nearPoint = w.Economy.Points[0].Position + new Vector2(10f, 0f);
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, nearPoint, nav));
            Assert.IsFalse(w.CanBuildAt(0, "bunker", nearPoint));

            // 4. 靠近已有建筑（<28m）
            var nearHq = hq.Position + new Vector2(15f, 0f);
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, nearHq, nav));
            Assert.IsFalse(w.CanBuildAt(0, "bunker", nearHq));

            // 5. NaN / Infinity / 越界 / 非建筑类型
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, new Vector2(float.NaN, 0f), nav));
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, new Vector2(MapBuilder.Half, 0f), nav));
            Assert.IsFalse(PlacementRules.CanBuildAt(frame, validPos, nav, "rifle", Data));
            Assert.IsFalse(PlacementRules.CanBuildAt(null, validPos, nav));
        }

        // ==================== 4. HudUiState 与 BattleView 转发兼容 ====================

        [Test]
        public void HudUiState分离且BattleView保留全部兼容转发()
        {
            BattleView.Reset();
            var frame = new PresentationFrame { Tick = 42, PlayerId = 0 };
            BattleView.Frame = frame;
            BattleView.ShowLobby = true;
            BattleView.SelectedId = 7;
            BattleView.SelectedIds.Add(7);
            BattleView.PendingCardId = "tea_time";
            BattleView.PendingBuildId = "bunker";
            BattleView.PendingAttackMove = true;
            BattleView.CanControlMatch = true;
            BattleView.IsPaused = true;
            BattleView.SimSpeed = 2f;
            BattleView.AiAssist = false;
            BattleView.SoundEnabled = true;
            BattleView.LobbySessionName = "Room42";
            BattleView.LobbyFactionId = "france";
            BattleView.LobbyHuman10Hz = false;
            BattleView.LobbyStatusText = "Connected";
            BattleView.ActiveMapId = "iron_storm_basin";
            BattleView.ActiveWeatherId = "storm_thunder";

            Assert.AreSame(frame, BattleView.State.Frame);
            Assert.IsTrue(BattleView.State.ShowLobby);
            Assert.AreEqual(7, BattleView.State.SelectedId);
            Assert.AreEqual("Room42", BattleView.State.LobbySessionName);
            Assert.AreEqual("france", BattleView.State.LobbyFactionId);
            Assert.IsFalse(BattleView.State.LobbyHuman10Hz);
            Assert.AreEqual("storm_thunder", BattleView.State.ActiveWeatherId);

            // PushNotice 忽略空串并限制最多 5 条
            BattleView.PushNotice("");
            for (int i = 1; i <= 7; i++) BattleView.PushNotice($"N{i}");
            Assert.AreEqual(HudUiState.MaxNotices, BattleView.Notices.Count);
            Assert.AreEqual("N3", BattleView.Notices[0]);
            Assert.AreEqual("N7", BattleView.Notices[^1]);

            // 独立 HudUiState 实例互不污染
            var isolated = new HudUiState { ShowLobby = false, SelectedId = 99 };
            Assert.IsTrue(BattleView.ShowLobby);
            Assert.AreEqual(99, isolated.SelectedId);

            BattleView.Reset();
            Assert.IsNull(BattleView.Frame);
            Assert.IsFalse(BattleView.ShowLobby);
            Assert.AreEqual(-1, BattleView.SelectedId);
            Assert.AreEqual(0, BattleView.Notices.Count);
        }

        // ==================== 5. EventBus 跨线程排空 & HudModel ====================

        [Test]
        public void EventBus跨线程入队主线程排空且HudModel零后台线程修改()
        {
            EventBus.Clear();
            var hud = new HudModel { PlayerId = 0 };
            hud.Bind();

            // 验证已彻底移除 SyncFrom(GameWorld)
            Assert.IsNull(typeof(HudModel).GetMethod("SyncFrom"), "HudModel 不应再保留 SyncFrom(GameWorld)");

            // 多线程并发发布事件与 EnqueueMainThread
            const int threads = 4;
            const int perThread = 25;
            var directOrder = new List<int>();
            var tasks = new Task[threads];
            for (int t = 0; t < threads; t++)
            {
                int tid = t;
                tasks[t] = Task.Run(() =>
                {
                    for (int i = 0; i < perThread; i++)
                    {
                        EventBus.Publish(new UnitSpawned { UnitId = tid * 100 + i, OwnerId = 0, DefId = "rifle" });
                        EventBus.EnqueueMainThread(tid * 100 + i, val => directOrder.Add(val));
                    }
                });
            }
            Task.WaitAll(tasks);

            // 排空前：后台线程严禁直接改动 HudModel 集合或数值
            Assert.AreEqual(0, hud.AliveUnits, "逻辑线程发布事件后排空前，HudModel 不得被跨线程修改");
            Assert.AreEqual(0, hud.Feed.Count, "逻辑线程发布事件后排空前，Feed 必须保持为空");
            Assert.AreEqual(0, directOrder.Count);
            Assert.AreEqual(threads * perThread * 2, EventBus.MainThreadQueueCount);

            // 分批排空与全量排空
            int firstBatch = EventBus.DrainMainThread(10);
            Assert.AreEqual(10, firstBatch);
            int remaining = hud.DrainEvents();
            Assert.AreEqual(threads * perThread * 2 - 10, remaining);
            Assert.AreEqual(0, EventBus.MainThreadQueueCount);

            Assert.AreEqual(threads * perThread, hud.AliveUnits);
            Assert.AreEqual(threads * perThread, directOrder.Count);

            // 异常隔离：单条主线程回调抛异常不阻断后续回调
            LogAssert.Expect(LogType.Warning, new Regex("EventBus 主线程回调异常"));
            int afterFault = 0;
            EventBus.EnqueueMainThread(() => throw new InvalidOperationException("ui fault"));
            EventBus.EnqueueMainThread(() => afterFault++);
            Assert.AreEqual(2, EventBus.DrainMainThread());
            Assert.AreEqual(1, afterFault);

            hud.Unbind();
            EventBus.Clear();
        }

        // ==================== 6. TelemetryService 匿名本地遥测 ====================

        [Test]
        public void TelemetryService局末匿名本地Json落盘与读取()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"gf_telemetry_{Guid.NewGuid():N}");
            try
            {
                var w = NewWorld(405, (0, "france"), (1, "japan"));
                w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
                w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
                Advance(w, 20);
                w.End(0, "beacon_score");

                string path1 = TelemetryService.RecordFromWorld(
                    w, localPlayerId: 0, mapId: "mediterranean_sun", weatherId: "sunny_coast",
                    disconnected: false, outputDir: tempDir, version: "1.2.3-p1");
                string path2 = TelemetryService.RecordMatchEnd(
                    "iron_storm_basin", "storm_thunder", "italy", "uk",
                    145.5f, 1455, localPlayerId: 0, winnerId: 1, endReason: "hq_destroyed",
                    disconnected: true, outputDir: tempDir, version: "1.2.3-p1");

                Assert.IsTrue(File.Exists(path1));
                Assert.IsTrue(File.Exists(path2));

                string raw1 = File.ReadAllText(path1);
                Assert.That(raw1, Does.Contain("\"version\": \"1.2.3-p1\""));
                Assert.That(raw1, Does.Contain("\"mapId\": \"mediterranean_sun\""));
                Assert.That(raw1, Does.Contain("\"outcome\": \"win\""));
                Assert.That(raw1, Does.Not.Contain("playerName"));

                var loaded = TelemetryService.LoadAll(tempDir);
                Assert.AreEqual(2, loaded.Count);
                Assert.AreEqual("win", loaded[0].outcome);
                Assert.IsFalse(loaded[0].disconnected);
                Assert.AreEqual("france", loaded[0].localFactionId);
                Assert.AreEqual("japan", loaded[0].opponentFactionId);

                Assert.AreEqual("loss", loaded[1].outcome);
                Assert.IsTrue(loaded[1].disconnected);
                Assert.AreEqual("hq_destroyed", loaded[1].endReason);
                Assert.AreEqual("draw", TelemetryService.ResolveOutcome(0, -1));
            }
            finally
            {
                if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true);
            }
        }

        // ==================== 7. BalanceSimulator 8×8 无头自对弈 ====================

        [Test]
        public void BalanceSimulator跑通8x8阵营矩阵并输出完整Json报告()
        {
            string outPath = Path.Combine(Path.GetTempPath(), $"gf_balance_{Guid.NewGuid():N}.json");
            try
            {
                var config = new BalanceConfig
                {
                    SeedsPerMatchup = 1,
                    BaseSeed = 777,
                    MaxTicks = 180,
                    SampleIntervalTicks = 60,
                    UseNavigation = false
                };

                var report = BalanceSimulator.RunAndSave(Data, outPath, config);
                Assert.AreEqual(8, report.factionIds.Count, "应覆盖全部 8 个阵营");
                Assert.AreEqual(64, report.totalMatches, "8x8 矩阵每组 1 种子应跑满 64 场");
                Assert.AreEqual(64, report.winRateMatrix.Count, "胜率矩阵应有 64 个配对格");
                Assert.AreEqual(8, report.factionStats.Count);
                Assert.AreEqual(8, report.resourceCurves.Count);
                Assert.Greater(report.averageDurationSec, 0f);

                foreach (var curve in report.resourceCurves)
                {
                    Assert.GreaterOrEqual(curve.sampleTicks.Count, 2, $"{curve.factionId} 资源曲线采样点过少");
                    Assert.AreEqual(curve.sampleTicks.Count, curve.avgResources.Count);
                }

                Assert.IsTrue(File.Exists(outPath));
                string json = File.ReadAllText(outPath);
                Assert.That(json, Does.Contain("\"winRateMatrix\""));
                Assert.That(json, Does.Contain("\"resourceCurves\""));
                Assert.That(json, Does.Contain("\"averageDurationSec\""));
            }
            finally
            {
                if (File.Exists(outPath)) File.Delete(outPath);
            }
        }

        // ==================== 8. 低覆盖模块确定性单测补全（Loc / DataManager / GameData / MapWeather / UI / Presentation / Net） ====================

        [Test]
        public void Loc与SimpleJson与GameData边界与格式化全覆盖()
        {
            // Loc 自定义加载与转义/回退/异常容错
            Loc.ResetForTest(lang => lang switch
            {
                "test-ok" => "{\"hello\":\"你好 {0}\",\"esc\":\"a\\nb\\tc\\r\\b\\f\\\"\\\\\\/\\u4e2d\",\"badFmt\":\"{0\"}",
                "test-bad" => "not-json",
                _ => null
            });

            Loc.Init("test-ok", lang => lang switch
            {
                "test-ok" => "{\"hello\":\"你好 {0}\",\"esc\":\"a\\nb\\tc\\r\\b\\f\\\"\\\\\\/\\u4e2d\",\"badFmt\":\"{0\"}",
                "test-bad" => "not-json",
                _ => null
            });

            Assert.IsTrue(Loc.IsInitialized);
            Assert.AreEqual("test-ok", Loc.CurrentLanguage);
            Assert.AreEqual("你好 世界", Loc.Get("hello", "世界"));
            Assert.AreEqual("a\nb\tc\r\b\f\"\\/中", Loc.Get("esc"));
            Assert.AreEqual("{0", Loc.Get("badFmt", 123));
            Assert.AreEqual("missing.key", Loc.Get("missing.key"));
            Assert.AreEqual("", Loc.Get(""));
            Assert.AreEqual("fallback_val", Loc.GetOr("missing.key", "fallback_val"));
            Assert.IsTrue(Loc.HasKey("hello"));
            Assert.IsFalse(Loc.HasKey(""));
            Assert.GreaterOrEqual(Loc.GetKeys().Count, 3);

            Assert.IsFalse(Loc.SetLanguage("test-bad"));
            Assert.IsFalse(Loc.SetLanguage("missing-lang"));

            // 验证真实 zh-CN 与 en-US 本地化表加载
            Loc.ResetForTest();
            Loc.Init("zh-CN");
            Assert.IsTrue(Loc.HasKey("hud.title"));
            Assert.IsTrue(Loc.SetLanguage("en-US"));
            Assert.IsTrue(Loc.HasKey("hud.title"));

            // SimpleJson 嵌套、转义与科学计数法
            var parsed = SimpleJson.ParseObject("{\"a\":{\"x\":1.5e2,\"y\":-3},\"s\":\"hi\\\"there\"}");
            Assert.AreEqual("hi\"there", parsed["s"]);
            var nested = (Dictionary<string, object>)parsed["a"];
            Assert.AreEqual(150.0, (double)nested["x"], 0.001);
            Assert.AreEqual(-3.0, (double)nested["y"], 0.001);

            // GameData 派生属性与回退
            Assert.AreEqual(WeaponType.AP, UnitDef.ParseWeapon("AP"));
            Assert.AreEqual(WeaponType.HE, UnitDef.ParseWeapon("he"));
            Assert.AreEqual(WeaponType.Rifle, UnitDef.ParseWeapon("unknown"));
            Assert.AreEqual(ArmorType.Heavy, UnitDef.ParseArmor("heavy"));
            Assert.AreEqual(ArmorType.Light, UnitDef.ParseArmor("other"));

            var rifle = Data.Unit("rifle");
            Assert.IsFalse(string.IsNullOrEmpty(rifle.DisplayName));
            Assert.IsNotNull(rifle.DisplayDesc);
            Assert.IsTrue(rifle.IsInfantry);

            var china = Data.Faction("china");
            Assert.IsFalse(string.IsNullOrEmpty(china.DisplayName));
            Assert.IsFalse(string.IsNullOrEmpty(china.DisplayPassive));

            var card = Data.Card("tea_time");
            Assert.IsFalse(string.IsNullOrEmpty(card.DisplayName));
            Assert.IsFalse(string.IsNullOrEmpty(card.DisplayEffect));

            var ct = new CounterTable();
            Assert.AreEqual(1f, ct.Multiplier(WeaponType.Rifle, ArmorType.Light));
            ct.fallback = new Dictionary<ArmorType, float> { [ArmorType.Heavy] = 0.5f };
            Assert.AreEqual(0.5f, ct.Multiplier(WeaponType.AP, ArmorType.Heavy));
        }

        [Test]
        public void DataManager校验异常分支与Resources加载覆盖()
        {
            var resDm = DataManager.Boot(null, useResources: true);
            Assert.IsTrue(resDm.IsLoaded);
            Assert.AreSame(resDm, DataManager.LatestValid);
            Assert.Throws<KeyNotFoundException>(() => resDm.Unit("no_such_unit"));
            Assert.Throws<KeyNotFoundException>(() => resDm.Card("no_such_card"));
            Assert.Throws<KeyNotFoundException>(() => resDm.Faction("no_such_faction"));

            // 复制一份临时数据并故意破坏以覆盖 Validate 错误路径
            string tmpDir = Path.Combine(Path.GetTempPath(), $"gf_dm_bad_{Guid.NewGuid():N}");
            try
            {
                Directory.CreateDirectory(tmpDir);
                foreach (var f in Directory.GetFiles(TestPaths.DataDir, "*.json"))
                    File.Copy(f, Path.Combine(tmpDir, Path.GetFileName(f)), true);

                File.WriteAllText(Path.Combine(tmpDir, "units.json"),
                    "[{\"id\":\"\",\"hp\":-1,\"armor\":\"bad\",\"weapon\":\"bad\"},{\"id\":\"rifle\",\"hp\":10,\"armor\":\"light\",\"weapon\":\"rifle\",\"cost\":-1,\"range\":-1,\"damage\":-1,\"speed\":-1,\"view\":-1,\"buildTime\":-1,\"splash\":-1,\"attackInterval\":-1}]");
                File.WriteAllText(Path.Combine(tmpDir, "cards.json"),
                    "[{\"id\":\"c1\",\"type\":\"intel\",\"judge_mode\":\"bad\",\"server_roll\":true,\"cost\":-1,\"castRange\":-1,\"radius\":-1,\"effectDuration\":-1,\"intelTier\":-1,\"intelRadius\":-1,\"intelFakeOffset\":-1},{\"id\":\"c2\",\"type\":\"buff\",\"judge_mode\":\"server_roll\",\"server_roll\":false,\"judgeParam\":2}]");
                File.WriteAllText(Path.Combine(tmpDir, "factions.json"),
                    "[{\"id\":\"f1\",\"signatureUnit\":\"ghost\",\"misfireChance\":1.5,\"misfireStunDuration\":-1,\"lowHpThreshold\":2,\"hitGraceDuration\":-1,\"skill\":{\"cooldown\":-1,\"castRange\":-1,\"radius\":-1,\"duration\":-1,\"backfireChance\":1.2,\"spawnDefId\":\"ghost\"}}]");
                File.WriteAllText(Path.Combine(tmpDir, "counters.json"),
                    "{\"unknownWeapon\":{\"light\":1},\"default\":{\"unknownArmor\":1}}");
                File.WriteAllText(Path.Combine(tmpDir, "gameplay.json"),
                    "{\"attackMoveArriveDist\":0,\"attackMoveAcquireFactor\":0.5,\"controlGroupCount\":99,\"defaultUnitCap\":0,\"armorBoostDamageMultiplier\":2,\"splashDamageRatio\":-1,\"intelFakeDefId\":\"ghost\"}");

                var badDm = new DataManager(tmpDir, useResources: false);
                badDm.Load();
                Assert.IsFalse(badDm.IsLoaded);
                Assert.GreaterOrEqual(badDm.LoadErrors.Count, 15);

                // 缺失目录触发加载异常捕获
                var missingDm = new DataManager(Path.Combine(tmpDir, "missing"), useResources: false);
                missingDm.Load();
                Assert.IsFalse(missingDm.IsLoaded);
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }

        [Test]
        public void MapWeatherProfile与HudIconAtlas与ControlGroups与RtsCamera覆盖()
        {
            // MapWeatherCatalog
            Assert.AreEqual(MapWeatherCatalog.Maps[0].MapId, MapWeatherCatalog.GetMap("unknown_map").MapId);
            Assert.AreEqual(MapWeatherCatalog.Weathers[0].Id, MapWeatherCatalog.GetWeather("unknown_weather").Id);
            string w0 = MapWeatherCatalog.Weathers[0].Id;
            string w1 = MapWeatherCatalog.NextWeatherId(w0);
            Assert.AreNotEqual(w0, w1);
            Assert.AreEqual(w0, MapWeatherCatalog.NextWeatherId("nonexistent"));

            // HudIconAtlas
            using (var atlas = new HudIconAtlas())
            {
                var steel = atlas.GetBrushedSteel();
                Assert.IsNotNull(steel);
                Assert.AreSame(steel, atlas.GetBrushedSteel());
                string[] cameoKeys = { "rifle", "tank", "sniper", "miner", "bunker", "hq", "unknown_key" };
                for (int side = 0; side <= 1; side++)
                {
                    foreach (var k in cameoKeys)
                    {
                        var tex = atlas.GetCameo(side, k);
                        Assert.IsNotNull(tex);
                        Assert.AreEqual(HudIconAtlas.CameoWidth, tex.width);
                        Assert.AreEqual(HudIconAtlas.CameoHeight, tex.height);
                    }
                }
                atlas.Dispose();
                Assert.AreSame(Texture2D.whiteTexture, atlas.GetBrushedSteel());
                Assert.AreSame(Texture2D.whiteTexture, atlas.GetCameo(0, "rifle"));
            }

            // ControlGroups
            var cg = new ControlGroups(0);
            Assert.AreEqual(ControlGroups.DefaultGroupCount, cg.GroupCount);
            cg.Assign(0, 10, additive: false);
            cg.Assign(0, 20, additive: true);
            cg.Assign(0, 20, additive: true);
            Assert.AreEqual(2, cg.Members(0).Count);
            Assert.IsTrue(cg.HasAnyMember());
            Assert.IsTrue(cg.HasAlive(0, new HashSet<int> { 20 }));
            Assert.AreEqual(1, cg.PruneAlive(new HashSet<int> { 20 }));
            cg.ClearGroup(0);
            Assert.IsFalse(cg.HasAnyMember());
            cg.Clear();

            // RtsCamera 多风格缩放/聚焦/总览
            int prevStyle = GameBootstrap.CaptureStyle;
            var camGo = new GameObject("CovCam");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.pixelRect = new Rect(0, 0, 1280, 720);
                var rig = camGo.AddComponent<RtsCamera>();
                foreach (int style in new[] { 0, 1, 2, 3, 4 })
                {
                    GameBootstrap.CaptureStyle = style;
                    rig.Home();
                    rig.Focus(new Vector2(50f, 50f));
                    rig.ZoomStepBy(1.5f);
                    rig.ZoomStepBy(-1.5f);
                    rig.Focus(new Vector2(float.NaN, 0f));
                    Assert.IsTrue(float.IsFinite(camGo.transform.position.x));
                }
            }
            finally
            {
                GameBootstrap.CaptureStyle = prevStyle;
                UnityEngine.Object.DestroyImmediate(camGo);
            }
        }

        [Test]
        public void BattleFeedback与UnitPool在EditMode无异常驱动覆盖()
        {
            var host = new GameObject("PoolExtraHost");
            var pool = host.AddComponent<UnitPool>();
            var tNeutral = pool.Rent(1, "oilrig", -1);
            var tBeacon = pool.Rent(2, "beacon", 1);
            Assert.IsNotNull(tNeutral);
            Assert.IsNotNull(tBeacon);
            pool.Release(tNeutral);
            pool.Release(tBeacon);
            UnityEngine.Object.DestroyImmediate(host);

            // BattleFeedback 帧差驱动
            var fbGo = new GameObject("FeedbackCov");
            var fb = fbGo.AddComponent<BattleFeedback>();
            var awake = typeof(BattleFeedback).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic);
            var lateUpdate = typeof(BattleFeedback).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
            awake.Invoke(fb, null);
            try
            {
                var w = NewWorld(406, (0, "china"), (1, "italy"));
                MapBuilder.Build(w);
                var s0 = w.Combat.Spawn("sniper", 0, new Vector2(0f, 0f));
                var t0 = w.Combat.Spawn("tank", 0, new Vector2(4f, 0f));
                var r0 = w.Combat.Spawn("rifle", 0, new Vector2(8f, 0f));
                var b0 = w.Combat.Spawn("bunker", 0, new Vector2(10f, 4f));
                var e1 = w.Combat.Spawn("tank", 1, new Vector2(12f, 0f));
                var e2 = w.Combat.Spawn("rifle", 1, new Vector2(14f, 0f));
                var hq1 = w.Combat.Spawn("hq", 1, new Vector2(18f, 4f));
                s0.TargetUnitId = e1.Id;
                t0.TargetUnitId = e1.Id;
                r0.TargetUnitId = e2.Id;
                b0.TargetUnitId = hq1.Id;

                var frame = new PresentationFrame();
                BattleView.Frame = frame;
                BattleView.SelectedId = t0.Id;
                BattleFeedback.MuteSounds = false;

                // Tick 1: 初始帧
                frame.Capture(w, 0, fogOfWar: false);
                lateUpdate.Invoke(fb, null);

                // Tick 2: 扣血（触发受击火花 + 黄烟/红火）+ 占领变更 + 情报闪电
                e1.SetHpForTest(e1.MaxHp * 0.4f);
                e2.SetHpForTest(e2.MaxHp * 0.15f);
                hq1.SetHpForTest(hq1.MaxHp * 0.2f);
                w.Economy.Points[0].OwnerId = 0;
                w.Intel.Issued.Add(BuildIntelPkg(0, "spy_satellite", false, w.Time + 10f,
                    (e1.Id, e1.Position, e1.DefId, true)));
                w.Clock.Advance();
                frame.Capture(w, 0, fogOfWar: false);
                lateUpdate.Invoke(fb, null);

                // Tick 3: 击杀单位（触发三段死亡爆炸）+ 假情报闪电
                e1.SetHpForTest(0f);
                hq1.SetHpForTest(0f);
                w.Intel.Issued.Clear();
                w.Intel.Issued.Add(BuildIntelPkg(0, "heat_scan", true, w.Time + 12f,
                    (e2.Id, e2.Position + Vector2.one * 5f, "rifle", false)));
                w.Clock.Advance();
                frame.Capture(w, 0, fogOfWar: false);
                lateUpdate.Invoke(fb, null);

                // 推进 StepFx 覆盖粒子更新与对象池回收
                var stepFx = typeof(BattleFeedback).GetMethod("StepFx", BindingFlags.Instance | BindingFlags.NonPublic);
                for (int i = 0; i < 6; i++) stepFx.Invoke(fb, null);

                // Tick 回退触发 ResetTracking & 空帧兜底
                w.Clock.Reset();
                frame.Capture(w, 0, fogOfWar: false);
                lateUpdate.Invoke(fb, null);
                BattleView.Frame = null;
                lateUpdate.Invoke(fb, null);
            }
            finally
            {
                BattleFeedback.MuteSounds = true;
                BattleView.Reset();
                UnityEngine.Object.DestroyImmediate(fbGo);
            }
        }

        [Test]
        public void TerrainTextures与HudRenderer与MatchSessionRunner确定性覆盖()
        {
            // TerrainTextures 程序化 PBR 纹理全量生成覆盖（EditMode 手动 DestroyImmediate 清理）
            var texSet = new TerrainTextures();
            try
            {
                Assert.IsNotNull(texSet.GrassDirtAlbedo);
                Assert.IsNotNull(texSet.GrassDirtNormal);
                Assert.IsNotNull(texSet.RoadAsphaltAlbedo);
                Assert.IsNotNull(texSet.RoadAsphaltNormal);
                Assert.IsNotNull(texSet.ConcretePadAlbedo);
                Assert.IsNotNull(texSet.ConcretePadNormal);
                Assert.IsNotNull(texSet.RockMountainAlbedo);
                Assert.IsNotNull(texSet.RockMountainNormal);
                Assert.IsNotNull(texSet.RuinWallAlbedo);
                Assert.IsNotNull(texSet.RuinWallNormal);
                Assert.IsNotNull(texSet.PuddleRippleNormal);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(texSet.GrassDirtAlbedo);
                UnityEngine.Object.DestroyImmediate(texSet.GrassDirtNormal);
                UnityEngine.Object.DestroyImmediate(texSet.RoadAsphaltAlbedo);
                UnityEngine.Object.DestroyImmediate(texSet.RoadAsphaltNormal);
                UnityEngine.Object.DestroyImmediate(texSet.ConcretePadAlbedo);
                UnityEngine.Object.DestroyImmediate(texSet.ConcretePadNormal);
                UnityEngine.Object.DestroyImmediate(texSet.RockMountainAlbedo);
                UnityEngine.Object.DestroyImmediate(texSet.RockMountainNormal);
                UnityEngine.Object.DestroyImmediate(texSet.RuinWallAlbedo);
                UnityEngine.Object.DestroyImmediate(texSet.RuinWallNormal);
                UnityEngine.Object.DestroyImmediate(texSet.PuddleRippleNormal);
            }

            // HudRenderer 无 GUI 生命周期与坐标映射/胜负文案覆盖
            var hudGo = new GameObject("HudRendererCov");
            var hud = hudGo.AddComponent<HudRenderer>();
            try
            {
                var w = NewWorld(408, (0, "china"), (1, "italy"));
                MapBuilder.Build(w);
                w.Combat.Spawn("rifle", 0, Vector2.zero);
                var frame = new PresentationFrame();
                frame.Capture(w, 0, fogOfWar: false);
                hud.UiState.Frame = frame;
                hud.UiState.CanControlMatch = true;
                var late = typeof(HudRenderer).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);
                var over = typeof(HudRenderer).GetMethod("Over", BindingFlags.Instance | BindingFlags.NonPublic);
                late.Invoke(hud, null);
                Assert.AreEqual(1, hud.Model.AliveUnits);
                Assert.IsFalse((bool)over.Invoke(hud, new object[] { new Vector2(400f, 360f) }));
                hud.UiState.ShowLobby = true;
                Assert.IsTrue((bool)over.Invoke(hud, new object[] { new Vector2(400f, 360f) }));
                Assert.AreEqual(Loc.Get("result.draw"), HudRenderer.Result(-1, 0));
                Assert.AreEqual(Loc.Get("result.victory"), HudRenderer.Result(0, 0));
                Assert.AreEqual(Loc.Get("result.defeat"), HudRenderer.Result(1, 0));
                var mapCenter = HudRenderer.MapWorld(new Rect(0, 0, 200, 200), new Vector2(100, 100));
                Assert.AreEqual(0f, mapCenter.x, 0.01f);
                Assert.AreEqual(0f, mapCenter.y, 0.01f);
            }
            finally
            {
                BattleView.Reset();
                UnityEngine.Object.DestroyImmediate(hudGo);
            }

            // MatchSessionRunner 真实 GameWorld 单机步进与队列覆盖
            var simWorld = NewWorld(409, (0, "china"), (1, "italy"));
            MapBuilder.Build(simWorld);
            simWorld.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            simWorld.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            simWorld.Combat.Spawn("rifle", 0, MapBuilder.PlayerSpawn(0));
            simWorld.Combat.Spawn("rifle", 1, MapBuilder.PlayerSpawn(1));
            var runner = new MatchSessionRunner
            {
                AutoPlay = true,
                Player0AiAssist = true,
                SimSpeed = 16f,
                SimHz = 20
            };
            runner.EnqueueLocal(new PlayerCommand
            {
                Kind = CommandKind.Train,
                PlayerId = 0,
                StrA = "rifle",
                X = MapBuilder.PlayerSpawn(0).x,
                Y = MapBuilder.PlayerSpawn(0).y
            });
            Assert.AreEqual(1, runner.LocalQueueCount);
            var startMethod = typeof(MatchSessionRunner).GetMethod("Start", BindingFlags.Instance | BindingFlags.NonPublic);
            Func<GameWorld> worldProvider = () => simWorld;
            Assert.IsTrue((bool)startMethod.Invoke(runner, new object[] { worldProvider, null, (Action<string>)(_ => { }), false }));
            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (simWorld.Tick < 5 && sw.ElapsedMilliseconds < 1000)
                System.Threading.Thread.Sleep(5);
            Assert.IsTrue(runner.Stop(1000));
            Assert.GreaterOrEqual(simWorld.Tick, 1);
            Assert.IsNotNull(runner.ReadFrame());
            runner.RequestClearAiCaptureAssign();
            runner.ClearAi();
            runner.ClearLocal();
            Assert.AreEqual(0, runner.LocalQueueCount);
            Assert.AreEqual(0, runner.AiQueueCount);
        }

        [Test]
        public void Net基础设施与SkirmishAiDirector确定性覆盖()
        {
            // SessionStateMachine
            var sm = new SessionStateMachine();
            int transitions = 0;
            sm.StateChanged += (_, _) => transitions++;
            Assert.IsTrue(sm.TryTransition(SessionState.Lobby));
            Assert.IsFalse(sm.TryTransition(SessionState.InMatch));
            Assert.That(sm.LastError, Does.Contain("非法状态迁移"));
            sm.Fail("timeout");
            Assert.AreEqual(SessionState.Disconnected, sm.State);
            sm.Reset();
            Assert.AreEqual(SessionState.Offline, sm.State);
            Assert.GreaterOrEqual(transitions, 3);

            // MatchHandshake & CommandCodec
            var hs = new MatchHandshake().Normalized();
            Assert.IsTrue(hs.IsValid);
            Assert.AreEqual(hs, hs);
            Assert.AreEqual(hs.GetHashCode(), hs.Normalized().GetHashCode());
            Assert.AreNotEqual(0UL, MatchHandshake.GenerateSeed(99));

            var mv = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 5, UnitId = 3, TargetX = 1f, TargetY = 2f });
            Assert.AreEqual(3, CommandCodec.ToMove(mv).UnitId);
            var am = CommandCodec.FromAttackMove(new AttackMoveCommand { PlayerId = 1, Tick = 6, UnitId = 4, TargetX = 7f, TargetY = 8f });
            Assert.AreEqual(4, CommandCodec.ToAttackMove(am).UnitId);
            var mb = CommandCodec.FromMoveBatch(new MoveBatchCommand { PlayerId = 0, Tick = 7, UnitIds = new[] { 1, 2 }, TargetX = 3f, TargetY = 4f });
            Assert.AreEqual(2, CommandCodec.ToMoveBatch(mb).UnitIds.Length);

            // PhotonConfig
            Assert.IsTrue(PhotonConfig.LooksValid("12345678-1234-1234-1234-1234567890ab"));
            Assert.IsFalse(PhotonConfig.LooksValid("bad-guid"));
            Assert.IsFalse(string.IsNullOrEmpty(PhotonConfig.Region));

            // ChecksumHeartbeat
            var w = NewWorld(407, (0, "china"), (1, "italy"));
            int matchCount = 0;
            int mismatchCount = 0;
            var hb = new ChecksumHeartbeat((_, _, _) => mismatchCount++, (_, _) => matchCount++);
            Assert.IsNull(hb.Tick(w));
            for (int i = 0; i < ChecksumHeartbeat.IntervalTicks; i++) w.Clock.Advance();
            uint? sum = hb.Tick(w);
            Assert.IsTrue(sum.HasValue);
            hb.ReceivePeer(sum.Value, w.Tick);
            Assert.AreEqual(1, matchCount);

            LogAssert.Expect(LogType.Error, new Regex("NET_CHECKSUM_MISMATCH"));
            for (int i = 0; i < ChecksumHeartbeat.IntervalTicks; i++) w.Clock.Advance();
            uint? sum2 = hb.Tick(w);
            hb.ReceivePeer(sum2.Value ^ 1u, w.Tick);
            Assert.AreEqual(1, mismatchCount);
            hb.Reset();

            // SkirmishAiDirector
            MapBuilder.Build(w);
            w.Combat.Spawn("rifle", 0, MapBuilder.PlayerSpawn(0));
            w.Combat.Spawn("rifle", 1, MapBuilder.PlayerSpawn(1));
            var ai = new SkirmishAiDirector();
            var cmds = new List<PlayerCommand>();
            ai.CollectCommands(w, true, true, cmds);
            Assert.GreaterOrEqual(cmds.Count, 2);
            int sent = ai.Step(w, true, true, _ => { });
            Assert.GreaterOrEqual(sent, 0);
            ai.Clear();

            // CommandValidator 边界 & PruneBefore & CommandExecutor 拒绝路径
            var cv = new CommandValidator();
            Assert.IsNotNull(cv.Validate(new PlayerCommand { PlayerId = 2, Tick = 0 }, 0));
            Assert.IsNotNull(cv.Validate(new PlayerCommand { PlayerId = 0, Tick = 0, X = MapBuilder.Half + 10f }, 0));
            for (int k = 0; k < cv.MaxCommandsPerTick; k++)
                Assert.IsNull(cv.Validate(new PlayerCommand { PlayerId = 0, Tick = 10 }, 10));
            Assert.IsNotNull(cv.Validate(new PlayerCommand { PlayerId = 0, Tick = 10 }, 10));
            cv.PruneBefore(11);
            Assert.IsNull(cv.Validate(new PlayerCommand { PlayerId = 0, Tick = 10 }, 10));
            cv.Clear();

            var exec = new CommandExecutor(w);
            Assert.IsFalse(exec.Execute(new PlayerCommand { Kind = (CommandKind)999 }));
            Assert.IsFalse(exec.Execute(new PlayerCommand { Kind = CommandKind.Train, PlayerId = 0, StrA = "bad_def" }));
            Assert.IsFalse(exec.Execute(new PlayerCommand { Kind = CommandKind.Build, PlayerId = 0, StrA = "bad_def" }));
            Assert.IsFalse(exec.Execute(new PlayerCommand { Kind = CommandKind.MoveBatch, PlayerId = 0, UnitIds = null }));
            Assert.IsFalse(exec.Execute(new PlayerCommand { Kind = CommandKind.AttackMoveBatch, PlayerId = 0, UnitIds = null }));

            // NetworkMatchBridge 静态/离线路径（internal 类型通过反射覆盖）
            var bridgeType = typeof(MatchSessionRunner).Assembly.GetType("GlobalFire.Runtime.NetworkMatchBridge");
            if (bridgeType != null)
            {
                var bridge = Activator.CreateInstance(bridgeType);
                var statusSummary = bridgeType.GetMethod("StatusSummary", BindingFlags.Instance | BindingFlags.Public);
                var resetQueues = bridgeType.GetMethod("ResetQueues", BindingFlags.Instance | BindingFlags.Public);
                var tickHb = bridgeType.GetMethod("TickChecksumHeartbeat", BindingFlags.Instance | BindingFlags.Public);
                var flushHb = bridgeType.GetMethod("FlushChecksumReport", BindingFlags.Instance | BindingFlags.Public);
                Assert.IsNotNull(statusSummary.Invoke(bridge, new object[] { GameBootstrap.NetMode.None }));
                Assert.IsNotNull(statusSummary.Invoke(bridge, new object[] { GameBootstrap.NetMode.Host }));
                Assert.IsNotNull(statusSummary.Invoke(bridge, new object[] { GameBootstrap.NetMode.Client }));
                tickHb.Invoke(bridge, new object[] { w, null });
                flushHb.Invoke(bridge, null);
                resetQueues.Invoke(bridge, new object[] { true });
            }
        }

        static bool ContainsUnit(PresentationFrame frame, int unitId)
        {
            for (int i = 0; i < frame.Units.Count; i++)
                if (frame.Units[i].Id == unitId) return true;
            return false;
        }

        static UnitView FindUnitView(PresentationFrame frame, int unitId)
        {
            for (int i = 0; i < frame.Units.Count; i++)
                if (frame.Units[i].Id == unitId) return frame.Units[i];
            Assert.Fail($"Frame 中未找到单位 {unitId}");
            return default;
        }
    }
}
