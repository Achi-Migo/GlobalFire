using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>建筑维修与出售：权威指令、扣费回血、禁售主基地、禁修/禁售敌方建筑。</summary>
    public class RepairSellTests : GameTestBase
    {
        GameWorld ReadyWorld(ulong seed)
        {
            var w = NewWorld(seed, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            w.Economy.Resources[0] = 2000;
            w.Economy.Resources[1] = 2000;
            return w;
        }

        [Test]
        public void 维修受损建筑会回血并按数据表扣费()
        {
            var w = ReadyWorld(901);
            var bunker = w.Combat.Spawn("bunker", 0, MapBuilder.PlayerHq(0) + new Vector2(40f, 0f));
            bunker.SetHpForTest(1000f);
            Assert.IsTrue(w.ToggleRepair(0, bunker.Id));
            Assert.IsTrue(bunker.Repairing);

            int creditsBefore = w.Economy.Resources[0];
            float hpBefore = bunker.Hp;
            w.Step();

            Assert.Greater(bunker.Hp, hpBefore, "维修 tick 应回复生命");
            float healed = bunker.Hp - hpBefore;
            float expectedHeal = Mathf.Min(bunker.MaxHp - hpBefore, Data.Gameplay.repairHpPerSecond * w.Clock.FixedStep);
            Assert.AreEqual(expectedHeal, healed, 0.05f);
            int spent = creditsBefore - w.Economy.Resources[0];
            Assert.GreaterOrEqual(spent, 0, "维修不应凭空增加资金");
            Assert.Greater(spent + bunker.RepairCostAccum, 0f, "维修应按 repairCostPerHp 记账扣费");
        }

        [Test]
        public void 满血建筑无法进入维修且维修中满血会停止()
        {
            var w = ReadyWorld(902);
            var bunker = w.Combat.Spawn("bunker", 0, MapBuilder.PlayerHq(0) + new Vector2(40f, 0f));
            Assert.IsFalse(w.ToggleRepair(0, bunker.Id), "满血建筑不应开始维修");
            Assert.IsFalse(bunker.Repairing);

            bunker.SetHpForTest(bunker.MaxHp - 4f);
            Assert.IsTrue(w.ToggleRepair(0, bunker.Id));
            Advance(w, 8);
            Assert.AreEqual(bunker.MaxHp, bunker.Hp, 0.05f);
            Assert.IsFalse(bunker.Repairing, "回满后应自动停止维修");
        }

        [Test]
        public void 出售己方地堡按造价比例返还且主基地不可出售()
        {
            var w = ReadyWorld(903);
            var hq = FindOwned(w, 0, "hq");
            var bunker = w.Combat.Spawn("bunker", 0, MapBuilder.PlayerHq(0) + new Vector2(40f, 0f));
            int creditsBefore = w.Economy.Resources[0];
            int expectRefund = Mathf.RoundToInt(bunker.Def.cost * Data.Gameplay.sellRefundRatio);

            Assert.IsFalse(w.SellBuilding(0, hq.Id), "主基地不可出售");
            Assert.IsFalse(hq.IsDead);

            Assert.IsTrue(w.SellBuilding(0, bunker.Id));
            Assert.IsTrue(bunker.IsDead);
            Assert.AreEqual(creditsBefore + expectRefund, w.Economy.Resources[0]);
        }

        [Test]
        public void 禁止维修或出售敌方建筑()
        {
            var w = ReadyWorld(904);
            var enemyBunker = w.Combat.Spawn("bunker", 1, MapBuilder.PlayerHq(1) + new Vector2(40f, 0f));
            enemyBunker.SetHpForTest(800f);
            var enemyHq = FindOwned(w, 1, "hq");

            Assert.IsFalse(w.ToggleRepair(0, enemyBunker.Id));
            Assert.IsFalse(enemyBunker.Repairing);
            Assert.IsFalse(w.SellBuilding(0, enemyBunker.Id));
            Assert.IsFalse(enemyBunker.IsDead);
            Assert.IsFalse(w.SellBuilding(0, enemyHq.Id));
            Assert.IsFalse(enemyHq.IsDead);
        }

        [Test]
        public void 维修与出售指令走CommandExecutor权威路径()
        {
            var w = ReadyWorld(905);
            var bunker = w.Combat.Spawn("bunker", 0, MapBuilder.PlayerHq(0) + new Vector2(40f, 0f));
            bunker.SetHpForTest(900f);
            var exec = new CommandExecutor(w);

            Assert.IsTrue(exec.Execute(new PlayerCommand
            {
                Kind = CommandKind.Repair,
                PlayerId = 0,
                IntA = bunker.Id
            }));
            Assert.IsTrue(bunker.Repairing);

            int creditsBefore = w.Economy.Resources[0];
            Assert.IsTrue(exec.Execute(new PlayerCommand
            {
                Kind = CommandKind.Sell,
                PlayerId = 0,
                IntA = bunker.Id
            }));
            Assert.IsTrue(bunker.IsDead);
            Assert.Greater(w.Economy.Resources[0], creditsBefore);

            var hq = FindOwned(w, 0, "hq");
            Assert.IsFalse(exec.Execute(new PlayerCommand
            {
                Kind = CommandKind.Sell,
                PlayerId = 0,
                IntA = hq.Id
            }));
        }

        [Test]
        public void 维修状态进入校验和与快照往返()
        {
            var w = ReadyWorld(906);
            var bunker = w.Combat.Spawn("bunker", 0, MapBuilder.PlayerHq(0) + new Vector2(40f, 0f));
            bunker.SetHpForTest(1100f);
            Assert.IsTrue(w.ToggleRepair(0, bunker.Id));
            w.Step();

            uint before = WorldChecksum.Compute(w);
            var snap = WorldSnapshot.Capture(w);
            var restored = WorldSnapshot.FromBytes(snap.ToBytes()).Restore(Data);
            Assert.AreEqual(before, WorldChecksum.Compute(restored));

            UnitRuntime restoredBunker = null;
            foreach (var u in restored.Combat.Units)
                if (u.Id == bunker.Id) restoredBunker = u;
            Assert.IsNotNull(restoredBunker);
            Assert.AreEqual(bunker.Repairing, restoredBunker.Repairing);
            Assert.AreEqual(bunker.RepairCostAccum, restoredBunker.RepairCostAccum, 0.0001f);
            Assert.AreEqual(bunker.Hp, restoredBunker.Hp, 0.001f);
        }

        static UnitRuntime FindOwned(GameWorld w, int ownerId, string defId)
        {
            foreach (var u in w.Combat.Units)
                if (!u.IsDead && u.OwnerId == ownerId && u.DefId == defId) return u;
            throw new AssertionException($"缺少 {ownerId} 的 {defId}");
        }
    }
}
