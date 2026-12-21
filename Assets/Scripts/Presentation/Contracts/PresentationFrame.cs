using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Economy;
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
    // Borrowed for the current render frame only. Consumers copy individual values, not collections.
    public sealed class PresentationFrame
    {
        readonly List<UnitView> units = new(128);
        readonly List<PointView> points = new(16);
        readonly List<IntelBlipView> intelBlips = new(64);
        public IReadOnlyList<UnitView> Units => units;
        public IReadOnlyList<PointView> Points => points;
        public IReadOnlyList<IntelBlipView> IntelBlips => intelBlips;
        public int Tick, PlayerId, Resources, TacticalPoints, WinnerId, UnitCap;
        public float Time, Score, EnemyScore, WinScore, ActiveIntelExpiresAt;
        public string EndReason, LocalFactionId, ActiveIntelCardId;
        public bool IsOver, ActiveIntelIsFake, ActiveIntelVerified;
        public void Capture(GameWorld w, int player)
        {
            Tick = w.Tick; Time = w.Time; PlayerId = player; Resources = w.Economy.Resources[player];
            TacticalPoints = w.Economy.TacticalPoints[player]; Score = w.Economy.Score[player];
            EnemyScore = w.Economy.Score[1 - player]; WinScore = w.BeaconWinScore;
            WinnerId = w.WinnerId; IsOver = w.IsOver; EndReason = w.EndReason;
            var pState = w.FindPlayer(player);
            UnitCap = pState?.UnitCap ?? 60;
            LocalFactionId = pState?.FactionId ?? "china";
            units.Clear(); points.Clear(); intelBlips.Clear();
            ActiveIntelCardId = null; ActiveIntelExpiresAt = 0f; ActiveIntelIsFake = false; ActiveIntelVerified = false;
            foreach (var u in w.Combat.Units)
                if (!u.IsDead) units.Add(new UnitView
                {
                    Id = u.Id, OwnerId = u.OwnerId, TargetUnitId = u.TargetUnitId,
                    DefId = u.DefId, Position = u.Position, Velocity = u.Velocity,
                    Hp = u.Hp, MaxHp = u.MaxHp, IsBuilding = u.IsBuilding, State = u.State
                });
            foreach (var p in w.Economy.Points)
                points.Add(new PointView
                {
                    Id = p.Id, OwnerId = p.OwnerId, Kind = p.Kind, Position = p.Position,
                    ContestedBy = p.ContestedBy, CaptureProgress = p.CaptureProgress
                });

            // 严格私有视图裁剪：只下发归属当前 player 的最新未过期且签名校验通过的情报包
            var issued = w.Intel.Issued;
            for (int i = issued.Count - 1; i >= 0; i--)
            {
                var pkg = issued[i];
                if (pkg.OwnerId != player || pkg.ExpiresAt <= w.Time) continue;
                bool verified = Intel.IntelSystem.VerifySignature(pkg);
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
                break;
            }
        }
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
    // Main thread only; assigned by the active bootstrap. No world references.
    public static class BattleView
    {
        public static PresentationFrame Frame;
        public static System.Action<PlayerCommand> Submit;
        public static System.Func<Vector2, bool> OverHud; // bottom-left screen coordinates
        public static int SelectedId = -1;
        public static readonly List<int> SelectedIds = new();
        public static string PendingCardId;
        public static string PendingBuildId;
        /// <summary>攻击移动待命标志（A 键武装）：置位后下一次左键落点提交 AttackMove 指令。</summary>
        public static bool PendingAttackMove;

        public static bool CanControlMatch;
        public static bool IsPaused;
        public static float SimSpeed = 1f;
        public static bool AiAssist = true;
        public static bool SoundEnabled;
        public static bool ShowLobby;
        public static string LobbySessionName = "GlobalFireMatch";
        public static string LobbyFactionId = "china";
        public static bool LobbyHuman10Hz = true;
        public static string LobbyStatusText = "";
        public static string ActiveMapId = "mediterranean_sun";
        public static string ActiveWeatherId = "sunny_coast";
        public static System.Action TogglePause;
        public static System.Action<float> SetSpeed;
        public static System.Action ToggleAiAssist;
        public static System.Action ToggleSound;
        public static System.Action RestartMatch;
        public static System.Action NotifyHumanInput;
        public static System.Action<int, string, string, bool> ApplyLobbyConfig;

        public static readonly List<string> Notices = new();
        const int MaxNotices = 5;

        public static bool CanPlaceBuilding(PresentationFrame frame, Vector2 pos)
        {
            if (frame == null || !MapBuilder.IsBuildSpotClear(pos)) return false;
            for (int i = 0; i < frame.Points.Count; i++)
                if ((frame.Points[i].Position - pos).sqrMagnitude < 24f * 24f) return false;
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                if (!u.IsBuilding || u.Hp <= 0f) continue;
                if ((u.Position - pos).sqrMagnitude < 28f * 28f) return false;
            }
            return true;
        }

        public static void PushNotice(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return;
            Notices.Add(msg);
            while (Notices.Count > MaxNotices) Notices.RemoveAt(0);
        }

        public static void Reset()
        {
            Frame = null;
            Submit = null;
            OverHud = null;
            SelectedId = -1;
            SelectedIds.Clear();
            PendingCardId = null;
            PendingBuildId = null;
            PendingAttackMove = false;
            CanControlMatch = false;
            IsPaused = false;
            SimSpeed = 1f;
            AiAssist = true;
            SoundEnabled = false;
            ShowLobby = false;
            LobbyStatusText = "";
            ActiveMapId = "mediterranean_sun";
            ActiveWeatherId = "sunny_coast";
            TogglePause = null;
            SetSpeed = null;
            ToggleAiAssist = null;
            ToggleSound = null;
            RestartMatch = null;
            NotifyHumanInput = null;
            ApplyLobbyConfig = null;
            Notices.Clear();
        }
    }
}
