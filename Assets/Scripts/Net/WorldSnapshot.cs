using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using GlobalFire.Combat;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Intel;
using GlobalFire.Nav;
using GlobalFire.Units;

namespace GlobalFire.Net
{
    /// <summary>
    /// 联机断线重连、AI 托管与录像回放用的 GameWorld 全量确定性快照。
    ///
    /// 铁律：任意 tick Capture → ToBytes → FromBytes → Restore(DataManager) 得到全新 GameWorld，
    /// 其 WorldChecksum.Compute() 与 5 大子系统哈希必须 bit-level 完全一致，
    /// 且双世界继续步进 N tick 后校验和依然 100% 一致。
    /// </summary>
    public sealed class WorldSnapshot
    {
        public const uint Magic = 0x504E5347u; // "GFSP"
        public const int FormatVersion = 6;

        public sealed class PlayerRecord
        {
            public int Id;
            public string FactionId;
            public string Name;
            public float HpBonus;
            public bool IsAI;
            public int UnitCap;
        }

        public sealed class ProductionOrderRecord
        {
            public int OrderId;
            public int OwnerId;
            public string DefId;
            public Vector2 SpawnPos;
            public int PaidCost;
            public float TotalTime;
            public float RemainingTime;
        }

        public sealed class UnitRecord
        {
            public int Id;
            public int OwnerId;
            public string DefId;
            public float UnitHp;
            public float UnitMaxHp;
            public Vector2 Position;
            public Vector2 Velocity;
            public UnitState State;
            public int TargetUnitId;
            public Vector2 MoveTarget;
            public bool HasMoveOrder;
            public Vector2 AttackMoveTarget;
            public bool HasAttackMoveOrder;
            public float AttackCooldown;
            public float StunUntil;
            public float SlowUntil;
            public float SlowFactor;
            public float ArmorBoostUntil;
            public int CarryAmount;
            public float CarryFraction;
            public bool MineTrip;
            public int AssignedMineId;
            public bool Repairing;
            public float RepairCostAccum;
        }

        public sealed class SkillStateRecord
        {
            public int PlayerId;
            public string FactionId;
            public string SkillId;
            public float ReadyAt;
        }

        public sealed class SkillCastRecord
        {
            public int OwnerId;
            public string SkillId;
            public float CastAt;
        }

        public sealed class CapturePointRecord
        {
            public int Id;
            public StructureKind Kind;
            public Vector2 Position;
            public float CaptureRadius;
            public int OwnerId;
            public float CaptureProgress;
            public int ContestedBy;
            public float ScoreWeight;
            public float TacticalRate;
            public float ResourceRate;
            public bool Destroyed;
            public int LinkedUnitId;
        }

        public sealed class PathRecord
        {
            public int UnitId;
            public Vector2 FinalTarget;
            public int Cursor;
            public int Version;
            public int LastPathTick;
            public bool Unreachable;
            public int ComputeCount;
            public List<Vector2> Waypoints = new();
        }

        // ---- 元数据与校验和 ----
        public int Tick;
        public float FixedStep;
        public SubsystemChecksums Checksums;
        public uint Checksum => Checksums.Total;

        // ---- 随机流 ----
        public ulong ServerRngS0;
        public ulong ServerRngS1;
        public ulong CombatRngS0;
        public ulong CombatRngS1;

        // ---- 世界与玩家 ----
        public int NextUnitId;
        public int NextOrderId;
        public int FallbackNextUnitId;
        public bool IsOver;
        public int WinnerId;
        public string EndReason;
        public float MatchTimeLimit;
        public float BeaconWinScore;
        /// <summary>对局模式 id（v3）：恢复时重建相同的模式开关。</summary>
        public string GameModeId;
        /// <summary>classic_ra2 矿区/采矿车状态（v4）、经典建造队列（v5）与黑幕已探索状态（v6），GameWorld 自序列化的不透明字节。</summary>
        public byte[] ClassicEconomyState;

        public readonly List<PlayerRecord> Players = new();
        public readonly Dictionary<int, List<ProductionOrderRecord>> ProductionQueues = new();

        // ---- 战斗与单位 ----
        public readonly List<UnitRecord> Units = new();
        public readonly List<CombatSystem.UnitBuffSnapshot> UnitBuffs = new();
        public readonly List<SkillStateRecord> PlayerSkillStates = new();
        public readonly List<SkillCastRecord> SkillCastLog = new();

        // ---- 经济与占点 ----
        public float BeaconScorePerSecond;
        public readonly Dictionary<int, int> Resources = new();
        public readonly Dictionary<int, int> TacticalPoints = new();
        public readonly Dictionary<int, float> Score = new();
        public readonly Dictionary<int, float> ResourceAccumulators = new();
        public readonly Dictionary<int, float> TacticalAccumulators = new();
        public readonly Dictionary<int, float> GatherMultipliers = new();
        public readonly List<CapturePointRecord> Points = new();
        public readonly List<(int owner, int pointId)> CaptureEvents = new();
        public readonly Dictionary<int, Vector2> Refineries = new();
        public readonly Dictionary<int, int> MinerUpdatedTicks = new();

        // ---- 情报与卡牌 ----
        public readonly List<IntelSystem.IntelPackage> IntelIssued = new();
        public readonly List<(int owner, string cardId, float castAt)> CardCastLog = new();

        // ---- 寻路与导航 ----
        public bool HasNav;
        public Vector2 NavOrigin;
        public int NavWidth;
        public int NavHeight;
        public float NavCellSize;
        public int NavFindPathCallCount;
        public byte[] NavBlockedBitset;
        public readonly List<PathRecord> Paths = new();
        public readonly Dictionary<int, Vector2> PathTargets = new();

        /// <summary>从活动 GameWorld 无副作用采集全量确定性快照。</summary>
        public static WorldSnapshot Capture(GameWorld world)
        {
            if (world == null) throw new ArgumentNullException(nameof(world));

            var snap = new WorldSnapshot
            {
                Tick = world.Tick,
                FixedStep = world.Clock.FixedStep,
                Checksums = WorldChecksum.ComputeBreakdown(world),
                NextUnitId = world.NextUnitId,
                NextOrderId = world.NextOrderId,
                FallbackNextUnitId = world.Combat.FallbackNextId,
                IsOver = world.IsOver,
                WinnerId = world.WinnerId,
                EndReason = world.EndReason,
                MatchTimeLimit = world.MatchTimeLimit,
                BeaconWinScore = world.BeaconWinScore,
                GameModeId = world.GameModeId,
                BeaconScorePerSecond = world.Economy.BeaconScorePerSecond
            };

            (snap.ServerRngS0, snap.ServerRngS1) = world.ServerRng.Snapshot();
            (snap.CombatRngS0, snap.CombatRngS1) = world.Combat.Rng.Snapshot();

            // Players
            for (int i = 0; i < world.Players.Count; i++)
            {
                var p = world.Players[i];
                snap.Players.Add(new PlayerRecord
                {
                    Id = p.Id,
                    FactionId = p.FactionId,
                    Name = p.Name,
                    HpBonus = p.HpBonus,
                    IsAI = p.IsAI,
                    UnitCap = p.UnitCap
                });
            }

            // ProductionQueues
            foreach (var kv in world.ProductionQueues)
            {
                var list = new List<ProductionOrderRecord>(kv.Value.Count);
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    var o = kv.Value[i];
                    list.Add(new ProductionOrderRecord
                    {
                        OrderId = o.OrderId,
                        OwnerId = o.OwnerId,
                        DefId = o.DefId,
                        SpawnPos = o.SpawnPos,
                        PaidCost = o.PaidCost,
                        TotalTime = o.TotalTime,
                        RemainingTime = o.RemainingTime
                    });
                }
                snap.ProductionQueues[kv.Key] = list;
            }

            // Combat.Units
            for (int i = 0; i < world.Combat.Units.Count; i++)
            {
                var u = world.Combat.Units[i];
                snap.Units.Add(new UnitRecord
                {
                    Id = u.Id,
                    OwnerId = u.OwnerId,
                    DefId = u.DefId,
                    UnitHp = u.Hp,
                    UnitMaxHp = u.MaxHp,
                    Position = u.Position,
                    Velocity = u.Velocity,
                    State = u.State,
                    TargetUnitId = u.TargetUnitId,
                    MoveTarget = u.MoveTarget,
                    HasMoveOrder = u.HasMoveOrder,
                    AttackMoveTarget = u.AttackMoveTarget,
                    HasAttackMoveOrder = u.HasAttackMoveOrder,
                    AttackCooldown = u.AttackCooldown,
                    StunUntil = u.StunUntil,
                    SlowUntil = u.SlowUntil,
                    SlowFactor = u.SlowFactor,
                    ArmorBoostUntil = u.ArmorBoostUntil,
                    CarryAmount = u.CarryAmount,
                    CarryFraction = u.CarryFraction,
                    MineTrip = u.MineTrip,
                    AssignedMineId = u.AssignedMineId,
                    Repairing = u.Repairing,
                    RepairCostAccum = u.RepairCostAccum
                });
            }

            world.Combat.CopyUnitBuffs(snap.UnitBuffs);

            // Faction passive + skill cooldowns
            var playerSkillIds = new SortedSet<int>();
            foreach (var k in world.Combat.PlayerFactions.Keys) playerSkillIds.Add(k);
            foreach (var k in world.Combat.PlayerSkills.Keys) playerSkillIds.Add(k);
            foreach (var pid in playerSkillIds)
            {
                world.Combat.PlayerFactions.TryGetValue(pid, out var fdef);
                world.Combat.PlayerSkills.TryGetValue(pid, out var srt);
                snap.PlayerSkillStates.Add(new SkillStateRecord
                {
                    PlayerId = pid,
                    FactionId = fdef?.id,
                    SkillId = srt?.Skill?.Id,
                    ReadyAt = srt?.ReadyAt ?? 0f
                });
            }

            for (int i = 0; i < world.Combat.SkillCastLog.Count; i++)
            {
                var entry = world.Combat.SkillCastLog[i];
                snap.SkillCastLog.Add(new SkillCastRecord
                {
                    OwnerId = entry.owner,
                    SkillId = entry.skillId,
                    CastAt = entry.castAt
                });
            }

            // Economy
            CopyDict(world.Economy.Resources, snap.Resources);
            CopyDict(world.Economy.TacticalPoints, snap.TacticalPoints);
            CopyDict(world.Economy.Score, snap.Score);
            CopyDict(world.Economy.ResourceAccumulators, snap.ResourceAccumulators);
            CopyDict(world.Economy.TacticalAccumulators, snap.TacticalAccumulators);
            CopyDict(world.Economy.GatherMultipliers, snap.GatherMultipliers);

            for (int i = 0; i < world.Economy.Points.Count; i++)
            {
                var pt = world.Economy.Points[i];
                snap.Points.Add(new CapturePointRecord
                {
                    Id = pt.Id,
                    Kind = pt.Kind,
                    Position = pt.Position,
                    CaptureRadius = pt.CaptureRadius,
                    OwnerId = pt.OwnerId,
                    CaptureProgress = pt.CaptureProgress,
                    ContestedBy = pt.ContestedBy,
                    ScoreWeight = pt.ScoreWeight,
                    TacticalRate = pt.TacticalRate,
                    ResourceRate = pt.ResourceRate,
                    Destroyed = pt.Destroyed,
                    LinkedUnitId = pt.LinkedUnitId
                });
            }

            for (int i = 0; i < world.Economy.CaptureEvents.Count; i++)
                snap.CaptureEvents.Add(world.Economy.CaptureEvents[i]);

            CopyDict(world.Refineries, snap.Refineries);
            CopyDict(world.MinerUpdatedTicks, snap.MinerUpdatedTicks);

            // Intel
            for (int i = 0; i < world.Intel.Issued.Count; i++)
            {
                var src = world.Intel.Issued[i];
                var pkg = new IntelSystem.IntelPackage
                {
                    OwnerId = src.OwnerId,
                    CardId = src.CardId,
                    Tier = src.Tier,
                    IsFake = src.IsFake,
                    ExpiresAt = src.ExpiresAt,
                    PayloadHash = src.PayloadHash
                };
                for (int j = 0; j < src.Contacts.Count; j++)
                {
                    var c = src.Contacts[j];
                    pkg.Contacts.Add(new IntelSystem.IntelContact
                    {
                        UnitId = c.UnitId,
                        ReportedPosition = c.ReportedPosition,
                        ReportedDefId = c.ReportedDefId,
                        IsReal = c.IsReal
                    });
                }
                snap.IntelIssued.Add(pkg);
            }

            // Cards
            for (int i = 0; i < world.Cards.CastLog.Count; i++)
                snap.CardCastLog.Add(world.Cards.CastLog[i]);

            // Nav + Paths
            if (world.Nav != null)
            {
                snap.HasNav = true;
                snap.NavOrigin = world.Nav.Origin;
                snap.NavWidth = world.Nav.Width;
                snap.NavHeight = world.Nav.Height;
                snap.NavCellSize = world.Nav.CellSize;
                snap.NavFindPathCallCount = world.Nav.FindPathCallCount;
                snap.NavBlockedBitset = world.Nav.ExportBlockedBitset();
            }

            var pathKeys = new List<int>(world.Paths.Keys);
            pathKeys.Sort();
            for (int i = 0; i < pathKeys.Count; i++)
            {
                int uid = pathKeys[i];
                var st = world.Paths[uid];
                var rec = new PathRecord
                {
                    UnitId = uid,
                    FinalTarget = st.FinalTarget,
                    Cursor = st.Cursor,
                    Version = st.Version,
                    LastPathTick = st.LastPathTick,
                    Unreachable = st.Unreachable,
                    ComputeCount = st.ComputeCount
                };
                rec.Waypoints.AddRange(st.Waypoints);
                snap.Paths.Add(rec);
            }

            CopyDict(world.PathTargets, snap.PathTargets);
            snap.ClassicEconomyState = world.SaveClassicEconomyState();
            return snap;
        }

        /// <summary>从快照无损重建全新 GameWorld（不触发事件总线，不污染全局状态）。</summary>
        public GameWorld Restore(DataManager data)
        {
            if (data == null) throw new ArgumentNullException(nameof(data));

            var world = new GameWorld(data, 1UL, GameModeId);
            world.Clock.Restore(Tick);
            world.ServerRng.Restore((ServerRngS0, ServerRngS1));
            world.Combat.Rng.Restore((CombatRngS0, CombatRngS1));

            // Players
            var players = new List<PlayerState>(Players.Count);
            for (int i = 0; i < Players.Count; i++)
            {
                var p = Players[i];
                players.Add(new PlayerState
                {
                    Id = p.Id,
                    FactionId = p.FactionId,
                    Name = p.Name,
                    HpBonus = p.HpBonus,
                    IsAI = p.IsAI,
                    UnitCap = p.UnitCap
                });
            }

            // ProductionQueues
            var queues = new Dictionary<int, List<ProductionOrder>>(ProductionQueues.Count);
            foreach (var kv in ProductionQueues)
            {
                var q = new List<ProductionOrder>(kv.Value.Count);
                for (int i = 0; i < kv.Value.Count; i++)
                {
                    var o = kv.Value[i];
                    q.Add(new ProductionOrder
                    {
                        OrderId = o.OrderId,
                        OwnerId = o.OwnerId,
                        DefId = o.DefId,
                        SpawnPos = o.SpawnPos,
                        PaidCost = o.PaidCost,
                        TotalTime = o.TotalTime,
                        RemainingTime = o.RemainingTime
                    });
                }
                queues[kv.Key] = q;
            }

            // Combat
            world.Combat.ClearForRestore(FallbackNextUnitId);
            for (int i = 0; i < Units.Count; i++)
            {
                var rec = Units[i];
                var def = data.Unit(rec.DefId);
                var unit = new UnitRuntime(rec.Id, def, rec.OwnerId, rec.Position, 0f);
                unit.RestoreSnapshotState(
                    rec.UnitHp,
                    rec.UnitMaxHp,
                    rec.Position,
                    rec.Velocity,
                    rec.State,
                    rec.TargetUnitId,
                    rec.MoveTarget,
                    rec.HasMoveOrder,
                    rec.AttackMoveTarget,
                    rec.HasAttackMoveOrder,
                    rec.AttackCooldown,
                    rec.StunUntil,
                    rec.SlowUntil,
                    rec.SlowFactor,
                    rec.ArmorBoostUntil,
                    rec.CarryAmount,
                    rec.CarryFraction,
                    rec.MineTrip,
                    rec.AssignedMineId,
                    rec.Repairing,
                    rec.RepairCostAccum);
                world.Combat.RestoreUnit(unit);
            }

            for (int i = 0; i < PlayerSkillStates.Count; i++)
            {
                var s = PlayerSkillStates[i];
                world.Combat.RestoreFactionAndSkill(s.PlayerId, s.FactionId, s.SkillId, s.ReadyAt);
            }
            for (int i = 0; i < UnitBuffs.Count; i++)
            {
                var b = UnitBuffs[i];
                world.Combat.RestoreUnitBuff(in b);
            }
            for (int i = 0; i < SkillCastLog.Count; i++)
            {
                var c = SkillCastLog[i];
                world.Combat.RestoreSkillCastLogEntry(c.OwnerId, c.SkillId, c.CastAt);
            }

            // Economy
            world.Economy.ClearForRestore(BeaconScorePerSecond);
            var ecoPlayers = new SortedSet<int>();
            foreach (var k in Resources.Keys) ecoPlayers.Add(k);
            foreach (var k in TacticalPoints.Keys) ecoPlayers.Add(k);
            foreach (var k in Score.Keys) ecoPlayers.Add(k);
            foreach (var pid in ecoPlayers)
            {
                Resources.TryGetValue(pid, out int res);
                TacticalPoints.TryGetValue(pid, out int tac);
                Score.TryGetValue(pid, out float sc);
                ResourceAccumulators.TryGetValue(pid, out float resAcc);
                TacticalAccumulators.TryGetValue(pid, out float tacAcc);
                if (!GatherMultipliers.TryGetValue(pid, out float mult) || mult <= 0f) mult = 1f;
                world.Economy.RestorePlayerEconomy(pid, res, tac, sc, resAcc, tacAcc, mult);
            }

            for (int i = 0; i < Points.Count; i++)
            {
                var p = Points[i];
                world.Economy.RestorePoint(new CapturePoint
                {
                    Id = p.Id,
                    Kind = p.Kind,
                    Position = p.Position,
                    CaptureRadius = p.CaptureRadius,
                    OwnerId = p.OwnerId,
                    CaptureProgress = p.CaptureProgress,
                    ContestedBy = p.ContestedBy,
                    ScoreWeight = p.ScoreWeight,
                    TacticalRate = p.TacticalRate,
                    ResourceRate = p.ResourceRate,
                    Destroyed = p.Destroyed,
                    LinkedUnitId = p.LinkedUnitId
                });
            }
            for (int i = 0; i < CaptureEvents.Count; i++)
                world.Economy.RestoreCaptureEvent(CaptureEvents[i].owner, CaptureEvents[i].pointId);

            // Intel & Cards
            world.Intel.ClearAndRestore(IntelIssued);
            world.Cards.ClearAndRestore(CardCastLog);

            // Nav & Paths
            NavigationGrid nav = HasNav
                ? NavigationGrid.FromBlockedBitset(NavOrigin, NavWidth, NavHeight, NavCellSize, NavBlockedBitset, NavFindPathCallCount)
                : null;

            var paths = new Dictionary<int, PathAgent.PathState>(Paths.Count);
            for (int i = 0; i < Paths.Count; i++)
            {
                var src = Paths[i];
                var st = new PathAgent.PathState
                {
                    FinalTarget = src.FinalTarget,
                    Cursor = src.Cursor,
                    Version = src.Version,
                    LastPathTick = src.LastPathTick,
                    Unreachable = src.Unreachable,
                    ComputeCount = src.ComputeCount
                };
                st.Waypoints.AddRange(src.Waypoints);
                paths[src.UnitId] = st;
            }

            world.RestoreWorldState(
                NextUnitId,
                NextOrderId,
                IsOver,
                WinnerId,
                EndReason,
                MatchTimeLimit,
                BeaconWinScore,
                nav,
                players,
                paths,
                PathTargets,
                Refineries,
                MinerUpdatedTicks,
                queues);
            world.LoadClassicEconomyState(ClassicEconomyState);

            return world;
        }

        // --------------------- 确定性二进制序列化 ---------------------

        public byte[] ToBytes()
        {
            using var ms = new MemoryStream(4096);
            using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
            {
                w.Write(Magic);
                w.Write(FormatVersion);

                w.Write(Tick);
                w.Write(FixedStep);
                w.Write(Checksums.Total);
                w.Write(Checksums.Rng);
                w.Write(Checksums.Units);
                w.Write(Checksums.Eco);
                w.Write(Checksums.Points);
                w.Write(Checksums.Meta);

                w.Write(ServerRngS0);
                w.Write(ServerRngS1);
                w.Write(CombatRngS0);
                w.Write(CombatRngS1);

                w.Write(NextUnitId);
                w.Write(NextOrderId);
                w.Write(FallbackNextUnitId);
                w.Write(IsOver);
                w.Write(WinnerId);
                WriteString(w, EndReason);
                w.Write(MatchTimeLimit);
                w.Write(BeaconWinScore);
                WriteString(w, GameModeId);

                // Players
                w.Write(Players.Count);
                for (int i = 0; i < Players.Count; i++)
                {
                    var p = Players[i];
                    w.Write(p.Id);
                    WriteString(w, p.FactionId);
                    WriteString(w, p.Name);
                    w.Write(p.HpBonus);
                    w.Write(p.IsAI);
                    w.Write(p.UnitCap);
                }

                // ProductionQueues (sorted by key)
                var qKeys = new List<int>(ProductionQueues.Keys);
                qKeys.Sort();
                w.Write(qKeys.Count);
                for (int i = 0; i < qKeys.Count; i++)
                {
                    int owner = qKeys[i];
                    var q = ProductionQueues[owner];
                    w.Write(owner);
                    w.Write(q.Count);
                    for (int j = 0; j < q.Count; j++)
                    {
                        var o = q[j];
                        w.Write(o.OrderId);
                        w.Write(o.OwnerId);
                        WriteString(w, o.DefId);
                        WriteVec2(w, o.SpawnPos);
                        w.Write(o.PaidCost);
                        w.Write(o.TotalTime);
                        w.Write(o.RemainingTime);
                    }
                }

                // Units
                w.Write(Units.Count);
                for (int i = 0; i < Units.Count; i++)
                {
                    var u = Units[i];
                    w.Write(u.Id);
                    w.Write(u.OwnerId);
                    WriteString(w, u.DefId);
                    w.Write(u.UnitHp);
                    w.Write(u.UnitMaxHp);
                    WriteVec2(w, u.Position);
                    WriteVec2(w, u.Velocity);
                    w.Write((int)u.State);
                    w.Write(u.TargetUnitId);
                    WriteVec2(w, u.MoveTarget);
                    w.Write(u.HasMoveOrder);
                    WriteVec2(w, u.AttackMoveTarget);
                    w.Write(u.HasAttackMoveOrder);
                    w.Write(u.AttackCooldown);
                    w.Write(u.StunUntil);
                    w.Write(u.SlowUntil);
                    w.Write(u.SlowFactor);
                    w.Write(u.ArmorBoostUntil);
                    w.Write(u.CarryAmount);
                    w.Write(u.CarryFraction);
                    w.Write(u.MineTrip);
                    w.Write(u.AssignedMineId);
                    w.Write(u.Repairing);
                    w.Write(u.RepairCostAccum);
                }

                // UnitBuffs
                w.Write(UnitBuffs.Count);
                for (int i = 0; i < UnitBuffs.Count; i++)
                {
                    var b = UnitBuffs[i];
                    w.Write(b.UnitId);
                    w.Write(b.Until);
                    w.Write(b.SpeedBonus);
                    w.Write(b.ReloadMultiplier);
                    w.Write(b.DamageMultiplier);
                }

                // PlayerSkillStates
                w.Write(PlayerSkillStates.Count);
                for (int i = 0; i < PlayerSkillStates.Count; i++)
                {
                    var s = PlayerSkillStates[i];
                    w.Write(s.PlayerId);
                    WriteString(w, s.FactionId);
                    WriteString(w, s.SkillId);
                    w.Write(s.ReadyAt);
                }

                // SkillCastLog
                w.Write(SkillCastLog.Count);
                for (int i = 0; i < SkillCastLog.Count; i++)
                {
                    var c = SkillCastLog[i];
                    w.Write(c.OwnerId);
                    WriteString(w, c.SkillId);
                    w.Write(c.CastAt);
                }

                // Economy
                w.Write(BeaconScorePerSecond);
                WriteIntDict(w, Resources);
                WriteIntDict(w, TacticalPoints);
                WriteFloatDict(w, Score);
                WriteFloatDict(w, ResourceAccumulators);
                WriteFloatDict(w, TacticalAccumulators);
                WriteFloatDict(w, GatherMultipliers);

                w.Write(Points.Count);
                for (int i = 0; i < Points.Count; i++)
                {
                    var pt = Points[i];
                    w.Write(pt.Id);
                    w.Write((int)pt.Kind);
                    WriteVec2(w, pt.Position);
                    w.Write(pt.CaptureRadius);
                    w.Write(pt.OwnerId);
                    w.Write(pt.CaptureProgress);
                    w.Write(pt.ContestedBy);
                    w.Write(pt.ScoreWeight);
                    w.Write(pt.TacticalRate);
                    w.Write(pt.ResourceRate);
                    w.Write(pt.Destroyed);
                    w.Write(pt.LinkedUnitId);
                }

                w.Write(CaptureEvents.Count);
                for (int i = 0; i < CaptureEvents.Count; i++)
                {
                    w.Write(CaptureEvents[i].owner);
                    w.Write(CaptureEvents[i].pointId);
                }

                WriteVec2Dict(w, Refineries);
                WriteIntDict(w, MinerUpdatedTicks);

                // Intel
                w.Write(IntelIssued.Count);
                for (int i = 0; i < IntelIssued.Count; i++)
                {
                    var pkg = IntelIssued[i];
                    w.Write(pkg.OwnerId);
                    WriteString(w, pkg.CardId);
                    w.Write(pkg.Tier);
                    w.Write(pkg.IsFake);
                    w.Write(pkg.ExpiresAt);
                    w.Write(pkg.PayloadHash);
                    w.Write(pkg.Contacts.Count);
                    for (int j = 0; j < pkg.Contacts.Count; j++)
                    {
                        var c = pkg.Contacts[j];
                        w.Write(c.UnitId);
                        WriteVec2(w, c.ReportedPosition);
                        WriteString(w, c.ReportedDefId);
                        w.Write(c.IsReal);
                    }
                }

                // Cards
                w.Write(CardCastLog.Count);
                for (int i = 0; i < CardCastLog.Count; i++)
                {
                    w.Write(CardCastLog[i].owner);
                    WriteString(w, CardCastLog[i].cardId);
                    w.Write(CardCastLog[i].castAt);
                }

                // Nav & Paths
                w.Write(HasNav);
                if (HasNav)
                {
                    WriteVec2(w, NavOrigin);
                    w.Write(NavWidth);
                    w.Write(NavHeight);
                    w.Write(NavCellSize);
                    w.Write(NavFindPathCallCount);
                    var bitset = NavBlockedBitset ?? Array.Empty<byte>();
                    w.Write(bitset.Length);
                    w.Write(bitset);
                }

                w.Write(Paths.Count);
                for (int i = 0; i < Paths.Count; i++)
                {
                    var p = Paths[i];
                    w.Write(p.UnitId);
                    WriteVec2(w, p.FinalTarget);
                    w.Write(p.Cursor);
                    w.Write(p.Version);
                    w.Write(p.LastPathTick);
                    w.Write(p.Unreachable);
                    w.Write(p.ComputeCount);
                    w.Write(p.Waypoints.Count);
                    for (int j = 0; j < p.Waypoints.Count; j++)
                        WriteVec2(w, p.Waypoints[j]);
                }

                WriteVec2Dict(w, PathTargets);
                var classic = ClassicEconomyState ?? Array.Empty<byte>();
                w.Write(classic.Length);
                w.Write(classic);
            }

            var payload = ms.ToArray();
            uint integrity = ComputeBytesFnv1a(payload, 0, payload.Length);
            var finalBytes = new byte[payload.Length + 4];
            Buffer.BlockCopy(payload, 0, finalBytes, 0, payload.Length);
            finalBytes[payload.Length] = (byte)(integrity & 0xFF);
            finalBytes[payload.Length + 1] = (byte)((integrity >> 8) & 0xFF);
            finalBytes[payload.Length + 2] = (byte)((integrity >> 16) & 0xFF);
            finalBytes[payload.Length + 3] = (byte)((integrity >> 24) & 0xFF);
            return finalBytes;
        }

        public static WorldSnapshot FromBytes(byte[] bytes)
        {
            if (!TryFromBytes(bytes, out var snap, out var error))
                throw new InvalidDataException(error);
            return snap;
        }

        public static bool TryFromBytes(byte[] bytes, out WorldSnapshot snap, out string error)
        {
            snap = null;
            if (bytes == null || bytes.Length < 12)
            {
                error = "snapshot_too_short";
                return false;
            }

            int payloadLen = bytes.Length - 4;
            uint expectedIntegrity = (uint)(
                bytes[payloadLen]
                | (bytes[payloadLen + 1] << 8)
                | (bytes[payloadLen + 2] << 16)
                | (bytes[payloadLen + 3] << 24));
            uint actualIntegrity = ComputeBytesFnv1a(bytes, 0, payloadLen);
            if (expectedIntegrity != actualIntegrity)
            {
                error = $"snapshot_integrity_mismatch expected={expectedIntegrity:X8} actual={actualIntegrity:X8}";
                return false;
            }

            try
            {
                using var ms = new MemoryStream(bytes, 0, payloadLen, writable: false);
                using var r = new BinaryReader(ms, Encoding.UTF8);

                uint magic = r.ReadUInt32();
                if (magic != Magic)
                {
                    error = $"invalid_magic:{magic:X8}";
                    return false;
                }
                int version = r.ReadInt32();
                if (version != FormatVersion)
                {
                    error = $"unsupported_version:{version}";
                    return false;
                }

                int tick = r.ReadInt32();
                float fixedStep = r.ReadSingle();
                uint total = r.ReadUInt32();
                uint rng = r.ReadUInt32();
                uint units = r.ReadUInt32();
                uint eco = r.ReadUInt32();
                uint points = r.ReadUInt32();
                uint meta = r.ReadUInt32();

                var result = new WorldSnapshot
                {
                    Tick = tick,
                    FixedStep = fixedStep,
                    Checksums = new SubsystemChecksums(tick, total, rng, units, eco, points, meta),
                    ServerRngS0 = r.ReadUInt64(),
                    ServerRngS1 = r.ReadUInt64(),
                    CombatRngS0 = r.ReadUInt64(),
                    CombatRngS1 = r.ReadUInt64(),
                    NextUnitId = r.ReadInt32(),
                    NextOrderId = r.ReadInt32(),
                    FallbackNextUnitId = r.ReadInt32(),
                    IsOver = r.ReadBoolean(),
                    WinnerId = r.ReadInt32(),
                    EndReason = ReadString(r),
                    MatchTimeLimit = r.ReadSingle(),
                    BeaconWinScore = r.ReadSingle(),
                    GameModeId = ReadString(r)
                };

                int playerCount = r.ReadInt32();
                for (int i = 0; i < playerCount; i++)
                {
                    result.Players.Add(new PlayerRecord
                    {
                        Id = r.ReadInt32(),
                        FactionId = ReadString(r),
                        Name = ReadString(r),
                        HpBonus = r.ReadSingle(),
                        IsAI = r.ReadBoolean(),
                        UnitCap = r.ReadInt32()
                    });
                }

                int queueOwnerCount = r.ReadInt32();
                for (int i = 0; i < queueOwnerCount; i++)
                {
                    int owner = r.ReadInt32();
                    int qLen = r.ReadInt32();
                    var list = new List<ProductionOrderRecord>(qLen);
                    for (int j = 0; j < qLen; j++)
                    {
                        list.Add(new ProductionOrderRecord
                        {
                            OrderId = r.ReadInt32(),
                            OwnerId = r.ReadInt32(),
                            DefId = ReadString(r),
                            SpawnPos = ReadVec2(r),
                            PaidCost = r.ReadInt32(),
                            TotalTime = r.ReadSingle(),
                            RemainingTime = r.ReadSingle()
                        });
                    }
                    result.ProductionQueues[owner] = list;
                }

                int unitCount = r.ReadInt32();
                for (int i = 0; i < unitCount; i++)
                {
                    result.Units.Add(new UnitRecord
                    {
                        Id = r.ReadInt32(),
                        OwnerId = r.ReadInt32(),
                        DefId = ReadString(r),
                        UnitHp = r.ReadSingle(),
                        UnitMaxHp = r.ReadSingle(),
                        Position = ReadVec2(r),
                        Velocity = ReadVec2(r),
                        State = (UnitState)r.ReadInt32(),
                        TargetUnitId = r.ReadInt32(),
                        MoveTarget = ReadVec2(r),
                        HasMoveOrder = r.ReadBoolean(),
                        AttackMoveTarget = ReadVec2(r),
                        HasAttackMoveOrder = r.ReadBoolean(),
                        AttackCooldown = r.ReadSingle(),
                        StunUntil = r.ReadSingle(),
                        SlowUntil = r.ReadSingle(),
                        SlowFactor = r.ReadSingle(),
                        ArmorBoostUntil = r.ReadSingle(),
                        CarryAmount = r.ReadInt32(),
                        CarryFraction = r.ReadSingle(),
                        MineTrip = r.ReadBoolean(),
                        AssignedMineId = r.ReadInt32(),
                        Repairing = r.ReadBoolean(),
                        RepairCostAccum = r.ReadSingle()
                    });
                }

                int buffCount = r.ReadInt32();
                for (int i = 0; i < buffCount; i++)
                {
                    result.UnitBuffs.Add(new CombatSystem.UnitBuffSnapshot
                    {
                        UnitId = r.ReadInt32(),
                        Until = r.ReadSingle(),
                        SpeedBonus = r.ReadSingle(),
                        ReloadMultiplier = r.ReadSingle(),
                        DamageMultiplier = r.ReadSingle()
                    });
                }

                int skillStateCount = r.ReadInt32();
                for (int i = 0; i < skillStateCount; i++)
                {
                    result.PlayerSkillStates.Add(new SkillStateRecord
                    {
                        PlayerId = r.ReadInt32(),
                        FactionId = ReadString(r),
                        SkillId = ReadString(r),
                        ReadyAt = r.ReadSingle()
                    });
                }

                int skillCastCount = r.ReadInt32();
                for (int i = 0; i < skillCastCount; i++)
                {
                    result.SkillCastLog.Add(new SkillCastRecord
                    {
                        OwnerId = r.ReadInt32(),
                        SkillId = ReadString(r),
                        CastAt = r.ReadSingle()
                    });
                }

                result.BeaconScorePerSecond = r.ReadSingle();
                ReadIntDict(r, result.Resources);
                ReadIntDict(r, result.TacticalPoints);
                ReadFloatDict(r, result.Score);
                ReadFloatDict(r, result.ResourceAccumulators);
                ReadFloatDict(r, result.TacticalAccumulators);
                ReadFloatDict(r, result.GatherMultipliers);

                int pointCount = r.ReadInt32();
                for (int i = 0; i < pointCount; i++)
                {
                    result.Points.Add(new CapturePointRecord
                    {
                        Id = r.ReadInt32(),
                        Kind = (StructureKind)r.ReadInt32(),
                        Position = ReadVec2(r),
                        CaptureRadius = r.ReadSingle(),
                        OwnerId = r.ReadInt32(),
                        CaptureProgress = r.ReadSingle(),
                        ContestedBy = r.ReadInt32(),
                        ScoreWeight = r.ReadSingle(),
                        TacticalRate = r.ReadSingle(),
                        ResourceRate = r.ReadSingle(),
                        Destroyed = r.ReadBoolean(),
                        LinkedUnitId = r.ReadInt32()
                    });
                }

                int capEvCount = r.ReadInt32();
                for (int i = 0; i < capEvCount; i++)
                    result.CaptureEvents.Add((r.ReadInt32(), r.ReadInt32()));

                ReadVec2Dict(r, result.Refineries);
                ReadIntDict(r, result.MinerUpdatedTicks);

                int intelCount = r.ReadInt32();
                for (int i = 0; i < intelCount; i++)
                {
                    var pkg = new IntelSystem.IntelPackage
                    {
                        OwnerId = r.ReadInt32(),
                        CardId = ReadString(r),
                        Tier = r.ReadInt32(),
                        IsFake = r.ReadBoolean(),
                        ExpiresAt = r.ReadSingle(),
                        PayloadHash = r.ReadUInt64()
                    };
                    int cCount = r.ReadInt32();
                    for (int j = 0; j < cCount; j++)
                    {
                        pkg.Contacts.Add(new IntelSystem.IntelContact
                        {
                            UnitId = r.ReadInt32(),
                            ReportedPosition = ReadVec2(r),
                            ReportedDefId = ReadString(r),
                            IsReal = r.ReadBoolean()
                        });
                    }
                    result.IntelIssued.Add(pkg);
                }

                int cardLogCount = r.ReadInt32();
                for (int i = 0; i < cardLogCount; i++)
                    result.CardCastLog.Add((r.ReadInt32(), ReadString(r), r.ReadSingle()));

                result.HasNav = r.ReadBoolean();
                if (result.HasNav)
                {
                    result.NavOrigin = ReadVec2(r);
                    result.NavWidth = r.ReadInt32();
                    result.NavHeight = r.ReadInt32();
                    result.NavCellSize = r.ReadSingle();
                    result.NavFindPathCallCount = r.ReadInt32();
                    int bitsetLen = r.ReadInt32();
                    result.NavBlockedBitset = bitsetLen > 0 ? r.ReadBytes(bitsetLen) : Array.Empty<byte>();
                }

                int pathCount = r.ReadInt32();
                for (int i = 0; i < pathCount; i++)
                {
                    var p = new PathRecord
                    {
                        UnitId = r.ReadInt32(),
                        FinalTarget = ReadVec2(r),
                        Cursor = r.ReadInt32(),
                        Version = r.ReadInt32(),
                        LastPathTick = r.ReadInt32(),
                        Unreachable = r.ReadBoolean(),
                        ComputeCount = r.ReadInt32()
                    };
                    int wpCount = r.ReadInt32();
                    for (int j = 0; j < wpCount; j++)
                        p.Waypoints.Add(ReadVec2(r));
                    result.Paths.Add(p);
                }

                ReadVec2Dict(r, result.PathTargets);
                int classicLen = r.ReadInt32();
                if (classicLen < 0 || classicLen > payloadLen)
                {
                    error = $"bad_classic_len {classicLen}";
                    return false;
                }
                result.ClassicEconomyState = r.ReadBytes(classicLen);

                if (ms.Position != payloadLen)
                {
                    error = $"trailing_bytes pos={ms.Position} len={payloadLen}";
                    return false;
                }

                snap = result;
                error = null;
                return true;
            }
            catch (Exception ex)
            {
                error = $"snapshot_parse_error:{ex.GetType().Name}:{ex.Message}";
                return false;
            }
        }

        static uint ComputeBytesFnv1a(byte[] data, int offset, int length)
        {
            const uint fnvOffset = 2166136261u;
            const uint fnvPrime = 16777619u;
            uint h = fnvOffset;
            int end = offset + length;
            for (int i = offset; i < end; i++)
                h = (h ^ data[i]) * fnvPrime;
            return h;
        }

        static void CopyDict<TVal>(IReadOnlyDictionary<int, TVal> src, Dictionary<int, TVal> dst)
        {
            foreach (var kv in src)
                dst[kv.Key] = kv.Value;
        }

        static void WriteString(BinaryWriter w, string s)
        {
            if (s == null) { w.Write(-1); return; }
            var bytes = Encoding.UTF8.GetBytes(s);
            w.Write(bytes.Length);
            w.Write(bytes);
        }

        static string ReadString(BinaryReader r)
        {
            int len = r.ReadInt32();
            if (len < 0) return null;
            if (len == 0) return "";
            var bytes = r.ReadBytes(len);
            return Encoding.UTF8.GetString(bytes);
        }

        static void WriteVec2(BinaryWriter w, Vector2 v)
        {
            w.Write(v.x);
            w.Write(v.y);
        }

        static Vector2 ReadVec2(BinaryReader r) => new Vector2(r.ReadSingle(), r.ReadSingle());

        static void WriteIntDict(BinaryWriter w, Dictionary<int, int> dict)
        {
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            w.Write(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                int k = keys[i];
                w.Write(k);
                w.Write(dict[k]);
            }
        }

        static void ReadIntDict(BinaryReader r, Dictionary<int, int> dict)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                dict[r.ReadInt32()] = r.ReadInt32();
        }

        static void WriteFloatDict(BinaryWriter w, Dictionary<int, float> dict)
        {
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            w.Write(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                int k = keys[i];
                w.Write(k);
                w.Write(dict[k]);
            }
        }

        static void ReadFloatDict(BinaryReader r, Dictionary<int, float> dict)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                dict[r.ReadInt32()] = r.ReadSingle();
        }

        static void WriteVec2Dict(BinaryWriter w, Dictionary<int, Vector2> dict)
        {
            var keys = new List<int>(dict.Keys);
            keys.Sort();
            w.Write(keys.Count);
            for (int i = 0; i < keys.Count; i++)
            {
                int k = keys[i];
                w.Write(k);
                WriteVec2(w, dict[k]);
            }
        }

        static void ReadVec2Dict(BinaryReader r, Dictionary<int, Vector2> dict)
        {
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
                dict[r.ReadInt32()] = ReadVec2(r);
        }
    }

    /// <summary>单个分片快照传输块。</summary>
    public readonly struct SnapshotChunk
    {
        public readonly uint SnapshotId;
        public readonly int Tick;
        public readonly uint WorldChecksum;
        public readonly int TotalBytes;
        public readonly int ChunkSize;
        public readonly int ChunkIndex;
        public readonly int TotalChunks;
        public readonly byte[] Payload;

        public SnapshotChunk(
            uint snapshotId,
            int tick,
            uint worldChecksum,
            int totalBytes,
            int chunkSize,
            int chunkIndex,
            int totalChunks,
            byte[] payload)
        {
            SnapshotId = snapshotId;
            Tick = tick;
            WorldChecksum = worldChecksum;
            TotalBytes = totalBytes;
            ChunkSize = chunkSize;
            ChunkIndex = chunkIndex;
            TotalChunks = totalChunks;
            Payload = payload;
        }
    }

    /// <summary>确定性快照分片器：把任意 WorldSnapshot 字节流拆分为适配 RPC MTU 的分片。</summary>
    public static class SnapshotChunker
    {
        public const int DefaultChunkBytes = 512;

        public static List<SnapshotChunk> Split(WorldSnapshot snapshot, uint snapshotId, int maxChunkBytes = DefaultChunkBytes)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            var bytes = snapshot.ToBytes();
            return Split(bytes, snapshotId, snapshot.Tick, snapshot.Checksum, maxChunkBytes);
        }

        public static List<SnapshotChunk> Split(
            byte[] bytes,
            uint snapshotId,
            int tick,
            uint worldChecksum,
            int maxChunkBytes = DefaultChunkBytes)
        {
            if (bytes == null || bytes.Length == 0)
                throw new ArgumentException("Snapshot bytes cannot be null or empty", nameof(bytes));
            if (maxChunkBytes <= 0)
                throw new ArgumentOutOfRangeException(nameof(maxChunkBytes));

            int totalChunks = (bytes.Length + maxChunkBytes - 1) / maxChunkBytes;
            var chunks = new List<SnapshotChunk>(totalChunks);
            for (int i = 0; i < totalChunks; i++)
            {
                int offset = i * maxChunkBytes;
                int len = Math.Min(maxChunkBytes, bytes.Length - offset);
                var slice = new byte[len];
                Buffer.BlockCopy(bytes, offset, slice, 0, len);
                chunks.Add(new SnapshotChunk(
                    snapshotId,
                    tick,
                    worldChecksum,
                    bytes.Length,
                    maxChunkBytes,
                    i,
                    totalChunks,
                    slice));
            }
            return chunks;
        }

        /// <summary>无图形端到端分片通道自检：校验分片、乱序重组、字节反序列化与校验和一致。</summary>
        public static (bool ok, string detail) SelfTestChunkChannel(
            GameWorld world,
            DataManager data,
            int chunkBytes = DefaultChunkBytes)
        {
            if (world == null || data == null) return (false, "null_args");
            var snap = WorldSnapshot.Capture(world);
            var bytes = snap.ToBytes();
            var chunks = Split(bytes, 1u, snap.Tick, snap.Checksum, chunkBytes);

            var reassembler = new SnapshotReassembler();
            for (int i = chunks.Count - 1; i >= 0; i -= 2)
            {
                var c = chunks[i];
                if (!reassembler.AcceptChunk(in c, out var err))
                    return (false, $"chunk_reject:{err}");
            }
            for (int i = (chunks.Count % 2 == 0) ? 0 : 1; i < chunks.Count; i += 2)
            {
                var c = chunks[i];
                if (!reassembler.AcceptChunk(in c, out var err))
                    return (false, $"chunk_reject:{err}");
            }

            if (!reassembler.TryRestore(data, out var restored, out var restoredSnap, out var restoreErr))
                return (false, $"restore_failed:{restoreErr}");

            uint origCs = WorldChecksum.Compute(world);
            uint restCs = WorldChecksum.Compute(restored);
            if (origCs != restCs || restCs != restoredSnap.Checksum)
                return (false, $"checksum_mismatch orig={origCs:X8} rest={restCs:X8}");

            return (true, $"tick={snap.Tick} bytes={bytes.Length} chunks={chunks.Count} checksum={restCs:X8}");
        }
    }

    /// <summary>
    /// 断线重连快照分片重组器：支持乱序到达、重复分片幂等去重、新快照抢占与完整校验恢复。
    /// </summary>
    public sealed class SnapshotReassembler
    {
        uint _currentSnapshotId;
        int _tick;
        uint _expectedChecksum;
        int _totalBytes;
        int _totalChunks;
        int _chunkSize;
        byte[] _buffer;
        bool[] _received;
        int _receivedCount;
        bool _completed;

        public uint CurrentSnapshotId => _currentSnapshotId;
        public int CurrentTick => _tick;
        public int ReceivedChunks => _receivedCount;
        public int TotalChunks => _totalChunks;
        public bool IsComplete => _completed && _totalChunks > 0 && _receivedCount == _totalChunks;

        public void Reset()
        {
            _currentSnapshotId = 0;
            _tick = 0;
            _expectedChecksum = 0;
            _totalBytes = 0;
            _totalChunks = 0;
            _chunkSize = 0;
            _buffer = null;
            _received = null;
            _receivedCount = 0;
            _completed = false;
        }

        public bool AcceptChunk(in SnapshotChunk chunk, out string error)
        {
            error = null;
            if (chunk.SnapshotId == 0 || chunk.TotalBytes <= 0 || chunk.ChunkSize <= 0 || chunk.TotalChunks <= 0)
            {
                error = "invalid_chunk_header";
                return false;
            }
            if (chunk.ChunkIndex < 0 || chunk.ChunkIndex >= chunk.TotalChunks)
            {
                error = "chunk_index_out_of_range";
                return false;
            }
            if (chunk.Payload == null || chunk.Payload.Length == 0)
            {
                error = "empty_chunk_payload";
                return false;
            }

            if (chunk.SnapshotId < _currentSnapshotId)
            {
                error = "stale_snapshot_id";
                return false;
            }

            if (chunk.SnapshotId > _currentSnapshotId)
            {
                int expectedTotalChunks = (chunk.TotalBytes + chunk.ChunkSize - 1) / chunk.ChunkSize;
                if (expectedTotalChunks != chunk.TotalChunks)
                {
                    error = "chunk_total_count_mismatch";
                    return false;
                }
                _currentSnapshotId = chunk.SnapshotId;
                _tick = chunk.Tick;
                _expectedChecksum = chunk.WorldChecksum;
                _totalBytes = chunk.TotalBytes;
                _totalChunks = chunk.TotalChunks;
                _chunkSize = chunk.ChunkSize;
                _buffer = new byte[_totalBytes];
                _received = new bool[_totalChunks];
                _receivedCount = 0;
                _completed = false;
            }
            else if (chunk.TotalBytes != _totalBytes || chunk.ChunkSize != _chunkSize || chunk.TotalChunks != _totalChunks || chunk.Tick != _tick)
            {
                error = "chunk_metadata_mismatch";
                return false;
            }

            if (_received[chunk.ChunkIndex])
                return true; // 幂等忽略重复包

            int offset = chunk.ChunkIndex * _chunkSize;
            int expectedLen = chunk.ChunkIndex == _totalChunks - 1
                ? _totalBytes - offset
                : _chunkSize;
            if (expectedLen <= 0 || offset + chunk.Payload.Length > _totalBytes || chunk.Payload.Length != expectedLen)
            {
                error = $"chunk_size_mismatch idx={chunk.ChunkIndex} len={chunk.Payload.Length} expected={expectedLen}";
                return false;
            }

            Buffer.BlockCopy(chunk.Payload, 0, _buffer, offset, chunk.Payload.Length);
            _received[chunk.ChunkIndex] = true;
            _receivedCount++;
            if (_receivedCount == _totalChunks)
                _completed = true;
            return true;
        }

        public bool TryGetBytes(out byte[] bytes)
        {
            if (!IsComplete || _buffer == null)
            {
                bytes = null;
                return false;
            }
            bytes = new byte[_buffer.Length];
            Buffer.BlockCopy(_buffer, 0, bytes, 0, _buffer.Length);
            return true;
        }

        public bool TryRestore(DataManager data, out GameWorld world, out WorldSnapshot snapshot, out string error)
        {
            world = null;
            snapshot = null;
            if (!IsComplete || _buffer == null)
            {
                error = "snapshot_incomplete";
                return false;
            }

            if (!WorldSnapshot.TryFromBytes(_buffer, out snapshot, out error))
                return false;

            if (snapshot.Tick != _tick || snapshot.Checksum != _expectedChecksum)
            {
                error = $"snapshot_header_mismatch expectedTick={_tick} actualTick={snapshot.Tick}";
                return false;
            }

            world = snapshot.Restore(data);
            var restoredBreakdown = WorldChecksum.ComputeBreakdown(world);
            if (!restoredBreakdown.Equals(snapshot.Checksums))
            {
                error = $"restored_checksum_mismatch {ChecksumRingBuffer.DiagnoseMismatch(in restoredBreakdown, in snapshot.Checksums)}";
                world = null;
                return false;
            }

            error = null;
            return true;
        }
    }
}
