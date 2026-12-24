using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Intel;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Presentation
{
    public struct UnitView
    {
        public int Id, OwnerId, TargetUnitId;
        public string DefId;
        public Vector2 Position, Velocity;
        public float Hp, MaxHp;
        public bool IsBuilding;
        public UnitState State;
        public float FacingAngle;
        public float TurretAngle;
    }

    public struct PointView
    {
        public int Id, OwnerId, ContestedBy;
        public StructureKind Kind;
        public Vector2 Position;
        public float CaptureProgress;
    }

    public struct IntelBlipView
    {
        public int UnitId;
        public Vector2 Position;
        public string DefId;
    }

    /// <summary>经典建造页签槽位快照（GF-P1-10）。</summary>
    public struct ClassicBuildSlotView
    {
        public string Tab;
        public string DefId;
        public float Progress01;
        public bool Ready;
        public bool Paused;
    }

    public struct ProductionOrderView
    {
        public int OrderId;
        public string DefId;
        public int PaidCost;
        public float RemainingTime;
        public float TotalTime;
    }

    public struct PlayerScoreView
    {
        public int PlayerId;
        public float Score;
        public string FactionId;
    }

    // Borrowed for the current render frame only. Consumers copy individual values, not collections.
    public sealed class PresentationFrame
    {
        readonly List<UnitView> units = new(128);
        readonly List<PointView> points = new(16);
        readonly List<IntelBlipView> intelBlips = new(64);
        readonly List<PlayerScoreView> playerScores = new(8);
        readonly List<ProductionOrderView> productionQueue = new(8);
        readonly List<UnitRuntime> sightScratch = new(64);
        readonly HashSet<int> intelRevealedUnits = new();
        readonly List<ClassicBuildSlotView> classicSlots = new();
        readonly HashSet<string> classicUnlocked = new(StringComparer.Ordinal);
        readonly List<bool> shroudExplored = new(0);
        readonly List<bool> shroudVisible = new(0);

        public IReadOnlyList<UnitView> Units => units;
        public IReadOnlyList<PointView> Points => points;
        public IReadOnlyList<IntelBlipView> IntelBlips => intelBlips;
        public IReadOnlyList<PlayerScoreView> PlayerScores => playerScores;
        public IReadOnlyList<ProductionOrderView> ProductionQueue => productionQueue;

        public int Tick, PlayerId, Resources, TacticalPoints, WinnerId, UnitCap;
        public float Time, Score, EnemyScore, WinScore, ActiveIntelExpiresAt;
        public string EndReason, LocalFactionId, ActiveIntelCardId;
        public bool IsOver, ActiveIntelIsFake, ActiveIntelVerified;
        /// <summary>红警2 经典电力（classic_ra2）：本方发电/耗电、低电、雷达是否供电。</summary>
        public int PowerOutput, PowerDrain;
        public bool ClassicPower, LowPower, RadarOnline;
        /// <summary>红警2 经典黑幕（classic_ra2）：本方已探索/当前可见格（行优先，Width×Height，原点为地图左下角）。GF-P1-09。</summary>
        /// <summary>红警2 经典建造（classic_ra2）：本方经典阵营、各页签在建槽位、已解锁定义。GF-P1-10 侧边栏。</summary>
        public bool ClassicConstruction;
        public string ClassicSide = "";
        public IReadOnlyList<ClassicBuildSlotView> ClassicSlots => classicSlots;
        public bool IsClassicUnlocked(string defId) => defId != null && classicUnlocked.Contains(defId);
        public bool TryGetClassicSlot(string defId, out ClassicBuildSlotView slot)
        {
            for (int i = 0; i < classicSlots.Count; i++)
            {
                if (string.Equals(classicSlots[i].DefId, defId, StringComparison.Ordinal)) { slot = classicSlots[i]; return true; }
            }
            slot = default;
            return false;
        }
        public bool ShroudEnabled;
        public int ShroudWidth, ShroudHeight;
        public float ShroudCellSize;
        public Vector2 ShroudOrigin;
        public IReadOnlyList<bool> ShroudExplored => shroudExplored;
        public IReadOnlyList<bool> ShroudVisible => shroudVisible;

        public bool IsExploredAt(Vector2 pos) => !ShroudEnabled || ShroudLookup(shroudExplored, pos);
        public bool IsVisibleAt(Vector2 pos) => !ShroudEnabled || ShroudLookup(shroudVisible, pos);

        bool ShroudLookup(List<bool> grid, Vector2 pos)
        {
            if (ShroudCellSize <= 0f || grid.Count != ShroudWidth * ShroudHeight) return false;
            int x = Mathf.FloorToInt((pos.x - ShroudOrigin.x) / ShroudCellSize);
            int y = Mathf.FloorToInt((pos.y - ShroudOrigin.y) / ShroudCellSize);
            if (x < 0 || y < 0 || x >= ShroudWidth || y >= ShroudHeight) return false;
            return grid[y * ShroudWidth + x];
        }

        public float GetPlayerScore(int playerId)
        {
            for (int i = 0; i < playerScores.Count; i++)
                if (playerScores[i].PlayerId == playerId) return playerScores[i].Score;
            return 0f;
        }

        public void Capture(GameWorld w, int player) => Capture(w, player, fogOfWar: true);

        public void Capture(GameWorld w, int player, bool fogOfWar)
        {
            Tick = w.Tick;
            Time = w.Time;
            PlayerId = player;
            Resources = w.Economy.Resources.TryGetValue(player, out var res) ? res : 0;
            TacticalPoints = w.Economy.TacticalPoints.TryGetValue(player, out var tp) ? tp : 0;
            Score = w.Economy.Score.TryGetValue(player, out var sc) ? sc : 0f;
            WinScore = w.BeaconWinScore;
            WinnerId = w.WinnerId;
            IsOver = w.IsOver;
            EndReason = w.EndReason;
            var pState = w.FindPlayer(player);
            UnitCap = pState?.UnitCap ?? 60;
            LocalFactionId = pState?.FactionId ?? "china";
            ClassicPower = w.Power.Enabled;
            var power = w.Power.Compute(player, w.Combat.AliveUnits);
            PowerOutput = power.Output;
            PowerDrain = power.Drain;
            LowPower = w.Power.IsLowPower(power);
            // 经典黑幕模式下：无雷达建筑或雷达断电 → 小地图离线
            RadarOnline = w.Power.IsRadarPowered(power) &&
                          (!w.Shroud.Enabled || w.Power.HasRadarBuilding(player, w.Combat.AliveUnits));
            ClassicConstruction = w.Construction.Enabled;
            classicSlots.Clear();
            classicUnlocked.Clear();
            ClassicSide = "";
            if (ClassicConstruction)
            {
                ClassicSide = w.Construction.SideOf(w, player) ?? "";
                var tabs = w.Data.Construction?.tabs;
                if (tabs != null)
                {
                    for (int i = 0; i < tabs.Length; i++)
                    {
                        var s = w.Construction.GetSlot(player, tabs[i]);
                        if (s == null) continue;
                        classicSlots.Add(new ClassicBuildSlotView
                        {
                            Tab = s.Tab, DefId = s.DefId, Progress01 = s.Progress, Ready = s.Ready, Paused = s.Paused
                        });
                    }
                }
                foreach (var kv in w.Data.Units)
                {
                    if (kv.Value.gameMode == w.GameModeId && w.IsDefAvailable(player, kv.Value))
                        classicUnlocked.Add(kv.Key);
                }
            }
            ShroudEnabled = w.Shroud.Enabled;
            ShroudWidth = w.Shroud.Width;
            ShroudHeight = w.Shroud.Height;
            ShroudCellSize = w.Shroud.CellSize;
            ShroudOrigin = w.Shroud.Origin;
            if (ShroudEnabled) w.Shroud.CopyTo(player, shroudExplored, shroudVisible);
            else { shroudExplored.Clear(); shroudVisible.Clear(); }

            units.Clear();
            points.Clear();
            intelBlips.Clear();
            playerScores.Clear();
            productionQueue.Clear();
            var queue = w.GetProductionQueue(player);
            for (int i = 0; i < queue.Count; i++)
            {
                var order = queue[i];
                productionQueue.Add(new ProductionOrderView
                {
                    OrderId = order.OrderId,
                    DefId = order.DefId,
                    PaidCost = order.PaidCost,
                    RemainingTime = order.RemainingTime,
                    TotalTime = order.TotalTime
                });
            }
            sightScratch.Clear();
            intelRevealedUnits.Clear();
            ActiveIntelCardId = null;
            ActiveIntelExpiresAt = 0f;
            ActiveIntelIsFake = false;
            ActiveIntelVerified = false;

            // 动态玩家计分（支持 1..N 人及非连续 PlayerId，消除 Score[1 - player] 硬编码越界）
            float maxEnemyScore = 0f;
            bool hasEnemy = false;
            for (int i = 0; i < w.Players.Count; i++)
            {
                var ps = w.Players[i];
                float psScore = w.Economy.Score.TryGetValue(ps.Id, out var sVal) ? sVal : 0f;
                playerScores.Add(new PlayerScoreView
                {
                    PlayerId = ps.Id,
                    Score = psScore,
                    FactionId = ps.FactionId
                });
                if (ps.Id != player && (!hasEnemy || psScore > maxEnemyScore))
                {
                    maxEnemyScore = psScore;
                    hasEnemy = true;
                }
            }
            foreach (var kv in w.Economy.Score)
            {
                bool exists = false;
                for (int i = 0; i < playerScores.Count; i++)
                {
                    if (playerScores[i].PlayerId == kv.Key) { exists = true; break; }
                }
                if (!exists)
                {
                    playerScores.Add(new PlayerScoreView { PlayerId = kv.Key, Score = kv.Value, FactionId = "" });
                    if (kv.Key != player && (!hasEnemy || kv.Value > maxEnemyScore))
                    {
                        maxEnemyScore = kv.Value;
                        hasEnemy = true;
                    }
                }
            }
            EnemyScore = hasEnemy ? maxEnemyScore : 0f;

            // 严格私有情报视图裁剪：只下发归属当前 player 的最新未过期且签名校验通过的情报包；
            // 同时收集真实有效情报探测到的敌方单位 ID 供战争迷雾裁剪使用。
            var issued = w.Intel.Issued;
            bool capturedLatestIntel = false;
            for (int i = issued.Count - 1; i >= 0; i--)
            {
                var pkg = issued[i];
                if (pkg.OwnerId != player || pkg.ExpiresAt <= w.Time) continue;
                bool verified = IntelSystem.VerifySignature(pkg);

                if (!capturedLatestIntel)
                {
                    capturedLatestIntel = true;
                    ActiveIntelCardId = pkg.CardId;
                    ActiveIntelExpiresAt = pkg.ExpiresAt;
                    ActiveIntelIsFake = pkg.IsFake;
                    ActiveIntelVerified = verified;
                    if (verified)
                    {
                        for (int j = 0; j < pkg.Contacts.Count; j++)
                        {
                            var c = pkg.Contacts[j];
                            intelBlips.Add(new IntelBlipView { UnitId = c.UnitId, Position = c.ReportedPosition, DefId = c.ReportedDefId });
                        }
                    }
                }

                if (verified && !pkg.IsFake)
                {
                    for (int j = 0; j < pkg.Contacts.Count; j++)
                    {
                        var c = pkg.Contacts[j];
                        if (c.IsReal) intelRevealedUnits.Add(c.UnitId);
                    }
                }
            }

            if (fogOfWar && player >= 0)
            {
                for (int i = 0; i < w.Combat.Units.Count; i++)
                {
                    var ally = w.Combat.Units[i];
                    if (!ally.IsDead && ally.OwnerId == player)
                        sightScratch.Add(ally);
                }
            }

            for (int i = 0; i < w.Combat.Units.Count; i++)
            {
                var u = w.Combat.Units[i];
                if (u.IsDead) continue;
                if (fogOfWar && player >= 0 && u.OwnerId != player && u.OwnerId >= 0)
                {
                    if (!IsEnemyVisible(u)) continue;
                }

                float facing = ComputeFacingAngle(u, w);
                float turret = ComputeTurretAngle(u, w, facing);
                units.Add(new UnitView
                {
                    Id = u.Id,
                    OwnerId = u.OwnerId,
                    TargetUnitId = u.TargetUnitId,
                    DefId = u.DefId,
                    Position = u.Position,
                    Velocity = u.Velocity,
                    Hp = u.Hp,
                    MaxHp = u.MaxHp,
                    IsBuilding = u.IsBuilding,
                    State = u.State,
                    FacingAngle = facing,
                    TurretAngle = turret
                });
            }

            for (int i = 0; i < w.Economy.Points.Count; i++)
            {
                var p = w.Economy.Points[i];
                points.Add(new PointView
                {
                    Id = p.Id,
                    OwnerId = p.OwnerId,
                    Kind = p.Kind,
                    Position = p.Position,
                    ContestedBy = p.ContestedBy,
                    CaptureProgress = p.CaptureProgress
                });
            }
        }

        bool IsEnemyVisible(UnitRuntime enemy)
        {
            if (intelRevealedUnits.Contains(enemy.Id)) return true;
            for (int i = 0; i < sightScratch.Count; i++)
            {
                var ally = sightScratch[i];
                float view = ally.Def != null ? ally.Def.view : 0f;
                if (view <= 0f) continue;
                if ((enemy.Position - ally.Position).sqrMagnitude <= view * view)
                    return true;
            }
            return false;
        }

        static float ComputeFacingAngle(UnitRuntime u, GameWorld w)
        {
            if (!u.IsBuilding)
            {
                if (u.Velocity.sqrMagnitude > 0.0001f)
                    return AngleDeg(u.Velocity);
                if (u.HasMoveOrder && (u.MoveTarget - u.Position).sqrMagnitude > 0.0001f)
                    return AngleDeg(u.MoveTarget - u.Position);
                if (u.HasAttackMoveOrder && (u.AttackMoveTarget - u.Position).sqrMagnitude > 0.0001f)
                    return AngleDeg(u.AttackMoveTarget - u.Position);
                if (u.TargetUnitId >= 0)
                {
                    var t = w.Combat.FindById(u.TargetUnitId);
                    if (t != null && !t.IsDead && (t.Position - u.Position).sqrMagnitude > 0.0001f)
                        return AngleDeg(t.Position - u.Position);
                }
            }
            return u.OwnerId == 0 ? 0f : 180f;
        }

        static float ComputeTurretAngle(UnitRuntime u, GameWorld w, float fallbackFacing)
        {
            if (u.TargetUnitId >= 0)
            {
                var t = w.Combat.FindById(u.TargetUnitId);
                if (t != null && !t.IsDead && (t.Position - u.Position).sqrMagnitude > 0.0001f)
                    return AngleDeg(t.Position - u.Position);
            }
            return fallbackFacing;
        }

        static float AngleDeg(Vector2 dir) =>
            Mathf.Repeat(Mathf.Atan2(dir.x, dir.y) * Mathf.Rad2Deg, 360f);
    }

    public sealed class FrameExchange
    {
        readonly object gate = new();
        PresentationFrame write = new(), ready = new(), display = new();
        bool fresh;
        public void Publish(GameWorld world, int player)
        {
            write.Capture(world, player);
            lock (gate) { (ready, write) = (write, ready); fresh = true; }
        }
        public PresentationFrame Read()
        {
            lock (gate) { if (fresh) { (display, ready) = (ready, display); fresh = false; } return display; }
        }
    }

    /// <summary>
    /// 表现层与 UI 静态兼容门面：可变状态已下沉至独立实例 <see cref="State"/>（<see cref="HudUiState"/>），
    /// 此处保留兼容性转发属性以保证现有引导/脚本零破坏。
    /// </summary>
    public static class BattleView
    {
        public static HudUiState State { get; } = new();

        public static PresentationFrame Frame { get => State.Frame; set => State.Frame = value; }
        public static Action<PlayerCommand> Submit { get => State.Submit; set => State.Submit = value; }
        public static Func<Vector2, bool> OverHud { get => State.OverHud; set => State.OverHud = value; }
        public static int SelectedId { get => State.SelectedId; set => State.SelectedId = value; }
        public static List<int> SelectedIds => State.SelectedIds;
        public static string PendingCardId { get => State.PendingCardId; set => State.PendingCardId = value; }
        public static string PendingBuildId { get => State.PendingBuildId; set => State.PendingBuildId = value; }
        public static bool PendingAttackMove { get => State.PendingAttackMove; set => State.PendingAttackMove = value; }
        public static bool PendingRepair { get => State.PendingRepair; set => State.PendingRepair = value; }
        public static bool PendingSell { get => State.PendingSell; set => State.PendingSell = value; }

        public static bool CanControlMatch { get => State.CanControlMatch; set => State.CanControlMatch = value; }
        public static bool IsPaused { get => State.IsPaused; set => State.IsPaused = value; }
        public static float SimSpeed { get => State.SimSpeed; set => State.SimSpeed = value; }
        public static bool AiAssist { get => State.AiAssist; set => State.AiAssist = value; }
        public static bool SoundEnabled { get => State.SoundEnabled; set => State.SoundEnabled = value; }
        public static bool ShowLobby { get => State.ShowLobby; set => State.ShowLobby = value; }
        public static string LobbySessionName { get => State.LobbySessionName; set => State.LobbySessionName = value; }
        public static string LobbyFactionId { get => State.LobbyFactionId; set => State.LobbyFactionId = value; }
        public static bool LobbyHuman10Hz { get => State.LobbyHuman10Hz; set => State.LobbyHuman10Hz = value; }
        public static string LobbyStatusText { get => State.LobbyStatusText; set => State.LobbyStatusText = value; }
        public static string ActiveMapId { get => State.ActiveMapId; set => State.ActiveMapId = value; }
        public static string ActiveWeatherId { get => State.ActiveWeatherId; set => State.ActiveWeatherId = value; }

        public static Action TogglePause { get => State.TogglePause; set => State.TogglePause = value; }
        public static Action<float> SetSpeed { get => State.SetSpeed; set => State.SetSpeed = value; }
        public static Action ToggleAiAssist { get => State.ToggleAiAssist; set => State.ToggleAiAssist = value; }
        public static Action ToggleSound { get => State.ToggleSound; set => State.ToggleSound = value; }
        public static Action RestartMatch { get => State.RestartMatch; set => State.RestartMatch = value; }
        public static Action NotifyHumanInput { get => State.NotifyHumanInput; set => State.NotifyHumanInput = value; }
        public static Action<int, string, string, bool> ApplyLobbyConfig { get => State.ApplyLobbyConfig; set => State.ApplyLobbyConfig = value; }

        public static List<string> Notices => State.Notices;

        public static bool CanPlaceBuilding(PresentationFrame frame, Vector2 pos) =>
            PlacementRules.CanBuildAt(frame, pos);

        public static void PushNotice(string msg) => State.PushNotice(msg);

        public static void Reset() => State.Reset();
    }
}
