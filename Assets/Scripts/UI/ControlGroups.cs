using System.Collections.Generic;

namespace GlobalFire.UI
{
    /// <summary>
    /// 编队组管理（红警/星际标准手势），纯逻辑、不依赖 MonoBehaviour，可在 EditMode 单测。
    ///
    /// 键位决策（与现有造兵快捷键的冲突规避）：
    /// - 现有裸数字 1-4 已被造兵占用（PlayerController.HandleHotkeys：rifle/tank/sniper/miner），
    ///   因此编队采用 **Ctrl+数字（1-9/0，共 10 组）**：
    ///   * Ctrl+数字 = 把当前选中单位「编入」该组（替换语义，组内旧成员移除）；
    ///   * Ctrl+Shift+数字 = 「加入」该组而不替换（保留旧成员，去重）；
    ///   * 裸数字 = 选中该组全部存活单位（跨地图全选，不做切屏）。
    /// - Ctrl+数字 与裸数字在 Input.GetKeyDown 层面天然不冲突（Modifiers 区分），
    ///   裸数字继续保留造兵语义，二者互不干扰。
    ///
    /// 单位死亡清理：组内只存 unitId；选中时按当前帧存活名单过滤（见 PlayerController），
    /// 本类另提供 PruneAlive 供显式清理与测试。
    /// </summary>
    public class ControlGroups
    {
        /// <summary>默认组数（与 gameplay.json controlGroupCount 一致；数据缺失时的兜底）。</summary>
        public const int DefaultGroupCount = 10;

        readonly Dictionary<int, List<int>> _groups = new();

        /// <summary>组数量上限（来自数据表 gameplay.json 的 controlGroupCount）。</summary>
        public int GroupCount { get; }

        public ControlGroups(int groupCount = 10)
        {
            GroupCount = groupCount < 1 ? 10 : groupCount;
        }

        /// <summary>把单位编入指定组。</summary>
        /// <param name="group">组号 0-GroupCount-1（键位 1-9/0 映射后的 0 基索引）。</param>
        /// <param name="unitId">单位 id。</param>
        /// <param name="additive">true=加入而不替换（保留旧成员）；false=替换（清空旧成员）。</param>
        public void Assign(int group, int unitId, bool additive)
        {
            if (group < 0 || group >= GroupCount || unitId <= 0) return;
            if (!_groups.TryGetValue(group, out var list))
            {
                list = new List<int>();
                _groups[group] = list;
            }
            if (!additive) list.Clear();
            if (!list.Contains(unitId)) list.Add(unitId);
        }

        /// <summary>取出组内全部成员（含已死亡，由调用方按存活过滤）。返回内部列表引用，只读使用。</summary>
        public IReadOnlyList<int> Members(int group)
        {
            if (_groups.TryGetValue(group, out var list)) return list;
            return System.Array.Empty<int>();
        }

        /// <summary>组内是否还有存活单位（按存活名单过滤）。</summary>
        public bool HasAlive(int group, HashSet<int> aliveIds)
        {
            if (!_groups.TryGetValue(group, out var list)) return false;
            for (int i = 0; i < list.Count; i++)
                if (aliveIds.Contains(list[i])) return true;
            return false;
        }

        /// <summary>按存活名单清理组内死亡单位，返回被移除的数量。</summary>
        public int PruneAlive(HashSet<int> aliveIds)
        {
            int removed = 0;
            foreach (var pair in _groups)
            {
                var list = pair.Value;
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    if (aliveIds.Contains(list[i])) continue;
                    list.RemoveAt(i);
                    removed++;
                }
            }
            return removed;
        }

        /// <summary>是否存在任何非空组（避免每帧无谓构造 HashSet）。</summary>
        public bool HasAnyMember()
        {
            foreach (var pair in _groups)
                if (pair.Value.Count > 0) return true;
            return false;
        }

        public void ClearGroup(int group)
        {
            if (_groups.TryGetValue(group, out var list)) list.Clear();
        }

        public void Clear() => _groups.Clear();
    }
}