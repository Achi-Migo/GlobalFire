using System;
using UnityEngine;

namespace GlobalFire.Presentation
{
    [Serializable]
    public struct SpriteAtlasLayer
    {
        public Texture2D Albedo;
        public Texture2D Normal;
        public Texture2D Mste;
        [Min(1)] public int Cols;
        [Min(1)] public int Rows;
        [Min(1)] public int Directions;
        public Vector3 LocalOffset;
        // 每方向动画帧数（<=0 视为 1，兼容旧资源）；图集索引 = dir * Frames + frame。
        public int Frames;
        public float Fps;
        // 图层四边形相对 WorldSize 的缩放（任一分量 <=0 视为 1）；炮塔等独立裁切图层用它保持像素密度一致。
        public Vector2 SizeScale;
        // 精灵平面内（x 右, y 上，世界单位）把地面枢轴对齐单位原点的四边形中心偏移；旧资源为 0。
        public Vector2 PivotShift;

        public int FrameCount => Frames > 0 ? Frames : 1;
        public Vector2 ResolvedSizeScale => SizeScale.x > 0f && SizeScale.y > 0f ? SizeScale : Vector2.one;
        public bool IsValid => Albedo != null && Cols > 0 && Rows > 0 && Directions > 0;
    }

    // Data asset describing an HD-2D pre-rendered multi-direction unit/building sprite rig.
    [CreateAssetMenu(fileName = "UnitSpriteDef", menuName = "GlobalFire/HD2D/Unit Sprite Def")]
    public sealed class UnitSpriteDef : ScriptableObject
    {
        public string DefId = "tank";
        public Vector2 WorldSize = new Vector2(18f, 18f);
        public float GroundOffset = 0.25f;
        public bool HasTurret;
        public SpriteAtlasLayer Hull = new SpriteAtlasLayer { Cols = 4, Rows = 4, Directions = 16 };
        public SpriteAtlasLayer Turret = new SpriteAtlasLayer { Cols = 4, Rows = 4, Directions = 16, LocalOffset = new Vector3(0f, 0.35f, -0.05f) };

        public bool IsValid => !string.IsNullOrEmpty(DefId) && Hull.IsValid;

        // Deterministic angle -> discrete direction index [0, directions - 1].
        // 0 deg = North (+Z), clockwise positive, matching blender_hd2d_baker.py.
        public static int QuantizeDirection(float angleDeg, int directions)
        {
            if (directions <= 1) return 0;
            float norm = angleDeg % 360f;
            if (norm < 0f) norm += 360f;
            float step = 360f / directions;
            int idx = Mathf.FloorToInt((norm + step * 0.5f) / step) % directions;
            return idx < 0 ? idx + directions : idx;
        }

        // Returns (scaleX, scaleY, offsetX, offsetY) for _FrameUV in GlobalFire/HD2D/UnitLit.
        // Atlas rows are packed top-to-bottom (row 0 at top); Unity UV v=0 is at bottom.
        public static Vector4 ComputeFrameUV(float angleDeg, int directions, int cols, int rows)
        {
            return ComputeFrameUV(angleDeg, directions, cols, rows, 0, 1);
        }

        // Animated variant: cell index = direction * frames + frame, row-major from the top-left cell.
        public static Vector4 ComputeFrameUV(float angleDeg, int directions, int cols, int rows, int frame, int frames)
        {
            int safeCols = Mathf.Max(1, cols);
            int safeRows = Mathf.Max(1, rows);
            int safeDirs = Mathf.Max(1, directions);

            int safeFrames = Mathf.Max(1, frames);
            int f = frame % safeFrames;
            if (f < 0) f += safeFrames;
            int idx = QuantizeDirection(angleDeg, safeDirs) * safeFrames + f;
            int col = idx % safeCols;
            int row = (idx / safeCols) % safeRows;

            float scaleX = 1f / safeCols;
            float scaleY = 1f / safeRows;
            float offsetX = col * scaleX;
            float offsetY = 1f - (row + 1) * scaleY;
            return new Vector4(scaleX, scaleY, offsetX, offsetY);
        }
    }
}
