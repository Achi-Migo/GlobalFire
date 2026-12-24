using NUnit.Framework;
using UnityEngine;
using GlobalFire.Presentation;

namespace GlobalFire.Tests.Visual
{
    public class UnitSpriteRigTests
    {
        [Test]
        public void 方向量化与图集UV换算在全周角下确定且无越界()
        {
            Assert.AreEqual(0, UnitSpriteDef.QuantizeDirection(0f, 16));
            Assert.AreEqual(0, UnitSpriteDef.QuantizeDirection(359f, 16));
            Assert.AreEqual(4, UnitSpriteDef.QuantizeDirection(90f, 16));
            Assert.AreEqual(8, UnitSpriteDef.QuantizeDirection(180f, 16));
            Assert.AreEqual(12, UnitSpriteDef.QuantizeDirection(-90f, 16));

            // 16 dirs on 4x4 grid: idx=0 -> col=0, row=0 (top row => vOffset=0.75)
            var uv0 = UnitSpriteDef.ComputeFrameUV(0f, 16, 4, 4);
            Assert.AreEqual(0.25f, uv0.x, 1e-4f);
            Assert.AreEqual(0.25f, uv0.y, 1e-4f);
            Assert.AreEqual(0.00f, uv0.z, 1e-4f);
            Assert.AreEqual(0.75f, uv0.w, 1e-4f);

            // idx=15 (337.5 deg) -> col=3, row=3 (bottom row => vOffset=0.0)
            var uv15 = UnitSpriteDef.ComputeFrameUV(337.5f, 16, 4, 4);
            Assert.AreEqual(0.75f, uv15.z, 1e-4f);
            Assert.AreEqual(0.00f, uv15.w, 1e-4f);
        }

        [Test]
        public void UnitPool接入HD2D精灵目录时驱动双层Rig并支持未注册单位无缝回退()
        {
            var host = new GameObject("HD2DPoolHost");
            var pool = host.AddComponent<UnitPool>();

            var tex = new Texture2D(16, 16, TextureFormat.RGBA32, false);
            var catalog = ScriptableObject.CreateInstance<UnitSpriteCatalog>();
            var tankDef = ScriptableObject.CreateInstance<UnitSpriteDef>();
            tankDef.DefId = "tank";
            tankDef.HasTurret = true;
            tankDef.Hull = new SpriteAtlasLayer { Albedo = tex, Cols = 4, Rows = 4, Directions = 16 };
            tankDef.Turret = new SpriteAtlasLayer { Albedo = tex, Cols = 4, Rows = 4, Directions = 16 };
            catalog.Register(tankDef);
            pool.SpriteCatalog = catalog;

            // 已注册 tank 走 HD-2D UnitSpriteRig
            var tankTf = pool.Rent(1, "tank", 0);
            var rig = tankTf.GetComponent<UnitSpriteRig>();
            Assert.IsNotNull(rig, "已注册 HD-2D 的单位应挂载 UnitSpriteRig");
            Assert.IsTrue(rig.HasActiveTurret, "坦克应启用独立炮塔图层");
            Assert.IsFalse(tankTf.GetComponent<MeshRenderer>().enabled, "启用 HD-2D 时应隐藏占位 TokenMesh");

            var view = new UnitView
            {
                Id = 1,
                OwnerId = 0,
                DefId = "tank",
                Hp = 50f,
                MaxHp = 100f,
                FacingAngle = 90f,
                TurretAngle = 180f
            };
            Assert.IsTrue(pool.SyncUnit(tankTf, in view, null, 0.016f));
            Assert.AreEqual(0.5f, rig.LastDamageLevel, 1e-3f);
            Assert.AreNotEqual(rig.LastHullFrameUV, rig.LastTurretFrameUV, "车身与炮塔不同朝向应产出独立帧 UV");

            // 未注册 rifle 自动回退至 TokenMesh，且 SyncUnit 返回 false
            var rifleTf = pool.Rent(2, "rifle", 1);
            Assert.IsTrue(rifleTf.GetComponent<MeshRenderer>().enabled, "未注册单位应无缝回退至 TokenMesh");
            var rifleView = new UnitView { Id = 2, OwnerId = 1, DefId = "rifle", Hp = 100f, MaxHp = 100f };
            Assert.IsFalse(pool.SyncUnit(rifleTf, in rifleView, null, 0.016f));

            // 回收后再租给未注册单位，Rig 应已重置且恢复 TokenMesh
            pool.Release(tankTf);
            pool.Release(rifleTf);
            var reusedTf = pool.Rent(3, "oilrig", 0);
            Assert.AreSame(rifleTf, reusedTf);
            Assert.IsTrue(reusedTf.GetComponent<MeshRenderer>().enabled);
            var reusedTank = pool.Rent(4, "beacon", 1);
            Assert.IsTrue(reusedTank.GetComponent<MeshRenderer>().enabled, "复用曾渲染HD2D的池节点给未注册单位时应恢复TokenMesh");
            Assert.IsNull(reusedTank.GetComponent<UnitSpriteRig>()?.ActiveDef, "复用后 Rig 应保持重置状态");
            pool.Release(reusedTf);
            pool.Release(reusedTank);
            Assert.AreEqual(2, pool.Peak);

            Object.DestroyImmediate(host);
            Object.DestroyImmediate(tankDef);
            Object.DestroyImmediate(catalog);
            Object.DestroyImmediate(tex);
        }
        [Test]
        public void 动画帧索引按方向乘帧数换算且旧资源单帧兼容()
        {
            // 8 方向 x 6 帧，8 列 x 6 行：dir=2(90°), frame=3 -> idx=15 -> col 7, row 1
            Vector4 uv = UnitSpriteDef.ComputeFrameUV(90f, 8, 8, 6, 3, 6);
            Assert.AreEqual(1f / 8f, uv.x, 1e-5f);
            Assert.AreEqual(1f / 6f, uv.y, 1e-5f);
            Assert.AreEqual(7f / 8f, uv.z, 1e-5f);
            Assert.AreEqual(1f - 2f / 6f, uv.w, 1e-5f);

            // 帧号回绕与负数保护
            Assert.AreEqual(UnitSpriteDef.ComputeFrameUV(90f, 8, 8, 6, 0, 6), UnitSpriteDef.ComputeFrameUV(90f, 8, 8, 6, 6, 6));
            Assert.AreEqual(UnitSpriteDef.ComputeFrameUV(90f, 8, 8, 6, 5, 6), UnitSpriteDef.ComputeFrameUV(90f, 8, 8, 6, -1, 6));

            // 单帧重载与旧 4 参数版本一致
            for (int a = 0; a < 360; a += 15)
                Assert.AreEqual(UnitSpriteDef.ComputeFrameUV(a, 16, 4, 4), UnitSpriteDef.ComputeFrameUV(a, 16, 4, 4, 0, 1));

            var legacy = new SpriteAtlasLayer { Cols = 2, Rows = 2, Directions = 4 };
            Assert.AreEqual(1, legacy.FrameCount, "旧资源 Frames=0 视为单帧");
            Assert.AreEqual(Vector2.one, legacy.ResolvedSizeScale, "旧资源 SizeScale=0 视为原尺寸");
        }

        [Test]
        public void 经典红警定义全部注册原创HD2D动画图集且不再回退()
        {
            var catalog = Resources.Load<UnitSpriteCatalog>(UnitSpriteCatalog.DefaultResourcePath);
            Assert.IsNotNull(catalog, "缺少 Resources/HD2D/UnitSpriteCatalog");
            string[] ids =
            {
                "ra2_mcv", "ra2_gi", "ra2_rocketeer", "ra2_allied_engineer", "ra2_tanya", "ra2_grizzly", "ra2_ifv",
                "ra2_chrono_miner", "ra2_mirage", "ra2_conscript", "ra2_flak_trooper", "ra2_soviet_engineer",
                "ra2_rhino", "ra2_apocalypse", "ra2_war_miner", "ra2_v3", "ra2_construction_yard",
                "ra2_allied_power_plant", "ra2_tesla_reactor", "ra2_allied_barracks", "ra2_soviet_barracks",
                "ra2_allied_refinery", "ra2_soviet_refinery", "ra2_allied_war_factory", "ra2_soviet_war_factory",
                "ra2_allied_radar", "ra2_soviet_radar", "ra2_allied_battle_lab", "ra2_soviet_battle_lab",
                "ra2_pillbox", "ra2_prism_tower", "ra2_sentry_gun", "ra2_tesla_coil", "ra2_allied_service_depot",
                "ra2_soviet_service_depot", "ra2_civilian_building"
            };
            foreach (var id in ids)
            {
                Assert.IsTrue(catalog.TryGet(id, out var def), id + " 未注册 HD-2D 图集");
                Assert.IsNotNull(def.Hull.Normal, id + " 缺少法线图");
                Assert.IsNotNull(def.Hull.Mste, id + " 缺少 MSTE 图");
                Assert.GreaterOrEqual(def.Hull.Cols * def.Hull.Rows, def.Hull.Directions * def.Hull.FrameCount, id + " 图集格数不足");
            }

            Assert.IsTrue(catalog.TryGet("ra2_gi", out var gi));
            Assert.AreEqual(8, gi.Hull.Directions);
            Assert.Greater(gi.Hull.FrameCount, 1, "步兵须带行走动画帧");
            Assert.IsTrue(catalog.TryGet("ra2_rhino", out var rhino));
            Assert.IsTrue(rhino.HasTurret && rhino.Turret.IsValid, "犀牛坦克须带独立炮塔图层");
            Assert.AreEqual(16, rhino.Turret.Directions);
            Vector2 ts = rhino.Turret.ResolvedSizeScale;
            // 正式母版的炮管 16 方向扫掠圆（含炮口焰）可以略超出车身裁切框，只要求独立裁切且不过分放大
            Assert.IsTrue(ts.x > 0f && ts.y > 0f && ts != Vector2.one, "炮塔须独立紧致裁切（SizeScale 不能是默认 1）");
            Assert.IsTrue(ts.x < 1.5f && ts.y < 1.5f, "炮塔裁切框不应超过车身 1.5 倍");
            Assert.Greater(rhino.Turret.PivotShift.y, rhino.Hull.PivotShift.y, "炮塔高于车身，枢轴偏移应更大");
        }

        [Test]
        public void Rig仅在移动或建筑时循环动画帧()
        {
            var go = new GameObject("rig");
            var tex = new Texture2D(4, 4);
            var def = ScriptableObject.CreateInstance<UnitSpriteDef>();
            def.DefId = "anim_test";
            def.Hull = new SpriteAtlasLayer { Albedo = tex, Cols = 8, Rows = 6, Directions = 8, Frames = 6, Fps = 10f };
            var quad = new Mesh();
            var mat = new Material(Shader.Find("Sprites/Default"));
            var rig = go.AddComponent<UnitSpriteRig>();
            rig.Bind(def, quad, mat, null, Color.white);

            var idle = new UnitView { Id = 1, DefId = "anim_test", Hp = 10f, MaxHp = 10f };
            rig.Sync(in idle, null, 0.25f);
            Assert.AreEqual(0, rig.LastHullAnimFrame, "静止单位保持第 0 帧");

            var moving = idle;
            moving.Velocity = new Vector2(0f, 1f);
            rig.Sync(in moving, null, 0.25f);
            Assert.AreEqual(2, rig.LastHullAnimFrame, "0.25s x 10fps -> 第 2 帧");
            rig.Sync(in moving, null, 0.4f);
            Assert.AreEqual(0, rig.LastHullAnimFrame, "0.65s 回绕至第 0 帧");
            rig.Sync(in idle, null, 0.1f);
            Assert.AreEqual(0, rig.LastHullAnimFrame);

            var building = idle;
            building.IsBuilding = true;
            rig.Sync(in building, null, 0.35f);
            Assert.AreEqual(3, rig.LastHullAnimFrame, "建筑常驻循环");

            Object.DestroyImmediate(go);
            Object.DestroyImmediate(def);
            Object.DestroyImmediate(mat);
            Object.DestroyImmediate(quad);
            Object.DestroyImmediate(tex);
        }
    }
}
