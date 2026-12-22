using System;
using System.Collections.Generic;
using UnityEngine;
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

        /// <summary>AI 难度档：0=Easy, 1=Normal, 2=Hard。</summary>
        public int DifficultyLevel { get; set; } = 1;

        /// <summary>当前难度对应的决策周期（逻辑 tick）。</summary>
        public int DecisionIntervalTicks => DifficultyLevel switch
        {
            0 => 45,
            2 => 12,
            _ => 20
        };

        /// <summary>当前难度单信标最大指派单位数。</summary>
        int MaxAssignPerBeacon => DifficultyLevel switch
        {
            0 => 1,
            2 => 4,
            _ => 2
        };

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

                // 清理已死亡或已占领目标点的旧指派，防止单位占完己方信标后原地挂机
                CapturePoint best = null;
                float bestDist = float.MaxValue;
                CapturePoint contested = null;
                float contestedDist = float.MaxValue;
                var spawnPos = MapBuilder.PlayerSpawn(owner);

                foreach (var p in world.Economy.Points)
                {
                    if (p.Destroyed) continue;
                    if (p.OwnerId == owner) continue;
                    if (p.Kind == StructureKind.Beacon)
                    {
                        float minD = float.MaxValue;
                        foreach (var u in world.Combat.Units)
                        {
                            if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;
                            var d = (u.Position - p.Position).magnitude;
                            if (d < minD) minD = d;
                        }
                        if (minD < bestDist) { bestDist = minD; best = p; }
                    }
                    else if (p.Kind == StructureKind.OilRig)
                    {
                        float d = (p.Position - spawnPos).magnitude;
                        if (d < contestedDist) { contestedDist = d; contested = p; }
                    }
                }

                // 优先派主力去最近的未占信标；其余空闲战斗单位（Normal/Hard）向油井/敌方信标或敌方基地发起攻移
                Vector2 fallbackTarget = contested != null
                    ? contested.Position
                    : MapBuilder.PlayerHq(1 - owner);
                int assigned = 0;
                int maxAssign = MaxAssignPerBeacon;
                foreach (var u in world.Combat.Units)
                {
                    if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;

                    if (best != null && assigned < maxAssign)
                    {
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
                        continue;
                    }

                    // Normal/Hard：剩余未占领信标的空闲战斗单位推进中路争夺与接敌
                    if (DifficultyLevel >= 1 && !u.HasAttackMoveOrder && !u.HasMoveOrder && u.TargetUnitId < 0)
                    {
                        Vector2 pushTarget = best != null ? best.Position : fallbackTarget;
                        int targetKey = best != null ? best.Id : (contested != null ? contested.Id : -100 - owner);
                        if (_captureAssign.TryGetValue(u.Id, out var prevKey) && prevKey == targetKey)
                            continue;

                        output.Add(CommandCodec.FromAttackMove(new AttackMoveCommand
                        {
                            PlayerId = owner,
                            Tick = world.Tick,
                            UnitId = u.Id,
                            TargetX = pushTarget.x,
                            TargetY = pushTarget.y
                        }));
                        _captureAssign[u.Id] = targetKey;
                    }
                }

                // Hard 难度额外主动补充兵力（仍走标准 Train 指令）
                if (DifficultyLevel >= 2 && world.Tick > 0 && world.Tick % 60 == 0)
                {
                    string unitDef = (world.Tick / 60) % 3 == 0 ? "tank" : "rifle";
                    output.Add(new PlayerCommand
                    {
                        Kind = CommandKind.Train,
                        PlayerId = owner,
                        Tick = world.Tick,
                        StrA = unitDef,
                        X = spawnPos.x,
                        Y = spawnPos.y
                    });
                }
            }
        }
    }
}
