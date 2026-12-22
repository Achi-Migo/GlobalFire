using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Net;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 联机桥接层：管理 Photon Fusion 启动、开局门控、Host 校验盖章与按 Tick 指令泵入。
    /// </summary>
    internal sealed class NetworkMatchBridge
    {
        CommandValidator _validator;
        CommandScheduler _scheduler;
        CommandExecutor _executor;
        PhotonTransport _transport;
        GameObject _transportGo;
        GameObject _selfTestGo;

        // ---- 校验和心跳（P4）----
        // 线程模型：心跳只在逻辑线程（TickChecksumHeartbeat）计算与比对；
        // Rpc 回调在主线程触发，经 _checksumLock 保护的待处理队列转交逻辑线程，
        // 与 CommandRelay 的指令队列同一套「主线程入队、逻辑线程消费」模式。
        readonly object _checksumLock = new();
        readonly List<(int tick, uint value)> _checksumInbox = new();
        readonly List<(int tick, uint value)> _checksumOutbox = new();
        readonly List<(int tick, uint value)> _checksumFlushScratch = new();
        ChecksumHeartbeat _heartbeat;
        CommandRelay _heartbeatRelay;          // 订阅/退订用

        // ---- Host 开局握手同步 ----
        bool _clientHelloSent;
        bool _handshakeSent;
        bool _handshakeReceived;
        long _hostWaitingPeerStartMs;
        string _pendingClientFaction;

        public bool IsHandshakeComplete => _handshakeReceived;

        public void ResetQueues(bool resetHandshake = true)
        {
            _validator = null;
            _scheduler = null;
            _executor = null;
            if (resetHandshake)
            {
                _clientHelloSent = false;
                _handshakeSent = false;
                _handshakeReceived = false;
                _hostWaitingPeerStartMs = 0;
                _pendingClientFaction = null;
                if (CommandRelay.IsActive)
                    CommandRelay.Instance.ResetHandshakeAndInjector();
            }
            else if (CommandRelay.IsActive)
            {
                CommandRelay.Instance.Injector?.Reset();
            }
            DetachHeartbeat();
            lock (_checksumLock)
            {
                _checksumInbox.Clear();
                _checksumOutbox.Clear();
            }
        }

        /// <summary>联机开局后挂载心跳（幂等）。单机模式不调用，零开销直通。</summary>
        public void AttachHeartbeat(GameBootstrap.NetMode mode, Action<string> trace)
        {
            if (!CommandRelay.IsActive) return;
            var relay = CommandRelay.Instance;
            if (relay == null) return;
            if (_heartbeat != null && ReferenceEquals(_heartbeatRelay, relay)) return;

            DetachHeartbeat();
            // 日志角色按本端身份标注：host=Host 端值，client=Client 端值（net_check 可对账）。
            bool isHost = mode == GameBootstrap.NetMode.Host;
            _heartbeat = new ChecksumHeartbeat(
                onMismatch: (tick, local, peer) =>
                    trace?.Invoke(isHost
                        ? $"NET_CHECKSUM_MISMATCH host={local:X8} client={peer:X8} tick={tick}"
                        : $"NET_CHECKSUM_MISMATCH host={peer:X8} client={local:X8} tick={tick}"),
                onMatch: (tick, value) =>
                    trace?.Invoke($"NET_CHECKSUM tick={tick} value={value:X8}"));
            _heartbeatRelay = relay;
            relay.ChecksumReceived += OnChecksumReceived;
        }

        void DetachHeartbeat()
        {
            if (_heartbeatRelay != null)
                _heartbeatRelay.ChecksumReceived -= OnChecksumReceived;
            _heartbeatRelay = null;
            _heartbeat?.Reset();
            _heartbeat = null;
        }

        /// <summary>Rpc 回调（主线程）：入待处理队列，逻辑线程消费。</summary>
        void OnChecksumReceived(int tick, uint value)
        {
            lock (_checksumLock) _checksumInbox.Add((tick, value));
        }

        /// <summary>
        /// 逻辑线程每 tick 调用：到期计算本端校验和、消费对端值并比对、
        /// 经 CommandRelay 上报本端值。单机/未挂载时直接返回（零开销）。
        /// </summary>
        public void TickChecksumHeartbeat(GameWorld world, Action<string> trace)
        {
            if (_heartbeat == null || world == null) return;
            if (!ChecksumHeartbeat.ShouldCompute(world.Tick)) return;

            // 先消费对端已到值（Rpc 异步，可能早于本端计算到达）
            lock (_checksumLock)
            {
                for (int i = 0; i < _checksumInbox.Count; i++)
                    _heartbeat.ReceivePeer(_checksumInbox[i].value, _checksumInbox[i].tick);
                _checksumInbox.Clear();
            }

            var local = _heartbeat.Tick(world);
            if (local == null) return;

            // 主线程才能调 Rpc：用 lock 保护队列排入待上报列表，由 Update 消费，避免跨线程撕裂。
            lock (_checksumLock)
                _checksumOutbox.Add((world.Tick, local.Value));
        }

        /// <summary>主线程 Update 调用：把待上报校验和经 Rpc 发出。</summary>
        public void FlushChecksumReport()
        {
            _checksumFlushScratch.Clear();
            lock (_checksumLock)
            {
                if (_checksumOutbox.Count == 0) return;
                _checksumFlushScratch.AddRange(_checksumOutbox);
                _checksumOutbox.Clear();
            }
            var relay = CommandRelay.Instance;
            if (relay == null) return;
            for (int i = 0; i < _checksumFlushScratch.Count; i++)
                relay.SendChecksum(_checksumFlushScratch[i].tick, _checksumFlushScratch[i].value);
        }

        public void Start(GameBootstrap.NetMode mode, string sessionName, bool rpcSelfTest, bool moveOnly, Action<string> trace)
        {
            Shutdown();
            if (mode == GameBootstrap.NetMode.None) return;

            _transportGo = new GameObject("PhotonTransport");
            _transport = _transportGo.AddComponent<PhotonTransport>();

            if (mode == GameBootstrap.NetMode.Host)
            {
                trace?.Invoke("NET_START mode=Host");
                _transport.StartHost(sessionName);
            }
            else
            {
                trace?.Invoke("NET_START mode=Client");
                _transport.StartClient(sessionName);
            }

            if (rpcSelfTest || moveOnly)
            {
                _selfTestGo = new GameObject("NetRpcSelfTest");
                var test = _selfTestGo.AddComponent<NetRpcSelfTest>();
                test.MoveOnly = moveOnly;
                trace?.Invoke(test.MoveOnly ? "MOVE_SELFTEST armed hz=10 perSide=10" : "RPC_SELFTEST armed");
            }
        }

        public void Shutdown()
        {
            if (_transport != null) _transport.Shutdown();
            if (_transportGo != null) UnityEngine.Object.Destroy(_transportGo);
            if (_selfTestGo != null) UnityEngine.Object.Destroy(_selfTestGo);
            _transport = null;
            _transportGo = null;
            _selfTestGo = null;
            ResetQueues();
        }

        public static bool NetworkReady(GameBootstrap.NetMode mode)
        {
            if (!CommandRelay.IsActive) return false;
            var relay = CommandRelay.Instance;
            if (relay == null) return false;
            if (mode == GameBootstrap.NetMode.Host)
                return relay.IsHost && relay.ConnectedPlayers >= 2;
            return !relay.IsHost;
        }

        public void NotifyHandshakeReady() => _transport?.NotifyHandshakeReady();

        public void NotifyMatchStarted() => _transport?.NotifyMatchStarted();

        /// <summary>
        /// 推进开局握手状态机：Client 发送期望阵营，Host 在双方到齐后广播权威握手载荷，
        /// 两端在收到握手载荷后返回 true 并交付 MatchHandshake。
        /// </summary>
        public bool PumpHandshake(
            GameBootstrap.NetMode mode,
            string localFactionId,
            Func<string, MatchHandshake> buildHostHandshake,
            out MatchHandshake handshake,
            Action<string> trace)
        {
            handshake = default;
            if (!CommandRelay.IsActive) return false;
            var relay = CommandRelay.Instance;
            if (relay == null) return false;

            if (mode == GameBootstrap.NetMode.Client && !relay.IsHost)
            {
                if (!_clientHelloSent)
                {
                    relay.SendClientHello(localFactionId);
                    _clientHelloSent = true;
                    trace?.Invoke($"NET_CLIENT_HELLO_SENT faction={localFactionId}");
                }
            }
            else if (mode == GameBootstrap.NetMode.Host && relay.IsHost && !_handshakeSent)
            {
                if (relay.TryConsumeClientHello(out var clientFaction) && !string.IsNullOrWhiteSpace(clientFaction))
                    _pendingClientFaction = clientFaction.Trim();

                if (relay.ConnectedPlayers >= 2)
                {
                    long nowMs = Stopwatch.GetTimestamp() * 1000L / Stopwatch.Frequency;
                    if (_hostWaitingPeerStartMs == 0) _hostWaitingPeerStartMs = nowMs;
                    if (_pendingClientFaction != null || nowMs - _hostWaitingPeerStartMs >= 600)
                    {
                        var hs = buildHostHandshake(_pendingClientFaction);
                        relay.BroadcastMatchHandshake(hs);
                        _handshakeSent = true;
                        trace?.Invoke($"NET_HOST_HANDSHAKE_SENT seed={hs.Seed} p0={hs.P0FactionId} p1={hs.P1FactionId} map={hs.MapId} weather={hs.WeatherId} hz={hs.SimHz}");
                    }
                }
            }

            if (!_handshakeReceived && relay.TryConsumeMatchHandshake(out handshake))
            {
                _handshakeReceived = true;
                return true;
            }

            return false;
        }

        public string StatusSummary(GameBootstrap.NetMode mode)
        {
            if (mode == GameBootstrap.NetMode.None) return Loc.Get("net.status.offline");
            if (_transport != null && _transport.State.State == SessionState.Disconnected)
                return Loc.Get("net.status.error", _transport.State.LastError);
            if (!CommandRelay.IsActive || (_transport != null && _transport.State.State == SessionState.Connecting))
                return Loc.Get("net.status.connecting");
            var relay = CommandRelay.Instance;
            int players = relay != null ? relay.ConnectedPlayers : 0;
            bool inMatch = _transport == null || _transport.State.State == SessionState.InMatch;
            return NetworkReady(mode) && inMatch && _handshakeReceived
                ? Loc.Get("net.status.synced", mode, players)
                : Loc.Get("net.status.waiting", mode, players);
        }

        public void ProcessHostInbox(int authoritativeTick, bool moveOnly, Action<string> trace)
        {
            if (!CommandRelay.IsActive) return;
            var relay = CommandRelay.Instance;
            if (relay == null || !relay.IsHost) return;

            if (moveOnly && relay.InboxCount < NetRpcSelfTest.MoveCommands) return;
            var inbox = relay.DrainInbox();
            if (inbox == null || inbox.Count == 0) return;

            _validator ??= new CommandValidator
            {
                MaxPastTickWindow = Math.Max(120, CommandScheduler.ApplyDelayTicks * 4)
            };
            int applyTick = authoritativeTick + CommandScheduler.ApplyDelayTicks;
            int accepted = 0, rejected = 0;

            for (int i = 0; i < inbox.Count; i++)
            {
                var cmd = inbox[i];
                var err = moveOnly && cmd.Kind != CommandKind.Move
                    ? "move_only"
                    : _validator.Validate(cmd, authoritativeTick);
                if (err != null)
                {
                    rejected++;
                    trace?.Invoke($"NET_CMD_REJECT {err}");
                    continue;
                }
                cmd.Tick = applyTick;
                relay.Broadcast(cmd);
                accepted++;
            }
            _validator.PruneBefore(authoritativeTick);
            if (accepted > 0 || rejected > 0)
                trace?.Invoke($"NET_HOST_ACCEPT accepted={accepted} rejected={rejected} tick={authoritativeTick}");
        }

        public void PumpCommands(GameWorld world, MoveProbe moveProbe, Action<string> trace)
        {
            if (!CommandRelay.IsActive || world == null) return;
            var relay = CommandRelay.Instance;
            if (relay == null) return;

            _scheduler ??= new CommandScheduler();
            var confirmed = relay.DrainConfirmed();
            if (confirmed != null && confirmed.Count > 0)
                _scheduler.EnqueueRange(confirmed);

            if (_scheduler.PendingCount == 0) return;

            _executor ??= new CommandExecutor(world);
            var (applied, rejected, late) = _scheduler.ExecuteDue(world, _executor);
            if (applied > 0 || rejected > 0 || late > 0)
            {
                trace?.Invoke($"NET_CMD_APPLIED applied={applied} rejected={rejected} late={late} tick={world.Tick}" +
                              (moveProbe != null ? " kind=Move" : ""));
                moveProbe?.RecordApplied(world.Tick, applied, rejected, late);
            }
        }
    }
}
