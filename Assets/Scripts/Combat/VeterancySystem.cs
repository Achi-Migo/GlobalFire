using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Combat
{
    /// <summary>老兵等级：新兵 / 老兵 / 精英。GF-P1-14。</summary>
    public enum VeterancyRank { Rookie = 0, Veteran = 1, Elite = 2 }

    /// <summary>单位晋升事件（供 EVA/音效接线使用）。</summary>
    public struct UnitPromoted { public int UnitId; public int OwnerId; public VeterancyRank Rank; }

    /// <summary>
    /// classic_ra2 老兵晋升与碾压（GF-P1-14）。
    /// 经验 = 击杀目标造价累计；经验 ≥ 自身造价 × veteranXpRatio / eliteXpRatio 即晋升为老兵 / 精英。
    /// 老兵/精英提升伤害、降低受到的伤害、缩短攻击间隔；精英可自愈。所有数值来自 gameplay.json。
    /// 履带载具（UnitDef.crusher）移动时碾压半径 crushRadius 内的敌方可碾压步兵（UnitDef.crushable）。
    /// 状态（单位经验）按单位 id 排序序列化，纳入 WorldSnapshot / WorldChecksum。
    /// </summary>
    public class VeterancySystem
    {
        readonly DataManager _data;
        readonly Dictionary<int, float> _xp = new();
        readonly List<int> _keyScratch = new();

        public bool Enabled { get; set; }
        public int TrackedCount => _xp.Count;

        public VeterancySystem(DataManager data) { _data = data; }

        /// <summary>可积累经验：非建筑、有武器、有造价。</summary>
        public static bool IsTrainable(UnitRuntime u) =>
            u != null && !u.IsBuilding && u.Def.damage > 0f && u.Def.cost > 0;

        public float Experience(int unitId) => _xp.TryGetValue(unitId, out var x) ? x : 0f;

        public VeterancyRank RankOf(UnitRuntime u)
        {
            if (!Enabled || !IsTrainable(u) || !_xp.TryGetValue(u.Id, out var xp)) return VeterancyRank.Rookie;
            var g = _data.Gameplay;
            float cost = u.Def.cost;
            if (g.eliteXpRatio > 0f && xp >= cost * g.eliteXpRatio) return VeterancyRank.Elite;
            if (g.veteranXpRatio > 0f && xp >= cost * g.veteranXpRatio) return VeterancyRank.Veteran;
            return VeterancyRank.Rookie;
        }

        /// <summary>击杀结算：击杀者获得目标造价的经验，跨越阈值时发布 UnitPromoted。</summary>
        public void AwardKill(UnitRuntime killer, UnitRuntime victim)
        {
            if (!Enabled || killer == null || victim == null || killer == victim) return;
            if (killer.IsDead || killer.OwnerId == victim.OwnerId || !IsTrainable(killer)) return;
            if (victim.Def.cost <= 0) return;
            var before = RankOf(killer);
            _xp[killer.Id] = Experience(killer.Id) + victim.Def.cost;
            var after = RankOf(killer);
            if (after != before)
                EventBus.Publish(new UnitPromoted { UnitId = killer.Id, OwnerId = killer.OwnerId, Rank = after });
        }

        static float Pick(VeterancyRank r, float veteran, float elite) => r switch
        {
            VeterancyRank.Elite => elite > 0f ? elite : 1f,
            VeterancyRank.Veteran => veteran > 0f ? veteran : 1f,
            _ => 1f
        };

        /// <summary>输出伤害倍率。</summary>
        public float DamageMultiplier(UnitRuntime u)
        {
            if (!Enabled) return 1f;
            var g = _data.Gameplay;
            return Pick(RankOf(u), g.veteranDamageMultiplier, g.eliteDamageMultiplier);
        }

        /// <summary>受到伤害倍率（&lt;1 表示护甲提升）。</summary>
        public float ArmorMultiplier(UnitRuntime u)
        {
            if (!Enabled) return 1f;
            var g = _data.Gameplay;
            return Pick(RankOf(u), g.veteranArmorMultiplier, g.eliteArmorMultiplier);
        }

        /// <summary>攻击间隔倍率（&lt;1 表示射速提升）。</summary>
        public float ReloadMultiplier(UnitRuntime u)
        {
            if (!Enabled) return 1f;
            var g = _data.Gameplay;
            return Pick(RankOf(u), g.veteranReloadMultiplier, g.eliteReloadMultiplier);
        }

        /// <summary>精英自愈（每逻辑帧调用）。</summary>
        public void Tick(IReadOnlyList<UnitRuntime> alive, float dt)
        {
            if (!Enabled || _xp.Count == 0 || alive == null) return;
            float hps = _data.Gameplay.eliteSelfHealPerSecond;
            if (hps <= 0f) return;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u == null || u.IsDead || u.Hp >= u.MaxHp) continue;
                if (RankOf(u) == VeterancyRank.Elite) u.Heal(hps * dt);
            }
        }

        /// <summary>
        /// 碾压：crusher 本帧移动后调用。半径内敌方 crushable 步兵（未驻军）立即死亡，计入击杀经验。返回碾压数量。
        /// </summary>
        public int TryCrush(UnitRuntime crusher, IReadOnlyList<UnitRuntime> alive, GarrisonSystem garrison)
        {
            if (!Enabled || crusher == null || crusher.IsDead || !crusher.Def.crusher || alive == null) return 0;
            float r = _data.Gameplay.crushRadius;
            if (r <= 0f) return 0;
            float r2 = r * r;
            int crushed = 0;
            for (int i = 0; i < alive.Count; i++)
            {
                var v = alive[i];
                if (v == null || v == crusher || v.IsDead || v.IsBuilding || !v.Def.crushable) continue;
                if (v.OwnerId == crusher.OwnerId) continue;
                if (garrison != null && garrison.IsGarrisoned(v.Id)) continue;
                if ((v.Position - crusher.Position).sqrMagnitude > r2) continue;
                v.ApplyDamage(v.Hp + 1f);
                EventBus.Publish(new UnitDied { UnitId = v.Id, OwnerId = v.OwnerId, DefId = v.DefId, KillerId = crusher.Id });
                AwardKill(crusher, v);
                crushed++;
            }
            return crushed;
        }

        public void Forget(int unitId) => _xp.Remove(unitId);

        /// <summary>仅供测试：直接设置经验值。</summary>
        public void SetExperienceForTest(int unitId, float xp) => _xp[unitId] = xp;

        public void Write(BinaryWriter bw)
        {
            if (!Enabled) { bw.Write(0); return; }
            _keyScratch.Clear();
            _keyScratch.AddRange(_xp.Keys);
            _keyScratch.Sort();
            bw.Write(_keyScratch.Count);
            for (int i = 0; i < _keyScratch.Count; i++)
            {
                bw.Write(_keyScratch[i]);
                bw.Write(_xp[_keyScratch[i]]);
            }
        }

        public void Read(BinaryReader br)
        {
            _xp.Clear();
            int n = br.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                int id = br.ReadInt32();
                _xp[id] = br.ReadSingle();
            }
        }
    }
}
