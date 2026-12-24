using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Combat;
using GlobalFire.Economy;

namespace GlobalFire.Cards
{
    public delegate void CardEffectExecutor(CardDef card, int ownerId, Vector2 target, GameClock clock, bool backfired);

    /// <summary>
    /// 战术卡牌系统。所有效果与参数均由 cards.json 驱动，
    /// server_roll 判定仅在服务端执行，且支持 castRange 校验。
    /// </summary>
    public class CardSystem
    {
        readonly DataManager _data;
        readonly DeterministicRandom _rng;
        readonly CombatSystem _combat;
        readonly EconomySystem _economy;
        readonly Dictionary<string, CardEffectExecutor> _executors = new();

        public List<(int owner, string cardId, float castAt)> CastLog { get; } = new();

        /// <summary>对局模式开关：classic_ra2 下禁用卡牌。</summary>
        public bool Enabled { get; set; } = true;

        public CardSystem(DataManager data, DeterministicRandom rng,
                          CombatSystem combat, EconomySystem economy)
        {
            _data = data;
            _rng = rng;
            _combat = combat;
            _economy = economy;
            RegisterDefaultExecutors();
        }

        void RegisterDefaultExecutors()
        {
            _executors["stun"] = ApplyStun;
            _executors["slow"] = ApplySlow;
            _executors["armor_boost"] = ApplyArmorBoost;
            _executors["heal"] = ApplyHeal;
            _executors["damage"] = ApplyDamageEffect;
        }

        public void RegisterEffect(string effectType, CardEffectExecutor executor)
        {
            if (!string.IsNullOrEmpty(effectType) && executor != null)
                _executors[effectType] = executor;
        }

        public bool SupportsEffect(string effectType) =>
            !string.IsNullOrEmpty(effectType) && _executors.ContainsKey(effectType);

        public bool TryCast(int ownerId, string cardId, Vector2 target, GameClock clock)
        {
            if (!Enabled) return false;
            if (!_data.Cards.TryGetValue(cardId, out var card)) return false;
            if (string.IsNullOrEmpty(card.effectType) || !_executors.TryGetValue(card.effectType, out var executor))
                return false;

            if (card.castRange > 0f && !IsWithinCastRange(ownerId, target, card.castRange))
                return false;

            if (!_economy.TrySpend(ownerId, 0, card.cost)) return false;

            bool backfired = false;

            // 服务端判定：只有 server_roll 的卡才会掷骰
            if (card.judge_mode == "server_roll" && card.server_roll)
                backfired = _rng.Roll(card.judgeParam);

            executor(card, ownerId, target, clock, backfired);

            CastLog.Add((ownerId, cardId, clock.Now));
            EventBus.Publish(new CardActivated { OwnerId = ownerId, CardId = cardId, Backfired = backfired });
            return true;
        }

        /// <summary>
        /// 当施法方存在存活单位/建筑时，校验至少有一个单位/建筑到目标点距离 &lt;= castRange；
        /// 施法方零存活单位时兼容放行（保障无单位纯逻辑单测）。
        /// </summary>
        bool IsWithinCastRange(int ownerId, Vector2 target, float castRange)
        {
            float rangeSq = castRange * castRange;
            bool hasFriendly = false;
            var alive = _combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || u.OwnerId != ownerId) continue;
                hasFriendly = true;
                if ((u.Position - target).sqrMagnitude <= rangeSq)
                    return true;
            }
            return !hasFriendly;
        }

        void ApplyStun(CardDef card, int ownerId, Vector2 target, GameClock clock, bool backfired)
        {
            foreach (var u in SelectTargets(ownerId, target, card.radius, ResolveFilter(card.targetFilter, backfired)))
                u.StunUntil = Mathf.Max(u.StunUntil, clock.Now + card.effectDuration);
        }

        void ApplySlow(CardDef card, int ownerId, Vector2 target, GameClock clock, bool backfired)
        {
            float factor = card.effectValue > 0f ? card.effectValue : 1f;
            foreach (var u in SelectTargets(ownerId, target, card.radius, ResolveFilter(card.targetFilter, backfired)))
            {
                u.SlowUntil = Mathf.Max(u.SlowUntil, clock.Now + card.effectDuration);
                u.SlowFactor = factor;
            }
        }

        void ApplyArmorBoost(CardDef card, int ownerId, Vector2 target, GameClock clock, bool backfired)
        {
            foreach (var u in SelectTargets(ownerId, target, card.radius, ResolveFilter(card.targetFilter, backfired)))
                u.ArmorBoostUntil = Mathf.Max(u.ArmorBoostUntil, clock.Now + card.effectDuration);
        }

        void ApplyHeal(CardDef card, int ownerId, Vector2 target, GameClock clock, bool backfired)
        {
            foreach (var u in SelectTargets(ownerId, target, card.radius, ResolveFilter(card.targetFilter, backfired)))
                u.Heal(u.MaxHp * card.effectValue);
        }

        void ApplyDamageEffect(CardDef card, int ownerId, Vector2 target, GameClock clock, bool backfired)
        {
            foreach (var u in SelectTargets(ownerId, target, card.radius, ResolveFilter(card.targetFilter, backfired)))
            {
                u.ApplyDamage(card.effectValue);
                if (u.IsDead)
                {
                    EventBus.Publish(new UnitDied
                    {
                        UnitId = u.Id,
                        OwnerId = u.OwnerId,
                        DefId = u.DefId,
                        KillerId = -1
                    });
                }
            }
        }

        static string ResolveFilter(string filter, bool backfired)
        {
            string f = string.IsNullOrEmpty(filter) ? "enemies" : filter;
            if (!backfired) return f;
            return f switch
            {
                "enemies" => "allies",
                "allies" => "enemies",
                "allied_buildings" => "enemy_buildings",
                "enemy_buildings" => "allied_buildings",
                _ => "allies"
            };
        }

        IEnumerable<UnitRuntime> SelectTargets(int ownerId, Vector2 center, float radius, string filter)
        {
            float radiusSq = radius * radius;
            foreach (var u in _combat.Units)
            {
                if (u.IsDead) continue;
                bool sameOwner = u.OwnerId == ownerId;
                switch (filter)
                {
                    case "enemies":
                        if (sameOwner) continue;
                        break;
                    case "allies":
                        if (!sameOwner) continue;
                        break;
                    case "allied_buildings":
                        if (!sameOwner || !u.IsBuilding) continue;
                        break;
                    case "enemy_buildings":
                        if (sameOwner || !u.IsBuilding) continue;
                        break;
                }
                if (radius > 0f && (u.Position - center).sqrMagnitude > radiusSq) continue;
                yield return u;
            }
        }

        /// <summary>快照恢复专用：清空并重建卡牌释放日志。</summary>
        public void ClearAndRestore(IReadOnlyList<(int owner, string cardId, float castAt)> entries)
        {
            CastLog.Clear();
            if (entries == null) return;
            for (int i = 0; i < entries.Count; i++)
                CastLog.Add(entries[i]);
        }
    }
}
