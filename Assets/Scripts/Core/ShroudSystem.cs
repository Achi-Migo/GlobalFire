using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Units;

namespace GlobalFire.Core
{
    /// <summary>
    /// 红警2 经典黑幕（classic_ra2，gamemodes.json shroudEnabled）。GF-P1-09。
    /// 地图按 gameplay.json shroudCellSize 划格；每个逻辑帧按己方存活单位视野（UnitDef.view）计算当前可见格，
    /// 可见格永久并入已探索（黑幕揭开不恢复）；离开视野后回到“已探索但不可见”的战争迷雾。
    /// 已探索状态进入快照与校验和；可见状态完全由存活单位推导，无需快照。
    /// </summary>
    public class ShroudSystem
    {
        readonly SortedDictionary<int, bool[]> _explored = new();
        readonly SortedDictionary<int, bool[]> _visible = new();

        public bool Enabled { get; set; }
        public float CellSize { get; }
        public int Width { get; }
        public int Height { get; }
        public Vector2 Origin { get; }

        public ShroudSystem(DataManager data)
        {
            float cell = data?.Gameplay != null ? data.Gameplay.shroudCellSize : 0f;
            CellSize = cell > 0f ? cell : MapBuilder.NavCellSize;
            Width = Mathf.CeilToInt(MapBuilder.MapSize / CellSize);
            Height = Width;
            Origin = new Vector2(-MapBuilder.Half, -MapBuilder.Half);
        }

        public void RegisterPlayer(int playerId)
        {
            if (_explored.ContainsKey(playerId)) return;
            _explored[playerId] = new bool[Width * Height];
            _visible[playerId] = new bool[Width * Height];
        }

        public bool TryCell(Vector2 pos, out int index)
        {
            index = -1;
            if (!float.IsFinite(pos.x) || !float.IsFinite(pos.y)) return false;
            int x = Mathf.FloorToInt((pos.x - Origin.x) / CellSize);
            int y = Mathf.FloorToInt((pos.y - Origin.y) / CellSize);
            if (x < 0 || y < 0 || x >= Width || y >= Height) return false;
            index = y * Width + x;
            return true;
        }

        public bool IsExplored(int playerId, Vector2 pos) =>
            !Enabled || (_explored.TryGetValue(playerId, out var e) && TryCell(pos, out var i) && e[i]);

        public bool IsVisible(int playerId, Vector2 pos) =>
            !Enabled || (_visible.TryGetValue(playerId, out var v) && TryCell(pos, out var i) && v[i]);

        public int ExploredCount(int playerId)
        {
            if (!_explored.TryGetValue(playerId, out var e)) return 0;
            int n = 0;
            for (int i = 0; i < e.Length; i++) if (e[i]) n++;
            return n;
        }

        /// <summary>只读拷贝（供 PresentationFrame 下发）。未注册玩家输出空表。</summary>
        public void CopyTo(int playerId, List<bool> explored, List<bool> visible)
        {
            explored.Clear();
            visible.Clear();
            if (!_explored.TryGetValue(playerId, out var e)) return;
            var v = _visible[playerId];
            explored.AddRange(e);
            visible.AddRange(v);
        }

        /// <summary>每帧按存活单位刷新可见格并累积已探索格。</summary>
        public void Update(IReadOnlyList<UnitRuntime> alive)
        {
            if (!Enabled) return;
            foreach (var kv in _visible) Array.Clear(kv.Value, 0, kv.Value.Length);
            for (int i = 0; i < alive.Count; i++)
            {
                var u = alive[i];
                if (u == null || u.IsDead || u.Def == null || u.Def.view <= 0f) continue;
                if (!_visible.TryGetValue(u.OwnerId, out var vis)) continue;
                Reveal(vis, _explored[u.OwnerId], u.Position, u.Def.view);
            }
        }

        void Reveal(bool[] vis, bool[] exp, Vector2 c, float r)
        {
            int x0 = Mathf.Max(0, Mathf.FloorToInt((c.x - r - Origin.x) / CellSize));
            int x1 = Mathf.Min(Width - 1, Mathf.FloorToInt((c.x + r - Origin.x) / CellSize));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((c.y - r - Origin.y) / CellSize));
            int y1 = Mathf.Min(Height - 1, Mathf.FloorToInt((c.y + r - Origin.y) / CellSize));
            float r2 = r * r;
            for (int y = y0; y <= y1; y++)
            {
                for (int x = x0; x <= x1; x++)
                {
                    // 格子与视野圆相交（取格内离圆心最近点）即可见
                    float nx = Mathf.Clamp(c.x, Origin.x + x * CellSize, Origin.x + (x + 1) * CellSize);
                    float ny = Mathf.Clamp(c.y, Origin.y + y * CellSize, Origin.y + (y + 1) * CellSize);
                    float dx = nx - c.x, dy = ny - c.y;
                    if (dx * dx + dy * dy > r2) continue;
                    int idx = y * Width + x;
                    vis[idx] = true;
                    exp[idx] = true;
                }
            }
        }

        public void Write(BinaryWriter bw)
        {
            if (!Enabled) { bw.Write(0); return; }
            bw.Write(_explored.Count);
            foreach (var kv in _explored)
            {
                bw.Write(kv.Key);
                var e = kv.Value;
                var bytes = new byte[(e.Length + 7) / 8];
                for (int i = 0; i < e.Length; i++)
                    if (e[i]) bytes[i >> 3] |= (byte)(1 << (i & 7));
                bw.Write(e.Length);
                bw.Write(bytes);
            }
        }

        public void Read(BinaryReader br)
        {
            _explored.Clear();
            _visible.Clear();
            int n = br.ReadInt32();
            for (int k = 0; k < n; k++)
            {
                int owner = br.ReadInt32();
                int len = br.ReadInt32();
                var bytes = br.ReadBytes((len + 7) / 8);
                var e = new bool[Width * Height];
                for (int i = 0; i < len && i < e.Length; i++)
                    e[i] = (bytes[i >> 3] & (1 << (i & 7))) != 0;
                _explored[owner] = e;
                _visible[owner] = new bool[Width * Height];
            }
        }
    }
}
