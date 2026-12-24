using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Combat;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-14：classic_ra2 老兵晋升（经验/等级/伤害/护甲/射速/精英自愈）、履带碾压步兵、步兵驻军民用建筑，
    /// 以及原创模式不受影响、状态纳入快照与校验和。
    /// </summary>
    public class Ra2VeterancyCrushGarrisonTests : GameTestBase
    {
        GameWorld NewWorld(ulong seed, string mode = GameModeIds.ClassicRa2)
        {
            var w = new GameWorld(Data, seed, mode);
            bool classic = mode == GameModeIds.ClassicRa2;
            w.AddPlayer(0, classic ? "allies" : "russia", "P0");
            w.AddPlayer(1, classic ? "soviets" : "italy", "P1");
            w.Combat.Spawn("hq", 0, new Vector2(-600f, -900f));
            w.Combat.Spawn("hq", 1, new Vector2(600f, 900f));
            return w;
        }

        GameplaySettings G => Data.Gameplay;

        [Test]
        public void 数据字段已加载()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.IsTrue(Data.Units["ra2_rhino"].crusher);
            Assert.IsTrue(Data.Units["ra2_grizzly"].crusher);
            Assert.IsFalse(Data.Units["ra2_v3"].crusher);
            Assert.IsTrue(Data.Units["ra2_conscript"].crushable);
            Assert.IsFalse(Data.Units["ra2_rocketeer"].crushable, "飞行兵不可碾压");
            Assert.IsTrue(Data.Units["ra2_gi"].canGarrison);
            Assert.IsFalse(Data.Units["ra2_rhino"].canGarrison);
            var civ = Data.Buildings["ra2_civilian_building"];
            Assert.Greater(civ.garrisonCapacity, 0);
            Assert.IsTrue(civ.hiddenFromSidebar, "民用建筑不可建造");
            Assert.Greater(G.eliteXpRatio, G.veteranXpRatio);
            Assert.Greater(G.veteranDamageMultiplier, 1f);
            Assert.Less(G.eliteArmorMultiplier, 1f);
            Assert.Greater(G.crushRadius, 0f);
            Assert.Greater(G.garrisonRangeBonus, 0f);
        }

        [Test]
        public void 击杀累积经验晋升老兵与精英()
        {
            var w = NewWorld(1);
            var gi = w.Combat.Spawn("ra2_gi", 0, Vector2.zero);
            Assert.AreEqual(VeterancyRank.Rookie, w.Veterancy.RankOf(gi));
            int promoted = 0;
            EventBus.Subscribe<UnitPromoted>(e => { if (e.UnitId == gi.Id) promoted++; });

            int needVet = Mathf.CeilToInt(gi.Def.cost * G.veteranXpRatio / Data.Units["ra2_conscript"].cost);
            for (int i = 0; i < needVet; i++)
            {
                var c = w.Combat.Spawn("ra2_conscript", 1, new Vector2(1f, 0f));
                c.SetHpForTest(0.5f);
                w.Combat.PerformAttack(gi, c, w.Clock);
                Assert.IsTrue(c.IsDead);
                gi.AttackCooldown = 0f;
            }
            Assert.AreEqual(VeterancyRank.Veteran, w.Veterancy.RankOf(gi));
            Assert.AreEqual(needVet * Data.Units["ra2_conscript"].cost, w.Veterancy.Experience(gi.Id), 1e-3f);

            w.Veterancy.SetExperienceForTest(gi.Id, gi.Def.cost * G.eliteXpRatio);
            Assert.AreEqual(VeterancyRank.Elite, w.Veterancy.RankOf(gi));
            Assert.AreEqual(1, promoted, "跨入老兵时发布一次晋升事件");
        }

        [Test]
        public void 老兵精英提升伤害护甲射速()
        {
            var w = NewWorld(2);
            var gi = w.Combat.Spawn("ra2_gi", 0, Vector2.zero);
            var target = w.Combat.Spawn("ra2_conscript", 1, new Vector2(1f, 0f));
            float baseDmg = w.Combat.GetUnitDamageMultiplier(gi, w.Clock);
            float baseReload = w.Combat.GetUnitReloadMultiplier(gi, w.Clock);

            w.Veterancy.SetExperienceForTest(gi.Id, gi.Def.cost * G.veteranXpRatio);
            Assert.AreEqual(baseDmg * G.veteranDamageMultiplier, w.Combat.GetUnitDamageMultiplier(gi, w.Clock), 1e-4f);
            Assert.AreEqual(baseReload * G.veteranReloadMultiplier, w.Combat.GetUnitReloadMultiplier(gi, w.Clock), 1e-4f);

            w.Veterancy.SetExperienceForTest(gi.Id, gi.Def.cost * G.eliteXpRatio);
            Assert.AreEqual(baseDmg * G.eliteDamageMultiplier, w.Combat.GetUnitDamageMultiplier(gi, w.Clock), 1e-4f);

            // 精英受到的伤害按 eliteArmorMultiplier 降低
            float hp0 = gi.Hp;
            float raw = w.Combat.ComputeDamage(target, gi) * w.Combat.GetUnitDamageMultiplier(target, w.Clock);
            w.Combat.PerformAttack(target, gi, w.Clock);
            Assert.AreEqual(raw * G.eliteArmorMultiplier, hp0 - gi.Hp, 1e-3f);

            // 射速：攻击冷却 = 间隔 × 精英射速倍率
            w.Combat.PerformAttack(gi, target, w.Clock);
            Assert.AreEqual(w.Clock.Now + gi.Def.attackInterval * G.eliteReloadMultiplier, gi.AttackCooldown, 1e-4f);
        }

        [Test]
        public void 精英自愈而新兵不会()
        {
            var w = NewWorld(3);
            var elite = w.Combat.Spawn("ra2_gi", 0, new Vector2(-500f, -800f));
            var rookie = w.Combat.Spawn("ra2_gi", 0, new Vector2(-520f, -800f));
            w.Veterancy.SetExperienceForTest(elite.Id, elite.Def.cost * G.eliteXpRatio);
            elite.SetHpForTest(100f);
            rookie.SetHpForTest(100f);
            Advance(w, 10);
            Assert.AreEqual(100f + G.eliteSelfHealPerSecond * 10 * w.Clock.FixedStep, elite.Hp, 1e-2f);
            Assert.AreEqual(100f, rookie.Hp, 1e-4f);
        }

        [Test]
        public void 履带载具碾压敌方步兵()
        {
            var w = NewWorld(4);
            // 基地车（履带、无武器）按移动指令前进，途经敌方步兵
            var mcv = w.Combat.Spawn("ra2_mcv", 1, new Vector2(0f, 0f));
            var enemyInf = w.Combat.Spawn("ra2_allied_engineer", 0, new Vector2(4f, 0f));
            var friendly = w.Combat.Spawn("ra2_soviet_engineer", 1, new Vector2(4f, 0.5f));
            var rocketeer = w.Combat.Spawn("ra2_rocketeer", 0, new Vector2(4f, -0.5f));
            int deaths = 0;
            EventBus.Subscribe<UnitDied>(e => { if (e.UnitId == enemyInf.Id && e.KillerId == mcv.Id) deaths++; });

            mcv.MoveTarget = new Vector2(10f, 0f);
            mcv.HasMoveOrder = true;
            for (int i = 0; i < 40 && !enemyInf.IsDead; i++) w.Step();

            Assert.IsTrue(enemyInf.IsDead, "敌方工程师被碾压");
            Assert.AreEqual(1, deaths);
            Assert.IsFalse(friendly.IsDead, "不碾压己方步兵");
            Assert.IsFalse(rocketeer.IsDead, "飞行兵不可碾压");

            // 有武器的履带坦克碾压计入经验
            var rhino = w.Combat.Spawn("ra2_rhino", 1, new Vector2(50f, 50f));
            var gi = w.Combat.Spawn("ra2_gi", 0, new Vector2(51f, 50f));
            Assert.AreEqual(1, w.Veterancy.TryCrush(rhino, w.Combat.AliveUnits, w.Garrison));
            Assert.IsTrue(gi.IsDead);
            Assert.AreEqual(gi.Def.cost, w.Veterancy.Experience(rhino.Id), 1e-3f, "碾压计入经验");
        }

        [Test]
        public void 原创模式无老兵与碾压()
        {
            var w = NewWorld(5, GameModeIds.GlobalFireOriginal);
            Assert.IsFalse(w.Veterancy.Enabled);
            Assert.IsFalse(w.Garrison.Enabled);
            var rhino = w.Combat.Spawn("ra2_rhino", 1, Vector2.zero);
            var inf = w.Combat.Spawn("ra2_allied_engineer", 0, new Vector2(1f, 0f));
            Assert.AreEqual(0, w.Veterancy.TryCrush(rhino, w.Combat.AliveUnits, w.Garrison));
            Assert.IsFalse(inf.IsDead);
            w.Veterancy.SetExperienceForTest(rhino.Id, 1e6f);
            Assert.AreEqual(VeterancyRank.Rookie, w.Veterancy.RankOf(rhino));
            Assert.AreEqual(1f, w.Veterancy.DamageMultiplier(rhino));
        }

        [Test]
        public void 步兵进驻民用建筑并向外射击()
        {
            var w = NewWorld(6);
            var civ = w.Combat.Spawn("ra2_civilian_building", -1, new Vector2(100f, 0f));
            var gi = w.Combat.Spawn("ra2_gi", 0, new Vector2(100f, -26f));
            gi.TargetUnitId = civ.Id;
            for (int i = 0; i < 80 && !w.Garrison.IsGarrisoned(gi.Id); i++) w.Step();

            Assert.IsTrue(w.Garrison.IsGarrisoned(gi.Id), "GI 进驻");
            Assert.AreEqual(civ.Id, w.Garrison.BuildingOf(gi.Id));
            Assert.AreEqual(0, civ.OwnerId, "驻军后建筑归驻军方");
            Assert.AreEqual(civ.Position, gi.Position);

            // 敌人不能直接选中驻军步兵；射程含驻军加成
            float dist = gi.Def.range + G.garrisonRangeBonus * 0.5f;
            var enemy = w.Combat.Spawn("ra2_conscript", 1, civ.Position + new Vector2(0f, dist));
            var pick = w.Combat.SelectTarget(enemy, 1000f);
            Assert.IsTrue(pick == null || pick.Id != gi.Id, "驻军步兵不可被选为目标");
            float hp0 = enemy.Hp;
            w.Step();
            Assert.Less(enemy.Hp, hp0, "驻军步兵在基础射程外（射程加成内）开火");
        }

        [Test]
        public void 驻军容量撤出与建筑被毁逐出()
        {
            var w = NewWorld(7);
            var civ = w.Combat.Spawn("ra2_civilian_building", -1, new Vector2(100f, 0f));
            int cap = civ.Def.garrisonCapacity;
            for (int i = 0; i < cap; i++)
                Assert.IsTrue(w.Garrison.Enter(w.Combat.Spawn("ra2_gi", 0, civ.Position), civ));
            var extra = w.Combat.Spawn("ra2_gi", 0, civ.Position);
            Assert.IsFalse(w.Garrison.CanEnter(extra, civ), "满员不可进驻");
            var enemyInf = w.Combat.Spawn("ra2_conscript", 1, civ.Position);
            Assert.IsFalse(w.Garrison.CanEnter(enemyInf, civ), "敌方占据的建筑不可进驻");
            var rhino = w.Combat.Spawn("ra2_rhino", 0, civ.Position);
            Assert.IsFalse(w.Garrison.CanEnter(rhino, civ), "载具不可驻军");

            Assert.AreEqual(cap, w.EvacuateGarrison(civ.Id));
            Assert.AreEqual(-1, civ.OwnerId, "撤空后恢复中立");
            Assert.AreEqual(0, w.Garrison.OccupantCount(civ.Id));

            var gi = w.Combat.Spawn("ra2_gi", 0, civ.Position);
            Assert.IsTrue(w.Garrison.Enter(gi, civ));
            civ.ApplyDamage(civ.Hp + 1f);
            w.Step();
            Assert.IsFalse(w.Garrison.IsGarrisoned(gi.Id), "建筑被毁后驻军被逐出");
            Assert.IsFalse(gi.IsDead);
            Assert.AreNotEqual(civ.Position, gi.Position);
        }

        [Test]
        public void 老兵与驻军状态纳入快照与校验和()
        {
            var w = NewWorld(8);
            var civ = w.Combat.Spawn("ra2_civilian_building", -1, new Vector2(100f, 0f));
            var gi = w.Combat.Spawn("ra2_gi", 0, civ.Position);
            var rhino = w.Combat.Spawn("ra2_rhino", 1, new Vector2(300f, 300f));
            uint before = WorldChecksum.Compute(w);
            Assert.IsTrue(w.Garrison.Enter(gi, civ));
            w.Veterancy.SetExperienceForTest(rhino.Id, rhino.Def.cost * G.veteranXpRatio);
            Assert.AreNotEqual(before, WorldChecksum.Compute(w));

            var restored = WorldSnapshot.FromBytes(WorldSnapshot.Capture(w).ToBytes()).Restore(Data);
            Assert.AreEqual(WorldChecksum.Compute(w), WorldChecksum.Compute(restored));
            Assert.IsTrue(restored.Garrison.IsGarrisoned(gi.Id));
            Assert.AreEqual(civ.Id, restored.Garrison.BuildingOf(gi.Id));
            Assert.AreEqual(VeterancyRank.Veteran, restored.Veterancy.RankOf(restored.Combat.FindById(rhino.Id)));
        }

        [Test]
        public void 同种子运行确定性一致()
        {
            GameWorld Run()
            {
                EventBus.Clear();
                UnitRuntime.ResetIds();
                var w = NewWorld(9);
                var civ = w.Combat.Spawn("ra2_civilian_building", -1, new Vector2(0f, 0f));
                var gi = w.Combat.Spawn("ra2_gi", 0, new Vector2(0f, -24f));
                gi.TargetUnitId = civ.Id;
                var rhino = w.Combat.Spawn("ra2_rhino", 1, new Vector2(-30f, 30f));
                for (int i = 0; i < 4; i++) w.Combat.Spawn("ra2_allied_engineer", 0, new Vector2(-20f + i * 3f, 30f));
                rhino.MoveTarget = new Vector2(30f, 30f);
                rhino.HasMoveOrder = true;
                Advance(w, 120);
                return w;
            }
            var a = Run();
            var b = Run();
            Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b));
        }
    }
}
