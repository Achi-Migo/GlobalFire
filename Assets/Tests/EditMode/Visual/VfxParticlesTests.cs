using NUnit.Framework;
using UnityEngine;
using GlobalFire.Presentation;

namespace GlobalFire.Tests.Visual
{
    /// <summary>战斗特效（VFX）：每个经典单位/建筑都有特效配置；粒子层用项目着色器与贴图构建、有上限、可干净销毁。</summary>
    public class VfxParticlesTests : GameTestBase
    {
        [Test]
        public void 经典单位与建筑都有特效配置()
        {
            Assert.Greater(VfxProfiles.Count, 0, "Resources/VFX/vfx_profiles.json 应能加载");
            foreach (var id in Data.Units.Keys)
                if (id.StartsWith("ra2_"))
                    Assert.IsTrue(VfxProfiles.TryGet(id, out _), $"单位 {id} 缺少 vfx_profiles.json 条目");
            foreach (var id in Data.Buildings.Keys)
                if (id.StartsWith("ra2_"))
                {
                    Assert.IsTrue(VfxProfiles.TryGet(id, out var p), $"建筑 {id} 缺少 vfx_profiles.json 条目");
                    Assert.AreEqual(VfxProfiles.Death.Building, p.Death, $"{id} 应使用建筑摧毁特效");
                }
            Assert.AreEqual(VfxProfiles.Weapon.Tesla, VfxProfiles.Get("ra2_tesla_coil", true).Weapon);
            Assert.AreEqual(VfxProfiles.Weapon.Prism, VfxProfiles.Get("ra2_prism_tower", true).Weapon);
        }

        [Test]
        public void 粒子层就绪且有上限并可干净销毁()
        {
            var root = new GameObject("VfxParticlesTest");
            try
            {
                var vfx = new VfxParticles(root.transform);
                Assert.IsTrue(vfx.Ready, "GlobalFire/VFX/Particle 着色器与 Resources/VFX 贴图应可加载");
                Assert.AreEqual((int)VfxParticles.Layer.Count, root.GetComponentsInChildren<ParticleSystem>(true).Length);
                Assert.IsNotNull(vfx.ArcMaterial);
                Assert.IsNotNull(vfx.BeamMaterial);
                for (int i = 0; i < 2000; i++)
                    vfx.Emit(VfxParticles.Layer.Spark, new Vector3(i, 5f, 0f), Vector3.up, 1f, 1f, Color.white, 0f, 0f, (uint)i);
                Assert.LessOrEqual(vfx.LiveParticles, VfxParticles.TotalCap, "粒子总数不得超过预算");
                vfx.Clear();
                vfx.Dispose();
                Assert.IsFalse(vfx.Ready);
                Assert.AreEqual(0, root.transform.childCount, "销毁后不应残留粒子对象");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
