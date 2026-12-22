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
    /// 3) 数据驱动：禁止在代码里写死单位/阵营/卡牌数值或按 id 硬编码分支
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
            if (!data.IsLoaded)
            {
                failures.Add("DataManager 加载或校验失败: " + string.Join("; ", data.LoadErrors));
            }
            foreach (var c in data.Cards.Values)
            {
                bool isServer = c.judge_mode == "server_roll";
                bool implFound = isServer && ServerImplementsCard(c);
                report.Add($"judge_mode {c.id}: {c.judge_mode} (服务端实现={implFound})");
                if (isServer && !implFound)
                    failures.Add($"卡牌 {c.id} 声明 server_roll 但未在服务端系统实现");
            }

            // ---------- 2. Random 使用扫描 ----------
            int clientRandomUses = 0;
            foreach (var file in Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories))
            {
                var normalized = file.Replace('\\', '/');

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
                foreach (Match m in Regex.Matches(text, @"\b(hp|damage|attackInterval|cost)\s*=\s*[0-9]"))
                    hardcodedViolations.Add($"{Path.GetFileName(file)}: {m.Value}");
            }

            // 扩展门禁：核心模拟文件禁止按阵营/卡牌 ID 硬编码分支或写死战斗/卡牌/情报数值
            CheckDataDrivenCoreFiles(Path.Combine(root, "Scripts"), data, hardcodedViolations);

            report.Add($"疑似写死数值/硬编码分支: {hardcodedViolations.Count}");
            foreach (var v in hardcodedViolations) failures.Add($"写死数值/硬编码 {v}");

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

        static void CheckDataDrivenCoreFiles(string scriptsRoot, DataManager data, List<string> violations)
        {
            string[] coreFiles =
            {
                Path.Combine(scriptsRoot, "Combat/CombatSystem.cs"),
                Path.Combine(scriptsRoot, "Cards/CardSystem.cs"),
                Path.Combine(scriptsRoot, "Intel/IntelSystem.cs"),
                Path.Combine(scriptsRoot, "GameWorld.cs"),
                Path.Combine(scriptsRoot, "Core/GameData.cs")
            };

            // 1. 禁止 GameWorld/CombatSystem/CardSystem/IntelSystem 出现 switch (card.id) 或阵营字面量分支
            var factionIds = new List<string>(data.Factions.Keys);
            foreach (var file in coreFiles)
            {
                if (!File.Exists(file)) continue;
                string name = Path.GetFileName(file);
                string text = File.ReadAllText(file);

                if (text.Contains("switch (card.id)") || text.Contains("switch(card.id)"))
                    violations.Add($"{name}: 禁止按 card.id 硬编码 switch");

                if (name != "GameData.cs")
                {
                    foreach (var fid in factionIds)
                    {
                        if (text.Contains($"\"{fid}\""))
                            violations.Add($"{name}: 禁止硬编码阵营 ID \"{fid}\"");
                    }
                }
            }

            // 2. GameData.cs 不得按 unit id 硬编码 Weapon
            string gameDataPath = Path.Combine(scriptsRoot, "Core/GameData.cs");
            if (File.Exists(gameDataPath))
            {
                string gd = File.ReadAllText(gameDataPath);
                if (gd.Contains("Weapon => id switch") || gd.Contains("Weapon=>id switch"))
                    violations.Add("GameData.cs: 禁止按 unit id 硬编码 Weapon");
            }
        }

        static bool ServerImplementsCard(CardDef card)
        {
            if (card == null || string.IsNullOrEmpty(card.effectType)) return false;

            string intelSrc = Path.Combine(Directory.GetCurrentDirectory(),
                "Assets/Scripts/Intel/IntelSystem.cs");
            string cardSrc = Path.Combine(Directory.GetCurrentDirectory(),
                "Assets/Scripts/Cards/CardSystem.cs");

            if (card.type == "intel")
            {
                if (!File.Exists(intelSrc)) return false;
                var src = File.ReadAllText(intelSrc);
                return card.intelTier >= 0
                    && card.effectType == "intel"
                    && src.Contains("server_roll")
                    && src.Contains("_rng.Roll");
            }

            if (!File.Exists(cardSrc)) return false;
            var cardText = File.ReadAllText(cardSrc);
            return cardText.Contains("server_roll")
                && cardText.Contains("_rng.Roll")
                && cardText.Contains($"\"{card.effectType}\"");
        }
    }
}
