using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Nav;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// 导航栅格与 A* 寻路测试。
    /// 核心要求：路径必须确定可复现，且确实能绕开障碍。
    /// </summary>
    public class NavigationTests
    {
        // ------------------------------------------------ 栅格基础

        [Test]
        public void 栅格尺寸与可走格计数正确()
        {
            var g = new NavigationGrid(Vector2.zero, 10, 10, 1f);
            Assert.AreEqual(100, g.WalkableCells);
            Assert.AreEqual(0, g.BlockedCells);

            g.SetBlocked(3, 3, true);
            Assert.AreEqual(99, g.WalkableCells);
            Assert.AreEqual(1, g.BlockedCells);

            g.SetBlocked(3, 3, false);   // 重复解除不应出错
            Assert.AreEqual(100, g.WalkableCells);
            Assert.AreEqual(0, g.BlockedCells);
        }

        [Test]
        public void 世界坐标与栅格坐标往返一致()
        {
            var g = new NavigationGrid(Vector2.zero, 10, 10, 2f);
            for (int cx = 0; cx < 10; cx += 3)
                for (int cy = 0; cy < 10; cy += 3)
                {
                    var center = g.CellCenter(cx, cy);
                    var (rx, ry) = g.WorldToCell(center);
                    Assert.AreEqual(cx, rx, $"cx 往返失败 @{cx},{cy}");
                    Assert.AreEqual(cy, ry, $"cy 往返失败 @{cx},{cy}");
                }
        }

        [Test]
        public void 矩形障碍正确标记区块()
        {
            var g = new NavigationGrid(Vector2.zero, 20, 20, 1f);
            g.BlockRect(new Vector2(10f, 10f), new Vector2(4f, 4f));

            // 区块内部应被阻挡
            Assert.IsFalse(g.IsWalkable(9, 9));
            Assert.IsFalse(g.IsWalkable(10, 10));
            // 远离区块处不受影响
            Assert.IsTrue(g.IsWalkable(2, 2));
            Assert.IsTrue(g.IsWalkable(17, 17));
        }

        [Test]
        public void 圆形障碍按半径标记()
        {
            var g = new NavigationGrid(Vector2.zero, 30, 30, 1f);
            g.BlockCircle(new Vector2(15f, 15f), 3f);

            Assert.IsFalse(g.IsWalkable(15, 15), "圆心应被阻挡");
            Assert.IsTrue(g.IsWalkable(15, 25), "远处不受影响");

            var blocked = 0;
            for (int x = 0; x < 30; x++)
                for (int y = 0; y < 30; y++)
                    if (!g.IsWalkable(x, y)) blocked++;
            // 半径 3 的圆覆盖面积约 28 格，允许一定离散误差
            Assert.That(blocked, Is.InRange(20, 45), $"圆覆盖格数异常: {blocked}");
        }

        // ------------------------------------------------ 寻路正确性

        [Test]
        public void 无障碍时返回直线路径()
        {
            var g = new NavigationGrid(Vector2.zero, 20, 20, 1f);
            var path = g.FindPath(new Vector2(1.5f, 1.5f), new Vector2(18.5f, 1.5f));

            Assert.Greater(path.Count, 0, "无阻碍时应有路径");
            Assert.LessOrEqual((path[^1] - new Vector2(18.5f, 1.5f)).magnitude, 2f, "终点应接近目标");
            // 直线路径的航点数量应明显少于绕行
            Assert.Less(path.Count, 20, $"直线路径不应有太多航点: {path.Count}");
        }

        [Test]
        public void 直线被挡时能绕行()
        {
            var g = new NavigationGrid(Vector2.zero, 40, 40, 1f);
            // 竖墙，中间留缺口在下方
            for (int y = 0; y < 36; y++) g.SetBlocked(20, y, true);

            var from = new Vector2(2.5f, 30.5f);
            var to = new Vector2(37.5f, 30.5f);
            var path = g.FindPath(from, to);

            Assert.Greater(path.Count, 0, "存在缺口时应有路径");

            // 路径必须从缺口（y 较小的区域）穿过
            bool crossedThroughGap = false;
            foreach (var p in path)
                if (Mathf.Abs(p.x - 20.5f) < 2f && p.y > 36f) crossedThroughGap = true;
            Assert.IsTrue(crossedThroughGap, "路径应从缺口绕行");

            // 不应穿过墙体
            foreach (var p in path)
            {
                var (cx, cy) = g.WorldToCell(p);
                Assert.IsTrue(g.IsWalkable(cx, cy), $"航点落在障碍上: {p}");
            }
        }

        [Test]
        public void 完全封闭时返回空路径()
        {
            var g = new NavigationGrid(Vector2.zero, 20, 20, 1f);
            // 用墙把 (10,10) 四周封死
            for (int i = 5; i <= 15; i++)
            {
                g.SetBlocked(i, 5, true);
                g.SetBlocked(i, 15, true);
                g.SetBlocked(5, i, true);
                g.SetBlocked(15, i, true);
            }

            var path = g.FindPath(new Vector2(10.5f, 10.5f), new Vector2(1.5f, 1.5f));
            Assert.AreEqual(0, path.Count, "被封闭时应无路径");
        }

        [Test]
        public void 起点终点相遇返回单点路径()
        {
            var g = new NavigationGrid(Vector2.zero, 20, 20, 1f);
            var p = new Vector2(5.5f, 5.5f);
            var path = g.FindPath(p, p);
            Assert.AreEqual(1, path.Count);
        }

        [Test]
        public void 起点在障碍内时返回空路径()
        {
            var g = new NavigationGrid(Vector2.zero, 20, 20, 1f);
            g.SetBlocked(5, 5, true);
            var path = g.FindPath(new Vector2(5.5f, 5.5f), new Vector2(15.5f, 15.5f));
            Assert.AreEqual(0, path.Count, "起点不可走时不应返回路径");
        }

        [Test]
        public void 最近可走点查找可用()
        {
            var g = new NavigationGrid(Vector2.zero, 20, 20, 1f);
            g.SetBlocked(10, 10, true);

            bool ok = g.NearestWalkable(new Vector2(10.5f, 10.5f), out var result);
            Assert.IsTrue(ok, "应能找到附近可走点");
            Assert.IsTrue(g.IsWorldWalkable(result), "结果必须可走");
            Assert.Less((result - new Vector2(10.5f, 10.5f)).magnitude, 5f, "结果应足够近");
        }

        // ------------------------------------------------ 确定性

        [Test]
        public void 同输入寻路结果完全一致()
        {
            var g = new NavigationGrid(Vector2.zero, 60, 60, 1f);
            for (int y = 0; y < 40; y++) g.SetBlocked(30, y, true);

            var a = g.FindPath(new Vector2(5.5f, 50.5f), new Vector2(55.5f, 50.5f));
            var b = g.FindPath(new Vector2(5.5f, 50.5f), new Vector2(55.5f, 50.5f));

            Assert.AreEqual(a.Count, b.Count, "两次寻路航点数应相同");
            for (int i = 0; i < a.Count; i++)
                Assert.AreEqual(a[i], b[i], $"航点 {i} 不一致");
        }

        [Test]
        public void 复杂迷宫中结果稳定()
        {
            var g = new NavigationGrid(Vector2.zero, 50, 50, 1f);
            // 交替墙形成蛇形，每道墙留 4 格缺口（交替位置），保证始终连通。
            // 关键：墙只能占 x，缺口必须落在 y=2..47 的可走区内。
            int gapIndex = 0;
            for (int i = 3; i < 46; i += 5)
            {
                int gapStart = 4 + (gapIndex % 4) * 10;   // 4, 14, 24, 34
                for (int y = 2; y < 48; y++)
                {
                    if (y >= gapStart && y < gapStart + 4) continue;   // 缺口
                    g.SetBlocked(i, y, true);
                }
                gapIndex++;
            }

            var from = new Vector2(2.5f, 2.5f);
            var to = new Vector2(47.5f, 47.5f);

            var a = g.FindPath(from, to);
            var b = g.FindPath(from, to);

            Assert.Greater(a.Count, 0, "蛇形地图应有路径");
            Assert.AreEqual(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) Assert.AreEqual(a[i], b[i]);
        }

        // ------------------------------------------------ 与游戏集成

        [Test]
        public void 地图障碍关于原点180度对称()
        {
            foreach (var (center, size) in MapBuilder.Obstacles)
            {
                var mirror = -center;
                bool found = false;
                foreach (var (c2, s2) in MapBuilder.Obstacles)
                    if ((c2 - mirror).magnitude < 1f && (s2 - size).magnitude < 1f) { found = true; break; }
                Assert.IsTrue(found, $"障碍 {center} 缺少对称体 {mirror}");
            }
        }

        [Test]
        public void 地图导航栅格可建立且包含障碍()
        {
            var nav = MapBuilder.BuildNav();
            Assert.Greater(nav.BlockedCells, 0, "地图应包含障碍");
            Assert.Greater(nav.WalkableCells, 0, "应有可走区域");
            Assert.IsTrue(nav.IsWorldWalkable(Vector2.zero), "地图中心应可走");
        }

        [Test]
        public void 双方出生点可互相寻路()
        {
            var nav = MapBuilder.BuildNav();
            var a = MapBuilder.PlayerHq(0);
            var b = MapBuilder.PlayerHq(1);

            bool okA = nav.NearestWalkable(a, out var sa);
            bool okB = nav.NearestWalkable(b, out var sb);
            Assert.IsTrue(okA && okB, "双方出生点附近应可走");

            var path = nav.FindPath(sa, sb);
            Assert.Greater(path.Count, 0, "双方出生点之间应存在路径");
        }

        [Test]
        public void 启用寻路后单位能绕过障碍到达()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();

            var w = new GameWorld(data, 100);
            w.AddPlayer(0, "china", "A");
            MapBuilder.BuildWithNav(w, out var nav);

            // 人为在直线路径上放一堵墙（只挡住 x=0 附近的中间区段，
            // 上下留有通道，验证单位会绕而不是无路可走）
            // 选在空旷区域，避开 MapBuilder 的静态障碍
            // （中路夹口障碍位于 (±200, ∓40)，不可用作起点）
            var start = new Vector2(-150f, -150f);
            var goal = new Vector2(150f, 150f);
            for (int y = -30; y <= 30; y += 8)
                nav.BlockRect(new Vector2(0f, y), new Vector2(16f, 8f));

            var u = w.Combat.Spawn("rifle", 0, start);
            u.HasMoveOrder = true;
            u.MoveTarget = goal;

            Assert.IsTrue(nav.IsWorldWalkable(start), "前提：起点必须可走");
            Assert.IsTrue(nav.IsWorldWalkable(goal), "前提：终点必须可走");
            Assert.IsFalse(nav.IsWorldWalkable(Vector2.zero), "前提：直线中点确实被挡");

            int ticks = 0;
            while (ticks < 3000 && (u.Position - goal).magnitude > 3f)
            {
                // 直接调用 MoveStep：本用例只验证寻路本身，
                // 不掺入 Step 的索敌/自动前压逻辑
                w.MoveStep(u, goal, 2f);
                w.Clock.Advance();
                ticks++;
            }

            Assert.LessOrEqual((u.Position - goal).magnitude, 3f,
                $"单位应绕行到达目标，实际停在 {u.Position}，用了 {ticks} tick");
        }

        [Test]
        public void 未启用寻路时保持直线移动()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();

            var w = new GameWorld(data, 101);
            w.AddPlayer(0, "china", "A");
            Assert.IsNull(w.Nav, "默认不应启用导航");

            var u = w.Combat.Spawn("rifle", 0, Vector2.zero);
            u.HasMoveOrder = true;
            u.MoveTarget = new Vector2(0, 20);

            for (int i = 0; i < 200 && u.HasMoveOrder; i++)
            {
                u.HasMoveOrder = true;   // 防止 AI 覆盖后误判
                u.MoveTarget = new Vector2(0, 20);
                w.Step();
            }

            Assert.LessOrEqual((u.Position - new Vector2(0, 20)).magnitude, 3f,
                $"直线移动应到达，实际 {u.Position}");
        }

        [Test]
        public void 路径状态按单位独立管理()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();

            var w = new GameWorld(data, 102);
            w.AddPlayer(0, "china", "A");
            MapBuilder.BuildWithNav(w, out _);

            var a = w.Combat.Spawn("rifle", 0, new Vector2(-100f, 0f));
            var b = w.Combat.Spawn("rifle", 0, new Vector2(100f, 0f));

            w.MoveStep(a, new Vector2(-100f, 200f), 1f);
            w.MoveStep(b, new Vector2(100f, -200f), 1f);

            var sa = w.PathFor(a.Id);
            var sb = w.PathFor(b.Id);

            Assert.AreNotSame(sa, sb, "不同单位应有独立路径状态");
            Assert.AreNotEqual(sa.FinalTarget, sb.FinalTarget, "目标应各自独立");
        }

        [Test]
        public void 地图资源点与HQ均不被障碍覆盖且近点分矿可寻路()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            var w = new GameWorld(data, 103);
            w.AddPlayer(0, "china", "A");
            w.AddPlayer(1, "italy", "B");
            var points = MapBuilder.BuildWithNav(w, out var nav);

            var issues = MapBuilder.ValidateLayout(points);
            Assert.AreEqual(0, issues.Count, string.Join("; ", issues));

            foreach (var p in points)
            {
                Assert.IsFalse(MapBuilder.PointBlockedByObstacle(p.Position),
                    $"{p.Kind}@{p.Position} 不得落在障碍内");
                Assert.IsTrue(nav.IsWorldWalkable(p.Position),
                    $"{p.Kind}@{p.Position} 必须可通行");
            }

            var near0 = new Vector2(-400f, -180f);
            var near1 = new Vector2(400f, 180f);
            Assert.IsTrue(nav.NearestWalkable(MapBuilder.PlayerHq(0), out var hq0));
            Assert.IsTrue(nav.NearestWalkable(near0, out var mine0));
            Assert.Greater(nav.FindPath(hq0, mine0).Count, 0, "玩家0 应能寻路到近点分矿");
            Assert.IsTrue(nav.NearestWalkable(MapBuilder.PlayerHq(1), out var hq1));
            Assert.IsTrue(nav.NearestWalkable(near1, out var mine1));
            Assert.Greater(nav.FindPath(hq1, mine1).Count, 0, "玩家1 应能寻路到近点分矿");
        }
    }
}
