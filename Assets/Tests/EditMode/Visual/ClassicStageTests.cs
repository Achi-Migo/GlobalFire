using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Presentation;

namespace GlobalFire.Tests.Visual
{
    /// <summary>GF-P1-18：经典地图 URP 舞台（地形混合 / 岸线水体 / 悬崖 / 矿区晶簇）布局与炮火点光源池。</summary>
    public class ClassicStageTests : GameTestBase
    {
        [Test]
        public void 经典地图舞台布局覆盖全部地形分区与矿格且确定()
        {
            var map = Data.Maps.DefaultClassic;
            Assert.IsNotNull(map, "maps.json 应提供默认经典地图");
            var pieces = new List<TerrainView.ClassicStagePiece>();
            TerrainView.LayoutClassicStage(map, pieces);

            int water = 0, cliff = 0, dirt = 0, oreCells = 0;
            foreach (var r in map.terrain)
            {
                if (r.type == "water") water++;
                else if (r.type == "cliff") cliff++;
                else dirt++;
            }
            foreach (var p in map.orePatches) oreCells += (2 * p.radius + 1) * (2 * p.radius + 1);

            int Count(TerrainView.ClassicStageKind k) { int n = 0; foreach (var p in pieces) if (p.Kind == k) n++; return n; }
            Assert.AreEqual(water, Count(TerrainView.ClassicStageKind.Water));
            Assert.AreEqual(water, Count(TerrainView.ClassicStageKind.Shore));
            Assert.AreEqual(cliff, Count(TerrainView.ClassicStageKind.Cliff));
            Assert.AreEqual(dirt, Count(TerrainView.ClassicStageKind.Dirt));
            Assert.AreEqual(dirt, Count(TerrainView.ClassicStageKind.DirtEdge), "每块泥地都应有外圈混合层");
            Assert.AreEqual(oreCells * 2, Count(TerrainView.ClassicStageKind.Ore) + Count(TerrainView.ClassicStageKind.Gem));
            Assert.Greater(water, 0, "经典地图应包含水体");

            foreach (var p in pieces)
            {
                if (p.Kind == TerrainView.ClassicStageKind.Water)
                    Assert.Greater(p.Position.y, 0.23f, "水面应高于岸线与泥地");
                if (p.Kind == TerrainView.ClassicStageKind.DirtEdge)
                    Assert.Less(p.Position.y, 0.21f, "外圈混合层应在内圈之下");
            }

            // 矿晶簇落在逻辑矿格中心（与 MapBuilder.AddOrePatch 一致）
            var first = map.orePatches[0];
            var center = new Vector3(first.x, 0f, first.y);
            bool found = false;
            foreach (var p in pieces)
                if ((p.Kind == TerrainView.ClassicStageKind.Ore || p.Kind == TerrainView.ClassicStageKind.Gem)
                    && Vector2.Distance(new Vector2(p.Position.x, p.Position.z), new Vector2(center.x, center.z)) < 0.01f)
                    found = true;
            Assert.IsTrue(found, "矿区中心格应有晶簇");

            var again = new List<TerrainView.ClassicStagePiece>();
            TerrainView.LayoutClassicStage(map, again);
            Assert.AreEqual(pieces.Count, again.Count);
            for (int i = 0; i < pieces.Count; i++)
            {
                Assert.AreEqual(pieces[i].Position, again[i].Position);
                Assert.AreEqual(pieces[i].Yaw, again[i].Yaw);
            }
        }

        [Test]
        public void 原创模式无经典地图时不生成舞台()
        {
            var pieces = new List<TerrainView.ClassicStagePiece> { default };
            TerrainView.LayoutClassicStage(null, pieces);
            Assert.AreEqual(0, pieces.Count);
        }

        [Test]
        public void 炮火点光源池有上限且到期回收复用()
        {
            var go = new GameObject("FlashLightPoolTest");
            try
            {
                var fb = go.AddComponent<BattleFeedback>();
                for (int i = 0; i < BattleFeedback.MaxFlashLights + 4; i++)
                    fb.SpawnFlashLight(new Vector3(i, 5f, 0f), Color.white, 6f, 60f, 0.2f);
                Assert.AreEqual(BattleFeedback.MaxFlashLights, fb.LiveFlashLights);
                var lights = go.GetComponentsInChildren<Light>(true);
                Assert.AreEqual(BattleFeedback.MaxFlashLights, lights.Length, "满池时应复用最早的光源而不是新建");
                foreach (var l in lights) Assert.AreEqual(LightType.Point, l.type);

                fb.AdvanceFlashLights(0.1f);
                Assert.AreEqual(BattleFeedback.MaxFlashLights, fb.LiveFlashLights);
                Assert.Less(lights[0].intensity, 6f, "光源强度应随时间衰减");

                fb.AdvanceFlashLights(1f);
                Assert.AreEqual(0, fb.LiveFlashLights);
                foreach (var l in lights) Assert.IsFalse(l.enabled, "到期光源应关闭");

                fb.SpawnFlashLight(Vector3.zero, Color.white, 6f, 60f, 0.2f);
                Assert.AreEqual(1, fb.LiveFlashLights);
                Assert.AreEqual(BattleFeedback.MaxFlashLights, go.GetComponentsInChildren<Light>(true).Length, "回收后应复用池中光源");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
