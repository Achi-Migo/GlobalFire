using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace GlobalFire.UI
{
    /// <summary>
    /// 经典侧边栏 / HUD 原创金属皮肤：从 Resources/HudSkin 读取 tools/art/ui/gen_hud_skin.py 生成的贴图，
    /// 运行时以 9 宫格 Sprite 提供（贴图按 2x 绘制，Image.pixelsPerUnitMultiplier = 2）。
    /// 纯表现资源读取，不读写任何模拟状态。贴图缺失时返回 null，调用方回落到纯色面板。
    /// </summary>
    public static class HudSkin
    {
        public const string ResourceFolder = "HudSkin/";
        public const float PixelsPerUnitMultiplier = 2f;

        // 9 宫格边距（左, 下, 右, 上；像素），与 gen_hud_skin.py BORDERS 保持一致
        static readonly Dictionary<string, Vector4> Borders = new()
        {
            { "frame_outer", new Vector4(32, 32, 32, 32) },
            { "well_blue", new Vector4(28, 28, 28, 28) },
            { "well_dark", new Vector4(28, 28, 28, 28) },
            { "well_lcd", new Vector4(28, 28, 28, 28) },
            { "btn_normal", new Vector4(24, 20, 24, 20) },
            { "btn_hover", new Vector4(24, 20, 24, 20) },
            { "btn_pressed", new Vector4(24, 20, 24, 20) },
            { "btn_disabled", new Vector4(24, 20, 24, 20) },
            { "tab_normal", new Vector4(20, 18, 20, 18) },
            { "tab_hover", new Vector4(20, 18, 20, 18) },
            { "tab_active", new Vector4(20, 18, 20, 18) },
            { "tab_disabled", new Vector4(20, 18, 20, 18) },
            { "cameo_bezel", new Vector4(18, 18, 18, 18) },
            { "cameo_bezel_armed", new Vector4(18, 18, 18, 18) },
            { "cameo_bezel_ready", new Vector4(18, 18, 18, 18) },
            { "led", new Vector4(8, 8, 8, 8) },
            { "led_gloss", new Vector4(8, 8, 8, 8) },
            { "seam", new Vector4(8, 0, 8, 0) },
            { "marquee", new Vector4(16, 16, 16, 16) },
            { "nameplate", new Vector4(16, 10, 16, 10) },
        };

        static readonly Dictionary<string, Sprite> Sprites = new();
        static readonly Dictionary<string, Texture2D> Textures = new();

        public static Texture2D Texture(string name, bool repeat = false)
        {
            if (Textures.TryGetValue(name, out var cached) && cached != null) return cached;
            var tex = Resources.Load<Texture2D>(ResourceFolder + "hud_" + name);
            if (tex != null)
                tex.wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp;
            Textures[name] = tex;
            return tex;
        }

        public static Sprite Sprite(string name)
        {
            if (Sprites.TryGetValue(name, out var cached) && cached != null) return cached;
            var tex = Texture(name);
            Sprite sp = null;
            if (tex != null)
            {
                Borders.TryGetValue(name, out var border);
                sp = UnityEngine.Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f),
                    100f, 0, SpriteMeshType.FullRect, border);
                sp.name = "hud_" + name;
            }
            Sprites[name] = sp;
            return sp;
        }

        public static bool Available => Sprite("frame_outer") != null;

        /// <summary>把 Image 设为 9 宫格皮肤；返回是否成功（缺图时保持原样）。</summary>
        public static bool Apply(Image img, string name, bool fillCenter = true, float ppuMultiplier = PixelsPerUnitMultiplier)
        {
            if (img == null) return false;
            var sp = Sprite(name);
            if (sp == null) return false;
            img.sprite = sp;
            img.type = sp.border.sqrMagnitude > 0f ? Image.Type.Sliced : Image.Type.Simple;
            img.fillCenter = fillCenter;
            img.pixelsPerUnitMultiplier = ppuMultiplier;
            img.color = Color.white;
            return true;
        }

        /// <summary>按钮四态（常态/悬停/按下/禁用）用 SpriteSwap 表达。</summary>
        public static void ApplyButton(Button btn, Image img, string prefix)
        {
            if (btn == null || !Apply(img, prefix + "_normal")) return;
            btn.transition = Selectable.Transition.SpriteSwap;
            var st = new SpriteState
            {
                highlightedSprite = Sprite(prefix + "_hover"),
                selectedSprite = Sprite(prefix + "_normal"),
                pressedSprite = Sprite(prefix == "tab" ? "tab_active" : prefix + "_pressed"),
                disabledSprite = Sprite(prefix + "_disabled")
            };
            btn.spriteState = st;
        }
    }
}
