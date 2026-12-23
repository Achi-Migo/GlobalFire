using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.UI
{
    /// <summary>
    /// 经典红警 2 高清风格程序化 2.5D 军事建造头像图集与拉丝银灰钢甲纹理缓存。
    /// 纯确定性逐像素栅格渲染，按阵营与单位键缓存一次，随 HUD 生命周期安全释放。
    /// </summary>
    public sealed class HudIconAtlas : IDisposable
    {
        public const int CameoWidth = 96;
        public const int CameoHeight = 64;
        const int SteelSize = 64;

        readonly Dictionary<(int ownerId, string key), Texture2D> _cameos = new();
        Texture2D _brushedSteel;
        bool _disposed;

        public Texture2D GetBrushedSteel()
        {
            if (_disposed) return Texture2D.whiteTexture;
            if (_brushedSteel == null)
                _brushedSteel = BuildBrushedSteelTexture();
            return _brushedSteel;
        }

        public Texture2D GetCameo(int ownerId, string key)
        {
            if (_disposed || string.IsNullOrEmpty(key)) return Texture2D.whiteTexture;
            int factionKey = ownerId == 0 ? 0 : 1;
            var cacheKey = (factionKey, key);
            if (_cameos.TryGetValue(cacheKey, out var tex) && tex != null)
                return tex;

            tex = TryLoadHd2dCameo(key) ?? BuildCameoTexture(factionKey, key);
            _cameos[cacheKey] = tex;
            return tex;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            foreach (var kv in _cameos)
            {
                if (kv.Value != null && kv.Value.name.StartsWith("GF_Cameo", StringComparison.Ordinal))
                    DestroyTex(kv.Value);
            }
            _cameos.Clear();
            DestroyTex(_brushedSteel);
            _brushedSteel = null;
        }

        static void DestroyTex(Texture2D tex)
        {
            if (tex == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(tex);
            else UnityEngine.Object.DestroyImmediate(tex);
        }

        // 确定性像素哈希，用于拉丝钢纹与矿石闪点（不依赖任何非确定性 API）
        static float Hash01(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0x00FFFFFFu) / 16777215f;
            }
        }

        static Texture2D BuildBrushedSteelTexture()
        {
            var tex = new Texture2D(SteelSize, SteelSize, TextureFormat.RGBA32, false)
            {
                name = "GF_BrushedSteel64",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };

            var pixels = new Color32[SteelSize * SteelSize];
            for (int y = 0; y < SteelSize; y++)
            {
                float rowStreak = (Hash01(0, y, 17) - 0.5f) * 0.14f;
                float fineBand = Mathf.Sin(y * Mathf.PI * 2f / 16f) * 0.025f;
                for (int x = 0; x < SteelSize; x++)
                {
                    // 水平拉丝纹理：沿 X 方向平滑拉伸的细微金属拉痕 + 轻斜向高光光泽
                    float streakLong = (Hash01(x >> 3, y, 31) - 0.5f) * 0.10f;
                    float microGrain = (Hash01(x, y, 73) - 0.5f) * 0.045f;
                    float sheen = Mathf.Sin((x + y * 0.5f) * Mathf.PI * 2f / SteelSize) * 0.03f;
                    float lum = Mathf.Clamp(0.88f + rowStreak + fineBand + streakLong + microGrain + sheen, 0.70f, 1.0f);
                    // 轻微冷银蓝金属色温，贴合经典红警 2 拉丝银钢边栏
                    byte r = (byte)Mathf.RoundToInt(Mathf.Clamp01(lum * 0.96f) * 255f);
                    byte g = (byte)Mathf.RoundToInt(Mathf.Clamp01(lum * 0.99f) * 255f);
                    byte b = (byte)Mathf.RoundToInt(Mathf.Clamp01(lum * 1.03f) * 255f);
                    pixels[y * SteelSize + x] = new Color32(r, g, b, 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(false, false);
            return tex;
        }

        static Texture2D TryLoadHd2dCameo(string key)
        {
            var src = Resources.Load<Texture2D>("HD2D/Cameos/" + key);
            if (src == null) return null;
            if (!src.isReadable)
                return src;
            var copy = UnityEngine.Object.Instantiate(src);
            copy.name = "GF_CameoHd2d_" + key;
            copy.hideFlags = HideFlags.HideAndDontSave;
            copy.filterMode = FilterMode.Bilinear;
            copy.wrapMode = TextureWrapMode.Clamp;
            return copy;
        }

        static Texture2D BuildCameoTexture(int factionKey, string key)
        {
            var canvas = new PixelCanvas(CameoWidth, CameoHeight);

            Color teamMain = factionKey == 0 ? new Color(0.16f, 0.56f, 0.98f) : new Color(0.90f, 0.22f, 0.18f);
            Color teamBright = factionKey == 0 ? new Color(0.50f, 0.85f, 1.00f) : new Color(1.00f, 0.50f, 0.40f);
            Color teamDark = factionKey == 0 ? new Color(0.07f, 0.24f, 0.54f) : new Color(0.46f, 0.08f, 0.08f);

            switch (key)
            {
                case "rifle":
                    PaintRifleCameo(canvas, teamMain, teamBright, teamDark);
                    break;
                case "tank":
                    PaintTankCameo(canvas, teamMain, teamBright, teamDark);
                    break;
                case "sniper":
                    PaintSniperCameo(canvas, teamMain, teamBright, teamDark);
                    break;
                case "miner":
                    PaintMinerCameo(canvas, teamMain, teamBright, teamDark);
                    break;
                case "bunker":
                    PaintBunkerCameo(canvas, teamMain, teamBright, teamDark);
                    break;
                case "hq":
                    PaintHqCameo(canvas, teamMain, teamBright, teamDark);
                    break;
                default:
                    PaintBackdrop(canvas, new Color(0.15f, 0.30f, 0.50f), new Color(0.36f, 0.58f, 0.78f),
                        new Color(0.84f, 0.76f, 0.56f), new Color(0.28f, 0.32f, 0.36f), new Color(0.14f, 0.18f, 0.22f),
                        38f, new Vector2(22f, 14f), new Color(1f, 0.92f, 0.72f, 0.42f));
                    break;
            }

            ApplyCameoPolish(canvas, teamBright);
            return canvas.ToTexture($"GF_Cameo_{key}_{factionKey}");
        }

        // ------------------------------------------------------------
        // 1. 步枪兵 (Classic RA2 GI)
        // ------------------------------------------------------------
        static void PaintRifleCameo(PixelCanvas c, Color team, Color teamHi, Color teamLo)
        {
            PaintBackdrop(c,
                new Color(0.14f, 0.31f, 0.55f),
                new Color(0.36f, 0.58f, 0.80f),
                new Color(0.95f, 0.78f, 0.50f),
                new Color(0.34f, 0.36f, 0.34f),
                new Color(0.16f, 0.18f, 0.20f),
                39f, new Vector2(18f, 13f), new Color(1.0f, 0.92f, 0.70f, 0.52f));

            // 远景微弱指挥塔剪影
            c.FillRect(68, 27, 8, 12, new Color(0.16f, 0.25f, 0.38f, 0.45f));
            c.FillRect(79, 31, 10, 8, new Color(0.16f, 0.25f, 0.38f, 0.40f));

            // 地面投影
            c.FillEllipse(45f, 51f, 20f, 5.5f, new Color(0.03f, 0.05f, 0.08f, 0.62f));

            // 战术长裤与双腿
            c.FillQuad(new Vector2(36, 40), new Vector2(44, 40), new Vector2(41, 51), new Vector2(33, 51), new Color(0.24f, 0.28f, 0.26f));
            c.FillQuad(new Vector2(45, 40), new Vector2(54, 40), new Vector2(56, 51), new Vector2(47, 51), new Color(0.18f, 0.22f, 0.21f));
            c.FillQuad(new Vector2(36, 40), new Vector2(40, 40), new Vector2(38, 50), new Vector2(34, 50), new Color(0.34f, 0.39f, 0.36f));

            // 躯干战术防弹背心（经典 GI 钢蓝灰+橄榄绿防弹衣）
            c.FillQuad(new Vector2(33, 23), new Vector2(55, 24), new Vector2(53, 42), new Vector2(35, 42), new Color(0.27f, 0.33f, 0.31f));
            c.FillQuad(new Vector2(34, 24), new Vector2(44, 24), new Vector2(43, 41), new Vector2(36, 41), new Color(0.38f, 0.45f, 0.42f));
            // 胸甲护板分割与腰带
            c.FillRect(37, 27, 13, 8, new Color(0.33f, 0.40f, 0.44f));
            c.FillRect(37, 27, 13, 2, new Color(0.56f, 0.65f, 0.72f));
            c.FillRect(35, 38, 19, 3, new Color(0.14f, 0.16f, 0.18f));
            c.FillRect(42, 38, 4, 3, new Color(0.76f, 0.66f, 0.34f)); // 金属腰带扣

            // 鲜明阵营色左肩甲与臂章（立即可辨红蓝阵营）
            c.FillEllipse(33.5f, 27.5f, 6.2f, 5.2f, team);
            c.FillEllipse(32.5f, 26.2f, 3.8f, 2.5f, teamHi);
            c.FillEllipse(55.5f, 28.0f, 5.2f, 4.6f, teamLo);
            c.FillEllipse(54.5f, 26.8f, 3.2f, 2.2f, team);
            // 胸口阵营斜纹标识
            c.DrawLine(39, 29, 48, 29, 1.4f, teamHi);

            // 头部与面颊阴影
            c.FillEllipse(44.5f, 19.5f, 5.5f, 6.0f, new Color(0.80f, 0.62f, 0.49f));
            c.FillEllipse(46.5f, 20.5f, 3.5f, 4.5f, new Color(0.58f, 0.42f, 0.32f));
            // 战术墨镜/眉下阴影
            c.FillRect(42, 18, 7, 2, new Color(0.10f, 0.14f, 0.20f));

            // 经典红警 2 钢盔（高光圆顶 + 压低盔檐）
            c.FillEllipse(44f, 14.5f, 8.6f, 6.2f, new Color(0.32f, 0.40f, 0.44f));
            c.FillEllipse(41.5f, 12.6f, 5.2f, 3.2f, new Color(0.56f, 0.66f, 0.72f));
            c.FillEllipse(39.8f, 11.6f, 2.4f, 1.3f, new Color(0.88f, 0.94f, 1.00f)); // 钢盔金属高光点
            c.DrawLine(35.5f, 16.5f, 53.0f, 16.2f, 2.0f, new Color(0.18f, 0.24f, 0.28f)); // 盔檐
            c.DrawLine(36.5f, 15.6f, 51.5f, 15.4f, 0.9f, teamHi); // 钢盔阵营细饰带

            // 双臂与斜持突击步枪（从左下枪托指向右上枪口）
            c.DrawLine(33f, 29f, 40f, 35f, 4.6f, new Color(0.32f, 0.38f, 0.36f));
            c.DrawLine(54f, 29f, 57f, 33f, 4.2f, new Color(0.24f, 0.29f, 0.28f));

            // 步枪枪托与机匣
            c.DrawLine(36f, 37f, 64f, 24f, 3.2f, new Color(0.12f, 0.14f, 0.17f));
            c.DrawLine(38f, 35.8f, 62f, 24.4f, 1.1f, new Color(0.62f, 0.70f, 0.78f)); // 金属拉机柄高光
            // 弹匣与护木
            c.DrawLine(51f, 31f, 53f, 37f, 2.4f, new Color(0.16f, 0.19f, 0.22f));
            // 细长枪管与准星
            c.DrawLine(63f, 24.2f, 77f, 17.5f, 1.8f, new Color(0.15f, 0.18f, 0.22f));
            c.DrawLine(64f, 23.6f, 76f, 17.9f, 0.7f, new Color(0.74f, 0.82f, 0.90f));
            c.DrawLine(73f, 19.3f, 72.2f, 16.5f, 1.2f, new Color(0.18f, 0.20f, 0.24f));

            // 护手掌
            c.FillCircle(42f, 35f, 2.6f, new Color(0.76f, 0.58f, 0.45f));
            c.FillCircle(57f, 28f, 2.5f, new Color(0.70f, 0.52f, 0.40f));

            // 枪口微弱金属反光星芒
            DrawSparkle(c, 77.5f, 17.2f, 4.5f, new Color(1.0f, 0.95f, 0.78f, 0.95f));
        }

        // ------------------------------------------------------------
        // 2. 主战坦克 (Classic RA2 Grizzly / Rhino Tank)
        // ------------------------------------------------------------
        static void PaintTankCameo(PixelCanvas c, Color team, Color teamHi, Color teamLo)
        {
            PaintBackdrop(c,
                new Color(0.16f, 0.30f, 0.50f),
                new Color(0.42f, 0.56f, 0.72f),
                new Color(0.95f, 0.74f, 0.44f),
                new Color(0.36f, 0.34f, 0.30f),
                new Color(0.18f, 0.18f, 0.19f),
                37f, new Vector2(20f, 12f), new Color(1.0f, 0.88f, 0.62f, 0.50f));

            // 坦克宽大地面接触影
            c.FillEllipse(46f, 47.5f, 32f, 8.5f, new Color(0.03f, 0.04f, 0.06f, 0.68f));

            // 远侧（左后）重型履带
            c.FillQuad(new Vector2(18, 34), new Vector2(40, 27), new Vector2(42, 34), new Vector2(19, 41), new Color(0.13f, 0.15f, 0.17f));

            // 前侧（近景）重型履带与负重轮
            c.FillQuad(new Vector2(28, 43), new Vector2(68, 36), new Vector2(66, 46), new Vector2(30, 50), new Color(0.11f, 0.13f, 0.15f));
            c.DrawLine(29f, 43.2f, 67.5f, 36.4f, 1.3f, new Color(0.44f, 0.49f, 0.54f));
            for (int w = 0; w < 5; w++)
            {
                float t = w / 4f;
                float wx = Mathf.Lerp(34f, 62f, t);
                float wy = Mathf.Lerp(46.8f, 41.6f, t);
                c.FillCircle(wx, wy, 3.0f, new Color(0.24f, 0.28f, 0.31f));
                c.FillCircle(wx - 0.5f, wy - 0.5f, 1.3f, new Color(0.56f, 0.62f, 0.68f));
            }

            // 倾斜复合装甲车体（3/4 等轴测 3 面立体着色）
            // 车体顶面（受日光照射）
            c.FillQuad(new Vector2(22, 32), new Vector2(54, 25), new Vector2(73, 30), new Vector2(38, 39), new Color(0.50f, 0.57f, 0.54f));
            // 车体前倾斜首上装甲
            c.FillQuad(new Vector2(38, 39), new Vector2(73, 30), new Vector2(71, 37), new Vector2(37, 44), new Color(0.32f, 0.38f, 0.39f));
            // 车体左侧裙板
            c.FillQuad(new Vector2(22, 32), new Vector2(38, 39), new Vector2(37, 45), new Vector2(21, 39), new Color(0.23f, 0.28f, 0.30f));
            // 车体亮边缘高光与散热格栅
            c.DrawLine(22f, 32f, 54f, 25f, 1.2f, new Color(0.80f, 0.88f, 0.90f));
            c.DrawLine(38f, 39f, 73f, 30f, 1.3f, new Color(0.76f, 0.84f, 0.86f));
            // 鲜明阵营侧裙条纹与前大灯
            c.FillQuad(new Vector2(44, 38), new Vector2(67, 32.5f), new Vector2(66.5f, 35.5f), new Vector2(43.5f, 41), team);
            c.DrawLine(44.5f, 38.2f, 66.8f, 32.8f, 0.9f, teamHi);
            c.FillCircle(69.5f, 33.0f, 1.6f, new Color(1.0f, 0.96f, 0.72f)); // 车前灯

            // 重型倒角炮塔（顶面 + 左侧受光面 + 右前阴影面）
            c.FillQuad(new Vector2(30, 21), new Vector2(51, 18), new Vector2(59, 23), new Vector2(38, 27), new Color(0.60f, 0.68f, 0.66f));
            c.FillQuad(new Vector2(30, 21), new Vector2(38, 27), new Vector2(37, 34), new Vector2(28, 29), new Color(0.36f, 0.43f, 0.44f));
            c.FillQuad(new Vector2(38, 27), new Vector2(59, 23), new Vector2(58, 30), new Vector2(37, 34), new Color(0.24f, 0.30f, 0.34f));
            c.DrawLine(30f, 21f, 51f, 18f, 1.2f, new Color(0.88f, 0.94f, 0.96f));
            // 炮塔阵营识别徽标与车长舱盖
            c.FillQuad(new Vector2(31, 24), new Vector2(37, 28), new Vector2(36.5f, 31.5f), new Vector2(30.5f, 27.5f), team);
            c.FillEllipse(42.5f, 21.5f, 4.8f, 2.3f, new Color(0.42f, 0.49f, 0.50f));
            c.FillEllipse(42.0f, 21.0f, 3.2f, 1.4f, new Color(0.72f, 0.80f, 0.82f));
            // 无线电天线
            c.DrawLine(32f, 21f, 27f, 9f, 0.9f, new Color(0.78f, 0.86f, 0.92f));

            // 粗壮 120mm 主炮炮管（向右上方伸出 + 抽烟装置 + 金属反光）
            c.DrawLine(56f, 25.5f, 84f, 17.0f, 4.2f, new Color(0.18f, 0.22f, 0.26f));
            c.DrawLine(56f, 24.4f, 83.5f, 16.0f, 1.5f, new Color(0.74f, 0.82f, 0.88f));
            c.DrawLine(66f, 22.5f, 73f, 20.4f, 5.4f, new Color(0.28f, 0.34f, 0.38f)); // 炮管抽烟装置
            c.DrawLine(66.5f, 21.2f, 72.5f, 19.4f, 1.3f, new Color(0.84f, 0.90f, 0.94f));
            c.FillCircle(84.5f, 16.8f, 2.2f, new Color(0.10f, 0.12f, 0.16f));

            // 炮口亮金电光闪点
            DrawSparkle(c, 85.0f, 16.6f, 6.2f, new Color(1.0f, 0.94f, 0.68f, 0.95f));
        }

        // ------------------------------------------------------------
        // 3. 狙击手 (Classic RA2 Recon Scout Sniper)
        // ------------------------------------------------------------
        static void PaintSniperCameo(PixelCanvas c, Color team, Color teamHi, Color teamLo)
        {
            PaintBackdrop(c,
                new Color(0.08f, 0.24f, 0.40f),
                new Color(0.18f, 0.46f, 0.62f),
                new Color(0.58f, 0.86f, 0.90f),
                new Color(0.22f, 0.28f, 0.30f),
                new Color(0.11f, 0.15f, 0.18f),
                39f, new Vector2(74f, 13f), new Color(0.62f, 0.98f, 1.00f, 0.48f));

            // 远山冷峻剪影
            c.FillTri(new Vector2(0, 39), new Vector2(24, 24), new Vector2(50, 39), new Color(0.14f, 0.27f, 0.38f, 0.55f));
            c.FillTri(new Vector2(44, 39), new Vector2(70, 26), new Vector2(96, 39), new Color(0.12f, 0.24f, 0.35f, 0.50f));

            // 地面投影
            c.FillEllipse(41f, 50f, 24f, 5.5f, new Color(0.02f, 0.04f, 0.07f, 0.68f));

            // 跪姿吉利斗篷/侦察风衣剪影
            c.FillQuad(new Vector2(21, 25), new Vector2(40, 24), new Vector2(49, 48), new Vector2(18, 49), new Color(0.20f, 0.27f, 0.26f));
            c.FillQuad(new Vector2(23, 25), new Vector2(36, 24), new Vector2(34, 46), new Vector2(20, 47), new Color(0.30f, 0.40f, 0.37f));
            // 迷彩折皱亮线
            c.DrawLine(24f, 27f, 28f, 44f, 1.5f, new Color(0.46f, 0.58f, 0.52f, 0.7f));
            c.DrawLine(31f, 26f, 38f, 44f, 1.4f, new Color(0.14f, 0.20f, 0.20f, 0.7f));
            // 鲜明阵营色围巾/肩章
            c.FillQuad(new Vector2(27, 23), new Vector2(41, 25), new Vector2(39, 30), new Vector2(25, 29), team);
            c.DrawLine(27f, 24f, 40f, 25.5f, 1.2f, teamHi);

            // 侦察圆边帽 / 兜帽头部（向右瞄准）
            c.FillEllipse(33.5f, 18.0f, 6.5f, 6.0f, new Color(0.24f, 0.32f, 0.30f));
            c.FillEllipse(35.5f, 19.5f, 3.6f, 3.4f, new Color(0.76f, 0.58f, 0.46f));
            // 宽檐丛林帽檐（经典红警狙击手轮廓）
            c.FillEllipse(33.0f, 14.5f, 10.5f, 2.8f, new Color(0.32f, 0.42f, 0.38f));
            c.FillEllipse(32.5f, 12.6f, 6.0f, 3.2f, new Color(0.44f, 0.56f, 0.50f));
            c.DrawLine(24f, 14.8f, 43f, 15.2f, 1.1f, new Color(0.68f, 0.78f, 0.74f));

            // 托枪手臂
            c.DrawLine(30f, 29f, 47f, 31f, 4.0f, new Color(0.26f, 0.34f, 0.32f));
            c.FillCircle(48f, 30f, 2.4f, new Color(0.74f, 0.56f, 0.44f));

            // 超长精密反器材狙击步枪（横贯画面至右上角）
            c.DrawLine(27f, 31f, 59f, 24.5f, 3.2f, new Color(0.11f, 0.14f, 0.18f)); // 枪托+机匣
            c.DrawLine(29f, 30f, 58f, 23.8f, 1.0f, new Color(0.56f, 0.66f, 0.74f));
            c.DrawLine(58f, 24.6f, 86f, 18.8f, 2.0f, new Color(0.14f, 0.17f, 0.21f)); // 超长重枪管
            c.DrawLine(59f, 24.0f, 85f, 18.4f, 0.8f, new Color(0.76f, 0.86f, 0.94f));
            // 枪口制退器
            c.DrawLine(84f, 19.2f, 88f, 18.3f, 3.2f, new Color(0.22f, 0.26f, 0.30f));
            // 折叠两脚架
            c.DrawLine(62f, 25f, 67f, 43f, 1.3f, new Color(0.22f, 0.26f, 0.30f));
            c.DrawLine(61f, 25f, 58f, 44f, 1.3f, new Color(0.16f, 0.20f, 0.24f));

            // 顶部超大高倍战术瞄准镜
            c.DrawLine(41f, 22.8f, 58f, 19.3f, 3.4f, new Color(0.16f, 0.20f, 0.26f));
            c.DrawLine(42f, 21.8f, 57f, 18.6f, 1.0f, new Color(0.68f, 0.82f, 0.92f));
            c.FillCircle(58.5f, 19.2f, 2.2f, new Color(0.20f, 0.92f, 1.00f)); // 镜片蓝青反光

            // 经典电青十字瞄准镜星芒 + 激光瞄准细线
            c.DrawLine(59.5f, 19.0f, 92f, 12.2f, 0.8f, new Color(0.32f, 0.96f, 1.00f, 0.50f));
            DrawSparkle(c, 59.0f, 19.0f, 7.5f, new Color(0.45f, 0.98f, 1.00f, 0.98f));
            // 瞄准十字准星微标（右上角）
            c.DrawCircleOutline(82f, 12f, 5.2f, 0.9f, new Color(0.40f, 0.96f, 1.00f, 0.72f));
            c.DrawLine(75f, 12f, 89f, 12f, 0.7f, new Color(0.40f, 0.96f, 1.00f, 0.58f));
            c.DrawLine(82f, 5f, 82f, 19f, 0.7f, new Color(0.40f, 0.96f, 1.00f, 0.58f));
        }

        // ------------------------------------------------------------
        // 4. 武装矿车 (Classic RA2 War Miner)
        // ------------------------------------------------------------
        static void PaintMinerCameo(PixelCanvas c, Color team, Color teamHi, Color teamLo)
        {
            PaintBackdrop(c,
                new Color(0.18f, 0.34f, 0.54f),
                new Color(0.48f, 0.62f, 0.74f),
                new Color(0.98f, 0.82f, 0.44f),
                new Color(0.40f, 0.35f, 0.26f),
                new Color(0.20f, 0.17f, 0.13f),
                38f, new Vector2(24f, 12f), new Color(1.0f, 0.92f, 0.60f, 0.55f));

            // 宽大地面投影
            c.FillEllipse(48f, 48.5f, 34f, 8.5f, new Color(0.04f, 0.04f, 0.05f, 0.68f));

            // 重型工业装甲履带
            c.FillQuad(new Vector2(18, 39), new Vector2(62, 37), new Vector2(61, 47), new Vector2(20, 48), new Color(0.12f, 0.14f, 0.16f));
            for (int i = 0; i < 4; i++)
            {
                float wx = 26f + i * 10.5f;
                c.FillCircle(wx, 44.5f, 3.2f, new Color(0.26f, 0.30f, 0.34f));
                c.FillCircle(wx - 0.5f, 44.0f, 1.4f, new Color(0.62f, 0.68f, 0.74f));
            }

            // 后部巨大敞口矿斗（高耸金灿灿的满载矿石堆！）
            c.FillQuad(new Vector2(14, 24), new Vector2(45, 21), new Vector2(46, 39), new Vector2(16, 40), new Color(0.36f, 0.42f, 0.46f));
            c.FillQuad(new Vector2(16, 26), new Vector2(44, 23), new Vector2(45, 39), new Vector2(17, 40), new Color(0.24f, 0.29f, 0.34f));
            // 矿斗加强钢肋
            c.DrawLine(25f, 25f, 26f, 39f, 1.6f, new Color(0.56f, 0.62f, 0.68f));
            c.DrawLine(35f, 24f, 36f, 39f, 1.6f, new Color(0.56f, 0.62f, 0.68f));
            c.DrawLine(14f, 24f, 45f, 21f, 1.5f, new Color(0.80f, 0.86f, 0.90f));
            // 矿斗侧壁阵营色饰带
            c.FillQuad(new Vector2(17, 32), new Vector2(44, 30), new Vector2(44, 34), new Vector2(17, 36), team);

            // 满溢璀璨金矿堆（多层金黄、琥珀、高光切面）
            c.FillEllipse(29.5f, 21.0f, 14.5f, 7.2f, new Color(0.84f, 0.56f, 0.12f));
            c.FillEllipse(28.0f, 19.2f, 11.2f, 5.4f, new Color(0.98f, 0.78f, 0.22f));
            c.FillEllipse(24.5f, 18.0f, 5.5f, 3.0f, new Color(1.00f, 0.92f, 0.48f));
            c.FillEllipse(33.5f, 18.8f, 5.0f, 2.8f, new Color(1.00f, 0.86f, 0.32f));
            // 璀璨金矿闪光点
            DrawSparkle(c, 24f, 16.5f, 4.2f, new Color(1.0f, 0.98f, 0.82f, 0.98f));
            DrawSparkle(c, 34f, 18.0f, 3.6f, new Color(1.0f, 0.95f, 0.70f, 0.95f));

            // 前部重装甲驾驶室
            c.FillQuad(new Vector2(44, 21), new Vector2(65, 22), new Vector2(68, 39), new Vector2(45, 40), new Color(0.46f, 0.53f, 0.58f));
            c.FillQuad(new Vector2(56, 22), new Vector2(65, 22), new Vector2(68, 39), new Vector2(57, 39), new Color(0.30f, 0.36f, 0.42f));
            c.DrawLine(44f, 21f, 65f, 22f, 1.3f, new Color(0.84f, 0.90f, 0.96f));
            // 驾驶室阵营色涂装与电青反光防弹风挡
            c.FillRect(46, 32, 20, 4, team);
            c.FillQuad(new Vector2(48, 24), new Vector2(63, 24.5f), new Vector2(64, 30), new Vector2(48, 30), new Color(0.10f, 0.24f, 0.38f));
            c.DrawLine(49f, 25f, 61f, 25.3f, 1.3f, new Color(0.54f, 0.92f, 1.00f));

            // 车顶自卫机枪小炮塔（经典武装矿车标志）
            c.FillEllipse(53f, 18.5f, 6.5f, 3.5f, new Color(0.40f, 0.46f, 0.50f));
            c.FillEllipse(52f, 17.5f, 4.2f, 1.8f, new Color(0.72f, 0.78f, 0.84f));
            c.DrawLine(58f, 18.2f, 71f, 16.0f, 1.8f, new Color(0.16f, 0.19f, 0.22f));
            c.DrawLine(58f, 17.6f, 70f, 15.5f, 0.7f, new Color(0.76f, 0.82f, 0.88f));

            // 前部宽大金属铲矿斗 + 黄黑工业警示条纹
            c.FillQuad(new Vector2(64, 35), new Vector2(84, 37), new Vector2(80, 47), new Vector2(61, 46), new Color(0.54f, 0.58f, 0.60f));
            c.FillQuad(new Vector2(66, 37), new Vector2(82, 38.5f), new Vector2(79, 45), new Vector2(64, 44.5f), new Color(0.28f, 0.31f, 0.34f));
            // 工业黄警示齿边
            for (int k = 0; k < 4; k++)
            {
                float sx = 64f + k * 4.5f;
                c.DrawLine(sx, 45.5f, sx + 2.2f, 41.5f, 1.8f, new Color(0.96f, 0.76f, 0.16f));
            }
            c.DrawLine(64f, 35f, 84f, 37f, 1.2f, new Color(0.88f, 0.92f, 0.96f));
        }

        // ------------------------------------------------------------
        // 5. 防御地堡 (Classic RA2 Heavy Reinforced Pillbox / Bunker)
        // ------------------------------------------------------------
        static void PaintBunkerCameo(PixelCanvas c, Color team, Color teamHi, Color teamLo)
        {
            PaintBackdrop(c,
                new Color(0.15f, 0.30f, 0.48f),
                new Color(0.38f, 0.56f, 0.74f),
                new Color(0.88f, 0.78f, 0.58f),
                new Color(0.35f, 0.34f, 0.28f),
                new Color(0.18f, 0.18f, 0.16f),
                36f, new Vector2(20f, 11f), new Color(1.0f, 0.94f, 0.76f, 0.48f));

            // 宽阔地面阴影与夯土掩体基座
            c.FillEllipse(48f, 47.5f, 36f, 9.5f, new Color(0.04f, 0.05f, 0.06f, 0.65f));
            c.FillEllipse(48f, 45.5f, 33f, 8.2f, new Color(0.46f, 0.40f, 0.30f));

            // 底层环绕沙袋掩体（经典红警碉堡沙袋群）
            for (int i = 0; i < 8; i++)
            {
                float t = i / 7f;
                float bx = Mathf.Lerp(20f, 76f, t);
                float by = 45.5f + Mathf.Sin(t * Mathf.PI) * 3.8f;
                c.FillEllipse(bx, by, 5.4f, 2.8f, new Color(0.60f, 0.53f, 0.38f));
                c.FillEllipse(bx - 0.8f, by - 0.7f, 3.4f, 1.4f, new Color(0.76f, 0.69f, 0.52f));
            }

            // 八角形钢筋混凝土厚重地堡主体（左亮面 + 正中面 + 右暗面 + 顶面）
            // 左侧受光斜面
            c.FillQuad(new Vector2(22, 26), new Vector2(36, 30), new Vector2(34, 44), new Vector2(18, 40), new Color(0.64f, 0.68f, 0.70f));
            // 正前立面
            c.FillQuad(new Vector2(36, 30), new Vector2(60, 30), new Vector2(62, 44), new Vector2(34, 44), new Color(0.50f, 0.55f, 0.58f));
            // 右侧阴影斜面
            c.FillQuad(new Vector2(60, 30), new Vector2(74, 26), new Vector2(78, 40), new Vector2(62, 44), new Color(0.32f, 0.37f, 0.42f));
            // 钢筋混凝土屋顶八角盖板
            c.FillQuad(new Vector2(32, 20), new Vector2(64, 20), new Vector2(74, 26), new Vector2(22, 26), new Color(0.76f, 0.80f, 0.82f));
            c.FillQuad(new Vector2(22, 26), new Vector2(74, 26), new Vector2(60, 30), new Vector2(36, 30), new Color(0.66f, 0.71f, 0.74f));

            // 铆接钢板转角加强肋与阵营识别条带
            c.DrawLine(36f, 30f, 34f, 44f, 1.6f, new Color(0.30f, 0.35f, 0.40f));
            c.DrawLine(60f, 30f, 62f, 44f, 1.6f, new Color(0.22f, 0.27f, 0.32f));
            c.DrawLine(22f, 26f, 32f, 20f, 1.2f, new Color(0.92f, 0.96f, 0.98f));
            c.DrawLine(32f, 20f, 64f, 20f, 1.2f, new Color(0.92f, 0.96f, 0.98f));

            // 阵营识别护条
            c.FillQuad(new Vector2(20, 37), new Vector2(34.5f, 41), new Vector2(34, 43.5f), new Vector2(19, 39.5f), team);
            c.FillRect(35, 41, 26, 3, team);
            c.FillQuad(new Vector2(61, 41), new Vector2(76, 37), new Vector2(77, 39.5f), new Vector2(61.5f, 43.5f), teamLo);

            // 经典深邃黑色水平射击孔 + 双联机枪炮口
            c.FillQuad(new Vector2(24, 31), new Vector2(34, 34), new Vector2(34, 37.5f), new Vector2(23, 34.5f), new Color(0.05f, 0.07f, 0.10f));
            c.FillRect(37, 34, 22, 4, new Color(0.05f, 0.07f, 0.10f));
            c.FillQuad(new Vector2(62, 34), new Vector2(72, 31), new Vector2(73, 34.5f), new Vector2(62, 37.5f), new Color(0.04f, 0.06f, 0.09f));
            // 射击孔内探出的重机枪管与电光反光
            c.DrawLine(46f, 36f, 55f, 38.5f, 2.0f, new Color(0.24f, 0.28f, 0.32f));
            c.DrawLine(46f, 35.2f, 54f, 37.6f, 0.8f, new Color(0.80f, 0.88f, 0.94f));

            // 顶部装甲炮塔/发光防御晶体挂载座（呼应红警防御塔美学）
            c.FillEllipse(48f, 22.5f, 11f, 4.2f, new Color(0.36f, 0.42f, 0.48f));
            c.FillEllipse(48f, 20.5f, 8.2f, 3.4f, new Color(0.56f, 0.64f, 0.70f));
            // 顶部防御武器与电光青传感核心
            c.DrawLine(52f, 19.0f, 70f, 14.5f, 2.6f, new Color(0.20f, 0.24f, 0.30f));
            c.DrawLine(52f, 18.2f, 69f, 13.8f, 1.0f, new Color(0.78f, 0.86f, 0.94f));
            c.FillEllipse(46.5f, 17.5f, 3.6f, 3.8f, teamHi);
            DrawSparkle(c, 46.5f, 16.5f, 5.2f, new Color(0.65f, 0.98f, 1.00f, 0.95f));
        }

        // ------------------------------------------------------------
        // 6. 定位基地 (Classic RA2 Construction Yard)
        // ------------------------------------------------------------
        static void PaintHqCameo(PixelCanvas c, Color team, Color teamHi, Color teamLo)
        {
            PaintBackdrop(c,
                new Color(0.12f, 0.30f, 0.58f),
                new Color(0.32f, 0.58f, 0.84f),
                new Color(0.92f, 0.84f, 0.60f),
                new Color(0.34f, 0.37f, 0.40f),
                new Color(0.17f, 0.20f, 0.24f),
                36f, new Vector2(18f, 11f), new Color(1.0f, 0.95f, 0.78f, 0.52f));

            // 混凝土基础平台 + 经典安全黄边线
            c.FillQuad(new Vector2(10, 41), new Vector2(48, 30), new Vector2(86, 41), new Vector2(48, 52), new Color(0.36f, 0.40f, 0.44f));
            c.DrawLine(12f, 41f, 48f, 51f, 1.3f, new Color(0.94f, 0.78f, 0.22f, 0.85f));
            c.DrawLine(48f, 51f, 84f, 41f, 1.3f, new Color(0.94f, 0.78f, 0.22f, 0.65f));

            // 左侧钢铁拱顶装配主厂房（红警建造厂经典银钢弧顶）
            c.FillQuad(new Vector2(16, 26), new Vector2(44, 19), new Vector2(56, 25), new Vector2(28, 34), new Color(0.66f, 0.73f, 0.78f));
            c.FillQuad(new Vector2(16, 26), new Vector2(28, 34), new Vector2(28, 42), new Vector2(16, 36), new Color(0.38f, 0.45f, 0.52f));
            c.FillQuad(new Vector2(28, 34), new Vector2(56, 25), new Vector2(56, 35), new Vector2(28, 42), new Color(0.26f, 0.33f, 0.40f));
            // 厂房拱顶银钢加强筋
            for (int r = 0; r < 4; r++)
            {
                float t = (r + 0.5f) / 4f;
                var a = Vector2.Lerp(new Vector2(17, 26), new Vector2(43, 19.5f), t);
                var b = Vector2.Lerp(new Vector2(28, 33.5f), new Vector2(55, 25.5f), t);
                c.DrawLine(a.x, a.y, b.x, b.y, 1.2f, new Color(0.88f, 0.94f, 0.98f, 0.75f));
            }
            // 前部电光蓝/阵营指挥舱与发光全景窗
            c.FillQuad(new Vector2(24, 34), new Vector2(43, 39), new Vector2(43, 45), new Vector2(24, 41), team);
            c.FillQuad(new Vector2(43, 39), new Vector2(55, 35), new Vector2(55, 42), new Vector2(43, 45), teamLo);
            c.FillQuad(new Vector2(26, 36), new Vector2(41, 39.8f), new Vector2(41, 42.5f), new Vector2(26, 39), new Color(0.45f, 0.92f, 1.00f));
            c.DrawLine(24f, 34f, 43f, 39f, 1.2f, teamHi);

            // 右侧标志性亮黄塔式起重机悬臂（经典红警 2 建造厂灵魂剪影！）
            Color craneGold = new Color(0.96f, 0.74f, 0.14f);
            Color craneHi = new Color(1.00f, 0.92f, 0.48f);
            Color craneDark = new Color(0.62f, 0.42f, 0.06f);
            // 塔基与旋转座
            c.FillQuad(new Vector2(60, 32), new Vector2(73, 32), new Vector2(75, 41), new Vector2(58, 41), new Color(0.32f, 0.37f, 0.42f));
            c.FillRect(61, 34, 11, 3, team);
            // 垂直塔身桁架
            c.DrawLine(64f, 33f, 64f, 12f, 2.2f, craneGold);
            c.DrawLine(70f, 33f, 70f, 12f, 2.2f, craneDark);
            for (float y = 14f; y <= 30f; y += 5f)
            {
                c.DrawLine(64f, y, 70f, y + 3f, 1.0f, craneHi);
                c.DrawLine(70f, y, 64f, y + 3f, 1.0f, craneGold);
            }
            // 向左上延伸的亮黄大悬臂桁架
            c.DrawLine(67f, 11f, 32f, 11f, 2.4f, craneGold);
            c.DrawLine(67f, 15f, 36f, 14f, 1.8f, craneDark);
            c.DrawLine(67f, 10.4f, 33f, 10.4f, 0.9f, craneHi);
            // 悬臂斜拉钢索 + 尾部配重块
            c.DrawLine(67f, 8f, 34f, 11f, 0.9f, new Color(0.84f, 0.90f, 0.96f));
            c.DrawLine(67f, 8f, 80f, 12f, 1.0f, new Color(0.84f, 0.90f, 0.96f));
            c.FillRect(74, 11, 8, 4, new Color(0.30f, 0.34f, 0.38f));
            // 吊索与钢钩
            c.DrawLine(42f, 14f, 42f, 23f, 0.9f, new Color(0.86f, 0.92f, 0.96f));
            c.FillRect(40, 22, 4, 3, craneGold);

            // 屋顶雷达小天线高光
            DrawSparkle(c, 34f, 38f, 4.5f, new Color(0.55f, 0.96f, 1.00f, 0.95f));
        }

        // ------------------------------------------------------------
        // 公共背景与润色
        // ------------------------------------------------------------
        static void PaintBackdrop(
            PixelCanvas c,
            Color skyTop, Color skyMid, Color horizon,
            Color groundTop, Color groundBot,
            float horizonY, Vector2 sunPos, Color sunGlow)
        {
            for (int y = 0; y < c.Height; y++)
            {
                for (int x = 0; x < c.Width; x++)
                {
                    Color col;
                    if (y < horizonY)
                    {
                        float t = y / Mathf.Max(1f, horizonY);
                        col = t < 0.62f
                            ? Color.Lerp(skyTop, skyMid, t / 0.62f)
                            : Color.Lerp(skyMid, horizon, (t - 0.62f) / 0.38f);
                        // 戏剧化斜向战场日光束
                        float beam = Mathf.Sin((x * 0.08f + y * 0.05f) * 1.4f) * 0.045f;
                        col.r = Mathf.Clamp01(col.r + beam);
                        col.g = Mathf.Clamp01(col.g + beam * 0.95f);
                        col.b = Mathf.Clamp01(col.b + beam * 0.8f);
                    }
                    else
                    {
                        float gt = (y - horizonY) / Mathf.Max(1f, c.Height - horizonY);
                        col = Color.Lerp(groundTop, groundBot, gt);
                        float grain = (Hash01(x, y, 101) - 0.5f) * 0.035f;
                        col.r = Mathf.Clamp01(col.r + grain);
                        col.g = Mathf.Clamp01(col.g + grain);
                        col.b = Mathf.Clamp01(col.b + grain);
                    }

                    // 太阳/大气辉光
                    float dist = Vector2.Distance(new Vector2(x, y), sunPos);
                    if (dist < 38f)
                    {
                        float g = Mathf.Pow(1f - dist / 38f, 2.2f) * sunGlow.a;
                        col = Color.Lerp(col, new Color(sunGlow.r, sunGlow.g, sunGlow.b, 1f), g);
                    }

                    col.a = 1f;
                    c.SetPixel(x, y, col);
                }
            }

            // 地平线微亮切线
            c.DrawLine(0, horizonY, c.Width - 1, horizonY, 1.0f, new Color(1f, 0.95f, 0.84f, 0.25f));
        }

        static void DrawSparkle(PixelCanvas c, float cx, float cy, float radius, Color col)
        {
            c.DrawLine(cx - radius, cy, cx + radius, cy, 1.0f, col);
            c.DrawLine(cx, cy - radius, cx, cy + radius, 1.0f, col);
            float d = radius * 0.55f;
            Color soft = new Color(col.r, col.g, col.b, col.a * 0.65f);
            c.DrawLine(cx - d, cy - d, cx + d, cy + d, 0.8f, soft);
            c.DrawLine(cx - d, cy + d, cx + d, cy - d, 0.8f, soft);
            c.FillCircle(cx, cy, 1.5f, Color.white);
        }

        static void ApplyCameoPolish(PixelCanvas c, Color rimGlow)
        {
            // 轻微四角暗角 + 顶部 1px 金属镜面高光，提升红警 2 图标质感
            float cx = c.Width * 0.5f;
            float cy = c.Height * 0.45f;
            for (int y = 0; y < c.Height; y++)
            {
                for (int x = 0; x < c.Width; x++)
                {
                    float dx = (x - cx) / cx;
                    float dy = (y - cy) / (c.Height * 0.55f);
                    float r2 = dx * dx + dy * dy;
                    if (r2 > 0.65f)
                    {
                        float vig = Mathf.Clamp01((r2 - 0.65f) * 0.28f);
                        c.BlendPixel(x, y, new Color(0.02f, 0.05f, 0.11f, vig));
                    }
                }
            }
            c.DrawLine(0, 0, c.Width - 1, 0, 1f, new Color(rimGlow.r, rimGlow.g, rimGlow.b, 0.35f));
        }

        // ------------------------------------------------------------
        // 轻量级顶向左下坐标抗锯齿软光栅画布 (0,0 = 左上角)
        // ------------------------------------------------------------
        sealed class PixelCanvas
        {
            public readonly int Width;
            public readonly int Height;
            readonly Color[] _buf;

            public PixelCanvas(int width, int height)
            {
                Width = width;
                Height = height;
                _buf = new Color[width * height];
            }

            public void SetPixel(int x, int y, Color c)
            {
                if ((uint)x >= (uint)Width || (uint)y >= (uint)Height) return;
                _buf[y * Width + x] = c;
            }

            public void BlendPixel(int x, int y, Color src)
            {
                if ((uint)x >= (uint)Width || (uint)y >= (uint)Height || src.a <= 0.001f) return;
                int idx = y * Width + x;
                Color dst = _buf[idx];
                float a = Mathf.Clamp01(src.a);
                float inv = 1f - a;
                _buf[idx] = new Color(
                    src.r * a + dst.r * inv,
                    src.g * a + dst.g * inv,
                    src.b * a + dst.b * inv,
                    1f);
            }

            public void FillRect(int x0, int y0, int w, int h, Color c)
            {
                int x1 = Mathf.Min(Width - 1, x0 + w - 1);
                int y1 = Mathf.Min(Height - 1, y0 + h - 1);
                int sx = Mathf.Max(0, x0);
                int sy = Mathf.Max(0, y0);
                for (int y = sy; y <= y1; y++)
                    for (int x = sx; x <= x1; x++)
                        BlendPixel(x, y, c);
            }

            public void FillCircle(float cx, float cy, float r, Color c)
            {
                FillEllipse(cx, cy, r, r, c);
            }

            public void FillEllipse(float cx, float cy, float rx, float ry, Color c)
            {
                if (rx <= 0.01f || ry <= 0.01f) return;
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - rx - 1.5f));
                int x1 = Mathf.Min(Width - 1, Mathf.CeilToInt(cx + rx + 1.5f));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - ry - 1.5f));
                int y1 = Mathf.Min(Height - 1, Mathf.CeilToInt(cy + ry + 1.5f));
                float invRx = 1f / rx;
                float invRy = 1f / ry;
                float aaScale = Mathf.Min(rx, ry);

                for (int y = y0; y <= y1; y++)
                {
                    float dy = (y + 0.5f - cy) * invRy;
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = (x + 0.5f - cx) * invRx;
                        float d = Mathf.Sqrt(dx * dx + dy * dy);
                        float cov = Mathf.Clamp01((1f - d) * aaScale + 0.5f);
                        if (cov > 0.001f)
                            BlendPixel(x, y, new Color(c.r, c.g, c.b, c.a * cov));
                    }
                }
            }

            public void DrawCircleOutline(float cx, float cy, float r, float thickness, Color c)
            {
                int x0 = Mathf.Max(0, Mathf.FloorToInt(cx - r - thickness - 1f));
                int x1 = Mathf.Min(Width - 1, Mathf.CeilToInt(cx + r + thickness + 1f));
                int y0 = Mathf.Max(0, Mathf.FloorToInt(cy - r - thickness - 1f));
                int y1 = Mathf.Min(Height - 1, Mathf.CeilToInt(cy + r + thickness + 1f));
                float half = thickness * 0.5f;
                for (int y = y0; y <= y1; y++)
                {
                    for (int x = x0; x <= x1; x++)
                    {
                        float d = Mathf.Abs(Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy)) - r);
                        float cov = Mathf.Clamp01(half + 0.6f - d);
                        if (cov > 0.001f)
                            BlendPixel(x, y, new Color(c.r, c.g, c.b, c.a * cov));
                    }
                }
            }

            public void DrawLine(float x0, float y0, float x1, float y1, float thickness, Color c)
            {
                float half = Mathf.Max(0.45f, thickness * 0.5f);
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1) - half - 1.5f));
                int maxX = Mathf.Min(Width - 1, Mathf.CeilToInt(Mathf.Max(x0, x1) + half + 1.5f));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1) - half - 1.5f));
                int maxY = Mathf.Min(Height - 1, Mathf.CeilToInt(Mathf.Max(y0, y1) + half + 1.5f));

                Vector2 a = new Vector2(x0, y0);
                Vector2 ab = new Vector2(x1 - x0, y1 - y0);
                float lenSq = ab.sqrMagnitude;

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                        float t = lenSq > 1e-5f ? Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSq) : 0f;
                        Vector2 closest = a + ab * t;
                        float d = Vector2.Distance(p, closest);
                        float cov = Mathf.Clamp01(half + 0.55f - d);
                        if (cov > 0.001f)
                            BlendPixel(x, y, new Color(c.r, c.g, c.b, c.a * cov));
                    }
                }
            }

            public void FillTri(Vector2 a, Vector2 b, Vector2 d, Color c)
            {
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.x, Mathf.Min(b.x, d.x)) - 1f));
                int maxX = Mathf.Min(Width - 1, Mathf.CeilToInt(Mathf.Max(a.x, Mathf.Max(b.x, d.x)) + 1f));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(a.y, Mathf.Min(b.y, d.y)) - 1f));
                int maxY = Mathf.Min(Height - 1, Mathf.CeilToInt(Mathf.Max(a.y, Mathf.Max(b.y, d.y)) + 1f));

                float area = Edge(a, b, d);
                if (Mathf.Abs(area) < 1e-4f) return;
                float sign = area > 0f ? 1f : -1f;
                float e0Len = Mathf.Max(1e-3f, Vector2.Distance(b, d));
                float e1Len = Mathf.Max(1e-3f, Vector2.Distance(d, a));
                float e2Len = Mathf.Max(1e-3f, Vector2.Distance(a, b));

                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        Vector2 p = new Vector2(x + 0.5f, y + 0.5f);
                        float d0 = Edge(b, d, p) * sign / e0Len;
                        float d1 = Edge(d, a, p) * sign / e1Len;
                        float d2 = Edge(a, b, p) * sign / e2Len;
                        float sd = Mathf.Min(d0, Mathf.Min(d1, d2));
                        float cov = Mathf.Clamp01(sd + 0.55f);
                        if (cov > 0.001f)
                            BlendPixel(x, y, new Color(c.r, c.g, c.b, c.a * cov));
                    }
                }
            }

            public void FillQuad(Vector2 a, Vector2 b, Vector2 cPt, Vector2 d, Color col)
            {
                FillTri(a, b, cPt, col);
                FillTri(a, cPt, d, col);
            }

            static float Edge(Vector2 a, Vector2 b, Vector2 p)
            {
                return (p.x - a.x) * (b.y - a.y) - (p.y - a.y) * (b.x - a.x);
            }

            public Texture2D ToTexture(string texName)
            {
                var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
                {
                    name = texName,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave
                };

                var outPixels = new Color32[Width * Height];
                for (int y = 0; y < Height; y++)
                {
                    int dstRow = (Height - 1 - y) * Width;
                    int srcRow = y * Width;
                    for (int x = 0; x < Width; x++)
                        outPixels[dstRow + x] = (Color32)_buf[srcRow + x];
                }

                tex.SetPixels32(outPixels);
                tex.Apply(false, false);
                return tex;
            }
        }
    }
}
