using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using GlobalFire.Core;

namespace GlobalFire.EditorTools
{
    /// <summary>
    /// CI 门禁：验证架构红线没有被违反。
    /// 1) 卡牌 judge_mode 完整性（server_roll 必须在服务端实现）
    /// 2) 客户端代码不得出现参与玩法判定的 Random.Range
    /// 3) 数据驱动：禁止在代码里写死单位数值
    /// </summary>
    public static class ArchitectureGate
    {
        // 允许使用 Random 的文件白名单（服务端权威实现）
        static readonly string[] ServerAuthorityFiles =
        {
            "Assets/Scripts/Core/DeterministicRandom.cs",
            "Assets/Scripts/Intel/IntelSystem.cs",
            "Assets/Scripts/Cards/CardSystem.cs",
            "Assets/Scripts/Combat/CombatSystem.cs",
            "Assets/Editor/ArchitectureGate.cs"   // 门禁自身包含检查关键字，排除
        };

        /// <summary>第三方 SDK 目录，不纳入本项目架构约束。</summary>
        static bool IsThirdParty(string normalizedPath)
        {
            return normalizedPath.Contains("/Assets/Photon/")
                || normalizedPath.Contains("/Assets/Plugins/")
                || normalizedPath.Contains("/Assets/ThirdParty/");
        }

        [MenuItem("GlobalFire/架构门禁检查")]
        public static void Run()
        {
            var report = new List<string>();
            var failures = new List<string>();

            string root = Path.Combine(Directory.GetCurrentDirectory(), "Assets");

            // ---------- 1. judge_mode 完整性 ----------
            var data = new DataManager(Path.Combine(root, "Data"));
            data.Load();
            foreach (var c in data.Cards.Values)
            {
                bool isServer = c.judge_mode == "server_roll";
                bool implFound = isServer && ServerImplementsCard(c.id);
                report.Add($"judge_mode {c.id}: {c.judge_mode} (服务端实现={implFound})");
                if (isServer && !implFound)
                    failures.Add($"卡牌 {c.id} 声明 server_roll 但未在服务端系统实现");
            }

            // ---------- 2. Random 使用扫描 ----------
            int clientRandomUses = 0;
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var normalized = file.Replace('\\', '/');

                // 跳过第三方 SDK：Photon 等外部库不在本项目的架构约束范围内，
                // 其内部实现（如 PhotonPing 的随机延时）与本项目确定性无关。
                if (IsThirdParty(normalized)) continue;
                bool whitelisted = false;
                foreach (var wf in ServerAuthorityFiles)
                    if (normalized.EndsWith(wf)) { whitelisted = true; break; }

                var text = File.ReadAllText(file);
                bool usesRandom = text.Contains("Random.Range") || text.Contains("UnityEngine.Random");
                if (usesRandom && !whitelisted)
                {
                    clientRandomUses++;
                    failures.Add($"{normalized} 使用了 UnityEngine.Random 但不在服务端白名单");
                }
            }
            report.Add($"客户端 Random 违规文件数: {clientRandomUses}");

            // ---------- 3. 数据驱动检查 ----------
            var hardcodedViolations = new List<string>();
            foreach (var file in Directory.GetFiles(Path.Combine(root, "Scripts"), "*.cs", SearchOption.AllDirectories))
            {
                if (file.EndsWith("GameData.cs")) continue;      // 数据模型定义允许字段
                if (file.EndsWith("MapBuilder.cs")) continue;    // 地图坐标是场景布局不是单位数值

                var text = File.ReadAllText(file);
                // 粗筛：单位关键属性赋字面量
                foreach (Match m in Regex.Matches(text, @"\b(hp|damage|attackInterval|cost)\s*=\s*[0-9]"))
                    hardcodedViolations.Add($"{Path.GetFileName(file)}: {m.Value}");
            }
            report.Add($"疑似写死数值: {hardcodedViolations.Count}");
            foreach (var v in hardcodedViolations) failures.Add($"写死数值 {v}");

            // ---------- 汇总 ----------
            Directory.CreateDirectory("Reports");
            var sb = new System.Text.StringBuilder();
            sb.AppendLine("=== 架构门禁 ===");
            foreach (var r in report) sb.AppendLine("  " + r);
            sb.AppendLine();
            sb.AppendLine(failures.Count == 0 ? "GATE_RESULT: PASS" : "GATE_RESULT: FAIL");
            foreach (var f in failures) sb.AppendLine("  FAIL: " + f);

            File.WriteAllText("Reports/architecture_gate.txt", sb.ToString());
            Debug.Log(sb.ToString());

            if (Application.isBatchMode)
                EditorApplication.Exit(failures.Count == 0 ? 0 : 1);
        }

        static bool ServerImplementsCard(string cardId)
        {
            // 情报卡由 IntelSystem 实现；其余由 CardSystem 实现
            string intelSrc = Path.Combine(Directory.GetCurrentDirectory(),
                "Assets/Scripts/Intel/IntelSystem.cs");
            string cardSrc = Path.Combine(Directory.GetCurrentDirectory(),
                "Assets/Scripts/Cards/CardSystem.cs");

            if (File.Exists(intelSrc) && File.ReadAllText(intelSrc).Contains("\"heat_scan\""))
            {
                if (cardId is "heat_scan" or "spy_satellite" or "god_view") return true;
            }
            if (File.Exists(cardSrc))
            {
                var src = File.ReadAllText(cardSrc);
                return src.Contains($"\"{cardId}\"");
            }
            return false;
        }
    }
}
