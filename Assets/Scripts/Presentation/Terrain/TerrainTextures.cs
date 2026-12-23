using System;
using UnityEngine;

namespace GlobalFire.Presentation
{
    /// <summary>
    /// 确定性程序化 PBR 地形贴图集（256×256 无缝平铺反照率 + 切线空间法线贴图）。
    /// 全部采用整数哈希与周期性 fBm 噪声生成，严格零外部资产依赖、零非确定性状态。
    /// </summary>
    public sealed class TerrainTextures : IDisposable
    {
        const int Size = 256;

        public readonly Texture2D GrassDirtAlbedo;
        public readonly Texture2D GrassDirtNormal;
        public readonly Texture2D RoadAsphaltAlbedo;
        public readonly Texture2D RoadAsphaltNormal;
        public readonly Texture2D ConcretePadAlbedo;
        public readonly Texture2D ConcretePadNormal;
        public readonly Texture2D RockMountainAlbedo;
        public readonly Texture2D RockMountainNormal;
        public readonly Texture2D RuinWallAlbedo;
        public readonly Texture2D RuinWallNormal;
        public readonly Texture2D PuddleRippleNormal;

        bool _disposed;

        public TerrainTextures()
        {
            BuildGrassDirt(out GrassDirtAlbedo, out GrassDirtNormal);
            BuildRoadAsphalt(out RoadAsphaltAlbedo, out RoadAsphaltNormal);
            BuildConcretePad(out ConcretePadAlbedo, out ConcretePadNormal);
            BuildRockMountain(out RockMountainAlbedo, out RockMountainNormal);
            BuildRuinWall(out RuinWallAlbedo, out RuinWallNormal);
            PuddleRippleNormal = BuildPuddleRippleNormal();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            DestroyTex(GrassDirtAlbedo);
            DestroyTex(GrassDirtNormal);
            DestroyTex(RoadAsphaltAlbedo);
            DestroyTex(RoadAsphaltNormal);
            DestroyTex(ConcretePadAlbedo);
            DestroyTex(ConcretePadNormal);
            DestroyTex(RockMountainAlbedo);
            DestroyTex(RockMountainNormal);
            DestroyTex(RuinWallAlbedo);
            DestroyTex(RuinWallNormal);
            DestroyTex(PuddleRippleNormal);
        }

        static void DestroyTex(Texture2D tex)
        {
            if (tex) UnityEngine.Object.Destroy(tex);
        }

        // ------------------------------------------------------------ 确定性整数哈希与无缝周期噪声

        static float Hash2D(int x, int y, uint seed)
        {
            uint h = (uint)(x * 374761393) ^ (uint)(y * 668265263) ^ (seed * 1442695041u);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) * (1f / 16777216f);
        }

        static int Wrap(int v, int period)
        {
            int m = v % period;
            return m < 0 ? m + period : m;
        }

        static float PeriodicNoise(float u, float v, int period, uint seed)
        {
            float fx = u * period;
            float fy = v * period;
            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            float sx = tx * tx * (3f - 2f * tx);
            float sy = ty * ty * (3f - 2f * ty);

            int ix0 = Wrap(x0, period);
            int iy0 = Wrap(y0, period);
            int ix1 = Wrap(x0 + 1, period);
            int iy1 = Wrap(y0 + 1, period);

            float c00 = Hash2D(ix0, iy0, seed);
            float c10 = Hash2D(ix1, iy0, seed);
            float c01 = Hash2D(ix0, iy1, seed);
            float c11 = Hash2D(ix1, iy1, seed);

            float a = c00 + (c10 - c00) * sx;
            float b = c01 + (c11 - c01) * sx;
            return a + (b - a) * sy;
        }

        static float PeriodicFbm(float u, float v, int basePeriod, int octaves, uint seed)
        {
            float sum = 0f;
            float amp = 0.5f;
            float norm = 0f;
            int p = basePeriod;
            for (int i = 0; i < octaves; i++)
            {
                sum += PeriodicNoise(u, v, p, seed + (uint)(i * 31 + 7)) * amp;
                norm += amp;
                amp *= 0.5f;
                p <<= 1;
            }
            return sum / norm;
        }

        static float PeriodicRidged(float u, float v, int basePeriod, int octaves, uint seed)
        {
            float sum = 0f;
            float amp = 0.55f;
            float norm = 0f;
            int p = basePeriod;
            for (int i = 0; i < octaves; i++)
            {
                float n = PeriodicNoise(u, v, p, seed + (uint)(i * 47 + 13));
                float r = 1f - Mathf.Abs(n * 2f - 1f);
                sum += (r * r) * amp;
                norm += amp;
                amp *= 0.48f;
                p <<= 1;
            }
            return sum / norm;
        }

        static Texture2D CreateTex(string name, Color[] pixels, bool linear)
        {
            var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, true, linear)
            {
                name = name,
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Trilinear,
                anisoLevel = 4,
            };
            tex.SetPixels(pixels);
            tex.Apply(true, true);
            return tex;
        }

        static Texture2D BuildNormalFromHeight(string name, float[] height, float strength)
        {
            var pixels = new Color[Size * Size];
            int mask = Size - 1;
            for (int y = 0; y < Size; y++)
            {
                int yD = (y - 1) & mask;
                int yU = (y + 1) & mask;
                int row = y * Size;
                int rowD = yD * Size;
                int rowU = yU * Size;
                for (int x = 0; x < Size; x++)
                {
                    int xL = (x - 1) & mask;
                    int xR = (x + 1) & mask;

                    // 3×3 Sobel 梯度，兼顾抗锯齿与细节立体感
                    float tl = height[rowU + xL];
                    float tc = height[rowU + x];
                    float tr = height[rowU + xR];
                    float ml = height[row + xL];
                    float mr = height[row + xR];
                    float bl = height[rowD + xL];
                    float bc = height[rowD + x];
                    float br = height[rowD + xR];

                    float dx = ((tr + 2f * mr + br) - (tl + 2f * ml + bl)) * 0.25f * strength;
                    float dy = ((tl + 2f * tc + tr) - (bl + 2f * bc + br)) * 0.25f * strength;

                    var n = new Vector3(-dx, -dy, 1f).normalized;
                    pixels[row + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
                }
            }
            return CreateTex(name, pixels, linear: true);
        }

        // ------------------------------------------------------------ 1. 战场草地与斑驳泥土

        static void BuildGrassDirt(out Texture2D albedo, out Texture2D normal)
        {
            var cols = new Color[Size * Size];
            var h = new float[Size * Size];
            float inv = 1f / Size;

            var lushTurf = new Color(0.74f, 0.78f, 0.48f, 1f);
            var mossDark = new Color(0.58f, 0.64f, 0.40f, 1f);
            var drySoil = new Color(0.90f, 0.80f, 0.58f, 1f);
            var dampEarth = new Color(0.66f, 0.58f, 0.42f, 1f);
            var coastalSand = new Color(0.93f, 0.85f, 0.64f, 1f);

            for (int y = 0; y < Size; y++)
            {
                float v = y * inv;
                int row = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = x * inv;

                    float warpX = (PeriodicFbm(u, v, 4, 2, 101u) - 0.5f) * 0.08f;
                    float warpY = (PeriodicFbm(u, v, 4, 2, 211u) - 0.5f) * 0.08f;
                    float macro = PeriodicFbm(u + warpX, v + warpY, 4, 4, 17u);
                    float clump = PeriodicFbm(u, v, 16, 3, 53u);
                    float microBlade = PeriodicNoise(u, v, 64, 89u) * 0.6f + PeriodicNoise(u, v, 128, 137u) * 0.4f;
                    float ridge = PeriodicRidged(u, v, 8, 2, 313u);

                    // 在草皮、苔藓与干燥泥土斑块间有机过渡
                    float dirtMask = Mathf.SmoothStep(0.74f, 0.92f, macro + (clump - 0.5f) * 0.08f) * 0.22f;
                    float mossMask = Mathf.SmoothStep(0.32f, 0.56f, 1f - macro);
                    float sandMask = Mathf.SmoothStep(0.62f, 0.88f, PeriodicFbm(u, v, 3, 3, 271u)) * 0.46f;

                    Color turfCol = Color.Lerp(lushTurf, mossDark, mossMask * 0.45f);
                    Color soilCol = Color.Lerp(dampEarth, drySoil, Mathf.SmoothStep(0.35f, 0.78f, clump));
                    Color c = Color.Lerp(turfCol, soilCol, dirtMask);
                    c = Color.Lerp(c, coastalSand, sandMask);

                    // 微观草叶颗粒与地表起伏阴影
                    float grain = (microBlade - 0.5f) * 0.16f + (clump - 0.5f) * 0.12f;
                    float shade = 0.88f + 0.16f * macro + 0.08f * (ridge - 0.5f);
                    c.r = Mathf.Clamp01(c.r * shade + grain * 0.9f);
                    c.g = Mathf.Clamp01(c.g * shade + grain);
                    c.b = Mathf.Clamp01(c.b * shade + grain * 0.75f);
                    c.a = 1f;

                    cols[row + x] = c;
                    h[row + x] = macro * 0.45f + clump * 0.30f + microBlade * 0.25f - dirtMask * 0.14f;
                }
            }

            albedo = CreateTex("Terrain/GrassDirtAlbedo", cols, linear: false);
            normal = BuildNormalFromHeight("Terrain/GrassDirtNormal", h, 2.6f);
        }

        // ------------------------------------------------------------ 2. 战损军用沥青/压实砂石道路

        static void BuildRoadAsphalt(out Texture2D albedo, out Texture2D normal)
        {
            var cols = new Color[Size * Size];
            var h = new float[Size * Size];
            float inv = 1f / Size;

            var crownTone = new Color(0.82f, 0.79f, 0.73f, 1f);
            var tireRutTone = new Color(0.64f, 0.62f, 0.57f, 1f);
            var shoulderDust = new Color(0.54f, 0.50f, 0.42f, 1f);
            var crackDark = new Color(0.34f, 0.33f, 0.31f, 1f);

            for (int y = 0; y < Size; y++)
            {
                float v = y * inv;
                int row = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = x * inv;

                    float edgeWobble = (PeriodicFbm(0.25f, v, 8, 3, 409u) - 0.5f) * 0.06f;
                    float edgeDist = Mathf.Min(u, 1f - u) + edgeWobble;
                    float shoulderMask = 1f - Mathf.SmoothStep(0.06f, 0.18f, edgeDist);

                    // 装甲履带与重卡双车辙（沿道路纵向 v 延伸，位于 u ≈ 0.31 和 0.69）
                    float trackWobble = (PeriodicNoise(0.5f, v, 4, 433u) - 0.5f) * 0.015f;
                    float dLeft = Mathf.Abs(u - (0.31f + trackWobble));
                    float dRight = Mathf.Abs(u - (0.69f - trackWobble));
                    float trackMask = Mathf.Max(
                        1f - Mathf.SmoothStep(0.045f, 0.115f, dLeft),
                        1f - Mathf.SmoothStep(0.045f, 0.115f, dRight));

                    // 细微履带压痕纹路
                    float treadRib = 0.5f + 0.5f * Mathf.Sin(v * Mathf.PI * 64f);
                    float grit = PeriodicFbm(u, v, 32, 3, 461u);
                    float macroWear = PeriodicFbm(u, v, 8, 3, 491u);
                    float microPebble = PeriodicNoise(u, v, 128, 521u);

                    // 风化混凝土/沥青龟裂纹
                    float crackField = PeriodicRidged(u, v, 8, 3, 557u);
                    float crackMask = Mathf.SmoothStep(0.84f, 0.95f, crackField) * (1f - shoulderMask * 0.7f);

                    // 极淡的磨损战术中线虚线（保留军用公路辨识度，不抢眼）
                    float centerLineU = 1f - Mathf.SmoothStep(0.012f, 0.022f, Mathf.Abs(u - 0.5f));
                    float dashV = Mathf.Repeat(v * 4f, 1f);
                    float centerDash = centerLineU * (dashV < 0.45f ? 1f : 0f) * Mathf.Clamp01(0.28f + 0.35f * (1f - macroWear));

                    Color c = Color.Lerp(crownTone, tireRutTone, trackMask * 0.72f);
                    c = Color.Lerp(c, shoulderDust, shoulderMask * 0.85f);
                    c = Color.Lerp(c, crackDark, crackMask * 0.75f);
                    c = Color.Lerp(c, new Color(0.92f, 0.88f, 0.76f, 1f), centerDash * 0.32f);

                    float speckle = (grit - 0.5f) * 0.14f + (microPebble - 0.5f) * 0.10f + (macroWear - 0.5f) * 0.12f;
                    c.r = Mathf.Clamp01(c.r + speckle);
                    c.g = Mathf.Clamp01(c.g + speckle * 0.96f);
                    c.b = Mathf.Clamp01(c.b + speckle * 0.90f);
                    c.a = 1f;

                    cols[row + x] = c;
                    h[row + x] = 0.55f
                        + (grit - 0.5f) * 0.24f
                        + (microPebble - 0.5f) * 0.14f
                        - trackMask * (0.16f + treadRib * 0.03f)
                        + shoulderMask * 0.10f
                        - crackMask * 0.35f;
                }
            }

            albedo = CreateTex("Terrain/RoadAsphaltAlbedo", cols, linear: false);
            normal = BuildNormalFromHeight("Terrain/RoadAsphaltNormal", h, 3.0f);
        }

        // ------------------------------------------------------------ 3. 基地加固混凝土场坪

        static void BuildConcretePad(out Texture2D albedo, out Texture2D normal)
        {
            var cols = new Color[Size * Size];
            var h = new float[Size * Size];
            float inv = 1f / Size;

            var slabBase = new Color(0.90f, 0.88f, 0.82f, 1f);
            var jointDark = new Color(0.36f, 0.38f, 0.40f, 1f);
            var oilStain = new Color(0.34f, 0.34f, 0.32f, 1f);
            var hazardYellow = new Color(0.95f, 0.76f, 0.24f, 1f);
            var hazardBlack = new Color(0.22f, 0.24f, 0.26f, 1f);

            const int slabs = 4;

            for (int y = 0; y < Size; y++)
            {
                float v = y * inv;
                int row = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = x * inv;

                    float su = u * slabs;
                    float sv = v * slabs;
                    int cellX = Mathf.Min(slabs - 1, Mathf.FloorToInt(su));
                    int cellY = Mathf.Min(slabs - 1, Mathf.FloorToInt(sv));
                    float lu = su - cellX;
                    float lv = sv - cellY;

                    // 每块混凝土板微小色差
                    float slabTint = (Hash2D(cellX, cellY, 613u) - 0.5f) * 0.10f;
                    float grain = PeriodicFbm(u, v, 32, 3, 641u);
                    float fine = PeriodicNoise(u, v, 128, 673u);

                    // 板块伸缩缝
                    float edgeSlab = Mathf.Min(Mathf.Min(lu, 1f - lu), Mathf.Min(lv, 1f - lv));
                    float jointMask = 1f - Mathf.SmoothStep(0.014f, 0.036f, edgeSlab);

                    // 板块四角铆钉/地脚螺栓
                    float cx = Mathf.Min(lu, 1f - lu) - 0.085f;
                    float cy = Mathf.Min(lv, 1f - lv) - 0.085f;
                    float boltDist = Mathf.Sqrt(cx * cx + cy * cy);
                    float boltMask = 1f - Mathf.SmoothStep(0.018f, 0.034f, boltDist);

                    // 机油污渍与装甲压痕
                    float oilNoise = PeriodicFbm(u, v, 4, 3, 701u);
                    float centerWeight = 1f - Mathf.SmoothStep(0.22f, 0.46f, Mathf.Max(Mathf.Abs(u - 0.5f), Mathf.Abs(v - 0.5f)));
                    float oilMask = Mathf.SmoothStep(0.58f, 0.78f, oilNoise) * centerWeight * 0.65f;

                    // 外圈黄黑斜纹警示边带
                    float padBorder = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                    float hazardBand = (padBorder > 0.012f && padBorder < 0.056f) ? 1f : 0f;
                    float stripePhase = Mathf.Repeat((u + v) * 24f, 1f);
                    Color hazardCol = stripePhase < 0.5f ? hazardYellow : hazardBlack;

                    Color c = new Color(
                        Mathf.Clamp01(slabBase.r + slabTint + (grain - 0.5f) * 0.12f + (fine - 0.5f) * 0.06f),
                        Mathf.Clamp01(slabBase.g + slabTint + (grain - 0.5f) * 0.12f + (fine - 0.5f) * 0.06f),
                        Mathf.Clamp01(slabBase.b + slabTint + (grain - 0.5f) * 0.12f + (fine - 0.5f) * 0.06f),
                        1f);

                    c = Color.Lerp(c, oilStain, oilMask);
                    c = Color.Lerp(c, jointDark, jointMask * 0.85f);
                    c = Color.Lerp(c, new Color(0.46f, 0.48f, 0.50f, 1f), boltMask * 0.6f);
                    c = Color.Lerp(c, hazardCol, hazardBand * 0.38f);

                    cols[row + x] = c;
                    h[row + x] = 0.62f
                        + (grain - 0.5f) * 0.12f
                        + (fine - 0.5f) * 0.06f
                        - jointMask * 0.42f
                        + boltMask * 0.18f;
                }
            }

            albedo = CreateTex("Terrain/ConcretePadAlbedo", cols, linear: false);
            normal = BuildNormalFromHeight("Terrain/ConcretePadNormal", h, 3.2f);
        }

        // ------------------------------------------------------------ 4. 崎岖层状悬崖山岩

        static void BuildRockMountain(out Texture2D albedo, out Texture2D normal)
        {
            var cols = new Color[Size * Size];
            var h = new float[Size * Size];
            float inv = 1f / Size;

            var cliffDark = new Color(0.46f, 0.49f, 0.52f, 1f);
            var graniteMid = new Color(0.76f, 0.78f, 0.75f, 1f);
            var ledgeLight = new Color(0.94f, 0.92f, 0.86f, 1f);
            var lichenDust = new Color(0.62f, 0.72f, 0.54f, 1f);

            for (int y = 0; y < Size; y++)
            {
                float v = y * inv;
                int row = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = x * inv;

                    float warp = PeriodicFbm(u, v, 4, 3, 751u);
                    // 地质层理与扭曲岩层
                    float strataCoord = v * 6f + warp * 1.45f + u * 1.0f;
                    float strata = 0.5f + 0.5f * Mathf.Sin(strataCoord * Mathf.PI * 2f);
                    float ridged = PeriodicRidged(u + warp * 0.1f, v, 8, 4, 787u);
                    float detail = PeriodicFbm(u, v, 32, 3, 821u);
                    float crevice = Mathf.SmoothStep(0.68f, 0.92f, 1f - ridged);

                    Color c = Color.Lerp(cliffDark, graniteMid, Mathf.Clamp01(ridged * 0.85f + strata * 0.25f));
                    float highlight = Mathf.SmoothStep(0.62f, 0.92f, ridged * 0.65f + strata * 0.35f);
                    c = Color.Lerp(c, ledgeLight, highlight * 0.55f);

                    // 岩缝暗部与风化苔藓点缀
                    c = Color.Lerp(c, new Color(0.24f, 0.26f, 0.28f, 1f), crevice * 0.78f);
                    float lichen = Mathf.SmoothStep(0.60f, 0.80f, PeriodicFbm(u, v, 8, 2, 853u)) * highlight;
                    c = Color.Lerp(c, lichenDust, lichen * 0.32f);

                    float grit = (detail - 0.5f) * 0.14f;
                    c.r = Mathf.Clamp01(c.r + grit);
                    c.g = Mathf.Clamp01(c.g + grit);
                    c.b = Mathf.Clamp01(c.b + grit);
                    c.a = 1f;

                    cols[row + x] = c;
                    h[row + x] = ridged * 0.55f + strata * 0.22f + detail * 0.23f - crevice * 0.32f;
                }
            }

            albedo = CreateTex("Terrain/RockMountainAlbedo", cols, linear: false);
            normal = BuildNormalFromHeight("Terrain/RockMountainNormal", h, 4.4f);
        }

        // ------------------------------------------------------------ 5. 战损工业废墟墙体/残垣

        static void BuildRuinWall(out Texture2D albedo, out Texture2D normal)
        {
            var cols = new Color[Size * Size];
            var h = new float[Size * Size];
            float inv = 1f / Size;

            var wallBase = new Color(0.84f, 0.81f, 0.76f, 1f);
            var brickWarm = new Color(0.76f, 0.66f, 0.58f, 1f);
            var mortarDark = new Color(0.42f, 0.41f, 0.39f, 1f);
            var grimeSoot = new Color(0.28f, 0.28f, 0.27f, 1f);
            var windowVoid = new Color(0.14f, 0.16f, 0.19f, 1f);

            const int brickRows = 16;
            const int brickCols = 8;

            for (int y = 0; y < Size; y++)
            {
                float v = y * inv;
                int row = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = x * inv;

                    // 交错砖石/预制混凝土砌块
                    int by = Mathf.FloorToInt(v * brickRows);
                    float stagger = (by & 1) == 0 ? 0f : 0.5f;
                    float bxF = u * brickCols + stagger;
                    int bx = Mathf.FloorToInt(bxF);
                    float lu = bxF - bx;
                    float lv = v * brickRows - by;

                    float mortarH = 1f - Mathf.SmoothStep(0.04f, 0.10f, Mathf.Min(lv, 1f - lv));
                    float mortarV = 1f - Mathf.SmoothStep(0.025f, 0.065f, Mathf.Min(lu, 1f - lu));
                    float mortar = Mathf.Max(mortarH, mortarV);

                    float brickTone = Hash2D(Wrap(bx, brickCols), Wrap(by, brickRows), 911u);
                    float plasterNoise = PeriodicFbm(u, v, 8, 3, 941u);
                    float rubbleGrit = PeriodicFbm(u, v, 32, 3, 977u);
                    float streak = PeriodicFbm(u, v * 0.25f, 16, 2, 1009u);

                    // 工业厂房暗色破损窗洞阵列（4×2 网格，带窗框与熏黑边缘）
                    float wu = Mathf.Repeat(u * 4f, 1f);
                    float wv = Mathf.Repeat(v * 2f, 1f);
                    bool inWindow = wu > 0.26f && wu < 0.74f && wv > 0.30f && wv < 0.72f;
                    float winDist = Mathf.Max(Mathf.Abs(wu - 0.5f) - 0.24f, Mathf.Abs(wv - 0.51f) - 0.21f);
                    float winFrame = (!inWindow && winDist < 0.045f) ? 1f : 0f;

                    Color masonry = Color.Lerp(brickWarm, wallBase, Mathf.SmoothStep(0.28f, 0.68f, plasterNoise));
                    masonry = Color.Lerp(masonry, wallBase * (0.86f + brickTone * 0.22f), 0.45f);
                    masonry = Color.Lerp(masonry, mortarDark, mortar * 0.65f);

                    // 炮火熏黑与雨水污渍
                    float grimeMask = Mathf.SmoothStep(0.55f, 0.85f, streak) * 0.45f + (1f - v) * 0.16f;
                    Color c = Color.Lerp(masonry, grimeSoot, Mathf.Clamp01(grimeMask));

                    if (inWindow)
                    {
                        float inner = 0.75f + 0.25f * rubbleGrit;
                        c = new Color(windowVoid.r * inner, windowVoid.g * inner, windowVoid.b * inner, 1f);
                    }
                    else if (winFrame > 0f)
                    {
                        c = Color.Lerp(c, grimeSoot, 0.55f);
                    }

                    float micro = (rubbleGrit - 0.5f) * 0.14f;
                    c.r = Mathf.Clamp01(c.r + micro);
                    c.g = Mathf.Clamp01(c.g + micro);
                    c.b = Mathf.Clamp01(c.b + micro);
                    c.a = 1f;

                    cols[row + x] = c;
                    float heightVal = 0.65f + (rubbleGrit - 0.5f) * 0.22f - mortar * 0.26f;
                    if (inWindow) heightVal = 0.12f;
                    else if (winFrame > 0f) heightVal += 0.14f;
                    h[row + x] = heightVal;
                }
            }

            albedo = CreateTex("Terrain/RuinWallAlbedo", cols, linear: false);
            normal = BuildNormalFromHeight("Terrain/RuinWallNormal", h, 3.6f);
        }

        // ------------------------------------------------------------ 6. 雨滴涟漪水洼法线贴图

        static Texture2D BuildPuddleRippleNormal()
        {
            var h = new float[Size * Size];
            float inv = 1f / Size;

            // 10 处确定性雨滴落点（环形平铺距离保证无缝）
            const int dropCount = 10;
            var cx = new float[dropCount];
            var cy = new float[dropCount];
            var freq = new float[dropCount];
            var phase = new float[dropCount];
            for (int i = 0; i < dropCount; i++)
            {
                cx[i] = Hash2D(i, 1, 1103u);
                cy[i] = Hash2D(i, 2, 1151u);
                freq[i] = 44f + Hash2D(i, 3, 1201u) * 28f;
                phase[i] = Hash2D(i, 4, 1249u) * Mathf.PI * 2f;
            }

            for (int y = 0; y < Size; y++)
            {
                float v = y * inv;
                int row = y * Size;
                for (int x = 0; x < Size; x++)
                {
                    float u = x * inv;
                    float wave = (PeriodicFbm(u, v, 8, 2, 1291u) - 0.5f) * 0.18f;
                    for (int i = 0; i < dropCount; i++)
                    {
                        float dx = u - cx[i];
                        dx -= Mathf.Round(dx);
                        float dy = v - cy[i];
                        dy -= Mathf.Round(dy);
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist < 0.24f)
                        {
                            float env = Mathf.Exp(-dist * 15f) * (1f - dist / 0.24f);
                            wave += Mathf.Sin(dist * freq[i] + phase[i]) * env * 0.42f;
                        }
                    }
                    h[row + x] = 0.5f + wave;
                }
            }

            return BuildNormalFromHeight("Terrain/PuddleRippleNormal", h, 2.1f);
        }
    }
}
