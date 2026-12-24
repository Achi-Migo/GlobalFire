using System;
using System.Globalization;
using UnityEngine;

namespace GlobalFire.Presentation
{
    /// <summary>
    /// 环境美术评审用镜头：发货版命令行带 <c>-gfenvcam x,z[,ortho]</c> 时，每帧最后把主相机移到地图点 (x, z)
    /// （保持当前投影的俯角 / 偏航与相机到地面的距离），用于 1280×720 截图评审不同地图区域。
    /// 不带参数时不会被挂上（TerrainView.ApplyClassicTerrain 判断）；纯表现，不影响模拟与输入。
    /// </summary>
    [DefaultExecutionOrder(32000)]
    public sealed class EnvReviewCamera : MonoBehaviour
    {
        Vector2 _focus;
        float _ortho;
        bool _valid;

        void Awake()
        {
            var args = Environment.GetCommandLineArgs();
            int i = Array.IndexOf(args, "-gfenvcam");
            if (i < 0 || i + 1 >= args.Length) return;
            var parts = args[i + 1].Split(',');
            if (parts.Length < 2) return;
            var ci = CultureInfo.InvariantCulture;
            _valid = float.TryParse(parts[0], NumberStyles.Float, ci, out _focus.x)
                     & float.TryParse(parts[1], NumberStyles.Float, ci, out _focus.y);
            if (parts.Length > 2) float.TryParse(parts[2], NumberStyles.Float, ci, out _ortho);
        }

        void LateUpdate()
        {
            if (!_valid) return;
            var cam = Camera.main;
            if (!cam) return;
            var rot = CameraProjection.Active.Rotation;
            var fwd = rot * Vector3.forward;
            // 保持相机到地面的视线距离（裁剪面不变）
            float dist = (fwd.y < -1e-3f ? Mathf.Max(200f, -cam.transform.position.y / fwd.y) : 1200f) + Mathf.Max(0f, _ortho - 112f) * 3f;
            cam.transform.rotation = rot;
            cam.transform.position = new Vector3(_focus.x, 0f, _focus.y) - fwd * dist;
            if (_ortho > 1f && cam.orthographic) cam.orthographicSize = _ortho;
            cam.farClipPlane = Mathf.Max(cam.farClipPlane, dist + 2400f);
        }
    }
}
