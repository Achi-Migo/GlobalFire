using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.UI;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-03：红警2 经典电力。供电充足 / 不足 / 恢复三种状态，以及原创模式不受影响。
    /// 红警2 建筑单位定义在 GF-P1-05 落地前由测试按 power.json 的 defId 临时注入（克隆现有建筑定义）。
    /// </summary>
    public class Ra2PowerTests : GameTestBase
    {
        const string Plant = "ra2_allied_power_plant";
        const string Refinery = "ra2_allied_refinery";
        const string Radar = "ra2_allied_radar";
        const string Coil = "ra2_tesla_coil";

        void InjectBuilding(string id, string template)
        {
            if (Data.Units.ContainsKey(id)) return;
            var src = Data.Units[template];
            var def = JsonUtility.FromJson<UnitDef>(JsonUtility.ToJson(src));
            def.id = id;
            Data.Units[id] = def;
        }

        GameWorld NewClassic(ulong seed, string mode = GameModeIds.ClassicRa2)
        {
            InjectBuilding(Plant, "hq");
            InjectBuilding(Refinery, "hq");
            InjectBuilding(Radar, "hq");
            InjectBuilding(Coil, "bunker");
            var w = new GameWorld(Data, seed, mode);
            w.AddPlayer(0, "russia", "P0");
            w.AddPlayer(1, "italy", "P1");
            return w;
        }

        [Test]
        public void 电力数据加载()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.AreEqual(200, Data.Power.Find(Plant).powerOutput);
            Assert.AreEqual(50, Data.Power.Find(Refinery).powerDrain);
            Assert.AreEqual(1f, Data.Power.ProductionMultiplier(float.PositiveInfinity));
            Assert.IsTrue(Data.ModeFactions.ContainsKey("allies"));
            Assert.IsTrue(Data.ModeFactions.ContainsKey("soviets"));
            Assert.AreEqual(8, Data.Factions.Count, "原创 8 国表不得混入经典阵营");
        }

        [Test]
        public void 供电充足()
        {
            var w = NewClassic(1);
            w.Combat.Spawn(Plant, 0, new Vector2(10, 10));
            w.Combat.Spawn(Refinery, 0, new Vector2(20, 10));
            w.Step();
            var s = w.Power.Get(0);
            Assert.AreEqual(200, s.Output);
            Assert.AreEqual(50, s.Drain);
            Assert.IsFalse(w.Power.IsLowPower(0));
            Assert.IsTrue(w.Power.IsRadarPowered(0));
            Assert.AreEqual(1f, w.Power.ProductionMultiplier(0));
        }

        [Test]
        public void 供电不足减速且雷达与防御断电_恢复后正常()
        {
            var w = NewClassic(2);
            w.Combat.Spawn(Radar, 0, new Vector2(10, 10));
            w.Combat.Spawn(Refinery, 0, new Vector2(20, 10));
            var coil = w.Combat.Spawn(Coil, 0, new Vector2(30, 30));
            var enemy = w.Combat.Spawn("rifle", 1, new Vector2(30 + coil.Def.range * 0.5f, 30));
            enemy.StunUntil = float.MaxValue;
            w.Economy.Resources[0] = 10000;
            var order = w.QueueTrainUnit(0, "rifle", new Vector2(12, 12));
            Assert.IsNotNull(order);
            float before = order.RemainingTime;
            float hpBefore = enemy.Hp;

            for (int i = 0; i < 10; i++) w.Step();

            Assert.IsTrue(w.Power.IsLowPower(0), "无发电厂、耗电 100 时应低电");
            Assert.IsFalse(w.Power.IsRadarPowered(0), "低电时雷达断电");
            Assert.IsTrue(w.Power.IsDefenseOffline(coil), "低电时耗电防御停摆");
            float lowMul = Data.Power.ProductionMultiplier(0f);
            Assert.Less(lowMul, 1f);
            Assert.AreEqual(before - 10 * w.Clock.FixedStep * lowMul, order.RemainingTime, 1e-3f, "生产按曲线减速");
            Assert.AreEqual(hpBefore, enemy.Hp, 1e-3f, "停摆的防御不得开火");

            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);
            Assert.IsTrue(frame.ClassicPower);
            Assert.IsTrue(frame.LowPower);
            Assert.IsFalse(frame.RadarOnline);
            Assert.AreEqual(0, frame.PowerOutput);
            Assert.AreEqual(175, frame.PowerDrain);
            var hud = new HudModel { PlayerId = 0 };
            hud.Apply(frame);
            Assert.AreEqual(0f, hud.PowerRatio, 1e-4f);

            // 恢复：建造发电厂
            w.Combat.Spawn(Plant, 0, new Vector2(40, 10));
            float mid = order.RemainingTime;
            w.Step();
            Assert.IsFalse(w.Power.IsLowPower(0));
            Assert.IsTrue(w.Power.IsRadarPowered(0));
            Assert.IsFalse(w.Power.IsDefenseOffline(coil));
            Assert.AreEqual(mid - w.Clock.FixedStep, order.RemainingTime, 1e-3f, "供电恢复后全速生产");
            for (int i = 0; i < 40 && enemy.Hp >= hpBefore; i++) w.Step();
            Assert.Less(enemy.Hp, hpBefore, "供电恢复后防御重新开火");

            frame.Capture(w, 0, fogOfWar: false);
            hud.Apply(frame);
            Assert.IsFalse(hud.LowPower);
            Assert.AreEqual(1f, hud.PowerRatio, 1e-4f);
        }

        [Test]
        public void 原创模式不启用经典电力()
        {
            var w = NewClassic(3, GameModeIds.GlobalFireOriginal);
            w.Combat.Spawn(Radar, 0, new Vector2(10, 10));
            w.Step();
            Assert.IsFalse(w.Power.Enabled);
            Assert.IsFalse(w.Power.IsLowPower(0));
            Assert.AreEqual(1f, w.Power.ProductionMultiplier(0));
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);
            Assert.IsFalse(frame.ClassicPower);
        }

        [Test]
        public void 电力状态进入校验和且快照恢复一致()
        {
            var a = NewClassic(4);
            var b = NewClassic(4);
            a.Combat.Spawn(Radar, 0, new Vector2(10, 10));
            b.Combat.Spawn(Radar, 0, new Vector2(10, 10));
            // 双方都有建筑，避免全灭判负提前结束对局（结束后 Step 不再推进）
            a.Combat.Spawn(Plant, 1, new Vector2(90, 90));
            b.Combat.Spawn(Plant, 1, new Vector2(90, 90));
            Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b));
            a.Step();
            var restored = WorldSnapshot.FromBytes(WorldSnapshot.Capture(a).ToBytes()).Restore(Data);
            Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(restored));
            Assert.IsFalse(restored.IsOver);
            restored.Step();
            Assert.IsTrue(restored.Power.IsLowPower(0));
            Assert.IsFalse(restored.Power.IsLowPower(1));
        }
    }
}
