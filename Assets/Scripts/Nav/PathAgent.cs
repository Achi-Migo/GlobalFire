using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Units;

namespace GlobalFire.Nav
{
    /// <summary>
    /// 单位与导航栅格的桥接：为单位维护航点队列，按固定步长沿路径推进。
    ///
    /// 刻意不依赖 MonoBehaviour —— 与逻辑层其余部分一样，
    /// 必须能在无图形环境下确定性运行。
    /// </summary>
    public static class PathAgent
    {
        /// <summary>为每个单位保存的路径状态</summary>
        public class PathState
        {
            public readonly List<Vector2> Waypoints = new();
            public Vector2 FinalTarget;
            public int Cursor;
            public int Version;         // 目标变更计数，用于失效检测
            public int LastPathTick = int.MinValue;
            public bool Unreachable;
            public int ComputeCount;

            public bool HasPath => Cursor < Waypoints.Count;

            public void Clear()
            {
                Waypoints.Clear();
                Cursor = 0;
                Unreachable = false;
            }

            public PathState Clone()
            {
                var copy = new PathState
                {
                    FinalTarget = FinalTarget,
                    Cursor = Cursor,
                    Version = Version,
                    LastPathTick = LastPathTick,
                    Unreachable = Unreachable,
                    ComputeCount = ComputeCount
                };
                copy.Waypoints.AddRange(Waypoints);
                return copy;
            }
        }

        /// <summary>计算路径并写入单位的路径状态。返回是否成功找到路径。</summary>
        public static bool AssignPath(
            NavigationGrid grid,
            PathState state,
            Vector2 from,
            Vector2 to)
        {
            state.Clear();
            state.FinalTarget = to;

            if (grid == null) return false;

            state.ComputeCount++;
            int count = grid.FindPath(from, to, state.Waypoints);
            if (count == 0)
            {
                state.Unreachable = true;
                return false;
            }

            state.Cursor = 0;
            state.Version++;
            state.Unreachable = false;
            return true;
        }

        /// <summary>
        /// 沿路径推进一个固定步长。返回 true 表示已到达最终目标。
        /// 每个 tick 的位移量仍由单位速度决定，保证与直线移动一致的时间尺度。
        /// </summary>
        public static bool Advance(
            PathState state,
            ref Vector2 position,
            float speed,
            float fixedStep,
            float arriveDist = 1f)
        {
            if (!state.HasPath)
                return (state.FinalTarget - position).magnitude <= arriveDist;

            var remaining = speed * fixedStep;

            while (remaining > 0f && state.HasPath)
            {
                var target = state.Waypoints[state.Cursor];
                var delta = target - position;
                var dist = delta.magnitude;

                // 到当前航点足够近，切换下一个
                if (dist <= arriveDist)
                {
                    state.Cursor++;
                    continue;
                }

                var move = Mathf.Min(remaining, dist);
                position += delta.normalized * move;
                remaining -= move;

                if (dist - move <= arriveDist)
                {
                    state.Cursor++;
                }
            }

            return !state.HasPath &&
                   (state.FinalTarget - position).magnitude <= arriveDist;
        }
    }
}
