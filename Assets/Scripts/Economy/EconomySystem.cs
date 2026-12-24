using System;
using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;

namespace GlobalFire.Economy
{
    public enum StructureKind
    {
        OilRig,     // 超级油井：中央争夺点，资源+战术点
        Beacon,     // 信标：计分点
        HQ,         // 主基地
        Expansion   // 扩张资源点：红警式分矿，产出资源但不计分
    }

    /// <summary>可占领地块：超级油井、胜利信标、主基地</summary>
    public class CapturePoint
    {
        public int Id;
        public StructureKind Kind;
        public Vector2 Position;
        public float CaptureRadius;
        public int OwnerId = -1;            // -1 = 中立
        public float CaptureProgress;       // 0..1，仅对当前争夺方有效
        public int ContestedBy = -1;
        public float ScoreWeight;           // 信标计分权重
        public float TacticalRate;          // 油井：每秒战术点
        public float ResourceRate;          // 油井：每秒资源
        public bool Destroyed;
        public int LinkedUnitId = -1;       // 建筑被摧毁则失效

        public bool IsNeutral => OwnerId < 0;
        public bool IsCapturedBy(int player) => OwnerId == player;
    }

    /// <summary>经济与占点系统</summary>
    public class EconomySystem
    {
        readonly DataManager _data;
        readonly int[] _presenceScratch = new int[16];
        readonly Dictionary<int, float> _resourceAccum = new();
        readonly Dictionary<int, float> _tacticalAccum = new();
        readonly Dictionary<int, float> _gatherMultipliers = new();

        public Dictionary<int, int> Resources { get; } = new();
        public Dictionary<int, int> TacticalPoints { get; } = new();
        public List<CapturePoint> Points { get; } = new();

        public float BeaconScorePerSecond { get; set; } = 20f;
        /// <summary>对局模式开关：classic_ra2 下信标不计分。</summary>
        public bool BeaconScoringEnabled { get; set; } = true;
        /// <summary>对局模式开关：classic_ra2 下油井/扩张点不产出（由采矿收入替代）。</summary>
        public bool PointIncomeEnabled { get; set; } = true;
        public Dictionary<int, float> Score { get; } = new();

        readonly List<(int owner, int pointId)> _captureEvents = new();
        public IReadOnlyList<(int owner, int pointId)> CaptureEvents => _captureEvents;
        public IReadOnlyDictionary<int, float> ResourceAccumulators => _resourceAccum;
        public IReadOnlyDictionary<int, float> TacticalAccumulators => _tacticalAccum;
        public IReadOnlyDictionary<int, float> GatherMultipliers => _gatherMultipliers;

        public EconomySystem(DataManager data)
        {
            _data = data;
        }

        public void RegisterPlayer(int playerId, int startResources, int startTactical, float gatherMultiplier = 1f)
        {
            Resources[playerId] = startResources;
            TacticalPoints[playerId] = startTactical;
            Score[playerId] = 0f;
            _resourceAccum[playerId] = 0f;
            _tacticalAccum[playerId] = 0f;
            _gatherMultipliers[playerId] = gatherMultiplier > 0f ? gatherMultiplier : 1f;
        }

        public float GetGatherMultiplier(int playerId) =>
            _gatherMultipliers.TryGetValue(playerId, out var m) && m > 0f ? m : 1f;

        public void AddResource(int playerId, int amount)
        {
            if (!Resources.ContainsKey(playerId)) return;
            Resources[playerId] = Mathf.Max(0, Resources[playerId] + amount);
            EventBus.Publish(new ResourceChanged
            {
                OwnerId = playerId,
                Amount = Resources[playerId],
                TacticalPoints = TacticalPoints.TryGetValue(playerId, out var t) ? t : 0
            });
        }

        public void AddTactical(int playerId, int amount)
        {
            if (!TacticalPoints.ContainsKey(playerId)) return;
            TacticalPoints[playerId] = Mathf.Max(0, TacticalPoints[playerId] + amount);
        }

        public bool TrySpend(int playerId, int resource, int tactical)
        {
            if (Resources.TryGetValue(playerId, out var r) && r < resource) return false;
            if (TacticalPoints.TryGetValue(playerId, out var t) && t < tactical) return false;
            Resources[playerId] -= resource;
            TacticalPoints[playerId] -= tactical;
            return true;
        }

        public CapturePoint AddPoint(StructureKind kind, Vector2 pos, float radius)
        {
            var p = new CapturePoint
            {
                Id = Points.Count,
                Kind = kind,
                Position = pos,
                CaptureRadius = radius
            };

            switch (kind)
            {
                case StructureKind.OilRig:
                    p.TacticalRate = 4f;
                    p.ResourceRate = 15f;
                    break;
                case StructureKind.Beacon:
                    p.ScoreWeight = 1f;
                    break;
                case StructureKind.Expansion:
                    // 扩张点只产资源，不计分（对应红警的分矿）
                    p.ResourceRate = 8f;
                    break;
            }

            Points.Add(p);
            return p;
        }

        /// <summary>每 tick 推进占领与产出</summary>
        public void Tick(GameClock clock, IReadOnlyList<UnitRuntime> units)
        {
            foreach (var p in Points)
            {
                if (p.Destroyed) continue;

                // 统计持有范围内的各阵营单位（复用预分配缓冲避免每点每 tick 堆分配）
                Array.Clear(_presenceScratch, 0, _presenceScratch.Length);
                float capRadiusSq = p.CaptureRadius * p.CaptureRadius;

                for (int i = 0; i < units.Count; i++)
                {
                    var u = units[i];
                    if (u.IsDead || u.IsBuilding) continue;
                    if ((u.Position - p.Position).sqrMagnitude > capRadiusSq) continue;
                    if (u.OwnerId < 0 || u.OwnerId >= _presenceScratch.Length) continue;
                    _presenceScratch[u.OwnerId]++;
                }

                // 找出唯一在场方
                int sole = -1;
                int presentCount = 0;
                for (int i = 0; i < _presenceScratch.Length; i++)
                {
                    if (_presenceScratch[i] > 0) { presentCount++; sole = i; }
                }

                if (presentCount == 1 && sole != p.OwnerId)
                {
                    p.ContestedBy = sole;
                    p.CaptureProgress += clock.FixedStep * 0.15f; // ~6.7 秒占满
                    if (p.CaptureProgress >= 1f)
                    {
                        p.OwnerId = sole;
                        p.CaptureProgress = 0f;
                        p.ContestedBy = -1;
                        _captureEvents.Add((sole, p.Id));
                        EventBus.Publish(new StructureCaptured
                        {
                            StructureId = p.Id,
                            OwnerId = sole,
                            Kind = p.Kind.ToString()
                        });
                    }
                }
                else if (presentCount > 1)
                {
                    // 双方争夺：进度冻结
                    p.ContestedBy = -2;
                }
                else if (presentCount == 0)
                {
                    p.ContestedBy = -1;
                }

                // 产出与计分：使用小数累加器防止每 tick 取整失真
                if (!p.IsNeutral)
                {
                    if ((p.Kind == StructureKind.OilRig || p.Kind == StructureKind.Expansion) && PointIncomeEnabled)
                    {
                        if (p.ResourceRate > 0f)
                        {
                            float gatherMult = GetGatherMultiplier(p.OwnerId);
                            _resourceAccum.TryGetValue(p.OwnerId, out float resAcc);
                            resAcc += p.ResourceRate * gatherMult * clock.FixedStep;
                            int wholeRes = Mathf.FloorToInt(resAcc + 1e-5f);
                            if (wholeRes > 0)
                            {
                                AddResource(p.OwnerId, wholeRes);
                                resAcc = Mathf.Max(0f, resAcc - wholeRes);
                            }
                            _resourceAccum[p.OwnerId] = resAcc;
                        }

                        if (p.TacticalRate > 0f)
                        {
                            _tacticalAccum.TryGetValue(p.OwnerId, out float tacAcc);
                            tacAcc += p.TacticalRate * clock.FixedStep;
                            int wholeTac = Mathf.FloorToInt(tacAcc + 1e-5f);
                            if (wholeTac > 0)
                            {
                                AddTactical(p.OwnerId, wholeTac);
                                tacAcc = Mathf.Max(0f, tacAcc - wholeTac);
                            }
                            _tacticalAccum[p.OwnerId] = tacAcc;
                        }
                    }
                    else if (p.Kind == StructureKind.Beacon && BeaconScoringEnabled)
                    {
                        AddScore(p.OwnerId, BeaconScorePerSecond * p.ScoreWeight * clock.FixedStep);
                    }
                }
            }
        }

        public void AddScore(int playerId, float amount)
        {
            if (!Score.ContainsKey(playerId)) Score[playerId] = 0f;
            Score[playerId] += amount;
        }

        public int CountControlled(int playerId, StructureKind kind)
        {
            int n = 0;
            foreach (var p in Points)
                if (!p.Destroyed && p.OwnerId == playerId && p.Kind == kind) n++;
            return n;
        }

        public CapturePoint FindPoint(StructureKind kind, Func<CapturePoint, bool> pred = null)
        {
            foreach (var p in Points)
                if (p.Kind == kind && (pred == null || pred(p))) return p;
            return null;
        }

        /// <summary>快照重建前清空经济状态。</summary>
        public void ClearForRestore(float beaconScorePerSecond)
        {
            Resources.Clear();
            TacticalPoints.Clear();
            Score.Clear();
            _resourceAccum.Clear();
            _tacticalAccum.Clear();
            _gatherMultipliers.Clear();
            Points.Clear();
            _captureEvents.Clear();
            BeaconScorePerSecond = beaconScorePerSecond;
        }

        /// <summary>快照恢复专用：恢复玩家资源/战术点/分数/小数采集累加器与采集倍率。</summary>
        public void RestorePlayerEconomy(
            int playerId,
            int resources,
            int tactical,
            float score,
            float resourceAccum,
            float tacticalAccum,
            float gatherMultiplier)
        {
            Resources[playerId] = resources;
            TacticalPoints[playerId] = tactical;
            Score[playerId] = score;
            _resourceAccum[playerId] = resourceAccum;
            _tacticalAccum[playerId] = tacticalAccum;
            _gatherMultipliers[playerId] = gatherMultiplier > 0f ? gatherMultiplier : 1f;
        }

        /// <summary>快照恢复专用：按原顺序恢复占领点位。</summary>
        public void RestorePoint(CapturePoint point)
        {
            if (point != null) Points.Add(point);
        }

        /// <summary>快照恢复专用：恢复占领事件日志。</summary>
        public void RestoreCaptureEvent(int owner, int pointId) =>
            _captureEvents.Add((owner, pointId));
    }
}
