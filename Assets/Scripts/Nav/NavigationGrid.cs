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

        // 实例级预分配 A* 工作缓冲 + 版本戳（零 GC 复用，无需每帧清零整张栅格）
        readonly float[] _gScore;
        readonly int[] _cameFrom;
        readonly int[] _closedVer;
        readonly int[] _seenVer;
        readonly BinaryHeap _open = new();
        readonly List<int> _reversedScratch = new();
        int _searchVersion;
        uint _blockedHash;
        bool _blockedHashDirty = true;

        public int WalkableCells { get; private set; }
        public int BlockedCells { get; private set; }
        public int FindPathCallCount { get; private set; }

        /// <summary>栅格障碍布局的确定性 FNV-1a 哈希（随 SetBlocked 惰性更新）。</summary>
        public uint BlockedHash
        {
            get
            {
                if (_blockedHashDirty)
                {
                    _blockedHash = ComputeBlockedHash();
                    _blockedHashDirty = false;
                }
                return _blockedHash;
            }
        }

        public NavigationGrid(Vector2 origin, int width, int height, float cellSize)
        {
            if (width <= 0 || height <= 0) throw new ArgumentException("栅格尺寸必须为正");
            if (cellSize <= 0f) throw new ArgumentException("栅格边长必须为正");

            Origin = origin;
            Width = width;
            Height = height;
            CellSize = cellSize;
            int cellCount = width * height;
            _blocked = new bool[cellCount];
            _gScore = new float[cellCount];
            _cameFrom = new int[cellCount];
            _closedVer = new int[cellCount];
            _seenVer = new int[cellCount];
            WalkableCells = cellCount;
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
            _blockedHashDirty = true;
            if (blocked) { BlockedCells++; WalkableCells--; }
            else { BlockedCells--; WalkableCells++; }
        }

        /// <summary>导出障碍位图（每 8 格打包为 1 字节）用于快照序列化。</summary>
        public byte[] ExportBlockedBitset()
        {
            int bitCount = _blocked.Length;
            var bytes = new byte[(bitCount + 7) / 8];
            for (int i = 0; i < bitCount; i++)
            {
                if (_blocked[i])
                    bytes[i >> 3] |= (byte)(1 << (i & 7));
            }
            return bytes;
        }

        /// <summary>从快照位图无损重建导航栅格。</summary>
        public static NavigationGrid FromBlockedBitset(
            Vector2 origin, int width, int height, float cellSize,
            byte[] bitset, int findPathCallCount = 0)
        {
            var grid = new NavigationGrid(origin, width, height, cellSize);
            int bitCount = grid._blocked.Length;
            int blockedCount = 0;
            if (bitset != null)
            {
                int limit = Math.Min(bitCount, bitset.Length * 8);
                for (int i = 0; i < limit; i++)
                {
                    if ((bitset[i >> 3] & (1 << (i & 7))) != 0)
                    {
                        grid._blocked[i] = true;
                        blockedCount++;
                    }
                }
            }
            grid.BlockedCells = blockedCount;
            grid.WalkableCells = bitCount - blockedCount;
            grid.FindPathCallCount = findPathCallCount;
            grid._blockedHashDirty = true;
            return grid;
        }

        uint ComputeBlockedHash()
        {
            const uint fnvOffset = 2166136261u;
            const uint fnvPrime = 16777619u;
            uint h = fnvOffset;
            void MixUInt(uint v)
            {
                h = (h ^ (v & 0xFF)) * fnvPrime;
                h = (h ^ ((v >> 8) & 0xFF)) * fnvPrime;
                h = (h ^ ((v >> 16) & 0xFF)) * fnvPrime;
                h = (h ^ ((v >> 24) & 0xFF)) * fnvPrime;
            }
            MixUInt(unchecked((uint)Width));
            MixUInt(unchecked((uint)Height));
            MixUInt(unchecked((uint)BitConverter.SingleToInt32Bits(Origin.x)));
            MixUInt(unchecked((uint)BitConverter.SingleToInt32Bits(Origin.y)));
            MixUInt(unchecked((uint)BitConverter.SingleToInt32Bits(CellSize)));
            for (int i = 0; i < _blocked.Length; i++)
                h = (h ^ (_blocked[i] ? 1u : 0u)) * fnvPrime;
            return h;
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
            FindPath(from, to, result, maxNodes);
            return result;
        }

        /// <summary>
        /// 零 GC 分配版本 A* 寻路：将航点直接写入 <paramref name="outWaypoints"/>。
        /// 返回写入的航点数量，0 表示无路径。
        /// </summary>
        public int FindPath(Vector2 from, Vector2 to, List<Vector2> outWaypoints, int maxNodes = 4096)
        {
            if (outWaypoints == null) throw new ArgumentNullException(nameof(outWaypoints));
            outWaypoints.Clear();
            FindPathCallCount++;

            var (sx, sy) = WorldToCell(from);
            var (gx, gy) = WorldToCell(to);

            if (!IsWalkable(sx, sy) || !IsWalkable(gx, gy)) return 0;
            if (sx == gx && sy == gy)
            {
                outWaypoints.Add(to);
                return 1;
            }

            _searchVersion++;
            if (_searchVersion == int.MaxValue)
            {
                Array.Clear(_closedVer, 0, _closedVer.Length);
                Array.Clear(_seenVer, 0, _seenVer.Length);
                _searchVersion = 1;
            }
            int ver = _searchVersion;

            var start = Index(sx, sy);
            var goal = Index(gx, gy);
            _seenVer[start] = ver;
            _gScore[start] = 0f;
            _cameFrom[start] = -1;

            // 二叉堆优先队列；float 相同值时按插入序定序，保证确定性
            _open.Clear();
            _open.Push(start, Heuristic(sx, sy, gx, gy));

            int expanded = 0;
            while (_open.Count > 0 && expanded < maxNodes)
            {
                var current = _open.Pop();
                if (current == goal) break;
                if (_closedVer[current] == ver) continue;
                _closedVer[current] = ver;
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
                    if (_closedVer[ni] == ver) continue;

                    var stepCost = (dx != 0 && dy != 0) ? 1.41421356f : 1f;
                    var tentative = _gScore[current] + stepCost;
                    if (_seenVer[ni] == ver && tentative >= _gScore[ni]) continue;

                    _seenVer[ni] = ver;
                    _cameFrom[ni] = current;
                    _gScore[ni] = tentative;
                    _open.Push(ni, tentative + Heuristic(nx, ny, gx, gy));
                }
            }

            if (_seenVer[goal] != ver || (_cameFrom[goal] == -1 && goal != start)) return 0;

            // 回溯
            _reversedScratch.Clear();
            var node = goal;
            while (node != -1 && node != start)
            {
                _reversedScratch.Add(node);
                node = _cameFrom[node];
            }
            if (node != start) return 0;

            for (int i = _reversedScratch.Count - 1; i >= 0; i--)
            {
                var idx = _reversedScratch[i];
                outWaypoints.Add(CellCenter(idx % Width, idx / Width));
            }

            if (outWaypoints.Count > 0 && (outWaypoints[outWaypoints.Count - 1] - to).sqrMagnitude > 0.01f)
                outWaypoints.Add(to);

            return outWaypoints.Count;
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

            public void Clear()
            {
                _items.Clear();
                _seq = 0;
            }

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
