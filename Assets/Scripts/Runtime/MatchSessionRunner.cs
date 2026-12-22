using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Presentation;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 对局逻辑线程会话运行器：统一管理确定性逻辑线程生命周期、线程安全的 Trace 日志、
    /// 本地指令队列与 FrameExchange 双缓冲快照发布。
    /// </summary>
    public sealed class MatchSessionRunner
    {
        static readonly object _traceLock = new();
        static string _tracePath = "";

        readonly FrameExchange _exchange = new();
        readonly ConcurrentQueue<PlayerCommand> _local = new();
        readonly ConcurrentQueue<PlayerCommand> _aiQueue = new();
        readonly SkirmishAiDirector _ai = new();

        Thread _logicThread;
        ManualResetEventSlim _wakeEvent;
        volatile bool _logicRun;

        volatile bool _autoPlay = true;
        volatile bool _player0AiAssist = true;
        volatile bool _pureHuman10Hz;
        volatile bool _userSetSpeed;
        volatile bool _clearCaptureAssignPending;
        volatile float _simSpeed = 4f;
        volatile int _simHz = 10;
        volatile int _netTickSnapshot;
        volatile bool _netGateLogged;
        volatile GameBootstrap.NetMode _netMode;
        volatile bool _rpcSelfTest;

        public Action<PlayerCommand> AiCommandSink { get; set; }

        public bool IsRunning => _logicThread != null && _logicThread.IsAlive;
        public int NetTickSnapshot => _netTickSnapshot;
        public bool NetGateLogged { get => _netGateLogged; set => _netGateLogged = value; }
        public bool AutoPlay { get => _autoPlay; set => _autoPlay = value; }
        public bool Player0AiAssist { get => _player0AiAssist; set => _player0AiAssist = value; }
        public bool PureHuman10Hz { get => _pureHuman10Hz; set => _pureHuman10Hz = value; }
        public bool UserSetSpeed { get => _userSetSpeed; set => _userSetSpeed = value; }
        public float SimSpeed { get => _simSpeed; set => _simSpeed = value; }
        public int SimHz { get => _simHz; set => _simHz = Math.Clamp(value, 1, 125); }
        public GameBootstrap.NetMode NetMode { get => _netMode; set => _netMode = value; }
        public bool RpcSelfTest { get => _rpcSelfTest; set => _rpcSelfTest = value; }
        public int LocalQueueCount => _local.Count;
        public int AiQueueCount => _aiQueue.Count;

        public static void InitTrace(string roleSuffix, bool truncate = true)
        {
            var path = Path.Combine(Application.persistentDataPath, $"runtime_trace{roleSuffix}.log");
            InitTraceAtPath(path, truncate);
        }

        /// <summary>在主线程固定解析并缓存日志路径，避免后台线程访问 Application.persistentDataPath。</summary>
        public static void InitTraceAtPath(string fullPath, bool truncate = true)
        {
            lock (_traceLock)
            {
                _tracePath = fullPath ?? "";
                if (!truncate || string.IsNullOrEmpty(_tracePath)) return;
                try
                {
                    var dir = Path.GetDirectoryName(_tracePath);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(_tracePath, "");
                }
                catch { }
            }
        }

        public static void Trace(string msg)
        {
            lock (_traceLock)
            {
                if (!string.IsNullOrEmpty(_tracePath))
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(_tracePath);
                        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                        File.AppendAllText(_tracePath, $"{DateTime.Now:HH:mm:ss.fff} {msg}\n");
                    }
                    catch { }
                }
            }
            Debug.Log(msg);
        }

        public void RequestClearAiCaptureAssign() => _clearCaptureAssignPending = true;

        public void SetAiDifficulty(int difficulty) => _ai.DifficultyLevel = Math.Clamp(difficulty, 0, 2);

        public void ClearAi()
        {
            _ai.Clear();
            while (_aiQueue.TryDequeue(out _)) { }
            _clearCaptureAssignPending = false;
        }

        public void EnqueueLocal(PlayerCommand cmd)
        {
            if (_local.Count < 128) _local.Enqueue(cmd);
        }

        public void ClearLocal()
        {
            while (_local.TryDequeue(out _)) { }
        }

        public void PublishFrame(GameWorld world, int localPlayerId)
        {
            if (world == null) return;
            _exchange.Publish(world, localPlayerId);
        }

        public PresentationFrame ReadFrame() => _exchange.Read();

        internal bool Start(Func<GameWorld> worldProvider, NetworkMatchBridge net, Action<string> trace, bool hasMoveProbe = false)
        {
            if (worldProvider == null) throw new ArgumentNullException(nameof(worldProvider));
            int stepCount = 0;
            return StartLoop(() => StepWorldOnce(worldProvider(), net, trace, hasMoveProbe, ref stepCount));
        }

        /// <summary>启动自定义步进循环（供正常对局与线程生命周期单测共用）。</summary>
        public bool StartLoop(Func<int> stepAndGetDelayMs)
        {
            if (stepAndGetDelayMs == null) throw new ArgumentNullException(nameof(stepAndGetDelayMs));
            if (!Stop(1000)) return false;

            _wakeEvent = new ManualResetEventSlim(false);
            _logicRun = true;
            _logicThread = new Thread(() => RunLoop(stepAndGetDelayMs))
            {
                IsBackground = true,
                Name = "GlobalFireLogic"
            };
            _logicThread.Start();
            return true;
        }

        /// <summary>安全请求退出并等待逻辑线程结束；返回 false 表示旧线程超时未退出，调用方严禁重建世界。</summary>
        public bool Stop(int timeoutMs = 1000)
        {
            _logicRun = false;
            try { _wakeEvent?.Set(); } catch (ObjectDisposedException) { }

            var thread = _logicThread;
            if (thread == null)
            {
                DisposeWakeEvent();
                return true;
            }

            bool joined = thread.Join(timeoutMs);
            if (!joined)
            {
                Trace($"LOGIC_THREAD_STOP_TIMEOUT timeoutMs={timeoutMs}");
                return false;
            }

            _logicThread = null;
            DisposeWakeEvent();
            return true;
        }

        void DisposeWakeEvent()
        {
            var ev = _wakeEvent;
            _wakeEvent = null;
            try { ev?.Dispose(); } catch { }
        }

        void RunLoop(Func<int> stepAndGetDelayMs)
        {
            while (_logicRun)
            {
                int stepMs = 20;
                try
                {
                    stepMs = stepAndGetDelayMs();
                }
                catch (Exception e)
                {
                    Trace($"LOGIC_THREAD_ERROR {e.GetType().Name}: {e.Message}");
                    _logicRun = false;
                    break;
                }

                if (!_logicRun) break;
                var ev = _wakeEvent;
                if (ev != null && stepMs > 0)
                {
                    try { ev.Wait(stepMs); } catch (ObjectDisposedException) { break; }
                }
            }
        }

        int StepWorldOnce(GameWorld world, NetworkMatchBridge net, Action<string> trace, bool hasMoveProbe, ref int stepCount)
        {
            int netStepMs = (hasMoveProbe || _rpcSelfTest)
                ? 8
                : Mathf.Clamp(Mathf.RoundToInt(1000f / Math.Max(1, _simHz)), 8, 200);
            int stepMs = _netMode != GameBootstrap.NetMode.None
                ? netStepMs
                : Mathf.Clamp(Mathf.RoundToInt(100f / Mathf.Max(0.5f, _simSpeed)), 8, 200);

            if (world == null || world.IsOver) return 20;

            if (_netMode != GameBootstrap.NetMode.None && !NetworkMatchBridge.NetworkReady(_netMode))
                return 50;

            if (_netMode != GameBootstrap.NetMode.None && !_netGateLogged)
            {
                _netGateLogged = true;
                GameBootstrap.NetworkGateOpen = true;
                net?.AttachHeartbeat(_netMode, trace);
                trace?.Invoke($"NET_GATE_OPEN mode={_netMode} players={CommandRelay.Instance?.ConnectedPlayers ?? 0}");
            }

            ProcessLocal(world, trace);
            if (!_autoPlay) return 50;

            if (_clearCaptureAssignPending)
            {
                _ai.Clear();
                while (_aiQueue.TryDequeue(out _)) { }
                _clearCaptureAssignPending = false;
            }
            int interval = Math.Max(1, _ai.DecisionIntervalTicks);
            if (stepCount % interval == 0)
            {
                bool ai0 = _player0AiAssist && (!_pureHuman10Hz || _netMode == GameBootstrap.NetMode.None);
                bool ai1 = _netMode == GameBootstrap.NetMode.None || _rpcSelfTest;
                var sink = AiCommandSink;
                _ai.Step(world, ai0, ai1, cmd =>
                {
                    if (sink != null) sink(cmd);
                    else _aiQueue.Enqueue(cmd);
                });
            }
            ProcessAiQueue(world);

            _netTickSnapshot = world.Tick;
            if (_netMode != GameBootstrap.NetMode.None && net != null)
            {
                net.PumpCommands(world, null, trace);
                // 校验和心跳（P4）：仅联机模式，每 100 tick 一次；单机零开销直通
                net.TickChecksumHeartbeat(world, trace);
            }

            world.Step();
            PublishFrame(world, _netMode == GameBootstrap.NetMode.Client ? 1 : 0);
            stepCount++;

            if (stepCount == 1) trace?.Invoke($"LOGIC_THREAD_START tick={world.Tick}");
            if (stepCount % 200 == 0)
                trace?.Invoke($"TICK tick={world.Tick} t={world.Time:F1}s alive={world.Combat.CountAlive(0)}v{world.Combat.CountAlive(1)} res0={world.Economy.Resources[0]}");

            return stepMs;
        }

        void ProcessAiQueue(GameWorld world)
        {
            if (_aiQueue.IsEmpty) return;
            var exec = new CommandExecutor(world);
            while (_aiQueue.TryDequeue(out var cmd))
                exec.Execute(cmd);
        }

        void ProcessLocal(GameWorld world, Action<string> trace)
        {
            if (_local.IsEmpty) return;
            var exec = new CommandExecutor(world);
            while (_local.TryDequeue(out var cmd))
            {
                int before = world.Economy.Resources[cmd.PlayerId];
                if (exec.Execute(cmd))
                    trace?.Invoke($"VISUAL_ACTION kind={cmd.Kind.ToString().ToLowerInvariant()} before={before} after={world.Economy.Resources[cmd.PlayerId]}");
            }
            PublishFrame(world, _netMode == GameBootstrap.NetMode.Client ? 1 : 0);
        }
    }
}
