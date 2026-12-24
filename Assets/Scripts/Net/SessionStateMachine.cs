using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Net
{
    /// <summary>
    /// 会话状态机。纯 C#，不依赖 Photon，因此可单元测试。
    ///
    /// 设计要点（对齐设计文档 §7 同步分层）：
    /// - 客户端只发指令，不直接改游戏状态
    /// - 状态迁移有严格白名单，非法迁移被拒绝并记录
    /// - 任何异常都能落到 Disconnected，便于统一处理
    /// </summary>
    public class SessionStateMachine
    {
        public SessionState State { get; private set; } = SessionState.Offline;
        public string LastError { get; private set; } = "";

        /// <summary>状态变化回调，参数为 (旧状态, 新状态)。</summary>
        public event Action<SessionState, SessionState> StateChanged;

        /// <summary>合法的状态迁移表。</summary>
        static readonly Dictionary<SessionState, SessionState[]> Allowed = new()
        {
            [SessionState.Offline] = new[] { SessionState.Lobby },
            [SessionState.Lobby] = new[] { SessionState.Connecting, SessionState.Offline },
            [SessionState.Connecting] = new[] { SessionState.WaitingPeers, SessionState.InMatch, SessionState.Disconnected, SessionState.Lobby },
            [SessionState.WaitingPeers] = new[] { SessionState.Ready, SessionState.InMatch, SessionState.Disconnected, SessionState.Lobby },
            [SessionState.Ready] = new[] { SessionState.InMatch, SessionState.Disconnected, SessionState.Lobby },
            [SessionState.InMatch] = new[] { SessionState.Ended, SessionState.Disconnected },
            [SessionState.Disconnected] = new[] { SessionState.Lobby, SessionState.Offline },
            [SessionState.Ended] = new[] { SessionState.Offline, SessionState.Lobby },
        };

        public bool CanTransition(SessionState to)
        {
            return Allowed.TryGetValue(State, out var list) && Array.IndexOf(list, to) >= 0;
        }

        /// <summary>尝试迁移。非法迁移返回 false 并设置 LastError。</summary>
        public bool TryTransition(SessionState to)
        {
            if (!CanTransition(to))
            {
                LastError = $"非法状态迁移 {State} -> {to}";
                return false;
            }

            var from = State;
            State = to;
            LastError = "";
            StateChanged?.Invoke(from, to);
            return true;
        }

        /// <summary>进入掉线状态。任何状态都允许，便于统一容错。</summary>
        public void Fail(string reason)
        {
            if (State == SessionState.Disconnected) { LastError = reason; return; }
            var from = State;
            State = SessionState.Disconnected;
            LastError = reason ?? "";
            StateChanged?.Invoke(from, SessionState.Disconnected);
        }

        public void Reset()
        {
            var from = State;
            State = SessionState.Offline;
            LastError = "";
            if (from != SessionState.Offline)
                StateChanged?.Invoke(from, SessionState.Offline);
        }
    }

    /// <summary>
    /// 指令校验：服务端收到客户端指令时先过一遍。
    /// 防止越权（操作别人单位）、超范围（坐标跑出地图或 NaN/Infinity）、过频（每 tick 指令数超限）。
    /// </summary>
    public class CommandValidator
    {
        public int MaxCommandsPerTick = 32;
        public int MaxFutureTickDrift = 2;
        public int MaxPastTickWindow = 120;
        public int MaxBatchSize = 128;
        public float MapHalf = MapBuilder.Half;

        readonly Dictionary<(int player, int tick), int> _counts = new();

        /// <summary>校验通过返回 null，否则返回错误原因。</summary>
        public string Validate(PlayerCommand cmd, int authoritativeTick)
        {
            // 1. 玩家号合法
            if (cmd.PlayerId < 0 || cmd.PlayerId > 1)
                return $"非法玩家号 {cmd.PlayerId}";

            // 2. tick 合理窗口：禁止负数、过旧重放或来自未来太远
            if (cmd.Tick < 0)
                return $"非法负 tick={cmd.Tick}";
            if (cmd.Tick > authoritativeTick + MaxFutureTickDrift)
                return $"指令来自未来 tick={cmd.Tick}，服务端={authoritativeTick}";
            if (authoritativeTick - cmd.Tick > MaxPastTickWindow)
                return $"指令过期 tick={cmd.Tick}，服务端={authoritativeTick}";

            // 3. 坐标必须有限且在地图内（先判 IsFinite 防止 NaN 绕过 > 比较）
            if (!float.IsFinite(cmd.X) || !float.IsFinite(cmd.Y))
                return $"非法非有限坐标 ({cmd.X},{cmd.Y})";
            if (Mathf.Abs(cmd.X) > MapHalf || Mathf.Abs(cmd.Y) > MapHalf)
                return $"坐标越界 ({cmd.X},{cmd.Y})";

            // 4. 批量移动负载合法性
            if (cmd.Kind == CommandKind.MoveBatch || cmd.Kind == CommandKind.AttackMoveBatch)
            {
                if (cmd.UnitIds == null || cmd.UnitIds.Length == 0 || cmd.UnitIds.Length > MaxBatchSize)
                    return $"非法批量单位列表 count={cmd.UnitIds?.Length ?? 0}";
            }

            // 5. 每权威 tick 指令数限制：按服务端 tick 计数，禁止用客户端自报 tick 绕过
            var key = (cmd.PlayerId, authoritativeTick);
            _counts.TryGetValue(key, out var n);
            if (n >= MaxCommandsPerTick)
                return $"tick={authoritativeTick} 指令过多（>{MaxCommandsPerTick}）";
            _counts[key] = n + 1;

            return null;
        }

        /// <summary>清理旧 tick 的计数，避免无限增长。</summary>
        public void PruneBefore(int tick)
        {
            var stale = new List<(int, int)>();
            foreach (var k in _counts.Keys)
                if (k.tick < tick) stale.Add(k);
            foreach (var k in stale) _counts.Remove(k);
        }

        public void Clear() => _counts.Clear();
    }

    /// <summary>
    /// 指令执行器：把校验过的指令应用到 GameWorld。
    /// 客户端与服务端跑同一份代码，但只有服务端会真正调用。
    /// </summary>
    public class CommandExecutor
    {
        readonly GameWorld _world;

        public CommandExecutor(GameWorld world) => _world = world;

        /// <summary>执行指令，返回是否成功。</summary>
        public bool Execute(PlayerCommand cmd)
        {
            switch (cmd.Kind)
            {
                case CommandKind.Move:
                    return ApplyMoveOrder(cmd.IntA, cmd.PlayerId, new Vector2(cmd.X, cmd.Y), ParseAttackEnemyId(cmd.StrA));

                case CommandKind.AttackMove:
                    return ApplyAttackMoveOrder(cmd.IntA, cmd.PlayerId, new Vector2(cmd.X, cmd.Y));

                case CommandKind.MoveBatch:
                {
                    if (cmd.UnitIds == null || cmd.UnitIds.Length == 0) return false;
                    int enemyId = ParseAttackEnemyId(cmd.StrA);
                    var baseTarget = new Vector2(cmd.X, cmd.Y);
                    int count = cmd.UnitIds.Length;
                    bool anyApplied = false;
                    for (int i = 0; i < count; i++)
                    {
                        var dest = enemyId >= 0 ? baseTarget : ComputeFormationTarget(baseTarget, i, count);
                        if (ApplyMoveOrder(cmd.UnitIds[i], cmd.PlayerId, dest, enemyId))
                            anyApplied = true;
                    }
                    return anyApplied;
                }

                case CommandKind.AttackMoveBatch:
                {
                    if (cmd.UnitIds == null || cmd.UnitIds.Length == 0) return false;
                    var baseTarget = new Vector2(cmd.X, cmd.Y);
                    int count = cmd.UnitIds.Length;
                    bool anyApplied = false;
                    for (int i = 0; i < count; i++)
                    {
                        var dest = ComputeFormationTarget(baseTarget, i, count);
                        if (ApplyAttackMoveOrder(cmd.UnitIds[i], cmd.PlayerId, dest))
                            anyApplied = true;
                    }
                    return anyApplied;
                }

                case CommandKind.Train:
                {
                    if (string.IsNullOrEmpty(cmd.StrA) || !_world.Data.Units.ContainsKey(cmd.StrA)) return false;
                    return _world.QueueTrainUnit(cmd.PlayerId, cmd.StrA, _world.ResolveTrainSpawn(cmd.PlayerId)) != null;
                }
                case CommandKind.CancelTrain:
                {
                    return _world.CancelTrainUnit(cmd.PlayerId, cmd.IntA);
                }
                case CommandKind.Repair:
                {
                    return _world.ToggleRepair(cmd.PlayerId, cmd.IntA);
                }
                case CommandKind.Sell:
                {
                    return _world.SellBuilding(cmd.PlayerId, cmd.IntA);
                }
                case CommandKind.Build:
                {
                    if (string.IsNullOrEmpty(cmd.StrA) || !_world.Data.Units.ContainsKey(cmd.StrA)) return false;
                    return _world.BuildStructure(cmd.PlayerId, cmd.StrA,
                        new Vector2(cmd.X, cmd.Y)) != null;
                }
                case CommandKind.Deploy:
                {
                    return _world.DeployUnit(cmd.PlayerId, cmd.IntA) != null;
                }
                case CommandKind.ConstructStart:
                {
                    return _world.StartConstruction(cmd.PlayerId, cmd.StrA);
                }
                case CommandKind.ConstructPause:
                {
                    return _world.ToggleConstructionPause(cmd.PlayerId, cmd.StrA);
                }
                case CommandKind.ConstructCancel:
                {
                    return _world.CancelConstruction(cmd.PlayerId, cmd.StrA);
                }
                case CommandKind.Card:
                {
                    if (Intel.IntelSystem.TierForCard(cmd.StrA) >= 0)
                        return _world.Intel.TryPurchase(cmd.PlayerId, cmd.StrA, _world.Economy, _world.Clock);
                    return _world.Cards.TryCast(cmd.PlayerId, cmd.StrA,
                        new Vector2(cmd.X, cmd.Y), _world.Clock);
                }
            }
            return false;
        }

        static int ParseAttackEnemyId(string strA)
        {
            if (!string.IsNullOrEmpty(strA) && strA.StartsWith("atk:") &&
                int.TryParse(strA.Substring(4), out int enemyId))
                return enemyId;
            return -1;
        }

        static Vector2 ComputeFormationTarget(Vector2 target, int index, int count)
        {
            if (count <= 1) return target;
            const float spacing = 26f;
            int cols = Mathf.CeilToInt(Mathf.Sqrt(count));
            int r = index / cols;
            int c = index % cols;
            var offset = new Vector2((c - (cols - 1) * 0.5f) * spacing, (r - (cols - 1) * 0.5f) * spacing);
            var dest = target + offset;
            dest.x = Mathf.Clamp(dest.x, -MapBuilder.Half + 8f, MapBuilder.Half - 8f);
            dest.y = Mathf.Clamp(dest.y, -MapBuilder.Half + 8f, MapBuilder.Half - 8f);
            return dest;
        }

        bool ApplyMoveOrder(int unitId, int playerId, Vector2 target, int enemyId)
        {
            var u = _world.Combat.FindById(unitId);
            if (u == null || u.IsDead) return false;
            if (u.OwnerId != playerId) return false;   // 越权保护
            if (enemyId >= 0)
            {
                var enemy = _world.Combat.FindById(enemyId);
                if (enemy != null && !enemy.IsDead && enemy.OwnerId != playerId)
                {
                    u.TargetUnitId = enemy.Id;
                    u.HasMoveOrder = true;
                    u.MoveTarget = enemy.Position;
                    return true;
                }
            }
            u.TargetUnitId = -1;
            u.HasMoveOrder = true;
            u.MoveTarget = target;
            return true;
        }

        bool ApplyAttackMoveOrder(int unitId, int playerId, Vector2 target)
        {
            var u = _world.Combat.FindById(unitId);
            if (u == null || u.IsDead) return false;
            if (u.OwnerId != playerId) return false;   // 越权保护
            u.TargetUnitId = -1;
            u.HasMoveOrder = false;
            u.HasAttackMoveOrder = true;
            u.AttackMoveTarget = target;
            return true;
        }
    }
}
