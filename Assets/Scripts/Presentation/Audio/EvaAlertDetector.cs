using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Units;

namespace GlobalFire.Presentation.Audio
{
    /// <summary>经典模式 EVA 提示种类（GF-P1-15）。</summary>
    public enum EvaAlertKind
    {
        ConstructionComplete = 0,
        UnitReady = 1,
        LowPower = 2,
        HarvesterUnderAttack = 3,
        BaseUnderAttack = 4,
        BuildingLost = 5
    }

    public struct EvaAlert
    {
        public EvaAlertKind Kind;
        public Vector2 Position;
        public string DefId;
    }

    /// <summary>
    /// 纯表现层 EVA 提示检测器（GF-P1-15）：只比较相邻两帧 PresentationFrame 的本方单位/建筑与电力字段，
    /// 不接触模拟世界与模拟随机数。仅在经典建造模式（frame.ClassicConstruction）下产出提示：
    /// 建造完成（新本方建筑）、单位就绪（新本方单位）、电力不足（低电上升沿）、矿车遇袭 / 基地遇袭（本方矿车 / 建筑掉血，带冷却）、
    /// 建筑丢失（本方建筑消失或易主）。每帧每种提示最多一条。
    /// </summary>
    public sealed class EvaAlertDetector
    {
        struct Seen
        {
            public float Hp;
            public bool IsBuilding;
            public bool IsHarvester;
            public string DefId;
            public Vector2 Position;
        }

        public const int KindCount = 6;

        /// <summary>遇袭提示冷却（秒，表现层节流，非玩法数值）。</summary>
        public float UnderAttackCooldown { get; set; } = 10f;
        /// <summary>其他提示的最小重复间隔（秒）。</summary>
        public float RepeatInterval { get; set; } = 1f;
        /// <summary>视作矿车的定义 id（也会按采矿状态识别）。</summary>
        public HashSet<string> HarvesterDefIds { get; } =
            new(StringComparer.Ordinal) { "ra2_war_miner", "ra2_chrono_miner", "miner" };

        readonly Dictionary<int, Seen> _prev = new();
        readonly Dictionary<int, Seen> _cur = new();
        readonly float[] _lastAt = new float[KindCount];
        readonly bool[] _emitted = new bool[KindCount];
        bool _hasPrev;
        bool _prevLowPower;
        int _prevPlayer = int.MinValue;

        public EvaAlertDetector() { Reset(); }

        public void Reset()
        {
            _prev.Clear();
            _cur.Clear();
            _hasPrev = false;
            _prevLowPower = false;
            _prevPlayer = int.MinValue;
            for (int i = 0; i < KindCount; i++) _lastAt[i] = float.NegativeInfinity;
        }

        bool IsHarvester(in UnitView u) =>
            !u.IsBuilding && ((u.DefId != null && HarvesterDefIds.Contains(u.DefId)) ||
                              u.State == UnitState.MoveToMine || u.State == UnitState.Mining ||
                              u.State == UnitState.ReturnToRefinery);

        /// <summary>比较本帧与上一帧，把新提示追加到 output。返回追加数量。</summary>
        public int Detect(PresentationFrame frame, float now, List<EvaAlert> output)
        {
            if (frame == null || output == null) return 0;
            if (!frame.ClassicConstruction || frame.PlayerId != _prevPlayer)
            {
                bool classic = frame.ClassicConstruction;
                Reset();
                if (!classic) return 0;
                _prevPlayer = frame.PlayerId;
            }

            int player = frame.PlayerId;
            _cur.Clear();
            var units = frame.Units;
            for (int i = 0; i < units.Count; i++)
            {
                var u = units[i];
                if (u.OwnerId != player || u.Hp <= 0f) continue;
                _cur[u.Id] = new Seen
                {
                    Hp = u.Hp,
                    IsBuilding = u.IsBuilding,
                    IsHarvester = IsHarvester(u),
                    DefId = u.DefId,
                    Position = u.Position
                };
            }

            int added = 0;
            if (_hasPrev)
            {
                Array.Clear(_emitted, 0, KindCount);
                foreach (var kv in _cur)
                {
                    var c = kv.Value;
                    if (!_prev.TryGetValue(kv.Key, out var p))
                    {
                        added += Emit(c.IsBuilding ? EvaAlertKind.ConstructionComplete : EvaAlertKind.UnitReady, c, now, output);
                        continue;
                    }
                    if (c.Hp < p.Hp - 0.01f)
                    {
                        if (c.IsHarvester) added += Emit(EvaAlertKind.HarvesterUnderAttack, c, now, output);
                        else if (c.IsBuilding) added += Emit(EvaAlertKind.BaseUnderAttack, c, now, output);
                    }
                }
                foreach (var kv in _prev)
                {
                    if (kv.Value.IsBuilding && !_cur.ContainsKey(kv.Key))
                        added += Emit(EvaAlertKind.BuildingLost, kv.Value, now, output);
                }
                bool low = frame.ClassicPower && frame.LowPower;
                if (low && !_prevLowPower)
                    added += Emit(EvaAlertKind.LowPower, default, now, output);
            }

            _prevLowPower = frame.ClassicPower && frame.LowPower;
            _prev.Clear();
            foreach (var kv in _cur) _prev[kv.Key] = kv.Value;
            _hasPrev = true;
            return added;
        }

        int Emit(EvaAlertKind kind, in Seen s, float now, List<EvaAlert> output)
        {
            int k = (int)kind;
            if (_emitted[k]) return 0;
            bool underAttack = kind == EvaAlertKind.HarvesterUnderAttack || kind == EvaAlertKind.BaseUnderAttack;
            float gap = underAttack ? UnderAttackCooldown : RepeatInterval;
            if (now - _lastAt[k] < gap) return 0;
            _emitted[k] = true;
            _lastAt[k] = now;
            output.Add(new EvaAlert { Kind = kind, Position = s.Position, DefId = s.DefId });
            return 1;
        }
    }
}
