using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Economy;

namespace GlobalFire.Tests
{
    /// <summary>占点、经济产出、胜负判定。</summary>
    public class CaptureAndVictoryTests : GameTestBase
    {
        [Test]
        public void 地图三路信标齐全()
        {
            var w = NewWorld(10, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            int beacons = 0;
            foreach (var p in w.Economy.Points)
                if (p.Kind == StructureKind.Beacon) beacons++;
            Assert.GreaterOrEqual(beacons, 3, $"信标应 >=3，实际 {beacons}");
            Assert.IsNotNull(w.Economy.FindPoint(StructureKind.OilRig));
        }

        [Test]
        public void 地图180度旋转对称()
        {
            var w = NewWorld(11, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            var (ok, detail) = MapBuilder.VerifySymmetry(w.Economy.Points);
            Assert.IsTrue(ok, detail);
        }

        [Test]
        public void 驻守可占领信标()
        {
            var w = NewWorld(12, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var beacon = w.Economy.FindPoint(StructureKind.Beacon);
            Assert.IsNotNull(beacon);

            var capper = w.Combat.Spawn("rifle", 0, beacon.Position);
            capper.StunUntil = float.MaxValue;   // 不参与追击

            int ticks = 0;
            while (beacon.OwnerId != 0 && ticks < 300) { w.Step(); ticks++; }

            Assert.AreEqual(0, beacon.OwnerId, "信标应归属玩家 0");
            Assert.Less(ticks, 300, "占点应在合理时间内完成");
        }

        [Test]
        public void 占领后信标持续计分()
        {
            var w = NewWorld(13, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var beacon = w.Economy.FindPoint(StructureKind.Beacon);
            var holder = w.Combat.Spawn("rifle", 0, beacon.Position);
            holder.StunUntil = float.MaxValue;

            for (int i = 0; i < 200 && beacon.OwnerId != 0; i++) w.Step();
            Assert.AreEqual(0, beacon.OwnerId);

            var before = w.Economy.Score[0];
            Advance(w, 100);
            Assert.Greater(w.Economy.Score[0], before, "信标应持续计分");
        }

        [Test]
        public void 双方争夺时进度冻结()
        {
            var w = NewWorld(14, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var beacon = w.Economy.FindPoint(StructureKind.Beacon);

            var a = w.Combat.Spawn("rifle", 0, beacon.Position);
            var b = w.Combat.Spawn("rifle", 1, beacon.Position);
            a.StunUntil = b.StunUntil = float.MaxValue;

            Advance(w, 60);
            Assert.Less(beacon.CaptureProgress, 1f, "双方同时在场时不应完成占领");
            Assert.AreNotEqual(0, beacon.OwnerId, "争夺状态下不应归属任何一方");
        }

        [Test]
        public void 油井产出资源与战术点()
        {
            var w = NewWorld(15, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var rig = w.Economy.FindPoint(StructureKind.OilRig);

            var sitter = w.Combat.Spawn("rifle", 0, rig.Position);
            sitter.StunUntil = float.MaxValue;
            for (int i = 0; i < 300 && rig.OwnerId != 0; i++) w.Step();
            Assert.AreEqual(0, rig.OwnerId, "油井应可被占领");

            var res = w.Economy.Resources[0];
            var tac = w.Economy.TacticalPoints[0];
            Advance(w, 100);
            Assert.Greater(w.Economy.Resources[0], res, "油井应产出资源");
            Assert.Greater(w.Economy.TacticalPoints[0], tac, "油井应产出战术点");
        }

        [Test]
        public void 信标分数达标即判胜()
        {
            var w = NewWorld(16, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, new Vector2(-120, -800));
            w.Combat.Spawn("hq", 1, new Vector2(120, 800));

            foreach (var p in w.Economy.Points)
            {
                if (p.Kind != StructureKind.Beacon) continue;
                var g = w.Combat.Spawn("rifle", 0, p.Position);
                g.StunUntil = float.MaxValue;
            }

            int ticks = 0;
            while (!w.IsOver && ticks < 8000) { w.Step(); ticks++; }

            Assert.IsTrue(w.IsOver, "达到分数应结束对局");
            Assert.AreEqual(0, w.WinnerId);
            Assert.AreEqual("beacon_score", w.EndReason);
        }

        [Test]
        public void 超时按当前分数结算()
        {
            var w = NewWorld(17, (0, "china"), (1, "italy"));
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            w.MatchTimeLimit = 2f;
            w.Economy.Score[1] = 300f;
            Advance(w, 100);
            Assert.IsTrue(w.IsOver);
            Assert.AreEqual(1, w.WinnerId);
            Assert.AreEqual("time_limit", w.EndReason);
        }

        [Test]
        public void 全灭判定失败()
        {
            var w = NewWorld(18, (0, "china"), (1, "italy"));
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            var only = w.Combat.Spawn("rifle", 1, Vector2.zero);
            only.ApplyDamage(only.MaxHp * 2f);
            w.Step();
            Assert.IsTrue(w.IsOver, "唯一单位死亡后应判负");
            Assert.AreEqual(0, w.WinnerId);
        }

        [Test]
        public void 主基地被毁即使仍有残兵也立即秒败()
        {
            var w = NewWorld(19, (0, "china"), (1, "italy"));
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            var hq1 = w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var survivor = w.Combat.Spawn("tank", 1, Vector2.zero);
            Assert.IsFalse(survivor.IsDead);

            hq1.ApplyDamage(hq1.MaxHp * 2f);
            w.Step();

            Assert.IsTrue(w.IsOver, "主基地被毁后即使仍有存活战斗单位也应立即结束");
            Assert.AreEqual(0, w.WinnerId);
            Assert.AreEqual("hq_destroyed", w.EndReason);
        }

        [Test]
        public void 同帧双主基地被毁或同分达标判平局()
        {
            var w1 = NewWorld(20, (0, "china"), (1, "italy"));
            var hq0 = w1.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            var hq1 = w1.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            hq0.ApplyDamage(hq0.MaxHp * 2f);
            hq1.ApplyDamage(hq1.MaxHp * 2f);
            w1.Step();
            Assert.IsTrue(w1.IsOver);
            Assert.AreEqual(-1, w1.WinnerId);
            Assert.AreEqual("hq_draw", w1.EndReason);

            var w2 = NewWorld(21, (0, "china"), (1, "italy"));
            w2.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w2.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            w2.Economy.Score[0] = w2.BeaconWinScore;
            w2.Economy.Score[1] = w2.BeaconWinScore;
            w2.Step();
            Assert.IsTrue(w2.IsOver);
            Assert.AreEqual(-1, w2.WinnerId);
            Assert.AreEqual("beacon_draw", w2.EndReason);
        }
    }
}
