using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-13：经典遭遇战地图（maps.json）。出生点与开局 MCV、矿区/宝石矿生成、180° 对称与资源距离公平、
    /// 地形类型数据、寻路可达性，以及原创模式不受影响。
    /// </summary>
    public class Ra2MapTests : GameTestBase
    {
        MapDef Map => Data.Maps.DefaultClassic;

        GameWorld NewClassic(ulong seed)
        {
            var w = new GameWorld(Data, seed, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "P0");
            w.AddPlayer(1, "soviets", "P1");
            return w;
        }

        static int Expected(MapDef m, bool gem)
        {
            int n = 0;
            foreach (var p in m.orePatches)
                if (p.gem == gem) n += (2 * p.radius + 1) * (2 * p.radius + 1);
            return n;
        }

        float NearestPatch(Vector2 from, bool gem)
        {
            float best = float.MaxValue;
            foreach (var p in Map.orePatches)
                if (p.gem == gem) best = Mathf.Min(best, (p.Position - from).magnitude);
            return best;
        }

        [Test]
        public void 地图数据加载()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.IsNotNull(Map);
            Assert.AreEqual(GameModeIds.ClassicRa2, Map.gameMode);
            Assert.AreEqual("rotate180", Map.symmetry);
            Assert.AreEqual(2, Map.spawns.Length);
        }

        [Test]
        public void 出生点各一辆MCV且可展开()
        {
            for (int p = 0; p < 2; p++)
            {
                var s = Map.Spawn(p);
                Assert.IsNotNull(s);
                Assert.Less((s.Position - MapBuilder.PlayerSpawn(p)).magnitude, 0.01f, "maps.json 出生点须与 MapBuilder.PlayerSpawn 一致");
                CollectionAssert.AreEqual(new[] { Data.Construction.mcvDefId }, s.startUnits);
            }

            var w = NewClassic(51);
            MapBuilder.Build(w);
            Assert.AreEqual(2, MapBuilder.SpawnClassicStart(w));
            for (int p = 0; p < 2; p++)
            {
                GlobalFire.Units.UnitRuntime mcv = null;
                foreach (var u in w.Combat.AliveUnits)
                    if (u.OwnerId == p && u.DefId == Data.Construction.mcvDefId) mcv = u;
                Assert.IsNotNull(mcv, $"玩家 {p} 应有一辆 MCV");
                Assert.Less((mcv.Position - Map.Spawn(p).Position).magnitude, 0.01f);
                Assert.IsNotNull(w.DeployUnit(p, mcv.Id), $"玩家 {p} 的 MCV 应能在出生点展开");
            }
        }

        [Test]
        public void 矿区与宝石矿按数据生成()
        {
            var w = NewClassic(52);
            MapBuilder.Build(w);
            int ore = 0, gem = 0;
            foreach (var c in w.Ore.Cells) { if (c.IsGem) gem++; else ore++; }
            Assert.AreEqual(Expected(Map, false), ore);
            Assert.AreEqual(Expected(Map, true), gem);
            Assert.Greater(gem, 0, "应有宝石矿");

            var original = new GameWorld(Data, 52, GameModeIds.GlobalFireOriginal);
            original.AddPlayer(0, "china", "P0");
            original.AddPlayer(1, "italy", "P1");
            MapBuilder.Build(original);
            Assert.AreEqual(0, original.Ore.Cells.Count);
            Assert.AreEqual(0, MapBuilder.SpawnClassicStart(original));
        }

        [Test]
        public void 地图180度对称且资源距离公平()
        {
            Assert.Less((Map.Spawn(0).Position + Map.Spawn(1).Position).magnitude, 0.01f);
            foreach (var p in Map.orePatches)
            {
                bool found = false;
                foreach (var q in Map.orePatches)
                    if (q.gem == p.gem && q.radius == p.radius && (q.Position + p.Position).magnitude < 0.01f) found = true;
                Assert.IsTrue(found, $"矿区 {p.Position} 缺少对称矿区");
            }
            foreach (var r in Map.terrain)
            {
                bool found = false;
                foreach (var q in Map.terrain)
                    if (q.type == r.type && Mathf.Approximately(q.w, r.w) && Mathf.Approximately(q.h, r.h) &&
                        Mathf.Abs(q.x + r.x) < 0.01f && Mathf.Abs(q.y + r.y) < 0.01f) found = true;
                Assert.IsTrue(found, $"地形 {r.type}@({r.x},{r.y}) 缺少对称区域");
            }
            Assert.AreEqual(NearestPatch(Map.Spawn(0).Position, false), NearestPatch(Map.Spawn(1).Position, false), 0.01f);
            Assert.AreEqual(NearestPatch(Map.Spawn(0).Position, true), NearestPatch(Map.Spawn(1).Position, true), 0.01f);
            Assert.Less(NearestPatch(Map.Spawn(0).Position, false), NearestPatch(Map.Spawn(0).Position, true), "主矿区应比宝石矿更近");
        }

        [Test]
        public void 地形类型数据()
        {
            Assert.AreEqual("grass", Map.TerrainAt(Map.Spawn(0).Position));
            Assert.AreEqual("dirt", Map.TerrainAt(Map.orePatches[0].Position));
            var types = new HashSet<string>();
            foreach (var r in Map.terrain) types.Add(r.type);
            CollectionAssert.IsSubsetOf(new[] { "dirt", "water", "cliff" }, types);
            foreach (var r in Map.terrain)
            {
                if (r.type == "water" || r.type == "cliff") Assert.IsFalse(r.passable, $"{r.type} 应不可通行");
                if (r.type != "cliff") continue;
                bool match = false;
                foreach (var (c, sz) in MapBuilder.Obstacles)
                    if ((c - new Vector2(r.x, r.y)).magnitude < 0.01f && (sz - new Vector2(r.w, r.h)).magnitude < 0.01f) match = true;
                Assert.IsTrue(match, $"悬崖 ({r.x},{r.y}) 应与 MapBuilder.Obstacles 一致");
            }
            foreach (var s in Map.spawns) Assert.IsTrue(Map.IsPassable(s.Position));
            foreach (var p in Map.orePatches) Assert.IsTrue(Map.IsPassable(p.Position));
        }

        [Test]
        public void 出生点与矿区可达()
        {
            var nav = MapBuilder.BuildNav(Map);
            foreach (var r in Map.terrain)
                if (!r.passable) Assert.IsFalse(nav.IsWorldWalkable(new Vector2(r.x, r.y)), $"{r.type} 应阻挡寻路");
            var path = new List<Vector2>();
            var s0 = Map.Spawn(0).Position;
            var s1 = Map.Spawn(1).Position;
            Assert.IsTrue(nav.IsWorldWalkable(s0));
            Assert.IsTrue(nav.IsWorldWalkable(s1));
            Assert.Greater(nav.FindPath(s0, s1, path, 65536), 0, "双方出生点应互相可达");
            foreach (var p in Map.orePatches)
            {
                Assert.IsTrue(nav.IsWorldWalkable(p.Position), $"矿区 {p.Position} 应可行走");
                Assert.Greater(nav.FindPath(s0, p.Position, path, 65536), 0, $"玩家 0 到矿区 {p.Position} 应可达");
                Assert.Greater(nav.FindPath(s1, p.Position, path, 65536), 0, $"玩家 1 到矿区 {p.Position} 应可达");
            }

            var w = NewClassic(53);
            MapBuilder.BuildWithNav(w, out var worldNav);
            Assert.IsFalse(worldNav.IsWorldWalkable(new Vector2(-880f, 880f)), "经典模式世界寻路应阻挡水面");
        }
    }
}
