using System;
using System.Collections.Generic;

namespace GlobalFire.Net
{
    /// <summary>
    /// 已确认指令按权威 tick 延迟到双端同一逻辑帧再执行。
    ///
    /// 背景：Rpc 是异步到达的，两端本地 tick 并不相同。Host 校验通过后把 cmd.Tick
    /// 改写成「当前权威 tick + ApplyDelayTicks」再广播。两端都把指令放进本调度器，
    /// 只有本地 World.Tick 追上盖章 tick 时才执行，保证同一指令在双端同一帧同序生效。
    ///
    /// ApplyDelayTicks 为可配置动态窗口：
    /// - 10Hz 正常网默认 6 tick（≈600ms）；
    /// - 高频自检/弱网注入时按步进周期与注入延迟动态放宽，避免无谓 late；
    /// - 支持启动参数 -gfdelay &lt;ticks&gt; 或环境变量 GF_APPLY_DELAY_TICKS 显式覆盖。
    ///
    /// 调度器只在逻辑线程使用，不加锁；不接触任何 Photon 类型，可在 EditMode 单测。
    /// </summary>
    public class CommandScheduler
    {
        public const int DefaultNormalDelayTicks = 6;
        public const int DefaultFastCadenceDelayTicks = 40;
        public const int MinApplyDelayTicks = 1;
        public const int MaxApplyDelayTicks = 120;
        public const string DelayEnvVar = "GF_APPLY_DELAY_TICKS";

        static int _applyDelayTicks = DefaultNormalDelayTicks;

        /// <summary>
        /// 当前全局盖章延迟窗口（tick）。默认 6 tick（10Hz 下 ≈600ms），
        /// 可在启动参数、弱网测试或运行期动态调整，自动钳制在 [1, 120]。
        /// </summary>
        public static int ApplyDelayTicks
        {
            get => _applyDelayTicks;
            set => _applyDelayTicks = ClampDelayTicks(value);
        }

        readonly List<PlayerCommand> _pending = new();

        public int PendingCount => _pending.Count;

        public static int ClampDelayTicks(int ticks) =>
            Math.Clamp(ticks, MinApplyDelayTicks, MaxApplyDelayTicks);

        /// <summary>
        /// 按实测/预期网络 RTT（ms）、逻辑步进周期（ms）与额外注入延迟（ms）计算动态窗口。
        /// </summary>
        public static int ComputeDynamicDelayTicks(int rttMs, int stepMs, int extraDelayMs = 0, int minTicks = MinApplyDelayTicks)
        {
            int safeStep = Math.Max(1, stepMs);
            int totalMs = Math.Max(0, rttMs) + Math.Max(0, extraDelayMs);
            int rawTicks = (totalMs + safeStep - 1) / safeStep;
            int safetyMargin = Math.Max(2, rawTicks / 4);
            return ClampDelayTicks(Math.Max(minTicks, rawTicks + safetyMargin));
        }

        /// <summary>
        /// 根据命令行参数（-gfdelay &lt;ticks&gt;）、环境变量（GF_APPLY_DELAY_TICKS）、
        /// 仿真步频与弱网注入配置设置 ApplyDelayTicks，并返回最终生效值。
        /// </summary>
        public static int ConfigureFromStartup(string[] args, bool fastCadence, NetConditionConfig injectConfig = default)
        {
            if (TryResolveExplicitDelay(args, out int explicitTicks))
            {
                ApplyDelayTicks = explicitTicks;
                return ApplyDelayTicks;
            }

            if (fastCadence)
            {
                int injectExtraMs = injectConfig.IsEnabled ? injectConfig.DelayMs + injectConfig.JitterMs : 0;
                ApplyDelayTicks = injectExtraMs > 0
                    ? ComputeDynamicDelayTicks(250, 8, injectExtraMs, DefaultFastCadenceDelayTicks)
                    : DefaultFastCadenceDelayTicks;
                return ApplyDelayTicks;
            }

            if (injectConfig.IsEnabled)
            {
                ApplyDelayTicks = ComputeDynamicDelayTicks(
                    rttMs: 250,
                    stepMs: 100,
                    extraDelayMs: injectConfig.DelayMs + injectConfig.JitterMs,
                    minTicks: DefaultNormalDelayTicks);
                return ApplyDelayTicks;
            }

            ApplyDelayTicks = DefaultNormalDelayTicks;
            return ApplyDelayTicks;
        }

        public static bool TryResolveExplicitDelay(string[] args, out int ticks)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    var arg = args[i];
                    if (string.IsNullOrEmpty(arg)) continue;
                    if (arg.StartsWith("-gfdelay=", StringComparison.OrdinalIgnoreCase) &&
                        int.TryParse(arg.Substring("-gfdelay=".Length), out int eqVal))
                    {
                        ticks = ClampDelayTicks(eqVal);
                        return true;
                    }
                    if (string.Equals(arg, "-gfdelay", StringComparison.OrdinalIgnoreCase) &&
                        i + 1 < args.Length &&
                        int.TryParse(args[i + 1], out int nextVal))
                    {
                        ticks = ClampDelayTicks(nextVal);
                        return true;
                    }
                }
            }

            var envVal = Environment.GetEnvironmentVariable(DelayEnvVar);
            if (!string.IsNullOrWhiteSpace(envVal) && int.TryParse(envVal.Trim(), out int envTicks))
            {
                ticks = ClampDelayTicks(envTicks);
                return true;
            }

            ticks = 0;
            return false;
        }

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
