using NUnit.Framework;
using GlobalFire.Core;

namespace GlobalFire.Tests
{
    /// <summary>数据管线：加载、完整性、校验规则。</summary>
    public class DataPipelineTests
    {
        DataManager _data;

        [SetUp]
        public void Setup()
        {
            _data = new DataManager(TestPaths.DataDir);
            _data.Load();
        }

        [Test]
        public void 数据加载无错误()
        {
            Assert.IsTrue(_data.IsLoaded, string.Join("; ", _data.LoadErrors));
            Assert.IsEmpty(_data.LoadErrors);
        }

        [Test]
        public void 单位表完整()
        {
            Assert.GreaterOrEqual(_data.Units.Count, 8);
            Assert.IsTrue(_data.Units.ContainsKey("miner"));
            Assert.IsTrue(_data.Units.ContainsKey("tank"));
            Assert.IsTrue(_data.Units.ContainsKey("hq"));
        }

        [Test]
        public void 玩法数值表完整且合法()
        {
            // gameplay.json：攻击移动阈值/索敌系数/编队组数必须来自数据且数值合法
            var g = _data.Gameplay;
            Assert.Greater(g.attackMoveArriveDist, 0f, "攻击移动到达阈值必须为正");
            Assert.GreaterOrEqual(g.attackMoveAcquireFactor, 1f, "攻击移动索敌系数应≥1");
            Assert.GreaterOrEqual(g.controlGroupCount, 1, "编队组数至少 1");
            Assert.LessOrEqual(g.controlGroupCount, 10, "编队组数不超过键位数（1-9/0）");
            Assert.Greater(g.repairHpPerSecond, 0f, "维修回血速率必须来自数据表且为正");
            Assert.Greater(g.repairCostPerHp, 0f, "维修单价必须来自数据表且为正");
            Assert.Greater(g.sellRefundRatio, 0f, "出售返还比例必须为正");
            Assert.LessOrEqual(g.sellRefundRatio, 1f, "出售返还比例不得超过 1");
        }

        [Test]
        public void 八国阵营齐全()
        {
            Assert.AreEqual(8, _data.Factions.Count);
            foreach (var id in new[] { "china", "italy", "france", "germany", "usa", "russia", "japan", "uk" })
                Assert.IsTrue(_data.Factions.ContainsKey(id), $"缺少阵营 {id}");
        }

        [Test]
        public void 卡牌表齐全()
        {
            Assert.GreaterOrEqual(_data.Cards.Count, 8);
            foreach (var c in _data.Cards.Values)
                Assert.IsNotEmpty(c.judge_mode, $"{c.id} 缺少 judge_mode");
        }

        [Test]
        public void 克制矩阵_AP克中甲()
        {
            var m = _data.Counters.Multiplier(WeaponType.AP, ArmorType.Medium);
            Assert.Greater(m, 1f, $"AP→中甲倍率应 >1，实际 {m}");
        }

        [Test]
        public void 克制矩阵_步枪不克建筑()
        {
            var m = _data.Counters.Multiplier(WeaponType.Rifle, ArmorType.Building);
            Assert.Less(m, 1f, $"步枪→建筑倍率应 <1，实际 {m}");
        }

        [Test]
        public void 克制矩阵_HE克建筑()
        {
            var m = _data.Counters.Multiplier(WeaponType.HE, ArmorType.Building);
            Assert.Greater(m, 1f, $"HE→建筑倍率应 >1，实际 {m}");
        }

        [Test]
        public void 阵营签名单位都存在()
        {
            foreach (var f in _data.Factions.Values)
                Assert.IsTrue(_data.Units.ContainsKey(f.signatureUnit),
                    $"{f.id} 的签名单位 {f.signatureUnit} 不存在");
        }

        [Test]
        public void server_roll卡必须有判定参数()
        {
            foreach (var c in _data.Cards.Values)
            {
                if (c.judge_mode != "server_roll") continue;
                Assert.IsTrue(c.server_roll, $"{c.id} 声明 server_roll 但字段为 false");
                Assert.That(c.judgeParam, Is.InRange(0.01f, 0.99f), $"{c.id} judgeParam 越界");
            }
        }

        [Test]
        public void 单位生命值合法()
        {
            foreach (var u in _data.Units.Values)
            {
                Assert.Greater(u.hp, 0f, $"{u.id} 生命值非法");
                Assert.GreaterOrEqual(u.attackInterval, 0f, $"{u.id} 攻击间隔非法");
            }
        }
    }
}
