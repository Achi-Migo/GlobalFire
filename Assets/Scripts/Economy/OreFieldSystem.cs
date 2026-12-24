using System.Collections.Generic;
using System.IO;
using UnityEngine;
using GlobalFire.Core;

namespace GlobalFire.Economy
{
    /// <summary>矿石/宝石矿地块。Amount 为剩余矿量（矿石单位）。</summary>
    public class OreCell
    {
        public int Id;
        public Vector2 Position;
        public bool IsGem;
        public int Amount;
        public int Capacity;
        public float RegenAccum;
    }

    /// <summary>
    /// 红警2 经典矿区（classic_ra2，gamemodes.json oreEconomyEnabled）。
    /// 容量、宝石价值倍率与再生速率全部来自 gameplay.json；再生为定长步进的确定性累加，不使用随机数。
    /// </summary>
    public class OreFieldSystem
    {
        readonly DataManager _data;
        int _nextId = 1;

        public bool Enabled { get; set; }
        public List<OreCell> Cells { get; } = new();

        public OreFieldSystem(DataManager data)
        {
            _data = data;
        }

        GameplaySettings G => _data.Gameplay;

        public OreCell AddCell(Vector2 pos, bool gem)
        {
            int cap = gem ? G.gemCellCapacity : G.oreCellCapacity;
            var c = new OreCell { Id = _nextId++, Position = pos, IsGem = gem, Amount = cap, Capacity = cap };
            Cells.Add(c);
            return c;
        }

        public OreCell Find(int id)
        {
            for (int i = 0; i < Cells.Count; i++)
                if (Cells[i].Id == id) return Cells[i];
            return null;
        }

        /// <summary>离 from 最近且仍有矿的地块（距离相同按 id 小者优先，保证确定性）。</summary>
        public OreCell FindNearest(Vector2 from)
        {
            OreCell best = null;
            float bestD = float.MaxValue;
            for (int i = 0; i < Cells.Count; i++)
            {
                var c = Cells[i];
                if (c.Amount <= 0) continue;
                float d = (c.Position - from).sqrMagnitude;
                if (d < bestD || (d == bestD && best != null && c.Id < best.Id))
                {
                    bestD = d;
                    best = c;
                }
            }
            return best;
        }

        public int Take(OreCell c, int want)
        {
            int n = Mathf.Clamp(want, 0, c.Amount);
            c.Amount -= n;
            return n;
        }

        /// <summary>矿量折算资金：宝石按 gemValueMultiplier 计价。</summary>
        public int ValueOf(OreCell c, int units) =>
            Mathf.RoundToInt(units * (c.IsGem ? G.gemValueMultiplier : 1f));

        public void Tick(float dt)
        {
            if (!Enabled) return;
            for (int i = 0; i < Cells.Count; i++)
            {
                var c = Cells[i];
                float rate = c.IsGem ? G.gemRegenPerSecond : G.oreRegenPerSecond;
                if (rate <= 0f || c.Amount >= c.Capacity)
                {
                    c.RegenAccum = 0f;
                    continue;
                }
                c.RegenAccum += rate * dt;
                int whole = Mathf.FloorToInt(c.RegenAccum);
                if (whole <= 0) continue;
                c.RegenAccum -= whole;
                c.Amount = Mathf.Min(c.Capacity, c.Amount + whole);
            }
        }

        public void Write(BinaryWriter w)
        {
            w.Write(_nextId);
            w.Write(Cells.Count);
            for (int i = 0; i < Cells.Count; i++)
            {
                var c = Cells[i];
                w.Write(c.Id);
                w.Write(c.Position.x);
                w.Write(c.Position.y);
                w.Write(c.IsGem);
                w.Write(c.Amount);
                w.Write(c.Capacity);
                w.Write(c.RegenAccum);
            }
        }

        public void Read(BinaryReader r)
        {
            Cells.Clear();
            _nextId = r.ReadInt32();
            int n = r.ReadInt32();
            for (int i = 0; i < n; i++)
            {
                Cells.Add(new OreCell
                {
                    Id = r.ReadInt32(),
                    Position = new Vector2(r.ReadSingle(), r.ReadSingle()),
                    IsGem = r.ReadBoolean(),
                    Amount = r.ReadInt32(),
                    Capacity = r.ReadInt32(),
                    RegenAccum = r.ReadSingle()
                });
            }
        }
    }
}
