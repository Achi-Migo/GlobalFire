using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 遭遇战与冒烟测试用的占点 AI 驱动器（标准指令化版本）。
    ///
    /// 严禁直接修改 UnitRuntime.MoveTarget / HasMoveOrder / TargetUnitId：
    /// 所有 AI 决策一律生成标准 PlayerCommand 并通过指令提交委托入队，
    /// 统一交由 CommandExecutor / 网络指令链路执行，为后续断线 AI 托管与联机确定性铺路。
    /// </summary>
    public sealed class SkirmishAiDirector
    {
        readonly Dictionary<int, int> _captureAssign = new();

        /// <summary>AI 难度档：0=Easy, 1=Normal, 2=Hard。</summary>
        public int DifficultyLevel { get; set; } = 1;

        /// <summary>当前难度对应的决策周期（逻辑 tick）。</summary>
        public int DecisionIntervalTicks => DifficultyLevel switch
        {
            0 => 45,
            2 => 12,
            _ => 20
        };

        /// <summary>当前难度单信标最大指派单位数。</summary>
        int MaxAssignPerBeacon => DifficultyLevel switch
        {
            0 => 1,
            2 => 4,
            _ => 2
        };

        public Action<PlayerCommand> SubmitCommand { get; set; }

        public SkirmishAiDirector(Action<PlayerCommand> submitCommand = null)
        {
            SubmitCommand = submitCommand;
        }

        // classic_ra2 基地建设 AI 的宿主侧状态（不进入快照：AI 只产出指令，指令本身走确定性指令流）
        readonly Dictionary<int, int> _nextAttackTick = new();
        readonly Dictionary<string, int> _owned = new(StringComparer.Ordinal);
        readonly Dictionary<string, int> _needed = new(StringComparer.Ordinal);
        readonly List<UnitRuntime> _army = new();

        public void Clear()
        {
            _captureAssign.Clear();
            _nextAttackTick.Clear();
        }

        public int Step(GameWorld world, bool controlPlayer0, bool controlPlayer1) =>
            Step(world, controlPlayer0, controlPlayer1, SubmitCommand);

        public int Step(GameWorld world, bool controlPlayer0, bool controlPlayer1, Action<PlayerCommand> submitCommand)
        {
            if (world == null || world.IsOver || submitCommand == null) return 0;

            var commands = new List<PlayerCommand>(4);
            CollectCommands(world, controlPlayer0, controlPlayer1, commands);
            for (int i = 0; i < commands.Count; i++)
                submitCommand(commands[i]);
            return commands.Count;
        }

        public void CollectCommands(GameWorld world, bool controlPlayer0, bool controlPlayer1, List<PlayerCommand> output)
        {
            if (world == null || world.IsOver || output == null) return;

            for (int owner = 0; owner < 2; owner++)
            {
                if (owner == 0 && !controlPlayer0) continue;
                if (owner == 1 && !controlPlayer1) continue;

                if (world.Construction.Enabled)
                {
                    CollectClassic(world, owner, output);
                    continue;
                }

                // 清理已死亡或已占领目标点的旧指派，防止单位占完己方信标后原地挂机
                CapturePoint best = null;
                float bestDist = float.MaxValue;
                CapturePoint contested = null;
                float contestedDist = float.MaxValue;
                var spawnPos = MapBuilder.PlayerSpawn(owner);

                foreach (var p in world.Economy.Points)
                {
                    if (p.Destroyed) continue;
                    if (p.OwnerId == owner) continue;
                    if (p.Kind == StructureKind.Beacon)
                    {
                        float minD = float.MaxValue;
                        foreach (var u in world.Combat.Units)
                        {
                            if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;
                            var d = (u.Position - p.Position).magnitude;
                            if (d < minD) minD = d;
                        }
                        if (minD < bestDist) { bestDist = minD; best = p; }
                    }
                    else if (p.Kind == StructureKind.OilRig)
                    {
                        float d = (p.Position - spawnPos).magnitude;
                        if (d < contestedDist) { contestedDist = d; contested = p; }
                    }
                }

                // 优先派主力去最近的未占信标；其余空闲战斗单位（Normal/Hard）向油井/敌方信标或敌方基地发起攻移
                Vector2 fallbackTarget = contested != null
                    ? contested.Position
                    : MapBuilder.PlayerHq(1 - owner);
                int assigned = 0;
                int maxAssign = MaxAssignPerBeacon;
                foreach (var u in world.Combat.Units)
                {
                    if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;

                    if (best != null && assigned < maxAssign)
                    {
                        if (_captureAssign.TryGetValue(u.Id, out var assignedId) && assignedId == best.Id)
                        {
                            assigned++;
                            continue;
                        }

                        output.Add(CommandCodec.FromMove(new MoveCommand
                        {
                            PlayerId = owner,
                            Tick = world.Tick,
                            UnitId = u.Id,
                            TargetX = best.Position.x,
                            TargetY = best.Position.y
                        }));
                        _captureAssign[u.Id] = best.Id;
                        assigned++;
                        continue;
                    }

                    // Normal/Hard：剩余未占领信标的空闲战斗单位推进中路争夺与接敌
                    if (DifficultyLevel >= 1 && !u.HasAttackMoveOrder && !u.HasMoveOrder && u.TargetUnitId < 0)
                    {
                        Vector2 pushTarget = best != null ? best.Position : fallbackTarget;
                        int targetKey = best != null ? best.Id : (contested != null ? contested.Id : -100 - owner);
                        if (_captureAssign.TryGetValue(u.Id, out var prevKey) && prevKey == targetKey)
                            continue;

                        output.Add(CommandCodec.FromAttackMove(new AttackMoveCommand
                        {
                            PlayerId = owner,
                            Tick = world.Tick,
                            UnitId = u.Id,
                            TargetX = pushTarget.x,
                            TargetY = pushTarget.y
                        }));
                        _captureAssign[u.Id] = targetKey;
                    }
                }

                // Hard 难度额外主动补充兵力（仍走标准 Train 指令）
                // （classic_ra2 走 CollectClassic，不会到达此处）
                if (DifficultyLevel >= 2 && world.Tick > 0 && world.Tick % 60 == 0)
                {
                    string unitDef = (world.Tick / 60) % 3 == 0 ? "tank" : "rifle";
                    output.Add(new PlayerCommand
                    {
                        Kind = CommandKind.Train,
                        PlayerId = owner,
                        Tick = world.Tick,
                        StrA = unitDef,
                        X = spawnPos.x,
                        Y = spawnPos.y
                    });
                }
            }
        }

        // --------------------- classic_ra2 会建基地的遭遇战 AI（GF-P1-12） ---------------------

        /// <summary>
        /// 红警2 遭遇战 AI：展开 MCV → 按 ai.json 建造顺序建设（电力不足先补电厂）→ 就绪即放置（基地外圈环形搜位）→
        /// 防御塔朝向敌方 → 补足采矿车 → 兵营/战车工厂按队列上限生产 → 基地遇袭就近防守，按难度定时成波进攻。
        /// 全部为确定性遍历（无随机），只输出标准 PlayerCommand。
        /// </summary>
        void CollectClassic(GameWorld w, int owner, List<PlayerCommand> output)
        {
            var data = w.Data;
            var ai = data.Ai;
            var diff = ai.Difficulty(DifficultyLevel);
            var side = ai.Side(w.Construction.SideOf(w, owner));
            if (side == null) return;

            string yardId = data.Construction.constructionYardDefId;
            string mcvId = data.Construction.mcvDefId;
            string harvesterId = data.Gameplay.harvesterDefId;
            _owned.Clear();
            _army.Clear();
            UnitRuntime yard = null, mcv = null;
            int harvesters = 0;
            var alive = w.Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || u.OwnerId != owner) continue;
                _owned[u.DefId] = _owned.TryGetValue(u.DefId, out var c) ? c + 1 : 1;
                if (u.DefId == yardId) { yard ??= u; continue; }
                if (u.DefId == mcvId) { mcv ??= u; continue; }
                if (u.DefId == harvesterId) { harvesters++; continue; }
                if (!u.IsBuilding && u.Def != null && u.Def.damage > 0f) _army.Add(u);
            }

            Vector2 home = yard != null ? yard.Position : mcv != null ? mcv.Position : MapBuilder.PlayerSpawn(owner);
            Vector2 enemyHome = MapBuilder.PlayerSpawn(1 - owner);

            if (yard == null)
            {
                if (mcv != null)
                    output.Add(new PlayerCommand { Kind = CommandKind.Deploy, PlayerId = owner, Tick = w.Tick, IntA = mcv.Id });
            }
            else
            {
                int credits = w.Economy.Resources.TryGetValue(owner, out var cr) ? cr : 0;
                bool orderDone;
                string next = NextClassicBuilding(w, owner, side, ai, out orderDone);

                // 建筑页签
                var bslot = w.Construction.GetSlot(owner, "building");
                if (bslot != null && bslot.Ready)
                {
                    if (TryFindPlacement(w, owner, bslot.DefId, home, null, out var pos))
                        output.Add(new PlayerCommand { Kind = CommandKind.Build, PlayerId = owner, Tick = w.Tick, StrA = bslot.DefId, X = pos.x, Y = pos.y });
                    else
                        output.Add(new PlayerCommand { Kind = CommandKind.ConstructCancel, PlayerId = owner, Tick = w.Tick, StrA = bslot.DefId });
                }
                else if (bslot == null && next != null && credits >= data.Units[next].cost)
                {
                    output.Add(new PlayerCommand { Kind = CommandKind.ConstructStart, PlayerId = owner, Tick = w.Tick, StrA = next });
                    credits -= data.Units[next].cost;
                }

                // 防御页签：建造顺序完成后按难度补塔，朝向敌方出生点
                var dslot = w.Construction.GetSlot(owner, "defense");
                if (dslot != null && dslot.Ready)
                {
                    if (TryFindPlacement(w, owner, dslot.DefId, home, enemyHome, out var pos))
                        output.Add(new PlayerCommand { Kind = CommandKind.Build, PlayerId = owner, Tick = w.Tick, StrA = dslot.DefId, X = pos.x, Y = pos.y });
                    else
                        output.Add(new PlayerCommand { Kind = CommandKind.ConstructCancel, PlayerId = owner, Tick = w.Tick, StrA = dslot.DefId });
                }
                else if (dslot == null && orderDone && side.defenses != null)
                {
                    int defenses = 0;
                    foreach (var id in side.defenses) defenses += _owned.TryGetValue(id, out var c) ? c : 0;
                    string pick = LastAvailable(w, owner, side.defenses);
                    if (defenses < diff.maxDefenses && pick != null && credits >= data.Units[pick].cost)
                    {
                        output.Add(new PlayerCommand { Kind = CommandKind.ConstructStart, PlayerId = owner, Tick = w.Tick, StrA = pick });
                        credits -= data.Units[pick].cost;
                    }
                }

                // 生产：先补采矿车，再步兵/载具交替
                var queue = w.GetProductionQueue(owner);
                int queued = queue != null ? queue.Count : 0;
                bool hasRefinery = false;
                if (data.Gameplay.refineryDefIds != null)
                    foreach (var r in data.Gameplay.refineryDefIds) hasRefinery |= _owned.ContainsKey(r);
                if (queued < diff.maxProductionQueue)
                {
                    string train = null;
                    if (hasRefinery && harvesters < diff.harvesterTarget && !string.IsNullOrEmpty(harvesterId) && !QueueHas(queue, harvesterId))
                        train = harvesterId;
                    else
                    {
                        string veh = LastAvailable(w, owner, side.vehicles);
                        string inf = LastAvailable(w, owner, side.infantry);
                        train = veh != null && (_army.Count % 3 == 2 || inf == null) ? veh : inf;
                    }
                    // 建造顺序未完成时保留建筑资金
                    int reserve = !orderDone && next != null ? data.Units[next].cost : 0;
                    if (train != null && data.Units.TryGetValue(train, out var tdef) && credits - reserve >= w.GetUnitCost(owner, tdef))
                    {
                        output.Add(new PlayerCommand { Kind = CommandKind.Train, PlayerId = owner, Tick = w.Tick, StrA = train, X = home.x, Y = home.y });
                    }
                }
            }

            // 部队：基地遇袭就近防守，否则按难度定时成波进攻
            if (_army.Count == 0) return;
            UnitRuntime intruder = null;
            float best = diff.defendRadius * diff.defendRadius;
            for (int i = 0; i < alive.Count; i++)
            {
                var e = alive[i];
                if (e.IsDead || e.OwnerId == owner || e.OwnerId < 0) continue;
                float d = (e.Position - home).sqrMagnitude;
                if (d < best) { best = d; intruder = e; }
            }
            if (intruder != null)
            {
                for (int i = 0; i < _army.Count; i++)
                {
                    var u = _army[i];
                    if (u.TargetUnitId >= 0 || u.HasAttackMoveOrder) continue;
                    output.Add(AttackMove(w, owner, u, intruder.Position));
                }
                return;
            }

            if (!_nextAttackTick.TryGetValue(owner, out var nextAttack))
                _nextAttackTick[owner] = nextAttack = diff.firstAttackTick;
            if (w.Tick >= nextAttack && _army.Count >= diff.attackWaveSize)
            {
                Vector2 target = NearestEnemyBuilding(w, owner, home, enemyHome);
                for (int i = 0; i < _army.Count; i++)
                    output.Add(AttackMove(w, owner, _army[i], target));
                _nextAttackTick[owner] = w.Tick + diff.attackIntervalTicks;
            }
        }

        static PlayerCommand AttackMove(GameWorld w, int owner, UnitRuntime u, Vector2 target) =>
            CommandCodec.FromAttackMove(new AttackMoveCommand
            {
                PlayerId = owner,
                Tick = w.Tick,
                UnitId = u.Id,
                TargetX = target.x,
                TargetY = target.y
            });

        static bool QueueHas(IReadOnlyList<ProductionOrder> queue, string defId)
        {
            if (queue == null) return false;
            for (int i = 0; i < queue.Count; i++)
                if (queue[i].DefId == defId) return true;
            return false;
        }

        /// <summary>列表中最后一个已解锁的定义（列表按科技由低到高书写，越靠后越强）。</summary>
        static string LastAvailable(GameWorld w, int owner, string[] ids)
        {
            if (ids == null) return null;
            for (int i = ids.Length - 1; i >= 0; i--)
                if (w.Data.Units.TryGetValue(ids[i], out var def) && w.IsDefAvailable(owner, def)) return ids[i];
            return null;
        }

        /// <summary>按建造顺序（重复项表示需要多座）找下一座缺的建筑；电力不足时插入电厂。</summary>
        string NextClassicBuilding(GameWorld w, int owner, AiSideDef side, AiTable ai, out bool orderDone)
        {
            orderDone = true;
            string candidate = null;
            _needed.Clear();
            if (side.buildOrder != null)
            {
                foreach (var id in side.buildOrder)
                {
                    _needed[id] = _needed.TryGetValue(id, out var n) ? n + 1 : 1;
                    int have = _owned.TryGetValue(id, out var h) ? h : 0;
                    if (have >= _needed[id]) continue;
                    orderDone = false;
                    if (w.Data.Units.TryGetValue(id, out var def) && w.IsDefAvailable(owner, def)) { candidate = id; break; }
                }
            }

            var ps = w.Power.Compute(owner, w.Combat.AliveUnits);
            int nextDrain = candidate != null ? (w.Data.Power?.Find(candidate)?.powerDrain ?? 0) : 0;
            bool powerShort = w.Power.Enabled && ps.Output - ps.Drain - nextDrain < ai.powerMargin;
            if (powerShort && candidate != side.powerPlant && !string.IsNullOrEmpty(side.powerPlant) &&
                w.Data.Units.TryGetValue(side.powerPlant, out var pp) && w.IsDefAvailable(owner, pp))
                return side.powerPlant;
            return candidate;
        }

        /// <summary>以基地为中心按方环由内向外搜索合法落点；给定 toward 时同一环内取离其最近者。</summary>
        static bool TryFindPlacement(GameWorld w, int owner, string defId, Vector2 center, Vector2? toward, out Vector2 pos)
        {
            pos = center;
            if (!w.Data.Buildings.TryGetValue(defId, out var def)) return false;
            float step = w.Data.Ai.placementStep;
            int rings = w.Data.Ai.placementRings;
            for (int r = 1; r <= rings; r++)
            {
                bool found = false;
                float bestScore = float.MaxValue;
                for (int dy = -r; dy <= r; dy++)
                {
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r) continue;
                        var p = center + new Vector2(dx * step, dy * step);
                        if (!PlacementRules.CanPlaceClassic(w, owner, def, p)) continue;
                        if (!toward.HasValue) { pos = p; return true; }
                        float s = (p - toward.Value).sqrMagnitude;
                        if (s < bestScore) { bestScore = s; pos = p; found = true; }
                    }
                }
                if (found) return true;
            }
            return false;
        }

        static Vector2 NearestEnemyBuilding(GameWorld w, int owner, Vector2 from, Vector2 fallback)
        {
            var alive = w.Combat.AliveUnits;
            float best = float.MaxValue;
            Vector2 target = fallback;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || u.OwnerId == owner || u.OwnerId < 0 || !u.IsBuilding) continue;
                float d = (u.Position - from).sqrMagnitude;
                if (d < best) { best = d; target = u.Position; }
            }
            return target;
        }
    }
}
