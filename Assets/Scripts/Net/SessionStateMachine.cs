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
            [SessionState.Connecting] = new[] { SessionState.InMatch, SessionState.Disconnected, SessionState.Lobby },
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
    /// 防止越权（操作别人单位）、超范围（坐标跑出地图）、过频（每 tick 指令数超限）。
    /// </summary>
    public class CommandValidator
    {
        public int MaxCommandsPerTick = 32;
        public float MapHalf = MapBuilder.Half;

        readonly Dictionary<(int player, int tick), int> _counts = new();

        /// <summary>校验通过返回 null，否则返回错误原因。</summary>
        public string Validate(PlayerCommand cmd, int authoritativeTick)
        {
            // 1. 玩家号合法
            if (cmd.PlayerId < 0 || cmd.PlayerId > 1)
                return $"非法玩家号 {cmd.PlayerId}";

            // 2. tick 不能来自未来太远（防作弊/时钟漂移）
            if (cmd.Tick > authoritativeTick + 2)
                return $"指令来自未来 tick={cmd.Tick}，服务端={authoritativeTick}";

            // 3. 坐标必须在地图内
            if (Mathf.Abs(cmd.X) > MapHalf || Mathf.Abs(cmd.Y) > MapHalf)
                return $"坐标越界 ({cmd.X},{cmd.Y})";

            // 4. 每 tick 指令数限制
            var key = (cmd.PlayerId, cmd.Tick);
            _counts.TryGetValue(key, out var n);
            if (n >= MaxCommandsPerTick)
                return $"tick={cmd.Tick} 指令过多（>{MaxCommandsPerTick}）";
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
                {
                    var u = _world.Combat.FindById(cmd.IntA);
                    if (u == null || u.IsDead) return false;
                    if (u.OwnerId != cmd.PlayerId) return false;   // 越权保护
                    if (!string.IsNullOrEmpty(cmd.StrA) && cmd.StrA.StartsWith("atk:") &&
                        int.TryParse(cmd.StrA.Substring(4), out int enemyId))
                    {
                        var enemy = _world.Combat.FindById(enemyId);
                        if (enemy != null && !enemy.IsDead && enemy.OwnerId != cmd.PlayerId)
                        {
                            u.TargetUnitId = enemy.Id;
                            u.HasMoveOrder = true;
                            u.MoveTarget = enemy.Position;
                            return true;
                        }
                    }
                    u.TargetUnitId = -1;
                    u.HasMoveOrder = true;
                    u.MoveTarget = new Vector2(cmd.X, cmd.Y);
                    return true;
                }
                case CommandKind.AttackMove:
                {
                    // 攻击移动：与 Move 同样的越权/存在性检查，但写入独立的
                    // attack-move 状态（HasAttackMoveOrder/AttackMoveTarget），
                    // 由 GameWorld.Step 在移动中主动索敌。两端执行同一份代码，
                    // 语义天然一致；到达阈值取数据表 gameplay.json。
                    var u = _world.Combat.FindById(cmd.IntA);
                    if (u == null || u.IsDead) return false;
                    if (u.OwnerId != cmd.PlayerId) return false;   // 越权保护
                    u.TargetUnitId = -1;
                    u.HasMoveOrder = false;
                    u.HasAttackMoveOrder = true;
                    u.AttackMoveTarget = new Vector2(cmd.X, cmd.Y);
                    return true;
                }
                case CommandKind.Train:
                {
                    if (string.IsNullOrEmpty(cmd.StrA) || !_world.Data.Units.ContainsKey(cmd.StrA)) return false;
                    return _world.TrainUnit(cmd.PlayerId, cmd.StrA,
                        new Vector2(cmd.X, cmd.Y)) != null;
                }
                case CommandKind.Build:
                {
                    if (string.IsNullOrEmpty(cmd.StrA) || !_world.Data.Units.ContainsKey(cmd.StrA)) return false;
                    return _world.BuildStructure(cmd.PlayerId, cmd.StrA,
                        new Vector2(cmd.X, cmd.Y)) != null;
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
    }
}
