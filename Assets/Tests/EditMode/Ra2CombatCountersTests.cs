using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-08：classic_ra2 战斗。护甲×弹头矩阵结算与典型克制、工程师占领/修理建筑、谭雅 C4 爆破，以及原创模式战斗不变。
    /// </summary>
    public class Ra2CombatCountersTests : GameTestBase
    {
        static Vector2 P0 => MapBuilder.PlayerSpawn(0);

        GameWorld NewWorld(ulong seed, string mode = GameModeIds.ClassicRa2)
        {
            var w = new GameWorld(Data, seed, mode);
            bool classic = mode == GameModeIds.ClassicRa2;
            w.AddPlayer(0, classic ? "allies" : "russia", "P0");
            w.AddPlayer(1, classic ? "soviets" : "italy", "P1");
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));
            w.Combat.Spawn("hq", 0, new Vector2(-600f, -900f));
            return w;
        }

        float Mult(string warhead, string armor)
        {
            Assert.IsTrue(Data.Counters.TryClassic(warhead, armor, out var m), $"{warhead}×{armor}");
            return m;
        }

        [Test]
        public void 经典矩阵已加载()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.IsNotNull(Data.Counters.classic);
            foreach (var wh in new[] { "SA", "AP", "HE", "Flak", "Prism", "Tesla" })
                Assert.IsTrue(Data.Counters.classic.ContainsKey(wh), wh);
            Assert.AreEqual(Data.Units["ra2_rhino"].warhead, "AP");
            Assert.AreEqual(Data.Units["ra2_gi"].ra2Armor, "none");
            Assert.AreEqual("capture", Data.Units["ra2_allied_engineer"].ability);
            Assert.AreEqual("c4", Data.Units["ra2_tanya"].ability);
        }

        [Test]
        public void 典型克制关系按经典矩阵结算()
        {
            var w = NewWorld(1);
            var rhino = w.Combat.Spawn("ra2_rhino", 1, Vector2.zero);
            var conscript = w.Combat.Spawn("ra2_conscript", 1, Vector2.zero);
            var grizzly = w.Combat.Spawn("ra2_grizzly", 0, Vector2.zero);
            var gi = w.Combat.Spawn("ra2_gi", 0, Vector2.zero);
            var v3 = w.Combat.Spawn("ra2_v3", 1, Vector2.zero);
            var plant = w.Combat.Spawn("ra2_allied_power_plant", 0, Vector2.zero);

            Assert.AreEqual(rhino.Def.damage * Mult("AP", "heavy"), w.Combat.ComputeDamage(rhino, grizzly), 1e-3f);
            Assert.AreEqual(rhino.Def.damage * Mult("AP", "none"), w.Combat.ComputeDamage(rhino, gi), 1e-3f);
            Assert.AreEqual(conscript.Def.damage * Mult("SA", "none"), w.Combat.ComputeDamage(conscript, gi), 1e-3f);
            Assert.AreEqual(conscript.Def.damage * Mult("SA", "heavy"), w.Combat.ComputeDamage(conscript, grizzly), 1e-3f);

            // 穿甲弹克坦克、轻武器克步兵、高爆克建筑
            Assert.Greater(Mult("AP", "heavy"), Mult("SA", "heavy"));
            Assert.Greater(Mult("SA", "none"), Mult("AP", "none"));
            Assert.Greater(w.Combat.ComputeDamage(v3, plant) / v3.Def.damage,
                w.Combat.ComputeDamage(rhino, plant) / rhino.Def.damage, "HE 对建筑优于 AP");
            Assert.Greater(w.Combat.CounterMultiplier(conscript.Def, gi.Def), w.Combat.CounterMultiplier(conscript.Def, grizzly.Def));
        }

        [Test]
        public void 原创模式沿用旧克制矩阵()
        {
            var w = NewWorld(2, GameModeIds.GlobalFireOriginal);
            Assert.IsFalse(w.Combat.ClassicCountersEnabled);
            var rhino = w.Combat.Spawn("ra2_rhino", 1, Vector2.zero);
            var grizzly = w.Combat.Spawn("ra2_grizzly", 0, Vector2.zero);
            Assert.AreEqual(rhino.Def.damage * Data.Counters.Multiplier(rhino.Def.Weapon, grizzly.Def.ArmorType),
                w.Combat.ComputeDamage(rhino, grizzly), 1e-3f);
            var tank = w.Combat.Spawn("tank", 1, Vector2.zero);
            var rifle = w.Combat.Spawn("rifle", 0, Vector2.zero);
            Assert.AreEqual(tank.Def.damage * Data.Counters.Multiplier(WeaponType.AP, ArmorType.Light),
                w.Combat.ComputeDamage(tank, rifle), 1e-3f);
        }

        [Test]
        public void 经典模式旧单位缺少红警2字段时回退旧矩阵()
        {
            var w = NewWorld(3);
            var tank = w.Combat.Spawn("tank", 1, Vector2.zero);
            var rifle = w.Combat.Spawn("rifle", 0, Vector2.zero);
            Assert.AreEqual(tank.Def.damage * Data.Counters.Multiplier(WeaponType.AP, ArmorType.Light),
                w.Combat.ComputeDamage(tank, rifle), 1e-3f);
        }

        [Test]
        public void 工程师占领敌方建筑()
        {
            var w = NewWorld(4);
            var barracks = w.Combat.Spawn("ra2_soviet_barracks", 1, P0 + new Vector2(80f, 0f));
            var eng = w.Combat.Spawn("ra2_allied_engineer", 0, P0);
            var exec = new CommandExecutor(w);
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Move, PlayerId = 0, IntA = eng.Id, StrA = "atk:" + barracks.Id }));
            for (int i = 0; i < 600 && barracks.OwnerId != 0; i++) w.Step();
            Assert.AreEqual(0, barracks.OwnerId, "工程师应占领敌方兵营");
            Assert.IsFalse(barracks.IsDead);
            Assert.IsTrue(eng.IsDead, "工程师进入建筑后消耗");
            w.Step();
            Assert.AreEqual(Data.Power.Find("ra2_soviet_barracks").powerDrain, w.Power.Get(0).Drain, "占领后耗电计入新主人");
            Assert.AreEqual(0, w.Power.Get(1).Drain);
        }

        [Test]
        public void 工程师修满己方受损建筑()
        {
            var w = NewWorld(5);
            var plant = w.Combat.Spawn("ra2_allied_power_plant", 0, P0 + new Vector2(60f, 0f));
            plant.ApplyDamage(plant.MaxHp * 0.6f);
            var eng = w.Combat.Spawn("ra2_allied_engineer", 0, P0);
            eng.TargetUnitId = plant.Id;
            eng.HasMoveOrder = true;
            for (int i = 0; i < 600 && !eng.IsDead; i++) w.Step();
            Assert.AreEqual(plant.MaxHp, plant.Hp, 0.01f);
            Assert.AreEqual(0, plant.OwnerId);
        }

        [Test]
        public void 谭雅按指令C4爆破建筑_自动索敌不爆破()
        {
            var w = NewWorld(6);
            var target = w.Combat.Spawn("ra2_soviet_war_factory", 1, P0 + new Vector2(90f, 0f));
            var tanya = w.Combat.Spawn("ra2_tanya", 0, P0);
            var exec = new CommandExecutor(w);
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Move, PlayerId = 0, IntA = tanya.Id, StrA = "atk:" + target.Id }));
            for (int i = 0; i < 600 && !target.IsDead; i++) w.Step();
            Assert.IsTrue(target.IsDead, "谭雅应 C4 爆破战车工厂");
            Assert.IsFalse(tanya.IsDead);

            var w2 = NewWorld(7);
            var b2 = w2.Combat.Spawn("ra2_soviet_war_factory", 1, P0 + new Vector2(30f, 0f));
            w2.Combat.Spawn("ra2_tanya", 0, P0);
            for (int i = 0; i < 10; i++) w2.Step();
            Assert.IsFalse(b2.IsDead, "无显式攻击指令时不触发 C4");
            Assert.Greater(b2.Hp, b2.MaxHp * 0.5f);
        }

        [Test]
        public void 原创模式工程师不占领()
        {
            var w = NewWorld(8, GameModeIds.GlobalFireOriginal);
            var bunker = w.Combat.Spawn("bunker", 1, P0 + new Vector2(60f, 0f));
            bunker.StunUntil = float.MaxValue;
            var eng = w.Combat.Spawn("ra2_allied_engineer", 0, P0);
            eng.TargetUnitId = bunker.Id;
            eng.HasMoveOrder = true;
            for (int i = 0; i < 300; i++) w.Step();
            Assert.AreEqual(1, bunker.OwnerId);
        }
    }
}
