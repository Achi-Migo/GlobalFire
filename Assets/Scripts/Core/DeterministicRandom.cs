using System;

namespace GlobalFire.Core
{
    /// <summary>
    /// 确定性伪随机数（xorshift128+）。
    /// 文档约束：所有玩法随机必须由服务端执行；此实现供服务端权威逻辑使用，
    /// 客户端不得持有参与判定的随机源。
    /// </summary>
    public class DeterministicRandom
    {
        ulong _s0, _s1;

        public DeterministicRandom(ulong seed)
        {
            // splitmix64 初始化，避免全零状态
            _s0 = SplitMix(ref seed);
            _s1 = SplitMix(ref seed);
            if (_s0 == 0 && _s1 == 0) _s0 = 0x9E3779B97F4A7C15UL;
        }

        static ulong SplitMix(ref ulong x)
        {
            x += 0x9E3779B97F4A7C15UL;
            var z = x;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        public ulong NextRaw()
        {
            var s1 = _s0;
            var s0 = _s1;
            _s0 = s0;
            s1 ^= s1 << 23;
            _s1 = s1 ^ s0 ^ (s1 >> 18) ^ (s0 >> 5);
            return _s1 + s0;
        }

        /// <summary>[0,1) 均匀分布</summary>
        public float Next01()
        {
            return (float)(NextRaw() >> 11) / (float)(1UL << 53);
        }

        public bool Roll(float probability) => Next01() < probability;

        public int NextInt(int minInclusive, int maxExclusive)
        {
            if (maxExclusive <= minInclusive) return minInclusive;
            var span = (ulong)(maxExclusive - minInclusive);
            return minInclusive + (int)(NextRaw() % span);
        }

        /// <summary>状态快照，用于服务端回滚与确定性复现</summary>
        public (ulong, ulong) Snapshot() => (_s0, _s1);

        public void Restore((ulong s0, ulong s1) snap) => (_s0, _s1) = snap;
    }
}
