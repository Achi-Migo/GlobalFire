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
    }
}
