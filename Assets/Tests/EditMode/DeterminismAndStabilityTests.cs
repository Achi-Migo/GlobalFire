using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Economy;

namespace GlobalFire.Tests
{
    /// <summary>确定性、事件总线、整局稳定性。</summary>
    public class DeterminismAndStabilityTests : GameTestBase
    {
        [Test]
        public void 同种子可确定性复现()
        {
            var a = Probe(Data, 777);
            var b = Probe(Data, 777);
            Assert.AreEqual(a, b, $"同种子结果应一致: {a} vs {b}");
        }

        [Test]
        public void 不同种子产生不同结果()
        {
            var a = Probe(Data, 777);
            var c = Probe(Data, 778);
            Assert.AreNotEqual(a, c, "不同种子应产生不同推演");
        }

        [Test]
        public void 随机源可快照与恢复()
        {
            var rng = new DeterministicRandom(12345);
            var snap = rng.Snapshot();
            float v1 = rng.Next01();
            rng.Restore(snap);
            float v2 = rng.Next01();
            Assert.AreEqual(v1, v2, 1e-6f, "恢复快照后应产生相同随机值");
        }

        [Test]
        public void 随机源均匀性合理()
        {
            var rng = new DeterministicRandom(999);
            int low = 0, total = 10000;
            for (int i = 0; i < total; i++)
                if (rng.Next01() < 0.5f) low++;
            float rate = (float)low / total;
            Assert.That(rate, Is.InRange(0.45f, 0.55f), $"均匀性偏差过大: {rate:P1}");
        }

        [Test]
        public void 事件总线订阅与发布()
        {
            int hits = 0;
            System.Action<UnitSpawned> handler = _ => hits++;
            EventBus.Subscribe(handler);

            var w = NewWorld(40, (0, "china"), (1, "italy"));
            w.Combat.Spawn("rifle", 0, Vector2.zero);

            Assert.Greater(hits, 0, "应收到 UnitSpawned");
            EventBus.Unsubscribe(handler);
            Assert.AreEqual(0, EventBus.HandlerCount<UnitSpawned>(), "取消订阅后处理器应为 0");
        }

        [Test]
        public void 事件处理器异常不中断其它订阅()
        {
            int ok = 0;
            EventBus.Subscribe<UnitSpawned>(_ => throw new System.InvalidOperationException("boom"));
            EventBus.Subscribe<UnitSpawned>(_ => ok++);

            var w = NewWorld(41, (0, "china"), (1, "italy"));

            // EventBus 把隔离异常记为 Warning，避免 runner 因预期韧性用例非 0 退出
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("EventBus UnitSpawned .*"));
            w.Combat.Spawn("rifle", 0, Vector2.zero);

            Assert.AreEqual(1, ok, "损坏的处理器不应阻止其它处理器");
        }

        [Test]
        public void 整局可完整跑完不崩溃且无NaN()
        {
            var w = NewWorld(42, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            for (int i = 0; i < 6; i++)
            {
                w.TrainUnit(0, i % 2 == 0 ? "tank" : "rifle", MapBuilder.PlayerSpawn(0) + new Vector2(i * 3, 0));
                w.TrainUnit(1, i % 2 == 0 ? "tank" : "rifle", MapBuilder.PlayerSpawn(1) + new Vector2(-i * 3, 0));
            }

            int ticks = 0;
            while (!w.IsOver && ticks < 9500) { w.Step(); ticks++; }

            Assert.IsNotNull(w.Combat.Units, "单位列表不应为 null");
            foreach (var u in w.Combat.Units)
            {
                if (u.IsDead) continue;
                Assert.IsFalse(float.IsNaN(u.Position.x) || float.IsNaN(u.Position.y),
                    $"单位 {u.DefId} 位置出现 NaN");
            }
        }

        [Test]
        public void 长时间推演资源不溢出()
        {
            var w = NewWorld(43, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            var rig = w.Economy.FindPoint(StructureKind.OilRig);
            var sitter = w.Combat.Spawn("rifle", 0, rig.Position);
            sitter.StunUntil = float.MaxValue;
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));

            for (int i = 0; i < 3000 && !w.IsOver; i++) w.Step();

            Assert.GreaterOrEqual(w.Economy.Resources[0], 0, "资源不应为负");
            Assert.LessOrEqual(w.Economy.Resources[0], 10_000_000, "资源不应异常膨胀");
        }

        static string Probe(DataManager data, ulong seed)
        {
            UnitRuntime.ResetIds();   // 统一 id 起点，保证指纹可比
            var w = new GameWorld(data, seed);
            w.AddPlayer(0, "china", "A");
            w.AddPlayer(1, "italy", "B");
            w.Combat.Spawn("hq", 0, new Vector2(-100, -100));
            w.Combat.Spawn("hq", 1, new Vector2(100, 100));

            for (int i = 0; i < 5; i++)
            {
                w.Combat.Spawn("rifle", 0, new Vector2(-50 + i * 5, -50));
                w.Combat.Spawn("rifle", 1, new Vector2(50 - i * 5, 50));
            }

            for (int i = 0; i < 800 && !w.IsOver; i++) w.Step();

            unchecked
            {
                ulong h = 1469598103934665603UL;
                foreach (var u in w.Combat.Units)
                {
                    h = (h ^ (ulong)u.Id) * 1099511628211UL;
                    h = (h ^ (ulong)(int)(u.Position.x * 100)) * 1099511628211UL;
                    h = (h ^ (ulong)(int)(u.Position.y * 100)) * 1099511628211UL;
                    h = (h ^ (ulong)(int)u.Hp) * 1099511628211UL;
                }
                var s = w.ServerRng.Snapshot();
                h = (h ^ s.Item1 ^ s.Item2) * 1099511628211UL;
                return h.ToString("X16");
            }
        }
    }
}
