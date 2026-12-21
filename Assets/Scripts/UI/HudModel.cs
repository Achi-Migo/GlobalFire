using System;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;

namespace GlobalFire.UI
{
    /// <summary>
    /// HUD 数据模型：订阅事件总线，把玩法状态聚合成界面可读的快照。
    ///
    /// 刻意做成纯数据 + 纯订阅：不持有 UnityEngine.UI 引用，
    /// 这样能在 EditMode 测试里直接验证，不需要 Canvas。
    /// </summary>
    public class HudModel
    {
        public int PlayerId;

        // 资源
        public int Resources;
        public int TacticalPoints;
        public int Score;

        // 对局
        public int Tick;
        public float MatchTime;
        public bool IsOver;
        public int WinnerId = -1;
        public string EndReason = "";

        // 战场
        public int AliveUnits;
        public int EnemyAlive;
        public int BeaconsOwned;
        public int BeaconsTotal;

        // 近期事件（供滚动日志）
        public readonly System.Collections.Generic.List<string> Feed = new();
        const int FeedCapacity = 6;

        /// <summary>事件计数，用于界面判断是否需要重绘</summary>
        public int Revision { get; private set; }

        public void Bind()
        {
            EventBus.Subscribe<ResourceChanged>(OnResource);
            EventBus.Subscribe<UnitSpawned>(OnSpawned);
            EventBus.Subscribe<UnitDied>(OnDied);
            EventBus.Subscribe<StructureCaptured>(OnCaptured);
            EventBus.Subscribe<CardActivated>(OnCard);
            EventBus.Subscribe<GameEnded>(OnEnded);
            EventBus.Subscribe<TickAdvanced>(OnTick);
        }

        public void Unbind()
        {
            EventBus.Unsubscribe<ResourceChanged>(OnResource);
            EventBus.Unsubscribe<UnitSpawned>(OnSpawned);
            EventBus.Unsubscribe<UnitDied>(OnDied);
            EventBus.Unsubscribe<StructureCaptured>(OnCaptured);
            EventBus.Unsubscribe<CardActivated>(OnCard);
            EventBus.Unsubscribe<GameEnded>(OnEnded);
            EventBus.Unsubscribe<TickAdvanced>(OnTick);
        }

        void OnResource(ResourceChanged e)
        {
            if (e.OwnerId != PlayerId) return;
            Resources = e.Amount;
            TacticalPoints = e.TacticalPoints;
            Revision++;
        }

        void OnSpawned(UnitSpawned e)
        {
            if (e.OwnerId == PlayerId) AliveUnits++;
            else EnemyAlive++;
            Push(Loc.Get("feed.spawned", e.DefId));
        }

        void OnDied(UnitDied e)
        {
            if (e.OwnerId == PlayerId) AliveUnits = Mathf.Max(0, AliveUnits - 1);
            else EnemyAlive = Mathf.Max(0, EnemyAlive - 1);
            Push(Loc.Get("feed.died", e.DefId));
        }

        void OnCaptured(StructureCaptured e)
        {
            var who = e.OwnerId == PlayerId ? Loc.Get("feed.side.ally") : Loc.Get("feed.side.enemy");
            Push(Loc.Get("feed.captured", who, e.Kind));
            Revision++;
        }

        void OnCard(CardActivated e)
        {
            if (e.OwnerId == PlayerId)
                Push(e.Backfired ? Loc.Get("feed.card_backfire", e.CardId) : Loc.Get("feed.card_cast", e.CardId));
        }

        void OnEnded(GameEnded e)
        {
            IsOver = true;
            WinnerId = e.WinnerId;
            EndReason = e.Reason;
            Push(Loc.Get("feed.game_ended", e.WinnerId, e.Reason));
        }

        void OnTick(TickAdvanced e)
        {
            Tick = e.Tick;
        }

        void Push(string msg)
        {
            Feed.Add(msg);
            while (Feed.Count > FeedCapacity) Feed.RemoveAt(0);
            Revision++;
        }

        public void Apply(Presentation.PresentationFrame f)
        {
            PlayerId=f.PlayerId; Resources=f.Resources; TacticalPoints=f.TacticalPoints;
            Score=Mathf.RoundToInt(f.Score); Tick=f.Tick; MatchTime=f.Time;
            IsOver=f.IsOver; WinnerId=f.WinnerId; EndReason=f.EndReason ?? "";
            AliveUnits=EnemyAlive=BeaconsOwned=BeaconsTotal=0;
            for (int i=0;i<f.Units.Count;i++) {
                var u=f.Units[i]; if (u.IsBuilding) continue;
                if (u.OwnerId==PlayerId) AliveUnits++; else EnemyAlive++;
            }
            for (int i=0;i<f.Points.Count;i++) {
                var p=f.Points[i]; if(p.Kind!=StructureKind.Beacon) continue;
                BeaconsTotal++; if(p.OwnerId==PlayerId) BeaconsOwned++;
            }
        }

        // Synchronous test/offline API; the live HUD consumes presentation frames only.
        public void SyncFrom(GameWorld world)
        {
            if (world == null) return;

            Resources = world.Economy.Resources[PlayerId];
            TacticalPoints = world.Economy.TacticalPoints[PlayerId];
            Score = Mathf.RoundToInt(world.Economy.Score[PlayerId]);
            Tick = world.Tick;
            MatchTime = world.Time;
            IsOver = world.IsOver;
            WinnerId = world.WinnerId;
            EndReason = world.EndReason ?? "";

            AliveUnits = world.Combat.CountAlive(PlayerId);
            EnemyAlive = world.Combat.CountAlive(PlayerId == 0 ? 1 : 0);

            BeaconsOwned = 0;
            BeaconsTotal = 0;
            foreach (var p in world.Economy.Points)
            {
                if (p.Kind != StructureKind.Beacon) continue;
                BeaconsTotal++;
                if (p.OwnerId == PlayerId) BeaconsOwned++;
            }
        }

        public string TimeText => $"{Mathf.FloorToInt(MatchTime / 60f):00}:{Mathf.FloorToInt(MatchTime % 60f):00}";
    }
}
