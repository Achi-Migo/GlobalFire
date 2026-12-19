using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Nav
{
    /// <summary>
    /// 确定性导航网格与 A* 寻路。
    ///
    /// 设计约束：必须与 <see cref="DeterministicRandom"/> 一致地可复现——
    /// 同样的起点、终点和障碍布局，在任何机器上都必须返回完全相同的路径。
    /// 因此不使用 Unity NavMesh（其内部构建有浮点不确定性），
    /// 而是用固定栅格 + 固定顺序的 A*。
    ///
    /// 坐标约定：世界坐标与栅格坐标一一对应，CellSize 为栅格边长。
    /// </summary>
    public class NavigationGrid
    {
        public readonly float CellSize;
        public readonly int Width;
        public readonly int Height;
        public readonly Vector2 Origin;      // 栅格 (0,0) 对应的世界坐标

        readonly bool[] _blocked;

        public int WalkableCells { get; private set; }
        public int BlockedCells { get; private set; }

        public NavigationGrid(Vector2 origin, int width, int height, float cellSize)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException("栅格尺寸必须为正");
            if (cellSize <= 0f) throw new ArgumentException("栅格边长必须为正");

            Origin = origin;
            Width = width;
            Height = height;
            CellSize = cellSize;
            _blocked = new bool[width * height];
            WalkableCells = width * height;
            BlockedCells = 0;
        }

        public int Index(int cx, int cy) => cy * Width + cx;

        public bool InBounds(int cx, int cy) => cx >= 0 && cx < Width && cy >= 0 && cy < Height;

        public bool IsWalkable(int cx, int cy) =>
            InBounds(cx, cy) && !_blocked[Index(cx, cy)];

        public void SetBlocked(int cx, int cy, bool blocked)
        {
            if (!InBounds(cx, cy)) return;
            var i = Index(cx, cy);
            if (_blocked[i] == blocked) return;

            _blocked[i] = blocked;
            if (blocked) { BlockedCells++; WalkableCells--; }
            else { BlockedCells--; WalkableCells++; }
        }

        public void BlockRect(Vector2 center, Vector2 size)
        {
            var (x0, y0) = WorldToCell(center - size * 0.5f);
            var (x1, y1) = WorldToCell(center + size * 0.5f);
            for (int cy = Mathf.Min(y0, y1); cy <= Mathf.Max(y0, y1); cy++)
                for (int cx = Mathf.Min(x0, x1); cx <= Mathf.Max(x0, x1); cx++)
                    SetBlocked(cx, cy, true);
        }

        public void BlockCircle(Vector2 center, float radius)
        {
            var (cx0, cy0) = WorldToCell(center - Vector2.one * radius);
            var (cx1, cy1) = WorldToCell(center + Vector2.one * radius);
            var r2 = radius * radius;
            for (int cy = Mathf.Min(cy0, cy1); cy <= Mathf.Max(cy0, cy1); cy++)
                for (int cx = Mathf.Min(cx0, cx1); cx <= Mathf.Max(cx0, cx1); cx++)
                {
                    var p = CellCenter(cx, cy);
                    if ((p - center).sqrMagnitude <= r2) SetBlocked(cx, cy, true);
                }
        }

        public (int cx, int cy) WorldToCell(Vector2 world)
        {
            var cx = Mathf.FloorToInt((world.x - Origin.x) / CellSize);
            var cy = Mathf.FloorToInt((world.y - Origin.y) / CellSize);
            return (cx, cy);
        }

        public Vector2 CellCenter(int cx, int cy) => new Vector2(
            Origin.x + (cx + 0.5f) * CellSize,
            Origin.y + (cy + 0.5f) * CellSize);

        public bool IsWorldWalkable(Vector2 world)
        {
            var (cx, cy) = WorldToCell(world);
            return IsWalkable(cx, cy);
        }

        /// <summary>找最近的可走格（起点/终点若落在障碍里时用）。</summary>
        public bool NearestWalkable(Vector2 world, out Vector2 result, int maxRadius = 8)
        {
            var (cx, cy) = WorldToCell(world);
            if (IsWalkable(cx, cy)) { result = CellCenter(cx, cy); return true; }

            // 逐环向外扩，环内按固定顺序扫描，保证确定性
            for (int r = 1; r <= maxRadius; r++)
            {
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                    {
                        if (Mathf.Abs(dx) != r && Mathf.Abs(dy) != r) continue;
                        if (!IsWalkable(cx + dx, cy + dy)) continue;
                        result = CellCenter(cx + dx, cy + dy);
                        return true;
                    }
            }
            result = world;
            return false;
        }

        /// <summary>
        /// A* 寻路。返回按顺序排列的航点（不含起点，含终点附近的可走点）。
        /// 无路径时返回空列表。
        /// </summary>
        public List<Vector2> FindPath(Vector2 from, Vector2 to, int maxNodes = 4096)
        {
            var result = new List<Vector2>();
            var (sx, sy) = WorldToCell(from);
            var (gx, gy) = WorldToCell(to);

            if (!IsWalkable(sx, sy) || !IsWalkable(gx, gy)) return result;
            if (sx == gx && sy == gy)
            {
                result.Add(to);
                return result;
            }

            var cellCount = Width * Height;
            var gScore = new float[cellCount];
            var cameFrom = new int[cellCount];
            var closed = new bool[cellCount];

            for (int i = 0; i < cellCount; i++)
            {
                gScore[i] = float.MaxValue;
                cameFrom[i] = -1;
            }

            var start = Index(sx, sy);
            var goal = Index(gx, gy);
            gScore[start] = 0f;

            // 二叉堆优先队列；float 相同值时按 index 定序，保证确定性
            var open = new BinaryHeap();
            open.Push(start, Heuristic(sx, sy, gx, gy));

            int expanded = 0;
            while (open.Count > 0 && expanded < maxNodes)
            {
                var current = open.Pop();
                if (current == goal) break;
                if (closed[current]) continue;
                closed[current] = true;
                expanded++;

                var ccx = current % Width;
                var ccy = current / Width;

                // 8 方向，固定顺序（含对角线）
                for (int d = 0; d < 8; d++)
                {
                    var dx = Dirs[d, 0];
                    var dy = Dirs[d, 1];
                    var nx = ccx + dx;
                    var ny = ccy + dy;
                    if (!IsWalkable(nx, ny)) continue;

                    // 对角线禁止穿越两个挡墙的夹角，避免"卡过"障碍
                    if (dx != 0 && dy != 0)
                    {
                        if (!IsWalkable(ccx + dx, ccy) || !IsWalkable(ccx, ccy + dy)) continue;
                    }

                    var ni = Index(nx, ny);
                    if (closed[ni]) continue;

                    var stepCost = (dx != 0 && dy != 0) ? 1.41421356f : 1f;
                    var tentative = gScore[current] + stepCost;
                    if (tentative >= gScore[ni]) continue;

                    cameFrom[ni] = current;
                    gScore[ni] = tentative;
                    open.Push(ni, tentative + Heuristic(nx, ny, gx, gy));
                }
            }

            if (cameFrom[goal] == -1 && goal != start) return result;

            // 回溯
            var reversed = new List<int>();
            var node = goal;
            while (node != -1 && node != start)
            {
                reversed.Add(node);
                node = cameFrom[node];
            }
            if (node != start) return result;

            for (int i = reversed.Count - 1; i >= 0; i--)
            {
                var idx = reversed[i];
                result.Add(CellCenter(idx % Width, idx / Width));
            }
            return result;
        }

        static float Heuristic(int x0, int y0, int x1, int y1)
        {
            var dx = Mathf.Abs(x0 - x1);
            var dy = Mathf.Abs(y0 - y1);
            // 八方向 octile 距离
            return (dx + dy) + (1.41421356f - 2f) * Mathf.Min(dx, dy);
        }

        static readonly int[,] Dirs =
        {
            {  1,  0 }, { -1,  0 }, {  0,  1 }, {  0, -1 },
            {  1,  1 }, {  1, -1 }, { -1,  1 }, { -1, -1 }
        };

        /// <summary>最小二叉堆，键相同按插入序稳定（保证确定性）。</summary>
        class BinaryHeap
        {
            readonly List<(int node, float priority, int seq)> _items = new();
            int _seq;

            public int Count => _items.Count;

            public void Push(int node, float priority)
            {
                _items.Add((node, priority, _seq++));
                SiftUp(_items.Count - 1);
            }

            public int Pop()
            {
                var top = _items[0].node;
                var last = _items.Count - 1;
                _items[0] = _items[last];
                _items.RemoveAt(last);
                if (_items.Count > 0) SiftDown(0);
                return top;
            }

            bool Less((int node, float priority, int seq) a, (int node, float priority, int seq) b)
            {
                if (a.priority != b.priority) return a.priority < b.priority;
                return a.seq < b.seq;   // 稳定性
            }

            void SiftUp(int i)
            {
                while (i > 0)
                {
                    var p = (i - 1) / 2;
                    if (!Less(_items[i], _items[p])) break;
                    (_items[i], _items[p]) = (_items[p], _items[i]);
                    i = p;
                }
            }

            void SiftDown(int i)
            {
                var n = _items.Count;
                while (true)
                {
                    var l = 2 * i + 1;
                    var r = 2 * i + 2;
                    var smallest = i;
                    if (l < n && Less(_items[l], _items[smallest])) smallest = l;
                    if (r < n && Less(_items[r], _items[smallest])) smallest = r;
                    if (smallest == i) break;
                    (_items[i], _items[smallest]) = (_items[smallest], _items[i]);
                    i = smallest;
                }
            }
        }
    }
}
