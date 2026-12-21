using System.Collections.Generic;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using GlobalFire.Core;

namespace GlobalFire.Tests
{
    public class LocTests
    {
        static readonly Regex PlaceholderRegex = new(@"\{(\d+)\}", RegexOptions.Compiled);

        [SetUp]
        public void Setup()
        {
            Loc.ResetForTest();
            Loc.Init("zh-CN");
        }

        [TearDown]
        public void Teardown()
        {
            Loc.ResetForTest();
            Loc.Init("zh-CN");
        }

        [Test]
        public void 中英双表加载且Key完全对称()
        {
            Assert.IsTrue(Loc.SetLanguage("zh-CN"), "应成功加载 zh-CN.json");
            var zhKeys = new HashSet<string>(Loc.GetKeys());
            Assert.Greater(zhKeys.Count, 100, "zh-CN key 数量过少");
            foreach (var k in zhKeys)
                Assert.IsFalse(string.IsNullOrWhiteSpace(Loc.Get(k)), $"zh-CN 空值: {k}");

            Assert.IsTrue(Loc.SetLanguage("en-US"), "应成功加载 en-US.json");
            var enKeys = new HashSet<string>(Loc.GetKeys());
            Assert.Greater(enKeys.Count, 100, "en-US key 数量过少");
            foreach (var k in enKeys)
                Assert.IsFalse(string.IsNullOrWhiteSpace(Loc.Get(k)), $"en-US 空值: {k}");

            var missingInEn = new List<string>();
            foreach (var k in zhKeys)
                if (!enKeys.Contains(k)) missingInEn.Add(k);

            var missingInZh = new List<string>();
            foreach (var k in enKeys)
                if (!zhKeys.Contains(k)) missingInZh.Add(k);

            Assert.IsEmpty(missingInEn, "en-US 缺失 key: " + string.Join(", ", missingInEn));
            Assert.IsEmpty(missingInZh, "zh-CN 缺失 key: " + string.Join(", ", missingInZh));
        }

        [Test]
        public void 中英双表占位符一致且格式化无异常()
        {
            Assert.IsTrue(Loc.SetLanguage("zh-CN"));
            var keys = new List<string>(Loc.GetKeys());
            var zhPlaceholders = new Dictionary<string, string>();
            foreach (var k in keys)
            {
                var raw = Loc.Get(k);
                zhPlaceholders[k] = ExtractPlaceholders(raw);
                Assert.DoesNotThrow(() => Loc.Get(k, "A", "B", "C", "D"), $"zh-CN 格式化异常: {k}");
            }

            Assert.IsTrue(Loc.SetLanguage("en-US"));
            foreach (var k in keys)
            {
                var raw = Loc.Get(k);
                Assert.AreEqual(zhPlaceholders[k], ExtractPlaceholders(raw), $"中英占位符不一致: {k}");
                Assert.DoesNotThrow(() => Loc.Get(k, "A", "B", "C", "D"), $"en-US 格式化异常: {k}");
            }
        }

        [Test]
        public void 切换语言生效且默认简体中文()
        {
            Assert.AreEqual("zh-CN", Loc.CurrentLanguage);
            Assert.AreEqual("全球烽火", Loc.Get("hud.title"));

            Assert.IsTrue(Loc.SetLanguage("en-US"));
            Assert.AreEqual("GLOBAL FIRE", Loc.Get("hud.title"));

            Assert.IsTrue(Loc.SetLanguage("zh-CN"));
            Assert.AreEqual("全球烽火", Loc.Get("hud.title"));
        }

        [Test]
        public void 无Unity资源上下文时安全回退()
        {
            Loc.ResetForTest(_ => null);
            Loc.Init("zh-CN", _ => null);

            Assert.AreEqual("missing.key", Loc.Get("missing.key"));
            Assert.AreEqual("hello 123", Loc.Get("hello {0}", 123));
            Assert.AreEqual("bad {0", Loc.Get("bad {0", 123));
            Assert.AreEqual("主战坦克", Loc.GetOr("unit.tank.name", "主战坦克"));

            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            Assert.IsTrue(data.IsLoaded);
            Assert.AreEqual("主战坦克", data.Unit("tank").DisplayName);
            Assert.AreEqual("中国", data.Faction("china").DisplayName);
            Assert.AreEqual("批量生产：步兵造价-15%", data.Faction("china").DisplayPassive);
            Assert.AreEqual("法国军礼", data.Card("french_salute").DisplayName);
            Assert.AreEqual("目标单位停止攻击2秒", data.Card("french_salute").DisplayEffect);
        }

        [Test]
        public void 数据表NameKey与DescKey在中英表全部对齐()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            Assert.IsTrue(data.IsLoaded);

            foreach (var lang in new[] { "zh-CN", "en-US" })
            {
                Assert.IsTrue(Loc.SetLanguage(lang));
                foreach (var u in data.Units.Values)
                {
                    Assert.IsNotEmpty(u.nameKey, $"单位 {u.id} 缺少 nameKey");
                    Assert.IsNotEmpty(u.descKey, $"单位 {u.id} 缺少 descKey");
                    Assert.IsTrue(Loc.HasKey(u.nameKey), $"{lang} 缺少 {u.nameKey}");
                    Assert.IsTrue(Loc.HasKey(u.descKey), $"{lang} 缺少 {u.descKey}");
                    Assert.IsNotEmpty(u.DisplayName);
                    Assert.IsNotEmpty(u.DisplayDesc);
                }
                foreach (var f in data.Factions.Values)
                {
                    Assert.IsNotEmpty(f.nameKey, $"阵营 {f.id} 缺少 nameKey");
                    Assert.IsNotEmpty(f.descKey, $"阵营 {f.id} 缺少 descKey");
                    Assert.IsTrue(Loc.HasKey(f.nameKey), $"{lang} 缺少 {f.nameKey}");
                    Assert.IsTrue(Loc.HasKey(f.descKey), $"{lang} 缺少 {f.descKey}");
                    Assert.IsNotEmpty(f.DisplayName);
                    Assert.IsNotEmpty(f.DisplayPassive);
                }
                foreach (var c in data.Cards.Values)
                {
                    Assert.IsNotEmpty(c.nameKey, $"卡牌 {c.id} 缺少 nameKey");
                    Assert.IsNotEmpty(c.descKey, $"卡牌 {c.id} 缺少 descKey");
                    Assert.IsTrue(Loc.HasKey(c.nameKey), $"{lang} 缺少 {c.nameKey}");
                    Assert.IsTrue(Loc.HasKey(c.descKey), $"{lang} 缺少 {c.descKey}");
                    Assert.IsNotEmpty(c.DisplayName);
                    Assert.IsNotEmpty(c.DisplayEffect);
                }
            }
        }

        [Test]
        public void 开源中文字体可加载且不为空()
        {
            var font = Resources.Load<Font>("NotoSansSC-Regular");
            Assert.IsNotNull(font, "应能从 Resources 加载 NotoSansSC-Regular 字体");
        }

        static string ExtractPlaceholders(string s)
        {
            var set = new SortedSet<string>();
            foreach (Match m in PlaceholderRegex.Matches(s ?? string.Empty))
                set.Add(m.Groups[1].Value);
            return string.Join(",", set);
        }
    }
}
