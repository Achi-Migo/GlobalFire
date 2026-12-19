using System.Collections.Generic;

namespace GlobalFire.Net
{
    /// <summary>
    /// 已确认指令按权威 tick 延迟到双端同一逻辑帧再执行。
    ///
    /// 背景：Rpc 是异步到达的，两端本地 tick 并不相同。实测同一条指令
    /// Host 在 tick 35 应用、Client 在 tick 6 应用——两边改世界的时刻不同，
    /// 一旦指令相互影响（训练扣资源、移动改目标）就可能产生分叉，
    /// 也让「同一时刻比对校验和」失去意义。
    ///
    /// 做法：Host 校验通过后把 cmd.Tick 改写成「当前权威 tick + ApplyDelayTicks」，
    /// 再广播。两端都把指令放进本调度器，只有本地 World.Tick 追上盖章 tick 时才执行。
    /// 这样同一条指令在两端由同一个逻辑帧生效，顺序也一致。
    ///
    /// 调度器只在逻辑线程使用，不加锁；不接触任何 Photon 类型，可在 EditMode 单测。
    /// </summary>
    public class CommandScheduler
    {
        /// <summary>
        /// 盖章延迟。40 tick × 0.1s = 4 秒模拟时间，覆盖实测约 30 tick 的两端到达差。
        /// 逻辑线程约每 8ms 推进一步，4 秒模拟约 0.3 秒墙钟，远小于自检 8 秒观察窗。
        /// </summary>
        public const int ApplyDelayTicks = 40;

        readonly List<PlayerCommand> _pending = new();

        public int PendingCount => _pending.Count;

        public void Enqueue(PlayerCommand cmd) => _pending.Add(cmd);

        public void EnqueueRange(IReadOnlyList<PlayerCommand> cmds)
        {
            if (cmds == null) return;
            for (int i = 0; i < cmds.Count; i++) _pending.Add(cmds[i]);
        }

        /// <summary>
        /// 执行 apply-tick 已到的指令，返回 (applied, rejected, late)。
        ///
        /// 顺序保证：严格按入队顺序处理。同一 tick 上的多条指令（例如先 Move 后 Train）
        /// 不能因移除方式而颠倒——所以用「写指针压缩」而不是倒序 RemoveAt。
        ///
        /// late 表示收到的指令其盖章 tick 已被本地越过（缓冲不够或严重延迟）。
        /// 这时仍然执行而不是丢弃：丢弃会让两端静默分叉，执行则至少保留日志证据。
        /// </summary>
        public (int applied, int rejected, int late) ExecuteDue(GameWorld world, CommandExecutor executor)
        {
            if (_pending.Count == 0) return (0, 0, 0);

            int applied = 0, rejected = 0, late = 0;
            int now = world.Tick;
            int write = 0;

            for (int read = 0; read < _pending.Count; read++)
            {
                var cmd = _pending[read];

                if (cmd.Tick > now)
                {
                    // 未到期：原位保留，维持相对顺序
                    _pending[write++] = cmd;
                    continue;
                }

                if (cmd.Tick < now) late++;
                if (executor.Execute(cmd)) applied++;
                else rejected++;
            }

            if (write < _pending.Count)
                _pending.RemoveRange(write, _pending.Count - write);

            return (applied, rejected, late);
        }

        public void Clear() => _pending.Clear();
    }
}
