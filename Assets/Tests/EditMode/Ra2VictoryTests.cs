using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Presentation;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-11：classic_ra2 全歼胜利。主基地被毁不再判负、全歼判负、同帧全歼平局、信标积分不触发、
    /// 排除定义可配置、结算帧携带原因，以及 globalfire_original 保留主基地/信标胜利。
    /// </summary>
    public class Ra2VictoryTests : GameTestBase
    {
        GameWorld NewClassic(ulong seed)
        {
            var w = new GameWorld(Data, seed, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "P0");
            w.AddPlayer(1, "soviets", "P1");
            return w;
        }

        [Test]
        public void 模式开关来自数据()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.IsTrue(Data.ResolveGameMode(GameModeIds.ClassicRa2).annihilationVictoryEnabled);
            Assert.IsFalse(Data.ResolveGameMode(GameModeIds.GlobalFireOriginal).annihilationVictoryEnabled);
            Assert.IsNotNull(Data.ResolveGameMode(GameModeIds.ClassicRa2).annihilationExcludedDefIds);
        }

        [Test]
        public void 主基地被毁但仍有单位不判负()
        {
            var w = NewClassic(21);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerSpawn(0));
            var hq1 = w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));
            w.Combat.Spawn("ra2_conscript", 1, MapBuilder.PlayerSpawn(1) + new Vector2(30f, 0f));
            hq1.SetHpForTest(0f);
            w.Step();
            Assert.IsFalse(w.IsOver, "红警2 规则：还有单位就未出局");
            Assert.IsTrue(w.HasAnnihilationAssets(1));
        }

        [Test]
        public void 全歼判负并在帧中显示原因()
        {
            var w = NewClassic(22);
            w.Combat.Spawn("ra2_gi", 0, MapBuilder.PlayerSpawn(0));
            var c = w.Combat.Spawn("ra2_conscript", 1, MapBuilder.PlayerSpawn(1));
            w.Step();
            Assert.IsFalse(w.IsOver);
            c.SetHpForTest(0f);
            w.Step();
            Assert.IsTrue(w.IsOver);
            Assert.AreEqual(0, w.WinnerId);
            Assert.AreEqual("annihilation", w.EndReason);
            var frame = new PresentationFrame();
            frame.Capture(w, 1, fogOfWar: false);
            Assert.IsTrue(frame.IsOver);
            Assert.AreEqual(0, frame.WinnerId);
            Assert.AreEqual("annihilation", frame.EndReason);
        }

        [Test]
        public void 同帧全歼判平局()
        {
            var w = NewClassic(23);
            var a = w.Combat.Spawn("ra2_gi", 0, MapBuilder.PlayerSpawn(0));
            var b = w.Combat.Spawn("ra2_conscript", 1, MapBuilder.PlayerSpawn(1));
            w.Step();
            a.SetHpForTest(0f);
            b.SetHpForTest(0f);
            w.Step();
            Assert.IsTrue(w.IsOver);
            Assert.AreEqual(-1, w.WinnerId);
            Assert.AreEqual("annihilation_draw", w.EndReason);
        }

        [Test]
        public void 信标积分不触发胜利()
        {
            var w = NewClassic(24);
            w.Combat.Spawn("ra2_gi", 0, MapBuilder.PlayerSpawn(0));
            w.Combat.Spawn("ra2_conscript", 1, MapBuilder.PlayerSpawn(1));
            w.Economy.Score[0] = 1e7f;
            w.Step();
            Assert.IsFalse(w.IsOver);
        }

        [Test]
        public void 排除定义不计入存活()
        {
            var w = NewClassic(25);
            w.Mode.annihilationExcludedDefIds = new[] { "ra2_war_miner" };
            w.Combat.Spawn("ra2_gi", 0, MapBuilder.PlayerSpawn(0));
            w.Combat.Spawn("ra2_war_miner", 1, MapBuilder.PlayerSpawn(1));
            Assert.IsFalse(w.HasAnnihilationAssets(1));
            w.Step();
            Assert.IsTrue(w.IsOver);
            Assert.AreEqual(0, w.WinnerId);
        }

        [Test]
        public void 原创模式保留主基地判负()
        {
            var w = new GameWorld(Data, 26, GameModeIds.GlobalFireOriginal);
            w.AddPlayer(0, "china", "P0");
            w.AddPlayer(1, "italy", "P1");
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerSpawn(0));
            var hq1 = w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));
            w.Combat.Spawn("rifle", 1, MapBuilder.PlayerSpawn(1) + new Vector2(30f, 0f));
            hq1.SetHpForTest(0f);
            w.Step();
            Assert.IsTrue(w.IsOver);
            Assert.AreEqual("hq_destroyed", w.EndReason);
        }
    }
}
