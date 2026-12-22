using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Net
{
    /// <summary>
    /// 弱网条件注入参数（对齐 tools/net-injection-design.md §3）。
    /// 支持环境变量 GF_NET_INJECT 与命令行 -gfnetinject 启用，默认全 0（零开销直通）。
    /// </summary>
    [Serializable]
    public struct NetConditionConfig
    {
        public const string EnvVar = "GF_NET_INJECT";
        public const ulong DefaultSeed = 20261221UL;

        public int DelayMs;
        public int JitterMs;
        public int LossPct;
        public int ReorderPct;
        public int DupPct;
        public ulong Seed;

        public bool IsEnabled =>
            DelayMs > 0 || JitterMs > 0 || LossPct > 0 || ReorderPct > 0 || DupPct > 0;

        public static NetConditionConfig Disabled => new NetConditionConfig { Seed = DefaultSeed };

        public static NetConditionConfig Parse(string spec)
        {
            var cfg = new NetConditionConfig { Seed = DefaultSeed };
            if (string.IsNullOrWhiteSpace(spec)) return cfg;

            var parts = spec.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                var kv = parts[i].Split('=');
                if (kv.Length != 2) continue;
                var key = kv[0].Trim().ToLowerInvariant();
                var val = kv[1].Trim();
                switch (key)
                {
                    case "delay_ms":
                        if (int.TryParse(val, out var d)) cfg.DelayMs = Math.Max(0, d);
                        break;
                    case "jitter_ms":
                        if (int.TryParse(val, out var j)) cfg.JitterMs = Math.Max(0, j);
                        break;
                    case "loss_pct":
                        if (int.TryParse(val, out var l)) cfg.LossPct = Math.Clamp(l, 0, 100);
                        break;
                    case "reorder_pct":
                        if (int.TryParse(val, out var r)) cfg.ReorderPct = Math.Clamp(r, 0, 100);
                        break;
                    case "dup_pct":
                        if (int.TryParse(val, out var p)) cfg.DupPct = Math.Clamp(p, 0, 100);
                        break;
                    case "seed":
                        if (ulong.TryParse(val, out var s)) cfg.Seed = s == 0 ? DefaultSeed : s;
                        break;
                }
            }
            return cfg;
        }

        public static string ResolveSpecFromEnvironmentAndArgs(string[] args)
        {
            if (args != null)
            {
                for (int i = 0; i < args.Length; i++)
                {
                    var arg = args[i];
                    if (string.IsNullOrEmpty(arg)) continue;
                    if (arg.StartsWith("-gfnetinject=", StringComparison.OrdinalIgnoreCase))
                        return arg.Substring("-gfnetinject=".Length);
                    if (string.Equals(arg, "-gfnetinject", StringComparison.OrdinalIgnoreCase))
                    {
                        if (i + 1 < args.Length && !args[i + 1].StartsWith("-"))
                            return args[i + 1];
                        var envFallback = Environment.GetEnvironmentVariable(EnvVar);
                        return string.IsNullOrWhiteSpace(envFallback)
                            ? "delay_ms=120,jitter_ms=40,reorder_pct=20"
                            : envFallback;
                    }
                }
            }
            return Environment.GetEnvironmentVariable(EnvVar) ?? "";
        }
    }

    /// <summary>
    /// CommandRelay.SendCommand 前置弱网条件注入器（延迟/抖动/丢包/乱序/重复）。
    ///
    /// 设计红线：
    /// - 零 Photon 依赖，可在 EditMode 直接单测；
    /// - 自带独立 xorshift64 PRNG，严禁复用玩法 DeterministicRandom 或引擎随机接口；
    /// - 未启用时零分配直通；对局重启/断线重置时通过 Reset() 清空挂起队列避免跨局串指令。
    /// </summary>
    public sealed class NetConditionInjector
    {
        struct QueuedEntry
        {
            public PlayerCommand Cmd;
            public long DeliverAtMs;
        }

        readonly List<QueuedEntry> _queue = new();
        readonly Action<string> _log;
        ulong _rngState;
        long _seq;

        public NetConditionConfig Config { get; private set; }
        public bool IsEnabled => Config.IsEnabled;
        public int PendingCount => _queue.Count;

        public int SubmittedCount { get; private set; }
        public int DelayedCount { get; private set; }
        public int DroppedCount { get; private set; }
        public int ReorderedCount { get; private set; }
        public int DuplicatedCount { get; private set; }
        public int ForwardedCount { get; private set; }

        public NetConditionInjector(NetConditionConfig config, Action<string> logger = null)
        {
            _log = logger ?? (msg => Debug.Log(msg));
            Configure(config);
        }

        public static NetConditionInjector FromEnvironmentAndArgs(string[] args, Action<string> logger = null)
        {
            var spec = NetConditionConfig.ResolveSpecFromEnvironmentAndArgs(args);
            return new NetConditionInjector(NetConditionConfig.Parse(spec), logger);
        }

        public void Configure(NetConditionConfig config)
        {
            Config = config;
            Reset();
        }

        public void Reset()
        {
            _queue.Clear();
            _seq = 0;
            _rngState = Config.Seed == 0 ? NetConditionConfig.DefaultSeed : Config.Seed;
            SubmittedCount = 0;
            DelayedCount = 0;
            DroppedCount = 0;
            ReorderedCount = 0;
            DuplicatedCount = 0;
            ForwardedCount = 0;
        }

        /// <summary>
        /// 提交一条指令到注入器：未启用时立即直通转发；启用时按参数延迟/丢包/乱序/重复入队。
        /// </summary>
        public void Submit(PlayerCommand cmd, long nowMs, Action<PlayerCommand> forward)
        {
            if (forward == null) throw new ArgumentNullException(nameof(forward));
            SubmittedCount++;

            if (!IsEnabled)
            {
                ForwardedCount++;
                forward(cmd);
                return;
            }

            long seq = ++_seq;
            if (Config.LossPct > 0 && NextPercent() < Config.LossPct)
            {
                DroppedCount++;
                _log?.Invoke($"NET_INJECT kind={cmd.Kind} action=drop ms=0 seq={seq}");
                return;
            }

            int jitter = Config.JitterMs > 0 ? NextInt(Config.JitterMs + 1) : 0;
            int delayMs = Math.Max(0, Config.DelayMs) + jitter;
            // Pure reorder without explicit delay_ms still needs >=1ms hold so burst commands overlap in queue.
            if (delayMs == 0 && Config.ReorderPct > 0) delayMs = 1;
            long deliverAt = nowMs + delayMs;

            bool reordered = false;
            if (Config.ReorderPct > 0 && _queue.Count > 0 && NextPercent() < Config.ReorderPct)
            {
                reordered = true;
                ReorderedCount++;
                int swapIdx = _queue.Count - 1;
                long prevAt = _queue[swapIdx].DeliverAtMs;
                long targetAt = Math.Min(deliverAt, prevAt);
                _queue.Insert(swapIdx, new QueuedEntry { Cmd = cmd, DeliverAtMs = targetAt });
                _log?.Invoke($"NET_INJECT kind={cmd.Kind} action=reorder ms={delayMs} seq={seq}");
            }
            else
            {
                InsertSorted(new QueuedEntry { Cmd = cmd, DeliverAtMs = deliverAt });
                DelayedCount++;
                _log?.Invoke($"NET_INJECT kind={cmd.Kind} action=delay ms={delayMs} seq={seq}");
            }

            if (Config.DupPct > 0 && NextPercent() < Config.DupPct)
            {
                DuplicatedCount++;
                int dupExtra = Math.Max(1, Config.JitterMs / 2 + 1);
                long dupDeliverAt = (reordered ? _queue[Math.Max(0, _queue.Count - 2)].DeliverAtMs : deliverAt) + dupExtra;
                InsertSorted(new QueuedEntry { Cmd = cmd, DeliverAtMs = dupDeliverAt });
                _log?.Invoke($"NET_INJECT kind={cmd.Kind} action=dup ms={delayMs + dupExtra} seq={seq}");
            }
        }

        /// <summary>冲刷所有到期指令（DeliverAtMs &lt;= nowMs），按调度顺序转发。</summary>
        public int FlushDue(long nowMs, Action<PlayerCommand> forward)
        {
            if (forward == null) throw new ArgumentNullException(nameof(forward));
            if (_queue.Count == 0) return 0;

            int flushed = 0;
            int write = 0;
            for (int read = 0; read < _queue.Count; read++)
            {
                var entry = _queue[read];
                if (entry.DeliverAtMs <= nowMs)
                {
                    flushed++;
                    ForwardedCount++;
                    forward(entry.Cmd);
                }
                else
                {
                    _queue[write++] = entry;
                }
            }

            if (write < _queue.Count)
                _queue.RemoveRange(write, _queue.Count - write);

            return flushed;
        }

        void InsertSorted(QueuedEntry entry)
        {
            int idx = _queue.Count;
            while (idx > 0 && _queue[idx - 1].DeliverAtMs > entry.DeliverAtMs)
                idx--;
            _queue.Insert(idx, entry);
        }

        int NextPercent() => NextInt(100);

        int NextInt(int exclusiveMax)
        {
            if (exclusiveMax <= 1) return 0;
            return (int)(NextUInt64() % (uint)exclusiveMax);
        }

        ulong NextUInt64()
        {
            ulong x = _rngState;
            if (x == 0) x = NetConditionConfig.DefaultSeed;
            x ^= x << 13;
            x ^= x >> 7;
            x ^= x << 17;
            _rngState = x;
            return x;
        }
    }
}
