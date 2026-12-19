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
    }
}
