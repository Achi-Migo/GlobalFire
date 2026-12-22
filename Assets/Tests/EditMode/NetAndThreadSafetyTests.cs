using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Runtime;
using GlobalFire.UI;

namespace GlobalFire.Tests
{
    public class NetAndThreadSafetyTests : GameTestBase
    {
        [TearDown]
        public void CleanupStaticState()
        {
            BattleView.Reset();
            MatchSessionRunner.InitTraceAtPath("", truncate: false);
        }

        // ---- 1. CommandValidator: NaN / Infinity / Tick 窗口 / MoveBatch ----

        [Test]
        public void Validator拒绝NaN与Infinity坐标()
        {
            var v = new CommandValidator();
            var cases = new[]
            {
                (float.NaN, 0f),
                (0f, float.NaN),
                (float.PositiveInfinity, 10f),
                (10f, float.NegativeInfinity),
                (float.NaN, float.NaN)
            };

            foreach (var (x, y) in cases)
            {
                var cmd = CommandCodec.FromMove(new MoveCommand
                {
                    PlayerId = 0, Tick = 10, UnitId = 1, TargetX = x, TargetY = y
                });
                var err = v.Validate(cmd, authoritativeTick: 10);
                Assert.IsNotNull(err, $"坐标 ({x},{y}) 必须被拒绝");
            }
        }

        [Test]
        public void Validator校验Tick合理窗口()
        {
            var v = new CommandValidator { MaxFutureTickDrift = 2, MaxPastTickWindow = 120 };

            var neg = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = -1, UnitId = 1 });
            Assert.IsNotNull(v.Validate(neg, authoritativeTick: 10), "负数 tick 应被拒绝");

            var stale = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 5, UnitId = 1 });
            Assert.IsNotNull(v.Validate(stale, authoritativeTick: 500), "过期重放 tick 应被拒绝");

            var future = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 503, UnitId = 1 });
            Assert.IsNotNull(v.Validate(future, authoritativeTick: 500), "远超未来窗口的 tick 应被拒绝");

            var validPast = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 450, UnitId = 1 });
            Assert.IsNull(v.Validate(validPast, authoritativeTick: 500), "窗口内滞后 tick 应放行");

            var validFuture = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 502, UnitId = 1 });
            Assert.IsNull(v.Validate(validFuture, authoritativeTick: 500), "窗口内轻微超前 tick 应放行");
        }

        [Test]
        public void MoveBatch绕过单Tick32指令限流并完整执行()
        {
            var w = NewWorld(2026, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            const int count = 60;
            var ids = new int[count];
            var units = new GlobalFire.Units.UnitRuntime[count];
            for (int i = 0; i < count; i++)
            {
                units[i] = w.Combat.Spawn("rifle", 0, new Vector2(-200f + (i % 10) * 12f, -200f + (i / 10) * 12f));
                ids[i] = units[i].Id;
            }
            var enemy = w.Combat.Spawn("rifle", 1, new Vector2(300f, 300f));

            var mixedIds = new int[count + 1];
            Array.Copy(ids, mixedIds, count);
            mixedIds[count] = enemy.Id; // 混入敌方单位检验越权隔离

            var cmd = CommandCodec.FromMoveBatch(new MoveBatchCommand
            {
                PlayerId = 0,
                Tick = w.Tick,
                UnitIds = mixedIds,
                TargetX = 120f,
                TargetY = 80f
            });

            var validator = new CommandValidator();
            Assert.AreEqual(32, validator.MaxCommandsPerTick);
            Assert.IsNull(validator.Validate(cmd, w.Tick), "60+1 单位 MoveBatch 仅占 1 条配额，不得被 32 限流拒绝");

            var exec = new CommandExecutor(w);
            Assert.IsTrue(exec.Execute(cmd));

            for (int i = 0; i < count; i++)
            {
                Assert.IsTrue(units[i].HasMoveOrder, $"己方单位 #{i} 必须收到移动指令");
                Assert.LessOrEqual(Vector2.Distance(units[i].MoveTarget, new Vector2(120f, 80f)), 160f);
            }
            Assert.IsFalse(enemy.HasMoveOrder, "批量移动不得越权控制敌方单位");
        }

        [Test]
        public void AttackMoveBatch校验与编解码及执行()
        {
            var w = NewWorld(2027, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            const int count = 50;
            var ids = new int[count];
            var units = new GlobalFire.Units.UnitRuntime[count];
            for (int i = 0; i < count; i++)
            {
                units[i] = w.Combat.Spawn("tank", 0, new Vector2(-150f + i * 3f, -150f));
                ids[i] = units[i].Id;
            }

            var batch = new AttackMoveBatchCommand
            {
                PlayerId = 0,
                Tick = w.Tick,
                UnitIds = ids,
                TargetX = 200f,
                TargetY = 200f
            };
            var generic = CommandCodec.FromAttackMoveBatch(batch);
            Assert.AreEqual(CommandKind.AttackMoveBatch, generic.Kind);
            var roundTrip = CommandCodec.ToAttackMoveBatch(generic);
            CollectionAssert.AreEqual(ids, roundTrip.UnitIds);

            var v = new CommandValidator();
            Assert.IsNull(v.Validate(generic, w.Tick));
            Assert.IsNotNull(v.Validate(new PlayerCommand { Kind = CommandKind.MoveBatch, PlayerId = 0, Tick = w.Tick, UnitIds = Array.Empty<int>() }, w.Tick));

            var exec = new CommandExecutor(w);
            Assert.IsTrue(exec.Execute(generic));
            for (int i = 0; i < count; i++)
            {
                Assert.IsTrue(units[i].HasAttackMoveOrder);
                Assert.IsFalse(units[i].HasMoveOrder);
            }
        }

        // ---- 2. MatchSessionRunner: 线程生命周期 Join 校验 & Trace 并发锁 ----

        [Test]
        public void MatchSessionRunner正常起停校验Join返回True()
        {
            var runner = new MatchSessionRunner();
            int ticks = 0;
            Assert.IsTrue(runner.StartLoop(() =>
            {
                Interlocked.Increment(ref ticks);
                return 5;
            }));
            Assert.IsTrue(runner.IsRunning);

            var sw = System.Diagnostics.Stopwatch.StartNew();
            while (Volatile.Read(ref ticks) < 3 && sw.ElapsedMilliseconds < 500)
                Thread.Sleep(5);

            Assert.GreaterOrEqual(Volatile.Read(ref ticks), 3);
            Assert.IsTrue(runner.Stop(1000), "正常逻辑线程必须在 1000ms 内 Join 退出");
            Assert.IsFalse(runner.IsRunning);
        }

        [Test]
        public void MatchSessionRunner线程超时未退出时Stop返回False()
        {
            LogAssert.Expect(LogType.Log, new System.Text.RegularExpressions.Regex("LOGIC_THREAD_STOP_TIMEOUT"));

            var runner = new MatchSessionRunner();
            using var entered = new ManualResetEventSlim(false);
            using var release = new ManualResetEventSlim(false);

            Assert.IsTrue(runner.StartLoop(() =>
            {
                entered.Set();
                release.Wait(2000);
                return 5;
            }));
            Assert.IsTrue(entered.Wait(1000));

            Assert.IsFalse(runner.Stop(50), "阻塞线程未在超时内退出时 Stop 必须返回 false");
            Assert.IsTrue(runner.IsRunning);

            release.Set();
            Assert.IsTrue(runner.Stop(1000), "解除阻塞后再次 Stop 应成功 Join");
            Assert.IsFalse(runner.IsRunning);
        }

        [Test]
        public void Trace多线程并发写入无异常且行完整()
        {
            string tempLog = Path.Combine(Path.GetTempPath(), $"gf_trace_test_{Guid.NewGuid():N}.log");
            try
            {
                MatchSessionRunner.InitTraceAtPath(tempLog, truncate: true);

                const int workers = 4;
                const int linesPerWorker = 25;
                var tasks = new Task[workers];
                for (int w = 0; w < workers; w++)
                {
                    int workerId = w;
                    tasks[w] = Task.Run(() =>
                    {
                        for (int i = 0; i < linesPerWorker; i++)
                            MatchSessionRunner.Trace($"CONCURRENT_TRACE w={workerId} i={i}");
                    });
                }
                Task.WaitAll(tasks);

                var lines = File.ReadAllLines(tempLog);
                Assert.AreEqual(workers * linesPerWorker, lines.Length, "并发写日志不应丢行或写穿");
            }
            finally
            {
                MatchSessionRunner.InitTraceAtPath("", truncate: false);
                if (File.Exists(tempLog)) File.Delete(tempLog);
            }
        }

        // ---- 3. PhotonTransport & CommandRelay 结构与状态契约 ----

        [Test]
        public void PhotonTransport实现INetworkRunnerCallbacks且Shutdown安全清理()
        {
            var iface = typeof(PhotonTransport).GetInterface("Fusion.INetworkRunnerCallbacks");
            Assert.IsNotNull(iface, "PhotonTransport 必须实现 Fusion.INetworkRunnerCallbacks");

            var go = new GameObject("PhotonTransport_Test");
            try
            {
                var transport = go.AddComponent<PhotonTransport>();
                Assert.IsTrue(transport.State.TryTransition(SessionState.Lobby));
                Assert.IsTrue(transport.State.TryTransition(SessionState.Connecting));
                transport.State.Fail("disconnected:Test");
                Assert.AreEqual(SessionState.Disconnected, transport.State.State);

                transport.Shutdown();
                Assert.AreEqual(SessionState.Offline, transport.State.State);
                Assert.IsFalse(transport.HasRunner);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void CommandRelay保留分片常量与公共属性()
        {
            var relayType = Type.GetType("GlobalFire.Net.CommandRelay, GlobalFire");
            Assert.IsNotNull(relayType);
            Assert.AreEqual(48, (int)relayType.GetField("MaxBatchChunkSize").GetRawConstantValue());
            Assert.IsNotNull(relayType.GetProperty("IsHost"));
            Assert.IsNotNull(relayType.GetProperty("LocalPlayerId"));
            Assert.IsNotNull(relayType.GetMethod("RpcSubmitBatch"));
            Assert.IsNotNull(relayType.GetMethod("RpcBroadcastBatch"));
        }

        // ---- 4. RtsCamera 大厅门禁 & PlayerController 编队/造兵键位分离 ----

        [Test]
        public void RtsCamera在大厅打开时阻断输入()
        {
            BattleView.ShowLobby = false;
            Assert.IsFalse(RtsCamera.ShouldBlockInput());

            BattleView.ShowLobby = true;
            Assert.IsTrue(RtsCamera.ShouldBlockInput());
        }

        [Test]
        public void 编队数字键与QWER造兵键完全分离()
        {
            KeyCode[] groupKeys =
            {
                KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.Alpha3, KeyCode.Alpha4, KeyCode.Alpha5,
                KeyCode.Alpha6, KeyCode.Alpha7, KeyCode.Alpha8, KeyCode.Alpha9, KeyCode.Alpha0
            };
            for (int i = 0; i < groupKeys.Length; i++)
                Assert.AreEqual(i, PlayerController.MapGroupDigitKey(groupKeys[i]));

            Assert.AreEqual(-1, PlayerController.MapGroupDigitKey(KeyCode.Q));
            Assert.AreEqual(-1, PlayerController.MapGroupDigitKey(KeyCode.W));
            Assert.AreEqual(-1, PlayerController.MapGroupDigitKey(KeyCode.E));
            Assert.AreEqual(-1, PlayerController.MapGroupDigitKey(KeyCode.R));

            Assert.AreEqual("rifle", PlayerController.ResolveTrainHotkey(true, false, false, false));
            Assert.AreEqual("tank", PlayerController.ResolveTrainHotkey(false, true, false, false));
            Assert.AreEqual("sniper", PlayerController.ResolveTrainHotkey(false, false, true, false));
            Assert.AreEqual("miner", PlayerController.ResolveTrainHotkey(false, false, false, true));
            Assert.IsNull(PlayerController.ResolveTrainHotkey(false, false, false, false));
        }
    }
}
