using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-09：红警2 经典黑幕/战争迷雾与雷达小地图联动。
    /// 初始黑幕、视野揭开、离开视野后保留已探索、帧数据下发、雷达建筑与供电决定小地图、快照/校验和与原创模式隔离。
    /// </summary>
    public class Ra2ShroudTests : GameTestBase
    {
        const string Plant = "ra2_allied_power_plant";
        const string Radar = "ra2_allied_radar";
        const string Scout = "ra2_gi";
        static Vector2 Base => MapBuilder.PlayerSpawn(0);
        static Vector2 Far => Vector2.zero;

        GameWorld NewWorld(ulong seed, string mode = GameModeIds.ClassicRa2)
        {
            var w = new GameWorld(Data, seed, mode);
            if (mode == GameModeIds.ClassicRa2)
            {
                w.AddPlayer(0, "allies", "P0");
                w.AddPlayer(1, "soviets", "P1");
            }
            else
            {
                w.AddPlayer(0, "russia", "P0");
                w.AddPlayer(1, "italy", "P1");
            }
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));   // 对手存活，避免提前结束
            return w;
        }

        [Test]
        public void 数据与模式开关()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.Greater(Data.Gameplay.shroudCellSize, 0f);
            Assert.IsTrue(Data.ResolveGameMode(GameModeIds.ClassicRa2).shroudEnabled);
            Assert.IsFalse(Data.ResolveGameMode(GameModeIds.GlobalFireOriginal).shroudEnabled);
            Assert.IsTrue(NewWorld(1).Shroud.Enabled);
            Assert.IsFalse(NewWorld(1, GameModeIds.GlobalFireOriginal).Shroud.Enabled);
        }

        [Test]
        public void 初始黑幕且视野揭开()
        {
            var w = NewWorld(11);
            Assert.AreEqual(0, w.Shroud.ExploredCount(0), "开局前全黑幕");
            Assert.IsFalse(w.Shroud.IsExplored(0, Base));
            var gi = w.Combat.Spawn(Scout, 0, Base);
            w.Step();
            Assert.IsTrue(w.Shroud.IsVisible(0, Base));
            Assert.IsTrue(w.Shroud.IsExplored(0, Base));
            Assert.IsTrue(w.Shroud.IsVisible(0, Base + new Vector2(gi.Def.view * 0.5f, 0f)));
            Assert.IsFalse(w.Shroud.IsExplored(0, Far), "远处仍是黑幕");
            Assert.IsFalse(w.Shroud.IsExplored(1, Base), "敌方不共享视野");
        }

        [Test]
        public void 离开视野后保留已探索为迷雾()
        {
            var w = NewWorld(12);
            var gi = w.Combat.Spawn(Scout, 0, Base);
            w.Step();
            int explored = w.Shroud.ExploredCount(0);
            Assert.Greater(explored, 0);
            gi.Position = Far;
            w.Step();
            Assert.IsTrue(w.Shroud.IsExplored(0, Base), "已探索不恢复黑幕");
            Assert.IsFalse(w.Shroud.IsVisible(0, Base), "离开视野后变为迷雾");
            Assert.IsTrue(w.Shroud.IsVisible(0, Far));
            Assert.Greater(w.Shroud.ExploredCount(0), explored);
        }

        [Test]
        public void 帧数据下发黑幕与雷达状态()
        {
            var w = NewWorld(13);
            w.Combat.Spawn(Scout, 0, Base);
            w.Step();
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsTrue(frame.ShroudEnabled);
            Assert.AreEqual(frame.ShroudWidth * frame.ShroudHeight, frame.ShroudExplored.Count);
            Assert.AreEqual(frame.ShroudExplored.Count, frame.ShroudVisible.Count);
            Assert.IsTrue(frame.IsExploredAt(Base));
            Assert.IsTrue(frame.IsVisibleAt(Base));
            Assert.IsFalse(frame.IsExploredAt(Far));
            Assert.IsFalse(frame.RadarOnline, "无雷达建筑小地图离线");

            w.Combat.Spawn(Plant, 0, Base + new Vector2(40f, 0f));
            w.Combat.Spawn(Radar, 0, Base + new Vector2(-40f, 0f));
            w.Step();
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsTrue(frame.RadarOnline, "有雷达且供电充足小地图上线");
        }

        [Test]
        public void 雷达断电小地图离线()
        {
            var w = NewWorld(14);
            w.Combat.Spawn(Radar, 0, Base);   // 只耗电不发电
            w.Step();
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsFalse(frame.RadarOnline);
        }

        [Test]
        public void 原创模式无黑幕且雷达不受影响()
        {
            var w = NewWorld(15, GameModeIds.GlobalFireOriginal);
            w.Combat.Spawn("rifle", 0, Base);
            w.Step();
            Assert.IsTrue(w.Shroud.IsExplored(0, Far), "关闭时视为全开");
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: true);
            Assert.IsFalse(frame.ShroudEnabled);
            Assert.AreEqual(0, frame.ShroudExplored.Count);
            Assert.IsTrue(frame.IsExploredAt(Far));
            Assert.IsTrue(frame.RadarOnline);
        }

        [Test]
        public void 快照往返保留已探索且计入校验和()
        {
            var a = NewWorld(16);
            var b = NewWorld(16);
            var ga = a.Combat.Spawn(Scout, 0, Base);
            var gb = b.Combat.Spawn(Scout, 0, Base);
            a.Step(); b.Step();
            ga.Position = Far;
            gb.Position = Far;
            a.Step(); b.Step();
            Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b), "确定性");

            var restored = WorldSnapshot.FromBytes(WorldSnapshot.Capture(a).ToBytes()).Restore(Data);
            Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(restored));
            Assert.AreEqual(a.Shroud.ExploredCount(0), restored.Shroud.ExploredCount(0));
            Assert.IsTrue(restored.Shroud.IsExplored(0, Base));

            // 仅探索状态不同 → 校验和不同
            var c = NewWorld(16);
            var gc = c.Combat.Spawn(Scout, 0, Base);
            c.Step();
            gc.Position = Far;
            var d = NewWorld(16);
            d.Combat.Spawn(Scout, 0, Far);
            d.Step();
            Assert.AreNotEqual(c.Shroud.ExploredCount(0), 0);
            Assert.IsTrue(c.Shroud.IsExplored(0, Base));
            Assert.IsFalse(d.Shroud.IsExplored(0, Base));
            Assert.AreNotEqual(WorldChecksum.Compute(c), WorldChecksum.Compute(d));
        }
    }
}
