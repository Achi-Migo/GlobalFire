using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-04：红警2 经典矿区闭环。采矿入账、宝石倍率、矿石再生、精炼厂赠车与采矿车全灭补车、快照/校验和。
    /// 精炼厂单位定义在 GF-P1-05 落地前由测试按 gameplay.json refineryDefIds 克隆现有建筑定义临时注入。
    /// </summary>
    public class Ra2OreEconomyTests : GameTestBase
    {
        string RefineryId => Data.Gameplay.refineryDefIds[0];

        GameWorld NewWorld(ulong seed, string mode = GameModeIds.ClassicRa2)
        {
            if (!Data.Units.ContainsKey(RefineryId))
            {
                var def = JsonUtility.FromJson<UnitDef>(JsonUtility.ToJson(Data.Units["hq"]));
                def.id = RefineryId;
                Data.Units[RefineryId] = def;
            }
            var w = new GameWorld(Data, seed, mode);
            w.AddPlayer(0, "russia", "P0");
            w.AddPlayer(1, "italy", "P1");
            w.Combat.Spawn("hq", 1, new Vector2(600f, 600f));
            return w;
        }

        int Harvesters(GameWorld w, int owner)
        {
            int n = 0;
            foreach (var u in w.Combat.AliveUnits)
                if (!u.IsDead && u.OwnerId == owner && u.DefId == Data.Gameplay.harvesterDefId) n++;
            return n;
        }

        [Test]
        public void 采矿车采矿返回精炼厂入账()
        {
            var w = NewWorld(1);
            w.Combat.Spawn(RefineryId, 0, Vector2.zero);
            var cell = w.Ore.AddCell(new Vector2(60f, 0f), gem: false);
            int start = w.Economy.Resources[0];
            w.Step();
            Assert.AreEqual(Data.Gameplay.freeHarvesterPerRefinery, Harvesters(w, 0), "精炼厂建成应赠送采矿车");
            for (int i = 0; i < 3000 && w.Economy.Resources[0] < start + Data.Gameplay.harvesterCapacity; i++) w.Step();
            Assert.AreEqual(start + Data.Gameplay.harvesterCapacity, w.Economy.Resources[0], "满载一车矿石应入账 harvesterCapacity");
            Assert.Less(cell.Amount, cell.Capacity, "矿点矿量应减少");
        }

        [Test]
        public void 宝石矿按倍率计价()
        {
            var w = NewWorld(2);
            w.Combat.Spawn(RefineryId, 0, Vector2.zero);
            var gem = w.Ore.AddCell(new Vector2(60f, 0f), gem: true);
            int start = w.Economy.Resources[0];
            for (int i = 0; i < 3000 && w.Economy.Resources[0] < start + Data.Gameplay.harvesterCapacity; i++) w.Step();
            int gained = w.Economy.Resources[0] - start;
            Assert.AreEqual(Data.Gameplay.harvesterCapacity, gained);
            int taken = gem.Capacity - gem.Amount;
            Assert.AreEqual(gained, Mathf.RoundToInt(taken * Data.Gameplay.gemValueMultiplier), "宝石按 gemValueMultiplier 计价");
            Assert.Less(taken, gained);
        }

        [Test]
        public void 矿石按数据速率再生且不超过容量()
        {
            var w = NewWorld(3);
            var cell = w.Ore.AddCell(new Vector2(10f, 10f), gem: false);
            w.Ore.Take(cell, 100);
            int before = cell.Amount;
            int ticks = 100;
            for (int i = 0; i < ticks; i++) w.Ore.Tick(w.Clock.FixedStep);
            float expected = Data.Gameplay.oreRegenPerSecond * ticks * w.Clock.FixedStep;
            Assert.AreEqual(before + expected, cell.Amount, 1.01f);
            for (int i = 0; i < 100000 && cell.Amount < cell.Capacity; i++) w.Ore.Tick(w.Clock.FixedStep);
            Assert.AreEqual(cell.Capacity, cell.Amount);
            w.Ore.Tick(w.Clock.FixedStep);
            Assert.AreEqual(cell.Capacity, cell.Amount, "满矿不得溢出");
        }

        [Test]
        public void 采矿车被毁后精炼厂按延迟补车()
        {
            var w = NewWorld(4);
            w.Combat.Spawn(RefineryId, 0, Vector2.zero);
            w.Step();
            Assert.AreEqual(1, Harvesters(w, 0));
            foreach (var u in w.Combat.AliveUnits)
                if (u.OwnerId == 0 && u.DefId == Data.Gameplay.harvesterDefId) u.ApplyDamage(u.Hp + 1f);
            w.Step();
            Assert.AreEqual(0, Harvesters(w, 0));
            int delayTicks = Mathf.CeilToInt(Data.Gameplay.harvesterReplaceDelay / w.Clock.FixedStep);
            for (int i = 0; i < delayTicks - 5; i++) w.Step();
            Assert.AreEqual(0, Harvesters(w, 0), "延迟未到不得补车");
            for (int i = 0; i < 10; i++) w.Step();
            Assert.AreEqual(1, Harvesters(w, 0), "延迟后精炼厂补充一台采矿车");
        }

        [Test]
        public void 矿区状态进入快照与校验和()
        {
            var w = NewWorld(5);
            w.Combat.Spawn(RefineryId, 0, Vector2.zero);
            w.Ore.AddCell(new Vector2(60f, 0f), gem: false);
            w.Ore.AddCell(new Vector2(-60f, 0f), gem: true);
            for (int i = 0; i < 120; i++) w.Step();
            var restored = WorldSnapshot.FromBytes(WorldSnapshot.Capture(w).ToBytes()).Restore(Data);
            Assert.AreEqual(WorldChecksum.Compute(w), WorldChecksum.Compute(restored));
            for (int i = 0; i < 200; i++) { w.Step(); restored.Step(); }
            Assert.AreEqual(WorldChecksum.Compute(w), WorldChecksum.Compute(restored), "恢复后继续推进应保持一致");
            Assert.AreEqual(w.Economy.Resources[0], restored.Economy.Resources[0]);
        }

        [Test]
        public void 经典地图生成对称矿区_原创模式不生成()
        {
            var classic = NewWorld(6);
            MapBuilder.Build(classic);
            Assert.Greater(classic.Ore.Cells.Count, 0);
            foreach (var c in classic.Ore.Cells)
            {
                bool mirrored = false;
                foreach (var d in classic.Ore.Cells)
                    if (d.IsGem == c.IsGem && (d.Position + c.Position).sqrMagnitude < 0.01f) mirrored = true;
                Assert.IsTrue(mirrored, $"矿点 {c.Position} 缺少 180° 对称点");
            }

            var original = NewWorld(6, GameModeIds.GlobalFireOriginal);
            MapBuilder.Build(original);
            Assert.AreEqual(0, original.Ore.Cells.Count);
            original.Combat.Spawn(RefineryId, 0, Vector2.zero);
            original.Step();
            Assert.AreEqual(0, Harvesters(original, 0), "原创模式不赠送采矿车");
        }
    }
}
