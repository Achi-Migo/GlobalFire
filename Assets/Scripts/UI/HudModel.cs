using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Presentation;

namespace GlobalFire.UI
{
    /// <summary>
    /// HUD 数据模型：通过 EventBus 主线程延迟消费队列更新 UI 状态，
    /// 确保逻辑线程零跨线程修改 UI 集合，且不持有 GameWorld 或 UnityEngine.UI 引用。
    /// </summary>
    public class HudModel
    {
        public int PlayerId;

        // 资源
        public int Resources;
        public int TacticalPoints;
        public int Score;
        public int EnemyScore;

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

        // 近期事件（供滚动日志，仅允许在主线程读写）
        public readonly List<string> Feed = new();
        const int FeedCapacity = 6;

        /// <summary>事件计数，用于界面判断是否需要重绘</summary>
        public int Revision { get; private set; }

        bool _bound;
        Action<ResourceChanged> _onResource;
        Action<UnitSpawned> _onSpawned;
        Action<UnitDied> _onDied;
        Action<StructureCaptured> _onCaptured;
        Action<CardActivated> _onCard;
        Action<GameEnded> _onEnded;
        Action<TickAdvanced> _onTick;

        public void Bind()
        {
            if (_bound) return;
            _bound = true;

            _onResource ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnResource(e); });
            _onSpawned ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnSpawned(e); });
            _onDied ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnDied(e); });
            _onCaptured ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnCaptured(e); });
            _onCard ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnCard(e); });
            _onEnded ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnEnded(e); });
            _onTick ??= e => EventBus.EnqueueMainThread(() => { if (_bound) OnTick(e); });

            EventBus.Subscribe(_onResource);
            EventBus.Subscribe(_onSpawned);
            EventBus.Subscribe(_onDied);
            EventBus.Subscribe(_onCaptured);
            EventBus.Subscribe(_onCard);
            EventBus.Subscribe(_onEnded);
            EventBus.Subscribe(_onTick);
        }

        public void Unbind()
        {
            if (!_bound) return;
            _bound = false;

            EventBus.Unsubscribe(_onResource);
            EventBus.Unsubscribe(_onSpawned);
            EventBus.Unsubscribe(_onDied);
            EventBus.Unsubscribe(_onCaptured);
            EventBus.Unsubscribe(_onCard);
            EventBus.Unsubscribe(_onEnded);
            EventBus.Unsubscribe(_onTick);
        }

        /// <summary>在主线程排空 EventBus 延迟队列并刷新模型。</summary>
        public int DrainEvents(int maxActions = int.MaxValue) => EventBus.DrainMainThread(maxActions);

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

        public void Apply(PresentationFrame f)
        {
            if (f == null) return;
            PlayerId = f.PlayerId;
            Resources = f.Resources;
            TacticalPoints = f.TacticalPoints;
            Score = Mathf.RoundToInt(f.Score);
            EnemyScore = Mathf.RoundToInt(f.EnemyScore);
            Tick = f.Tick;
            MatchTime = f.Time;
            IsOver = f.IsOver;
            WinnerId = f.WinnerId;
            EndReason = f.EndReason ?? "";
            AliveUnits = EnemyAlive = BeaconsOwned = BeaconsTotal = 0;
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                if (u.IsBuilding) continue;
                if (u.OwnerId == PlayerId) AliveUnits++;
                else EnemyAlive++;
            }
            for (int i = 0; i < f.Points.Count; i++)
            {
                var p = f.Points[i];
                if (p.Kind != StructureKind.Beacon) continue;
                BeaconsTotal++;
                if (p.OwnerId == PlayerId) BeaconsOwned++;
            }
        }

        public string TimeText => $"{Mathf.FloorToInt(MatchTime / 60f):00}:{Mathf.FloorToInt(MatchTime % 60f):00}";
    }
}
