using System.Collections.Generic;
using System.Runtime.InteropServices;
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
        static DataManager _latestData;

        readonly DataManager _data;
        readonly DeterministicRandom _rng;   // 服务端随机源
        readonly CombatSystem _combat;

        /// <summary>对局模式开关：classic_ra2 下禁用情报购买/伪造。</summary>
        public bool Enabled { get; set; } = true;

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

        public static int TierForCard(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return -1;
            var dm = DataManager.Instance ?? DataManager.LatestValid ?? _latestData;
            if (dm != null && dm.Cards.TryGetValue(cardId, out var c) && c.type == "intel")
                return c.intelTier;
            return -1;
        }

        public static bool VerifySignature(IntelPackage pkg) =>
            pkg != null && Hash(pkg) == pkg.PayloadHash;

        public IntelSystem(DataManager data, DeterministicRandom serverRng, CombatSystem combat)
        {
            _data = data;
            if (data != null) _latestData = data;
            _rng = serverRng;
            _combat = combat;
        }

        public int TierFor(string cardId)
        {
            if (string.IsNullOrEmpty(cardId)) return -1;
            if (_data != null && _data.Cards.TryGetValue(cardId, out var c) && c.type == "intel")
                return c.intelTier;
            return -1;
        }

        CardDef FindCardForTier(int tier)
        {
            if (_data?.Cards == null || tier < 0) return null;
            foreach (var c in _data.Cards.Values)
            {
                if (c.type == "intel" && c.intelTier == tier)
                    return c;
            }
            return null;
        }

        public bool TryPurchase(int ownerId, string cardId, Economy.EconomySystem economy, GameClock clock)
            => TryPurchase(ownerId, cardId, economy, clock, null);

        public bool TryPurchase(int ownerId, string cardId, Economy.EconomySystem economy, GameClock clock, Vector2? scanCenter)
        {
            if (!Enabled) return false;
            int tier = TierFor(cardId);
            if (tier < 0 || !_data.Cards.TryGetValue(cardId, out var card)) return false;
            if (!economy.TrySpend(ownerId, 0, card.cost)) return false;
            return PurchaseInternal(ownerId, tier, clock, scanCenter) != null;
        }

        /// <summary>
        /// 服务端执行：判定真假 → 按数据表梯度过滤/生成情报内容 → 签名下发。
        /// 客户端唯一能做的，是播放动画并展示这里返回的数据。
        /// </summary>
        public IntelPackage Purchase(int ownerId, int tier, GameClock clock)
            => PurchaseInternal(ownerId, tier, clock, null);

        public IntelPackage Purchase(int ownerId, int tier, GameClock clock, Vector2 scanCenter)
            => PurchaseInternal(ownerId, tier, clock, scanCenter);

        IntelPackage PurchaseInternal(int ownerId, int tier, GameClock clock, Vector2? explicitCenter)
        {
            if (!Enabled) return null;
            PruneExpired(clock);

            var card = FindCardForTier(tier);
            if (card == null) return null;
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
                ExpiresAt = clock.Now + card.effectDuration
            };

            Vector2 center = explicitCenter ?? ResolveDefaultScanCenter(ownerId);
            bool limitRadius = card.intelRadius > 0f;
            float radiusSq = card.intelRadius * card.intelRadius;
            int offsetBound = Mathf.Max(1, Mathf.RoundToInt(card.intelFakeOffset));
            float swapChance = _data.Gameplay.intelFakeTypeSwapChance;
            string fakeDefId = string.IsNullOrEmpty(_data.Gameplay.intelFakeDefId)
                ? card.id : _data.Gameplay.intelFakeDefId;
            string maskedDefId = string.IsNullOrEmpty(_data.Gameplay.intelMaskedDefId)
                ? "unknown" : _data.Gameplay.intelMaskedDefId;

            var enemies = new List<UnitRuntime>();
            foreach (var u in _combat.Units)
            {
                if (u.IsDead || u.OwnerId == ownerId || u.OwnerId < 0) continue;
                if (limitRadius && (u.Position - center).sqrMagnitude > radiusSq) continue;
                enemies.Add(u);
            }

            foreach (var e in enemies)
            {
                if (pkg.IsFake)
                {
                    // 服务端故意下发错误位置与伪造兵种，客户端无权自行生成
                    var offset = new Vector2(
                        _rng.NextInt(-offsetBound, offsetBound),
                        _rng.NextInt(-offsetBound, offsetBound));
                    if (offset.sqrMagnitude < 1f)
                        offset = new Vector2(offsetBound, 0f);
                    pkg.Contacts.Add(new IntelContact
                    {
                        UnitId = e.Id,
                        ReportedPosition = e.Position + offset,
                        ReportedDefId = _rng.Roll(swapChance) ? fakeDefId : e.DefId,
                        IsReal = false
                    });
                }
                else
                {
                    pkg.Contacts.Add(new IntelContact
                    {
                        UnitId = e.Id,
                        ReportedPosition = e.Position,
                        ReportedDefId = card.intelRevealType ? e.DefId : maskedDefId,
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

        Vector2 ResolveDefaultScanCenter(int ownerId)
        {
            Vector2 sum = Vector2.zero;
            int count = 0;
            var alive = _combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u.IsDead || u.OwnerId != ownerId) continue;
                sum += u.Position;
                count++;
            }
            return count > 0 ? sum / count : Vector2.zero;
        }

        /// <summary>定期清理已过期情报记录，防止内存与签名遍历无限膨胀。</summary>
        public int PruneExpired(GameClock clock)
        {
            if (clock == null || Issued.Count == 0) return 0;
            int removed = 0;
            for (int i = Issued.Count - 1; i >= 0; i--)
            {
                if (Issued[i].ExpiresAt <= clock.Now)
                {
                    Issued.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        /// <summary>快照恢复专用：清空并写入历史下发情报列表。</summary>
        public void ClearAndRestore(IReadOnlyList<IntelPackage> packages)
        {
            Issued.Clear();
            if (packages == null) return;
            for (int i = 0; i < packages.Count; i++)
            {
                var src = packages[i];
                if (src == null) continue;
                var copy = new IntelPackage
                {
                    OwnerId = src.OwnerId,
                    CardId = src.CardId,
                    Tier = src.Tier,
                    IsFake = src.IsFake,
                    ExpiresAt = src.ExpiresAt,
                    PayloadHash = src.PayloadHash
                };
                if (src.Contacts != null)
                {
                    for (int j = 0; j < src.Contacts.Count; j++)
                    {
                        var c = src.Contacts[j];
                        copy.Contacts.Add(new IntelContact
                        {
                            UnitId = c.UnitId,
                            ReportedPosition = c.ReportedPosition,
                            ReportedDefId = c.ReportedDefId,
                            IsReal = c.IsReal
                        });
                    }
                }
                Issued.Add(copy);
            }
        }

        public static ulong Hash(IntelPackage p)
        {
            unchecked
            {
                ulong h = 14695981039346656037UL;
                void Mix(ulong v) { h = (h ^ v) * 1099511628211UL; }
                void MixString(string s)
                {
                    if (s == null) { Mix(0xFFFFFFFFUL); return; }
                    Mix((ulong)s.Length);
                    for (int i = 0; i < s.Length; i++) Mix(s[i]);
                }

                Mix((ulong)p.OwnerId);
                MixString(p.CardId);
                Mix((ulong)p.Tier);
                Mix(p.IsFake ? 1UL : 0UL);
                Mix(FloatBits.Reinterpret(p.ExpiresAt));
                Mix((ulong)p.Contacts.Count);
                foreach (var c in p.Contacts)
                {
                    Mix((ulong)c.UnitId);
                    Mix((ulong)(int)(c.ReportedPosition.x * 1000));
                    Mix((ulong)(int)(c.ReportedPosition.y * 1000));
                    MixString(c.ReportedDefId);
                    Mix(c.IsReal ? 1UL : 0UL);
                }
                return h;
            }
        }

        [StructLayout(LayoutKind.Explicit)]
        struct FloatBits
        {
            [FieldOffset(0)] float _f;
            [FieldOffset(0)] uint _u;

            public static uint Reinterpret(float f) => new FloatBits { _f = f }._u;
        }
    }
}
