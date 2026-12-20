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
        public DeterministicRandom Rng { get; }
        public List<UnitRuntime> Units { get; } = new();
        public int TickCount => _tick;

        int _tick;

        public CombatSystem(DataManager data, DeterministicRandom rng)
        {
            _data = data;
            Rng = rng;
        }

        public UnitRuntime Spawn(string defId, int ownerId, Vector2 pos, float hpBonus = 0f)
        {
            var def = _data.Unit(defId);
            var u = new UnitRuntime(def, ownerId, pos, hpBonus);
            Units.Add(u);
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

            foreach (var other in Units)
            {
                if (other.IsDead || other.OwnerId == self.OwnerId) continue;
                var dist = (other.Position - self.Position).magnitude;
                if (dist > maxRange) continue;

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

            float chanceCheck = 0f;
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

            // 溅射
            if (attacker.Def.splash > 0f)
            {
                foreach (var other in Units)
                {
                    if (other == victim || other.IsDead) continue;
                    if ((other.Position - victim.Position).magnitude > attacker.Def.splash) continue;
                    var splashDmg = damage * 0.35f;
                    if (other.HasArmorBoost(clock)) splashDmg *= 0.65f;
                    other.ApplyDamage(splashDmg);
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

        public UnitRuntime FindById(int id)
        {
            foreach (var u in Units)
                if (u.Id == id) return u;
            return null;
        }

        public int CountAlive(int ownerId, bool includeBuildings = false)
        {
            int n = 0;
            foreach (var u in Units)
            {
                if (u.IsDead) continue;
                if (u.OwnerId != ownerId) continue;
                if (!includeBuildings && u.IsBuilding) continue;
                n++;
            }
            return n;
        }
    }
}
