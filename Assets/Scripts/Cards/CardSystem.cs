using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Combat;
using GlobalFire.Economy;

namespace GlobalFire.Cards
{
    /// <summary>
    /// 战术卡牌系统。所有 judge_mode=server_roll 的判定在服务端执行。
    /// </summary>
    public class CardSystem
    {
        readonly DataManager _data;
        readonly DeterministicRandom _rng;
        readonly CombatSystem _combat;
        readonly EconomySystem _economy;

        public List<(int owner, string cardId, float castAt)> CastLog { get; } = new();

        public CardSystem(DataManager data, DeterministicRandom rng,
                          CombatSystem combat, EconomySystem economy)
        {
            _data = data;
            _rng = rng;
            _combat = combat;
            _economy = economy;
        }

        public bool TryCast(int ownerId, string cardId, Vector2 target, GameClock clock)
        {
            if (!_data.Cards.TryGetValue(cardId, out var card)) return false;
            if (!_economy.TrySpend(ownerId, 0, card.cost)) return false;

            bool backfired = false;

            // 服务端判定：只有 server_roll 的卡才会掷骰
            if (card.judge_mode == "server_roll" && card.server_roll)
                backfired = _rng.Roll(card.judgeParam);

            switch (card.id)
            {
                case "french_salute":
                    foreach (var u in UnitsIn(ownerId, target, card.radius, enemies: true))
                        u.StunUntil = clock.Now + 2f;
                    break;

                case "pasta_slip":
                    foreach (var u in UnitsIn(ownerId, target, card.radius, enemies: true))
                    {
                        u.SlowUntil = clock.Now + 3f;
                        u.SlowFactor = 0.4f;
                    }
                    break;

                case "tea_time":
                    foreach (var u in UnitsIn(ownerId, target, card.radius, enemies: false))
                        u.ArmorBoostUntil = Mathf.Max(u.ArmorBoostUntil, clock.Now + 4f);
                    break;

                case "emergency_repair":
                    foreach (var u in UnitsIn(ownerId, target, card.radius, enemies: false))
                        if (u.IsBuilding) u.Heal(u.MaxHp * 0.4f);
                    break;

                case "mis_fire":
                    // backfired=true 时误伤己方
                    var affected = UnitsIn(ownerId, target, card.radius, enemies: !backfired);
                    foreach (var u in affected) u.ApplyDamage(180f);
                    break;
            }

            CastLog.Add((ownerId, cardId, clock.Now));
            EventBus.Publish(new CardActivated { OwnerId = ownerId, CardId = cardId, Backfired = backfired });
            return true;
        }

        IEnumerable<UnitRuntime> UnitsIn(int ownerId, Vector2 center, float radius, bool enemies)
        {
            foreach (var u in _combat.Units)
            {
                if (u.IsDead) continue;
                var sameOwner = u.OwnerId == ownerId;
                if (enemies ? sameOwner : !sameOwner) continue;
                if (radius > 0f && (u.Position - center).magnitude > radius) continue;
                yield return u;
            }
        }
    }
}
