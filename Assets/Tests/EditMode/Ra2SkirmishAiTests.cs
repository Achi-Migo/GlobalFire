using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Runtime;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-12：classic_ra2 会建基地的遭遇战 AI。ai.json 加载、展开 MCV、N tick 内建成精炼厂并产出部队、
    /// 全部经 CommandExecutor 指令流、同种子确定性、原创模式不受影响。
    /// </summary>
    public class Ra2SkirmishAiTests : GameTestBase
    {
        const int MaxTicks = 6000;   // 10 分钟游戏时间

        GameWorld NewMatch(ulong seed)
        {
            var w = new GameWorld(Data, seed, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "AI0");
            w.AddPlayer(1, "soviets", "AI1");
            w.Economy.Resources[0] = 10000;
            w.Economy.Resources[1] = 10000;
            w.Combat.Spawn(Data.Construction.mcvDefId, 0, MapBuilder.PlayerSpawn(0));
            w.Combat.Spawn(Data.Construction.mcvDefId, 1, MapBuilder.PlayerSpawn(1));
            return w;
        }

        static int CountOwned(GameWorld w, int owner, string defId)
        {
            int n = 0;
            foreach (var u in w.Combat.AliveUnits)
                if (!u.IsDead && u.OwnerId == owner && u.DefId == defId) n++;
            return n;
        }

        static int CountArmy(GameWorld w, int owner)
        {
            int n = 0;
            foreach (var u in w.Combat.AliveUnits)
                if (!u.IsDead && u.OwnerId == owner && !u.IsBuilding && u.Def != null && u.Def.damage > 0f &&
                    u.DefId != w.Data.Gameplay.harvesterDefId && u.DefId != w.Data.Construction.mcvDefId) n++;
            return n;
        }

        /// <summary>按难度周期驱动 AI，指令全部经 CommandExecutor 执行；predicate 满足或到达上限即停，返回已运行 tick 数。</summary>
        int Run(GameWorld w, SkirmishAiDirector ai, int maxTicks, System.Func<GameWorld, bool> until, List<PlayerCommand> log = null)
        {
            var exec = new CommandExecutor(w);
            var cmds = new List<PlayerCommand>();
            int interval = Data.Ai.Difficulty(ai.DifficultyLevel).decisionIntervalTicks;
            for (int t = 0; t < maxTicks; t++)
            {
                if (w.IsOver || (until != null && until(w))) return t;
                if (w.Tick % interval == 0)
                {
                    cmds.Clear();
                    ai.CollectCommands(w, true, true, cmds);
                    foreach (var c in cmds)
                    {
                        log?.Add(c);
                        exec.Execute(c);
                    }
                }
                w.Step();
            }
            return maxTicks;
        }

        [Test]
        public void AI数据加载()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.IsNotNull(Data.Ai.Side("allies"));
            Assert.IsNotNull(Data.Ai.Side("soviets"));
            for (int lvl = 0; lvl <= 2; lvl++)
                Assert.AreEqual(lvl, Data.Ai.Difficulty(lvl).level);
            CollectionAssert.Contains(Data.Ai.Side("allies").buildOrder, "ra2_allied_refinery");
            CollectionAssert.Contains(Data.Ai.Side("soviets").buildOrder, "ra2_soviet_refinery");
        }

        [Test]
        public void AI首个决策展开MCV()
        {
            var w = NewMatch(41);
            var ai = new SkirmishAiDirector();
            var cmds = new List<PlayerCommand>();
            ai.CollectCommands(w, true, true, cmds);
            Assert.AreEqual(2, cmds.FindAll(c => c.Kind == CommandKind.Deploy).Count);
        }

        [Test]
        public void AI在N_tick内建成精炼厂并产出部队()
        {
            var w = NewMatch(42);
            var ai = new SkirmishAiDirector { DifficultyLevel = 1 };
            var log = new List<PlayerCommand>();
            int ticks = Run(w, ai, MaxTicks, x =>
                CountOwned(x, 0, "ra2_allied_refinery") > 0 && CountOwned(x, 1, "ra2_soviet_refinery") > 0 &&
                CountArmy(x, 0) > 0 && CountArmy(x, 1) > 0, log);
            Assert.Less(ticks, MaxTicks, $"AI 未在 {MaxTicks} tick 内完成：盟军精炼厂 {CountOwned(w, 0, "ra2_allied_refinery")}，苏军精炼厂 {CountOwned(w, 1, "ra2_soviet_refinery")}，部队 {CountArmy(w, 0)}/{CountArmy(w, 1)}");
            Assert.AreEqual(1, CountOwned(w, 0, Data.Construction.constructionYardDefId));
            Assert.GreaterOrEqual(CountOwned(w, 0, "ra2_allied_power_plant"), 1);
            Assert.GreaterOrEqual(CountOwned(w, 1, "ra2_tesla_reactor"), 1);
            Assert.IsTrue(log.Exists(c => c.Kind == CommandKind.ConstructStart));
            Assert.IsTrue(log.Exists(c => c.Kind == CommandKind.Build));
            Assert.IsTrue(log.Exists(c => c.Kind == CommandKind.Train));
            Debug.Log($"[Ra2SkirmishAiTests] 精炼厂+部队达成于 tick {ticks}");
        }

        [Test]
        public void AI同种子确定性()
        {
            GlobalFire.Units.UnitRuntime.ResetIds();
            var a = NewMatch(43);
            Run(a, new SkirmishAiDirector { DifficultyLevel = 2 }, 1500, null);
            uint ca = WorldChecksum.Compute(a);
            GlobalFire.Units.UnitRuntime.ResetIds();
            var b = NewMatch(43);
            Run(b, new SkirmishAiDirector { DifficultyLevel = 2 }, 1500, null);
            Assert.AreEqual(a.Tick, b.Tick);
            Assert.AreEqual(ca, WorldChecksum.Compute(b));
        }

        [Test]
        public void 原创模式AI不发出经典建造指令()
        {
            var w = new GameWorld(Data, 44, GameModeIds.GlobalFireOriginal);
            w.AddPlayer(0, "china", "P0");
            w.AddPlayer(1, "italy", "P1");
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerSpawn(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));
            w.Combat.Spawn("rifle", 0, MapBuilder.PlayerSpawn(0));
            var cmds = new List<PlayerCommand>();
            new SkirmishAiDirector().CollectCommands(w, true, true, cmds);
            Assert.IsFalse(cmds.Exists(c => c.Kind == CommandKind.Deploy || c.Kind == CommandKind.ConstructStart || c.Kind == CommandKind.Build));
        }
    }
}
