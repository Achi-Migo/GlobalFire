using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// WorldChecksum 确定性校验和测试。
    /// 校验和是双端漂移检测与重连恢复无损比对的地基，这里用纯逻辑世界验证：
    /// 同种子同输入的两个独立世界在相同 tick 必须得到相同哈希；
    /// 任意关键状态（生命、资源、随机流、占点）变化都必须能被检出。
    /// </summary>
    public class WorldChecksumTests : GameTestBase
    {
        GameWorld TwoIdenticalWorlds(ulong seed)
        {
            // 每个用例 ResetIds 已在 BaseSetUp 调用；这里两世界共享同一 id 起点序列。
            var w = NewWorld(seed, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            for (int i = 0; i < 5; i++)
            {
                w.Combat.Spawn("rifle", 0, new Vector2(-50 + i * 5, -50));
                w.Combat.Spawn("rifle", 1, new Vector2(50 - i * 5, 50));
            }
            return w;
        }

        [Test]
        public void 同种子同输入双世界在多个tick校验和一致()
        {
            UnitRuntime.ResetIds();
            var a = TwoIdenticalWorlds(777);
            UnitRuntime.ResetIds();
            var b = TwoIdenticalWorlds(777);

            foreach (var checkpoint in new[] { 1, 50, 200, 600 })
            {
                Advance(a, checkpoint - a.Tick);
                Advance(b, checkpoint - b.Tick);
                Assert.AreEqual(a.Tick, b.Tick, "前置：两世界 tick 应同步");
                Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b),
                    $"tick={checkpoint} 同输入双世界校验和必须一致");
            }
        }

        [Test]
        public void 校验和是纯函数重复计算稳定()
        {
            var w = TwoIdenticalWorlds(42);
            Advance(w, 120);
            Assert.AreEqual(WorldChecksum.Compute(w), WorldChecksum.Compute(w),
                "同一世界连续两次 Compute 不应改变结果");
        }

        [Test]
        public void 单位生命变化能被检出()
        {
            UnitRuntime.ResetIds();
            var a = TwoIdenticalWorlds(11);
            UnitRuntime.ResetIds();
            var b = TwoIdenticalWorlds(11);
            Advance(a, 100);
            Advance(b, 100);

            var victim = b.Combat.Units[2];
            victim.ApplyDamage(37f);

            Assert.AreNotEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b),
                "对单位造成伤害后校验和必须变化");
        }

        [Test]
        public void 资源消耗能被检出()
        {
            UnitRuntime.ResetIds();
            var a = TwoIdenticalWorlds(11);
            UnitRuntime.ResetIds();
            var b = TwoIdenticalWorlds(11);
            Advance(a, 60);
            Advance(b, 60);

            Assert.IsTrue(b.Economy.TrySpend(0, 123, 0), "前置：资源应足够花费");

            Assert.AreNotEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b),
                "资源余额变化后校验和必须变化");
        }

        [Test]
        public void 随机流推进能被检出()
        {
            UnitRuntime.ResetIds();
            var a = TwoIdenticalWorlds(11);
            UnitRuntime.ResetIds();
            var b = TwoIdenticalWorlds(11);
            Advance(a, 60);
            Advance(b, 60);

            b.ServerRng.Next01();   // 仅推进 b 的随机流，不改任何单位/经济字段

            Assert.AreNotEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b),
                "RNG 内部状态不同必须反映在校验和里（否则重连后随机分叉无法发现）");
        }

        [Test]
        public void 占点归属变化能被检出()
        {
            UnitRuntime.ResetIds();
            var a = TwoIdenticalWorlds(11);
            UnitRuntime.ResetIds();
            var b = TwoIdenticalWorlds(11);
            Advance(a, 60);
            Advance(b, 60);

            var point = b.Economy.Points[0];
            point.OwnerId = point.OwnerId == 0 ? 1 : 0;

            Assert.AreNotEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b),
                "占点归属变化后校验和必须变化");
        }
    }
}
