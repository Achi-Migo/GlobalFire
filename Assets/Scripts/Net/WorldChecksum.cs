using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using GlobalFire.Combat;
using GlobalFire.Economy;
using GlobalFire.Nav;
using GlobalFire.Units;

namespace GlobalFire.Net
{
    /// <summary>校验和子系统标识，用于在双端校验和分叉时精确定位具体子系统。</summary>
    public enum ChecksumSubsystem
    {
        Rng,
        Units,
        Eco,
        Points,
        Meta
    }

    /// <summary>单 tick 确定性世界校验和与 5 大子系统子哈希。</summary>
    public readonly struct SubsystemChecksums : IEquatable<SubsystemChecksums>
    {
        public readonly int Tick;
        public readonly uint Total;
        public readonly uint Rng;
        public readonly uint Units;
        public readonly uint Eco;
        public readonly uint Points;
        public readonly uint Meta;

        public SubsystemChecksums(int tick, uint total, uint rng, uint units, uint eco, uint points, uint meta)
        {
            Tick = tick;
            Total = total;
            Rng = rng;
            Units = units;
            Eco = eco;
            Points = points;
            Meta = meta;
        }

        public List<ChecksumSubsystem> DiffSubsystems(in SubsystemChecksums other)
        {
            var diff = new List<ChecksumSubsystem>(5);
            if (Rng != other.Rng) diff.Add(ChecksumSubsystem.Rng);
            if (Units != other.Units) diff.Add(ChecksumSubsystem.Units);
            if (Eco != other.Eco) diff.Add(ChecksumSubsystem.Eco);
            if (Points != other.Points) diff.Add(ChecksumSubsystem.Points);
            if (Meta != other.Meta) diff.Add(ChecksumSubsystem.Meta);
            return diff;
        }

        public string FormatDiff(in SubsystemChecksums other)
        {
            var diff = DiffSubsystems(in other);
            if (diff.Count == 0 && Total == other.Total) return "match";
            if (diff.Count == 0) return $"total_only(local={Total:X8},peer={other.Total:X8})";
            var names = new string[diff.Count];
            for (int i = 0; i < diff.Count; i++)
                names[i] = diff[i].ToString();
            return string.Join(",", names);
        }

        public bool Equals(SubsystemChecksums other) =>
            Tick == other.Tick &&
            Total == other.Total &&
            Rng == other.Rng &&
            Units == other.Units &&
            Eco == other.Eco &&
            Points == other.Points &&
            Meta == other.Meta;

        public override bool Equals(object obj) => obj is SubsystemChecksums other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Tick, Total, Rng, Units, Eco, Points, Meta);

        public override string ToString() =>
            $"tick={Tick} total={Total:X8} rng={Rng:X8} units={Units:X8} eco={Eco:X8} points={Points:X8} meta={Meta:X8}";
    }

    /// <summary>
    /// 多 tick 滑动窗口环形缓存：记录最近 N 个 tick 的子系统校验和，
    /// 当发生联机分叉时用于回溯定位最早分叉 tick 及具体子系统。
    /// </summary>
    public sealed class ChecksumRingBuffer
    {
        readonly SubsystemChecksums[] _ring;
        int _head;
        int _count;

        public int Capacity => _ring.Length;
        public int Count => _count;

        public ChecksumRingBuffer(int capacity = 128)
        {
            if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity));
            _ring = new SubsystemChecksums[capacity];
        }

        public SubsystemChecksums Record(GameWorld world)
        {
            var cs = WorldChecksum.ComputeBreakdown(world);
            Record(in cs);
            return cs;
        }

        public void Record(in SubsystemChecksums entry)
        {
            _ring[_head] = entry;
            _head = (_head + 1) % _ring.Length;
            if (_count < _ring.Length) _count++;
        }

        public bool TryGetLatest(out SubsystemChecksums entry)
        {
            if (_count == 0)
            {
                entry = default;
                return false;
            }
            int idx = (_head - 1 + _ring.Length) % _ring.Length;
            entry = _ring[idx];
            return true;
        }

        public bool TryGet(int tick, out SubsystemChecksums entry)
        {
            // 从最新条目往回找，命中率最高
            for (int i = 0; i < _count; i++)
            {
                int idx = (_head - 1 - i + _ring.Length) % _ring.Length;
                if (_ring[idx].Tick == tick)
                {
                    entry = _ring[idx];
                    return true;
                }
            }
            entry = default;
            return false;
        }

        public void CopyOrdered(List<SubsystemChecksums> output)
        {
            if (output == null) return;
            output.Clear();
            int start = (_head - _count + _ring.Length) % _ring.Length;
            for (int i = 0; i < _count; i++)
                output.Add(_ring[(start + i) % _ring.Length]);
        }

        public bool TryFindFirstDivergence(
            ChecksumRingBuffer peer,
            out int tick,
            out List<ChecksumSubsystem> divergentSubsystems,
            out string detail)
        {
            tick = -1;
            divergentSubsystems = null;
            detail = "none";
            if (peer == null || _count == 0 || peer._count == 0) return false;

            int start = (_head - _count + _ring.Length) % _ring.Length;
            int earliestTick = int.MaxValue;
            SubsystemChecksums earliestLocal = default;
            SubsystemChecksums earliestPeer = default;
            bool found = false;

            for (int i = 0; i < _count; i++)
            {
                var local = _ring[(start + i) % _ring.Length];
                if (!peer.TryGet(local.Tick, out var peerEntry)) continue;
                if (local.Total == peerEntry.Total &&
                    local.Rng == peerEntry.Rng &&
                    local.Units == peerEntry.Units &&
                    local.Eco == peerEntry.Eco &&
                    local.Points == peerEntry.Points &&
                    local.Meta == peerEntry.Meta)
                    continue;

                if (local.Tick < earliestTick)
                {
                    earliestTick = local.Tick;
                    earliestLocal = local;
                    earliestPeer = peerEntry;
                    found = true;
                }
            }

            if (!found) return false;

            tick = earliestTick;
            divergentSubsystems = earliestLocal.DiffSubsystems(in earliestPeer);
            detail = DiagnoseMismatch(in earliestLocal, in earliestPeer);
            return true;
        }

        public static string DiagnoseMismatch(in SubsystemChecksums local, in SubsystemChecksums peer)
        {
            string subs = local.FormatDiff(in peer);
            return $"tick={local.Tick} subsystems=[{subs}] " +
                   $"local(total={local.Total:X8},rng={local.Rng:X8},units={local.Units:X8},eco={local.Eco:X8},points={local.Points:X8},meta={local.Meta:X8}) " +
                   $"peer(total={peer.Total:X8},rng={peer.Rng:X8},units={peer.Units:X8},eco={peer.Eco:X8},points={peer.Points:X8},meta={peer.Meta:X8})";
        }

        public void Clear()
        {
            Array.Clear(_ring, 0, _ring.Length);
            _head = 0;
            _count = 0;
        }
    }

    /// <summary>
    /// 确定性世界校验和：把 GameWorld 的全部可变状态按 5 个子系统
    /// （Rng / Units / Eco / Points / Meta）折叠成 32 位 FNV-1a 哈希与总校验和。
    ///
    /// 确定性约束：
    /// - 只用整数位运算（FNV-1a），float 先按 IEEE-754 原始位折叠；
    /// - 所有字典先按 key 排序后折叠；点位按 Id 排序；单位按列表顺序；
    /// - 纯只读计算，不修改任何世界字段、不触碰引擎随机源或 Time.deltaTime。
    /// </summary>
    public static class WorldChecksum
    {
        const uint FnvOffset = 2166136261u;
        const uint FnvPrime = 16777619u;

        /// <summary>计算当前世界在其当前 tick 的确定性总校验和。</summary>
        public static uint Compute(GameWorld world) => ComputeBreakdown(world).Total;

        /// <summary>计算当前世界在其当前 tick 的 5 大子系统子哈希与总校验和。</summary>
        public static SubsystemChecksums ComputeBreakdown(GameWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));

            uint rng = ComputeRng(world);
            uint units = ComputeUnits(world);
            uint eco = ComputeEco(world);
            uint points = ComputePoints(world);
            uint meta = ComputeMeta(world);

            var totalHasher = Hasher.Start();
            totalHasher.UInt(rng);
            totalHasher.UInt(units);
            totalHasher.UInt(eco);
            totalHasher.UInt(points);
            totalHasher.UInt(meta);

            return new SubsystemChecksums(world.Tick, totalHasher.Value, rng, units, eco, points, meta);
        }

        static uint ComputeRng(GameWorld world)
        {
            var h = Hasher.Start();
            FoldRng(ref h, world.ServerRng);
            FoldRng(ref h, world.Combat.Rng);
            return h.Value;
        }

        static uint ComputeUnits(GameWorld world)
        {
            var h = Hasher.Start();

            // 1. 所有单位（含已死亡槽位，保持序列顺序）
            var units = world.Combat.Units;
            h.Int(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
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
                h.Bool(u.Repairing);
                h.Float(u.RepairCostAccum);
            }

            // 2. 单位技能 Buff（已排序）
            var buffs = new List<CombatSystem.UnitBuffSnapshot>();
            world.Combat.CopyUnitBuffs(buffs);
            h.Int(buffs.Count);
            for (int i = 0; i < buffs.Count; i++)
            {
                var b = buffs[i];
                h.Int(b.UnitId);
                h.Float(b.Until);
                h.Float(b.SpeedBonus);
                h.Float(b.ReloadMultiplier);
                h.Float(b.DamageMultiplier);
            }

            // 3. 阵营被动与主动技能冷却
            var factionKeys = new List<int>(world.Combat.PlayerFactions.Keys);
            factionKeys.Sort();
            h.Int(factionKeys.Count);
            for (int i = 0; i < factionKeys.Count; i++)
            {
                int k = factionKeys[i];
                h.Int(k);
                h.String(world.Combat.PlayerFactions[k]?.id);
            }

            var skillKeys = new List<int>(world.Combat.PlayerSkills.Keys);
            skillKeys.Sort();
            h.Int(skillKeys.Count);
            for (int i = 0; i < skillKeys.Count; i++)
            {
                int k = skillKeys[i];
                var rt = world.Combat.PlayerSkills[k];
                h.Int(k);
                h.String(rt?.Skill?.Id);
                h.Float(rt?.ReadyAt ?? 0f);
            }

            var skillLog = world.Combat.SkillCastLog;
            h.Int(skillLog.Count);
            for (int i = 0; i < skillLog.Count; i++)
            {
                h.Int(skillLog[i].owner);
                h.String(skillLog[i].skillId);
                h.Float(skillLog[i].castAt);
            }

            // 4. Nav 路径状态（_paths 与 _pathTargets）
            var pathKeys = new List<int>(world.Paths.Keys);
            pathKeys.Sort();
            h.Int(pathKeys.Count);
            for (int i = 0; i < pathKeys.Count; i++)
            {
                int uid = pathKeys[i];
                var st = world.Paths[uid];
                h.Int(uid);
                h.Float(st.FinalTarget.x);
                h.Float(st.FinalTarget.y);
                h.Int(st.Cursor);
                h.Int(st.Version);
                h.Int(st.LastPathTick);
                h.Bool(st.Unreachable);
                h.Int(st.ComputeCount);
                h.Int(st.Waypoints.Count);
                for (int w = 0; w < st.Waypoints.Count; w++)
                {
                    h.Float(st.Waypoints[w].x);
                    h.Float(st.Waypoints[w].y);
                }
            }

            var targetKeys = new List<int>(world.PathTargets.Keys);
            targetKeys.Sort();
            h.Int(targetKeys.Count);
            for (int i = 0; i < targetKeys.Count; i++)
            {
                int uid = targetKeys[i];
                var pt = world.PathTargets[uid];
                h.Int(uid);
                h.Float(pt.x);
                h.Float(pt.y);
            }

            // 5. 矿车同 tick 更新去重记录
            var minerKeys = new List<int>(world.MinerUpdatedTicks.Keys);
            minerKeys.Sort();
            h.Int(minerKeys.Count);
            for (int i = 0; i < minerKeys.Count; i++)
            {
                int uid = minerKeys[i];
                h.Int(uid);
                h.Int(world.MinerUpdatedTicks[uid]);
            }

            return h.Value;
        }

        static uint ComputeEco(GameWorld world)
        {
            var h = Hasher.Start();
            var eco = world.Economy;

            FoldIntDict(ref h, eco.Resources);
            FoldIntDict(ref h, eco.TacticalPoints);
            FoldFloatDict(ref h, eco.Score);
            FoldFloatDict(ref h, eco.ResourceAccumulators);
            FoldFloatDict(ref h, eco.TacticalAccumulators);
            FoldFloatDict(ref h, eco.GatherMultipliers);
            h.Float(eco.BeaconScorePerSecond);

            // 精炼厂坐标
            var refKeys = new List<int>(world.Refineries.Keys);
            refKeys.Sort();
            h.Int(refKeys.Count);
            for (int i = 0; i < refKeys.Count; i++)
            {
                int owner = refKeys[i];
                var pos = world.Refineries[owner];
                h.Int(owner);
                h.Float(pos.x);
                h.Float(pos.y);
            }

            // 生产队列（按玩家号排序，队内保持 FIFO 序）
            var qKeys = new List<int>(world.ProductionQueues.Keys);
            qKeys.Sort();
            h.Int(qKeys.Count);
            for (int i = 0; i < qKeys.Count; i++)
            {
                int owner = qKeys[i];
                var q = world.ProductionQueues[owner];
                h.Int(owner);
                h.Int(q.Count);
                for (int j = 0; j < q.Count; j++)
                {
                    var o = q[j];
                    h.Int(o.OrderId);
                    h.Int(o.OwnerId);
                    h.String(o.DefId);
                    h.Float(o.SpawnPos.x);
                    h.Float(o.SpawnPos.y);
                    h.Int(o.PaidCost);
                    h.Float(o.TotalTime);
                    h.Float(o.RemainingTime);
                }
            }

            return h.Value;
        }

        static uint ComputePoints(GameWorld world)
        {
            var h = Hasher.Start();

            // 占点按 Id 排序
            var sortedPoints = new List<CapturePoint>(world.Economy.Points);
            sortedPoints.Sort((a, b) => a.Id.CompareTo(b.Id));
            h.Int(sortedPoints.Count);
            for (int i = 0; i < sortedPoints.Count; i++)
            {
                var p = sortedPoints[i];
                h.Int(p.Id);
                h.Int((int)p.Kind);
                h.Float(p.Position.x);
                h.Float(p.Position.y);
                h.Float(p.CaptureRadius);
                h.Int(p.OwnerId);
                h.Float(p.CaptureProgress);
                h.Int(p.ContestedBy);
                h.Float(p.ScoreWeight);
                h.Float(p.TacticalRate);
                h.Float(p.ResourceRate);
                h.Bool(p.Destroyed);
                h.Int(p.LinkedUnitId);
            }

            // 占领事件日志
            var capEvents = world.Economy.CaptureEvents;
            h.Int(capEvents.Count);
            for (int i = 0; i < capEvents.Count; i++)
            {
                h.Int(capEvents[i].owner);
                h.Int(capEvents[i].pointId);
            }

            return h.Value;
        }

        static uint ComputeMeta(GameWorld world)
        {
            var h = Hasher.Start();

            h.Int(world.Tick);
            h.Float(world.Clock.FixedStep);
            h.Int(world.NextUnitId);
            h.Int(world.NextOrderId);
            h.Int(world.Combat.FallbackNextId);

            // 玩家列表（按玩家 Id 升序保证确定性）
            var players = new List<PlayerState>(world.Players);
            players.Sort((a, b) => a.Id.CompareTo(b.Id));
            h.Int(players.Count);
            for (int i = 0; i < players.Count; i++)
            {
                var p = players[i];
                h.Int(p.Id);
                h.String(p.FactionId);
                h.String(p.Name);
                h.Float(p.HpBonus);
                h.Bool(p.IsAI);
                h.Int(p.UnitCap);
            }

            // 情报下发历史
            var issued = world.Intel.Issued;
            h.Int(issued.Count);
            for (int i = 0; i < issued.Count; i++)
            {
                var pkg = issued[i];
                h.Int(pkg.OwnerId);
                h.String(pkg.CardId);
                h.Int(pkg.Tier);
                h.Bool(pkg.IsFake);
                h.Float(pkg.ExpiresAt);
                h.ULong(pkg.PayloadHash);
                h.Int(pkg.Contacts.Count);
                for (int j = 0; j < pkg.Contacts.Count; j++)
                {
                    var c = pkg.Contacts[j];
                    h.Int(c.UnitId);
                    h.Float(c.ReportedPosition.x);
                    h.Float(c.ReportedPosition.y);
                    h.String(c.ReportedDefId);
                    h.Bool(c.IsReal);
                }
            }

            // 卡牌释放历史
            var castLog = world.Cards.CastLog;
            h.Int(castLog.Count);
            for (int i = 0; i < castLog.Count; i++)
            {
                h.Int(castLog[i].owner);
                h.String(castLog[i].cardId);
                h.Float(castLog[i].castAt);
            }

            // 终局与对局限制参数
            h.Bool(world.IsOver);
            h.Int(world.WinnerId);
            h.String(world.EndReason);
            h.Float(world.MatchTimeLimit);
            h.Float(world.BeaconWinScore);
            h.String(world.GameModeId);

            // 红警2 经典电力（由存活建筑推导，按玩家顺序计入）
            h.Bool(world.Power.Enabled);
            h.Bool(world.Ore.Enabled);
            if (world.Ore.Enabled) h.Int(unchecked((int)world.ClassicEconomyHash()));
            if (world.Power.Enabled)
            {
                for (int pi = 0; pi < world.Players.Count; pi++)
                {
                    var ps = world.Power.Compute(world.Players[pi].Id, world.Combat.AliveUnits);
                    h.Int(ps.Output);
                    h.Int(ps.Drain);
                }
            }

            // 导航栅格状态
            h.Bool(world.Nav != null);
            if (world.Nav != null)
                h.UInt(world.Nav.BlockedHash);

            return h.Value;
        }

        static void FoldRng(ref Hasher h, Core.DeterministicRandom rng)
        {
            var (s0, s1) = rng.Snapshot();
            h.ULong(s0);
            h.ULong(s1);
        }

        static void FoldIntDict(ref Hasher h, IReadOnlyDictionary<int, int> dict)
        {
            h.Int(dict.Count);
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                h.Int(k);
                h.Int(dict[k]);
            }
        }

        static void FoldFloatDict(ref Hasher h, IReadOnlyDictionary<int, float> dict)
        {
            h.Int(dict.Count);
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            for (int i = 0; i < keys.Count; i++)
            {
                var k = keys[i];
                h.Int(k);
                h.Float(dict[k]);
            }
        }

        /// <summary>FNV-1a 增量哈希器。所有折叠都是整数位运算，跨平台确定。</summary>
        struct Hasher
        {
            uint _h;
            public uint Value => _h;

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
                for (int i = 0; i < s.Length; i++) UInt(s[i]);
            }
        }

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
