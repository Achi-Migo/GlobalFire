using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Combat;

namespace GlobalFire.Intel
{
    /// <summary>
    /// 情报黑市。文档约束：概率判定与内容生成完全服务端化。
    /// 本类的所有 Random 调用都代表“服务器权威”逻辑；客户端不得持有同类逻辑。
    /// </summary>
    public class IntelSystem
    {
        readonly DataManager _data;
        readonly DeterministicRandom _rng;   // 服务端随机源
        readonly CombatSystem _combat;

        public class IntelPackage
        {
            public int OwnerId;
            public string CardId;
            public int Tier;
            public bool IsFake;
            public List<IntelContact> Contacts = new();
            public float ExpiresAt;
            public ulong PayloadHash;
        }

        public class IntelContact
        {
            public int UnitId;
            public Vector2 ReportedPosition;
            public string ReportedDefId;
            public bool IsReal;
        }

        public List<IntelPackage> Issued { get; } = new();

        /// <summary>情报档位：0=基础 1=高级 2=终极</summary>
        static readonly string[] TierCards = { "heat_scan", "spy_satellite", "god_view" };

        public static int TierForCard(string cardId) => cardId switch
        {
            "heat_scan" => 0,
            "spy_satellite" => 1,
            "god_view" => 2,
            _ => -1
        };

        public static bool VerifySignature(IntelPackage pkg) =>
            pkg != null && Hash(pkg) == pkg.PayloadHash;

        public IntelSystem(DataManager data, DeterministicRandom serverRng, CombatSystem combat)
        {
            _data = data;
            _rng = serverRng;
            _combat = combat;
        }

        public bool TryPurchase(int ownerId, string cardId, Economy.EconomySystem economy, GameClock clock)
        {
            int tier = TierForCard(cardId);
            if (tier < 0 || !_data.Cards.TryGetValue(cardId, out var card)) return false;
            if (!economy.TrySpend(ownerId, 0, card.cost)) return false;
            return Purchase(ownerId, tier, clock) != null;
        }

        /// <summary>
        /// 服务端执行：判定真假 → 生成情报内容 → 下发。
        /// 客户端唯一能做的，是播放动画并展示这里返回的数据。
        /// </summary>
        public IntelPackage Purchase(int ownerId, int tier, GameClock clock)
        {
            if (tier < 0 || tier >= TierCards.Length) return null;

            var card = _data.Card(TierCards[tier]);
            if (card.judge_mode != "server_roll")
                throw new System.InvalidOperationException($"情报卡 {card.id} 必须是 server_roll 判定");

            // 服务端 roll：这是唯一允许的随机判定点
            var isFake = _rng.Roll(card.judgeParam);

            var pkg = new IntelPackage
            {
                OwnerId = ownerId,
                CardId = card.id,
                Tier = tier,
                IsFake = isFake,
                ExpiresAt = clock.Now + DurationFor(tier)
            };

            var enemies = new List<UnitRuntime>();
            foreach (var u in _combat.Units)
                if (!u.IsDead && u.OwnerId != ownerId && u.OwnerId >= 0) enemies.Add(u);

            foreach (var e in enemies)
            {
                if (pkg.IsFake)
                {
                    // 服务端故意下发过期/错误位置，客户端无权自行生成
                    var offset = new Vector2(
                        _rng.NextInt(-12, 12),
                        _rng.NextInt(-12, 12));
                    pkg.Contacts.Add(new IntelContact
                    {
                        UnitId = e.Id,
                        ReportedPosition = e.Position + offset,
                        ReportedDefId = _rng.Roll(0.5f) ? "rifle" : e.DefId,
                        IsReal = false
                    });
                }
                else
                {
                    pkg.Contacts.Add(new IntelContact
                    {
                        UnitId = e.Id,
                        ReportedPosition = e.Position,
                        ReportedDefId = e.DefId,
                        IsReal = true
                    });
                }
            }

            // 内容签名：防止中途篡改
            pkg.PayloadHash = Hash(pkg);
            Issued.Add(pkg);

            EventBus.Publish(new IntelPurchased
            {
                OwnerId = ownerId,
                CardId = card.id,
                IsFake = isFake,
                Tier = tier
            });

            return pkg;
        }

        float DurationFor(int tier) => tier switch { 0 => 10f, 1 => 15f, _ => 20f };

        public static ulong Hash(IntelPackage p)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                void Mix(ulong v) { h = (h ^ v) * 1099511628211UL; }

                Mix((ulong)p.OwnerId);
                Mix((ulong)p.Tier);
                Mix(p.IsFake ? 1UL : 0UL);
                foreach (var c in p.Contacts)
                {
                    Mix((ulong)c.UnitId);
                    Mix((ulong)(int)(c.ReportedPosition.x * 1000));
                    Mix((ulong)(int)(c.ReportedPosition.y * 1000));
                }
                return h;
            }
        }
    }
}
