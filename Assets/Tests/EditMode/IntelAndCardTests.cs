using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Intel;

namespace GlobalFire.Tests
{
    /// <summary>情报黑市与战术卡牌：服务端判定语义。</summary>
    public class IntelAndCardTests : GameTestBase
    {
        [Test]
        public void 情报购买返回服务端生成的内容()
        {
            var w = NewWorld(20, (0, "china"), (1, "italy"));
            var enemy = w.Combat.Spawn("rifle", 1, new Vector2(10, 10));

            var pkg = w.Intel.Purchase(0, 0, w.Clock);
            Assert.IsNotNull(pkg);
            Assert.Greater(pkg.Contacts.Count, 0, "情报应包含敌人接触点");
            Assert.AreNotEqual(0UL, pkg.PayloadHash, "情报应带签名");
        }

        [Test]
        public void 情报内容带签名且可校验()
        {
            var w = NewWorld(21, (0, "china"), (1, "italy"));
            w.Combat.Spawn("rifle", 1, Vector2.zero);
            var pkg = w.Intel.Purchase(0, 1, w.Clock);
            Assert.AreEqual(IntelSystem.Hash(pkg), pkg.PayloadHash, "签名应自洽");
        }

        [Test]
        public void 假情报率接近配置值()
        {
            var w = NewWorld(22, (0, "china"), (1, "italy"));
            w.Combat.Spawn("rifle", 1, new Vector2(5, 5));

            int fake = 0, total = 300;
            for (int i = 0; i < total; i++)
            {
                var p = w.Intel.Purchase(0, 1, w.Clock);
                if (p != null && p.IsFake) fake++;
            }
            float rate = (float)fake / total;
            // 配置 20%，允许 ±8% 抽样误差
            Assert.That(rate, Is.InRange(0.12f, 0.28f), $"假情报率 {rate:P1} 偏离 20% 过多");
        }

        [Test]
        public void 假情报下发错误位置()
        {
            var w = NewWorld(23, (0, "china"), (1, "italy"));
            var real = w.Combat.Spawn("rifle", 1, new Vector2(50, 50));

            int checkedFakes = 0, offsetFakes = 0;
            for (int i = 0; i < 200 && checkedFakes < 10; i++)
            {
                var p = w.Intel.Purchase(0, 0, w.Clock);
                if (p == null || !p.IsFake) continue;
                checkedFakes++;
                foreach (var c in p.Contacts)
                {
                    if (c.UnitId != real.Id) continue;
                    if ((c.ReportedPosition - real.Position).magnitude > 0.5f) offsetFakes++;
                }
            }
            Assert.Greater(checkedFakes, 0, "应至少抽到 1 份假情报");
            Assert.Greater(offsetFakes, 0, "假情报必须下发偏离真实位置");
        }

        [Test]
        public void 真情报位置等于真实位置()
        {
            var w = NewWorld(24, (0, "china"), (1, "italy"));
            var real = w.Combat.Spawn("rifle", 1, new Vector2(30, 30));

            for (int i = 0; i < 200; i++)
            {
                var p = w.Intel.Purchase(0, 0, w.Clock);
                if (p == null || p.IsFake) continue;
                foreach (var c in p.Contacts)
                {
                    if (c.UnitId != real.Id) continue;
                    Assert.LessOrEqual((c.ReportedPosition - real.Position).magnitude, 0.01f,
                        "真情报位置应与实际一致");
                    return;
                }
            }
            Assert.Fail("未能抽到真情报样本");
        }

        [Test]
        public void 卡牌释放扣除战术点()
        {
            var w = NewWorld(25, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 1000;
            var before = w.Economy.TacticalPoints[0];
            bool cast = w.Cards.TryCast(0, "french_salute", Vector2.zero, w.Clock);
            Assert.IsTrue(cast);
            Assert.Less(w.Economy.TacticalPoints[0], before);
        }

        [Test]
        public void 战术点不足卡牌释放失败()
        {
            var w = NewWorld(26, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 0;
            Assert.IsFalse(w.Cards.TryCast(0, "french_salute", Vector2.zero, w.Clock));
        }

        [Test]
        public void 法国军礼使敌人眩晕()
        {
            var w = NewWorld(27, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 1000;
            var enemy = w.Combat.Spawn("rifle", 1, Vector2.zero);
            enemy.StunUntil = 0f;

            w.Cards.TryCast(0, "french_salute", Vector2.zero, w.Clock);

            Assert.Greater(enemy.StunUntil, w.Clock.Now, "目标应进入眩晕状态");
        }

        [Test]
        public void 意面打滑降低移速()
        {
            var w = NewWorld(28, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 1000;
            var enemy = w.Combat.Spawn("rifle", 1, Vector2.zero);
            w.Cards.TryCast(0, "pasta_slip", Vector2.zero, w.Clock);

            Assert.IsTrue(enemy.IsSlowed(w.Clock), "目标应处于减速状态");
            Assert.Less(enemy.CurrentSpeed(w.Clock), enemy.Def.speed, "减速后速度应更低");
        }

        [Test]
        public void 紧急维修恢复建筑生命()
        {
            var w = NewWorld(29, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 1000;
            var bunker = w.Combat.Spawn("bunker", 0, Vector2.zero);
            bunker.ApplyDamage(bunker.MaxHp * 0.8f);
            var hpBefore = bunker.Hp;

            w.Cards.TryCast(0, "emergency_repair", Vector2.zero, w.Clock);

            Assert.Greater(bunker.Hp, hpBefore, "建筑应被修复");
        }

        [Test]
        public void 乌龙炮火可造成伤害()
        {
            var w = NewWorld(30, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 5000;
            var enemy = w.Combat.Spawn("rifle", 1, Vector2.zero);
            var hpBefore = enemy.Hp;

            bool cast = w.Cards.TryCast(0, "mis_fire", Vector2.zero, w.Clock);
            Assert.IsTrue(cast);

            // 未误伤时敌方应受伤；误伤时己方受伤
            Assert.That(enemy.Hp < hpBefore || w.Combat.CountAlive(0) < 1,
                "乌龙炮火应造成伤害（敌方或误伤己方）");
        }

        [Test]
        public void 卡牌触发事件()
        {
            var w = NewWorld(31, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 1000;
            bool fired = false;
            EventBus.Subscribe<CardActivated>(_ => fired = true);
            w.Cards.TryCast(0, "french_salute", Vector2.zero, w.Clock);
            Assert.IsTrue(fired);
        }

        [Test]
        public void 红茶时间真实降低受到伤害()
        {
            var w = NewWorld(32, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 1000;
            var defender = w.Combat.Spawn("tank", 0, Vector2.zero);
            var attacker = w.Combat.Spawn("tank", 1, new Vector2(5, 0));

            float beforePlain = defender.Hp;
            w.Combat.PerformAttack(attacker, defender, w.Clock);
            float plainDmg = beforePlain - defender.Hp;

            Assert.IsTrue(w.Cards.TryCast(0, "tea_time", Vector2.zero, w.Clock));
            float beforeBuffed = defender.Hp;
            w.Combat.PerformAttack(attacker, defender, w.Clock);
            float buffedDmg = beforeBuffed - defender.Hp;

            Assert.Less(buffedDmg, plainDmg * 0.75f, "红茶时间护甲加成应显著降低实受伤害");
        }

        [Test]
        public void 黑市三档情报指令执行与私有视图裁剪换边盲测()
        {
            var w = NewWorld(33, (0, "china"), (1, "italy"));
            w.Combat.Spawn("rifle", 0, new Vector2(-40, -40));
            w.Combat.Spawn("tank", 1, new Vector2(40, 40));
            w.Economy.TacticalPoints[0] = 2000;
            w.Economy.TacticalPoints[1] = 2000;
            var exec = new GlobalFire.Net.CommandExecutor(w);

            // 玩家0购买热力图(300)、间谍卫星(600)
            Assert.IsTrue(exec.Execute(new GlobalFire.Net.PlayerCommand { Kind = GlobalFire.Net.CommandKind.Card, PlayerId = 0, StrA = "heat_scan" }));
            Assert.AreEqual(1700, w.Economy.TacticalPoints[0]);
            Assert.IsTrue(exec.Execute(new GlobalFire.Net.PlayerCommand { Kind = GlobalFire.Net.CommandKind.Card, PlayerId = 0, StrA = "spy_satellite" }));
            Assert.AreEqual(1100, w.Economy.TacticalPoints[0]);

            var f0 = new GlobalFire.Presentation.PresentationFrame();
            var f1 = new GlobalFire.Presentation.PresentationFrame();
            f0.Capture(w, 0);
            f1.Capture(w, 1);

            Assert.AreEqual("spy_satellite", f0.ActiveIntelCardId);
            Assert.IsTrue(f0.ActiveIntelVerified);
            Assert.Greater(f0.IntelBlips.Count, 0);
            Assert.IsNull(f1.ActiveIntelCardId, "玩家1视图绝不能收到玩家0的黑市情报");
            Assert.AreEqual(0, f1.IntelBlips.Count);

            // 换边：玩家1购买上帝视角(1000)
            Assert.IsTrue(exec.Execute(new GlobalFire.Net.PlayerCommand { Kind = GlobalFire.Net.CommandKind.Card, PlayerId = 1, StrA = "god_view" }));
            Assert.AreEqual(1000, w.Economy.TacticalPoints[1]);
            f1.Capture(w, 1);
            Assert.AreEqual("god_view", f1.ActiveIntelCardId);
            Assert.IsTrue(f1.ActiveIntelVerified);
            Assert.Greater(f1.IntelBlips.Count, 0);
        }
    }
}
