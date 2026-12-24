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

    /// <summary>生产队列条目：按单位 buildTime 在 GameWorld.Step() 倒计时产出。</summary>
    public class ProductionOrder
    {
        public int OrderId;
        public int OwnerId;
        public string DefId;
        public Vector2 SpawnPos;
        public int PaidCost;
        public float TotalTime;
        public float RemainingTime;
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
        public PowerSystem Power { get; }
        public OreFieldSystem Ore { get; }
        public HarvesterSystem Harvesters { get; }
        /// <summary>红警2 经典建造（MCV 展开、计时建造队列、放置、科技前置）。GF-P1-05。</summary>
        public ConstructionSystem Construction { get; }
        /// <summary>红警2 经典黑幕/迷雾。GF-P1-09。</summary>
        public ShroudSystem Shroud { get; }
        /// <summary>红警2 经典老兵晋升与碾压。GF-P1-14。</summary>
        public VeterancySystem Veterancy { get; }
        /// <summary>红警2 经典驻军。GF-P1-14。</summary>
        public GarrisonSystem Garrison { get; }

        public List<PlayerState> Players { get; } = new();
        public DeterministicRandom ServerRng { get; }

        /// <summary>当前对局模式（gamemodes.json）。决定卡牌/情报/信标计分/阵营技能是否生效。</summary>
        public GameModeDef Mode { get; private set; }
        public string GameModeId => Mode?.id;

        /// <summary>导航栅格。为 null 时退化为直线移动（保持向后兼容与旧测试行为）。</summary>
        public NavigationGrid Nav { get; private set; }

        readonly Dictionary<int, PathAgent.PathState> _paths = new();
        /// <summary>上次寻路时的目标，用于检测目标变更并重算路径。</summary>
        readonly Dictionary<int, Vector2> _pathTargets = new();
        readonly Dictionary<int, Vector2> _refineries = new();
        readonly Dictionary<int, int> _minerUpdatedTick = new();
        readonly Dictionary<int, List<ProductionOrder>> _productionQueues = new();
        int _nextUnitId = 1;
        int _nextOrderId = 1;

        public const int RepathCooldownTicks = 10;
        public const int UnreachableRepathCooldownTicks = 30;

        /// <summary>启用栅格寻路。必须在地图建立后调用。</summary>
        public void EnableNavigation(NavigationGrid grid) => Nav = grid;

        /// <summary>注册某玩家的精炼厂卸载点（未注册时自动回退至己方主基地或出生点）。</summary>
        public void RegisterRefinery(int ownerId, Vector2 pos) => _refineries[ownerId] = pos;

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

        /// <summary>旧 API：保持原创玩法（globalfire_original），供既有测试/工具沿用基线行为。</summary>
        public GameWorld(DataManager data, ulong seed) : this(data, seed, GameModeIds.GlobalFireOriginal)
        {
        }

        public GameWorld(DataManager data, ulong seed, string gameModeId)
        {
            Data = data;
            ServerRng = new DeterministicRandom(seed);
            Clock = new GameClock(0.1f);

            Combat = new CombatSystem(data, new DeterministicRandom(seed ^ 0xA5A5A5A5), () => _nextUnitId++);
            Economy = new EconomySystem(data);
            Intel = new IntelSystem(data, ServerRng, Combat);
            Cards = new CardSystem(data, ServerRng, Combat, Economy);
            Power = new PowerSystem(data);
            Ore = new OreFieldSystem(data);
            Harvesters = new HarvesterSystem(data);
            Construction = new ConstructionSystem(data);
            Shroud = new ShroudSystem(data);
            Veterancy = new VeterancySystem(data);
            Garrison = new GarrisonSystem();

            Mode = data.ResolveGameMode(gameModeId);
            Power.Enabled = Mode.classicPowerEnabled;
            Ore.Enabled = Mode.oreEconomyEnabled;
            Harvesters.Enabled = Mode.oreEconomyEnabled;
            Construction.Enabled = Mode.classicConstructionEnabled;
            Combat.ClassicCountersEnabled = Mode.classicCombatEnabled;
            Shroud.Enabled = Mode.shroudEnabled;
            Veterancy.Enabled = Mode.classicCombatEnabled;
            Garrison.Enabled = Mode.classicCombatEnabled;
            Combat.Veterancy = Veterancy;
            Combat.Garrison = Garrison;
            Economy.PointIncomeEnabled = Mode.pointIncomeEnabled;
            Cards.Enabled = Mode.cardsEnabled;
            Intel.Enabled = Mode.intelEnabled;
            Economy.BeaconScoringEnabled = Mode.beaconScoringEnabled;
        }

        public PlayerState AddPlayer(int id, string factionId, string name, bool isAi = false)
        {
            // classic_ra2 允许使用模式专属阵营（allies / soviets）
            var f = Data.ModeFactions.TryGetValue(factionId ?? string.Empty, out var mf) && mf.gameMode == GameModeId
                ? mf
                : Data.Faction(factionId);
            bool abilities = Mode.factionAbilitiesEnabled;
            var p = new PlayerState
            {
                Id = id,
                FactionId = factionId,
                Name = name,
                HpBonus = abilities ? f.hpBonus : 0f,
                IsAI = isAi,
                UnitCap = Data.Gameplay.defaultUnitCap + (abilities ? f.unitCapBonus : 0)
            };
            Players.Add(p);
            _productionQueues[id] = new List<ProductionOrder>();
            Shroud.RegisterPlayer(id);
            Economy.RegisterPlayer(id, Mode.startingCredits > 0 ? Mode.startingCredits : 800, 300, abilities ? f.EffectiveGatherMultiplier : 1f);
            if (abilities) Combat.RegisterFactionPassive(id, factionId);
            return p;
        }

        // --------------------- 建造与生产 ---------------------

        public static int GetFactionUnitCost(string factionId, UnitDef def)
        {
            return GetFactionUnitCost(factionId, def, DataManager.Instance ?? DataManager.LatestValid);
        }

        public static int GetFactionUnitCost(string factionId, UnitDef def, DataManager data)
        {
            if (def == null) return 0;
            if (!string.IsNullOrEmpty(factionId) && data != null &&
                data.Factions.TryGetValue(factionId, out var faction) &&
                def.IsInfantry)
            {
                return Mathf.RoundToInt(def.cost * faction.EffectiveInfantryCostMultiplier);
            }
            return def.cost;
        }

        public int GetUnitCost(int ownerId, UnitDef def)
        {
            var p = FindPlayer(ownerId);
            return GetFactionUnitCost(Mode.factionAbilitiesEnabled ? p?.FactionId : null, def, Data);
        }

        public Vector2 ResolveTrainSpawn(int ownerId)
        {
            var alive = Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (!u.IsDead && u.OwnerId == ownerId && u.DefId == "hq")
                    return u.Position + (ownerId == 0 ? new Vector2(40f, 40f) : new Vector2(-40f, -40f));
            }
            return MapBuilder.PlayerSpawn(ownerId);
        }

        public UnitRuntime TrainUnit(int ownerId, string defId, Vector2 pos)
        {
            if (IsOver) return null;
            var p = FindPlayer(ownerId);
            if (p == null) return null;
            if (!Data.Units.TryGetValue(defId, out var def) || !PlacementRules.IsPlayerTrainable(def)) return null;
            if (!IsDefAvailable(ownerId, def)) return null;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) return null;
            if (Combat.CountAlive(ownerId) >= p.UnitCap) return null;
            var price = GetUnitCost(ownerId, def);
            if (!Economy.TrySpend(ownerId, price, 0)) return null;

            return Combat.Spawn(defId, ownerId, pos, p.HpBonus);
        }

        public ProductionOrder QueueTrainUnit(int ownerId, string defId, Vector2 pos)
        {
            if (IsOver) return null;
            var p = FindPlayer(ownerId);
            if (p == null || string.IsNullOrEmpty(defId)) return null;
            if (!Data.Units.TryGetValue(defId, out var def) || !PlacementRules.IsPlayerTrainable(def)) return null;
            if (!IsDefAvailable(ownerId, def)) return null;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) return null;

            var queue = GetOrCreateQueue(ownerId);
            if (Combat.CountAlive(ownerId) + queue.Count >= p.UnitCap) return null;

            int price = GetUnitCost(ownerId, def);
            if (!Economy.TrySpend(ownerId, price, 0)) return null;

            float duration = Mathf.Max(0f, def.buildTime);
            var order = new ProductionOrder
            {
                OrderId = _nextOrderId++,
                OwnerId = ownerId,
                DefId = defId,
                SpawnPos = pos,
                PaidCost = price,
                TotalTime = duration,
                RemainingTime = duration
            };
            queue.Add(order);
            return order;
        }

        public bool CancelTrainUnit(int ownerId, int orderId)
        {
            if (!_productionQueues.TryGetValue(ownerId, out var queue)) return false;
            for (int i = 0; i < queue.Count; i++)
            {
                if (queue[i].OrderId != orderId) continue;
                var order = queue[i];
                queue.RemoveAt(i);
                Economy.AddResource(ownerId, order.PaidCost);
                return true;
            }
            return false;
        }

        public IReadOnlyList<ProductionOrder> GetProductionQueue(int ownerId) =>
            _productionQueues.TryGetValue(ownerId, out var queue)
                ? queue
                : (IReadOnlyList<ProductionOrder>)Array.Empty<ProductionOrder>();

        List<ProductionOrder> GetOrCreateQueue(int ownerId)
        {
            if (!_productionQueues.TryGetValue(ownerId, out var queue))
            {
                queue = new List<ProductionOrder>();
                _productionQueues[ownerId] = queue;
            }
            return queue;
        }

        /// <summary>
        /// 模式与科技过滤：限定模式（def.gameMode）的定义只在该模式可用；
        /// 经典建造开启时还需阵营匹配与 requires 前置满足。未声明 requires 的旧单位行为不变。
        /// </summary>
        public bool IsDefAvailable(int ownerId, UnitDef def)
        {
            if (def == null) return false;
            if (!string.IsNullOrEmpty(def.gameMode) && def.gameMode != GameModeId) return false;
            if (!Construction.Enabled) return true;
            return Construction.SideAllows(this, ownerId, def.faction) &&
                   Construction.PrerequisitesMet(this, ownerId, def);
        }

        // --------------------- 红警2 经典建造（GF-P1-05） ---------------------

        public bool StartConstruction(int ownerId, string defId) => Construction.Start(this, ownerId, defId);
        public bool ToggleConstructionPause(int ownerId, string defId) => Construction.TogglePause(ownerId, defId);
        public bool CancelConstruction(int ownerId, string defId) => Construction.Cancel(this, ownerId, defId);
        public UnitRuntime PlaceConstruction(int ownerId, string defId, Vector2 pos) => Construction.Place(this, ownerId, defId, pos);
        public UnitRuntime DeployUnit(int ownerId, int unitId) => Construction.Deploy(this, ownerId, unitId);

        public bool TriggerActiveSkill(int ownerId, Vector2 target)
        {
            if (IsOver) return false;
            var p = FindPlayer(ownerId);
            if (p == null || !Mode.factionAbilitiesEnabled) return false;
            return Combat.TriggerActiveSkill(ownerId, target, Clock, p.UnitCap, p.HpBonus);
        }

        public bool CanBuildAt(int ownerId, string defId, Vector2 pos) =>
            PlacementRules.CanBuildAt(this, ownerId, defId, pos);

        public bool ToggleRepair(int ownerId, int unitId)
        {
            if (IsOver) return false;
            var u = Combat.FindById(unitId);
            if (u == null || u.IsDead || !u.IsBuilding || u.OwnerId != ownerId) return false;
            if (u.Hp >= u.MaxHp - 0.01f)
            {
                u.Repairing = false;
                return false;
            }
            u.Repairing = !u.Repairing;
            return true;
        }

        public bool SellBuilding(int ownerId, int unitId)
        {
            if (IsOver) return false;
            var u = Combat.FindById(unitId);
            if (u == null || u.IsDead || !u.IsBuilding || u.OwnerId != ownerId) return false;
            if (u.DefId == "hq") return false;
            int refund = Mathf.Max(0, Mathf.RoundToInt(u.Def.cost * Data.Gameplay.sellRefundRatio));
            u.Repairing = false;
            u.ApplyDamage(u.Hp + 1f);
            EventBus.Publish(new UnitDied
            {
                UnitId = u.Id,
                OwnerId = u.OwnerId,
                DefId = u.DefId,
                KillerId = -1
            });
            if (refund > 0) Economy.AddResource(ownerId, refund);
            return true;
        }

        void StepRepairs(float dt)
        {
            float hpPerSec = Data.Gameplay.repairHpPerSecond;
            float costPerHp = Data.Gameplay.repairCostPerHp;
            if (hpPerSec <= 0f || costPerHp <= 0f) return;

            var alive = Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (!u.Repairing || u.IsDead || !u.IsBuilding) continue;
                if (u.Hp >= u.MaxHp - 0.01f)
                {
                    u.Repairing = false;
                    continue;
                }

                float want = Mathf.Min(u.MaxHp - u.Hp, hpPerSec * dt);
                float cost = want * costPerHp;
                int credits = Economy.Resources.TryGetValue(u.OwnerId, out var r) ? r : 0;
                if (credits <= 0)
                {
                    u.Repairing = false;
                    continue;
                }

                u.RepairCostAccum += cost;
                int spend = Mathf.FloorToInt(u.RepairCostAccum);
                if (spend > credits)
                {
                    float affordableHp = credits / costPerHp;
                    want = Mathf.Min(want, affordableHp);
                    spend = credits;
                    u.RepairCostAccum = 0f;
                    u.Repairing = false;
                }
                else
                {
                    u.RepairCostAccum -= spend;
                }

                if (spend > 0 && !Economy.TrySpend(u.OwnerId, spend, 0))
                {
                    u.Repairing = false;
                    continue;
                }
                if (want > 0f) u.Heal(want);
                if (u.Hp >= u.MaxHp - 0.01f) u.Repairing = false;
            }
        }

        public UnitRuntime BuildStructure(int ownerId, string defId, Vector2 pos)
        {
            if (IsOver) return null;
            // 经典建筑只走计时建造队列 → 放置（Build 指令在 classic_ra2 下即“放置已完成建筑”）；
            // 未带 gameMode 的旧建筑保持即时建造，供现有 UI/联机自检沿用，直到经典侧边栏（GF-P1-10）接管。
            if (Data.Buildings.ContainsKey(defId ?? string.Empty))
                return Construction.Enabled ? Construction.Place(this, ownerId, defId, pos) : null;
            if (!CanBuildAt(ownerId, defId, pos)) return null;
            var p = FindPlayer(ownerId);
            var def = Data.Unit(defId);
            if (!Economy.TrySpend(ownerId, def.cost, 0)) return null;
            return Combat.Spawn(defId, ownerId, pos, p.HpBonus);
        }

        // --------------------- 矿车状态机 ---------------------

        Vector2 ResolveRefineryPos(int ownerId)
        {
            if (_refineries.TryGetValue(ownerId, out var reg)) return reg;

            var alive = Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (!u.IsDead && u.OwnerId == ownerId && u.DefId == "hq")
                    return u.Position;
            }
            return MapBuilder.PlayerSpawn(ownerId);
        }

        CapturePoint ResolveMine(UnitRuntime miner)
        {
            var points = Economy.Points;
            if (miner.AssignedMineId >= 0)
            {
                for (int i = 0; i < points.Count; i++)
                {
                    var p = points[i];
                    if (!p.Destroyed && p.Id == miner.AssignedMineId &&
                        (p.Kind == StructureKind.Expansion || p.Kind == StructureKind.OilRig))
                        return p;
                }
            }

            CapturePoint best = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < points.Count; i++)
            {
                var p = points[i];
                if (p.Destroyed) continue;
                if (p.Kind != StructureKind.Expansion && p.Kind != StructureKind.OilRig) continue;
                var d2 = (p.Position - miner.Position).sqrMagnitude;
                if (d2 < bestDistSq || (Mathf.Approximately(d2, bestDistSq) && best != null && p.Id < best.Id))
                {
                    bestDistSq = d2;
                    best = p;
                }
            }
            return best;
        }

        /// <summary>
        /// 兼容签名：允许外部（如 legacy GameBootstrap）显式传入矿点/精炼厂；
        /// 与 GameWorld.Step() 内部矿车驱动按 tick 去重，防止同 tick 重复推进。
        /// </summary>
        public void UpdateMiner(UnitRuntime miner, CapturePoint mine, Vector2 refineryPos)
        {
            if (miner == null || mine == null) return;
            _minerUpdatedTick[miner.Id] = Clock.Tick;
            UpdateMinerCore(miner, mine, refineryPos);
        }

        void UpdateMinerCore(UnitRuntime miner, CapturePoint mine, Vector2 refineryPos)
        {
            if (miner.IsDead) { miner.State = UnitState.Dead; miner.Velocity = Vector2.zero; return; }

            const float arriveDist = 1.5f;
            const int carryCapacity = 20;
            const float mineRate = 2f;      // 每秒采 2
            var prevPos = miner.Position;

            if (miner.AssignedMineId < 0 && mine.Id >= 0)
                miner.AssignedMineId = mine.Id;

            switch (miner.State)
            {
                case UnitState.Idle:
                    miner.CarryAmount = 0;
                    miner.CarryFraction = 0f;
                    if ((miner.Position - mine.Position).sqrMagnitude <= arriveDist * arriveDist)
                    {
                        miner.HasMoveOrder = false;
                        miner.State = UnitState.Mining;
                    }
                    else
                    {
                        miner.State = UnitState.MoveToMine;
                        miner.HasMoveOrder = true;
                        miner.MoveTarget = mine.Position;
                    }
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
                    if ((miner.Position - refineryPos).sqrMagnitude <= arriveDist * arriveDist ||
                        MoveStep(miner, refineryPos, arriveDist))
                    {
                        float gatherMult = Economy.GetGatherMultiplier(miner.OwnerId);
                        Economy.AddResource(miner.OwnerId, Mathf.RoundToInt(miner.CarryAmount * gatherMult));
                        miner.CarryAmount = 0;
                        miner.CarryFraction = 0f;
                        miner.State = UnitState.MoveToMine;
                        miner.HasMoveOrder = true;
                        miner.MoveTarget = mine.Position;
                    }
                    break;

                case UnitState.MoveToMine:
                    if ((miner.Position - mine.Position).sqrMagnitude <= arriveDist * arriveDist ||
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
            var distSq = delta.sqrMagnitude;
            if (distSq <= arriveDist * arriveDist) return true;

            var effectiveSpeed = Combat.GetEffectiveSpeed(u, Clock);

            // 无导航栅格：直线推进（确定性、零开销）
            if (Nav == null)
            {
                var dist = Mathf.Sqrt(distSq);
                var step = effectiveSpeed * Clock.FixedStep;
                u.Position += (delta / dist) * Mathf.Min(step, dist);
                return dist <= arriveDist + step;
            }

            // 有栅格：走 A* 路径绕开障碍（含重寻路冷却与不可达标记，防止每 tick 死循环重算）
            var state = PathFor(u.Id);
            bool hasCached = _pathTargets.TryGetValue(u.Id, out var cached);
            int ticksSincePath = state.LastPathTick == int.MinValue
                ? int.MaxValue
                : Clock.Tick - state.LastPathTick;
            float targetDiffSq = hasCached ? (cached - target).sqrMagnitude : float.MaxValue;

            bool needRepath = false;
            if (!hasCached || state.LastPathTick == int.MinValue)
            {
                needRepath = true;
            }
            else if (targetDiffSq > 16f) // 目标明显改变（>4m）：解除不可达并立即重算
            {
                state.Unreachable = false;
                needRepath = true;
            }
            else if (state.Unreachable)
            {
                if (targetDiffSq > 0.25f && ticksSincePath >= RepathCooldownTicks)
                {
                    state.Unreachable = false;
                    needRepath = true;
                }
                else if (ticksSincePath >= UnreachableRepathCooldownTicks)
                {
                    needRepath = true;
                }
            }
            else if ((targetDiffSq > 0.25f || !state.HasPath) && ticksSincePath >= RepathCooldownTicks)
            {
                needRepath = true;
            }

            if (needRepath)
            {
                _pathTargets[u.Id] = target;
                state.LastPathTick = Clock.Tick;
                PathAgent.AssignPath(Nav, state, u.Position, target);
            }

            if (state.Unreachable || !state.HasPath)
                return false;

            var arrived = PathAgent.Advance(state, ref u.Position, effectiveSpeed, Clock.FixedStep, arriveDist);

            // 路径终点可能因栅格离散化偏离真实目标，最后再直线补齐
            if (arrived)
            {
                var rest = target - u.Position;
                var restMag = rest.magnitude;
                if (restMag > arriveDist)
                    u.Position += (rest / restMag) * Mathf.Min(effectiveSpeed * Clock.FixedStep, restMag);
            }
            return arrived;
        }

        void OnUnitDeadCleanup(int unitId)
        {
            _paths.Remove(unitId);
            _pathTargets.Remove(unitId);
            _minerUpdatedTick.Remove(unitId);
            Veterancy.Forget(unitId);
        }

        // --------------------- 主循环 ---------------------

        public void Step()
        {
            if (IsOver) return;

            var dt = Clock.FixedStep;

            // 0. 刷新电力（classic_ra2）；推进生产队列（按 buildTime 倒计时产出）
            Power.Refresh(Combat.AliveUnits);
            StepProductionQueues(dt);
            Construction.Tick(this, dt);
            StepRepairs(dt);

            // 1. 单位行为
            var alive = Combat.AliveUnits;
            int aliveCount = alive.Count;
            for (int i = 0; i < aliveCount; i++)
            {
                var u = alive[i];
                if (u.IsDead) continue;

                // classic_ra2：采矿车走红警2 矿区循环
                if (Harvesters.Enabled && Harvesters.IsHarvester(u))
                {
                    var hPrev = u.Position;
                    Harvesters.Update(this, u, dt);
                    if (u.Def.crusher && u.Position != hPrev) Veterancy.TryCrush(u, alive, Garrison);
                    continue;
                }

                // 矿车由状态机驱动（支持 Step 自主推进与 legacy UpdateMiner 同 tick 去重）
                if (u.DefId == "miner")
                {
                    if (!_minerUpdatedTick.TryGetValue(u.Id, out int updatedTick) || updatedTick != Clock.Tick)
                    {
                        var mine = ResolveMine(u);
                        if (mine != null)
                        {
                            _minerUpdatedTick[u.Id] = Clock.Tick;
                            UpdateMinerCore(u, mine, ResolveRefineryPos(u.OwnerId));
                        }
                    }
                    continue;
                }

                // classic_ra2：驻军步兵从建筑内向外射击；步兵进驻可驻军建筑（GF-P1-14）
                if (Garrison.IsGarrisoned(u.Id)) { StepGarrisoned(u); continue; }
                if (Garrison.Enabled && u.Def.canGarrison && StepGarrisonEnter(u, dt)) continue;

                // classic_ra2：工程师占领/修理建筑、谭雅 C4 爆破（GF-P1-08）
                if (Mode.classicCombatEnabled && !string.IsNullOrEmpty(u.Def.ability) && StepClassicAbility(u, dt))
                    continue;

                // 索敌与攻击：有伤害的防御建筑在自身射程内开火，不使用 4 倍视野索敌
                if (u.Def.damage > 0)
                {
                    if (u.TargetUnitId >= 0)
                    {
                        var t = Combat.FindById(u.TargetUnitId);
                        if (t == null || t.IsDead) u.TargetUnitId = -1;
                    }

                    if (u.TargetUnitId < 0)
                    {
                        float searchRange = u.IsBuilding
                            ? u.Def.range
                            : u.HasAttackMoveOrder
                                ? AttackMoveAcquireRange(u)
                                : Mathf.Max(u.Def.range, u.Def.view) * Data.Gameplay.autoAcquireRangeMultiplier;
                        var found = Combat.SelectTarget(u, searchRange);
                        if (found != null)
                            u.TargetUnitId = found.Id;
                    }

                    if (u.TargetUnitId >= 0 && u.CanAttack(Clock) && !Power.IsDefenseOffline(u))
                    {
                        var target = Combat.FindById(u.TargetUnitId);
                        if (target != null && !target.IsDead)
                        {
                            var d2 = (target.Position - u.Position).sqrMagnitude;
                            if (d2 <= u.Def.range * u.Def.range)
                            {
                                Combat.PerformAttack(u, target, Clock);
                            }
                        }
                    }
                }

                var prevPos = u.Position;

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
                    if (MoveStep(u, u.AttackMoveTarget, amArrive))
                        u.HasAttackMoveOrder = false;
                }
                else if (u.TargetUnitId >= 0 && !u.IsBuilding)
                {
                    var t = Combat.FindById(u.TargetUnitId);
                    if (t != null && !t.IsDead)
                    {
                        var distSq = (t.Position - u.Position).sqrMagnitude;
                        if (distSq > u.Def.range * u.Def.range)
                            MoveStep(u, t.Position, u.Def.range);
                    }
                }

                u.Velocity = u.IsBuilding ? Vector2.zero : (u.Position - prevPos) / dt;

                // classic_ra2：履带载具碾压步兵（GF-P1-14）
                if (u.Def.crusher && u.Position != prevPos) Veterancy.TryCrush(u, alive, Garrison);
            }

            // 1.5 精英自愈、驻军清理/逐出（GF-P1-14）
            Veterancy.Tick(alive, dt);
            Garrison.Tick(Combat.FindById, GarrisonHalfExtents, Data.Gameplay.garrisonEjectSpacing);

            // 2. 经济与占点（classic_ra2：矿石再生、精炼厂赠车/补车）
            Ore.Tick(dt);
            Harvesters.StepGlobal(this, dt);
            Economy.Tick(Clock, Combat.AliveUnits);

            // 2.5 黑幕/迷雾：按存活单位视野刷新（classic_ra2）
            Shroud.Update(Combat.AliveUnits);

            // 3. 清理死亡单位的路径缓存与活跃索引（保留 Combat.Units 顺序供 WorldChecksum）
            Combat.SweepDead(OnUnitDeadCleanup);

            // 4. 胜负判定
            CheckEndConditions();

            Clock.Advance();

            // 5. 定期清理过期情报记录
            Intel.PruneExpired(Clock);

            EventBus.Publish(new TickAdvanced { Tick = Clock.Tick });
        }

        /// <summary>
        /// 经典特殊能力（数据驱动 UnitDef.ability）：
        /// capture — 工程师对敌方建筑：间隙 ≤ engineerCaptureRange 时占领（归属转移）；对己方受损建筑：修满。工程师进入后消耗。
        /// c4 — 谭雅在显式攻击指令下对敌方建筑：间隙 ≤ c4Range 时立即爆破（简化：无引爆延时，无需额外快照状态）。
        /// 返回 true 表示本帧已处理该单位。
        /// </summary>
        bool StepClassicAbility(UnitRuntime u, float dt)
        {
            if (u.TargetUnitId < 0) return false;
            var t = Combat.FindById(u.TargetUnitId);
            if (t == null || t.IsDead || !t.IsBuilding) return false;
            bool capture = u.Def.ability == "capture";
            bool c4 = u.Def.ability == "c4";
            if (!capture && !c4) return false;
            if (c4 && (!u.HasMoveOrder || t.OwnerId == u.OwnerId)) return false;
            if (capture && t.OwnerId == u.OwnerId && t.Hp >= t.MaxHp - 0.01f) return false;

            float range = capture ? Data.Gameplay.engineerCaptureRange : Data.Gameplay.c4Range;
            var prev = u.Position;
            if (BuildingGap(u.Position, t) > range)
            {
                MoveStep(u, t.Position, 0.5f);
                u.Velocity = (u.Position - prev) / dt;
                return true;
            }

            u.Velocity = Vector2.zero;
            if (capture)
            {
                if (t.OwnerId == u.OwnerId) t.Heal(t.MaxHp - t.Hp);
                else t.ChangeOwner(u.OwnerId);
                u.ApplyDamage(u.Hp + 1f);   // 工程师进入建筑后消耗（非战损，不发布 UnitDied）
            }
            else
            {
                t.ApplyDamage(t.Hp + 1f);
                EventBus.Publish(new UnitDied { UnitId = t.Id, OwnerId = t.OwnerId, DefId = t.DefId, KillerId = u.Id });
                Veterancy.AwardKill(u, t);
                u.TargetUnitId = -1;
                u.HasMoveOrder = false;
            }
            return true;
        }

        /// <summary>驻军步兵：固定在建筑位置，以 射程 + garrisonRangeBonus 向外索敌射击。GF-P1-14。</summary>
        void StepGarrisoned(UnitRuntime u)
        {
            var b = Combat.FindById(Garrison.BuildingOf(u.Id));
            u.Velocity = Vector2.zero;
            if (b == null || b.IsDead) return;   // 由 Garrison.Tick 逐出
            u.Position = b.Position;
            u.HasMoveOrder = false;
            u.HasAttackMoveOrder = false;
            if (u.Def.damage <= 0f) return;
            float range = u.Def.range + Data.Gameplay.garrisonRangeBonus;
            float r2 = range * range;
            if (u.TargetUnitId >= 0)
            {
                var t0 = Combat.FindById(u.TargetUnitId);
                if (t0 == null || t0.IsDead || t0.OwnerId == u.OwnerId || (t0.Position - u.Position).sqrMagnitude > r2)
                    u.TargetUnitId = -1;
            }
            if (u.TargetUnitId < 0)
            {
                var found = Combat.SelectTarget(u, range);
                if (found != null) u.TargetUnitId = found.Id;
            }
            if (u.TargetUnitId >= 0 && u.CanAttack(Clock))
            {
                var t = Combat.FindById(u.TargetUnitId);
                if (t != null && !t.IsDead) Combat.PerformAttack(u, t, Clock);
            }
        }

        /// <summary>
        /// 步兵进驻：目标为可驻军建筑（中立或己方占据）时移动至间隙 ≤ garrisonEnterRange 后进入；
        /// 己方/中立但已满员则取消该指令。敌方占据的建筑走正常攻击逻辑。返回 true 表示本帧已处理。GF-P1-14。
        /// </summary>
        bool StepGarrisonEnter(UnitRuntime u, float dt)
        {
            if (u.TargetUnitId < 0) return false;
            var b = Combat.FindById(u.TargetUnitId);
            if (b == null || b.IsDead || !GarrisonSystem.IsGarrisonable(b)) return false;
            if (b.OwnerId >= 0 && b.OwnerId != u.OwnerId) return false;
            if (!Garrison.CanEnter(u, b))
            {
                u.TargetUnitId = -1;
                return true;
            }
            if (BuildingGap(u.Position, b) > Data.Gameplay.garrisonEnterRange)
            {
                var prev = u.Position;
                MoveStep(u, b.Position, 0.5f);
                u.Velocity = (u.Position - prev) / dt;
                return true;
            }
            Garrison.Enter(u, b);
            return true;
        }

        /// <summary>下令撤出驻军（classic_ra2）。返回逐出数量。GF-P1-14。</summary>
        public int EvacuateGarrison(int buildingId)
        {
            var b = Combat.FindById(buildingId);
            return Garrison.Evacuate(buildingId, Combat.FindById,
                b != null ? GarrisonHalfExtents(b) : Vector2.zero, Data.Gameplay.garrisonEjectSpacing);
        }

        Vector2 GarrisonHalfExtents(UnitRuntime b)
        {
            float cell = Data.Construction.cellWorldSize > 0f ? Data.Construction.cellWorldSize : MapBuilder.NavCellSize;
            return PlacementRules.ClassicHalfExtents(b.Def, cell);
        }

        /// <summary>点到建筑占地矩形的间隙（矩形内为负）。</summary>
        float BuildingGap(Vector2 p, UnitRuntime b)
        {
            float cell = Data.Construction.cellWorldSize > 0f ? Data.Construction.cellWorldSize : MapBuilder.NavCellSize;
            var h = PlacementRules.ClassicHalfExtents(b.Def, cell);
            var d = p - b.Position;
            return Mathf.Max(Mathf.Abs(d.x) - h.x, Mathf.Abs(d.y) - h.y);
        }

        void StepProductionQueues(float dt)
        {
            for (int pi = 0; pi < Players.Count; pi++)
            {
                var p = Players[pi];
                if (!_productionQueues.TryGetValue(p.Id, out var queue) || queue.Count == 0)
                    continue;

                var head = queue[0];
                head.RemainingTime = Mathf.Max(0f, head.RemainingTime - dt * Power.ProductionMultiplier(p.Id));
                if (head.RemainingTime <= 1e-4f)
                {
                    if (Combat.CountAlive(p.Id) < p.UnitCap)
                    {
                        queue.RemoveAt(0);
                        Combat.Spawn(head.DefId, p.Id, head.SpawnPos, p.HpBonus);
                    }
                }
            }
        }

        void CheckEndConditions()
        {
            if (Mode.annihilationVictoryEnabled)
            {
                CheckAnnihilation();
                return;
            }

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

            // 2. 信标分数达标；同帧双达标按平局（仅信标计分模式）
            var scoreWinners = new List<int>(2);
            foreach (var p in Players)
            {
                if (!Mode.beaconScoringEnabled) break;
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

        /// <summary>
        /// classic_ra2 全歼判定（GF-P1-11）：存活计入单位（含建筑，排除 annihilationExcludedDefIds）为 0 的玩家出局；
        /// 仅剩一名玩家即获胜，同帧全部出局判平局。无信标积分、无时间上限结算。
        /// </summary>
        void CheckAnnihilation()
        {
            if (Players.Count < 2) return;
            int survivors = 0;
            int lastSurvivor = -1;
            foreach (var p in Players)
            {
                if (HasAnnihilationAssets(p.Id)) { survivors++; lastSurvivor = p.Id; }
            }
            if (survivors == 0) End(-1, "annihilation_draw");
            else if (survivors == 1) End(lastSurvivor, "annihilation");
        }

        /// <summary>该玩家是否仍有计入全歼判定的存活建筑或单位。</summary>
        public bool HasAnnihilationAssets(int playerId)
        {
            var excluded = Mode.annihilationExcludedDefIds;
            var alive = Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || u.OwnerId != playerId) continue;
                if (excluded != null && System.Array.IndexOf(excluded, u.DefId) >= 0) continue;
                return true;
            }
            return false;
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

        /// <summary>classic_ra2 矿区、采矿车、建造队列与黑幕已探索状态的确定性序列化（快照 v6）。</summary>
        public byte[] SaveClassicEconomyState()
        {
            using var ms = new System.IO.MemoryStream();
            using (var bw = new System.IO.BinaryWriter(ms))
            {
                Ore.Write(bw);
                Harvesters.Write(bw);
                Construction.Write(bw);
                Shroud.Write(bw);
                Veterancy.Write(bw);
                Garrison.Write(bw);
            }
            return ms.ToArray();
        }

        public void LoadClassicEconomyState(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return;
            using var ms = new System.IO.MemoryStream(bytes);
            using var br = new System.IO.BinaryReader(ms);
            Ore.Read(br);
            Harvesters.Read(br);
            Construction.Read(br);
            Shroud.Read(br);
            // GF-P1-14：旧快照无老兵/驻军段时保持空状态
            if (ms.Position < ms.Length) Veterancy.Read(br);
            if (ms.Position < ms.Length) Garrison.Read(br);
        }

        /// <summary>矿区/采矿车状态 FNV-1a 摘要（纳入 WorldChecksum）。</summary>
        public uint ClassicEconomyHash()
        {
            uint h = 2166136261u;
            var bytes = SaveClassicEconomyState();
            for (int i = 0; i < bytes.Length; i++)
            {
                h ^= bytes[i];
                h *= 16777619u;
            }
            return h;
        }

        public PlayerState FindPlayer(int id)
        {
            foreach (var p in Players) if (p.Id == id) return p;
            return null;
        }

        public int AliveCount(int owner) => Combat.CountAlive(owner);

        public IReadOnlyDictionary<int, PathAgent.PathState> Paths => _paths;
        public IReadOnlyDictionary<int, Vector2> PathTargets => _pathTargets;
        public IReadOnlyDictionary<int, Vector2> Refineries => _refineries;
        public IReadOnlyDictionary<int, int> MinerUpdatedTicks => _minerUpdatedTick;
        public IReadOnlyDictionary<int, List<ProductionOrder>> ProductionQueues => _productionQueues;
        public int NextUnitId => _nextUnitId;
        public int NextOrderId => _nextOrderId;

        /// <summary>切换指定玩家的 AI 托管标记（用于断线 AI 托管与重连交回）。</summary>
        public bool SetPlayerAi(int playerId, bool isAi)
        {
            var p = FindPlayer(playerId);
            if (p == null) return false;
            p.IsAI = isAi;
            return true;
        }

        /// <summary>快照恢复专用：清空并写入世界元状态、玩家、路径、精炼厂、矿车去重表与生产队列。</summary>
        public void RestoreWorldState(
            int nextUnitId,
            int nextOrderId,
            bool isOver,
            int winnerId,
            string endReason,
            float matchTimeLimit,
            float beaconWinScore,
            NavigationGrid nav,
            IReadOnlyList<PlayerState> players,
            IReadOnlyDictionary<int, PathAgent.PathState> paths,
            IReadOnlyDictionary<int, Vector2> pathTargets,
            IReadOnlyDictionary<int, Vector2> refineries,
            IReadOnlyDictionary<int, int> minerUpdatedTicks,
            IReadOnlyDictionary<int, List<ProductionOrder>> productionQueues)
        {
            _nextUnitId = nextUnitId;
            _nextOrderId = nextOrderId;
            IsOver = isOver;
            WinnerId = winnerId;
            EndReason = endReason;
            MatchTimeLimit = matchTimeLimit;
            BeaconWinScore = beaconWinScore;
            Nav = nav;

            Players.Clear();
            if (players != null)
            {
                for (int i = 0; i < players.Count; i++)
                    Players.Add(players[i]);
            }

            _paths.Clear();
            if (paths != null)
            {
                foreach (var kv in paths)
                    _paths[kv.Key] = kv.Value;
            }

            _pathTargets.Clear();
            if (pathTargets != null)
            {
                foreach (var kv in pathTargets)
                    _pathTargets[kv.Key] = kv.Value;
            }

            _refineries.Clear();
            if (refineries != null)
            {
                foreach (var kv in refineries)
                    _refineries[kv.Key] = kv.Value;
            }

            _minerUpdatedTick.Clear();
            if (minerUpdatedTicks != null)
            {
                foreach (var kv in minerUpdatedTicks)
                    _minerUpdatedTick[kv.Key] = kv.Value;
            }

            _productionQueues.Clear();
            if (productionQueues != null)
            {
                foreach (var kv in productionQueues)
                    _productionQueues[kv.Key] = kv.Value;
            }
        }
    }
}
