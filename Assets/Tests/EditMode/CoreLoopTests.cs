using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Economy;

namespace GlobalFire.Tests
{
    /// <summary>核心循环：采矿闭环、造兵、移动、攻击摧毁。</summary>
    public class CoreLoopTests : GameTestBase
    {
        [Test]
        public void 矿车完整闭环_采满并返还资源()
        {
            var w = NewWorld(1, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var rig = w.Economy.FindPoint(StructureKind.OilRig);
            Assert.IsNotNull(rig, "地图应包含超级油井");

            var refinery = new Vector2(-60, -700);
            var miner = w.Combat.Spawn("miner", 0, rig.Position);
            miner.State = UnitState.Mining;

            int lastRes = w.Economy.Resources[0];
            int deliveries = 0;
            int carryPeak = 0;

            for (int i = 0; i < 1200; i++)
            {
                w.UpdateMiner(miner, rig, refinery);
                w.Step();

                if (miner.CarryAmount > carryPeak) carryPeak = miner.CarryAmount;

                // 资源在卸货时增加，视为一次交付
                if (w.Economy.Resources[0] > lastRes)
                {
                    deliveries++;
                    lastRes = w.Economy.Resources[0];
                }
            }

            Assert.GreaterOrEqual(carryPeak, 20, $"应采满一仓，实际峰值 {carryPeak}");
            Assert.GreaterOrEqual(deliveries, 2, $"应至少完成 2 次卸货，实际 {deliveries}");
            Assert.Greater(w.Economy.Resources[0], 800, "资源应增长");
        }

        [Test]
        public void 造兵成功并扣费()
        {
            var w = NewWorld(2, (0, "china"), (1, "italy"));
            var before = w.Economy.Resources[0];
            var u = w.TrainUnit(0, "rifle", Vector2.zero);
            Assert.IsNotNull(u);
            Assert.Less(w.Economy.Resources[0], before);
        }

        [Test]
        public void 资源不足造兵被拒绝()
        {
            var w = NewWorld(3, (0, "china"), (1, "italy"));
            w.Economy.Resources[0] = 10;
            Assert.IsNull(w.TrainUnit(0, "tank", Vector2.zero));
        }

        [Test]
        public void 攻击可击杀目标并触发死亡事件()
        {
            var w = NewWorld(4, (0, "china"), (1, "italy"));
            int died = 0;
            EventBus.Subscribe<UnitDied>(_ => died++);

            var attacker = w.Combat.Spawn("tank", 0, Vector2.zero);
            var victim = w.Combat.Spawn("rifle", 1, new Vector2(8, 0));

            for (int i = 0; i < 400 && !victim.IsDead; i++) w.Step();

            Assert.IsTrue(victim.IsDead, "目标应被击杀");
            Assert.Greater(died, 0, "应触发 UnitDied 事件");
        }

        [Test]
        public void 克制关系影响实际伤害()
        {
            var w = NewWorld(5, (0, "china"), (1, "italy"));
            var tankA = w.Combat.Spawn("tank", 0, Vector2.zero);
            var tankB = w.Combat.Spawn("tank", 1, Vector2.one);
            var rifle = w.Combat.Spawn("rifle", 0, Vector2.zero);

            var apDmg = w.Combat.ComputeDamage(tankA, tankB);
            var rifleDmg = w.Combat.ComputeDamage(rifle, tankB);

            Assert.Greater(apDmg, rifleDmg, $"AP({apDmg}) 应优于步枪({rifleDmg}) 打中甲");
        }

        [Test]
        public void 建造建筑进入建筑状态()
        {
            var w = NewWorld(6, (0, "china"), (1, "italy"));
            w.Economy.Resources[0] = 2000;
            var bunker = w.BuildStructure(0, "bunker", Vector2.zero);
            Assert.IsNotNull(bunker);
            Assert.IsTrue(bunker.IsBuilding, "地堡应被识别为建筑");
        }

        [Test]
        public void 移动指令可到达目标点()
        {
            // 单方世界：无敌人则不会触发索敌干扰
            var w = NewWorld(7, (0, "china"));
            var u = w.Combat.Spawn("rifle", 0, Vector2.zero);
            u.HasMoveOrder = true;
            u.MoveTarget = new Vector2(0, 20);

            for (int i = 0; i < 300; i++)
            {
                w.Step();
                if (!u.HasMoveOrder) break;
            }

            Assert.LessOrEqual((u.Position - new Vector2(0, 20)).magnitude, 3f,
                $"单位应到达目标，实际在 {u.Position}");
        }

        [Test]
        public void 矿车卸货后返回矿区继续二次采集()
        {
            var w = NewWorld(8, (0, "china"));
            var mine = new CapturePoint { Id = 99, Kind = StructureKind.Expansion, Position = new Vector2(0, 25), CaptureRadius = 10f };
            var refinery = Vector2.zero;
            var miner = w.Combat.Spawn("miner", 0, mine.Position);
            miner.State = UnitState.Mining;

            int deliveries = 0;
            int lastRes = w.Economy.Resources[0];
            bool sawReturnToMine = false;

            for (int i = 0; i < 600; i++)
            {
                w.UpdateMiner(miner, mine, refinery);
                if (miner.State == UnitState.MoveToMine) sawReturnToMine = true;
                w.Step();
                if (w.Economy.Resources[0] > lastRes)
                {
                    deliveries++;
                    lastRes = w.Economy.Resources[0];
                }
            }

            Assert.IsTrue(sawReturnToMine, "卸货后应进入 MoveToMine 状态");
            Assert.GreaterOrEqual(deliveries, 2, $"应真实完成至少 2 次矿车卸货，实际 {deliveries}");
        }

        [Test]
        public void 人口上限时造兵不扣费()
        {
            var w = NewWorld(9, (0, "china"));
            w.Players[0].UnitCap = 1;
            Assert.IsNotNull(w.TrainUnit(0, "rifle", Vector2.zero));
            int before = w.Economy.Resources[0];

            var blocked = w.TrainUnit(0, "tank", Vector2.zero);
            Assert.IsNull(blocked, "达到人口上限应拒绝造兵");
            Assert.AreEqual(before, w.Economy.Resources[0], "拒绝造兵绝不能扣除玩家资源");
        }

        [Test]
        public void 移动时速度向量同步更新用于朝向()
        {
            var w = NewWorld(10, (0, "china"));
            var u = w.Combat.Spawn("tank", 0, Vector2.zero);
            u.HasMoveOrder = true;
            u.MoveTarget = new Vector2(0, 30);

            w.Step();
            Assert.Greater(u.Velocity.y, 0.5f, "向北移动时速度向量应指向 +Y");
            Assert.AreEqual(0f, u.Velocity.x, 0.01f);
        }

        [Test]
        public void 建造非法落位拦截且不扣费()
        {
            var w = NewWorld(11, (0, "china"), (1, "italy"));
            MapBuilder.BuildWithNav(w, out _);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Economy.Resources[0] = 2000;

            int before = w.Economy.Resources[0];
            Assert.IsNull(w.BuildStructure(0, "bunker", new Vector2(-260f, 260f)), "障碍内不得建造");
            Assert.IsNull(w.BuildStructure(0, "bunker", MapBuilder.PlayerHq(0)), "不得与主基地重叠");
            Assert.IsNull(w.BuildStructure(0, "bunker", new Vector2(MapBuilder.Half + 50f, 0f)), "越界不得建造");
            Assert.AreEqual(before, w.Economy.Resources[0], "非法落位绝对不能扣费");

            var okPos = new Vector2(-180f, -680f);
            var built = w.BuildStructure(0, "bunker", okPos);
            Assert.IsNotNull(built, "空旷合法位置应成功建造地堡");
            Assert.Less(w.Economy.Resources[0], before);
        }

        [Test]
        public void 中国阵营步兵享受批量生产百分之十五折扣()
        {
            var w = NewWorld(12, (0, "china"), (1, "italy"));
            var rifleDef = w.Data.Unit("rifle");
            var tankDef = w.Data.Unit("tank");

            int chinaBefore = w.Economy.Resources[0];
            Assert.IsNotNull(w.TrainUnit(0, "rifle", MapBuilder.PlayerSpawn(0)));
            int chinaSpent = chinaBefore - w.Economy.Resources[0];
            Assert.AreEqual(Mathf.RoundToInt(rifleDef.cost * 0.85f), chinaSpent, "中国步枪兵应享受 85 折");

            int italyBefore = w.Economy.Resources[1];
            Assert.IsNotNull(w.TrainUnit(1, "rifle", MapBuilder.PlayerSpawn(1)));
            Assert.AreEqual(rifleDef.cost, italyBefore - w.Economy.Resources[1], "意大利步枪兵应按原价扣费");

            int chinaTankBefore = w.Economy.Resources[0];
            Assert.IsNotNull(w.TrainUnit(0, "tank", MapBuilder.PlayerSpawn(0)));
            Assert.AreEqual(tankDef.cost, chinaTankBefore - w.Economy.Resources[0], "中国主战坦克不享受步兵折扣");
        }
    }
}
