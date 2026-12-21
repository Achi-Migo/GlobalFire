using System;
using UnityEngine;

namespace GlobalFire.Net
{
    /// <summary>
    /// 联机世界校验和心跳（P4 第一步）：周期性在双端同一逻辑 tick 上计算
    /// WorldChecksum 并交换比对，用于检测确定性漂移。
    ///
    /// 设计要点：
    /// - 频率：每 100 tick（GameClock 步长 0.1s → 每 10 秒模拟时间）计算一次。
    ///   理由：a) FNV-1a 全量折叠 O(单位数)，10Hz 逻辑下每 10s 一次的开销可忽略；
    ///   b) 太密（如每 tick）会把网络/日志带宽浪费在无漂移的常态上；
    ///   c) 太疏（如每局一次）则漂移发现太晚，无法定位分叉区间。100 tick 是
    ///   「漂移发现及时性 vs 常态开销」的折中，且 100 整除常见观察窗，便于 net_check 对账。
    /// - 对齐：只在 world.Tick % IntervalTicks == 0 时触发——双端都按自己的
    ///   逻辑 tick 取模，由于指令经 CommandScheduler 盖章到同一逻辑帧生效，
    ///   双端在"同一模拟 tick"上计算，满足同刻比对前提。
    /// - Rpc 异步：对端校验和可能先于本端到达。先到的值按 tick 暂存，
    ///   只有「同一 tick 的双端值齐备」才比对；tick 不同的旧值直接丢弃
    ///   （双端 tick 由指令盖章对齐，同模拟 tick 必然双双触发，不存在跨 tick 比对语义）。
    /// - 纯逻辑：不依赖 Photon/Fusion，可在 EditMode 单测。比对结果通过回调
    ///   上报（由 NetworkMatchBridge 接 Trace/日志），单机模式桥接层不创建本类，零开销直通。
    /// </summary>
    public class ChecksumHeartbeat
    {
        /// <summary>心跳间隔（逻辑 tick）。100 tick × 0.1s = 10s 模拟时间，理由见类注释。</summary>
        public const int IntervalTicks = 100;

        readonly Action<int, uint, uint> _onMismatch;   // (tick, hostValue, clientValue)
        readonly Action<int, uint> _onMatch;            // (tick, value)

        bool _hasLocal;
        int _localTick;
        uint _localValue;
        bool _hasPeer;
        int _peerTick;
        uint _peerValue;

        public ChecksumHeartbeat(Action<int, uint, uint> onMismatch = null, Action<int, uint> onMatch = null)
        {
            _onMismatch = onMismatch;
            _onMatch = onMatch;
        }

        /// <summary>本 tick 是否应计算校验和（双端同刻对齐的触发条件）。</summary>
        public static bool ShouldCompute(int tick) => tick > 0 && tick % IntervalTicks == 0;

        /// <summary>
        /// 逻辑线程每 tick 调用：到期则计算本端校验和并返回该值；
        /// 若对端同 tick 值已先到，立即比对并触发回调。未到期返回 null。
        /// 校验和计算只读世界状态（WorldChecksum.Compute 不触发 RNG、不改字段）。
        /// </summary>
        public uint? Tick(GameWorld world)
        {
            if (!ShouldCompute(world.Tick)) return null;

            _localTick = world.Tick;
            _localValue = WorldChecksum.Compute(world);
            _hasLocal = true;

            if (_hasPeer && _peerTick == _localTick)
            {
                var peer = _peerValue;
                _hasPeer = false;
                Compare(_localTick, _localValue, peer);
            }
            return _localValue;
        }

        /// <summary>收到对端校验和（经 Rpc）。同 tick 齐备即比对；异 tick 旧值丢弃。</summary>
        public void ReceivePeer(uint peerValue, int peerTick)
        {
            _peerTick = peerTick;
            _peerValue = peerValue;
            _hasPeer = true;

            if (_hasLocal && _localTick == _peerTick)
            {
                var local = _localValue;
                _hasPeer = false;
                Compare(_peerTick, local, peerValue);
            }
        }

        void Compare(int tick, uint local, uint peer)
        {
            if (local == peer)
            {
                Debug.Log($"NET_CHECKSUM tick={tick} value={local}");
                _onMatch?.Invoke(tick, local);
            }
            else
            {
                // host/client 字段按本端角色标注：本端是 Host 时 peer 即 client 值，反之亦然。
                // 桥接层回调里会用真实角色名重打日志；这里的 Debug.LogError 是兜底证据。
                Debug.LogError($"NET_CHECKSUM_MISMATCH tick={tick} local={local} peer={peer}");
                _onMismatch?.Invoke(tick, local, peer);
            }
        }

        /// <summary>重开局/掉线时复位，避免跨局残留误报。</summary>
        public void Reset()
        {
            _hasLocal = false;
            _hasPeer = false;
            _localTick = 0;
            _peerTick = 0;
        }
    }
}