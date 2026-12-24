using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Presentation;

namespace GlobalFire.UI
{
    public sealed class HudBuildQueueItem
    {
        public int OrderId;
        public string DefId;
        public int PaidCredits;
        public float TotalTime;
        public float RemainingTime;
        public bool Dispatched;

        public float Progress01 => TotalTime > 0.001f
            ? Mathf.Clamp01(1f - RemainingTime / TotalTime)
            : 1f;
    }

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
        public int UnitCap;
        /// <summary>红警2 经典电力（来自 PresentationFrame，仅 classic_ra2 生效）。</summary>
        public int PowerOutput;
        public int PowerDrain;
        public bool ClassicPower;
        public bool LowPower;
        public bool RadarOnline = true;
        public float WinScore = 1000f;
        public string LocalFactionId = "china";
        public string ActiveIntelCardId = "";
        public float ActiveIntelExpiresAt;
        public bool ActiveIntelIsFake;

        // 生产队列状态（用于 BuildGridCanvas 的 buildTime 进度与点击取消退款）
        readonly List<HudBuildQueueItem> _buildQueue = new();
        int _nextOrderId = 1;
        public IReadOnlyList<HudBuildQueueItem> BuildQueue => _buildQueue;
        public int ReservedCredits { get; private set; }
        public int RefundedCredits { get; private set; }

        // 近期事件（供滚动日志，仅允许在主线程读写）
        public readonly List<string> Feed = new();
        const int FeedCapacity = 6;

        /// <summary>事件/状态脏版本计数，用于界面先比后写，避免每帧无条件 Rebuild</summary>
        public int Revision { get; private set; }

        bool _bound;
        Action<ResourceChanged> _onResource;
        Action<UnitSpawned> _onSpawned;
        Action<UnitDied> _onDied;
        Action<StructureCaptured> _onCaptured;
        Action<CardActivated> _onCard;
        Action<GameEnded> _onEnded;
        Action<TickAdvanced> _onTick;

        // --------------------- 红警2 经典四页签侧边栏（GF-P1-10） ---------------------

        /// <summary>经典侧边栏页签：建筑 / 防御 / 步兵 / 载具（与 QWER 页签热键索引一致）。</summary>
        public enum ClassicTab { Building = 0, Defense = 1, Infantry = 2, Vehicle = 3 }

        /// <summary>经典槽位状态：前置锁定 / 可建造 / 建造中 / 暂停 / 就绪（READY，待放置）。</summary>
        public enum ClassicSlotStatus { Locked, Available, Building, Paused, Ready }

        public static readonly string[] ClassicTabLocKeys =
            { "hud.tab.classic_building", "hud.tab.classic_defense", "hud.tab.classic_infantry", "hud.tab.classic_vehicle" };

        /// <summary>经典定义归属页签；非 classic_ra2 定义、侧栏隐藏建筑（如建造厂）返回 -1。</summary>
        public static int ClassifyClassic(DataManager data, string defId)
        {
            if (data == null || string.IsNullOrEmpty(defId) || !data.Units.TryGetValue(defId, out var def)) return -1;
            if (def.gameMode != GameModeIds.ClassicRa2) return -1;
            if (data.Buildings.TryGetValue(defId, out var b))
            {
                if (b.hiddenFromSidebar) return -1;
                return b.tab == "defense" ? (int)ClassicTab.Defense : (int)ClassicTab.Building;
            }
            return def.IsInfantry ? (int)ClassicTab.Infantry : (int)ClassicTab.Vehicle;
        }

        static string SideOfDef(DataManager data, UnitDef def) =>
            data.Buildings.TryGetValue(def.id, out var b) && !string.IsNullOrEmpty(b.side) ? b.side : def.faction;

        /// <summary>
        /// 某页签下本方阵营可见的经典条目：按造价、id 稳定排序（确定性），frame 给出时已解锁条目排在锁定条目之前。
        /// side 为空时不过滤阵营。
        /// </summary>
        public static void ClassicTabItems(DataManager data, string side, int tab, List<string> output, PresentationFrame frame = null)
        {
            output.Clear();
            if (data == null) return;
            foreach (var kv in data.Units)
            {
                if (ClassifyClassic(data, kv.Key) != tab) continue;
                string s = SideOfDef(data, kv.Value);
                bool sided = s == "allies" || s == "soviets";
                if (!string.IsNullOrEmpty(side) && sided && s != side) continue;
                output.Add(kv.Key);
            }
            output.Sort((a, b) =>
            {
                if (frame != null)
                {
                    bool ua = frame.IsClassicUnlocked(a), ub = frame.IsClassicUnlocked(b);
                    if (ua != ub) return ua ? -1 : 1;
                }
                int c = data.Units[a].cost.CompareTo(data.Units[b].cost);
                return c != 0 ? c : string.CompareOrdinal(a, b);
            });
        }

        /// <summary>经典槽位状态与进度（建筑取自帧内建造槽；单位进度沿用生产队列）。</summary>
        public static ClassicSlotStatus ClassicSlotState(PresentationFrame frame, string defId, out float progress01)
        {
            progress01 = 0f;
            if (frame == null || string.IsNullOrEmpty(defId)) return ClassicSlotStatus.Locked;
            if (frame.TryGetClassicSlot(defId, out var slot))
            {
                progress01 = slot.Progress01;
                if (slot.Ready) return ClassicSlotStatus.Ready;
                return slot.Paused ? ClassicSlotStatus.Paused : ClassicSlotStatus.Building;
            }
            return frame.IsClassicUnlocked(defId) ? ClassicSlotStatus.Available : ClassicSlotStatus.Locked;
        }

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
            if (Resources != e.Amount || TacticalPoints != e.TacticalPoints)
            {
                Resources = e.Amount;
                TacticalPoints = e.TacticalPoints;
                Revision++;
            }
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
            if (Tick != e.Tick)
            {
                Tick = e.Tick;
                Revision++;
            }
        }

        void Push(string msg)
        {
            Feed.Add(msg);
            while (Feed.Count > FeedCapacity) Feed.RemoveAt(0);
            Revision++;
        }

        public void TouchRevision() => Revision++;

        public HudBuildQueueItem EnqueueBuildOrder(string defId, int paidCredits, float buildTime, bool alreadyDispatched)
        {
            if (string.IsNullOrEmpty(defId)) return null;
            float duration = Mathf.Max(0.1f, buildTime);
            int cleanPaid = Mathf.Max(0, paidCredits);
            var item = new HudBuildQueueItem
            {
                OrderId = _nextOrderId++,
                DefId = defId,
                PaidCredits = cleanPaid,
                TotalTime = duration,
                RemainingTime = duration,
                Dispatched = alreadyDispatched
            };
            _buildQueue.Add(item);
            if (!alreadyDispatched)
                ReservedCredits += cleanPaid;
            Revision++;
            return item;
        }

        public void StepBuildQueue(float deltaTime, Action<HudBuildQueueItem> onDispatchReady = null)
        {
            if (deltaTime <= 0f || _buildQueue.Count == 0) return;
            bool changed = false;

            var head = _buildQueue[0];
            float prevRem = head.RemainingTime;
            head.RemainingTime = Mathf.Max(0f, head.RemainingTime - deltaTime);
            if (Mathf.Abs(head.RemainingTime - prevRem) > 0.0001f)
                changed = true;

            if (head.RemainingTime <= 0.001f)
            {
                _buildQueue.RemoveAt(0);
                if (!head.Dispatched)
                {
                    ReservedCredits = Mathf.Max(0, ReservedCredits - head.PaidCredits);
                    onDispatchReady?.Invoke(head);
                }
                changed = true;
            }

            if (changed) Revision++;
        }

        public bool CancelBuildOrder(int orderId, out int refundedCredits)
        {
            refundedCredits = 0;
            for (int i = _buildQueue.Count - 1; i >= 0; i--)
            {
                var item = _buildQueue[i];
                if (item.OrderId != orderId) continue;
                _buildQueue.RemoveAt(i);
                if (!item.Dispatched)
                    ReservedCredits = Mathf.Max(0, ReservedCredits - item.PaidCredits);
                refundedCredits = item.PaidCredits;
                RefundedCredits += refundedCredits;
                Revision++;
                return true;
            }
            return false;
        }

        public bool CancelLastForDef(string defId, out int refundedCredits)
        {
            refundedCredits = 0;
            if (string.IsNullOrEmpty(defId)) return false;
            for (int i = _buildQueue.Count - 1; i >= 0; i--)
            {
                var item = _buildQueue[i];
                if (!string.Equals(item.DefId, defId, StringComparison.Ordinal)) continue;
                if (item.Dispatched && HasQueuedFollowup(defId, i)) continue;
                return CancelBuildOrder(item.OrderId, out refundedCredits);
            }
            return false;
        }

        bool HasQueuedFollowup(string defId, int skipIndex)
        {
            for (int i = 0; i < _buildQueue.Count; i++)
            {
                if (i != skipIndex && string.Equals(_buildQueue[i].DefId, defId, StringComparison.Ordinal) && !_buildQueue[i].Dispatched)
                    return true;
            }
            return false;
        }

        public int GetQueueCount(string defId)
        {
            int count = 0;
            for (int i = 0; i < _buildQueue.Count; i++)
            {
                if (string.Equals(_buildQueue[i].DefId, defId, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }

        public float GetHeadProgress01(string defId)
        {
            for (int i = 0; i < _buildQueue.Count; i++)
            {
                if (string.Equals(_buildQueue[i].DefId, defId, StringComparison.Ordinal))
                    return _buildQueue[i].Progress01;
            }
            return 0f;
        }

        public void ClearBuildQueue()
        {
            if (_buildQueue.Count == 0 && ReservedCredits == 0) return;
            _buildQueue.Clear();
            ReservedCredits = 0;
            Revision++;
        }

        public int EffectiveDisplayCredits => Mathf.Max(0, Resources);

        public float PowerRatio => ClassicPower
            ? (PowerDrain <= 0 ? 1f : Mathf.Clamp01((float)PowerOutput / PowerDrain))
            : UnitCap > 0
            ? Mathf.Clamp01(1f - (float)AliveUnits / Mathf.Max(1, UnitCap) * 0.55f)
            : 0.88f;

        public int PowerLitSegments(int totalSegments = 20) =>
            Mathf.Clamp(Mathf.RoundToInt(PowerRatio * totalSegments), 0, totalSegments);

        public void Apply(PresentationFrame f)
        {
            if (f == null) return;

            int newScore = Mathf.RoundToInt(f.Score);
            int newEnemyScore = Mathf.RoundToInt(f.EnemyScore);
            string newReason = f.EndReason ?? "";
            string newFaction = f.LocalFactionId ?? "china";
            string newIntelCard = f.ActiveIntelCardId ?? "";

            int alive = 0, enemy = 0, beaconsOwned = 0, beaconsTotal = 0;
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                if (u.IsBuilding) continue;
                if (u.OwnerId == f.PlayerId) alive++;
                else enemy++;
            }
            for (int i = 0; i < f.Points.Count; i++)
            {
                var p = f.Points[i];
                if (p.Kind != StructureKind.Beacon) continue;
                beaconsTotal++;
                if (p.OwnerId == f.PlayerId) beaconsOwned++;
            }

            bool dirty = PlayerId != f.PlayerId
                      || Resources != f.Resources
                      || TacticalPoints != f.TacticalPoints
                      || Score != newScore
                      || EnemyScore != newEnemyScore
                      || Tick != f.Tick
                      || Mathf.Abs(MatchTime - f.Time) > 0.05f
                      || IsOver != f.IsOver
                      || WinnerId != f.WinnerId
                      || !string.Equals(EndReason, newReason, StringComparison.Ordinal)
                      || AliveUnits != alive
                      || EnemyAlive != enemy
                      || BeaconsOwned != beaconsOwned
                      || BeaconsTotal != beaconsTotal
                      || UnitCap != f.UnitCap
                      || ClassicPower != f.ClassicPower
                      || PowerOutput != f.PowerOutput
                      || PowerDrain != f.PowerDrain
                      || LowPower != f.LowPower
                      || RadarOnline != f.RadarOnline
                      || Mathf.Abs(WinScore - f.WinScore) > 0.01f
                      || !string.Equals(LocalFactionId, newFaction, StringComparison.Ordinal)
                      || !string.Equals(ActiveIntelCardId, newIntelCard, StringComparison.Ordinal)
                      || Mathf.Abs(ActiveIntelExpiresAt - f.ActiveIntelExpiresAt) > 0.05f
                      || ActiveIntelIsFake != f.ActiveIntelIsFake;

            PlayerId = f.PlayerId;
            Resources = f.Resources;
            TacticalPoints = f.TacticalPoints;
            Score = newScore;
            EnemyScore = newEnemyScore;
            Tick = f.Tick;
            MatchTime = f.Time;
            IsOver = f.IsOver;
            WinnerId = f.WinnerId;
            EndReason = newReason;
            AliveUnits = alive;
            EnemyAlive = enemy;
            BeaconsOwned = beaconsOwned;
            BeaconsTotal = beaconsTotal;
            UnitCap = f.UnitCap;
            ClassicPower = f.ClassicPower;
            PowerOutput = f.PowerOutput;
            PowerDrain = f.PowerDrain;
            LowPower = f.LowPower;
            RadarOnline = f.RadarOnline;
            WinScore = f.WinScore;
            LocalFactionId = newFaction;
            ActiveIntelCardId = newIntelCard;
            ActiveIntelExpiresAt = f.ActiveIntelExpiresAt;
            ActiveIntelIsFake = f.ActiveIntelIsFake;

            SyncProductionQueue(f);

            if (dirty) Revision++;
        }

        void SyncProductionQueue(PresentationFrame f)
        {
            var src = f.ProductionQueue;
            bool changed = _buildQueue.Count != src.Count || ReservedCredits != 0;
            if (!changed)
            {
                for (int i = 0; i < src.Count; i++)
                {
                    var a = _buildQueue[i];
                    var b = src[i];
                    if (a.OrderId != b.OrderId || a.DefId != b.DefId ||
                        Mathf.Abs(a.RemainingTime - b.RemainingTime) > 0.001f ||
                        Mathf.Abs(a.TotalTime - b.TotalTime) > 0.001f)
                    {
                        changed = true;
                        break;
                    }
                }
            }
            if (!changed) return;

            _buildQueue.Clear();
            for (int i = 0; i < src.Count; i++)
            {
                var b = src[i];
                _buildQueue.Add(new HudBuildQueueItem
                {
                    OrderId = b.OrderId,
                    DefId = b.DefId,
                    PaidCredits = b.PaidCost,
                    TotalTime = b.TotalTime,
                    RemainingTime = b.RemainingTime,
                    Dispatched = true
                });
            }
            ReservedCredits = 0;
            Revision++;
        }

        public string TimeText => $"{Mathf.FloorToInt(MatchTime / 60f):00}:{Mathf.FloorToInt(MatchTime % 60f):00}";
    }
}
