using System.Collections;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalFire;
using GlobalFire.Core;

namespace GlobalFire.Tests.Play
{
    /// <summary>
    /// PlayMode 测试：在真实场景与渲染环境下验证运行时。
    /// 与 EditMode 的区别：这里跑的是 MonoBehaviour 生命周期、Resources 加载、渲染管线。
    /// </summary>
    public class RuntimeSceneTests
    {
        /// <summary>
        /// 反射查找 GameBootstrap：Type.GetType 对未限定程序集名的类型可能返回 null，
        /// 这里遍历已加载程序集兜底。
        /// </summary>
        static System.Type FindBootstrap()
        {
            var t = System.Type.GetType("GlobalFire.Runtime.GameBootstrap, GlobalFire");
            if (t != null) return t;
            foreach (var asm in System.AppDomain.CurrentDomain.GetAssemblies())
            {
                var found = asm.GetType("GlobalFire.Runtime.GameBootstrap");
                if (found != null) return found;
            }
            return null;
        }

        [UnityTest]
        public IEnumerator 场景可加载且数据从Resources读取()
        {
            var data = new DataManager(null, useResources: true);
            data.Load();

            Assert.IsTrue(data.IsLoaded,
                $"Resources 数据加载失败: {string.Join("; ", data.LoadErrors)}");
            Assert.GreaterOrEqual(data.Units.Count, 8);
            Assert.AreEqual(8, data.Factions.Count);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 场景含GameBootstrap并成功启动世界()
        {
            var bootType = FindBootstrap();
            Assert.IsNotNull(bootType, "GameBootstrap 类型应存在");

            // 在纯净场景中手动挂载并运行
            var go = new GameObject("GameBootstrap_Test");
            go.AddComponent(bootType);

            // 等两帧让 Awake/Start 执行
            yield return null;
            yield return null;

            var worldProp = bootType.GetProperty("World",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(worldProp, "应能读取静态 World");
            var world = worldProp.GetValue(null) as GameWorld;
            Assert.IsNotNull(world, "GameBootstrap 应初始化 GameWorld");

            // GF-P1-05：经典模式建筑（buildings.json）与基地车并入 Units；原有 8 个定义必须仍在，经典定义必须可生成
            foreach (var legacyId in new[] { "miner", "rifle", "bunker", "tank", "sniper", "oilrig", "beacon", "hq" })
                Assert.IsTrue(world.Data.Units.ContainsKey(legacyId), $"缺少原有单位定义 {legacyId}");
            Assert.Greater(world.Data.Buildings.Count, 0, "经典建筑表（buildings.json）应已加载");
            foreach (var id in world.Data.Buildings.Keys)
                Assert.IsTrue(world.Data.Units.ContainsKey(id), $"经典建筑 {id} 未并入 Units");
            Assert.IsTrue(world.Data.Units.ContainsKey(world.Data.Construction.mcvDefId), "基地车定义应已加载");
            Assert.GreaterOrEqual(world.Economy.Points.Count, 3, "地图点位应已建立");
            if (MapBuilder.ClassicMap(world) != null)
            {
                // classic_ra2（maps.json，红警2 开局）：每方只有一辆基地车（可能已被 AI 展开为建造厂）
                Assert.GreaterOrEqual(world.Combat.Units.Count, 2, "经典模式开局应为每方一辆基地车");
                foreach (var p in world.Players)
                    Assert.IsTrue(world.Combat.Units.Exists(u => u.OwnerId == p.Id), $"玩家 {p.Id} 缺少开局单位");
            }
            else
                Assert.GreaterOrEqual(world.Combat.Units.Count, 4, "应有初始单位");

            Object.DestroyImmediate(go);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 运行时逻辑随时间推进()
        {
            var bootType = FindBootstrap();
            Assert.IsNotNull(bootType, "GameBootstrap 类型应存在");
            var go = new GameObject("GameBootstrap_Tick");
            go.AddComponent(bootType);

            yield return null;   // Awake
            yield return null;   // Start

            var worldProp = bootType.GetProperty("World",
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
            var world = worldProp.GetValue(null) as GameWorld;
            Assume.That(world, Is.Not.Null, "世界未初始化，跳过");

            int startTick = world.Tick;

            // 等待逻辑线程推进（逻辑线程独立于渲染，约 8ms/步）
            float deadline = Time.realtimeSinceStartup + 5f;
            while (world.Tick < startTick + 50 && Time.realtimeSinceStartup < deadline)
                yield return null;

            Assert.Greater(world.Tick, startTick, "逻辑应在运行时持续推进");
            Assert.IsFalse(float.IsNaN(world.Time), "游戏时间不应为 NaN");

            Object.DestroyImmediate(go);
            yield return null;
        }

        [UnityTest]
        public IEnumerator URP管线已配置且无HDRP()
        {
            var pipeline = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline;
            Assert.IsNotNull(pipeline, "应存在渲染管线资产（URP）");
            Assert.That(pipeline.GetType().Name, Does.Contain("Universal"),
                $"渲染管线应为 URP，实际 {pipeline.GetType().Name}");
            yield return null;
        }

        [UnityTest]
        public IEnumerator 主场景文件存在()
        {
            // 用 Application.dataPath 定位，避免依赖 Editor 专属 API（Player 构建下不存在）
            var scenePath = System.IO.Path.Combine(
                Application.dataPath, "Scenes/Main.unity");
            Assert.IsTrue(File.Exists(scenePath), $"主场景缺失: {scenePath}");
            yield return null;
        }
    }
}
