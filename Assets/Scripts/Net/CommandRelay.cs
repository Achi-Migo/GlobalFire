using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using Fusion;
using Debug = UnityEngine.Debug;

namespace GlobalFire.Net
{
    /// <summary>
    /// 指令中继：真正做网络收发的 NetworkBehaviour。
    ///
    /// 部署方式：作为"场景对象"直接放进 Main.unity（见 SceneBuilder），
    /// 不通过 runner.Spawn 动态创建，因此不需要进 PrefabTable。
    /// Runner 启动并接管场景时自动注册：Host 端拿到 StateAuthority，
    /// Client 端是 proxy，两端是同一个网络对象。
    ///
    /// 权威指令中继 + 全网广播模型（Move/Train/Build/Card 统一走这条链路）：
    /// 1. 任意端的玩家意图都经 SendCommand → RpcSubmit 上报到 Host（StateAuthority）。
    /// 2. Host 在主线程对 _inbox 做权威校验，通过的指令调 RpcBroadcast 广播全网。
    /// 3. 两端（含 Host 自己）都通过 RpcBroadcast 收到"已确认指令"入 _confirmed，
    ///    各自的确定性逻辑线程再 DrainConfirmed 应用到本地 GameWorld。
    /// 这样两端执行完全相同的已确认指令序列，确定性模拟下结果一致，
    /// 被 Host 拒绝的指令不广播，两端都不会执行。
    ///
    /// 线程模型：RpcSubmit/RpcBroadcast 在 Fusion 回调线程写队列，
    /// Host 校验在 Unity 主线程（读 _inbox、发 Rpc 都在主线程，避免跨线程调 Rpc），
    /// 逻辑线程只读 _confirmed。两个队列共用 _queueLock 串行化。
    ///
    /// 之所以做成单例汇聚点而不是每个单位一个 NetworkObject：
    /// 100 单位的移动若各自带 NetworkObject，同步带宽会爆炸；
    /// 汇聚成指令流后，一 tick 最多几十条指令，完全可控。
    /// </summary>
    public class CommandRelay : NetworkBehaviour
    {
        /// <summary>全局实例。volatile 保证逻辑线程能看到主线程 Spawned 的赋值。</summary>
        static volatile CommandRelay _instance;
        public static CommandRelay Instance => _instance;

        /// <summary>Host 收到的待校验原始指令（仅 Host 主线程消费）。</summary>
        readonly List<PlayerCommand> _inbox = new();

        /// <summary>Host 校验通过并全网广播的已确认指令（两端逻辑线程消费）。</summary>
        readonly List<PlayerCommand> _confirmed = new();
        readonly object _queueLock = new();
        readonly object _handshakeLock = new();
        readonly object _snapshotLock = new();
        readonly List<SnapshotChunk> _snapshotChunksInbox = new();

        NetConditionInjector _injector;
        bool _hasClientHello;
        string _clientHelloFaction;
        bool _hasMatchHandshake;
        MatchHandshake _matchHandshake;
        bool _hasSnapshotRequest;
        int _snapshotRequestFromTick;
        uint _nextSnapshotId = 1;

        volatile int _localPlayerId;
        volatile bool _isHost;

        public NetConditionInjector Injector => _injector;

        /// <summary>本端玩家号。Host 为 0，Client 为 1。</summary>
        public int LocalPlayerId { get => _localPlayerId; private set => _localPlayerId = value; }

        /// <summary>
        /// 是否为本局 Host（状态权威方）。在主线程 Spawned 时从 Fusion 的
        /// HasStateAuthority 缓存成普通 bool，供逻辑线程安全读取——
        /// Fusion 的 NetworkBehaviour 属性不是线程安全的，跨线程直接读可能取到 false。
        /// </summary>
        public bool IsHost { get => _isHost; private set => _isHost = value; }

        public const int MaxBatchChunkSize = 48;
        public const int SnapshotChunkBytes = SnapshotChunker.DefaultChunkBytes;

        public event Action<SnapshotChunk> SnapshotChunkReceived;

        /// <summary>
        /// 当前房间内活跃玩家数。由 FixedUpdateNetwork 在 Fusion 仿真线程更新，
        /// 逻辑线程读 volatile 缓存（不直接碰 Runner 的非线程安全集合）。
        /// Host 自己算 1，Client 加入后变 2。
        /// </summary>
        volatile int _connectedPlayers;
        public int ConnectedPlayers => _connectedPlayers;

        public override void Spawned()
        {
            // 先写 IsHost/LocalPlayerId，最后再原子赋值 volatile _instance = this，
            // 保证逻辑线程看到 IsActive == true 时不会读到未初始化的身份字段。
            IsHost = HasStateAuthority;
            // 游戏槽位与 Fusion PlayerRef 解耦：Fusion Host 的 Actor/AsIndex 从 1 起，
            // 而玩法逻辑用 0/1。2 人 Host 模式下角色固定——StateAuthority 方即玩家 0，
            // 加入的客户端即玩家 1。
            LocalPlayerId = IsHost ? 0 : 1;
            ResetHandshakeAndInjector();
            _injector = NetConditionInjector.FromEnvironmentAndArgs(
                Environment.GetCommandLineArgs(),
                msg => Debug.Log(msg));
            _instance = this;
            Debug.Log($"[Relay] 就绪 gamePlayer={LocalPlayerId} isHost={IsHost} authority={HasStateAuthority} fusionLocal={Runner.LocalPlayer.AsIndex}");
        }

        void Update()
        {
            if (_injector != null && _injector.IsEnabled && _injector.PendingCount > 0)
                _injector.FlushDue(CurrentMs(), DispatchCommand);
        }

        public override void FixedUpdateNetwork()
        {
            // 在 Fusion 仿真线程（主线程）统计活跃玩家，供逻辑线程做开局门控
            int count = 0;
            foreach (var _ in Runner.ActivePlayers) count++;
            _connectedPlayers = count;
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            ResetHandshakeAndInjector();
            if (_instance == this) _instance = null;
        }

        static long CurrentMs() => Stopwatch.GetTimestamp() * 1000L / Stopwatch.Frequency;

        public void SetInjector(NetConditionInjector injector)
        {
            _injector = injector;
        }

        public void ResetHandshakeAndInjector()
        {
            _injector?.Reset();
            lock (_handshakeLock)
            {
                _hasClientHello = false;
                _clientHelloFaction = null;
                _hasMatchHandshake = false;
                _matchHandshake = default;
            }
            lock (_snapshotLock)
            {
                _hasSnapshotRequest = false;
                _snapshotRequestFromTick = 0;
                _snapshotChunksInbox.Clear();
                _nextSnapshotId = 1;
            }
        }

        /// <summary>
        /// 玩家指令统一入口：无论 Host 还是 Client 都通过 RpcSubmit 上报到 Host，
        /// 保证 Host 是唯一校验入口、单一事实来源。启用 NetConditionInjector 时经前置延迟/丢包/乱序队列转发。
        /// </summary>
        public void SendCommand(PlayerCommand cmd)
        {
            if (_injector != null && _injector.IsEnabled)
            {
                _injector.Submit(cmd, CurrentMs(), DispatchCommand);
                return;
            }
            DispatchCommand(cmd);
        }

        void DispatchCommand(PlayerCommand cmd)
        {
            if (cmd.Kind == CommandKind.MoveBatch || cmd.Kind == CommandKind.AttackMoveBatch)
            {
                var ids = cmd.UnitIds;
                if (ids == null || ids.Length == 0) return;
                for (int offset = 0; offset < ids.Length; offset += MaxBatchChunkSize)
                {
                    int len = Math.Min(MaxBatchChunkSize, ids.Length - offset);
                    var chunk = new int[len];
                    Array.Copy(ids, offset, chunk, 0, len);
                    RpcSubmitBatch(cmd.Kind, cmd.PlayerId, cmd.Tick, chunk, cmd.StrA ?? "", cmd.X, cmd.Y);
                }
                return;
            }
            // claimedPlayerId 仅保留协议兼容；身份只取 Fusion 来源。
            RpcSubmit(cmd.Kind, cmd.PlayerId, cmd.Tick, cmd.IntA, cmd.StrA ?? "", cmd.X, cmd.Y);
        }

        /// <summary>Client 端向 Host 上报期望阵营，触发权威开局握手广播。</summary>
        public void SendClientHello(string factionId) => RpcSubmitClientHello(factionId ?? "");

        [Rpc(RpcSources.All, RpcTargets.StateAuthority, HostMode = RpcHostMode.SourceIsHostPlayer)]
        public void RpcSubmitClientHello(string factionId, RpcInfo info = default)
        {
            if (!info.Source.IsValid || !Runner.IsPlayerValid(info.Source)) return;
            lock (_handshakeLock)
            {
                _clientHelloFaction = factionId ?? "";
                _hasClientHello = true;
            }
            Debug.Log($"[Relay] 收到 ClientHello player={info.Source.AsIndex} faction={factionId}");
        }

        public bool TryConsumeClientHello(out string factionId)
        {
            lock (_handshakeLock)
            {
                if (!_hasClientHello)
                {
                    factionId = null;
                    return false;
                }
                factionId = _clientHelloFaction;
                _hasClientHello = false;
                return true;
            }
        }

        /// <summary>Host 端向全网广播权威开局握手载荷（Seed/Factions/Map/Weather/SimHz）。</summary>
        public void BroadcastMatchHandshake(MatchHandshake handshake)
        {
            uint seedHi = (uint)(handshake.Seed >> 32);
            uint seedLo = (uint)(handshake.Seed & 0xFFFFFFFFUL);
            RpcBroadcastMatchHandshake(
                seedHi,
                seedLo,
                handshake.P0FactionId ?? "",
                handshake.P1FactionId ?? "",
                handshake.MapId ?? "",
                handshake.WeatherId ?? "",
                handshake.SimHz,
                handshake.GameModeId ?? "");
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        public void RpcBroadcastMatchHandshake(uint seedHi, uint seedLo,
                                               string p0FactionId, string p1FactionId,
                                               string mapId, string weatherId, int simHz,
                                               string gameModeId,
                                               RpcInfo info = default)
        {
            ulong seed = ((ulong)seedHi << 32) | seedLo;
            var hs = new MatchHandshake
            {
                Seed = seed,
                P0FactionId = p0FactionId,
                P1FactionId = p1FactionId,
                MapId = mapId,
                WeatherId = weatherId,
                SimHz = simHz,
                GameModeId = gameModeId
            };
            lock (_handshakeLock)
            {
                _matchHandshake = hs;
                _hasMatchHandshake = true;
            }
            Debug.Log($"[Relay] 收到权威握手 seed={seed} p0={p0FactionId} p1={p1FactionId} map={mapId} weather={weatherId} hz={simHz} mode={gameModeId}");
        }

        public bool TryConsumeMatchHandshake(out MatchHandshake handshake)
        {
            lock (_handshakeLock)
            {
                if (!_hasMatchHandshake)
                {
                    handshake = default;
                    return false;
                }
                handshake = _matchHandshake;
                _hasMatchHandshake = false;
                return true;
            }
        }

        /// <summary>
        /// 所有端 → Host（StateAuthority）。Host 端把指令入待校验队列。
        /// 安全要点：不信任客户端自报的 PlayerId，一律以 Fusion 注入的
        /// RpcInfo.Source（真实连接的 PlayerRef）为准，防止客户端冒充对手。
        /// 末尾 RpcInfo 参数由 weaver 自动注入，调用方无需传递。
        /// </summary>
        [Rpc(RpcSources.All, RpcTargets.StateAuthority, HostMode = RpcHostMode.SourceIsHostPlayer)]
        public void RpcSubmit(CommandKind kind, int claimedPlayerId, int tick,
                              int intA, string strA, float x, float y, RpcInfo info = default)
        {
            // 只有 Host 会执行到这里（RpcTargets.StateAuthority）。
            if (!info.Source.IsValid || !Runner.IsPlayerValid(info.Source))
            {
                Debug.LogWarning("NET_CMD_REJECT invalid_source");
                return;
            }
            int sender = info.Source == Runner.LocalPlayer ? 0 : 1;

            var cmd = new PlayerCommand
            {
                Kind = kind,
                PlayerId = sender,
                Tick = tick,
                IntA = intA,
                StrA = strA,
                X = x,
                Y = y
            };

            int countAfter;
            lock (_queueLock)
            {
                _inbox.Add(cmd);
                countAfter = _inbox.Count;
            }

            Debug.Log($"[Relay] 收到来自 gamePlayer={sender} (fusionActor={info.Source.AsIndex}) 的 {kind} 指令 tick={tick}（inbox={countAfter}）");
        }

        /// <summary>
        /// Host（StateAuthority）→ 全网。仅 Host 校验通过后调用。
        /// 两端（含 Host 自己）都把指令入已确认队列，由各自逻辑线程确定性执行。
        /// 指令的 PlayerId 已是 Host 定好的权威值，客户端无法篡改。
        /// </summary>
        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        public void RpcBroadcast(CommandKind kind, int playerId, int tick,
                                 int intA, string strA, float x, float y, RpcInfo info = default)
        {
            var cmd = new PlayerCommand
            {
                Kind = kind,
                PlayerId = playerId,
                Tick = tick,
                IntA = intA,
                StrA = strA,
                X = x,
                Y = y
            };

            lock (_queueLock) _confirmed.Add(cmd);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority, HostMode = RpcHostMode.SourceIsHostPlayer)]
        public void RpcSubmitBatch(CommandKind kind, int claimedPlayerId, int tick,
                                   int[] unitIds, string strA, float x, float y, RpcInfo info = default)
        {
            if (!info.Source.IsValid || !Runner.IsPlayerValid(info.Source))
            {
                Debug.LogWarning("NET_CMD_REJECT invalid_source");
                return;
            }
            if (unitIds == null || unitIds.Length == 0 || unitIds.Length > MaxBatchChunkSize)
            {
                Debug.LogWarning("NET_CMD_REJECT invalid_batch_size");
                return;
            }

            int sender = info.Source == Runner.LocalPlayer ? 0 : 1;
            var copy = new int[unitIds.Length];
            Array.Copy(unitIds, copy, unitIds.Length);

            var cmd = new PlayerCommand
            {
                Kind = kind,
                PlayerId = sender,
                Tick = tick,
                UnitIds = copy,
                StrA = strA,
                X = x,
                Y = y
            };

            int countAfter;
            lock (_queueLock)
            {
                _inbox.Add(cmd);
                countAfter = _inbox.Count;
            }
            Debug.Log($"[Relay] 收到来自 gamePlayer={sender} 的 {kind} 批量指令 count={copy.Length} tick={tick}（inbox={countAfter}）");
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        public void RpcBroadcastBatch(CommandKind kind, int playerId, int tick,
                                      int[] unitIds, string strA, float x, float y, RpcInfo info = default)
        {
            int[] copy = null;
            if (unitIds != null && unitIds.Length > 0)
            {
                copy = new int[unitIds.Length];
                Array.Copy(unitIds, copy, unitIds.Length);
            }
            var cmd = new PlayerCommand
            {
                Kind = kind,
                PlayerId = playerId,
                Tick = tick,
                UnitIds = copy,
                StrA = strA,
                X = x,
                Y = y
            };
            lock (_queueLock) _confirmed.Add(cmd);
        }

        /// <summary>
        /// 校验和心跳交换（P4）：双端各自把本端校验和上报到 Host（StateAuthority），
        /// Host 再广播给全网。两端拿到「同一逻辑 tick 的双端值」后由
        /// ChecksumHeartbeat 比对。Rpc 字段为普通值类型/字符串，无序列化兼容风险。
        /// </summary>
        [Rpc(RpcSources.All, RpcTargets.StateAuthority, HostMode = RpcHostMode.SourceIsHostPlayer)]
        public void RpcChecksumReport(int tick, uint value, RpcInfo info = default)
        {
            if (!info.Source.IsValid || !Runner.IsPlayerValid(info.Source)) return;
            if (info.Source == Runner.LocalPlayer)
            {
                // Host 发出的校验和只广播给远端 Client（InvokeLocal=false 防自收自比）
                RpcChecksumBroadcast(tick, value);
            }
            else
            {
                // Client 发出的校验和在 Host 本地直接投递给 ChecksumReceived（不回弹给 Client）
                ChecksumReceived?.Invoke(tick, value);
            }
        }

        /// <summary>Host → 全网：把任一端的校验和广播出去，供对端配对比对。</summary>
        /// <remarks>InvokeLocal=false：Host 不上报自己的值给自己，避免"自收自比"
        /// 掩盖真实的双端漂移（对照 RpcMovePositions 同款处理）。</remarks>
        [Rpc(RpcSources.StateAuthority, RpcTargets.All, InvokeLocal = false)]
        public void RpcChecksumBroadcast(int tick, uint value, RpcInfo info = default)
        {
            ChecksumReceived?.Invoke(tick, value);
        }

        /// <summary>校验和到达回调（主线程 Rpc 回调触发）。桥接层订阅后转交逻辑线程。</summary>
        public event Action<int, uint> ChecksumReceived;

        /// <summary>发送本端校验和到对端（经 Host 中继）。</summary>
        public void SendChecksum(int tick, uint value) => RpcChecksumReport(tick, value);

        // --------------------- 分片快照下发与重连接收通道 ---------------------

        /// <summary>断线重连 Client 向 Host 请求全量快照。</summary>
        public void RequestSnapshot(int fromTick) => RpcRequestSnapshot(fromTick);

        [Rpc(RpcSources.All, RpcTargets.StateAuthority, HostMode = RpcHostMode.SourceIsHostPlayer)]
        public void RpcRequestSnapshot(int fromTick, RpcInfo info = default)
        {
            if (!info.Source.IsValid || !Runner.IsPlayerValid(info.Source)) return;
            lock (_snapshotLock)
            {
                _hasSnapshotRequest = true;
                _snapshotRequestFromTick = fromTick;
            }
            Debug.Log($"[Relay] 收到重连快照请求 player={info.Source.AsIndex} fromTick={fromTick}");
        }

        public bool TryConsumeSnapshotRequest(out int fromTick)
        {
            lock (_snapshotLock)
            {
                if (!_hasSnapshotRequest)
                {
                    fromTick = 0;
                    return false;
                }
                fromTick = _snapshotRequestFromTick;
                _hasSnapshotRequest = false;
                return true;
            }
        }

        /// <summary>Host 主线程：将 WorldSnapshot 序列化并分片广播给重连客户端。</summary>
        public int BroadcastSnapshot(WorldSnapshot snapshot, int maxChunkBytes = SnapshotChunkBytes)
        {
            if (snapshot == null) return 0;
            uint snapshotId;
            lock (_snapshotLock) snapshotId = _nextSnapshotId++;
            var bytes = snapshot.ToBytes();
            return SendSnapshotChunks(bytes, snapshotId, snapshot.Tick, snapshot.Checksum, maxChunkBytes);
        }

        public int SendSnapshotChunks(byte[] bytes, uint snapshotId, int tick, uint checksum, int maxChunkBytes = SnapshotChunkBytes)
        {
            if (bytes == null || bytes.Length == 0) return 0;
            var chunks = SnapshotChunker.Split(bytes, snapshotId, tick, checksum, maxChunkBytes);
            for (int i = 0; i < chunks.Count; i++)
            {
                var c = chunks[i];
                RpcSnapshotChunk(c.SnapshotId, c.Tick, c.WorldChecksum, c.TotalBytes, c.ChunkSize, c.ChunkIndex, c.TotalChunks, c.Payload);
            }
            Debug.Log($"[Relay] 下发快照分片 id={snapshotId} tick={tick} bytes={bytes.Length} chunks={chunks.Count} checksum={checksum:X8}");
            return chunks.Count;
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All, InvokeLocal = false)]
        public void RpcSnapshotChunk(
            uint snapshotId,
            int tick,
            uint checksum,
            int totalBytes,
            int chunkSize,
            int chunkIndex,
            int totalChunks,
            byte[] payload,
            RpcInfo info = default)
        {
            if (payload == null || payload.Length == 0) return;
            var copy = new byte[payload.Length];
            Buffer.BlockCopy(payload, 0, copy, 0, payload.Length);
            var chunk = new SnapshotChunk(snapshotId, tick, checksum, totalBytes, chunkSize, chunkIndex, totalChunks, copy);
            lock (_snapshotLock) _snapshotChunksInbox.Add(chunk);
            SnapshotChunkReceived?.Invoke(chunk);
        }

        public int DrainSnapshotChunks(List<SnapshotChunk> output)
        {
            if (output == null) return 0;
            lock (_snapshotLock)
            {
                if (_snapshotChunksInbox.Count == 0) return 0;
                int n = _snapshotChunksInbox.Count;
                output.AddRange(_snapshotChunksInbox);
                _snapshotChunksInbox.Clear();
                return n;
            }
        }

        /// <summary>无图形端到端分片通道自检：校验分片、乱序重组、字节反序列化与校验和一致。</summary>
        public static (bool ok, string detail) SelfTestChunkChannel(
            GameWorld world,
            Core.DataManager data,
            int chunkBytes = SnapshotChunkBytes) =>
            SnapshotChunker.SelfTestChunkChannel(world, data, chunkBytes);

        // 仅 P1 测试：回调和消费都在主线程；只保留最新权威帧。
        internal int PositionTick { get; private set; }
        internal int[] PositionIds { get; private set; }
        internal Vector2[] Positions { get; private set; }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All, InvokeLocal = false)]
        public void RpcMovePositions(int tick, int[] ids, Vector2[] positions)
        {
            if (tick <= PositionTick || ids.Length != NetRpcSelfTest.MoveCommands ||
                ids.Length != positions.Length) return;
            PositionIds = ids;
            Positions = positions;
            PositionTick = tick;
        }

        /// <summary>Host 主线程：校验通过后调用，把权威指令广播给全网（含自己）。</summary>
        public void Broadcast(PlayerCommand cmd)
        {
            if (cmd.Kind == CommandKind.MoveBatch || cmd.Kind == CommandKind.AttackMoveBatch)
            {
                RpcBroadcastBatch(cmd.Kind, cmd.PlayerId, cmd.Tick, cmd.UnitIds ?? Array.Empty<int>(), cmd.StrA ?? "", cmd.X, cmd.Y);
                return;
            }
            RpcBroadcast(cmd.Kind, cmd.PlayerId, cmd.Tick, cmd.IntA, cmd.StrA ?? "", cmd.X, cmd.Y);
        }

        /// <summary>
        /// Host 权威内部入箱：仅 Host 可调用，保留指令自带的 PlayerId。
        /// 供断线 AI 托管使用，禁止走会按 Fusion 来源覆写身份的 RpcSubmit。
        /// </summary>
        public bool EnqueueHostAuthorityCommand(PlayerCommand cmd)
        {
            if (!IsHost) return false;
            if (cmd.PlayerId < 0 || cmd.PlayerId > 1) return false;
            lock (_queueLock) _inbox.Add(cmd);
            return true;
        }

        /// <summary>Host 主线程取出待校验指令。线程安全。</summary>
        public List<PlayerCommand> DrainInbox()
        {
            lock (_queueLock)
            {
                if (_inbox.Count == 0) return null;
                var copy = new List<PlayerCommand>(_inbox);
                _inbox.Clear();
                return copy;
            }
        }

        /// <summary>两端逻辑线程取出已确认指令执行。线程安全。</summary>
        public List<PlayerCommand> DrainConfirmed()
        {
            lock (_queueLock)
            {
                if (_confirmed.Count == 0) return null;
                var copy = new List<PlayerCommand>(_confirmed);
                _confirmed.Clear();
                return copy;
            }
        }

        public int InboxCount { get { lock (_queueLock) return _inbox.Count; } }
        public int ConfirmedCount { get { lock (_queueLock) return _confirmed.Count; } }

        /// <summary>是否有活跃的中继（即处于联机对局中）。</summary>
        public static bool IsActive => _instance != null;
    }
}
