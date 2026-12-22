using System;
using System.Collections.Generic;
using GlobalFire.Economy;
using GlobalFire.Net;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 遭遇战与冒烟测试用的占点 AI 驱动器（标准指令化版本）。
    ///
    /// 严禁直接修改 UnitRuntime.MoveTarget / HasMoveOrder / TargetUnitId：
    /// 所有 AI 决策一律生成标准 PlayerCommand 并通过指令提交委托入队，
    /// 统一交由 CommandExecutor / 网络指令链路执行，为后续断线 AI 托管与联机确定性铺路。
    /// </summary>
    public sealed class SkirmishAiDirector
    {
        readonly Dictionary<int, int> _captureAssign = new();

        public Action<PlayerCommand> SubmitCommand { get; set; }

        public SkirmishAiDirector(Action<PlayerCommand> submitCommand = null)
        {
            SubmitCommand = submitCommand;
        }

        public void Clear() => _captureAssign.Clear();

        public int Step(GameWorld world, bool controlPlayer0, bool controlPlayer1) =>
            Step(world, controlPlayer0, controlPlayer1, SubmitCommand);

        public int Step(GameWorld world, bool controlPlayer0, bool controlPlayer1, Action<PlayerCommand> submitCommand)
        {
            if (world == null || world.IsOver || submitCommand == null) return 0;

            var commands = new List<PlayerCommand>(4);
            CollectCommands(world, controlPlayer0, controlPlayer1, commands);
            for (int i = 0; i < commands.Count; i++)
                submitCommand(commands[i]);
            return commands.Count;
        }

        public void CollectCommands(GameWorld world, bool controlPlayer0, bool controlPlayer1, List<PlayerCommand> output)
        {
            if (world == null || world.IsOver || output == null) return;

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

                    output.Add(CommandCodec.FromMove(new MoveCommand
                    {
                        PlayerId = owner,
                        Tick = world.Tick,
                        UnitId = u.Id,
                        TargetX = best.Position.x,
                        TargetY = best.Position.y
                    }));
                    _captureAssign[u.Id] = best.Id;
                    assigned++;
                }
            }
        }
    }
}
