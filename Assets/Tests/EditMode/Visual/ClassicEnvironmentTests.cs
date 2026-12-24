using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Presentation;

namespace GlobalFire.Tests.Visual
{
    /// <summary>经典模式 Poly Haven 环境：控制图 / 装饰摆放 / 悬崖岩体的确定性、对称性与避让规则（纯数据，不加载资源）。</summary>
    public class ClassicEnvironmentTests : GameTestBase
    {
        const int Res = 128;

        static int Index(float x, float z)
        {
            float half = MapBuilder.Half;
            int i = Mathf.Clamp(Mathf.FloorToInt((x + half) / (2f * half) * Res), 0, Res - 1);
            int j = Mathf.Clamp(Mathf.FloorToInt((z + half) / (2f * half) * Res), 0, Res - 1);
            return j * Res + i;
        }

        [Test]
        public void 控制图确定且水域有水深_出生点无水无碎石()
        {
            var map = Data.Maps.DefaultClassic;
            Assert.IsNotNull(map);
            var a0 = new Color32[Res * Res]; var a1 = new Color32[Res * Res];
            var b0 = new Color32[Res * Res]; var b1 = new Color32[Res * Res];
            ClassicEnvironment.ComputeControl(map, Res, a0, a1);
            ClassicEnvironment.ComputeControl(map, Res, b0, b1);
            for (int k = 0; k < a0.Length; k++)
            {
                Assert.AreEqual(a0[k], b0[k]);
                Assert.AreEqual(a1[k], b1[k]);
                Assert.LessOrEqual(a0[k].r + a0[k].g + a0[k].b + a0[k].a, 255 + 4, "控制图 0 四层权重之和不应超过 1");
            }
            foreach (var r in map.terrain)
            {
                int k = Index(r.x, r.y);
                if (r.type == "water") Assert.Greater(a1[k].r, 100, "水域中心应有明显水深");
                if (r.type == "cliff") Assert.Greater(a0[k].b, 100, "悬崖中心应为碎石地");
            }
            foreach (var s in map.spawns)
            {
                int k = Index(s.x, s.y);
                Assert.AreEqual(0, a1[k].r, "出生点不应有水");
                Assert.Less(a0[k].b, 30, "出生点不应是碎石地");
            }
            foreach (var o in map.orePatches)
                Assert.Greater(a0[Index(o.x, o.y)].a, 80, "矿区中心应有矿渍");
        }

        [Test]
        public void 装饰摆放确定_旋转对称且避开出生点矿区水域悬崖()
        {
            var map = Data.Maps.DefaultClassic;
            var a = new List<EnvPlacement>();
            var b = new List<EnvPlacement>();
            ClassicEnvironment.ScatterDressing(map, a);
            ClassicEnvironment.ScatterDressing(map, b);
            Assert.Greater(a.Count, 40, "地图应有足量装饰");
            Assert.AreEqual(a.Count, b.Count);
            int trees = 0;
            for (int i = 0; i < a.Count; i++)
            {
                Assert.AreEqual(a[i].Position, b[i].Position);
                Assert.AreEqual(a[i].Kind, b[i].Kind);
                if (a[i].Kind == EnvPropKind.Tree) trees++;
            }
            Assert.Greater(trees, 20, "应有成片树木");
            Assert.AreEqual(0, a.Count % 2);
            for (int i = 0; i < a.Count; i += 2)
                Assert.AreEqual(-a[i].Position, a[i + 1].Position, "装饰应按 rotate180 对称");
            foreach (var e in a)
            {
                var p = new Vector2(e.Position.x, e.Position.z);
                foreach (var s in map.spawns) Assert.Greater((p - s.Position).magnitude, 290f, "装饰不应压出生点基地区");
                foreach (var o in map.orePatches) Assert.Greater((p - o.Position).magnitude, (o.radius + 0.5f) * map.oreSpacing + 40f, "装饰不应压矿区");
                foreach (var r in map.terrain)
                    if (r.type == "water" || r.type == "cliff") Assert.IsFalse(r.Contains(p), $"装饰不应落在 {r.type} 内");
            }
        }

        [Test]
        public void 悬崖岩体覆盖每个悬崖矩形且确定()
        {
            var map = Data.Maps.DefaultClassic;
            var a = new List<EnvPlacement>();
            ClassicEnvironment.LayoutCliffRocks(map, a);
            foreach (var r in map.terrain)
            {
                if (r.type != "cliff") continue;
                int inside = 0;
                foreach (var e in a)
                    if (e.Kind == EnvPropKind.CliffRock && r.Contains(new Vector2(e.Position.x, e.Position.z))) inside++;
                Assert.GreaterOrEqual(inside, 4, "每块悬崖至少由 4 块岩体组成");
            }
            var b = new List<EnvPlacement>();
            ClassicEnvironment.LayoutCliffRocks(map, b);
            Assert.AreEqual(a.Count, b.Count);
            for (int i = 0; i < a.Count; i++) Assert.AreEqual(a[i].Position, b[i].Position);
        }
    }
}
