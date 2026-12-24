using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Economy
{
    /// <summary>侧边栏某页签当前的建造条目（红警2：每个页签同一时间只建造一座建筑）。</summary>
    public class ConstructionSlot
    {
        public string Tab;
        public string DefId;
        public float TotalTime;
        public float RemainingTime;
        public int PaidCost;
        public bool Paused;

        /// <summary>计时完成，等待玩家放置。</summary>
        public bool Ready => RemainingTime <= 1e-4f;
        public float Progress => TotalTime <= 0f ? 1f : Mathf.Clamp01(1f - RemainingTime / TotalTime);
    }

    /// <summary>
    /// 红警2 经典建造（classic_ra2，gamemodes.json classicConstructionEnabled，数据见 buildings.json）。
    /// - 基地车（MCV）原地展开为建造厂；建造厂可收起为基地车。
    /// - 侧边栏按页签计时建造：开始即按造价扣款，暂停/继续，取消全额退款（扣款为一次性，退款即已付金额）。
    /// - 低电按 power.json 曲线减速；失去建造厂时暂停计时。
    /// - 计时完成后进入待放置状态，按 PlacementRules.CanPlaceClassic（占地/重叠/邻接半径）落位。
    /// - 建筑与单位的 requires 前置决定解锁；双阵营建筑按玩家经典阵营（allies/soviets）过滤。
    /// 状态全部按玩家 id / 页签名有序遍历，确定性，并通过 GameWorld 经典经济字节块进入快照与校验和。
    /// </summary>
    public class ConstructionSystem
    {
        readonly DataManager _data;
        readonly SortedDictionary<int, SortedDictionary<string, ConstructionSlot>> _slots = new();

        public bool Enabled { get; set; }

        BuildingTable Table => _data.Construction;

        public ConstructionSystem(DataManager data)
        {
            _data = data;
        }

        // --------------------- 查询 ---------------------

        public ConstructionSlot GetSlot(int ownerId, string tab) =>
            tab != null && _slots.TryGetValue(ownerId, out var tabs) && tabs.TryGetValue(tab, out var s) ? s : null;

        public ConstructionSlot FindSlotForDef(int ownerId, string defId)
        {
            if (string.IsNullOrEmpty(defId) || !_slots.TryGetValue(ownerId, out var tabs)) return null;
            foreach (var s in tabs.Values)
                if (s.DefId == defId) return s;
            return null;
        }

        /// <summary>玩家的红警2 经典阵营（allies / soviets）；使用原创阵营 id 时返回 null（不过滤阵营建筑）。</summary>
        public string SideOf(GameWorld w, int ownerId)
        {
            var p = w.FindPlayer(ownerId);
            return p != null && !string.IsNullOrEmpty(p.FactionId) && _data.ModeFactions.ContainsKey(p.FactionId)
                ? p.FactionId
                : null;
        }

        /// <summary>阵营过滤：side 为 allies/soviets 时必须与玩家经典阵营一致；其余（both/common 等）不限。</summary>
        public bool SideAllows(GameWorld w, int ownerId, string side)
        {
            if (side != "allies" && side != "soviets") return true;
            var mine = SideOf(w, ownerId);
            return mine == null || mine == side;
        }

        public bool HasBuilding(GameWorld w, int ownerId, string defId)
        {
            var alive = w.Combat.AliveUnits;
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (!u.IsDead && u.OwnerId == ownerId && u.DefId == defId) return true;
            }
            return false;
        }

        /// <summary>前置检查：建筑需要己方存活建造厂（requireConstructionYard），以及 requires 中每组至少一座存活建筑。</summary>
        public bool PrerequisitesMet(GameWorld w, int ownerId, UnitDef def)
        {
            if (def == null) return false;
            if (def is BuildingDef && Table.requireConstructionYard &&
                !HasBuilding(w, ownerId, Table.constructionYardDefId))
                return false;
            if (def.requires == null) return true;
            foreach (var group in def.requires)
            {
                if (string.IsNullOrEmpty(group)) continue;
                bool any = false;
                foreach (var alt in group.Split('|'))
                {
                    if (HasBuilding(w, ownerId, alt)) { any = true; break; }
                }
                if (!any) return false;
            }
            return true;
        }

        /// <summary>侧边栏可建（未被隐藏、阵营匹配、前置满足）。供 UI/AI 只读查询。</summary>
        public bool IsUnlocked(GameWorld w, int ownerId, string defId) =>
            _data.Buildings.TryGetValue(defId ?? string.Empty, out var def) &&
            !def.hiddenFromSidebar &&
            SideAllows(w, ownerId, def.side) &&
            PrerequisitesMet(w, ownerId, def);

        // --------------------- 指令 ---------------------

        public bool Start(GameWorld w, int ownerId, string defId)
        {
            if (!Enabled || w.IsOver || w.FindPlayer(ownerId) == null) return false;
            if (!IsUnlocked(w, ownerId, defId)) return false;
            var def = _data.Buildings[defId];
            var tabs = GetOrCreate(ownerId);
            if (tabs.ContainsKey(def.tab)) return false;   // 该页签已有建造中/待放置条目
            if (!w.Economy.TrySpend(ownerId, def.cost, 0)) return false;
            float duration = Mathf.Max(0f, def.buildTime);
            tabs[def.tab] = new ConstructionSlot
            {
                Tab = def.tab,
                DefId = defId,
                TotalTime = duration,
                RemainingTime = duration,
                PaidCost = def.cost
            };
            return true;
        }

        public bool TogglePause(int ownerId, string defId)
        {
            if (!Enabled) return false;
            var s = FindSlotForDef(ownerId, defId);
            if (s == null || s.Ready) return false;
            s.Paused = !s.Paused;
            return true;
        }

        /// <summary>取消建造（含待放置）：移除条目并退还已付金额。</summary>
        public bool Cancel(GameWorld w, int ownerId, string defId)
        {
            if (!Enabled) return false;
            var s = FindSlotForDef(ownerId, defId);
            if (s == null) return false;
            _slots[ownerId].Remove(s.Tab);
            if (s.PaidCost > 0) w.Economy.AddResource(ownerId, s.PaidCost);
            return true;
        }

        /// <summary>放置已完成的建筑；非法位置拒绝且保留待放置条目。</summary>
        public UnitRuntime Place(GameWorld w, int ownerId, string defId, Vector2 pos)
        {
            if (!Enabled || w.IsOver) return null;
            var p = w.FindPlayer(ownerId);
            var s = FindSlotForDef(ownerId, defId);
            if (p == null || s == null || !s.Ready) return null;
            if (!_data.Buildings.TryGetValue(defId, out var def)) return null;
            if (!PlacementRules.CanPlaceClassic(w, ownerId, def, pos)) return null;
            _slots[ownerId].Remove(s.Tab);
            return w.Combat.Spawn(defId, ownerId, pos, p.HpBonus);
        }

        /// <summary>基地车展开为建造厂；对建造厂执行则收起为基地车。返回新生成的单位。</summary>
        public UnitRuntime Deploy(GameWorld w, int ownerId, int unitId)
        {
            if (!Enabled || w.IsOver) return null;
            var p = w.FindPlayer(ownerId);
            var u = w.Combat.FindById(unitId);
            if (p == null || u == null || u.IsDead || u.OwnerId != ownerId) return null;

            if (u.DefId == Table.mcvDefId)
            {
                if (!_data.Buildings.TryGetValue(Table.constructionYardDefId ?? string.Empty, out var yard)) return null;
                if (!PlacementRules.CanPlaceClassic(w, ownerId, yard, u.Position, requireAdjacency: false, ignoreUnitId: u.Id))
                    return null;
                return Swap(w, u, yard.id, p);
            }

            if (u.IsBuilding && _data.Buildings.TryGetValue(u.DefId, out var b) &&
                !string.IsNullOrEmpty(b.undeployTo) && _data.Units.ContainsKey(b.undeployTo))
                return Swap(w, u, b.undeployTo, p);

            return null;
        }

        static UnitRuntime Swap(GameWorld w, UnitRuntime from, string toDefId, PlayerState p)
        {
            float hpRatio = from.MaxHp > 0f ? Mathf.Clamp01(from.Hp / from.MaxHp) : 1f;
            var pos = from.Position;
            from.Repairing = false;
            from.ApplyDamage(from.Hp + 1f);   // 形态转换：静默移除（非战损，不发布 UnitDied）
            var to = w.Combat.Spawn(toDefId, p.Id, pos, p.HpBonus);
            if (to != null && hpRatio < 1f) to.ApplyDamage(to.MaxHp * (1f - hpRatio));
            return to;
        }

        // --------------------- 推进 ---------------------

        public void Tick(GameWorld w, float dt)
        {
            if (!Enabled) return;
            foreach (var kv in _slots)
            {
                if (kv.Value.Count == 0) continue;
                if (Table.requireConstructionYard && !HasBuilding(w, kv.Key, Table.constructionYardDefId))
                    continue;   // 失去建造厂：计时暂停
                float mul = w.Power.ProductionMultiplier(kv.Key);
                foreach (var s in kv.Value.Values)
                {
                    if (s.Paused || s.Ready) continue;
                    s.RemainingTime = Mathf.Max(0f, s.RemainingTime - dt * mul);
                }
            }
        }

        SortedDictionary<string, ConstructionSlot> GetOrCreate(int ownerId)
        {
            if (!_slots.TryGetValue(ownerId, out var tabs))
            {
                tabs = new SortedDictionary<string, ConstructionSlot>(System.StringComparer.Ordinal);
                _slots[ownerId] = tabs;
            }
            return tabs;
        }

        // --------------------- 序列化 ---------------------

        public void Write(BinaryWriter bw)
        {
            int owners = 0;
            foreach (var kv in _slots) if (kv.Value.Count > 0) owners++;
            bw.Write(owners);
            foreach (var kv in _slots)
            {
                if (kv.Value.Count == 0) continue;
                bw.Write(kv.Key);
                bw.Write(kv.Value.Count);
                foreach (var s in kv.Value.Values)
                {
                    bw.Write(s.Tab ?? string.Empty);
                    bw.Write(s.DefId ?? string.Empty);
                    bw.Write(s.TotalTime);
                    bw.Write(s.RemainingTime);
                    bw.Write(s.PaidCost);
                    bw.Write(s.Paused);
                }
            }
        }

        public void Read(BinaryReader br)
        {
            _slots.Clear();
            int owners = br.ReadInt32();
            for (int i = 0; i < owners; i++)
            {
                int owner = br.ReadInt32();
                int n = br.ReadInt32();
                var tabs = GetOrCreate(owner);
                for (int j = 0; j < n; j++)
                {
                    var s = new ConstructionSlot
                    {
                        Tab = br.ReadString(),
                        DefId = br.ReadString(),
                        TotalTime = br.ReadSingle(),
                        RemainingTime = br.ReadSingle(),
                        PaidCost = br.ReadInt32(),
                        Paused = br.ReadBoolean()
                    };
                    tabs[s.Tab] = s;
                }
            }
        }
    }
}
