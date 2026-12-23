using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Economy;
using GlobalFire.Presentation;
using GlobalFire.UI;

namespace GlobalFire.Tests.Visual
{
    public class PresentationLayoutTests : GameTestBase
    {
        [Test]
        public void 表现帧点位与MapBuilder一致()
        {
            var w = NewWorld(11, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            var frame = new PresentationFrame();
            frame.Capture(w, 0);

            Assert.AreEqual(0, frame.PlayerId);
            Assert.GreaterOrEqual(frame.Points.Count, w.Economy.Points.Count);
            Assert.AreEqual(w.Economy.Points.Count, frame.Points.Count);

            var expected = new Dictionary<int, CapturePoint>();
            foreach (var p in w.Economy.Points) expected[p.Id] = p;
            foreach (var view in frame.Points)
            {
                Assert.IsTrue(expected.TryGetValue(view.Id, out var src), $"缺逻辑点 {view.Id}");
                Assert.AreEqual(src.Kind, view.Kind);
                Assert.AreEqual(src.Position.x, view.Position.x, 0.01f);
                Assert.AreEqual(src.Position.y, view.Position.y, 0.01f);
            }
        }

        [Test]
        public void 表现帧不含世界引用且可拷贝值()
        {
            var w = NewWorld(12, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            var u = w.Combat.Spawn("tank", 0, new Vector2(40, -40));
            var frame = new PresentationFrame();
            frame.Capture(w, 0);
            Assert.Greater(frame.Units.Count, 0);
            int id = frame.Units[0].Id;
            float hp = frame.Units[0].Hp;
            u.SetHpForTest(1f);
            Assert.AreEqual(id, frame.Units[0].Id);
            Assert.AreEqual(hp, frame.Units[0].Hp, 0.001f, "帧应是快照，不应跟着活体血量变");
            Assert.AreEqual(1f, u.Hp, 0.001f);
        }

        [Test]
        public void 六类棋子网格可租还且峰值有界()
        {
            var host = new GameObject("PoolHost");
            var pool = host.AddComponent<UnitPool>();
            string[] kinds = { "hq", "bunker", "miner", "tank", "sniper", "rifle" };
            var leased = new List<Transform>();
            var meshes = new HashSet<Mesh>();
            foreach (var kind in kinds)
            {
                var t = pool.Rent(100 + leased.Count, kind, 0);
                Assert.IsNotNull(t);
                Assert.IsTrue(t.gameObject.activeSelf);
                var mesh = t.GetComponent<MeshFilter>().sharedMesh;
                Assert.IsNotNull(mesh, kind + " 应有网格");
                Assert.Greater(mesh.vertexCount, 8, kind + " 轮廓顶点过少");
                meshes.Add(mesh);
                leased.Add(t);
            }
            Assert.AreEqual(6, meshes.Count, "六类轮廓应使用不同网格");
            Assert.AreEqual(6, pool.Peak);
            foreach (var t in leased) pool.Release(t);
            var again = pool.Rent(200, "tank", 1);
            Assert.LessOrEqual(pool.Peak, 6);
            Assert.AreEqual(Quaternion.Euler(0, 180, 0), again.localRotation, "红方棋子朝南");
            Object.DestroyImmediate(host);
        }

        [Test]
        public void 相机焦点有限且HUD矩形公开()
        {
            var camGo = new GameObject("Cam");
            var cam = camGo.AddComponent<Camera>();
            cam.pixelRect = new Rect(0, 0, 1280, 720);
            var rig = camGo.AddComponent<RtsCamera>();
            rig.Focus(new Vector2(-120f, -800f));
            Assert.IsTrue(float.IsFinite(camGo.transform.position.x));
            Assert.IsTrue(float.IsFinite(camGo.transform.position.z));

            var layout = new HudRenderer.Layout(1280f, 720f);
            Assert.Greater(layout.Train.width, 0f);
            Assert.Greater(layout.Map.width, 0f);
            Assert.Greater(layout.Controls.width, 0f);
            Assert.Greater(layout.Sidebar.width, 160f, "右侧经典红警高清指挥边栏应具备有效宽度");
            Assert.AreEqual(0f, layout.Top.width, "对局顶栏已撤出战场");
            Assert.AreEqual(0f, layout.Info.width, "左下信息板已撤出战场");
            Assert.Greater(layout.Sidebar.x, 200f, "右侧边栏应把主战场留给左侧全屏区域");
            Assert.GreaterOrEqual(layout.Map.x, layout.Sidebar.x, "小地图应归属右侧边栏内");
            Assert.GreaterOrEqual(layout.Orders.x, layout.Sidebar.x, "生产队列应归属右侧边栏内");
            Assert.GreaterOrEqual(layout.CreditBar.x, layout.Sidebar.x, "资金栏应归属右侧边栏内");
            Assert.GreaterOrEqual(layout.PowerGauge.x, layout.Sidebar.x, "电力条应归属右侧边栏内");
            Assert.False(layout.CreditBar.Overlaps(layout.Map), "资金栏与雷达不应重叠");
            Assert.False(layout.Map.Overlaps(layout.Orders), "雷达与建造格不应重叠");
            Assert.False(layout.PowerGauge.Overlaps(layout.Orders), "电力条与建造格不应重叠");

            var compact = new HudRenderer.Layout(800f, 450f);
            var field = new Rect(0f, 0f, compact.Sidebar.x, 450f);
            Assert.False(compact.Sidebar.Overlaps(field), "800x450 下右侧边栏不应侵入左侧战场");
            Assert.False(compact.Map.Overlaps(compact.Orders), "小地图与建造格不应重叠");
            Assert.False(compact.Tactical.Overlaps(compact.Orders), "战术条与生产栏不应重叠");
            Assert.False(compact.BlackMarket.Overlaps(compact.Orders), "黑市条与生产栏不应重叠");
            Assert.False(compact.BlackMarket.Overlaps(compact.Map), "黑市条与小地图不应重叠");
            Object.DestroyImmediate(camGo);
        }

        [Test]
        public void 不同地图绑定各自差异化天气场景预设()
        {
            Assert.GreaterOrEqual(MapWeatherCatalog.Maps.Length, 4, "应至少支持 4 张差异化天气场景地图");
            var seenWeathers = new HashSet<string>();
            foreach (var map in MapWeatherCatalog.Maps)
            {
                var preset = MapWeatherCatalog.GetWeather(map.DefaultWeatherId);
                Assert.AreEqual(map.DefaultWeatherId, preset.Id, $"地图 {map.MapId} 绑定的天气 {map.DefaultWeatherId} 必须存在");
                seenWeathers.Add(preset.Id);
            }
            Assert.GreaterOrEqual(seenWeathers.Count, 4, "不同地图应绑定各自独立天气预设");

            var sunny = MapWeatherCatalog.GetWeather("sunny_coast");
            var storm = MapWeatherCatalog.GetWeather("storm_thunder");
            Assert.AreEqual(0f, sunny.RainIntensity, 0.001f, "晴朗海岸地图不应降雨");
            Assert.Greater(storm.RainIntensity, 0.5f, "暴风雷电地图应启用强降雨");
            Assert.Greater(storm.LightningStrength, 0.5f, "暴风雷电地图应启用雷电闪光");
            Assert.Greater(storm.SurfaceSmoothness, sunny.SurfaceSmoothness, "暴风雨地图地表湿润反光度应显著高于晴朗地图");
        }

        [Test]
        public void 样板间38度透视相机与缩放及默认开关兼容()
        {
            int prevStyle = GlobalFire.Runtime.GameBootstrap.CaptureStyle;
            bool prevSlice = GlobalFire.Runtime.GameBootstrap.SliceMode;
            var camGo = new GameObject("SliceCam");
            try
            {
                Assert.IsFalse(prevSlice, "默认 SliceMode 必须关闭以保证现网基线不变");
                GlobalFire.Runtime.GameBootstrap.CaptureStyle = 4;
                GlobalFire.Runtime.GameBootstrap.SliceMode = true;

                var cam = camGo.AddComponent<Camera>();
                cam.pixelRect = new Rect(0, 0, 1280, 720);
                var rig = camGo.AddComponent<RtsCamera>();
                rig.Home();

                Assert.IsFalse(cam.orthographic, "GFSTYLE=4 应启用透视相机");
                Assert.AreEqual(30f, cam.fieldOfView, 0.01f, "GFSTYLE=4 FOV 应为 30 度");
                Assert.AreEqual(38f, camGo.transform.eulerAngles.x, 0.1f, "GFSTYLE=4 俯角应为 38 度");

                float distBefore = camGo.transform.position.y;
                rig.ZoomStepBy(2f);
                float distAfterZoomIn = camGo.transform.position.y;
                Assert.Less(distAfterZoomIn, distBefore, "透视模式下滚轮拉近应降低相机高度");

                rig.ZoomStepBy(-4f);
                float distAfterZoomOut = camGo.transform.position.y;
                Assert.Greater(distAfterZoomOut, distAfterZoomIn, "透视模式下滚轮拉远应升高相机高度");
                Assert.IsTrue(float.IsFinite(camGo.transform.position.x) && float.IsFinite(camGo.transform.position.z));
            }
            finally
            {
                GlobalFire.Runtime.GameBootstrap.CaptureStyle = prevStyle;
                GlobalFire.Runtime.GameBootstrap.SliceMode = prevSlice;
                Object.DestroyImmediate(camGo);
            }
        }
    }
}
