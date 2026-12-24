using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Combat
{
    /// <summary>技能释放上下文：把施法者、目标位置与权威时钟传入技能执行器。</summary>
    public readonly struct SkillCastContext
    {
        public readonly int OwnerId;
        public readonly UnitRuntime Caster;
        public readonly Vector2 Target;
        public readonly CombatSystem Combat;
        public readonly GameClock Clock;
        public readonly float HpBonus;
        public readonly int UnitCap;

        public SkillCastContext(int ownerId, UnitRuntime caster, Vector2 target,
            CombatSystem combat, GameClock clock, float hpBonus, int unitCap)
        {
            OwnerId = ownerId;
            Caster = caster;
            Target = target;
            Combat = combat;
            Clock = clock;
            HpBonus = hpBonus;
            UnitCap = unitCap;
        }
    }

    /// <summary>所有主动技能必须实现该接口。新增国家技能只需新建类或注册效果类型，不改底层战斗逻辑。</summary>
    public interface ISkill
    {
        string Id { get; }
        float Cooldown { get; }
        float CastRange { get; }
        bool CanCast(UnitRuntime caster, GameClock clock);
        void Cast(in SkillCastContext ctx);
    }

    public class SkillRuntime
    {
        public ISkill Skill;
        public float ReadyAt;
        public SkillRuntime(ISkill skill) { Skill = skill; }
        public bool IsReady(GameClock clock) => clock.Now >= ReadyAt;
        public void Consume(GameClock clock) => ReadyAt = clock.Now + Skill.Cooldown;
    }

    public delegate void SkillEffectExecutor(in SkillCastContext ctx, SkillDef def);

    /// <summary>基于 factions.json 技能定义与注册执行器的数据驱动技能。</summary>
    public sealed class DataDrivenSkill : ISkill
    {
        readonly SkillDef _def;
        readonly SkillEffectExecutor _executor;

        public string Id { get; }
        public float Cooldown => _def.cooldown;
        public float CastRange => _def.castRange;
        public SkillDef Definition => _def;

        public DataDrivenSkill(string id, SkillDef def, SkillEffectExecutor executor)
        {
            Id = id;
            _def = def;
            _executor = executor;
        }

        public bool CanCast(UnitRuntime caster, GameClock clock)
        {
            if (caster != null && (caster.IsDead || caster.IsStunned(clock)))
                return false;
            return true;
        }

        public void Cast(in SkillCastContext ctx)
        {
            _executor?.Invoke(in ctx, _def);
        }
    }

    /// <summary>战斗中枢：索敌、伤害结算、阵营被动与 ISkill 技能派发（全数据驱动）。</summary>
    public class CombatSystem
    {
        public struct UnitBuffSnapshot
        {
            public int UnitId;
            public float Until;
            public float SpeedBonus;
            public float ReloadMultiplier;
            public float DamageMultiplier;
        }

        struct UnitBuffState
        {
            public float Until;
            public float SpeedBonus;
            public float ReloadMultiplier;
            public float DamageMultiplier;
        }

        readonly DataManager _data;
        readonly Func<int> _allocateUnitId;
        readonly Dictionary<int, UnitRuntime> _unitsById = new();
        readonly List<UnitRuntime> _aliveUnits = new();
        readonly Dictionary<int, FactionDef> _playerFactions = new();
        readonly Dictionary<int, SkillRuntime> _playerSkills = new();
        readonly Dictionary<string, ISkill> _skillRegistry = new();
        readonly Dictionary<string, SkillEffectExecutor> _skillExecutors = new();
        readonly Dictionary<int, UnitBuffState> _unitBuffs = new();
        readonly List<(int owner, string skillId, float castAt)> _skillCastLog = new();
        int _fallbackNextId = 1;

        public DeterministicRandom Rng { get; }
        public List<UnitRuntime> Units { get; } = new();
        public IReadOnlyList<UnitRuntime> AliveUnits => _aliveUnits;
        public IReadOnlyDictionary<string, ISkill> SkillRegistry => _skillRegistry;
        public IReadOnlyList<(int owner, string skillId, float castAt)> SkillCastLog => _skillCastLog;
        public IReadOnlyDictionary<int, FactionDef> PlayerFactions => _playerFactions;
        public IReadOnlyDictionary<int, SkillRuntime> PlayerSkills => _playerSkills;
        public int FallbackNextId => _fallbackNextId;

        public CombatSystem(DataManager data, DeterministicRandom rng, Func<int> allocateUnitId = null)
        {
            _data = data;
            Rng = rng;
            _allocateUnitId = allocateUnitId ?? (() => _fallbackNextId++);
            RegisterDefaultSkillExecutors();
            RegisterSkillsFromData();
        }

        void RegisterDefaultSkillExecutors()
        {
            _skillExecutors["fortify"] = ExecuteFortify;
            _skillExecutors["armor_boost"] = ExecuteArmorBoost;
            _skillExecutors["damage_aoe"] = ExecuteDamageAoe;
            _skillExecutors["stun"] = ExecuteStun;
            _skillExecutors["haste"] = ExecuteHaste;
            _skillExecutors["spawn"] = ExecuteSpawn;
            _skillExecutors["frenzy"] = ExecuteFrenzy;
        }

        void RegisterSkillsFromData()
        {
            if (_data?.Factions == null) return;
            foreach (var faction in _data.Factions.Values)
            {
                if (string.IsNullOrEmpty(faction.activeSkill) || faction.skill == null)
                    continue;
                if (string.IsNullOrEmpty(faction.skill.effectType))
                    continue;
                if (!_skillExecutors.TryGetValue(faction.skill.effectType, out var executor))
                    continue;
                RegisterSkill(new DataDrivenSkill(faction.activeSkill, faction.skill, executor));
            }
        }

        public void RegisterSkill(ISkill skill)
        {
            if (skill == null || string.IsNullOrEmpty(skill.Id)) return;
            _skillRegistry[skill.Id] = skill;
        }

        public UnitRuntime Spawn(string defId, int ownerId, Vector2 pos, float hpBonus = 0f)
        {
            var def = _data.Unit(defId);
            var u = new UnitRuntime(_allocateUnitId(), def, ownerId, pos, hpBonus);
            Units.Add(u);
            _aliveUnits.Add(u);
            _unitsById[u.Id] = u;
            EventBus.Publish(new UnitSpawned { UnitId = u.Id, OwnerId = ownerId, DefId = defId });
            return u;
        }

        /// <summary>
        /// 威胁值索敌：权重全部来自 gameplay.json，严禁硬编码魔法数字。
        /// </summary>
        public UnitRuntime SelectTarget(UnitRuntime self, float maxRange)
        {
            UnitRuntime best = null;
            float bestScore = float.MinValue;
            float maxRangeSq = maxRange * maxRange;
            var g = _data.Gameplay;

            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var other = _aliveUnits[i];
                if (other.IsDead || other.OwnerId == self.OwnerId) continue;
                if (IsUntargetable(other)) continue;
                var delta = other.Position - self.Position;
                var distSq = delta.sqrMagnitude;
                if (distSq > maxRangeSq) continue;

                float dist = Mathf.Sqrt(distSq);
                float score = 0f;

                if (other.TargetUnitId == self.Id) score += g.targetAttackingSelfWeight;

                var multOnMe = CounterMultiplier(other.Def, self.Def);
                score += multOnMe * g.targetCounterWeight;

                if (other.Def.ArmorType == ArmorType.Building) score -= g.targetBuildingPenalty;

                score -= dist;

                if (score > bestScore) { bestScore = score; best = other; }
            }
            return best;
        }

        /// <summary>classic_ra2：双方都声明红警2 弹头/护甲时按 counters.json classic_ra2 结算。GF-P1-08。</summary>
        public bool ClassicCountersEnabled { get; set; }

        /// <summary>classic_ra2 老兵晋升（GF-P1-14）；为 null 或未启用时倍率恒为 1。</summary>
        public VeterancySystem Veterancy { get; set; }
        /// <summary>classic_ra2 驻军（GF-P1-14）：驻军步兵不可被选为目标。</summary>
        public GarrisonSystem Garrison { get; set; }

        bool IsUntargetable(UnitRuntime u) =>
            (Garrison != null && Garrison.IsGarrisoned(u.Id)) ||
            (u.OwnerId < 0 && GarrisonSystem.IsGarrisonable(u));

        /// <summary>克制倍率：经典矩阵优先（仅 ClassicCountersEnabled 且双方数据齐全），否则旧 rifle/ap/he 矩阵。</summary>
        public float CounterMultiplier(UnitDef attacker, UnitDef victim)
        {
            if (ClassicCountersEnabled && _data.Counters.TryClassic(attacker.warhead, victim.ra2Armor, out var m))
                return m;
            return _data.Counters.Multiplier(attacker.Weapon, victim.ArmorType);
        }

        public float ComputeDamage(UnitRuntime attacker, UnitRuntime victim)
        {
            var mult = CounterMultiplier(attacker.Def, victim.Def);
            var raw = attacker.Def.damage * mult;

            if (victim.IsBuilding && victim.OwnerId >= 0 &&
                _playerFactions.TryGetValue(victim.OwnerId, out var victimFaction))
            {
                raw *= victimFaction.EffectiveBuildingDamageMultiplier;
            }

            return raw;
        }

        public float GetEffectiveSpeed(UnitRuntime unit, GameClock clock)
        {
            if (unit == null) return 0f;
            float baseSpeed = unit.CurrentSpeed(clock);
            if (baseSpeed <= 0f) return 0f;

            float mult = 1f;
            if (unit.OwnerId >= 0 && _playerFactions.TryGetValue(unit.OwnerId, out var faction))
                mult *= Mathf.Max(0.1f, 1f + faction.speedBonus);

            if (_unitBuffs.TryGetValue(unit.Id, out var buff) && clock.Now < buff.Until && buff.SpeedBonus != 0f)
                mult *= Mathf.Max(0.1f, 1f + buff.SpeedBonus);

            return baseSpeed * mult;
        }

        public float GetUnitDamageMultiplier(UnitRuntime attacker, GameClock clock)
        {
            float mult = 1f;
            if (attacker.OwnerId >= 0 && _playerFactions.TryGetValue(attacker.OwnerId, out var faction))
            {
                if (faction.lowHpThreshold > 0f && attacker.MaxHp > 0f &&
                    attacker.Hp / attacker.MaxHp < faction.lowHpThreshold)
                {
                    mult *= faction.EffectiveLowHpDamageMultiplier;
                }
            }

            if (_unitBuffs.TryGetValue(attacker.Id, out var buff) && clock.Now < buff.Until && buff.DamageMultiplier > 0f)
                mult *= buff.DamageMultiplier;

            if (Veterancy != null) mult *= Veterancy.DamageMultiplier(attacker);

            return mult;
        }

        public float GetUnitReloadMultiplier(UnitRuntime attacker, GameClock clock)
        {
            float mult = 1f;
            if (attacker.OwnerId >= 0 && _playerFactions.TryGetValue(attacker.OwnerId, out var faction))
                mult *= faction.EffectiveReloadMultiplier;

            if (_unitBuffs.TryGetValue(attacker.Id, out var buff) && clock.Now < buff.Until && buff.ReloadMultiplier > 0f)
                mult *= buff.ReloadMultiplier;

            if (Veterancy != null) mult *= Veterancy.ReloadMultiplier(attacker);

            return mult;
        }

        /// <summary>执行一次攻击（阵营被动与减伤系数全部来自数据表）</summary>
        public void PerformAttack(UnitRuntime attacker, UnitRuntime victim, GameClock clock)
        {
            if (attacker.IsDead || victim.IsDead) return;
            if (attacker.IsStunned(clock)) return;

            bool skipAttack = false;

            if (attacker.OwnerId >= 0 && _playerFactions.TryGetValue(attacker.OwnerId, out var atkFaction))
            {
                if (atkFaction.misfireChance > 0f && Rng.Roll(atkFaction.misfireChance))
                {
                    attacker.StunUntil = clock.Now + atkFaction.misfireStunDuration;
                    skipAttack = true;
                }
            }

            attacker.BeginAttack(clock);
            if (attacker.Def.attackInterval > 0f)
            {
                float reloadMult = GetUnitReloadMultiplier(attacker, clock);
                if (!Mathf.Approximately(reloadMult, 1f))
                    attacker.AttackCooldown = clock.Now + attacker.Def.attackInterval * reloadMult;
            }
            if (skipAttack) return;

            float amt = ComputeDamage(attacker, victim) * GetUnitDamageMultiplier(attacker, clock);
            float armorMult = _data.Gameplay.armorBoostDamageMultiplier;

            if (victim.HasArmorBoost(clock))
                amt *= armorMult;

            ApplyHitWithGrace(victim, amt, attacker.Id, clock);

            // 溅射：仅伤害射程内的非友军、非建筑单位
            if (attacker.Def.splash > 0f && _data.Gameplay.splashDamageRatio > 0f)
            {
                float splashSq = attacker.Def.splash * attacker.Def.splash;
                float splashRatio = _data.Gameplay.splashDamageRatio;
                for (int i = 0; i < _aliveUnits.Count; i++)
                {
                    var other = _aliveUnits[i];
                    if (other == victim || other.IsDead ||
                        other.OwnerId == attacker.OwnerId || other.IsBuilding || IsUntargetable(other))
                        continue;
                    if ((other.Position - victim.Position).sqrMagnitude > splashSq) continue;
                    var splashAmt = amt * splashRatio;
                    if (other.HasArmorBoost(clock)) splashAmt *= armorMult;
                    ApplyHitWithGrace(other, splashAmt, attacker.Id, clock);
                }
            }
        }

        void ApplyHitWithGrace(UnitRuntime victim, float amount, int killerId, GameClock clock)
        {
            if (Veterancy != null) amount *= Veterancy.ArmorMultiplier(victim);
            victim.ApplyDamage(amount);
            if (victim.IsDead)
            {
                Veterancy?.AwardKill(FindById(killerId), victim);
                EventBus.Publish(new UnitDied
                {
                    UnitId = victim.Id,
                    OwnerId = victim.OwnerId,
                    DefId = victim.DefId,
                    KillerId = killerId
                });
                return;
            }

            if (victim.OwnerId >= 0 && _playerFactions.TryGetValue(victim.OwnerId, out var victimFaction) &&
                victimFaction.hitGraceDuration > 0f)
            {
                victim.ArmorBoostUntil = Mathf.Max(victim.ArmorBoostUntil, clock.Now + victimFaction.hitGraceDuration);
            }
        }

        public void RegisterFactionPassive(int playerId, string factionId)
        {
            if (string.IsNullOrEmpty(factionId) || !_data.Factions.TryGetValue(factionId, out var faction))
                return;

            _playerFactions[playerId] = faction;

            if (!string.IsNullOrEmpty(faction.activeSkill) &&
                _skillRegistry.TryGetValue(faction.activeSkill, out var skill))
            {
                _playerSkills[playerId] = new SkillRuntime(skill);
            }
        }

        public SkillRuntime GetPlayerSkill(int playerId) =>
            _playerSkills.TryGetValue(playerId, out var rt) ? rt : null;

        public bool TriggerActiveSkill(int ownerId, Vector2 target, GameClock clock,
            int unitCap = int.MaxValue, float hpBonus = 0f)
        {
            if (!_playerSkills.TryGetValue(ownerId, out var runtime) || runtime.Skill == null)
                return false;
            if (!runtime.IsReady(clock))
                return false;

            var caster = FindPreferredCaster(ownerId);
            if (!runtime.Skill.CanCast(caster, clock))
                return false;

            if (runtime.Skill.CastRange > 0f)
            {
                if (!IsWithinCastRange(ownerId, target, runtime.Skill.CastRange))
                    return false;
            }

            if (runtime.Skill is DataDrivenSkill dds && dds.Definition.spawnCount > 0 &&
                CountAlive(ownerId) >= unitCap)
            {
                return false;
            }

            var ctx = new SkillCastContext(ownerId, caster, target, this, clock, hpBonus, unitCap);
            runtime.Skill.Cast(in ctx);
            runtime.Consume(clock);
            _skillCastLog.Add((ownerId, runtime.Skill.Id, clock.Now));
            return true;
        }

        UnitRuntime FindPreferredCaster(int ownerId)
        {
            UnitRuntime fallback = null;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId != ownerId) continue;
                if (u.DefId == "hq") return u;
                if (fallback == null) fallback = u;
            }
            return fallback;
        }

        bool IsWithinCastRange(int ownerId, Vector2 target, float castRange)
        {
            float rangeSq = castRange * castRange;
            bool hasFriendly = false;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId != ownerId) continue;
                hasFriendly = true;
                if ((u.Position - target).sqrMagnitude <= rangeSq)
                    return true;
            }
            return !hasFriendly ? false : false;
        }

        void ExecuteFortify(in SkillCastContext ctx, SkillDef def)
        {
            float radiusSq = def.radius * def.radius;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId != ctx.OwnerId) continue;
                if (def.radius > 0f && (u.Position - ctx.Target).sqrMagnitude > radiusSq) continue;
                u.ArmorBoostUntil = Mathf.Max(u.ArmorBoostUntil, ctx.Clock.Now + def.duration);
                if (u.IsBuilding && def.power > 0f)
                    u.Heal(u.MaxHp * def.power);
            }
        }

        void ExecuteArmorBoost(in SkillCastContext ctx, SkillDef def)
        {
            float radiusSq = def.radius * def.radius;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId != ctx.OwnerId) continue;
                if (def.radius > 0f && (u.Position - ctx.Target).sqrMagnitude > radiusSq) continue;
                u.ArmorBoostUntil = Mathf.Max(u.ArmorBoostUntil, ctx.Clock.Now + def.duration);
                if (def.power > 0f)
                    u.Heal(u.MaxHp * def.power);
            }
        }

        void ExecuteDamageAoe(in SkillCastContext ctx, SkillDef def)
        {
            bool backfired = def.backfireChance > 0f && Rng.Roll(def.backfireChance);
            bool hitEnemies = !backfired;
            float radiusSq = def.radius * def.radius;
            float armorMult = _data.Gameplay.armorBoostDamageMultiplier;

            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead) continue;
                bool sameOwner = u.OwnerId == ctx.OwnerId;
                if (hitEnemies ? sameOwner : !sameOwner) continue;
                if (def.radius > 0f && (u.Position - ctx.Target).sqrMagnitude > radiusSq) continue;

                float hit = def.power;
                if (u.HasArmorBoost(ctx.Clock)) hit *= armorMult;
                u.ApplyDamage(hit);
                if (u.IsDead)
                {
                    EventBus.Publish(new UnitDied
                    {
                        UnitId = u.Id,
                        OwnerId = u.OwnerId,
                        DefId = u.DefId,
                        KillerId = ctx.Caster?.Id ?? -1
                    });
                }
            }
        }

        void ExecuteStun(in SkillCastContext ctx, SkillDef def)
        {
            float radiusSq = def.radius * def.radius;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId == ctx.OwnerId) continue;
                if (def.radius > 0f && (u.Position - ctx.Target).sqrMagnitude > radiusSq) continue;
                u.StunUntil = Mathf.Max(u.StunUntil, ctx.Clock.Now + def.duration);
            }
        }

        void ExecuteHaste(in SkillCastContext ctx, SkillDef def)
        {
            float radiusSq = def.radius * def.radius;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId != ctx.OwnerId || u.IsBuilding) continue;
                if (def.radius > 0f && (u.Position - ctx.Target).sqrMagnitude > radiusSq) continue;
                _unitBuffs[u.Id] = new UnitBuffState
                {
                    Until = ctx.Clock.Now + def.duration,
                    SpeedBonus = def.power,
                    ReloadMultiplier = def.secondaryPower > 0f ? def.secondaryPower : 1f,
                    DamageMultiplier = 1f
                };
                u.AttackCooldown = Mathf.Min(u.AttackCooldown, ctx.Clock.Now);
            }
        }

        void ExecuteSpawn(in SkillCastContext ctx, SkillDef def)
        {
            if (string.IsNullOrEmpty(def.spawnDefId) || def.spawnCount <= 0) return;
            int alive = CountAlive(ctx.OwnerId);
            int toSpawn = Mathf.Min(def.spawnCount, Mathf.Max(0, ctx.UnitCap - alive));
            float spread = Mathf.Max(1f, def.radius * 0.5f);
            for (int i = 0; i < toSpawn; i++)
            {
                float angle = toSpawn > 1 ? (2f * Mathf.PI * i / toSpawn) : 0f;
                var offset = toSpawn > 1
                    ? new Vector2(Mathf.Cos(angle) * spread, Mathf.Sin(angle) * spread)
                    : Vector2.zero;
                Spawn(def.spawnDefId, ctx.OwnerId, ctx.Target + offset, ctx.HpBonus);
            }
        }

        void ExecuteFrenzy(in SkillCastContext ctx, SkillDef def)
        {
            float radiusSq = def.radius * def.radius;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead || u.OwnerId != ctx.OwnerId || u.IsBuilding) continue;
                if (def.radius > 0f && (u.Position - ctx.Target).sqrMagnitude > radiusSq) continue;
                _unitBuffs[u.Id] = new UnitBuffState
                {
                    Until = ctx.Clock.Now + def.duration,
                    SpeedBonus = def.secondaryPower,
                    ReloadMultiplier = 1f,
                    DamageMultiplier = 1f + def.power
                };
            }
        }

        public UnitRuntime FindById(int id) =>
            _unitsById.TryGetValue(id, out var u) ? u : null;

        public int CountAlive(int ownerId, bool includeBuildings = false)
        {
            int n = 0;
            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var u = _aliveUnits[i];
                if (u.IsDead) continue;
                if (u.OwnerId != ownerId) continue;
                if (!includeBuildings && u.IsBuilding) continue;
                n++;
            }
            return n;
        }

        /// <summary>
        /// 清理活跃索引中的已死亡单位，保留 Units 列表顺序以保障 WorldChecksum 确定性。
        /// </summary>
        public void SweepDead(Action<int> onDead = null)
        {
            int write = 0;
            for (int read = 0; read < _aliveUnits.Count; read++)
            {
                var u = _aliveUnits[read];
                if (u.IsDead)
                {
                    _unitBuffs.Remove(u.Id);
                    onDead?.Invoke(u.Id);
                    continue;
                }
                if (write != read) _aliveUnits[write] = u;
                write++;
            }
            if (write < _aliveUnits.Count)
                _aliveUnits.RemoveRange(write, _aliveUnits.Count - write);
        }

        /// <summary>导出当前生效/记录的单位 Buff 快照列表（按 unitId 升序）。</summary>
        public void CopyUnitBuffs(List<UnitBuffSnapshot> output)
        {
            if (output == null) return;
            output.Clear();
            foreach (var pair in _unitBuffs)
            {
                output.Add(new UnitBuffSnapshot
                {
                    UnitId = pair.Key,
                    Until = pair.Value.Until,
                    SpeedBonus = pair.Value.SpeedBonus,
                    ReloadMultiplier = pair.Value.ReloadMultiplier,
                    DamageMultiplier = pair.Value.DamageMultiplier
                });
            }
            output.Sort((a, b) => a.UnitId.CompareTo(b.UnitId));
        }

        /// <summary>快照重建前清空所有可变战斗状态。</summary>
        public void ClearForRestore(int fallbackNextId)
        {
            Units.Clear();
            _aliveUnits.Clear();
            _unitsById.Clear();
            _playerFactions.Clear();
            _playerSkills.Clear();
            _unitBuffs.Clear();
            _skillCastLog.Clear();
            _fallbackNextId = fallbackNextId;
        }

        /// <summary>快照恢复专用：按列表原序插入单位并重建索引（不触发事件总线）。</summary>
        public void RestoreUnit(UnitRuntime unit)
        {
            if (unit == null) return;
            Units.Add(unit);
            _unitsById[unit.Id] = unit;
            if (!unit.IsDead)
                _aliveUnits.Add(unit);
        }

        /// <summary>快照恢复专用：重建玩家阵营被动与主动技能冷却时间。</summary>
        public void RestoreFactionAndSkill(int playerId, string factionId, string skillId, float readyAt)
        {
            if (!string.IsNullOrEmpty(factionId) && _data.Factions.TryGetValue(factionId, out var faction))
                _playerFactions[playerId] = faction;

            if (!string.IsNullOrEmpty(skillId) && _skillRegistry.TryGetValue(skillId, out var skill))
            {
                _playerSkills[playerId] = new SkillRuntime(skill) { ReadyAt = readyAt };
            }
        }

        /// <summary>快照恢复专用：写入单位技能增益。</summary>
        public void RestoreUnitBuff(in UnitBuffSnapshot buff)
        {
            _unitBuffs[buff.UnitId] = new UnitBuffState
            {
                Until = buff.Until,
                SpeedBonus = buff.SpeedBonus,
                ReloadMultiplier = buff.ReloadMultiplier,
                DamageMultiplier = buff.DamageMultiplier
            };
        }

        /// <summary>快照恢复专用：写入技能释放日志。</summary>
        public void RestoreSkillCastLogEntry(int owner, string skillId, float castAt) =>
            _skillCastLog.Add((owner, skillId, castAt));
    }
}
