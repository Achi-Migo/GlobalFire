using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalFire.Presentation;

namespace GlobalFire.Tests.Play.Visual
{
    public class TerrainAttachedTests
    {
        [UnityTest]
        public IEnumerator 地形桌面含毡面障碍与指挥场坪()
        {
            var host = new GameObject("TerrainHost");
            host.AddComponent<TerrainView>();
            host.AddComponent<BattleFeedback>();
            yield return null;

            Assert.IsNotNull(host.GetComponent<TerrainView>());
            Assert.IsNotNull(host.GetComponent<BattleFeedback>());
            Transform felt = null, pad = null, obstacle = null;
            foreach (var t in host.GetComponentsInChildren<Transform>(true))
            {
                if (t.name == "Felt") felt = t;
                if (t.name == "Pad#0") pad = t;
                if (t.name == "Obstacle#0") obstacle = t;
            }
            Assert.IsNotNull(felt, "应有毡面");
            Assert.IsNotNull(pad, "应有己方指挥场坪");
            Assert.IsNotNull(obstacle, "应有障碍剪影");
            Object.DestroyImmediate(host);
            yield return null;
        }

        [UnityTest]
        public IEnumerator 地图切换驱动差异化天气与湿润积水效果()
        {
            var host = new GameObject("WeatherHost");
            var terrain = host.AddComponent<TerrainView>();
            yield return null;

            terrain.ApplyMap("iron_storm_basin");
            yield return null;
            Assert.AreEqual("iron_storm_basin", terrain.ActiveMapId);
            Assert.AreEqual("storm_thunder", terrain.ActiveWeatherId);
            Assert.IsTrue(terrain.WetPuddlesActive, "暴风雷电地图应启用湿润反光积水洼");

            terrain.ApplyMap("mediterranean_sun");
            yield return null;
            Assert.AreEqual("mediterranean_sun", terrain.ActiveMapId);
            Assert.AreEqual("sunny_coast", terrain.ActiveWeatherId);
            Assert.IsFalse(terrain.WetPuddlesActive, "晴朗午后海岸地图不应残留雨天积水洼");

            Object.DestroyImmediate(host);
            yield return null;
        }
    }
}
