using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Economy
{
    public enum HarvestPhase { Seek = 0, ToOre = 1, Mining = 2, ToRefinery = 3, Unloading = 4 }

    public class HarvesterState
    {
        public int UnitId;
        public HarvestPhase Phase;
        public int CellId;
        public int Cargo;
        public float Accum;
    }

    /// <summary>
    /// 红警2 经典采矿循环：寻矿 → 采矿 → 返回精炼厂 → 卸货入账；精炼厂建成赠送采矿车，
    /// 采矿车全灭且仍有精炼厂时按延迟补车。全部数值来自 gameplay.json，决策确定性（按 id 排序遍历）。
    /// </summary>
    public class HarvesterSystem
    {
        readonly DataManager _data;
        readonly SortedDictionary<int, HarvesterState> _states = new();
        readonly SortedSet<int> _servedRefineries = new();
        readonly SortedDictionary<int, float> _replaceTimers = new();
        readonly List<int> _scratch = new();

        public bool Enabled { get; set; }

        public HarvesterSystem(DataManager data)
        {
            _data = data;
        }

        GameplaySettings G => _data.Gameplay;

        public HarvesterState Get(int unitId) => _states.TryGetValue(unitId, out var s) ? s : null;

        public bool IsHarvester(UnitRuntime u) => u != null && u.DefId == G.harvesterDefId;

        public bool IsRefinery(UnitRuntime u) =>
            u != null && G.refineryDefIds != null && Array.IndexOf(G.refineryDefIds, u.DefId) >= 0;

        UnitRuntime NearestRefinery(GameWorld w, int owner, Vector2 from)
        {
            UnitRuntime best = null;
            float bestD = float.MaxValue;
            var alive = w.Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var b = alive[i];
                if (b.IsDead || b.OwnerId != owner || !IsRefinery(b)) continue;
                float d = (b.Position - from).sqrMagnitude;
                if (d < bestD || (d == bestD && best != null && b.Id < best.Id))
                {
                    bestD = d;
                    best = b;
                }
            }
            return best;
        }

        void SetPhase(HarvesterState st, HarvestPhase phase)
        {
            st.Phase = phase;
            st.Accum = 0f;
        }

        /// <summary>单台采矿车的逐帧状态机（由 GameWorld.Step 调用）。</summary>
        public void Update(GameWorld w, UnitRuntime u, float dt)
        {
            if (!_states.TryGetValue(u.Id, out var st))
            {
                st = new HarvesterState { UnitId = u.Id, CellId = -1 };
                _states[u.Id] = st;
            }
            var ore = w.Ore;
            int capacity = G.harvesterCapacity;

            switch (st.Phase)
            {
                case HarvestPhase.Seek:
                {
                    if (st.Cargo >= capacity) { SetPhase(st, HarvestPhase.ToRefinery); break; }
                    var cell = ore.FindNearest(u.Position);
                    if (cell == null)
                    {
                        if (st.Cargo > 0) SetPhase(st, HarvestPhase.ToRefinery);
                        break;
                    }
                    st.CellId = cell.Id;
                    SetPhase(st, HarvestPhase.ToOre);
                    break;
                }
                case HarvestPhase.ToOre:
                {
                    var cell = ore.Find(st.CellId);
                    if (cell == null || cell.Amount <= 0) { SetPhase(st, HarvestPhase.Seek); break; }
                    if (w.MoveStep(u, cell.Position, G.harvestArriveDist)) SetPhase(st, HarvestPhase.Mining);
                    break;
                }
                case HarvestPhase.Mining:
                {
                    var cell = ore.Find(st.CellId);
                    if (cell == null || cell.Amount <= 0) { SetPhase(st, HarvestPhase.Seek); break; }
                    st.Accum += G.harvestPerSecond * dt;
                    int units = Mathf.FloorToInt(st.Accum);
                    if (units > 0)
                    {
                        st.Accum -= units;
                        int taken = ore.Take(cell, units);
                        st.Cargo = Mathf.Min(capacity, st.Cargo + ore.ValueOf(cell, taken));
                    }
                    if (st.Cargo >= capacity) SetPhase(st, HarvestPhase.ToRefinery);
                    else if (cell.Amount <= 0) SetPhase(st, HarvestPhase.Seek);
                    break;
                }
                case HarvestPhase.ToRefinery:
                {
                    var refinery = NearestRefinery(w, u.OwnerId, u.Position);
                    if (refinery == null) break;
                    if (w.MoveStep(u, refinery.Position, G.refineryDockDist)) SetPhase(st, HarvestPhase.Unloading);
                    break;
                }
                case HarvestPhase.Unloading:
                {
                    var refinery = NearestRefinery(w, u.OwnerId, u.Position);
                    if (refinery == null ||
                        (refinery.Position - u.Position).sqrMagnitude > G.refineryDockDist * G.refineryDockDist * 1.01f)
                    {
                        SetPhase(st, HarvestPhase.ToRefinery);
                        break;
                    }
                    st.Accum += G.unloadPerSecond * dt;
                    int n = Mathf.Min(st.Cargo, Mathf.FloorToInt(st.Accum));
                    if (n > 0)
                    {
                        st.Accum -= n;
                        st.Cargo -= n;
                        w.Economy.AddResource(u.OwnerId, n);
                    }
                    if (st.Cargo <= 0)
                    {
                        st.Cargo = 0;
                        SetPhase(st, HarvestPhase.Seek);
                    }
                    break;
                }
            }
        }

        /// <summary>全局规则：清理阵亡采矿车状态、精炼厂赠车、全灭补车。</summary>
        public void StepGlobal(GameWorld w, float dt)
        {
            if (!Enabled) return;

            _scratch.Clear();
            foreach (var kv in _states)
            {
                var u = w.Combat.FindById(kv.Key);
                if (u == null || u.IsDead) _scratch.Add(kv.Key);
            }
            for (int i = 0; i < _scratch.Count; i++) _states.Remove(_scratch[i]);

            var alive = w.Combat.AliveUnits;
            int count = alive.Count;
            for (int i = 0; i < count; i++)
            {
                var b = alive[i];
                if (b.IsDead || !IsRefinery(b) || !_servedRefineries.Add(b.Id)) continue;
                for (int k = 0; k < G.freeHarvesterPerRefinery; k++)
                    SpawnHarvester(w, b, k);
            }

            for (int pi = 0; pi < w.Players.Count; pi++)
            {
                var p = w.Players[pi];
                UnitRuntime firstRefinery = null;
                int harvesters = 0;
                for (int i = 0; i < alive.Count; i++)
                {
                    var u = alive[i];
                    if (u.IsDead || u.OwnerId != p.Id) continue;
                    if (IsHarvester(u)) harvesters++;
                    else if (IsRefinery(u) && (firstRefinery == null || u.Id < firstRefinery.Id)) firstRefinery = u;
                }
                if (firstRefinery == null || harvesters > 0)
                {
                    _replaceTimers.Remove(p.Id);
                    continue;
                }
                _replaceTimers.TryGetValue(p.Id, out float t);
                t += dt;
                if (t >= G.harvesterReplaceDelay)
                {
                    SpawnHarvester(w, firstRefinery, 0);
                    _replaceTimers.Remove(p.Id);
                }
                else
                {
                    _replaceTimers[p.Id] = t;
                }
            }
        }

        void SpawnHarvester(GameWorld w, UnitRuntime refinery, int index)
        {
            var p = w.FindPlayer(refinery.OwnerId);
            var pos = refinery.Position + new Vector2(G.refineryDockDist, G.harvestArriveDist * index);
            w.Combat.Spawn(G.harvesterDefId, refinery.OwnerId, pos, p?.HpBonus ?? 0f);
        }

        public void Write(BinaryWriter w)
        {
            w.Write(_states.Count);
            foreach (var kv in _states)
            {
                var s = kv.Value;
                w.Write(s.UnitId);
                w.Write((int)s.Phase);
                w.Write(s.CellId);
                w.Write(s.Cargo);
                w.Write(s.Accum);
            }
            w.Write(_servedRefineries.Count);
            foreach (var id in _servedRefineries) w.Write(id);
            w.Write(_replaceTimers.Count);
            foreach (var kv in _replaceTimers)
            {
                w.Write(kv.Key);
                w.Write(kv.Value);
            }
        }

        public void Read(BinaryReader r)
        {
            _states.Clear();
            _servedRefineries.Clear();
            _replaceTimers.Clear();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                var s = new HarvesterState
                {
                    UnitId = r.ReadInt32(),
                    Phase = (HarvestPhase)r.ReadInt32(),
                    CellId = r.ReadInt32(),
                    Cargo = r.ReadInt32(),
                    Accum = r.ReadSingle()
                };
                _states[s.UnitId] = s;
            }
            int m = r.ReadInt32();
            for (int i = 0; i < m; i++) _servedRefineries.Add(r.ReadInt32());
            int k = r.ReadInt32();
            for (int i = 0; i < k; i++) _replaceTimers[r.ReadInt32()] = r.ReadSingle();
        }
    }
}
