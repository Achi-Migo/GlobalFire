using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Net;
using GlobalFire.Runtime;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    public class Phase1NetResilienceTests : GameTestBase
    {
        int _savedDelayTicks;

        [SetUp]
        public void SaveSchedulerDelay()
        {
            _savedDelayTicks = CommandScheduler.ApplyDelayTicks;
        }

        [TearDown]
        public void RestoreSchedulerDelay()
        {
            CommandScheduler.ApplyDelayTicks = _savedDelayTicks;
            Environment.SetEnvironmentVariable(CommandScheduler.DelayEnvVar, null);
            Environment.SetEnvironmentVariable(NetConditionConfig.EnvVar, null);
        }

        // ---- 1. SessionState (WaitingPeers -> Ready -> InMatch) & MatchHandshake ----

        [Test]
        public void SessionState支持WaitingPeers到Ready再到InMatch完整流转()
        {
            var sm = new SessionStateMachine();
            Assert.AreEqual(SessionState.Offline, sm.State);

            Assert.IsTrue(sm.TryTransition(SessionState.Lobby));
            Assert.IsTrue(sm.TryTransition(SessionState.Connecting));
            Assert.IsTrue(sm.TryTransition(SessionState.WaitingPeers));
            Assert.IsTrue(sm.TryTransition(SessionState.Ready));
            Assert.IsTrue(sm.TryTransition(SessionState.InMatch));
            Assert.IsTrue(sm.TryTransition(SessionState.Ended));
            Assert.IsTrue(sm.TryTransition(SessionState.Offline));
        }

        [Test]
        public void SessionState在WaitingPeers与Ready阶段支持断线与回退大厅()
        {
            var sm = new SessionStateMachine();
            Assert.IsFalse(sm.TryTransition(SessionState.WaitingPeers), "Offline 不得直接跳 WaitingPeers");
            Assert.IsFalse(sm.TryTransition(SessionState.Ready), "Offline 不得直接跳 Ready");

            Assert.IsTrue(sm.TryTransition(SessionState.Lobby));
            Assert.IsTrue(sm.TryTransition(SessionState.Connecting));
            Assert.IsTrue(sm.TryTransition(SessionState.WaitingPeers));
            Assert.IsTrue(sm.TryTransition(SessionState.Lobby), "WaitingPeers 取消连接应能回大厅");

            Assert.IsTrue(sm.TryTransition(SessionState.Connecting));
            Assert.IsTrue(sm.TryTransition(SessionState.WaitingPeers));
            Assert.IsTrue(sm.TryTransition(SessionState.Ready));
            sm.Fail("handshake_timeout");
            Assert.AreEqual(SessionState.Disconnected, sm.State);
            Assert.AreEqual("handshake_timeout", sm.LastError);
        }

        [Test]
        public void MatchHandshake一致初始化双端世界产生相同校验和()
        {
            var hs = new MatchHandshake
            {
                Seed = MatchHandshake.GenerateSeed(42),
                P0FactionId = "france",
                P1FactionId = "germany",
                MapId = "mediterranean_sun",
                WeatherId = "sunny_coast",
                SimHz = 10
            };
            Assert.IsTrue(hs.IsValid);
            Assert.AreNotEqual(0UL, hs.Seed);

            uint RunHandshakeWorld(MatchHandshake payload)
            {
                UnitRuntime.ResetIds();
                var w = NewWorld(payload.Seed, (0, payload.P0FactionId), (1, payload.P1FactionId));
                MapBuilder.Build(w);
                w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
                w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
                w.TrainUnit(0, "tank", MapBuilder.PlayerSpawn(0));
                w.TrainUnit(1, "rifle", MapBuilder.PlayerSpawn(1));
                Advance(w, 30);
                return WorldChecksum.Compute(w);
            }

            uint csHost = RunHandshakeWorld(hs);
            uint csClient = RunHandshakeWorld(hs);
            Assert.AreEqual(csHost, csClient, "相同握手载荷初始化的双端世界必须产生一致校验和");

            var mismatchedFaction = hs;
            mismatchedFaction.P1FactionId = "italy";
            uint csDrift = RunHandshakeWorld(mismatchedFaction);
            Assert.AreNotEqual(csHost, csDrift, "握手阵营不同应产生可检测的校验和差异");
        }

        // ---- 2. SkirmishAiDirector 标准指令化 ----

        [Test]
        public void SkirmishAiDirector生成标准指令且不直接篡改UnitRuntime()
        {
            var w = NewWorld(777, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var u0 = w.Combat.Spawn("tank", 0, MapBuilder.PlayerSpawn(0));
            var u1 = w.Combat.Spawn("rifle", 1, MapBuilder.PlayerSpawn(1));

            var emitted = new List<PlayerCommand>();
            var ai = new SkirmishAiDirector();
            int count = ai.Step(w, controlPlayer0: true, controlPlayer1: true, cmd => emitted.Add(cmd));

            Assert.AreEqual(2, count);
            Assert.AreEqual(2, emitted.Count);

            // 未交由 CommandExecutor 执行前，严禁直接修改 HasMoveOrder / MoveTarget
            Assert.IsFalse(u0.HasMoveOrder, "SkirmishAiDirector 不得直接写入 HasMoveOrder");
            Assert.IsFalse(u1.HasMoveOrder, "SkirmishAiDirector 不得直接写入 HasMoveOrder");
            Assert.AreEqual(Vector2.zero, u0.MoveTarget, "SkirmishAiDirector 不得直接写入 MoveTarget");
            Assert.AreEqual(Vector2.zero, u1.MoveTarget, "SkirmishAiDirector 不得直接写入 MoveTarget");

            Assert.AreEqual(CommandKind.Move, emitted[0].Kind);
            Assert.AreEqual(0, emitted[0].PlayerId);
            Assert.AreEqual(u0.Id, emitted[0].IntA);
            Assert.AreEqual(CommandKind.Move, emitted[1].Kind);
            Assert.AreEqual(1, emitted[1].PlayerId);
            Assert.AreEqual(u1.Id, emitted[1].IntA);

            var exec = new CommandExecutor(w);
            for (int i = 0; i < emitted.Count; i++)
                Assert.IsTrue(exec.Execute(emitted[i]));

            Assert.IsTrue(u0.HasMoveOrder);
            Assert.IsTrue(u1.HasMoveOrder);
            Assert.AreEqual(new Vector2(emitted[0].X, emitted[0].Y), u0.MoveTarget);
            Assert.AreEqual(new Vector2(emitted[1].X, emitted[1].Y), u1.MoveTarget);

            // 第二次 Step 未 Clear 前不重复发送；Clear 后可再次生成
            int repeat = ai.Step(w, controlPlayer0: true, controlPlayer1: true, cmd => emitted.Add(cmd));
            Assert.AreEqual(0, repeat);

            ai.Clear();
            int afterClear = ai.Step(w, controlPlayer0: true, controlPlayer1: false, cmd => emitted.Add(cmd));
            Assert.AreEqual(1, afterClear);
        }

        // ---- 3. CommandScheduler 动态 ApplyDelayTicks 窗口 ----

        [Test]
        public void CommandScheduler支持动态窗口与启动参数覆盖()
        {
            Environment.SetEnvironmentVariable(CommandScheduler.DelayEnvVar, null);
            int normal = CommandScheduler.ConfigureFromStartup(Array.Empty<string>(), fastCadence: false);
            Assert.AreEqual(CommandScheduler.DefaultNormalDelayTicks, normal);
            Assert.AreEqual(6, normal);

            int cliSpace = CommandScheduler.ConfigureFromStartup(new[] { "-gfdelay", "14" }, fastCadence: false);
            Assert.AreEqual(14, cliSpace);

            int cliEq = CommandScheduler.ConfigureFromStartup(new[] { "-gfdelay=22" }, fastCadence: false);
            Assert.AreEqual(22, cliEq);

            Environment.SetEnvironmentVariable(CommandScheduler.DelayEnvVar, "18");
            int fromEnv = CommandScheduler.ConfigureFromStartup(Array.Empty<string>(), fastCadence: false);
            Assert.AreEqual(18, fromEnv);
            Environment.SetEnvironmentVariable(CommandScheduler.DelayEnvVar, null);

            int fast = CommandScheduler.ConfigureFromStartup(Array.Empty<string>(), fastCadence: true);
            Assert.AreEqual(CommandScheduler.DefaultFastCadenceDelayTicks, fast);

            var inject = NetConditionConfig.Parse("delay_ms=200,jitter_ms=80");
            int fastInject = CommandScheduler.ConfigureFromStartup(Array.Empty<string>(), fastCadence: true, injectConfig: inject);
            Assert.Greater(fastInject, CommandScheduler.DefaultFastCadenceDelayTicks,
                "弱网注入启用时动态 ApplyDelayTicks 应大于普通高频窗口");

            int clampedHigh = CommandScheduler.ConfigureFromStartup(new[] { "-gfdelay", "999" }, fastCadence: false);
            Assert.AreEqual(CommandScheduler.MaxApplyDelayTicks, clampedHigh);
        }

        // ---- 4. NetConditionInjector 延迟 / 丢包 / 乱序 / 重复 / 复位 ----

        [Test]
        public void NetConditionInjector未启用时零开销直通()
        {
            var logs = new List<string>();
            var injector = new NetConditionInjector(NetConditionConfig.Disabled, logs.Add);
            Assert.IsFalse(injector.IsEnabled);

            var forwarded = new List<PlayerCommand>();
            var cmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 1, Tick = 5, UnitId = 10, TargetX = 1, TargetY = 2 });
            injector.Submit(cmd, nowMs: 1000, forwarded.Add);

            Assert.AreEqual(1, forwarded.Count);
            Assert.AreEqual(0, injector.PendingCount);
            Assert.IsEmpty(logs);
        }

        [Test]
        public void NetConditionInjector按延迟与抖动按时释放()
        {
            var logs = new List<string>();
            var cfg = NetConditionConfig.Parse("delay_ms=100,jitter_ms=20,seed=12345");
            var injector = new NetConditionInjector(cfg, logs.Add);
            Assert.IsTrue(injector.IsEnabled);

            var forwarded = new List<PlayerCommand>();
            injector.Submit(CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 1, UnitId = 1 }), 1000, forwarded.Add);
            injector.Submit(CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 1, UnitId = 2 }), 1000, forwarded.Add);

            Assert.AreEqual(0, forwarded.Count);
            Assert.AreEqual(2, injector.PendingCount);

            injector.FlushDue(1099, forwarded.Add);
            Assert.AreEqual(0, forwarded.Count, "100ms 延迟未到期前不得提前释放");

            injector.FlushDue(1125, forwarded.Add);
            Assert.AreEqual(2, forwarded.Count, "超过 delay+jitter 后必须全部释放");
            Assert.AreEqual(0, injector.PendingCount);
            Assert.AreEqual(2, logs.Count);
            Assert.That(logs[0], Does.Contain("NET_INJECT kind=Move action=delay"));
        }

        [Test]
        public void NetConditionInjector支持丢包与乱序与重复及Reset()
        {
            // 1) 100% 丢包
            var dropLogs = new List<string>();
            var dropInjector = new NetConditionInjector(NetConditionConfig.Parse("loss_pct=100,seed=7"), dropLogs.Add);
            var dropOut = new List<PlayerCommand>();
            for (int i = 0; i < 5; i++)
                dropInjector.Submit(CommandCodec.FromMove(new MoveCommand { UnitId = i + 1 }), 100, dropOut.Add);
            dropInjector.FlushDue(5000, dropOut.Add);
            Assert.AreEqual(0, dropOut.Count);
            Assert.AreEqual(5, dropInjector.DroppedCount);
            Assert.That(dropLogs[0], Does.Contain("action=drop"));

            // 2) 100% 乱序：第二条必须先于第一条到达
            var reorderLogs = new List<string>();
            var reorderInjector = new NetConditionInjector(NetConditionConfig.Parse("delay_ms=100,reorder_pct=100,seed=99"), reorderLogs.Add);
            var reorderOut = new List<PlayerCommand>();
            reorderInjector.Submit(CommandCodec.FromMove(new MoveCommand { UnitId = 101 }), 0, reorderOut.Add);
            reorderInjector.Submit(CommandCodec.FromMove(new MoveCommand { UnitId = 102 }), 0, reorderOut.Add);
            reorderInjector.FlushDue(200, reorderOut.Add);
            Assert.AreEqual(2, reorderOut.Count);
            Assert.AreEqual(102, reorderOut[0].IntA, "100% 乱序下后发指令应先交付");
            Assert.AreEqual(101, reorderOut[1].IntA);
            Assert.AreEqual(1, reorderInjector.ReorderedCount);
            Assert.That(reorderLogs[1], Does.Contain("action=reorder"));

            // 3) 100% 重复
            var dupLogs = new List<string>();
            var dupInjector = new NetConditionInjector(NetConditionConfig.Parse("delay_ms=50,dup_pct=100,seed=11"), dupLogs.Add);
            var dupOut = new List<PlayerCommand>();
            dupInjector.Submit(CommandCodec.FromMove(new MoveCommand { UnitId = 201 }), 0, dupOut.Add);
            dupInjector.FlushDue(200, dupOut.Add);
            Assert.AreEqual(2, dupOut.Count);
            Assert.AreEqual(1, dupInjector.DuplicatedCount);

            // 4) Reset 清空跨局残留
            dupInjector.Submit(CommandCodec.FromMove(new MoveCommand { UnitId = 202 }), 300, dupOut.Add);
            Assert.Greater(dupInjector.PendingCount, 0);
            dupInjector.Reset();
            Assert.AreEqual(0, dupInjector.PendingCount);
            Assert.AreEqual(0, dupInjector.SubmittedCount);
        }

        [Test]
        public void NetConditionConfig支持Args与Env解析()
        {
            var fromArgs = NetConditionConfig.ResolveSpecFromEnvironmentAndArgs(
                new[] { "-gfhost", "-gfnetinject", "delay_ms=80,loss_pct=5,reorder_pct=10" });
            var parsed = NetConditionConfig.Parse(fromArgs);
            Assert.AreEqual(80, parsed.DelayMs);
            Assert.AreEqual(5, parsed.LossPct);
            Assert.AreEqual(10, parsed.ReorderPct);

            Environment.SetEnvironmentVariable(NetConditionConfig.EnvVar, "delay_ms=150,jitter_ms=30,seed=999");
            var fromEnv = NetConditionConfig.ResolveSpecFromEnvironmentAndArgs(Array.Empty<string>());
            var parsedEnv = NetConditionConfig.Parse(fromEnv);
            Assert.AreEqual(150, parsedEnv.DelayMs);
            Assert.AreEqual(30, parsedEnv.JitterMs);
            Assert.AreEqual(999UL, parsedEnv.Seed);
        }

        [Test]
        public void MoveProbe开启迷雾时剔除敌方单位而关闭迷雾时保留全量单位()
        {
            UnitRuntime.ResetIds();
            var w = NewWorld(2026, (0, "france"), (1, "germany"));
            for (int side = 0; side < 2; side++)
            for (int i = 0; i < 10; i++)
                w.Combat.Spawn("rifle", side, new Vector2((i - 4.5f) * 40f, side == 0 ? -160f : 160f));
            Assert.AreEqual(20, w.Combat.Units.Count);

            var fogFrame = new GlobalFire.Presentation.PresentationFrame();
            fogFrame.Capture(w, 0, fogOfWar: true);
            Assert.AreEqual(10, fogFrame.Units.Count, "开启战争迷雾时 Host 仅应观测己方 10 个单位");

            var probeFrame = new GlobalFire.Presentation.PresentationFrame();
            probeFrame.Capture(w, 0, fogOfWar: false);
            Assert.AreEqual(20, probeFrame.Units.Count, "MoveProbe 探针模式关闭迷雾时应保留全部 20 个单位");
        }
    }
}
