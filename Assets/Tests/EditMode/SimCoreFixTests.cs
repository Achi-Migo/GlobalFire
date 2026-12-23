using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Nav;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// Phase 0 Batch 0C 专项回归与性能测试：
    /// 矿车自主 Step、无自动集结、溅射过滤、经济精度、多世界 ID 隔离、
    /// 寻路零 GC 与冷却、死亡路径清理、DataManager 严格校验、100 单位交战预算。
    /// </summary>
    public class SimCoreFixTests : GameTestBase
    {
        [Test]
        public void 矿车仅靠GameWorldStep即可完成采矿卸货与返回()
        {
            var w = NewWorld(101, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            var miner = w.Combat.Spawn("miner", 0, MapBuilder.PlayerSpawn(0));
            int startRes = w.Economy.Resources[0];
            bool sawMoveToMine = false;
            bool sawMining = false;
            bool sawReturn = false;

            for (int i = 0; i < 1500 && !w.IsOver; i++)
            {
                if (miner.State == UnitState.MoveToMine) sawMoveToMine = true;
                if (miner.State == UnitState.Mining) sawMining = true;
                if (miner.State == UnitState.ReturnToRefinery) sawReturn = true;
                w.Step();
            }

            Assert.IsTrue(sawMoveToMine, "矿车从基地出发应先进入 MoveToMine");
            Assert.IsTrue(sawMining, "矿车到达矿点后应进入 Mining");
            Assert.IsTrue(sawReturn, "采满后应进入 ReturnToRefinery");
            Assert.Greater(w.Economy.Resources[0], startRes, "仅调 GameWorld.Step 应完成卸货并增加资源");
        }

        [Test]
        public void UpdateMiner与Step同tick不重复采集()
        {
            var w = NewWorld(102, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var rig = w.Economy.FindPoint(StructureKind.OilRig);
            var miner = w.Combat.Spawn("miner", 0, rig.Position);
            miner.State = UnitState.Mining;

            // mineRate = 2/s, FixedStep = 0.1s -> 50 tick 仅应采满 10/20（若重复驱动则会到 20 并切换 ReturnToRefinery）
            for (int i = 0; i < 50; i++)
            {
                w.UpdateMiner(miner, rig, MapBuilder.PlayerHq(0));
                w.Step();
            }

            Assert.AreEqual(UnitState.Mining, miner.State, "同 tick 去重生效时 50 tick 不应提前采满");
            Assert.AreEqual(10, miner.CarryAmount, "50 tick 应精确采到 10 单位矿石");
        }

        [Test]
        public void 无指令战斗单位不自动向中心集结()
        {
            var w = NewWorld(103, (0, "china"), (1, "italy"));
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            var startPos = new Vector2(-300f, -300f);
            var rifle = w.Combat.Spawn("rifle", 0, startPos);

            Advance(w, 50);

            Assert.IsFalse(rifle.HasMoveOrder, "无指令单位不应被自动派发移动指令");
            Assert.AreEqual(-1, rifle.TargetUnitId, "视野外无敌人不应锁敌");
            Assert.AreEqual(startPos, rifle.Position, "手操单位未被下令前应保持原地待命");
        }

        [Test]
        public void 溅射伤害不伤同阵营友军与建筑()
        {
            var w = NewWorld(104, (0, "china"), (1, "italy"));
            var tank = w.Combat.Spawn("tank", 0, Vector2.zero); // splash = 1.5
            var victim = w.Combat.Spawn("rifle", 1, new Vector2(10f, 0f));
            var ally = w.Combat.Spawn("rifle", 0, new Vector2(10.5f, 0f));
            var enemyBuilding = w.Combat.Spawn("bunker", 1, new Vector2(10.5f, 0.2f));
            var enemySplashTarget = w.Combat.Spawn("rifle", 1, new Vector2(10.5f, -0.2f));
            var enemyFar = w.Combat.Spawn("rifle", 1, new Vector2(20f, 0f));

            float allyHpBefore = ally.Hp;
            float bldHpBefore = enemyBuilding.Hp;
            float splashHpBefore = enemySplashTarget.Hp;
            float farHpBefore = enemyFar.Hp;

            w.Combat.PerformAttack(tank, victim, w.Clock);

            Assert.Less(victim.Hp, victim.MaxHp, "主目标应受到伤害");
            Assert.Less(enemySplashTarget.Hp, splashHpBefore, "范围内的敌方非建筑单位应受到溅射伤害");
            Assert.AreEqual(allyHpBefore, ally.Hp, 0.001f, "溅射不得伤害同阵营友军");
            Assert.AreEqual(bldHpBefore, enemyBuilding.Hp, 0.001f, "溅射不得伤害建筑");
            Assert.AreEqual(farHpBefore, enemyFar.Hp, 0.001f, "溅射半径外单位不得受伤");
        }

        [Test]
        public void 分矿与油井产出精确无舍入膨胀()
        {
            var w = NewWorld(105, (0, "china"), (1, "italy"));
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            var exp = w.Economy.AddPoint(StructureKind.Expansion, new Vector2(-200f, 0f), 10f);
            exp.OwnerId = 0;

            int resBefore = w.Economy.Resources[0];
            Advance(w, 100); // 10 秒：8/s * 10s = 80
            Assert.AreEqual(80, w.Economy.Resources[0] - resBefore,
                "分矿 8/s 在 100 tick (10s) 应精确产出 80 资源");

            exp.OwnerId = -1; // 停止分矿产出，单独测油井
            var rig = w.Economy.AddPoint(StructureKind.OilRig, new Vector2(200f, 0f), 14f);
            rig.OwnerId = 0;

            resBefore = w.Economy.Resources[0];
            int tacBefore = w.Economy.TacticalPoints[0];
            Advance(w, 100); // 10 秒：15/s * 10s = 150 资源，4/s * 10s = 40 战术点
            Assert.AreEqual(150, w.Economy.Resources[0] - resBefore,
                "油井 15/s 在 100 tick (10s) 应精确产出 150 资源");
            Assert.AreEqual(40, w.Economy.TacticalPoints[0] - tacBefore,
                "油井 4/s 在 100 tick (10s) 应精确产出 40 战术点");
        }

        [Test]
        public void CountControlled精确按建筑类型过滤()
        {
            var eco = new EconomySystem(Data);
            var rig = eco.AddPoint(StructureKind.OilRig, Vector2.zero, 10f);
            var exp1 = eco.AddPoint(StructureKind.Expansion, new Vector2(50, 0), 10f);
            var exp2 = eco.AddPoint(StructureKind.Expansion, new Vector2(-50, 0), 10f);
            var beacon = eco.AddPoint(StructureKind.Beacon, new Vector2(0, 50), 10f);
            var enemyBeacon = eco.AddPoint(StructureKind.Beacon, new Vector2(0, -50), 10f);

            rig.OwnerId = 0;
            exp1.OwnerId = 0;
            exp2.OwnerId = 0;
            beacon.OwnerId = 0;
            enemyBeacon.OwnerId = 1;

            Assert.AreEqual(1, eco.CountControlled(0, StructureKind.OilRig));
            Assert.AreEqual(2, eco.CountControlled(0, StructureKind.Expansion));
            Assert.AreEqual(1, eco.CountControlled(0, StructureKind.Beacon));
            Assert.AreEqual(1, eco.CountControlled(1, StructureKind.Beacon));
            Assert.AreEqual(0, eco.CountControlled(1, StructureKind.OilRig));
        }

        [Test]
        public void 多世界单位ID互相隔离且FindById为O1索引()
        {
            var w1 = NewWorld(201, (0, "china"), (1, "italy"));
            var w2 = NewWorld(202, (0, "china"), (1, "italy"));

            var a1 = w1.Combat.Spawn("rifle", 0, Vector2.zero);
            var b1 = w2.Combat.Spawn("rifle", 0, Vector2.one);
            var a2 = w1.Combat.Spawn("tank", 1, new Vector2(5, 5));
            var b2 = w2.Combat.Spawn("tank", 1, new Vector2(6, 6));

            Assert.AreEqual(1, a1.Id);
            Assert.AreEqual(2, a2.Id);
            Assert.AreEqual(1, b1.Id);
            Assert.AreEqual(2, b2.Id);
            Assert.AreSame(a2, w1.Combat.FindById(2));
            Assert.AreSame(b2, w2.Combat.FindById(2));
        }

        [Test]
        public void 寻路零GC分配_复用预分配工作缓冲()
        {
            var nav = MapBuilder.BuildNav();
            var from = new Vector2(-400f, -400f);
            var to = new Vector2(400f, 400f);
            var buffer = new List<Vector2>(256);

            // 预热
            int firstCount = nav.FindPath(from, to, buffer);
            Assert.Greater(firstCount, 0);

            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 30; i++)
            {
                int cnt = nav.FindPath(from, to, buffer);
                Assert.AreEqual(firstCount, cnt);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            Assert.AreEqual(0L, allocated, $"寻路稳态调用应零堆分配，实际分配 {allocated} bytes");

            // 验证 PathAgent.AssignPath 同样零分配
            var state = new PathAgent.PathState();
            PathAgent.AssignPath(nav, state, from, to); // 预热容量
            long agentBefore = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 30; i++)
                Assert.IsTrue(PathAgent.AssignPath(nav, state, from, to));
            long agentAllocated = GC.GetAllocatedBytesForCurrentThread() - agentBefore;

            Assert.AreEqual(0L, agentAllocated, $"PathAgent.AssignPath 应零堆分配，实际分配 {agentAllocated} bytes");
        }

        [Test]
        public void MoveStep不可达目标标记Unreachable并触发重寻路冷却()
        {
            var w = NewWorld(203, (0, "china"));
            var nav = MapBuilder.BuildNav();
            w.EnableNavigation(nav);

            var u = w.Combat.Spawn("rifle", 0, new Vector2(-50f, -50f));
            var blockedGoal = new Vector2(-260f, 260f); // 位于 MapBuilder 静态山脉障碍内部

            int callsBefore = nav.FindPathCallCount;
            for (int i = 0; i < 20; i++)
            {
                Assert.IsFalse(w.MoveStep(u, blockedGoal, 1f));
                w.Clock.Advance();
            }
            int callsDelta = nav.FindPathCallCount - callsBefore;

            var st = w.PathFor(u.Id);
            Assert.IsTrue(st.Unreachable, "不可达目标应标记 Unreachable");
            Assert.AreEqual(1, callsDelta, $"冷却期内不得每 tick 重复寻路，20 tick 仅应调用 1 次，实际 {callsDelta}");
        }

        [Test]
        public void MoveStep目标微移受重寻路冷却限制()
        {
            var w = NewWorld(204, (0, "china"));
            var nav = MapBuilder.BuildNav();
            w.EnableNavigation(nav);

            var u = w.Combat.Spawn("rifle", 0, new Vector2(-100f, -100f));
            int callsBefore = nav.FindPathCallCount;

            for (int i = 0; i < 8; i++)
            {
                // 目标每 tick 按步兵移速漂移 0.4m（8 tick 累计 2.8m <= 4m 剧变阈值），模拟追击移动敌人
                w.MoveStep(u, new Vector2(100f + i * 0.4f, 100f), 1f);
                w.Clock.Advance();
            }
            int callsDelta = nav.FindPathCallCount - callsBefore;
            Assert.AreEqual(1, callsDelta, $"冷却窗口内微调目标不应每 tick 重寻路，实际 {callsDelta}");

            // 越过 10 tick 冷却窗口后应允许重寻路以修正目标漂移
            for (int i = 8; i <= GameWorld.RepathCooldownTicks; i++)
            {
                w.MoveStep(u, new Vector2(100f + i * 0.4f, 100f), 1f);
                w.Clock.Advance();
            }
            Assert.AreEqual(2, nav.FindPathCallCount - callsBefore, "冷却期满后应重新寻路一次");
        }

        [Test]
        public void 死亡单位清理残留路径缓存()
        {
            var w = NewWorld(205, (0, "china"), (1, "italy"));
            MapBuilder.BuildWithNav(w, out _);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            var u = w.Combat.Spawn("rifle", 0, new Vector2(-50f, -50f));
            w.MoveStep(u, new Vector2(50f, 50f), 1f);
            Assert.AreEqual(1, w.PathCount);

            u.ApplyDamage(u.MaxHp * 2f);
            w.Step();

            Assert.AreEqual(0, w.PathCount, "单位死亡并推进 Step 后应清理 _paths/_pathTargets 残留");
        }

        [Test]
        public void DataManager校验拦截缺失gameplay与重复ID与负值与非法克制表()
        {
            string tmpDir = Path.Combine(Path.GetTempPath(), "gf_datavalidate_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tmpDir);
            try
            {
                CopyDataFiles(tmpDir);

                // 1. 缺失 gameplay.json 不得静默通过
                File.Delete(Path.Combine(tmpDir, "gameplay.json"));
                var dmMissing = new DataManager(tmpDir);
                dmMissing.Load();
                Assert.IsFalse(dmMissing.IsLoaded, "缺失 gameplay.json 时应加载失败");

                // 2. 非法 gameplay 值
                CopyDataFiles(tmpDir);
                File.WriteAllText(Path.Combine(tmpDir, "gameplay.json"),
                    "{\"attackMoveArriveDist\": -1.0, \"attackMoveAcquireFactor\": 0.5, \"controlGroupCount\": 99}");
                var dmBadGameplay = new DataManager(tmpDir);
                dmBadGameplay.Load();
                Assert.IsFalse(dmBadGameplay.IsLoaded, "非法 gameplay.json 参数应校验失败");

                // 3. 重复单位 ID + 负造价/负射程
                CopyDataFiles(tmpDir);
                File.WriteAllText(Path.Combine(tmpDir, "units.json"),
                    "[{\"id\":\"rifle\",\"name\":\"R1\",\"faction\":\"common\",\"hp\":100,\"armor\":\"light\",\"speed\":4,\"view\":10,\"damage\":10,\"attackInterval\":1,\"range\":-5,\"projectileSpeed\":20,\"cost\":-10,\"buildTime\":1,\"splash\":0}," +
                    "{\"id\":\"rifle\",\"name\":\"R2\",\"faction\":\"common\",\"hp\":100,\"armor\":\"light\",\"speed\":4,\"view\":10,\"damage\":10,\"attackInterval\":1,\"range\":5,\"projectileSpeed\":20,\"cost\":10,\"buildTime\":1,\"splash\":0}]");
                var dmBadUnit = new DataManager(tmpDir);
                dmBadUnit.Load();
                Assert.IsFalse(dmBadUnit.IsLoaded, "重复 ID、负造价、负射程应校验失败");

                // 4. 非法 counters.json（缺失武器/负倍率）
                CopyDataFiles(tmpDir);
                File.WriteAllText(Path.Combine(tmpDir, "counters.json"),
                    "{\"rifle\":{\"light\":-1.0},\"default\":{\"light\":1.0}}");
                var dmBadCounters = new DataManager(tmpDir);
                dmBadCounters.Load();
                Assert.IsFalse(dmBadCounters.IsLoaded, "残缺或负倍率 counters.json 应校验失败");
            }
            finally
            {
                if (Directory.Exists(tmpDir)) Directory.Delete(tmpDir, true);
            }
        }

        [Test]
        public void 百单位交战单tick耗时低于16ms()
        {
            var w = NewWorld(300, (0, "china"), (1, "italy"));
            MapBuilder.BuildWithNav(w, out _);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            // 50 vs 50（共 100 战斗单位）向中心交战
            for (int i = 0; i < 50; i++)
            {
                string defId = (i % 4 == 0) ? "tank" : "rifle";
                float ox = (i % 10 - 4.5f) * 10f;
                float oy = (i / 10) * 10f;

                var u0 = w.Combat.Spawn(defId, 0, new Vector2(ox, -80f - oy));
                u0.HasAttackMoveOrder = true;
                u0.AttackMoveTarget = new Vector2(ox, 80f);

                var u1 = w.Combat.Spawn(defId, 1, new Vector2(-ox, 80f + oy));
                u1.HasAttackMoveOrder = true;
                u1.AttackMoveTarget = new Vector2(-ox, -80f);
            }

            // 预热 20 tick（含初次寻路与 JIT）
            for (int i = 0; i < 20; i++) w.Step();

            const int measureTicks = 100;
            var sw = Stopwatch.StartNew();
            for (int i = 0; i < measureTicks && !w.IsOver; i++)
                w.Step();
            sw.Stop();

            double avgMs = sw.Elapsed.TotalMilliseconds / measureTicks;
            UnityEngine.Debug.Log($"PERF 100units_combat_step_ms={avgMs:F3}");
            Assert.Less(avgMs, 16.0, $"100 单位交战单 tick 均值 {avgMs:F3}ms 超出 16ms 预算");
        }

        [Test]
        public void 地堡对射程内敌人开火且自身不移动()
        {
            var w = NewWorld(301, (0, "china"), (1, "italy"));
            var bunker = w.Combat.Spawn("bunker", 0, Vector2.zero);
            var enemy = w.Combat.Spawn("rifle", 1, new Vector2(10f, 0f));
            float hpBefore = enemy.Hp;
            var posBefore = bunker.Position;

            Advance(w, 20);

            Assert.Less(enemy.Hp, hpBefore, "地堡应对射程内敌人造成伤害");
            Assert.AreEqual(posBefore, bunker.Position, "地堡不得追击移动");
        }

        [Test]
        public void 眩晕期间单位不能攻击()
        {
            var w = NewWorld(302, (0, "china"), (1, "germany"));
            var attacker = w.Combat.Spawn("rifle", 0, Vector2.zero);
            var victim = w.Combat.Spawn("rifle", 1, new Vector2(8f, 0f));
            attacker.StunUntil = w.Clock.Now + 2f;
            float hpBefore = victim.Hp;

            Assert.IsFalse(attacker.CanAttack(w.Clock));
            w.Combat.PerformAttack(attacker, victim, w.Clock);
            Assert.AreEqual(hpBefore, victim.Hp, 0.001f, "眩晕期间 PerformAttack 不得造成伤害");

            Advance(w, 5);
            Assert.AreEqual(hpBefore, victim.Hp, 0.001f, "眩晕持续期内世界步进也不得开火");
        }

        static void CopyDataFiles(string dstDir)
        {
            foreach (var file in Directory.GetFiles(TestPaths.DataDir, "*.json"))
                File.Copy(file, Path.Combine(dstDir, Path.GetFileName(file)), overwrite: true);
        }
    }
}
