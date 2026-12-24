using NUnit.Framework;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Presentation;
using GlobalFire.UI;

namespace GlobalFire.Tests.Visual
{
    /// <summary>
    /// Phase A2：红警2式 2:1 斜视角（CameraProjection.Ra2Dimetric，pitch 30° / yaw 45°）。
    /// 校验投影比例、按模式选择、相机朝向、屏幕↔地面拾取往返（选中/框选/建筑放置虚影都走 ScreenPointToRay + 地面平面）
    /// 与键盘平移方向；旧投影（原创模式）保持原值。
    /// </summary>
    public class CameraProjectionTests : GameTestBase
    {
        [TearDown]
        public void ResetProjection() => CameraProjection.Reset();

        [Test]
        public void 经典模式数据选择红警2斜视角_原创模式保持旧投影()
        {
            Assert.AreEqual(CameraProjection.Ra2DimetricId, Data.GameModes[GameModeIds.ClassicRa2].cameraProjection);
            Assert.AreEqual(CameraProjection.LegacyTopDownId, Data.GameModes[GameModeIds.GlobalFireOriginal].cameraProjection);
            var p = CameraProjection.Resolve(Data.GameModes[GameModeIds.ClassicRa2].cameraProjection);
            Assert.AreEqual(30f, p.Pitch, 1e-4f);
            Assert.AreEqual(45f, p.Yaw, 1e-4f);
            var legacy = CameraProjection.Resolve(null);
            Assert.AreEqual(56f, legacy.Pitch, 1e-4f);
            Assert.AreEqual(0f, legacy.Yaw, 1e-4f);
            Assert.AreEqual(136f, legacy.OrthoSize, 1e-4f);
        }

        [Test]
        public void 地面正方格投影为2比1菱形()
        {
            var go = new GameObject("ProjCam");
            var cam = go.AddComponent<Camera>();
            cam.orthographic = true;
            cam.orthographicSize = 100f;
            cam.pixelRect = new Rect(0, 0, 1280, 720);
            var p = CameraProjection.Ra2Dimetric;
            go.transform.SetPositionAndRotation(-(p.Rotation * Vector3.forward) * 300f, p.Rotation);
            // 一个 12×12（1 格）的正方形：左右两角水平距离应为上下两角垂直距离的 2 倍
            Vector3 s = cam.WorldToScreenPoint(new Vector3(0f, 0f, -6f));
            Vector3 n = cam.WorldToScreenPoint(new Vector3(0f, 0f, 6f));
            Vector3 w = cam.WorldToScreenPoint(new Vector3(-6f, 0f, 0f));
            Vector3 e = cam.WorldToScreenPoint(new Vector3(6f, 0f, 0f));
            Vector3 sw = cam.WorldToScreenPoint(new Vector3(-6f, 0f, -6f));
            Vector3 ne = cam.WorldToScreenPoint(new Vector3(6f, 0f, 6f));
            Vector3 nw = cam.WorldToScreenPoint(new Vector3(-6f, 0f, 6f));
            Vector3 se = cam.WorldToScreenPoint(new Vector3(6f, 0f, -6f));
            float width = Mathf.Abs(se.x - nw.x);
            float height = Mathf.Abs(ne.y - sw.y);
            Assert.AreEqual(2f, width / height, 0.01f, "pitch 30° / yaw 45° 应得到 2:1 菱形");
            Assert.AreEqual(nw.y, se.y, 0.01f, "西北/东南两角在同一水平线上（菱形左右角）");
            Assert.AreEqual(sw.x, ne.x, 0.01f, "西南/东北两角在同一竖直线上（菱形上下角）");
            Assert.Greater(n.y, s.y, "北在画面上方");
            Assert.Greater(e.x, w.x, "东在画面右侧");
            Object.DestroyImmediate(go);
        }

        [Test]
        public void 斜视角相机朝向_拾取往返与平移方向()
        {
            CameraProjection.Select(CameraProjection.Ra2DimetricId);
            var go = new GameObject("RtsCam");
            var cam = go.AddComponent<Camera>();
            cam.pixelRect = new Rect(0, 0, 1280, 720);
            var rig = go.AddComponent<RtsCamera>();
            rig.Focus(new Vector2(120f, -300f));
            Assert.IsTrue(cam.orthographic);
            Assert.Less(Quaternion.Angle(go.transform.rotation, Quaternion.Euler(30f, 45f, 0f)), 0.01f);
            Assert.AreEqual(112f, cam.orthographicSize, 1e-3f, "斜视角默认正交尺寸");
            Assert.Less((rig.CurrentFocus - new Vector2(120f, -300f)).magnitude, 0.01f, "焦点（含 HUD 偏移）应回到请求点");

            // 屏幕 -> 地面 -> 屏幕往返（单位选中、框选、建筑放置虚影共用的拾取路径）
            var plane = new Plane(Vector3.up, Vector3.zero);
            foreach (var px in new[] { new Vector2(200f, 150f), new Vector2(640f, 360f), new Vector2(1000f, 600f) })
            {
                var ray = cam.ScreenPointToRay(px);
                Assert.IsTrue(plane.Raycast(ray, out float d), $"屏幕点 {px} 应命中地面");
                var g = ray.GetPoint(d);
                Vector3 back = cam.WorldToScreenPoint(g);
                Assert.AreEqual(px.x, back.x, 0.05f);
                Assert.AreEqual(px.y, back.y, 0.05f);
                Assert.Greater(back.z, cam.nearClipPlane, "可见地面必须在近裁剪面之外");
                Assert.Less(back.z, cam.farClipPlane, "可见地面必须在远裁剪面之内");
            }

            // 键盘“上”= 屏幕上方 = 地面东北方向
            Vector3 before = cam.WorldToScreenPoint(new Vector3(120f, 0f, -300f));
            rig.PanByAxis(Vector2.up, 0.05f);
            Vector3 after = cam.WorldToScreenPoint(new Vector3(120f, 0f, -300f));
            Assert.Less(after.y, before.y - 1f, "按上平移后地面点在画面中下移");
            Assert.AreEqual(before.x, after.x, 0.5f, "纯竖直平移不应产生横向漂移");
            Object.DestroyImmediate(go);
        }

        [Test]
        public void 旧投影保持原创模式数值()
        {
            CameraProjection.Reset();
            var go = new GameObject("RtsCamLegacy");
            var cam = go.AddComponent<Camera>();
            cam.pixelRect = new Rect(0, 0, 1280, 720);
            var rig = go.AddComponent<RtsCamera>();
            rig.Focus(Vector2.zero);
            Assert.Less(Quaternion.Angle(go.transform.rotation, Quaternion.Euler(56f, 0f, 0f)), 0.01f);
            Assert.AreEqual(136f, cam.orthographicSize, 1e-3f);
            Object.DestroyImmediate(go);
        }
    }
}
