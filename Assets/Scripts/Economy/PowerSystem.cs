using System.Collections.Generic;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Economy
{
    /// <summary>单个玩家的发电/耗电汇总。</summary>
    public struct PowerState
    {
        public int Output;
        public int Drain;

        /// <summary>供电比（发电/耗电）；无耗电时视为无限充足。</summary>
        public float Ratio => Drain <= 0 ? float.PositiveInfinity : (float)Output / Drain;
    }

    /// <summary>
    /// 红警2 经典电力（仅 classic_ra2，gamemodes.json classicPowerEnabled）。
    /// 按存活建筑的 power.json 条目统计发电/耗电；低电按数据曲线减慢生产，
    /// 耗电防御建筑与雷达在供电比低于阈值时停摆。状态完全由存活单位推导，确定性且无需快照字段。
    /// </summary>
    public class PowerSystem
    {
        readonly DataManager _data;
        readonly Dictionary<int, PowerState> _cache = new();

        public bool Enabled { get; set; }

        public PowerSystem(DataManager data)
        {
            _data = data;
        }

        /// <summary>直接按存活单位计算某玩家电力（不依赖缓存，供校验和/表现帧使用）。</summary>
        public PowerState Compute(int ownerId, IReadOnlyList<UnitRuntime> alive)
        {
            var s = new PowerState();
            if (!Enabled || alive == null) return s;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u == null || u.IsDead || u.OwnerId != ownerId || !u.IsBuilding) continue;
                var def = _data.Power?.Find(u.DefId);
                if (def == null) continue;
                s.Output += def.powerOutput;
                s.Drain += def.powerDrain;
            }
            return s;
        }

        /// <summary>每个逻辑帧开始时刷新全部玩家缓存。</summary>
        public void Refresh(IReadOnlyList<UnitRuntime> alive)
        {
            _cache.Clear();
            if (!Enabled || alive == null) return;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u == null || u.IsDead || !u.IsBuilding) continue;
                var def = _data.Power?.Find(u.DefId);
                if (def == null) continue;
                _cache.TryGetValue(u.OwnerId, out var s);
                s.Output += def.powerOutput;
                s.Drain += def.powerDrain;
                _cache[u.OwnerId] = s;
            }
        }

        public PowerState Get(int ownerId) => _cache.TryGetValue(ownerId, out var s) ? s : default;

        public bool IsLowPower(in PowerState s) => Enabled && s.Ratio < _data.Power.lowPowerRatio;
        public bool IsRadarPowered(in PowerState s) => !Enabled || s.Ratio >= _data.Power.radarMinRatio;
        public bool IsDefensePowered(in PowerState s) => !Enabled || s.Ratio >= _data.Power.defenseMinRatio;

        public bool IsLowPower(int ownerId) => IsLowPower(Get(ownerId));
        public bool IsRadarPowered(int ownerId) => IsRadarPowered(Get(ownerId));

        /// <summary>生产/建造速度倍率（按 power.json 曲线）。</summary>
        public float ProductionMultiplier(int ownerId) =>
            Enabled ? _data.Power.ProductionMultiplier(Get(ownerId).Ratio) : 1f;

        /// <summary>是否拥有存活雷达建筑（power.json category=radar）。GF-P1-09 小地图联动。</summary>
        public bool HasRadarBuilding(int ownerId, IReadOnlyList<UnitRuntime> alive)
        {
            if (alive == null) return false;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u == null || u.IsDead || u.OwnerId != ownerId || !u.IsBuilding) continue;
                var def = _data.Power?.Find(u.DefId);
                if (def != null && def.category == "radar") return true;
            }
            return false;
        }

        /// <summary>耗电防御建筑在供电不足时停摆。</summary>
        public bool IsDefenseOffline(UnitRuntime u)
        {
            if (!Enabled || u == null || !u.IsBuilding) return false;
            var def = _data.Power?.Find(u.DefId);
            return def != null && def.category == "defense" && def.powerDrain > 0 &&
                   !IsDefensePowered(Get(u.OwnerId));
        }
    }
}
