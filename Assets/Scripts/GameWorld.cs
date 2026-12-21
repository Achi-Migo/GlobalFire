using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Nav;
using GlobalFire.Units;
using GlobalFire.Combat;
using GlobalFire.Economy;
using GlobalFire.Intel;
using GlobalFire.Cards;

namespace GlobalFire
{
    public class PlayerState
    {
        public int Id;
        public string FactionId;
        public string Name;
        public float HpBonus;
        public bool IsAI;
        public int UnitCap = 60;
    }

    /// <summary>
    /// 整局世界：确定性固定步长推进。可在无图形环境完整跑完一局。
    /// </summary>
    public class GameWorld
    {
        public DataManager Data { get; }
        public GameClock Clock { get; }
        public CombatSystem Combat { get; }
        public EconomySystem Economy { get; }
        public IntelSystem Intel { get; }
        public CardSystem Cards { get; }

        public List<PlayerState> Players { get; } = new();
        public DeterministicRandom ServerRng { get; }

        /// <summary>导航栅格。为 null 时退化为直线移动（保持向后兼容与旧测试行为）。</summary>
        public NavigationGrid Nav { get; private set; }

        readonly Dictionary<int, PathAgent.PathState> _paths = new();
        /// <summary>上次寻路时的目标，用于检测目标变更并重算路径。</summary>
        readonly Dictionary<int, Vector2> _pathTargets = new();

        /// <summary>启用栅格寻路。必须在地图建立后调用。</summary>
        public void EnableNavigation(NavigationGrid grid) => Nav = grid;

        /// <summary>取得（必要时创建）某单位的路径状态。</summary>
        public PathAgent.PathState PathFor(int unitId)
        {
            if (!_paths.TryGetValue(unitId, out var st))
            {
                st = new PathAgent.PathState();
                _paths[unitId] = st;
            }
            return st;
        }

        public int PathCount => _paths.Count;

        public bool IsOver { get; private set; }
        public int WinnerId { get; private set; } = -1;
        public string EndReason { get; private set; }

        public float MatchTimeLimit { get; set; } = 900f;   // 15 分钟
        public float BeaconWinScore { get; set; } = 1000f;

        public int Tick => Clock.Tick;
        public float Time => Clock.Elapsed;

        /// <summary>
        /// 攻击移动沿路索敌半径 = 武器射程 × 数据表系数（gameplay.json），
        /// 无武器（建筑/矿车）时退化为视野。数据驱动，禁止写死。
        /// </summary>
        public float AttackMoveAcquireRange(UnitRuntime u)
        {
            float factor = Data.Gameplay.attackMoveAcquireFactor;
            return u.Def.damage > 0
                ? Mathf.Max(u.Def.range, u.Def.view) * factor
                : u.Def.view;
        }

        /// <summary>
        /// 攻击移动到达阈值（数据表 gameplay.json attackMoveArriveDist）。
        /// 兜底钳制到 (0,1]：数据缺失/非法时退化为与纯移动一致的 1m，
        /// 保证状态机不会因脏数据卡死（0 阈值=永不到达）。
        /// </summary>
        public float AttackMoveArriveDist =>
            Mathf.Clamp(Data.Gameplay.attackMoveArriveDist, 0.01f, 1f);

        public GameWorld(DataManager data, ulong seed)
        {
            Data = data;
            ServerRng = new DeterministicRandom(seed);
            Clock = new GameClock(0.1f);

            Combat = new CombatSystem(data, new DeterministicRandom(seed ^ 0xA5A5A5A5));
            Economy = new EconomySystem(data);
            Intel = new IntelSystem(data, ServerRng, Combat);
            Cards = new CardSystem(data, ServerRng, Combat, Economy);
        }

        public PlayerState AddPlayer(int id, string factionId, string name, bool isAi = false)
        {
            var f = Data.Faction(factionId);
            var p = new PlayerState
            {
                Id = id,
                FactionId = factionId,
                Name = name,
                HpBonus = f.hpBonus,
                IsAI = isAi
            };
            Players.Add(p);
            Economy.RegisterPlayer(id, 800, 300);
            Combat.RegisterFactionPassive(id, factionId);
            return p;
        }

        // --------------------- 建造与生产 ---------------------

        public static int GetFactionUnitCost(string factionId, UnitDef def)
        {
            if (def == null) return 0;
            if (factionId == "china" && def.ArmorType == ArmorType.Light && def.id != "miner")
                return Mathf.RoundToInt(def.cost * 0.85f);
            return def.cost;
        }

        public int GetUnitCost(int ownerId, UnitDef def)
        {
            var p = FindPlayer(ownerId);
            return GetFactionUnitCost(p?.FactionId, def);
        }

        public UnitRuntime TrainUnit(int ownerId, string defId, Vector2 pos)
        {
            var p = FindPlayer(ownerId);
            if (p == null) return null;
            if (Combat.CountAlive(ownerId) >= p.UnitCap) return null;
            var def = Data.Unit(defId);
            var price = GetFactionUnitCost(p.FactionId, def);
            if (!Economy.TrySpend(ownerId, price, 0)) return null;

            return Combat.Spawn(defId, ownerId, pos, p.HpBonus);
        }

        public bool CanBuildAt(int ownerId, string defId, Vector2 pos)
        {
            var p = FindPlayer(ownerId);
            if (p == null || string.IsNullOrEmpty(defId)) return false;
            if (!Data.Units.TryGetValue(defId, out var def) || def.armor != "building") return false;
            if (!MapBuilder.IsBuildSpotClear(pos)) return false;
            if (Nav != null && !Nav.IsWorldWalkable(pos)) return false;

            foreach (var pt in Economy.Points)
                if ((pt.Position - pos).sqrMagnitude < 24f * 24f) return false;

            foreach (var u in Combat.Units)
            {
                if (u.IsDead || !u.IsBuilding) continue;
                if ((u.Position - pos).sqrMagnitude < 28f * 28f) return false;
            }
            return true;
        }

        public UnitRuntime BuildStructure(int ownerId, string defId, Vector2 pos)
        {
            if (!CanBuildAt(ownerId, defId, pos)) return null;
            var p = FindPlayer(ownerId);
            var def = Data.Unit(defId);
            if (!Economy.TrySpend(ownerId, def.cost, 0)) return null;
            return Combat.Spawn(defId, ownerId, pos, p.HpBonus);
        }

        // --------------------- 矿车状态机 ---------------------

        public void UpdateMiner(UnitRuntime miner, CapturePoint mine, Vector2 refineryPos)
        {
            if (miner.IsDead) { miner.State = UnitState.Dead; miner.Velocity = Vector2.zero; return; }

            const float arriveDist = 1.5f;
            const int carryCapacity = 20;
            const float mineRate = 2f;      // 每秒采 2
            var prevPos = miner.Position;

            switch (miner.State)
            {
                case UnitState.Idle:
                    // 开局直接在矿区就地开采（跳过长途行军，保持闭环可测与节奏）
                    miner.CarryAmount = 0;
                    miner.State = UnitState.Mining;
                    break;

                case UnitState.Mining:
                    miner.CarryFraction += mineRate * Clock.FixedStep;
                    if (miner.CarryFraction >= 1f)
                    {
                        var whole = Mathf.FloorToInt(miner.CarryFraction);
                        miner.CarryAmount += whole;
                        miner.CarryFraction -= whole;
                    }
                    if (miner.CarryAmount >= carryCapacity)
                    {
                        miner.CarryAmount = carryCapacity;
                        miner.State = UnitState.ReturnToRefinery;
                        miner.HasMoveOrder = true;
                        miner.MoveTarget = refineryPos;
                    }
                    break;

                case UnitState.ReturnToRefinery:
                    if ((miner.Position - refineryPos).magnitude <= arriveDist ||
                        MoveStep(miner, refineryPos, arriveDist))
                    {
                        Economy.AddResource(miner.OwnerId, miner.CarryAmount);
                        miner.CarryAmount = 0;
                        miner.CarryFraction = 0f;
                        miner.State = UnitState.MoveToMine;
                        miner.HasMoveOrder = true;
                        miner.MoveTarget = mine.Position;
                    }
                    break;

                case UnitState.MoveToMine:
                    if ((miner.Position - mine.Position).magnitude <= arriveDist ||
                        MoveStep(miner, mine.Position, arriveDist))
                    {
                        miner.CarryAmount = 0;
                        miner.CarryFraction = 0f;
                        miner.HasMoveOrder = false;
                        miner.State = UnitState.Mining;
                    }
                    break;
            }

            miner.Velocity = (miner.Position - prevPos) / Clock.FixedStep;
        }

        /// <summary>朝目标移动；到达返回 true</summary>
        public bool MoveStep(UnitRuntime u, Vector2 target, float arriveDist)
        {
            if (u.IsStunned(Clock)) return false;

            var delta = target - u.Position;
            var dist = delta.magnitude;
            if (dist <= arriveDist) return true;

            // 无导航栅格：直线推进（确定性、零开销）
            if (Nav == null)
            {
                var step = u.CurrentSpeed(Clock) * Clock.FixedStep;
                u.Position += delta.normalized * Mathf.Min(step, dist);
                return dist <= arriveDist + step;
            }

            // 有栅格：走 A* 路径绕开障碍
            var state = PathFor(u.Id);
            if (!_pathTargets.TryGetValue(u.Id, out var cached) ||
                (cached - target).sqrMagnitude > 0.25f ||
                !state.HasPath)
            {
                _pathTargets[u.Id] = target;
                PathAgent.AssignPath(Nav, state, u.Position, target);
            }

            var speed = u.CurrentSpeed(Clock);
            var arrived = PathAgent.Advance(state, ref u.Position, speed, Clock.FixedStep, arriveDist);

            // 路径终点可能因栅格离散化偏离真实目标，最后再直线补齐
            if (arrived)
            {
                var rest = target - u.Position;
                if (rest.magnitude > arriveDist)
                    u.Position += rest.normalized * Mathf.Min(speed * Clock.FixedStep, rest.magnitude);
            }
            return arrived;
        }

        // --------------------- 主循环 ---------------------

        public void Step()
        {
            if (IsOver) return;

            var dt = Clock.FixedStep;

            // 1. 单位行为
            foreach (var u in Combat.Units)
            {
                if (u.IsDead) continue;

                // 矿车由 UpdateMiner 独占驱动，不走通用索敌/移动
                if (u.DefId == "miner") continue;

                // 索敌与攻击
                if (u.Def.damage > 0 && !u.IsBuilding)
                {
                    if (u.TargetUnitId >= 0)
                    {
                        var t = Combat.FindById(u.TargetUnitId);
                        if (t == null || t.IsDead) u.TargetUnitId = -1;
                    }

                    if (u.TargetUnitId < 0)
                    {
                        // 攻击移动（A+左键）：沿路主动索敌——索敌半径为武器射程×数据表系数，
                        // 比自由交战略收紧，保证"路过顺手打"而不是被远处目标拽走；
                        // 击杀/目标丢失后下一 tick 自然落回本分支，继续前往目标点。
                        // 纯移动（HasMoveOrder）不进入此索敌，保持"只走不打"语义。
                        float searchRange = u.HasAttackMoveOrder
                            ? AttackMoveAcquireRange(u)
                            : Mathf.Max(u.Def.range, u.Def.view) * 4f;
                        var found = Combat.SelectTarget(u, searchRange);
                        if (found != null)
                            u.TargetUnitId = found.Id;
                        else if (!u.HasMoveOrder && !u.HasAttackMoveOrder)
                        {
                            // 仅在无移动/攻击移动指令时才自动向敌方重心推进，避免覆盖玩家/外部指令
                            var rally = u.OwnerId == 0 ? new Vector2(-2, 2) : new Vector2(2, -2);
                            u.HasMoveOrder = true;
                            u.MoveTarget = rally;
                        }
                    }

                    if (u.TargetUnitId >= 0 && u.CanAttack(Clock))
                    {
                        var target = Combat.FindById(u.TargetUnitId);
                        if (target != null && !target.IsDead)
                        {
                            var d = (target.Position - u.Position).magnitude;
                            if (d <= u.Def.range)
                            {
                                Combat.PerformAttack(u, target, Clock);
                            }
                        }
                    }
                }

                var prevPos = u.Position;

                // 攻击移动到达判定：距目标点小于数据表阈值（gameplay.json
                // attackMoveArriveDist，经 AttackMoveArriveDist 钳制）则清除状态
                // 转为待命。放在移动分支之前，保证"刚好到达"的单位当 tick 即停。
                float amArrive = AttackMoveArriveDist;
                if (u.HasAttackMoveOrder &&
                    (u.Position - u.AttackMoveTarget).sqrMagnitude <= amArrive * amArrive)
                {
                    u.HasAttackMoveOrder = false;
                }

                // 移动
                if (u.HasMoveOrder && u.TargetUnitId < 0)
                {
                    if (MoveStep(u, u.MoveTarget, 1f)) u.HasMoveOrder = false;
                }
                else if (u.HasAttackMoveOrder && u.TargetUnitId < 0)
                {
                    // 攻击移动且当前无交战目标：继续前往目标点（红警式"边走边打"，
                    // 索敌在上方 TargetUnitId<0 分支已完成，这里只负责推进）
                    if (MoveStep(u, u.AttackMoveTarget, amArrive))
                        u.HasAttackMoveOrder = false;
                }
                else if (u.TargetUnitId >= 0)
                {
                    // 有目标但不在射程内：自动前压接敌（RTS 基础推进行为）
                    var t = Combat.FindById(u.TargetUnitId);
                    if (t != null && !t.IsDead)
                    {
                        var dist = (t.Position - u.Position).magnitude;
                        if (dist > u.Def.range)
                            MoveStep(u, t.Position, u.Def.range);
                    }
                }

                u.Velocity = u.IsBuilding ? Vector2.zero : (u.Position - prevPos) / dt;
            }

            // 2. 经济与占点
            Economy.Tick(Clock, Combat.Units);

            // 3. 胜负判定
            CheckEndConditions();

            Clock.Advance();
            EventBus.Publish(new TickAdvanced { Tick = Clock.Tick });
        }

        void CheckEndConditions()
        {
            // 1. 主基地被毁即刻判负（无主基地的轻量测试世界沿用全灭兜底）；同帧双失按平局
            var defeated = new List<int>(2);
            foreach (var p in Players)
            {
                bool hqSpawned = false;
                bool hqAlive = false;
                foreach (var u in Combat.Units)
                {
                    if (u.OwnerId != p.Id || u.DefId != "hq") continue;
                    hqSpawned = true;
                    if (!u.IsDead) { hqAlive = true; break; }
                }

                bool lost = hqSpawned ? !hqAlive : Combat.CountAlive(p.Id, includeBuildings: true) == 0;
                if (lost) defeated.Add(p.Id);
            }

            if (defeated.Count >= Players.Count && Players.Count >= 2)
            {
                End(-1, "hq_draw");
                return;
            }
            if (defeated.Count == 1 && Players.Count >= 2)
            {
                int loser = defeated[0];
                int winner = Players[0].Id == loser ? Players[1].Id : Players[0].Id;
                End(winner, "hq_destroyed");
                return;
            }

            // 2. 信标分数达标；同帧双达标按平局
            var scoreWinners = new List<int>(2);
            foreach (var p in Players)
            {
                if (Economy.Score.TryGetValue(p.Id, out var s) && s >= BeaconWinScore)
                    scoreWinners.Add(p.Id);
            }
            if (scoreWinners.Count >= 2)
            {
                End(-1, "beacon_draw");
                return;
            }
            if (scoreWinners.Count == 1)
            {
                End(scoreWinners[0], "beacon_score");
                return;
            }

            // 3. 时间上限按分数结算；平分判平局
            if (Clock.Elapsed >= MatchTimeLimit)
            {
                int bestId = -1;
                float best = float.MinValue;
                bool tied = false;
                foreach (var p in Players)
                {
                    var s = Economy.Score.TryGetValue(p.Id, out var val) ? val : 0f;
                    if (s > best + 0.01f) { best = s; bestId = p.Id; tied = false; }
                    else if (Mathf.Abs(s - best) <= 0.01f) { tied = true; }
                }
                End(tied ? -1 : bestId, "time_limit");
            }
        }

        public void End(int winnerId, string reason)
        {
            if (IsOver) return;
            IsOver = true;
            WinnerId = winnerId;
            EndReason = reason;
            var score = winnerId >= 0 && Economy.Score.TryGetValue(winnerId, out var s) ? Mathf.RoundToInt(s) : 0;
            EventBus.Publish(new GameEnded { WinnerId = winnerId, Reason = reason, FinalScore = score });
        }

        public PlayerState FindPlayer(int id)
        {
            foreach (var p in Players) if (p.Id == id) return p;
            return null;
        }

        public int AliveCount(int owner) => Combat.CountAlive(owner);
    }
}
