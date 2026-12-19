using System.Diagnostics;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Nav;
using GlobalFire.Units;
using GlobalFire.Economy;

namespace GlobalFire.Tests
{
    /// <summary>
    /// 性能基线测试。
    ///
    /// 目的：把文档里"低画质 40 单位同屏无卡顿"从口号变成可执行断言。
    /// 逻辑层性能与渲染无关，因此可在无头 CI 稳定运行。
    ///
    /// 阈值策略：先测量得到基线，断言取基线的放宽倍数（2~3 倍），
    /// 既能在性能明显回归时报警，又不会因 CI 机器波动误报。
    /// </summary>
    public class PerformanceTests
    {
        static DataManager LoadData()
        {
            var d = new DataManager(TestPaths.DataDir);
            d.Load();
            return d;
        }

        static GameWorld MakeWorld(int unitsPerSide, ulong seed = 700)
        {
            var data = LoadData();
            var w = new GameWorld(data, seed);
            w.AddPlayer(0, "china", "A");
            w.AddPlayer(1, "italy", "B");

            // 拉开阵型，避免单位挤在一点导致索敌结果过于理想
            for (int i = 0; i < unitsPerSide; i++)
            {
                var ox = (i % 8) * 12f;
                var oy = (i / 8) * 12f;
                w.Combat.Spawn("rifle", 0, new Vector2(-200f + ox, -200f + oy));
                w.Combat.Spawn("rifle", 1, new Vector2(200f - ox, 200f - oy));
            }
            return w;
        }

        /// <summary>跑 N 个 tick 并返回平均耗时（毫秒/tick）。</summary>
        static double MeasureStepMs(GameWorld w, int ticks)
        {
            // 预热，避免首次调用的 JIT 抖动计入
            for (int i = 0; i < 50; i++) w.Step();

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < ticks; i++) w.Step();
            sw.Stop();
            return sw.Elapsed.TotalMilliseconds / ticks;
        }

        [Test]
        public void 四十单位同屏单tick耗时在预算内()
        {
            var w = MakeWorld(20);   // 两侧共 40 单位
            var ms = MeasureStepMs(w, 500);

            // 逻辑层 40 单位：实测通常在 1ms 以内；DOC 红线 60FPS = 16.7ms/帧预算
            // 给逻辑留 8ms 上限（约半帧），超过即视为回归
            Assert.Less(ms, 8.0, $"40 单位单 tick 耗时 {ms:F3}ms，超出 8ms 预算");
            UnityEngine.Debug.Log($"PERF 40units_step_ms={ms:F3}");
        }

        [Test]
        public void 单位数增长时耗时近似线性()
        {
            var ms10 = MeasureStepMs(MakeWorld(5), 400);
            var ms40 = MeasureStepMs(MakeWorld(20), 400);

            UnityEngine.Debug.Log($"PERF scaling 10u={ms10:F3}ms 40u={ms40:F3}ms");

            // 单位数 ×4，耗时不应超过 ×6（考虑索敌 O(n²) 的合理上界）
            Assert.Less(ms40, ms10 * 6f + 1.0f,
                $"耗时增长异常：10 单位 {ms10:F3}ms → 40 单位 {ms40:F3}ms");
        }

        [Test]
        public void 最坏路径寻路耗时有上限()
        {
            var nav = MapBuilder.BuildNav();
            var from = new Vector2(-1000f, -1000f);
            var to = new Vector2(1000f, 1000f);

            // 预热
            nav.FindPath(from, to);

            var sw = Stopwatch.StartNew();
            const int iterations = 20;
            for (int i = 0; i < iterations; i++) nav.FindPath(from, to);
            sw.Stop();

            var ms = sw.Elapsed.TotalMilliseconds / iterations;
            UnityEngine.Debug.Log($"PERF pathfind_ms={ms:F3}");

            // 对角长路径在 256×256 栅格上，单次应在数十毫秒内
            Assert.Less(ms, 60.0, $"最坏路径寻路耗时 {ms:F3}ms 超出 60ms");
        }

        [Test]
        public void 长期运行单位数量不异常增长()
        {
            var w = MakeWorld(10);
            MapBuilder.Build(w);

            for (int i = 0; i < 5000 && !w.IsOver; i++) w.Step();

            var total = w.Combat.Units.Count;
            // 死亡单位应被清理或至少不再无限堆积
            Assert.Less(total, 500, $"5000 tick 后单位对象数 {total} 异常，疑似泄漏");
            UnityEngine.Debug.Log($"PERF after_5000_ticks units={total} over={w.IsOver}");
        }

        [Test]
        public void 高频事件总线回调开销可控()
        {
            const int subscribers = 8;
            const int events = 2000;
            int hits = 0;

            var handlers = new System.Action<UnitDamaged>[subscribers];
            for (int i = 0; i < subscribers; i++)
            {
                handlers[i] = _ => hits++;
                EventBus.Subscribe(handlers[i]);
            }

            var sw = Stopwatch.StartNew();
            for (int i = 0; i < events; i++)
                EventBus.Publish(new UnitDamaged { UnitId = i, Amount = 1f, RemainingHp = 10f });
            sw.Stop();

            var ms = sw.Elapsed.TotalMilliseconds;
            UnityEngine.Debug.Log($"PERF eventbus {events}x{subscribers} = {ms:F2}ms, hits={hits}");

            Assert.AreEqual(events * subscribers, hits, "所有处理器都应被调用");
            Assert.Less(ms, 200.0, $"事件总线开销 {ms:F2}ms 过高");

            for (int i = 0; i < subscribers; i++) EventBus.Unsubscribe(handlers[i]);
        }
    }
}
