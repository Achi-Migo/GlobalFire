using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Net;

namespace GlobalFire.Runtime
{
    public readonly struct SnapshotSelfTestResult
    {
        public readonly bool Success;
        public readonly int Tick;
        public readonly int ChunkCount;
        public readonly int ByteLength;
        public readonly uint SourceChecksum;
        public readonly uint RestoredChecksum;
        public readonly uint PostStepSourceChecksum;
        public readonly uint PostStepRestoredChecksum;
        public readonly string Diagnostic;

        public SnapshotSelfTestResult(
            bool success,
            int tick,
            int chunkCount,
            int byteLength,
            uint sourceChecksum,
            uint restoredChecksum,
            uint postStepSourceChecksum,
            uint postStepRestoredChecksum,
            string diagnostic)
        {
            Success = success;
            Tick = tick;
            ChunkCount = chunkCount;
            ByteLength = byteLength;
            SourceChecksum = sourceChecksum;
            RestoredChecksum = restoredChecksum;
            PostStepSourceChecksum = postStepSourceChecksum;
            PostStepRestoredChecksum = postStepRestoredChecksum;
            Diagnostic = diagnostic;
        }
    }

    /// <summary>
    /// 联机桥接层：管理 Photon Fusion 启动、开局门控、Host 校验盖章、
    /// 分系统校验和环形缓存、断线 AI 托管开关与分片快照重连恢复通道。
    /// </summary>
    public sealed class NetworkMatchBridge
    {
        static volatile bool _aiTakeoverActiveGlobal;

        CommandValidator _validator;
        CommandScheduler _scheduler;
        CommandExecutor _executor;
        PhotonTransport _transport;
        GameObject _transportGo;
        GameObject _selfTestGo;

        // ---- 校验和心跳（P4 + 子系统环形缓存）----
        readonly object _checksumLock = new();
        readonly List<(int tick, uint value)> _checksumInbox = new();
        readonly List<(int tick, uint value)> _checksumOutbox = new();
        readonly List<(int tick, uint value)> _checksumFlushScratch = new();
        ChecksumHeartbeat _heartbeat;
        CommandRelay _heartbeatRelay;

        // ---- 断线 AI 托管 ----
        readonly object _takeoverLock = new();
        readonly SkirmishAiDirector _takeoverAi = new();
        readonly List<PlayerCommand> _takeoverOutbox = new();
        readonly List<PlayerCommand> _takeoverFlushScratch = new();
        readonly List<(int playerId, bool isAi)> _pendingAiStateUpdates = new();
        volatile bool _aiTakeoverPlayer0;
        volatile bool _aiTakeoverPlayer1;
        bool _sawMultiplePeers;
        long _lastPeerSeenMs;
        bool _disconnectTakeoverTriggered;

        // ---- 分片快照下发与重连接收 ----
        readonly object _snapshotLock = new();
        readonly List<(uint id, int tick, uint checksum, byte[] bytes)> _snapshotOutbox = new();
        readonly List<(uint id, int tick, uint checksum, byte[] bytes)> _snapshotOutboxScratch = new();
        readonly List<SnapshotChunk> _snapshotChunkScratch = new();
        readonly SnapshotReassembler _snapshotReassembler = new();
        volatile bool _pendingSnapshotCapture;
        uint _nextSnapshotId = 1;

        // ---- Host 开局握手同步 ----
        bool _clientHelloSent;
        bool _handshakeSent;
        bool _handshakeReceived;
        long _hostWaitingPeerStartMs;
        string _pendingClientFaction;

        public ChecksumRingBuffer ChecksumHistory { get; } = new ChecksumRingBuffer(128);
        public SkirmishAiDirector TakeoverAi => _takeoverAi;
        public bool EnableAiTakeoverOnDisconnect { get; set; } = true;
        public long DisconnectTimeoutMs { get; set; } = 5000;
        public bool IsHandshakeComplete => _handshakeReceived;
        public bool IsAiTakeoverActive => _aiTakeoverPlayer0 || _aiTakeoverPlayer1;
        public bool IsPlayerAiTakeover(int playerId) =>
            playerId == 0 ? _aiTakeoverPlayer0 : (playerId == 1 && _aiTakeoverPlayer1);

        public static bool CanAcceptHostTakeoverCommand(bool isHost, int playerId, bool takeover0, bool takeover1)
        {
            if (!isHost) return false;
            if (playerId == 0) return takeover0;
            if (playerId == 1) return takeover1;
            return false;
        }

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
            ChecksumHistory.Clear();
            ResetTakeoverAndSnapshotState();
        }

        void ResetTakeoverAndSnapshotState()
        {
            _aiTakeoverPlayer0 = false;
            _aiTakeoverPlayer1 = false;
            _aiTakeoverActiveGlobal = false;
            _sawMultiplePeers = false;
            _lastPeerSeenMs = 0;
            _disconnectTakeoverTriggered = false;
            _takeoverAi.Clear();
            lock (_takeoverLock)
            {
                _takeoverOutbox.Clear();
                _pendingAiStateUpdates.Clear();
            }
            lock (_snapshotLock)
            {
                _snapshotOutbox.Clear();
                _snapshotReassembler.Reset();
                _pendingSnapshotCapture = false;
                _nextSnapshotId = 1;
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
            bool isHost = mode == GameBootstrap.NetMode.Host;
            _heartbeat = new ChecksumHeartbeat(
                onMismatch: (tick, local, peer) =>
                {
                    trace?.Invoke(isHost
                        ? $"NET_CHECKSUM_MISMATCH host={local:X8} client={peer:X8} tick={tick}"
                        : $"NET_CHECKSUM_MISMATCH host={peer:X8} client={local:X8} tick={tick}");
                    if (ChecksumHistory.TryGet(tick, out var breakdown))
                        trace?.Invoke($"NET_CHECKSUM_DETAIL {breakdown}");
                },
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

        void OnChecksumReceived(int tick, uint value)
        {
            lock (_checksumLock) _checksumInbox.Add((tick, value));
        }

        /// <summary>
        /// 逻辑线程每 tick 调用：到期计算本端校验和并记录分系统环形缓存，消费对端值比对并入上报队列。
        /// </summary>
        public void TickChecksumHeartbeat(GameWorld world, Action<string> trace)
        {
            if (_heartbeat == null || world == null) return;

            // 每逻辑 tick 都消费对端校验和，保证收到回复后立即比对落盘（不延后到下一个 100-tick 整点）
            lock (_checksumLock)
            {
                if (_checksumInbox.Count > 0)
                {
                    for (int i = 0; i < _checksumInbox.Count; i++)
                        _heartbeat.ReceivePeer(_checksumInbox[i].value, _checksumInbox[i].tick);
                    _checksumInbox.Clear();
                }
            }

            if (!ChecksumHeartbeat.ShouldCompute(world.Tick)) return;

            ChecksumHistory.Record(world);

            var local = _heartbeat.Tick(world);
            if (local == null) return;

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
            _transport.State.StateChanged += (from, to) =>
            {
                if (to == SessionState.Disconnected && _transport != null)
                {
                    var err = _transport.State.LastError ?? "";
                    if (err.StartsWith("player_left:", StringComparison.Ordinal) &&
                        mode == GameBootstrap.NetMode.Host &&
                        EnableAiTakeoverOnDisconnect &&
                        !rpcSelfTest && !moveOnly)
                    {
                        HandleRemotePlayerLeft(1, err, trace);
                    }
                }
            };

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
                return relay.IsHost && (relay.ConnectedPlayers >= 2 || _aiTakeoverActiveGlobal);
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

        // --------------------- 断线 AI 托管开关与指令驱动 ---------------------

        /// <summary>显式切换指定玩家的确定性 AI 托管状态（支持单测与运行期热切）。</summary>
        public void SetAiTakeover(
            int playerId,
            bool enabled,
            GameWorld world = null,
            string reason = "manual",
            Action<string> trace = null)
        {
            if (playerId == 0) _aiTakeoverPlayer0 = enabled;
            else if (playerId == 1) _aiTakeoverPlayer1 = enabled;
            else return;

            _aiTakeoverActiveGlobal = IsAiTakeoverActive;
            if (!enabled) _takeoverAi.Clear();

            if (world != null)
            {
                world.SetPlayerAi(playerId, enabled);
            }
            else
            {
                lock (_takeoverLock)
                    _pendingAiStateUpdates.Add((playerId, enabled));
            }

            trace?.Invoke(enabled
                ? $"NET_AI_TAKEOVER_ENABLED player={playerId} reason={reason}"
                : $"NET_AI_TAKEOVER_DISABLED player={playerId} reason={reason}");
        }

        public void HandleRemotePlayerLeft(int remotePlayerId, string reason, Action<string> trace = null)
        {
            if (!EnableAiTakeoverOnDisconnect) return;
            if (_disconnectTakeoverTriggered && IsPlayerAiTakeover(remotePlayerId)) return;
            _disconnectTakeoverTriggered = true;
            SetAiTakeover(remotePlayerId, true, world: null, reason: reason ?? "player_left", trace: trace);
        }

        /// <summary>主线程周期调用：检测远端掉线/超时触发 AI 托管，以及 Host 响应重连快照请求。</summary>
        public void UpdateReconnectAndTakeover(GameBootstrap.NetMode mode, GameWorld world, int authoritativeTick, Action<string> trace)
        {
            if (mode == GameBootstrap.NetMode.None || !CommandRelay.IsActive) return;
            var relay = CommandRelay.Instance;
            if (relay == null) return;

            long nowMs = Stopwatch.GetTimestamp() * 1000L / Stopwatch.Frequency;
            if (relay.ConnectedPlayers >= 2)
            {
                _sawMultiplePeers = true;
                _lastPeerSeenMs = nowMs;
                if (mode == GameBootstrap.NetMode.Host && _disconnectTakeoverTriggered && IsPlayerAiTakeover(1))
                {
                    // 对端重连回房，若之前是断线 AI 托管则可请求下发最新快照对齐状态
                    _disconnectTakeoverTriggered = false;
                }
            }
            else if (mode == GameBootstrap.NetMode.Host && _sawMultiplePeers && EnableAiTakeoverOnDisconnect)
            {
                bool transportLeft = _transport != null &&
                                     _transport.State.State == SessionState.Disconnected &&
                                     (_transport.State.LastError ?? "").StartsWith("player_left:", StringComparison.Ordinal);
                bool timedOut = _lastPeerSeenMs > 0 && nowMs - _lastPeerSeenMs >= DisconnectTimeoutMs;
                if (transportLeft || timedOut)
                {
                    string reason = transportLeft ? _transport.State.LastError : $"timeout_{DisconnectTimeoutMs}ms";
                    HandleRemotePlayerLeft(1, reason, trace);
                }
            }

            if (mode == GameBootstrap.NetMode.Host && relay.IsHost && relay.TryConsumeSnapshotRequest(out _))
            {
                RequestSnapshotCapture();
            }
        }

        /// <summary>按确定性周期驱动 SkirmishAiDirector 为托管玩家生成标准 PlayerCommand。</summary>
        public int StepAiTakeover(GameWorld world, Action<PlayerCommand> submitCommand, int stepIntervalTicks = 20)
        {
            if (world == null || world.IsOver || submitCommand == null || !IsAiTakeoverActive)
                return 0;
            if (stepIntervalTicks > 1 && world.Tick % stepIntervalTicks != 0)
                return 0;
            return _takeoverAi.Step(world, _aiTakeoverPlayer0, _aiTakeoverPlayer1, submitCommand);
        }

        /// <summary>主线程 Update 调用：把逻辑线程产生的 AI 托管指令提交到 CommandRelay。</summary>
        public void FlushTakeoverCommands()
        {
            _takeoverFlushScratch.Clear();
            lock (_takeoverLock)
            {
                if (_takeoverOutbox.Count == 0) return;
                _takeoverFlushScratch.AddRange(_takeoverOutbox);
                _takeoverOutbox.Clear();
            }
            var relay = CommandRelay.Instance;
            if (relay == null || !relay.IsHost) return;
            for (int i = 0; i < _takeoverFlushScratch.Count; i++)
            {
                var cmd = _takeoverFlushScratch[i];
                if (!CanAcceptHostTakeoverCommand(
                        relay.IsHost, cmd.PlayerId, _aiTakeoverPlayer0, _aiTakeoverPlayer1))
                    continue;
                relay.EnqueueHostAuthorityCommand(cmd);
            }
        }

        // --------------------- 分片快照下发与重连接收恢复通道 ---------------------

        public void RequestSnapshotCapture() => _pendingSnapshotCapture = true;

        public void RequestReconnectSnapshot(int fromTick)
        {
            if (!CommandRelay.IsActive) return;
            CommandRelay.Instance?.RequestSnapshot(fromTick);
        }

        /// <summary>主线程 Update 调用：把逻辑线程采集的快照通过 CommandRelay 分片下发。</summary>
        public void FlushSnapshotChunks()
        {
            _snapshotOutboxScratch.Clear();
            lock (_snapshotLock)
            {
                if (_snapshotOutbox.Count == 0) return;
                _snapshotOutboxScratch.AddRange(_snapshotOutbox);
                _snapshotOutbox.Clear();
            }
            var relay = CommandRelay.Instance;
            if (relay == null || !relay.IsHost) return;
            for (int i = 0; i < _snapshotOutboxScratch.Count; i++)
            {
                var item = _snapshotOutboxScratch[i];
                relay.SendSnapshotChunks(item.bytes, item.id, item.tick, item.checksum);
            }
        }

        /// <summary>主线程 Update 调用：拉取收到的快照分片并送入重组器。</summary>
        public int PollInboundSnapshotChunks(Action<string> trace = null)
        {
            if (!CommandRelay.IsActive) return 0;
            var relay = CommandRelay.Instance;
            if (relay == null) return 0;

            _snapshotChunkScratch.Clear();
            int drained = relay.DrainSnapshotChunks(_snapshotChunkScratch);
            if (drained == 0) return 0;

            lock (_snapshotLock)
            {
                for (int i = 0; i < _snapshotChunkScratch.Count; i++)
                {
                    var c = _snapshotChunkScratch[i];
                    if (!_snapshotReassembler.AcceptChunk(in c, out var err) && err != "stale_snapshot_id")
                        trace?.Invoke($"NET_SNAPSHOT_CHUNK_ERR {err}");
                }
            }
            return drained;
        }

        public bool TryConsumePendingReconnectWorld(
            DataManager data,
            out GameWorld world,
            out WorldSnapshot snapshot,
            out string error)
        {
            lock (_snapshotLock)
            {
                if (!_snapshotReassembler.IsComplete)
                {
                    world = null;
                    snapshot = null;
                    error = null;
                    return false;
                }
                bool ok = _snapshotReassembler.TryRestore(data, out world, out snapshot, out error);
                _snapshotReassembler.Reset();
                return ok;
            }
        }

        /// <summary>
        /// 端到端快照序列化/分片传输/重组恢复自检接口（无 Photon 依赖，可在 EditMode 与运行期直接调用）。
        /// 验证：Capture → ToBytes → Split → OutOfOrder Reassemble → FromBytes → Restore → Checksum 比对 + 步进验证。
        /// </summary>
        public static SnapshotSelfTestResult RunSnapshotReconnectSelfTest(
            GameWorld sourceWorld,
            DataManager data,
            int chunkBytes = CommandRelay.SnapshotChunkBytes,
            int forwardTicks = 50,
            Action<string> trace = null)
        {
            if (sourceWorld == null || data == null)
                return new SnapshotSelfTestResult(false, -1, 0, 0, 0, 0, 0, 0, "null_args");

            var sourceBreakdown = WorldChecksum.ComputeBreakdown(sourceWorld);
            var snapshot = WorldSnapshot.Capture(sourceWorld);
            var bytes = snapshot.ToBytes();
            var chunks = SnapshotChunker.Split(bytes, 1u, snapshot.Tick, snapshot.Checksum, chunkBytes);

            var reassembler = new SnapshotReassembler();
            for (int i = chunks.Count - 1; i >= 0; i--)
            {
                var c = chunks[i];
                if (!reassembler.AcceptChunk(in c, out var chunkErr))
                {
                    return new SnapshotSelfTestResult(
                        false, snapshot.Tick, chunks.Count, bytes.Length,
                        sourceBreakdown.Total, 0, 0, 0, $"chunk_error:{chunkErr}");
                }
            }

            if (!reassembler.TryRestore(data, out var restored, out var restoredSnap, out var restoreErr))
            {
                return new SnapshotSelfTestResult(
                    false, snapshot.Tick, chunks.Count, bytes.Length,
                    sourceBreakdown.Total, 0, 0, 0, $"restore_error:{restoreErr}");
            }

            var restoredBreakdown = WorldChecksum.ComputeBreakdown(restored);
            if (!restoredBreakdown.Equals(sourceBreakdown))
            {
                string diff = ChecksumRingBuffer.DiagnoseMismatch(in sourceBreakdown, in restoredBreakdown);
                return new SnapshotSelfTestResult(
                    false, snapshot.Tick, chunks.Count, bytes.Length,
                    sourceBreakdown.Total, restoredBreakdown.Total, 0, 0, $"immediate_mismatch:{diff}");
            }

            // 构造第二份独立副本（不修改 sourceWorld），验证恢复后继续步进 forwardTicks 确定性完全一致
            var referenceCopy = WorldSnapshot.FromBytes(bytes).Restore(data);
            for (int t = 0; t < forwardTicks && !referenceCopy.IsOver && !restored.IsOver; t++)
            {
                referenceCopy.Step();
                restored.Step();
            }

            var postRef = WorldChecksum.ComputeBreakdown(referenceCopy);
            var postRestored = WorldChecksum.ComputeBreakdown(restored);
            bool ok = postRef.Equals(postRestored);
            string diag = ok
                ? $"ok tick={snapshot.Tick}->{restored.Tick} bytes={bytes.Length} chunks={chunks.Count} cs={postRestored.Total:X8}"
                : $"post_step_mismatch {ChecksumRingBuffer.DiagnoseMismatch(in postRef, in postRestored)}";

            trace?.Invoke($"NET_SNAPSHOT_SELFTEST {diag}");
            return new SnapshotSelfTestResult(
                ok, snapshot.Tick, chunks.Count, bytes.Length,
                sourceBreakdown.Total, restoredBreakdown.Total,
                postRef.Total, postRestored.Total, diag);
        }

        public string StatusSummary(GameBootstrap.NetMode mode)
        {
            if (mode == GameBootstrap.NetMode.None) return Loc.Get("net.status.offline");
            if (_transport != null && _transport.State.State == SessionState.Disconnected && !IsAiTakeoverActive)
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
                MaxPastTickWindow = Math.Max(120, CommandScheduler.ApplyDelayTicks * 20)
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
            _validator.PruneBefore(authoritativeTick - _validator.MaxPastTickWindow);
            if (accepted > 0 || rejected > 0)
                trace?.Invoke($"NET_HOST_ACCEPT accepted={accepted} rejected={rejected} tick={authoritativeTick}");
        }

        internal void PumpCommands(GameWorld world, MoveProbe moveProbe, Action<string> trace)
        {
            if (!CommandRelay.IsActive || world == null) return;
            var relay = CommandRelay.Instance;
            if (relay == null) return;

            // 逻辑线程：同步待应用的 AI 托管标志并按需采集重连快照
            lock (_takeoverLock)
            {
                for (int i = 0; i < _pendingAiStateUpdates.Count; i++)
                    world.SetPlayerAi(_pendingAiStateUpdates[i].playerId, _pendingAiStateUpdates[i].isAi);
                _pendingAiStateUpdates.Clear();
            }

            if (_pendingSnapshotCapture)
            {
                _pendingSnapshotCapture = false;
                var snap = WorldSnapshot.Capture(world);
                var bytes = snap.ToBytes();
                lock (_snapshotLock)
                {
                    _snapshotOutbox.Add((_nextSnapshotId++, snap.Tick, snap.Checksum, bytes));
                }
                trace?.Invoke($"NET_SNAPSHOT_CAPTURED tick={snap.Tick} bytes={bytes.Length} checksum={snap.Checksum:X8}");
            }

            if (moveProbe == null && IsAiTakeoverActive && !world.IsOver)
            {
                StepAiTakeover(world, cmd =>
                {
                    lock (_takeoverLock) _takeoverOutbox.Add(cmd);
                });
            }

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
