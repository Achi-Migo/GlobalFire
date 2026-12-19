using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Economy;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 遭遇战与冒烟测试用的占点 AI 驱动器。
    /// 纯真人联机对局与手操接管状态下默认停用，避免抢占玩家微操指令。
    /// </summary>
    public sealed class SkirmishAiDirector
    {
        readonly Dictionary<int, int> _captureAssign = new();

        public void Clear() => _captureAssign.Clear();

        public void Step(GameWorld world, bool controlPlayer0, bool controlPlayer1)
        {
            if (world == null || world.IsOver) return;
            for (int owner = 0; owner < 2; owner++)
            {
                if (owner == 0 && !controlPlayer0) continue;
                if (owner == 1 && !controlPlayer1) continue;

                CapturePoint best = null;
                float bestDist = float.MaxValue;
                foreach (var p in world.Economy.Points)
                {
                    if (p.Destroyed || p.Kind != StructureKind.Beacon) continue;
                    if (p.OwnerId == owner) continue;
                    float minD = float.MaxValue;
                    foreach (var u in world.Combat.Units)
                    {
                        if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;
                        var d = (u.Position - p.Position).magnitude;
                        if (d < minD) minD = d;
                    }
                    if (minD < bestDist) { bestDist = minD; best = p; }
                }
                if (best == null) continue;

                int assigned = 0;
                foreach (var u in world.Combat.Units)
                {
                    if (assigned >= 2) break;
                    if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;
                    if (_captureAssign.TryGetValue(u.Id, out var assignedId) && assignedId == best.Id)
                    {
                        assigned++;
                        continue;
                    }

                    u.TargetUnitId = -1;
                    u.HasMoveOrder = true;
                    u.MoveTarget = best.Position;
                    _captureAssign[u.Id] = best.Id;
                    assigned++;
                }
            }
        }
    }
}
