using UnityEngine;

namespace GlobalFire.Presentation
{
    /// <summary>
    /// 一组 RTS 正交投影参数。游戏相机（GlobalFire.UI.RtsCamera）、HD-2D 精灵 billboard（UnitSpriteRig）、
    /// 太阳方向（TerrainView）与 Blender 烘焙相机（tools/art/blender/gf_master_lib.py PROJECTIONS）必须使用同一组数值，
    /// 否则 8/16 方向精灵与地面透视对不上。改这里必须同步改 gf_master_lib.py 与 docs/art/art-bible.md §2。
    /// </summary>
    public readonly struct CameraProjectionPreset
    {
        public readonly string Id;
        /// <summary>俯角（度，0 = 平视，90 = 正俯视）。</summary>
        public readonly float Pitch;
        /// <summary>偏航（度，Unity 绕 +Y 顺时针俯视；0 = 朝正北）。</summary>
        public readonly float Yaw;
        /// <summary>默认正交尺寸（CaptureStyle 0 / 其他）。</summary>
        public readonly float OrthoSize;
        /// <summary>默认正交尺寸（CaptureStyle 1 classic-hd）。</summary>
        public readonly float OrthoSizeHd;
        /// <summary>加到天气太阳偏航上的偏移（度），让主光在屏幕上保持“左上方”。</summary>
        public readonly float SunYawOffset;

        public CameraProjectionPreset(string id, float pitch, float yaw, float orthoSize, float orthoSizeHd, float sunYawOffset)
        {
            Id = id;
            Pitch = pitch;
            Yaw = yaw;
            OrthoSize = orthoSize;
            OrthoSizeHd = orthoSizeHd;
            SunYawOffset = sunYawOffset;
        }

        public Quaternion Rotation => Quaternion.Euler(Pitch, Yaw, 0f);
        /// <summary>地面纵深在屏幕上的压缩比 sin(pitch)；pitch 30° 时 = 0.5，即 2:1 菱形格。</summary>
        public float GroundTilt => Mathf.Sin(Pitch * Mathf.Deg2Rad);
        public bool IsRotated => Mathf.Abs(Yaw) > 0.01f;
        /// <summary>屏幕“上”在地面 (x, z) 平面上的单位方向。</summary>
        public Vector2 GroundUp => new Vector2(Mathf.Sin(Yaw * Mathf.Deg2Rad), Mathf.Cos(Yaw * Mathf.Deg2Rad));
        /// <summary>屏幕“右”在地面 (x, z) 平面上的单位方向。</summary>
        public Vector2 GroundRight => new Vector2(Mathf.Cos(Yaw * Mathf.Deg2Rad), -Mathf.Sin(Yaw * Mathf.Deg2Rad));
        /// <summary>地图方块在屏幕横向上的跨度系数 |cos yaw| + |sin yaw|（yaw 45° 时为 √2，即菱形对角线）。</summary>
        public float FootprintSpan => Mathf.Abs(Mathf.Cos(Yaw * Mathf.Deg2Rad)) + Mathf.Abs(Mathf.Sin(Yaw * Mathf.Deg2Rad));
        public Vector2 ScreenToGround(Vector2 screenAxis) => GroundRight * screenAxis.x + GroundUp * screenAxis.y;
    }

    /// <summary>投影预设表；由 gamemodes.json 的 cameraProjection 字段按模式选择（GameBootstrap 建世界时调用 Select）。</summary>
    public static class CameraProjection
    {
        public const string LegacyTopDownId = "legacy_topdown";
        public const string Ra2DimetricId = "ra2_dimetric";

        /// <summary>原创模式沿用的旧投影：俯角 56°、偏航 0、正交 136 / 118。</summary>
        public static readonly CameraProjectionPreset LegacyTopDown = new CameraProjectionPreset(LegacyTopDownId, 56f, 0f, 136f, 118f, 0f);

        /// <summary>
        /// 红警2式 2:1 等距（dimetric）：pitch = asin(1/2) = 30°，yaw = 45°，正交。地面正方格投影为宽:高 = 2:1 的菱形
        /// （与红警2 的 60×30 像素地格同比例）；建筑可见南、西两个侧面，车辆可见侧翼。
        /// 正交 112：1280×720 下 1 格 = 38.6 像素（菱形 54.5×27.3 像素，约红警2 原生 60×30 的 0.9 倍）；classic-hd 100。
        /// 太阳偏航 +166°：默认晴天 Euler(48,-34) -> (48,132)，光从西北高空照来；视空间方向约 (-0.67, 0.63, 0.40)，
        /// 即屏幕左上主光：顶面最亮、西侧面（画面左侧）中等、南侧面（画面右侧）落在暗部，形成红警2式的强体积对比。
        /// </summary>
        public static readonly CameraProjectionPreset Ra2Dimetric = new CameraProjectionPreset(Ra2DimetricId, 30f, 45f, 112f, 100f, 166f);

        /// <summary>当前投影；未选择时为旧投影（EditMode 测试、未加载 gamemodes.json 的场合保持旧行为）。</summary>
        public static CameraProjectionPreset Active { get; private set; } = LegacyTopDown;

        public static CameraProjectionPreset Resolve(string id) =>
            id == Ra2DimetricId ? Ra2Dimetric : LegacyTopDown;

        public static void Select(string id) => Active = Resolve(id);

        public static void Reset() => Active = LegacyTopDown;
    }
}
