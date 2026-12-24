using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-06：Sprint 1 集成验收。classic_ra2 核心循环：开局 MCV 展开 → 建发电厂 → 建矿石精炼厂（赠采矿车）→
    /// 采矿收入入账 → 按前置建兵营 / 战车工厂 → 战车工厂生产基地车；全部经由 CommandExecutor 指令路径，且同种子两次运行校验和一致。
    /// </summary>
    public class Ra2CoreLoopIntegrationTests : GameTestBase
    {
        const string Plant = "ra2_allied_power_plant";
        const string Refinery = "ra2_allied_refinery";
        const string Barracks = "ra2_allied_barracks";
        const string WarFactory = "ra2_allied_war_factory";
        const int StartCredits = 10000;   // 红警2 遭遇战常用初始资金

        static Vector2 Base => MapBuilder.PlayerSpawn(0);
        float Cell => Data.Construction.cellWorldSize;

        GameWorld NewMatch(ulong seed)
        {
            var w = new GameWorld(Data, seed, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "P0");
            w.AddPlayer(1, "soviets", "P1");
            w.Economy.Resources[0] = StartCredits;
            w.Combat.Spawn(Data.Construction.mcvDefId, 1, MapBuilder.PlayerSpawn(1));
            for (int dx = 0; dx < 2; dx++)
                for (int dy = 0; dy < 2; dy++)
                    w.Ore.AddCell(Base + new Vector2(dx * Cell, 160f + dy * Cell), gem: false);
            return w;
        }

        static void Run(GameWorld w, CommandExecutor exec, PlayerCommand cmd, string what)
        {
            cmd.Tick = w.Tick;
            Assert.IsTrue(exec.Execute(cmd), what);
        }

        static void StepUntil(GameWorld w, System.Func<bool> done, int maxSteps, string what)
        {
            for (int i = 0; i < maxSteps && !done(); i++) w.Step();
            Assert.IsTrue(done(), what);
            Assert.IsFalse(w.IsOver, "核心循环中对局不应结束");
        }

        void BuildViaCommands(GameWorld w, CommandExecutor exec, string defId, Vector2 pos)
        {
            Run(w, exec, new PlayerCommand { Kind = CommandKind.ConstructStart, PlayerId = 0, StrA = defId }, $"开始建造 {defId}");
            var slot = w.Construction.FindSlotForDef(0, defId);
            StepUntil(w, () => slot.Ready, 2000, $"{defId} 计时完成");
            Run(w, exec, new PlayerCommand { Kind = CommandKind.Build, PlayerId = 0, StrA = defId, X = pos.x, Y = pos.y }, $"放置 {defId}");
        }

        int CountOwned(GameWorld w, string defId)
        {
            int n = 0;
            foreach (var u in w.Combat.AliveUnits)
                if (!u.IsDead && u.OwnerId == 0 && u.DefId == defId) n++;
            return n;
        }

        /// <summary>完整脚本化核心循环，返回最终校验和。</summary>
        uint PlayCoreLoop(ulong seed)
        {
            var w = NewMatch(seed);
            var exec = new CommandExecutor(w);

            // 1. 开局 MCV 展开为建造厂
            var mcv = w.Combat.Spawn(Data.Construction.mcvDefId, 0, Base);
            Run(w, exec, new PlayerCommand { Kind = CommandKind.Deploy, PlayerId = 0, IntA = mcv.Id }, "MCV 展开");
            Assert.AreEqual(1, CountOwned(w, Data.Construction.constructionYardDefId));
            Assert.IsFalse(w.Construction.IsUnlocked(w, 0, Barracks), "无电厂时兵营锁定");

            // 2. 发电厂
            BuildViaCommands(w, exec, Plant, Base + new Vector2(42f, 0f));
            w.Step();
            Assert.AreEqual(Data.Power.Find(Plant).powerOutput, w.Power.Get(0).Output);

            // 3. 矿石精炼厂 → 赠送采矿车 → 采矿收入
            BuildViaCommands(w, exec, Refinery, Base + new Vector2(48f, -60f));
            StepUntil(w, () => CountOwned(w, Data.Gameplay.harvesterDefId) >= Data.Gameplay.freeHarvesterPerRefinery,
                50, "精炼厂建成应赠送采矿车");
            int afterRefinery = w.Economy.Resources[0];
            StepUntil(w, () => w.Economy.Resources[0] >= afterRefinery + Data.Gameplay.harvesterCapacity,
                4000, "采矿车应完成至少一次满载卸矿入账");
            Assert.IsFalse(w.Power.IsLowPower(0), "电厂应覆盖精炼厂耗电");

            // 4. 按前置：兵营 → 战车工厂
            Assert.IsFalse(w.Construction.IsUnlocked(w, 0, WarFactory), "缺兵营时战车工厂锁定");
            BuildViaCommands(w, exec, Barracks, Base + new Vector2(42f, 36f));
            Assert.IsTrue(w.Construction.IsUnlocked(w, 0, WarFactory));
            BuildViaCommands(w, exec, WarFactory, Base + new Vector2(0f, -72f));
            Assert.AreEqual(1, CountOwned(w, WarFactory));

            // 5. 战车工厂解锁基地车生产
            Run(w, exec, new PlayerCommand { Kind = CommandKind.Train, PlayerId = 0, StrA = Data.Construction.mcvDefId }, "生产基地车");
            StepUntil(w, () => CountOwned(w, Data.Construction.mcvDefId) == 1, 2000, "基地车应按 buildTime 产出");

            Assert.GreaterOrEqual(w.Power.Get(0).Output, w.Power.Get(0).Drain, "全程供电充足");
            return WorldChecksum.Compute(w);
        }

        [Test]
        public void 核心循环_MCV到采矿到电力到建造可跑通()
        {
            PlayCoreLoop(20261224);
        }

        [Test]
        public void 核心循环同种子确定性一致()
        {
            uint a = PlayCoreLoop(77);
            EventBus.Clear();
            UnitRuntime.ResetIds();
            uint b = PlayCoreLoop(77);
            Assert.AreEqual(a, b, "同种子同指令序列的核心循环校验和必须一致");
        }
    }
}
