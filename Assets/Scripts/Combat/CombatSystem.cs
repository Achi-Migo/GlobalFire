using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Combat
{
    /// <summary>所有主动技能必须实现该接口。新增国家技能只需新建类，不改底层战斗逻辑。</summary>
    public interface ISkill
    {
        string Id { get; }
        float Cooldown { get; }
        float CastRange { get; }
        bool CanCast(UnitRuntime caster, GameClock clock);
        void Cast(UnitRuntime caster, Vector2 target, CombatSystem combat);
    }

    public class SkillRuntime
    {
        public ISkill Skill;
        public float ReadyAt;
        public SkillRuntime(ISkill skill) { Skill = skill; }
        public bool IsReady(GameClock clock) => clock.Now >= ReadyAt;
        public void Consume(GameClock clock) => ReadyAt = clock.Now + Skill.Cooldown;
    }

    /// <summary>战斗中枢：索敌、伤害结算、技能派发</summary>
    public class CombatSystem
    {
        readonly DataManager _data;
        readonly Func<int> _allocateUnitId;
        readonly Dictionary<int, UnitRuntime> _unitsById = new();
        readonly List<UnitRuntime> _aliveUnits = new();
        int _fallbackNextId = 1;

        public DeterministicRandom Rng { get; }
        public List<UnitRuntime> Units { get; } = new();
        public IReadOnlyList<UnitRuntime> AliveUnits => _aliveUnits;
        public int TickCount => _tick;

        int _tick;

        public CombatSystem(DataManager data, DeterministicRandom rng, Func<int> allocateUnitId = null)
        {
            _data = data;
            Rng = rng;
            _allocateUnitId = allocateUnitId ?? (() => _fallbackNextId++);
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
        /// 威胁值索敌：优先攻击正在攻击自己的敌人，其次攻击克制自己的敌人，
        /// 最后按距离。
        /// </summary>
        public UnitRuntime SelectTarget(UnitRuntime self, float maxRange)
        {
            UnitRuntime best = null;
            float bestScore = float.MinValue;
            float maxRangeSq = maxRange * maxRange;

            for (int i = 0; i < _aliveUnits.Count; i++)
            {
                var other = _aliveUnits[i];
                if (other.IsDead || other.OwnerId == self.OwnerId) continue;
                var delta = other.Position - self.Position;
                var distSq = delta.sqrMagnitude;
                if (distSq > maxRangeSq) continue;

                float dist = Mathf.Sqrt(distSq);
                float score = 0f;

                // 1. 正在攻击自己
                if (other.TargetUnitId == self.Id) score += 100f;

                // 2. 克制自己（对方的武器对自己的护甲倍率高）
                var multOnMe = _data.Counters.Multiplier(other.Def.Weapon, self.Def.ArmorType);
                score += multOnMe * 30f;

                // 3. 建筑优先级降低
                if (other.Def.ArmorType == ArmorType.Building) score -= 20f;

                // 4. 距离加权
                score -= dist;

                if (score > bestScore) { bestScore = score; best = other; }
            }
            return best;
        }

        public float ComputeDamage(UnitRuntime attacker, UnitRuntime victim)
        {
            var mult = _data.Counters.Multiplier(attacker.Def.Weapon, victim.Def.ArmorType);
            var raw = attacker.Def.damage * mult;

            // 溅射结算（建筑不吃溅射扩散，只吃本体）
            return raw;
        }

        /// <summary>执行一次攻击（含意大利故障与日本玉碎等阵营被动）</summary>
        public void PerformAttack(UnitRuntime attacker, UnitRuntime victim, GameClock clock)
        {
            if (attacker.IsDead || victim.IsDead) return;

            bool skipAttack = false;

            // 意大利被动：8% 概率卡壳
            if (attacker.OwnerId >= 0 && _italianPlayers.Contains(attacker.OwnerId))
            {
                if (Rng.Roll(0.08f))
                {
                    attacker.StunUntil = clock.Now + 1.5f;
                    skipAttack = true;
                }
            }

            attacker.BeginAttack(clock);
            if (skipAttack) return;

            float damage = ComputeDamage(attacker, victim);

            // 日本玉碎：生命低于 20% 时伤害 +30%
            if (attacker.OwnerId >= 0 && _banzaiPlayers.Contains(attacker.OwnerId) &&
                attacker.Hp / attacker.MaxHp < 0.2f)
                damage *= 1.3f;

            // 红茶时间：护甲临时提升，受伤 -35%
            if (victim.HasArmorBoost(clock))
                damage *= 0.65f;

            victim.ApplyDamage(damage);

            // 溅射：仅伤害射程内的非友军、非建筑单位
            if (attacker.Def.splash > 0f)
            {
                float splashSq = attacker.Def.splash * attacker.Def.splash;
                for (int i = 0; i < _aliveUnits.Count; i++)
                {
                    var other = _aliveUnits[i];
                    if (other == victim || other.IsDead ||
                        other.OwnerId == attacker.OwnerId || other.IsBuilding)
                        continue;
                    if ((other.Position - victim.Position).sqrMagnitude > splashSq) continue;
                    var splashDmg = damage * 0.35f;
                    if (other.HasArmorBoost(clock)) splashDmg *= 0.65f;
                    other.ApplyDamage(splashDmg);
                    if (other.IsDead)
                    {
                        EventBus.Publish(new UnitDied
                        {
                            UnitId = other.Id,
                            OwnerId = other.OwnerId,
                            DefId = other.DefId,
                            KillerId = attacker.Id
                        });
                    }
                }
            }

            if (victim.IsDead)
            {
                EventBus.Publish(new UnitDied
                {
                    UnitId = victim.Id,
                    OwnerId = victim.OwnerId,
                    DefId = victim.DefId,
                    KillerId = attacker.Id
                });
            }
        }

        readonly HashSet<int> _italianPlayers = new();
        readonly HashSet<int> _banzaiPlayers = new();

        public void RegisterFactionPassive(int playerId, string factionId)
        {
            if (factionId == "italy") _italianPlayers.Add(playerId);
            if (factionId == "japan") _banzaiPlayers.Add(playerId);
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
                    onDead?.Invoke(u.Id);
                    continue;
                }
                if (write != read) _aliveUnits[write] = u;
                write++;
            }
            if (write < _aliveUnits.Count)
                _aliveUnits.RemoveRange(write, _aliveUnits.Count - write);
        }
    }
}
