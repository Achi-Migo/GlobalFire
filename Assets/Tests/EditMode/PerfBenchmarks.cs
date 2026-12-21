using NUnit.Framework;
using Unity.PerformanceTesting;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;

namespace GlobalFire.Tests
{
    /// <summary>
    /// 性能基准测试（com.unity.test-framework.performance 的 [Performance] 约定）。
    ///
    /// 与 PerformanceTests.cs 的断言式预算不同，这里用 Measure.Method 做
    /// 多轮采样统计，产出均值/中位数/标准差，供 ci.sh 的性能基准环节
    /// 与 tools/perf/baseline.json 基线比对（阈值门禁，同构于 golden）。
    ///
    /// 基准对象全部是确定性模拟内核，无渲染依赖，CI 无头可稳定复跑：
    ///   1. GameWorld 固定步长 Step（40 单位同屏）
    ///   2. DeterministicRandom 吞吐（xorshift128+）
    ///
    /// 样本同时写入 JUnit XML（##performancetestresult2: 行），
    /// ci.sh 会从 editmode-perf.xml 解析出 mean 毫秒数。
    /// </summary>
    public class PerfBenchmarks
    {
        static GameWorld MakeWorld(int unitsPerSide, ulong seed = 4242)
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            var w = new GameWorld(data, seed);
            w.AddPlayer(0, "china", "A");
            w.AddPlayer(1, "italy", "B");
            for (int i = 0; i < unitsPerSide; i++)
            {
                var ox = (i % 8) * 12f;
                var oy = (i / 8) * 12f;
                w.Combat.Spawn("rifle", 0, new Vector2(-200f + ox, -200f + oy));
                w.Combat.Spawn("rifle", 1, new Vector2(200f - ox, 200f - oy));
            }
            return w;
        }

        [Test, Performance]
        public void GameWorldStep_40单位单tick耗时()
        {
            // 预热：消除首次 JIT / 数据首次加载抖动
            var warmup = MakeWorld(20);
            for (int i = 0; i < 100; i++) warmup.Step();

            var w = MakeWorld(20); // 两侧共 40 单位
            Measure.Method(() =>
            {
                for (int i = 0; i < 50; i++) w.Step();
            })
            .SampleGroup("gameworld_step_40u_ms")
            .WarmupCount(3)
            .MeasurementCount(15)
            .IterationsPerMeasurement(1)
            .Run();
        }

        [Test, Performance]
        public void DeterministicRandom_吞吐()
        {
            var rng = new DeterministicRandom(0xC0FFEEUL);
            ulong sink = 0;
            Measure.Method(() =>
            {
                for (int i = 0; i < 100000; i++) sink += rng.NextRaw();
            })
            .SampleGroup("deterministic_random_100k_ms")
            .WarmupCount(3)
            .MeasurementCount(15)
            .IterationsPerMeasurement(1)
            .Run();
            // 防止 JIT 把空循环优化掉
            Assert.Greater(sink, 0UL);
        }
    }
}
