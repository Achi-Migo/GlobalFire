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
    // Borrowed for the current render frame only. Consumers copy individual values, not collections.
    public sealed class PresentationFrame
    {
        readonly List<UnitView> units = new(128);
        readonly List<PointView> points = new(16);
        public IReadOnlyList<UnitView> Units => units;
        public IReadOnlyList<PointView> Points => points;
        public int Tick, PlayerId, Resources, TacticalPoints, WinnerId, UnitCap;
        public float Time, Score, EnemyScore, WinScore;
        public string EndReason;
        public bool IsOver;
        public void Capture(GameWorld w, int player)
        {
            Tick = w.Tick; Time = w.Time; PlayerId = player; Resources = w.Economy.Resources[player];
            TacticalPoints = w.Economy.TacticalPoints[player]; Score = w.Economy.Score[player];
            EnemyScore = w.Economy.Score[1 - player]; WinScore = w.BeaconWinScore;
            WinnerId = w.WinnerId; IsOver = w.IsOver; EndReason = w.EndReason;
            UnitCap = w.FindPlayer(player)?.UnitCap ?? 60;
            units.Clear(); points.Clear();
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

        public static bool CanControlMatch;
        public static bool IsPaused;
        public static float SimSpeed = 1f;
        public static bool AiAssist = true;
        public static bool SoundEnabled;
        public static System.Action TogglePause;
        public static System.Action<float> SetSpeed;
        public static System.Action ToggleAiAssist;
        public static System.Action ToggleSound;
        public static System.Action RestartMatch;
        public static System.Action NotifyHumanInput;

        public static readonly List<string> Notices = new();
        const int MaxNotices = 5;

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
            CanControlMatch = false;
            IsPaused = false;
            SimSpeed = 1f;
            AiAssist = true;
            SoundEnabled = false;
            TogglePause = null;
            SetSpeed = null;
            ToggleAiAssist = null;
            ToggleSound = null;
            RestartMatch = null;
            NotifyHumanInput = null;
            Notices.Clear();
        }
    }
}
