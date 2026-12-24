using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Units;

namespace GlobalFire.Combat
{
    /// <summary>
    /// classic_ra2 驻军（GF-P1-14）：可驻军步兵（UnitDef.canGarrison）进入可驻军建筑（UnitDef.garrisonCapacity &gt; 0），
    /// 建筑归属转为驻军方，驻军步兵不可被直接选为目标，从建筑内以 射程 + garrisonRangeBonus 向外射击；
    /// 建筑被毁、被占领或下令撤出时驻军被逐出，建筑空置后恢复原归属（通常为中立 -1）。
    /// 状态按建筑 id 排序序列化，纳入 WorldSnapshot / WorldChecksum。
    /// </summary>
    public class GarrisonSystem
    {
        sealed class Slot
        {
            public int OriginalOwner;
            public readonly List<int> Occupants = new();
        }

        readonly SortedDictionary<int, Slot> _byBuilding = new();
        readonly Dictionary<int, int> _buildingOf = new();
        readonly List<int> _scratch = new();

        public bool Enabled { get; set; }

        public static bool IsGarrisonable(UnitRuntime b) =>
            b != null && b.IsBuilding && b.Def.garrisonCapacity > 0;

        public bool IsGarrisoned(int unitId) => Enabled && _buildingOf.ContainsKey(unitId);
        public int BuildingOf(int unitId) => _buildingOf.TryGetValue(unitId, out var b) ? b : -1;
        public int OccupantCount(int buildingId) => _byBuilding.TryGetValue(buildingId, out var s) ? s.Occupants.Count : 0;
        public IReadOnlyList<int> Occupants(int buildingId) =>
            _byBuilding.TryGetValue(buildingId, out var s) ? s.Occupants : (IReadOnlyList<int>)Array.Empty<int>();

        public bool CanEnter(UnitRuntime inf, UnitRuntime b)
        {
            if (!Enabled || inf == null || inf.IsDead || !inf.Def.canGarrison || inf.IsBuilding) return false;
            if (!IsGarrisonable(b) || b.IsDead || _buildingOf.ContainsKey(inf.Id)) return false;
            if (b.OwnerId >= 0 && b.OwnerId != inf.OwnerId) return false;
            return OccupantCount(b.Id) < b.Def.garrisonCapacity;
        }

        public bool Enter(UnitRuntime inf, UnitRuntime b)
        {
            if (!CanEnter(inf, b)) return false;
            if (!_byBuilding.TryGetValue(b.Id, out var s))
            {
                s = new Slot { OriginalOwner = b.OwnerId };
                _byBuilding[b.Id] = s;
            }
            s.Occupants.Add(inf.Id);
            _buildingOf[inf.Id] = b.Id;
            if (b.OwnerId != inf.OwnerId) b.ChangeOwner(inf.OwnerId);
            inf.Position = b.Position;
            inf.Velocity = Vector2.zero;
            inf.HasMoveOrder = false;
            inf.HasAttackMoveOrder = false;
            inf.TargetUnitId = -1;
            return true;
        }

        /// <summary>下令撤出：逐出全部驻军并恢复建筑原归属。返回逐出数量。</summary>
        public int Evacuate(int buildingId, Func<int, UnitRuntime> find, Vector2 halfExtents, float spacing)
        {
            if (!_byBuilding.TryGetValue(buildingId, out var s)) return 0;
            var b = find(buildingId);
            int n = Eject(s, b, find, halfExtents, spacing);
            _byBuilding.Remove(buildingId);
            if (b != null && !b.IsDead && b.OwnerId != s.OriginalOwner) b.ChangeOwner(s.OriginalOwner);
            return n;
        }

        int Eject(Slot s, UnitRuntime b, Func<int, UnitRuntime> find, Vector2 halfExtents, float spacing)
        {
            int n = 0;
            int count = s.Occupants.Count;
            for (int i = 0; i < count; i++)
            {
                int id = s.Occupants[i];
                _buildingOf.Remove(id);
                var u = find(id);
                if (u == null || u.IsDead) continue;
                if (b != null)
                    u.Position = b.Position + new Vector2((i - (count - 1) * 0.5f) * spacing, -(halfExtents.y + spacing));
                u.Velocity = Vector2.zero;
                u.TargetUnitId = -1;
                n++;
            }
            s.Occupants.Clear();
            return n;
        }

        /// <summary>
        /// 每逻辑帧：移除死亡驻军；建筑被毁或归属被他方改变（工程师占领）时逐出驻军；空置建筑恢复原归属。
        /// </summary>
        public void Tick(Func<int, UnitRuntime> find, Func<UnitRuntime, Vector2> halfExtentsOf, float spacing)
        {
            if (!Enabled || _byBuilding.Count == 0) return;
            _scratch.Clear();
            _scratch.AddRange(_byBuilding.Keys);
            for (int k = 0; k < _scratch.Count; k++)
            {
                int bid = _scratch[k];
                var s = _byBuilding[bid];
                for (int i = s.Occupants.Count - 1; i >= 0; i--)
                {
                    var o = find(s.Occupants[i]);
                    if (o == null || o.IsDead) { _buildingOf.Remove(s.Occupants[i]); s.Occupants.RemoveAt(i); }
                }
                var b = find(bid);
                bool gone = b == null || b.IsDead;
                bool lost = !gone && s.Occupants.Count > 0 && FirstOwner(s, find) != b.OwnerId;
                if (gone || lost)
                {
                    Eject(s, b, find, b != null ? halfExtentsOf(b) : Vector2.zero, spacing);
                    _byBuilding.Remove(bid);
                    continue;
                }
                if (s.Occupants.Count == 0)
                {
                    if (b.OwnerId != s.OriginalOwner) b.ChangeOwner(s.OriginalOwner);
                    _byBuilding.Remove(bid);
                }
            }
        }

        static int FirstOwner(Slot s, Func<int, UnitRuntime> find)
        {
            var o = find(s.Occupants[0]);
            return o != null ? o.OwnerId : -1;
        }

        public void Write(BinaryWriter bw)
        {
            if (!Enabled) { bw.Write(0); return; }
            bw.Write(_byBuilding.Count);
            foreach (var kv in _byBuilding)
            {
                bw.Write(kv.Key);
                bw.Write(kv.Value.OriginalOwner);
                bw.Write(kv.Value.Occupants.Count);
                for (int i = 0; i < kv.Value.Occupants.Count; i++) bw.Write(kv.Value.Occupants[i]);
            }
        }

        public void Read(BinaryReader br)
        {
            _byBuilding.Clear();
            _buildingOf.Clear();
            int n = br.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                int bid = br.ReadInt32();
                var s = new Slot { OriginalOwner = br.ReadInt32() };
                int c = br.ReadInt32();
                for (int i = 0; i < c; i++)
                {
                    int id = br.ReadInt32();
                    s.Occupants.Add(id);
                    _buildingOf[id] = bid;
                }
                _byBuilding[bid] = s;
            }
        }
    }
}
