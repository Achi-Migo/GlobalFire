using System.Collections.Generic;
using System.Runtime.InteropServices;
using GlobalFire.Combat;
using GlobalFire.Economy;
using GlobalFire.Units;

namespace GlobalFire.Net
{
    /// <summary>
    /// 确定性世界校验和：把一个 GameWorld 的完整可变状态折叠成 32 位 FNV-1a 哈希。
    ///
    /// 用途：
    /// 1) 双端漂移检测——Host 与 Client 用同种子、同已确认指令序列各自推演，
    ///    在同一逻辑 tick 上算出的 checksum 必须相等，不等即说明确定性被破坏。
    /// 2) 重连恢复——快照恢复后重算 checksum，与 Host 权威值比对，确认恢复无损。
    ///
    /// 确定性约束：
    /// - 只用整数运算（FNV-1a），float 先按 IEEE-754 原始位折叠，不做浮点求和，
    ///   避免不同平台/不同运算顺序产生舍入差异。
    /// - 字典按 key 排序后折叠；点位按 Id 排序；单位按列表顺序（spawn 顺序，
    ///   双端确定性一致，且单位只 Add 不 Remove）。
    /// - 只用整数位运算与 float 原始位，不碰引擎侧非确定随机 API 或 Time.deltaTime。
    ///
    /// 本类不接触任何 Photon/Fusion 类型，可在 EditMode 单测里直接调用。
    /// </summary>
    public static class WorldChecksum
    {
        const uint FnvOffset = 2166136261u;
        const uint FnvPrime = 16777619u;

        /// <summary>计算当前世界在其当前 tick 的确定性校验和。</summary>
        public static uint Compute(GameWorld world)
        {
            var h = Hasher.Start();

            h.Int(world.Tick);

            // 两个独立随机源：World.ServerRng（Intel/Card）与 Combat.Rng（战斗）。
            // RNG 内部状态必须纳入，否则相同单位状态但不同随机流不会被发现。
            FoldRng(ref h, world.ServerRng);
            FoldRng(ref h, world.Combat.Rng);

            // 单位：数量 + 每个单位的全部玩法相关可变字段。
            var units = world.Combat.Units;
            h.Int(units.Count);
            foreach (var u in units)
            {
                h.Int(u.Id);
                h.Int(u.OwnerId);
                h.String(u.DefId);
                h.Float(u.Hp);
                h.Float(u.MaxHp);
                h.Float(u.Position.x);
                h.Float(u.Position.y);
                h.Float(u.Velocity.x);
                h.Float(u.Velocity.y);
                h.Int((int)u.State);
                h.Int(u.TargetUnitId);
                h.Float(u.MoveTarget.x);
                h.Float(u.MoveTarget.y);
                h.Bool(u.HasMoveOrder);
                // 攻击移动状态（A+左键）同样纳入校验和：双端若对该状态推演分叉必须被检出
                h.Float(u.AttackMoveTarget.x);
                h.Float(u.AttackMoveTarget.y);
                h.Bool(u.HasAttackMoveOrder);
                h.Float(u.AttackCooldown);
                h.Float(u.StunUntil);
                h.Float(u.SlowUntil);
                h.Float(u.SlowFactor);
                h.Float(u.ArmorBoostUntil);
                h.Int(u.CarryAmount);
                h.Float(u.CarryFraction);
                h.Bool(u.MineTrip);
                h.Int(u.AssignedMineId);
            }

            // 经济：资源、战术点、分数（按玩家号排序）。
            FoldIntDict(ref h, world.Economy.Resources);
            FoldIntDict(ref h, world.Economy.TacticalPoints);
            FoldFloatDict(ref h, world.Economy.Score);

            // 占点：按 Id 排序后折叠占领/进度/摧毁状态。
            var points = world.Economy.Points;
            var sortedPoints = new List<CapturePoint>(points);
            sortedPoints.Sort((a, b) => a.Id.CompareTo(b.Id));
            h.Int(sortedPoints.Count);
            foreach (var p in sortedPoints)
            {
                h.Int(p.Id);
                h.Int((int)p.Kind);
                h.Int(p.OwnerId);
                h.Float(p.CaptureProgress);
                h.Int(p.ContestedBy);
                h.Bool(p.Destroyed);
                h.Int(p.LinkedUnitId);
            }

            // 终局状态。
            h.Bool(world.IsOver);
            h.Int(world.WinnerId);

            return h.Value;
        }

        static void FoldRng(ref Hasher h, Core.DeterministicRandom rng)
        {
            var (s0, s1) = rng.Snapshot();
            h.ULong(s0);
            h.ULong(s1);
        }

        static void FoldIntDict(ref Hasher h, Dictionary<int, int> dict)
        {
            h.Int(dict.Count);
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            foreach (var k in keys)
            {
                h.Int(k);
                h.Int(dict[k]);
            }
        }

        static void FoldFloatDict(ref Hasher h, Dictionary<int, float> dict)
        {
            h.Int(dict.Count);
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            foreach (var k in keys)
            {
                h.Int(k);
                h.Float(dict[k]);
            }
        }

        /// <summary>FNV-1a 增量哈希器。所有折叠都是整数位运算，跨平台确定。</summary>
        struct Hasher
        {
            uint _h;
            public uint Value => _h;

            // C# 9 不支持 struct 无参构造/字段初始化器，用静态工厂替代。
            public static Hasher Start() => new Hasher { _h = FnvOffset };

            public void UInt(uint v)
            {
                _h = (_h ^ (v & 0xFF)) * FnvPrime;
                _h = (_h ^ ((v >> 8) & 0xFF)) * FnvPrime;
                _h = (_h ^ ((v >> 16) & 0xFF)) * FnvPrime;
                _h = (_h ^ ((v >> 24) & 0xFF)) * FnvPrime;
            }

            public void Int(int v) => UInt(unchecked((uint)v));

            public void ULong(ulong v)
            {
                UInt((uint)v);
                UInt((uint)(v >> 32));
            }

            public void Float(float v) => UInt(FloatBits.Reinterpret(v));

            public void Bool(bool v) => UInt(v ? 1u : 0u);

            public void String(string s)
            {
                if (s == null) { Int(-1); return; }
                Int(s.Length);
                foreach (var c in s) UInt(c);   // char ≤ 0xFFFF，单折叠即可且确定
            }
        }

        /// <summary>
        /// 用显式布局联合体把 float 重解释为 int，取 IEEE-754 原始位，
        /// 不依赖 BitConverter.SingleToInt32Bits 的运行时 profile，也不产生分配。
        /// </summary>
        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)] float _f;
            [FieldOffset(0)] int _i;

            public static uint Reinterpret(float f) =>
                unchecked((uint)new FloatBits { _f = f }._i);
        }
    }
}
