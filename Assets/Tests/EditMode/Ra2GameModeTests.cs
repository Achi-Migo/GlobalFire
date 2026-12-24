using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-01：数据驱动的对局模式开关。classic_ra2（Phase 1 默认）禁用卡牌/情报/信标计分/8 国技能；
    /// globalfire_original 保持原创玩法基线行为。
    /// </summary>
    public class Ra2GameModeTests : GameTestBase
    {
        GameWorld NewModeWorld(ulong seed, string mode)
        {
            var w = new GameWorld(Data, seed, mode);
            w.AddPlayer(0, "russia", "P0");
            w.AddPlayer(1, "italy", "P1");
            return w;
        }

        [Test]
        public void 模式表加载且默认为经典红警2()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.AreEqual(GameModeIds.ClassicRa2, Data.DefaultGameModeId);
            Assert.IsTrue(Data.GameModes.ContainsKey(GameModeIds.ClassicRa2));
            Assert.IsTrue(Data.GameModes.ContainsKey(GameModeIds.GlobalFireOriginal));
            Assert.AreEqual(GameModeIds.ClassicRa2, Data.ResolveGameMode(null).id);
            Assert.AreEqual(GameModeIds.ClassicRa2, Data.ResolveGameMode("no_such_mode").id);
            Assert.AreEqual(GameModeIds.ClassicRa2, new MatchHandshake().Normalized().GameModeId);
        }

        [Test]
        public void 旧构造函数保持原创模式()
        {
            var w = new GameWorld(Data, 1UL);
            Assert.AreEqual(GameModeIds.GlobalFireOriginal, w.GameModeId);
        }

        [Test]
        public void 经典模式禁用卡牌()
        {
            var classic = NewModeWorld(25, GameModeIds.ClassicRa2);
            classic.Economy.TacticalPoints[0] = 1000;
            Assert.IsFalse(classic.Cards.TryCast(0, "french_salute", Vector2.zero, classic.Clock));
            Assert.AreEqual(1000, classic.Economy.TacticalPoints[0], "经典模式不得扣除战术点");

            var original = NewModeWorld(25, GameModeIds.GlobalFireOriginal);
            original.Economy.TacticalPoints[0] = 1000;
            Assert.IsTrue(original.Cards.TryCast(0, "french_salute", Vector2.zero, original.Clock));
        }

        [Test]
        public void 经典模式禁用情报购买()
        {
            var classic = NewModeWorld(31, GameModeIds.ClassicRa2);
            classic.Economy.TacticalPoints[0] = 10000;
            classic.Economy.Resources[0] = 10000;
            Assert.IsFalse(classic.Intel.TryPurchase(0, "heat_scan", classic.Economy, classic.Clock));
            Assert.IsNull(classic.Intel.Purchase(0, 1, classic.Clock));

            var original = NewModeWorld(31, GameModeIds.GlobalFireOriginal);
            original.Economy.TacticalPoints[0] = 10000;
            original.Economy.Resources[0] = 10000;
            Assert.IsTrue(original.Intel.TryPurchase(0, "heat_scan", original.Economy, original.Clock));
        }

        [Test]
        public void 经典模式信标不计分()
        {
            foreach (var mode in new[] { GameModeIds.ClassicRa2, GameModeIds.GlobalFireOriginal })
            {
                EventBus.Clear();
                var w = NewModeWorld(13, mode);
                MapBuilder.Build(w);
                w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
                w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
                var beacon = w.Economy.FindPoint(StructureKind.Beacon);
                var holder = w.Combat.Spawn("rifle", 0, beacon.Position);
                holder.StunUntil = float.MaxValue;
                for (int i = 0; i < 200 && beacon.OwnerId != 0; i++) w.Step();
                Assert.AreEqual(0, beacon.OwnerId, mode);
                var before = w.Economy.Score[0];
                Advance(w, 100);
                if (mode == GameModeIds.ClassicRa2)
                    Assert.AreEqual(before, w.Economy.Score[0], "经典模式信标不得计分");
                else
                    Assert.Greater(w.Economy.Score[0], before, "原创模式信标应持续计分");
            }
        }

        [Test]
        public void 经典模式不生效八国被动与主动技能()
        {
            var classic = NewModeWorld(7, GameModeIds.ClassicRa2);
            var p = classic.FindPlayer(0);
            Assert.AreEqual(0f, p.HpBonus);
            Assert.AreEqual(Data.Gameplay.defaultUnitCap, p.UnitCap);
            Assert.AreEqual(0, classic.Combat.PlayerFactions.Count, "经典模式不注册阵营被动");
            Assert.IsFalse(classic.TriggerActiveSkill(0, Vector2.zero));
            foreach (var def in Data.Units.Values)
                Assert.AreEqual(def.cost, classic.GetUnitCost(0, def), def.id);

            var original = NewModeWorld(7, GameModeIds.GlobalFireOriginal);
            var russia = Data.Faction("russia");
            Assert.AreEqual(russia.hpBonus, original.FindPlayer(0).HpBonus);
            Assert.AreEqual(Data.Gameplay.defaultUnitCap + russia.unitCapBonus, original.FindPlayer(0).UnitCap);
            Assert.AreEqual(2, original.Combat.PlayerFactions.Count);
        }

        [Test]
        public void 模式进入快照与校验和()
        {
            var classic = NewModeWorld(99, GameModeIds.ClassicRa2);
            var original = NewModeWorld(99, GameModeIds.GlobalFireOriginal);
            Assert.AreNotEqual(WorldChecksum.Compute(classic), WorldChecksum.Compute(original));

            var restored = WorldSnapshot.FromBytes(WorldSnapshot.Capture(classic).ToBytes()).Restore(Data);
            Assert.AreEqual(GameModeIds.ClassicRa2, restored.GameModeId);
            Assert.IsFalse(restored.Cards.Enabled);
            Assert.AreEqual(WorldChecksum.Compute(classic), WorldChecksum.Compute(restored));
        }

        [Test]
        public void 握手比较包含模式()
        {
            var a = new MatchHandshake { Seed = 5, P0FactionId = "russia", P1FactionId = "italy", MapId = "m", WeatherId = "w", SimHz = 10, GameModeId = GameModeIds.ClassicRa2 };
            var b = a;
            b.GameModeId = GameModeIds.GlobalFireOriginal;
            Assert.AreNotEqual(a, b);
        }
    }
}
