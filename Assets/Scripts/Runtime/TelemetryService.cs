using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Presentation;

namespace GlobalFire.Runtime
{
    [Serializable]
    public sealed class TelemetryRecord
    {
        public string version;
        public string mapId;
        public string weatherId;
        public string localFactionId;
        public string opponentFactionId;
        public float durationSec;
        public int ticks;
        public int winnerId;
        public string outcome;
        public string endReason;
        public bool disconnected;
        public string recordedUtc;
    }

    /// <summary>
    /// 局末最小匿名本地遥测服务：仅记录版本/地图/阵营/时长/胜负/断线标记到本地 JSON，
    /// 绝不采集 PII、绝不发起任何阻塞式外部网络请求。
    /// </summary>
    public static class TelemetryService
    {
        static readonly object Gate = new();
        static int _sequence;
        static string _defaultDirectory;

        public static string DefaultDirectory
        {
            get
            {
                lock (Gate)
                {
                    if (!string.IsNullOrEmpty(_defaultDirectory))
                        return _defaultDirectory;
                    try
                    {
                        _defaultDirectory = Path.Combine(Application.persistentDataPath, "Telemetry");
                    }
                    catch
                    {
                        _defaultDirectory = Path.Combine(Directory.GetCurrentDirectory(), "Reports", "Telemetry");
                    }
                    return _defaultDirectory;
                }
            }
            set
            {
                lock (Gate) { _defaultDirectory = value; }
            }
        }

        public static string ResolveOutcome(int localPlayerId, int winnerId)
        {
            if (winnerId < 0) return "draw";
            return winnerId == localPlayerId ? "win" : "loss";
        }

        public static TelemetryRecord BuildRecord(
            string mapId,
            string weatherId,
            string localFactionId,
            string opponentFactionId,
            float durationSec,
            int ticks,
            int localPlayerId,
            int winnerId,
            string endReason,
            bool disconnected,
            string version = null)
        {
            string appVersion = version;
            if (string.IsNullOrEmpty(appVersion))
            {
                try { appVersion = Application.version; } catch { appVersion = "0.1.0"; }
                if (string.IsNullOrEmpty(appVersion)) appVersion = "0.1.0";
            }

            return new TelemetryRecord
            {
                version = appVersion,
                mapId = string.IsNullOrEmpty(mapId) ? "unknown" : mapId,
                weatherId = string.IsNullOrEmpty(weatherId) ? "unknown" : weatherId,
                localFactionId = string.IsNullOrEmpty(localFactionId) ? "unknown" : localFactionId,
                opponentFactionId = string.IsNullOrEmpty(opponentFactionId) ? "unknown" : opponentFactionId,
                durationSec = Mathf.Max(0f, durationSec),
                ticks = Math.Max(0, ticks),
                winnerId = winnerId,
                outcome = ResolveOutcome(localPlayerId, winnerId),
                endReason = string.IsNullOrEmpty(endReason) ? "unknown" : endReason,
                disconnected = disconnected,
                recordedUtc = DateTime.UtcNow.ToString("O")
            };
        }

        /// <summary>写入一条匿名局末 JSON 遥测文件，返回落盘文件路径（失败返回 null 且不抛异常）。</summary>
        public static string RecordMatchEnd(
            string mapId,
            string weatherId,
            string localFactionId,
            string opponentFactionId,
            float durationSec,
            int ticks,
            int localPlayerId,
            int winnerId,
            string endReason,
            bool disconnected,
            string outputDir = null,
            string version = null)
        {
            var record = BuildRecord(
                mapId, weatherId, localFactionId, opponentFactionId,
                durationSec, ticks, localPlayerId, winnerId, endReason, disconnected, version);
            return WriteRecord(record, outputDir);
        }

        public static string RecordFromWorld(
            GameWorld world,
            int localPlayerId,
            string mapId = null,
            string weatherId = null,
            bool disconnected = false,
            string outputDir = null,
            string version = null)
        {
            if (world == null) return null;
            string localFaction = world.FindPlayer(localPlayerId)?.FactionId ?? "unknown";
            string oppFaction = "unknown";
            for (int i = 0; i < world.Players.Count; i++)
            {
                if (world.Players[i].Id != localPlayerId)
                {
                    oppFaction = world.Players[i].FactionId ?? "unknown";
                    break;
                }
            }

            return RecordMatchEnd(
                mapId ?? BattleView.ActiveMapId,
                weatherId ?? BattleView.ActiveWeatherId,
                localFaction,
                oppFaction,
                world.Time,
                world.Tick,
                localPlayerId,
                world.WinnerId,
                world.EndReason,
                disconnected,
                outputDir,
                version);
        }

        public static string WriteRecord(TelemetryRecord record, string outputDir = null)
        {
            if (record == null) return null;
            string dir = string.IsNullOrEmpty(outputDir) ? DefaultDirectory : outputDir;
            try
            {
                lock (Gate)
                {
                    Directory.CreateDirectory(dir);
                    int seq = ++_sequence;
                    string stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss_fff");
                    string filePath = Path.Combine(dir, $"telemetry_{stamp}_{seq:D4}.json");
                    string json = JsonUtility.ToJson(record, prettyPrint: true);
                    File.WriteAllText(filePath, json + "\n");
                    return filePath;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"TelemetryService 写入失败: {e.Message}");
                return null;
            }
        }

        public static List<TelemetryRecord> LoadAll(string outputDir = null)
        {
            var result = new List<TelemetryRecord>();
            string dir = string.IsNullOrEmpty(outputDir) ? DefaultDirectory : outputDir;
            if (!Directory.Exists(dir)) return result;

            var files = Directory.GetFiles(dir, "telemetry_*.json", SearchOption.TopDirectoryOnly);
            Array.Sort(files, StringComparer.Ordinal);
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    var raw = File.ReadAllText(files[i]);
                    var rec = JsonUtility.FromJson<TelemetryRecord>(raw);
                    if (rec != null) result.Add(rec);
                }
                catch { }
            }
            return result;
        }
    }
}
