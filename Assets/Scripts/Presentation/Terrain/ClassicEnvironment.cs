using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using GlobalFire.Core;

namespace GlobalFire.Presentation
{
    /// <summary>环境道具类别（经典模式地图装饰；纯表现，不参与寻路 / 碰撞 / 模拟）。</summary>
    public enum EnvPropKind { Tree, Rock, CliffRock, Debris, DeadWood }

    /// <summary>一个装饰摆放点（纯数据，便于 EditMode 测试确定性与避让规则）。</summary>
    public struct EnvPlacement
    {
        public EnvPropKind Kind;
        public int Variant;
        public Vector3 Position;
        public float Yaw;
        public float Scale;
    }

    /// <summary>
    /// classic_ra2 地图环境（Poly Haven CC0 资源）：
    /// - 地表：6 层材质高度混合（GlobalFire/Env/TerrainSplat），控制图由 MapDef 在 CPU 上确定性生成；
    /// - 水面：控制图水深决定不规则岸线、浅滩渐变、岸边白沫、HDRI 天空反射（GlobalFire/Env/Water）；
    /// - 悬崖：减面 3D 岩体堆叠覆盖不可通行矩形；地图装饰：斜视角预渲染树木精灵 + 3D 散石 / 枯木 / 杂物；
    /// - 矿区：红褐矿渍地表 + 程序化金矿块 / 宝石晶簇。
    /// 只读 MapDef（数据），不触碰模拟世界 / 模拟随机；所有“随机”为整数哈希，同图同结果。
    /// </summary>
    public sealed class ClassicEnvironment : IDisposable
    {
        public const int ControlRes = 512;
        public const float GroundExtent = 1600f;
        public const string ResourceRoot = "Env/";

        // ---------------------------------------------------------------- 确定性噪声（整数哈希值噪声）

        static uint Hash(int x, int y, uint seed)
        {
            unchecked
            {
                uint h = (uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u ^ seed * 0xcb1ab31fu;
                h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15;
                return h;
            }
        }

        public static float Hash01(int x, int y, uint seed) => (Hash(x, y, seed) & 0xffffff) / 16777216f;

        static float ValueNoise(float x, float y, uint seed)
        {
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            float fx = x - ix, fy = y - iy;
            fx = fx * fx * (3f - 2f * fx); fy = fy * fy * (3f - 2f * fy);
            float a = Hash01(ix, iy, seed), b = Hash01(ix + 1, iy, seed);
            float c = Hash01(ix, iy + 1, seed), d = Hash01(ix + 1, iy + 1, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, fx), Mathf.Lerp(c, d, fx), fy);
        }

        public static float Fbm(float x, float y, uint seed, int octaves = 3)
        {
            float sum = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                sum += ValueNoise(x, y, seed + (uint)o * 101u) * amp;
                norm += amp; amp *= 0.5f; x *= 2.03f; y *= 2.03f;
            }
            return sum / norm;
        }

        static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / (b - a));
            return t * t * (3f - 2f * t);
        }

        /// <summary>圆角矩形有向距离（内部为负）。</summary>
        public static float RectSdf(Vector2 p, Vector2 c, Vector2 half, float r)
        {
            var q = new Vector2(Mathf.Abs(p.x - c.x), Mathf.Abs(p.y - c.y)) - half + new Vector2(r, r);
            var outside = new Vector2(Mathf.Max(q.x, 0f), Mathf.Max(q.y, 0f)).magnitude;
            return outside + Mathf.Min(Mathf.Max(q.x, q.y), 0f) - r;
        }

        static float SegmentDistance(Vector2 p, Vector2 a, Vector2 b)
        {
            var ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            return (p - (a + ab * t)).magnitude;
        }

        // ---------------------------------------------------------------- 地图特征（纯函数）

        /// <summary>小路：每个出生点 → 最近的主矿区（非宝石），以及 → 地图中心（避开悬崖时由噪声与宽度自然断续）。</summary>
        public static void BuildPaths(MapDef map, List<(Vector2 a, Vector2 b)> paths)
        {
            paths.Clear();
            if (map?.spawns == null) return;
            foreach (var s in map.spawns)
            {
                if (s == null) continue;
                var sp = new Vector2(s.x, s.y);
                Vector2? best = null;
                float bestD = float.MaxValue;
                if (map.orePatches != null)
                    foreach (var o in map.orePatches)
                    {
                        if (o == null || o.gem) continue;
                        float d = (new Vector2(o.x, o.y) - sp).sqrMagnitude;
                        if (d < bestD) { bestD = d; best = new Vector2(o.x, o.y); }
                    }
                if (best.HasValue) paths.Add((sp, best.Value));
                paths.Add((sp, sp * 0.42f));
            }
        }

        static float NearestRect(MapDef map, string type, Vector2 p, float cornerFrac)
        {
            float best = float.MaxValue;
            if (map?.terrain == null) return best;
            foreach (var r in map.terrain)
            {
                if (r == null || r.type != type) continue;
                var half = new Vector2(r.w * 0.5f, r.h * 0.5f);
                float d = RectSdf(p, new Vector2(r.x, r.y), half, Mathf.Min(half.x, half.y) * cornerFrac);
                if (d < best) best = d;
            }
            return best;
        }

        /// <summary>
        /// 控制图（ControlRes²，覆盖 ±MapBuilder.Half）：c0 = 泥地 / 沙滩 / 碎石 / 矿渍，c1 = 水深 / 接触暗部 / 宏观变化 / 湿润。
        /// 纯函数、确定性；水深 > 0 的区域与 maps.json 水域基本重合（岸线有 ±10 世界单位的噪声起伏）。
        /// </summary>
        public static void ComputeControl(MapDef map, int res, Color32[] c0, Color32[] c1)
        {
            float half = MapBuilder.Half;
            float step = half * 2f / res;
            var paths = new List<(Vector2 a, Vector2 b)>();
            BuildPaths(map, paths);
            var terrain = map?.terrain ?? Array.Empty<MapTerrainRegion>();
            var ores = map?.orePatches ?? Array.Empty<MapOrePatchDef>();
            float spacing = map != null ? map.oreSpacing : 8f;
            for (int j = 0; j < res; j++)
            {
                float z = -half + (j + 0.5f) * step;
                for (int i = 0; i < res; i++)
                {
                    float x = -half + (i + 0.5f) * step;
                    var p = new Vector2(x, z);
                    float warp = Fbm(x * 0.021f, z * 0.021f, 11u) - 0.5f;          // ~50 单位起伏
                    float fine = Fbm(x * 0.07f, z * 0.07f, 23u, 2) - 0.5f;          // ~14 单位碎边
                    float macro = Fbm(x * 0.0042f, z * 0.0042f, 37u, 4);
                    float dirt = 0f, sand = 0f, rock = 0f, ore = 0f, depth = 0f, ao = 0f, wet = 0f;
                    foreach (var r in terrain)
                    {
                        if (r == null) continue;
                        var hs = new Vector2(r.w * 0.5f, r.h * 0.5f);
                        float corner = Mathf.Min(hs.x, hs.y);
                        switch (r.type)
                        {
                            case "water":
                            {
                                float d = RectSdf(p, new Vector2(r.x, r.y), hs, corner * 0.45f) + warp * 42f + fine * 14f;
                                depth = Mathf.Max(depth, Mathf.Clamp01(-d / 70f));
                                sand = Mathf.Max(sand, 1f - SmoothStep(8f, 46f + warp * 20f, d));
                                wet = Mathf.Max(wet, 1f - SmoothStep(-4f, 14f, d));
                                break;
                            }
                            case "cliff":
                            {
                                float d = RectSdf(p, new Vector2(r.x, r.y), hs, corner * 0.35f) + warp * 18f;
                                rock = Mathf.Max(rock, 1f - SmoothStep(2f, 52f, d + fine * 14f));
                                ao = Mathf.Max(ao, 1f - SmoothStep(-8f, 30f, d));
                                break;
                            }
                            default:
                            {
                                float d = RectSdf(p, new Vector2(r.x, r.y), hs, corner * 0.8f) + warp * 26f + fine * 10f;
                                dirt = Mathf.Max(dirt, 1f - SmoothStep(-12f, 16f, d));
                                break;
                            }
                        }
                    }
                    foreach (var o in ores)
                    {
                        if (o == null) continue;
                        float ext = (o.radius + 0.5f) * spacing * 1.25f;
                        float d = (p - new Vector2(o.x, o.y)).magnitude - ext + warp * 12f + fine * 8f;
                        ore = Mathf.Max(ore, (1f - SmoothStep(-6f, 14f, d)) * (o.gem ? 0.7f : 1f));
                        dirt = Mathf.Max(dirt, 1f - SmoothStep(4f, 44f, d));
                    }
                    foreach (var (a, b) in paths)
                    {
                        float d = SegmentDistance(p, a, b) - 9f + warp * 10f + fine * 6f;
                        dirt = Mathf.Max(dirt, 0.78f * (1f - SmoothStep(-3f, 9f, d)));
                    }
                    // 草地里零星裸土斑
                    float bare = Fbm(x * 0.011f + 7.1f, z * 0.011f - 3.3f, 53u, 3);
                    dirt = Mathf.Max(dirt, SmoothStep(0.68f, 0.80f, bare) * 0.85f);
                    // 水下不画碎石 / 泥地（沙底）
                    dirt *= 1f - sand * 0.85f;
                    float sum = dirt + sand + rock + ore;
                    if (sum > 1f) { dirt /= sum; sand /= sum; rock /= sum; ore /= sum; }
                    int k = j * res + i;
                    c0[k] = new Color32(B(dirt), B(sand), B(rock), B(ore));
                    c1[k] = new Color32(B(depth), B(ao), B(macro), B(wet));
                }
            }
        }

        static byte B(float v) => (byte)Mathf.RoundToInt(Mathf.Clamp01(v) * 255f);

        // ---------------------------------------------------------------- 装饰摆放（纯函数）

        /// <summary>地图装饰摆放：半张图生成后按 rotate180 对称复制（与 maps.json 对称性一致）。避让出生点 / 矿区 / 水域 / 悬崖 / 小路 / 中心。</summary>
        public static void ScatterDressing(MapDef map, List<EnvPlacement> outList)
        {
            outList.Clear();
            if (map == null) return;
            float half = MapBuilder.Half;
            var paths = new List<(Vector2 a, Vector2 b)>();
            BuildPaths(map, paths);
            const float cell = 34f;
            int n = Mathf.CeilToInt(half * 2f / cell);
            var half1 = new List<EnvPlacement>();
            for (int gy = 0; gy < n; gy++)
            for (int gx = 0; gx < n; gx++)
            {
                float jx = Hash01(gx, gy, 101u) - 0.5f, jy = Hash01(gx, gy, 202u) - 0.5f;
                var p = new Vector2(-half + (gx + 0.5f + jx * 0.8f) * cell, -half + (gy + 0.5f + jy * 0.8f) * cell);
                // 只生成“下半张”（y < 0，或 y≈0 时 x < 0），另一半由旋转 180° 得到
                if (p.y > 0f || (Mathf.Abs(p.y) < 1e-3f && p.x > 0f)) continue;
                if (Mathf.Abs(p.x) > half - 18f || Mathf.Abs(p.y) > half - 18f) continue;
                if (!Clear(map, paths, p, 0f)) continue;
                float dCliff = NearestRect(map, "cliff", p, 0.35f);
                float dWater = NearestRect(map, "water", p, 0.55f);
                float edge = half - Mathf.Max(Mathf.Abs(p.x), Mathf.Abs(p.y));
                float clump = Fbm(p.x * 0.0085f, p.y * 0.0085f, 71u, 3);
                float pTree = SmoothStep(0.56f, 0.70f, clump) * 0.85f;
                if (dCliff > 10f && dCliff < 80f) pTree = Mathf.Max(pTree, 0.55f);
                if (dWater > 40f && dWater < 110f) pTree = Mathf.Max(pTree, 0.42f);
                if (edge < 150f) pTree = Mathf.Max(pTree, 0.5f);
                float roll = Hash01(gx, gy, 303u);
                float yaw = Hash01(gx, gy, 404u) * 360f;
                float scale = 0.85f + Hash01(gx, gy, 505u) * 0.35f;
                int variant = (int)(Hash(gx, gy, 606u) % 1024u);
                var pos = new Vector3(p.x, 0f, p.y);
                if (roll < pTree)
                    half1.Add(new EnvPlacement { Kind = EnvPropKind.Tree, Variant = variant, Position = pos, Yaw = yaw, Scale = scale });
                else if (roll < pTree + 0.06f || (dCliff > 6f && dCliff < 40f && roll < pTree + 0.30f))
                    half1.Add(new EnvPlacement { Kind = EnvPropKind.Rock, Variant = variant, Position = pos, Yaw = yaw, Scale = scale });
                else if (roll > 0.985f && edge > 120f)
                    half1.Add(new EnvPlacement { Kind = EnvPropKind.Debris, Variant = variant, Position = pos, Yaw = yaw, Scale = scale });
                else if (roll > 0.955f && pTree > 0.3f)
                    half1.Add(new EnvPlacement { Kind = EnvPropKind.DeadWood, Variant = variant, Position = pos, Yaw = yaw, Scale = scale });
            }
            foreach (var e in half1)
            {
                outList.Add(e);
                var m = e;
                m.Position = new Vector3(-e.Position.x, 0f, -e.Position.z);
                m.Yaw = e.Yaw + 180f;
                outList.Add(m);
            }
        }

        /// <summary>装饰避让：出生点（基地建造区）、矿区、水域、悬崖、小路、地图中心交战区。</summary>
        public static bool Clear(MapDef map, List<(Vector2 a, Vector2 b)> paths, Vector2 p, float pad)
        {
            if (map.spawns != null)
                foreach (var s in map.spawns)
                    if (s != null && (p - new Vector2(s.x, s.y)).magnitude < 300f + pad) return false;
            if (map.orePatches != null)
                foreach (var o in map.orePatches)
                    if (o != null && (p - new Vector2(o.x, o.y)).magnitude < (o.radius + 0.5f) * map.oreSpacing + 52f + pad) return false;
            if (map.terrain != null)
                foreach (var r in map.terrain)
                {
                    if (r == null) continue;
                    var hs = new Vector2(r.w * 0.5f, r.h * 0.5f);
                    float margin = r.type == "water" ? 34f : r.type == "cliff" ? 8f : 14f;
                    if (RectSdf(p, new Vector2(r.x, r.y), hs, 0f) < margin + pad) return false;
                }
            foreach (var (a, b) in paths)
                if (SegmentDistance(p, a, b) < 30f + pad) return false;
            if (p.magnitude < 150f + pad) return false;
            return true;
        }

        /// <summary>悬崖岩体：在每个不可通行悬崖矩形内按抖动网格堆叠 3D 岩块（内部更高），外圈一圈散石。</summary>
        public static void LayoutCliffRocks(MapDef map, List<EnvPlacement> outList)
        {
            outList.Clear();
            if (map?.terrain == null) return;
            int idx = 0;
            foreach (var r in map.terrain)
            {
                idx++;
                if (r == null || r.type != "cliff") continue;
                const float sp = 30f;
                int nx = Mathf.Max(1, Mathf.RoundToInt(r.w / sp)), nz = Mathf.Max(1, Mathf.RoundToInt(r.h / sp));
                for (int a = 0; a < nx; a++)
                for (int b = 0; b < nz; b++)
                {
                    float jx = Hash01(a, b, (uint)(idx * 31 + 1)) - 0.5f, jz = Hash01(a, b, (uint)(idx * 31 + 2)) - 0.5f;
                    float lx = (a + 0.5f) / nx - 0.5f, lz = (b + 0.5f) / nz - 0.5f;
                    var pos = new Vector3(r.x + lx * (r.w - 16f) + jx * 10f, 0f, r.y + lz * (r.h - 16f) + jz * 10f);
                    float edgeDist = Mathf.Min(r.w * 0.5f - Mathf.Abs(pos.x - r.x), r.h * 0.5f - Mathf.Abs(pos.z - r.y));
                    float height = Mathf.Lerp(30f, 58f, Mathf.Clamp01(edgeDist / 45f)) * (0.88f + Hash01(a, b, (uint)(idx * 31 + 3)) * 0.24f);
                    outList.Add(new EnvPlacement
                    {
                        Kind = EnvPropKind.CliffRock, Variant = (int)(Hash(a, b, (uint)(idx * 31 + 4)) % 1024u),
                        Position = pos, Yaw = Hash01(a, b, (uint)(idx * 31 + 5)) * 360f, Scale = height,
                    });
                }
                // 外圈散石：沿周长每 ~22 单位一块，略向外偏
                float per = 2f * (r.w + r.h);
                int ring = Mathf.RoundToInt(per / 22f);
                for (int k = 0; k < ring; k++)
                {
                    float t = (k + Hash01(k, idx, 77u) * 0.6f) / ring * per;
                    Vector3 pos;
                    float hw = r.w * 0.5f + 4f, hh = r.h * 0.5f + 4f;
                    if (t < r.w) pos = new Vector3(r.x - hw + t, 0f, r.y - hh);
                    else if (t < r.w + r.h) pos = new Vector3(r.x + hw, 0f, r.y - hh + (t - r.w));
                    else if (t < 2f * r.w + r.h) pos = new Vector3(r.x + hw - (t - r.w - r.h), 0f, r.y + hh);
                    else pos = new Vector3(r.x - hw, 0f, r.y + hh - (t - 2f * r.w - r.h));
                    if (Hash01(k, idx, 78u) < 0.25f) continue;
                    outList.Add(new EnvPlacement
                    {
                        Kind = EnvPropKind.Rock, Variant = (int)(Hash(k, idx, 79u) % 1024u), Position = pos,
                        Yaw = Hash01(k, idx, 80u) * 360f, Scale = 0.9f + Hash01(k, idx, 81u) * 0.7f,
                    });
                }
            }
        }

        // ---------------------------------------------------------------- 运行时构建

        [Serializable] class MeshInfo { public string asset; public string name; public int tris; public float[] sizeM; }
        [Serializable] class SpriteInfo { public string asset; public string name; public int px; public float orthoM; public float[] pivotUV; public float[] sizeM; }
        [Serializable] class AssetTable { public MeshInfo[] meshes; public SpriteInfo[] sprites; }

        sealed class PropSet
        {
            public readonly List<Mesh> Meshes = new();
            public Material Mat;
        }

        sealed class SpriteSet
        {
            public Mesh Quad;
            public Material Mat;
            public float Lift;
        }

        readonly Transform _root;
        readonly List<UnityEngine.Object> _owned = new();
        Material _waterMat;
        float _waterTime;
        public int Triangles { get; private set; }
        public int Renderers { get; private set; }
        public int TreeCount { get; private set; }
        public Material GroundMaterial { get; private set; }

        static readonly int Control0Id = Shader.PropertyToID("_Control0");
        static readonly int Control1Id = Shader.PropertyToID("_Control1");

        ClassicEnvironment(Transform root) { _root = root; }

        /// <summary>
        /// 构建经典地图环境；资源缺失（如极简测试环境）时返回 null，调用方回退到旧的程序化舞台。
        /// rippleNormal：水面波纹法线（TerrainTextures 程序化生成）。
        /// </summary>
        public static ClassicEnvironment TryBuild(MapDef map, Transform parent, Texture2D rippleNormal, Texture2D oreFallback = null)
        {
            if (map == null || parent == null) return null;
            var splatTpl = Resources.Load<Material>(ResourceRoot + "Materials/GF_Env_TerrainSplat");
            var waterTpl = Resources.Load<Material>(ResourceRoot + "Materials/GF_Env_Water");
            var propTpl = Resources.Load<Material>(ResourceRoot + "Materials/GF_Env_PropLit");
            var spriteTpl = Resources.Load<Material>(ResourceRoot + "Materials/GF_Env_Sprite");
            if (!splatTpl || !waterTpl || !propTpl || !spriteTpl || !splatTpl.shader || !splatTpl.shader.isSupported) return null;
            var go = new GameObject("ClassicEnvironment");
            go.transform.SetParent(parent, false);
            var env = new ClassicEnvironment(go.transform);
            float half = MapBuilder.Half;
            Shader.SetGlobalVector("_GFEnvMapRect", new Vector4(-half, -half, 1f / (2f * half), 1f / (2f * half)));
            env.BuildGround(map, splatTpl, waterTpl, rippleNormal);
            env.BuildCliffs(map, propTpl);
            env.BuildDressing(map, propTpl, spriteTpl);
            env.BuildOre(map, propTpl);
            return env;
        }

        T Own<T>(T o) where T : UnityEngine.Object { _owned.Add(o); return o; }

        Material NewMat(Material tpl, string name)
        {
            var m = Own(new Material(tpl) { name = "Env/" + name });
            m.enableInstancing = true;
            return m;
        }

        static Texture2D Tex(string path) => Resources.Load<Texture2D>(ResourceRoot + path);

        void BuildGround(MapDef map, Material splatTpl, Material waterTpl, Texture2D ripple)
        {
            var c0 = new Color32[ControlRes * ControlRes];
            var c1 = new Color32[ControlRes * ControlRes];
            ComputeControl(map, ControlRes, c0, c1);
            var t0 = Own(new Texture2D(ControlRes, ControlRes, TextureFormat.RGBA32, true, true) { name = "Env/Control0", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear });
            var t1 = Own(new Texture2D(ControlRes, ControlRes, TextureFormat.RGBA32, true, true) { name = "Env/Control1", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear });
            t0.SetPixels32(c0); t0.Apply(true, true);
            t1.SetPixels32(c1); t1.Apply(true, true);

            var g = NewMat(splatTpl, "TerrainSplat");
            g.SetTexture(Control0Id, t0);
            g.SetTexture(Control1Id, t1);
            void L(string prop, string file) { var t = Tex("Ground/" + file); if (t) g.SetTexture(prop, t); }
            L("_GrassA", "grass_a_albedoh"); L("_GrassB", "grass_b_albedoh"); L("_Dirt", "dirt_albedoh");
            L("_Sand", "sand_albedoh"); L("_Rock", "rock_albedoh"); L("_Ore", "ore_albedoh");
            L("_GrassN", "grass_a_normal"); L("_DirtN", "dirt_normal"); L("_SandN", "sand_normal"); L("_RockN", "rock_normal");
            GroundMaterial = g;
            var ground = new GameObject("EnvGround");
            ground.transform.SetParent(_root, false);
            ground.transform.localPosition = new Vector3(0f, 0.02f, 0f);
            ground.AddComponent<MeshFilter>().sharedMesh = Own(FlatQuad("EnvGroundQuad", GroundExtent, GroundExtent));
            var gr = ground.AddComponent<MeshRenderer>();
            gr.sharedMaterial = g;
            gr.shadowCastingMode = ShadowCastingMode.Off;
            gr.receiveShadows = true;
            Renderers++; Triangles += 2;

            _waterMat = NewMat(waterTpl, "Water");
            _waterMat.SetTexture(Control1Id, t1);
            if (ripple) _waterMat.SetTexture("_WaveN", ripple);
            var sky = Tex("Sky/sky_equirect");
            if (sky) _waterMat.SetTexture("_SkyTex", sky);
            if (map.terrain == null) return;
            int wi = 0;
            foreach (var r in map.terrain)
            {
                if (r == null || r.type != "water") continue;
                var w = new GameObject($"EnvWater#{wi++}");
                w.transform.SetParent(_root, false);
                w.transform.localPosition = new Vector3(r.x, 0.55f, r.y);
                w.AddComponent<MeshFilter>().sharedMesh = Own(FlatQuad("EnvWaterQuad", r.w * 0.5f + 40f, r.h * 0.5f + 40f));
                var wr = w.AddComponent<MeshRenderer>();
                wr.sharedMaterial = _waterMat;
                wr.shadowCastingMode = ShadowCastingMode.Off;
                Renderers++; Triangles += 2;
            }
        }

        static Mesh FlatQuad(string name, float hx, float hz)
        {
            var m = new Mesh { name = name };
            m.vertices = new[] { new Vector3(-hx, 0, -hz), new Vector3(-hx, 0, hz), new Vector3(hx, 0, hz), new Vector3(hx, 0, -hz) };
            m.normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.bounds = new Bounds(Vector3.zero, new Vector3(hx * 2f, 1f, hz * 2f));
            return m;
        }

        PropSet LoadProp(string asset, Material tpl, Color tint, Color top, float smooth = 0.12f)
        {
            var prefab = Resources.Load<GameObject>(ResourceRoot + "Props/" + asset);
            if (!prefab) return null;
            var set = new PropSet();
            foreach (var mf in prefab.GetComponentsInChildren<MeshFilter>(true))
                if (mf.sharedMesh) set.Meshes.Add(mf.sharedMesh);
            if (set.Meshes.Count == 0) return null;
            set.Mat = NewMat(tpl, asset);
            var alb = Tex("Props/" + asset + "_albedo");
            var nor = Tex("Props/" + asset + "_normal");
            if (alb) set.Mat.SetTexture("_BaseMap", alb);
            if (nor) set.Mat.SetTexture("_BumpMap", nor);
            set.Mat.SetColor("_BaseColor", tint);
            set.Mat.SetColor("_TopColor", top);
            set.Mat.SetFloat("_Smoothness", smooth);
            return set;
        }

        GameObject Spawn(string name, Mesh mesh, Material mat, Vector3 pos, Quaternion rot, Vector3 scale, bool castShadow = true)
        {
            var go = new GameObject(name);
            go.transform.SetParent(_root, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = castShadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
            Renderers++;
            for (int sm = 0; sm < mesh.subMeshCount; sm++) Triangles += (int)(mesh.GetIndexCount(sm) / 3);
            return go;
        }

        static readonly Color MossTop = new Color(0.34f, 0.42f, 0.18f, 0.40f);

        void BuildCliffs(MapDef map, Material propTpl)
        {
            var sets = new List<PropSet>();
            void Add(PropSet s) { if (s != null) sets.Add(s); }
            Add(LoadProp("namaqualand_cliff_01", propTpl, new Color(0.92f, 0.86f, 0.78f), MossTop));
            Add(LoadProp("rock_face_02", propTpl, new Color(0.95f, 0.90f, 0.82f), MossTop));
            Add(LoadProp("namaqualand_boulder_02", propTpl, new Color(0.95f, 0.88f, 0.80f), MossTop));
            if (sets.Count == 0) return;
            var small = LoadProp("rock_moss_set_01", propTpl, new Color(1f, 0.96f, 0.9f), new Color(0.40f, 0.50f, 0.20f, 0.3f));
            var list = new List<EnvPlacement>();
            LayoutCliffRocks(map, list);
            int i = 0;
            foreach (var e in list)
            {
                if (e.Kind == EnvPropKind.CliffRock)
                {
                    var s = sets[e.Variant % sets.Count];
                    var mesh = s.Meshes[e.Variant % s.Meshes.Count];
                    float k = e.Scale / Mathf.Max(mesh.bounds.size.y, 0.01f);
                    Spawn($"EnvCliff#{i++}", mesh, s.Mat, e.Position, Quaternion.Euler(0f, e.Yaw, 0f), new Vector3(k, k, k));
                }
                else if (small != null)
                {
                    var mesh = small.Meshes[e.Variant % small.Meshes.Count];
                    float k = 4.6f * e.Scale;
                    Spawn($"EnvCliffRock#{i++}", mesh, small.Mat, e.Position, Quaternion.Euler(0f, e.Yaw, 0f), new Vector3(k, k, k));
                }
            }
        }

        SpriteSet LoadSprite(SpriteInfo info, Material tpl, float targetHeight, Color tint)
        {
            var alb = Tex("Sprites/" + info.name + "_albedo");
            var nor = Tex("Sprites/" + info.name + "_normal");
            if (!alb || info.sizeM == null || info.sizeM.Length < 3 || info.pivotUV == null) return null;
            float k = targetHeight / Mathf.Max(info.sizeM[2], 0.1f);  // Unity 单位 / 米
            float size = info.orthoM * k;
            float pu = info.pivotUV[0], pv = info.pivotUV[1];
            var m = new Mesh { name = "EnvSprite_" + info.name };
            m.vertices = new[]
            {
                new Vector3(-pu * size, -pv * size, 0f), new Vector3(-pu * size, (1f - pv) * size, 0f),
                new Vector3((1f - pu) * size, (1f - pv) * size, 0f), new Vector3((1f - pu) * size, -pv * size, 0f),
            };
            m.uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) };
            m.normals = new[] { Vector3.back, Vector3.back, Vector3.back, Vector3.back };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateBounds();
            var mat = NewMat(tpl, info.name);
            mat.SetTexture("_BaseMap", alb);
            if (nor) mat.SetTexture("_NormalMap", nor);
            mat.SetColor("_BaseColor", tint);
            // 精灵枢轴以下部分在地面以下：沿视线朝相机平移，正交下屏幕位置不变（见 GF_Env_Sprite.shader）
            float lift = 1.8f * pv * size + 1f;
            mat.SetFloat("_GroundLift", lift);
            return new SpriteSet { Quad = Own(m), Mat = mat, Lift = lift };
        }

        void BuildDressing(MapDef map, Material propTpl, Material spriteTpl)
        {
            var tableAsset = Resources.Load<TextAsset>(ResourceRoot + "env_assets_runtime");
            AssetTable table = tableAsset ? JsonUtility.FromJson<AssetTable>(tableAsset.text) : null;
            var trees = new List<SpriteSet>();
            if (table?.sprites != null)
                foreach (var s in table.sprites)
                {
                    // 大树 / 中树 / 小树：高度按红警2 比例夸张（约 2.5–3.5 格），保持与建筑同量级
                    float h = s.asset == "jacaranda_tree" ? 46f : s.asset == "island_tree_02" ? 34f : 38f;
                    var a = LoadSprite(s, spriteTpl, h, new Color(1.30f, 1.30f, 1.12f));
                    var b = LoadSprite(s, spriteTpl, h * 0.82f, new Color(1.18f, 1.26f, 1.02f));
                    if (a != null) trees.Add(a);
                    if (b != null) trees.Add(b);
                }
            var rocks = LoadProp("rock_moss_set_01", propTpl, new Color(1f, 0.96f, 0.9f), new Color(0.40f, 0.50f, 0.20f, 0.35f));
            var boulder = LoadProp("boulder_01", propTpl, new Color(0.95f, 0.92f, 0.86f), new Color(0.40f, 0.50f, 0.20f, 0.35f));
            var dead = new List<PropSet>();
            foreach (var n in new[] { "dead_tree_trunk", "tree_stump_01" }) { var s = LoadProp(n, propTpl, Color.white, new Color(0, 0, 0, 0)); if (s != null) dead.Add(s); }
            var debris = new List<PropSet>();
            foreach (var n in new[] { "barrel_03", "wooden_crate_01", "old_military_crate", "old_tyre", "concrete_road_barrier" })
            { var s = LoadProp(n, propTpl, Color.white, new Color(0, 0, 0, 0), n == "barrel_03" ? 0.35f : 0.12f); if (s != null) debris.Add(s); }

            var list = new List<EnvPlacement>();
            ScatterDressing(map, list);
            var camRot = CameraProjection.Active.Rotation;
            int i = 0;
            foreach (var e in list)
            {
                switch (e.Kind)
                {
                    case EnvPropKind.Tree when trees.Count > 0:
                    {
                        var t = trees[e.Variant % trees.Count];
                        var go = Spawn($"EnvTree#{i++}", t.Quad, t.Mat, e.Position, camRot, Vector3.one * e.Scale);
                        go.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.On;
                        TreeCount++;
                        break;
                    }
                    case EnvPropKind.Rock:
                    {
                        var s = (e.Variant % 5 == 0 && boulder != null) ? boulder : rocks;
                        if (s == null) break;
                        var mesh = s.Meshes[e.Variant % s.Meshes.Count];
                        float k = (s == boulder ? 6.5f : 4.2f) * e.Scale;
                        Spawn($"EnvRock#{i++}", mesh, s.Mat, e.Position, Quaternion.Euler(0f, e.Yaw, 0f), new Vector3(k, k * 0.9f, k));
                        break;
                    }
                    case EnvPropKind.DeadWood when dead.Count > 0:
                    {
                        var s = dead[e.Variant % dead.Count];
                        float k = 5.5f * e.Scale;
                        Spawn($"EnvDeadWood#{i++}", s.Meshes[0], s.Mat, e.Position, Quaternion.Euler(0f, e.Yaw, 0f), new Vector3(k, k, k));
                        break;
                    }
                    case EnvPropKind.Debris when debris.Count > 0:
                    {
                        // 一小堆杂物：3–5 件，围绕中心按哈希摆放（道具按红警2 比例放大约 2 倍）
                        int cnt = 3 + e.Variant % 3;
                        for (int c = 0; c < cnt; c++)
                        {
                            var s = debris[(e.Variant / 3 + c) % debris.Count];
                            float ang = (e.Yaw + c * 137.5f) * Mathf.Deg2Rad;
                            float rad = c == 0 ? 0f : 5f + Hash01(e.Variant, c, 909u) * 7f;
                            var pos = e.Position + new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad);
                            const float k = 7.5f;
                            Spawn($"EnvDebris#{i++}", s.Meshes[0], s.Mat, pos, Quaternion.Euler(0f, e.Yaw + c * 71f, 0f), new Vector3(k, k, k));
                        }
                        break;
                    }
                }
            }
        }

        // ---------------------------------------------------------------- 矿区：程序化金矿块 / 宝石晶簇

        void BuildOre(MapDef map, Material propTpl)
        {
            var pieces = new List<TerrainView.ClassicStagePiece>();
            TerrainView.LayoutClassicStage(map, pieces);
            var oreMat = NewMat(propTpl, "OreLump");
            oreMat.SetColor("_BaseColor", new Color(1.0f, 0.78f, 0.30f));
            oreMat.SetFloat("_Smoothness", 0.55f);
            oreMat.SetFloat("_Metallic", 0.55f);
            oreMat.SetFloat("_VertexColorWeight", 1f);
            oreMat.SetColor("_EmissionColor", new Color(0.20f, 0.13f, 0.02f));
            oreMat.SetFloat("_Grade", 0.3f);
            var gemMat = NewMat(propTpl, "GemCrystal");
            gemMat.SetColor("_BaseColor", Color.white);
            gemMat.SetFloat("_Smoothness", 0.85f);
            gemMat.SetFloat("_Metallic", 0.2f);
            gemMat.SetFloat("_VertexColorWeight", 1f);
            gemMat.SetColor("_EmissionColor", new Color(0.10f, 0.22f, 0.30f));
            gemMat.SetFloat("_Grade", 0.2f);
            var oreMeshes = new Mesh[3];
            var gemMeshes = new Mesh[3];
            for (int v = 0; v < 3; v++) { oreMeshes[v] = Own(OreLumpMesh(v)); gemMeshes[v] = Own(GemClusterMesh(v)); }
            int i = 0;
            foreach (var p in pieces)
            {
                if (p.Kind != TerrainView.ClassicStageKind.Ore && p.Kind != TerrainView.ClassicStageKind.Gem) continue;
                bool gem = p.Kind == TerrainView.ClassicStageKind.Gem;
                int v = (int)(Hash(Mathf.RoundToInt(p.Position.x), Mathf.RoundToInt(p.Position.z), 4242u) % 3u);
                float s = p.Scale.y / 4.2f;  // 主块 4.2 高 → 1，副块 → 0.67
                var pos = new Vector3(p.Position.x, 0f, p.Position.z);
                Spawn($"EnvOre#{i++}", gem ? gemMeshes[v] : oreMeshes[v], gem ? gemMat : oreMat, pos,
                    Quaternion.Euler(0f, p.Yaw, 0f), Vector3.one * (gem ? 1.05f : 1f) * Mathf.Lerp(0.75f, 1f, s));
            }
        }

        /// <summary>金矿块：几块压扁的不规则多面体（细分八面体 + 哈希位移），顶点色带明暗金。</summary>
        static Mesh OreLumpMesh(int variant)
        {
            var verts = new List<Vector3>(); var cols = new List<Color>(); var tris = new List<int>();
            int lumps = 4 + variant;
            for (int l = 0; l < lumps; l++)
            {
                float a = l * 2.399f + variant;
                float r = l == 0 ? 0f : 1.3f + Hash01(l, variant, 5u) * 1.6f;
                var c = new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                float size = (l == 0 ? 1.9f : 1.0f + Hash01(l, variant, 6u) * 0.7f);
                var tint = Color.Lerp(new Color(0.85f, 0.62f, 0.22f), new Color(1.0f, 0.88f, 0.45f), Hash01(l, variant, 7u));
                AddRock(verts, cols, tris, c, new Vector3(size, size * 0.75f, size), (uint)(variant * 17 + l), tint);
            }
            return Finish("EnvOreLump" + variant, verts, cols, tris);
        }

        /// <summary>宝石晶簇：4–6 根六棱柱尖晶，倾斜放射状，顶点色青 / 蓝 / 紫。</summary>
        static Mesh GemClusterMesh(int variant)
        {
            var verts = new List<Vector3>(); var cols = new List<Color>(); var tris = new List<int>();
            int n = 4 + variant;
            Color[] palette = { new Color(0.35f, 0.85f, 1.0f), new Color(0.45f, 0.55f, 1.0f), new Color(0.80f, 0.45f, 1.0f), new Color(0.30f, 1.0f, 0.80f) };
            for (int k = 0; k < n; k++)
            {
                float a = k * 2.399f + variant * 0.7f;
                float r = k == 0 ? 0f : 0.9f + Hash01(k, variant, 8u) * 1.0f;
                var basePos = new Vector3(Mathf.Cos(a) * r, -0.3f, Mathf.Sin(a) * r);
                float h = (k == 0 ? 5.2f : 2.6f + Hash01(k, variant, 9u) * 2.2f);
                float w = k == 0 ? 0.9f : 0.55f + Hash01(k, variant, 10u) * 0.3f;
                var tilt = Quaternion.Euler(Mathf.Sin(a) * (k == 0 ? 6f : 28f), 0f, -Mathf.Cos(a) * (k == 0 ? 6f : 28f));
                AddCrystal(verts, cols, tris, basePos, tilt, w, h, palette[(k + variant) % palette.Length]);
            }
            return Finish("EnvGemCluster" + variant, verts, cols, tris);
        }

        static void AddRock(List<Vector3> v, List<Color> col, List<int> t, Vector3 c, Vector3 size, uint seed, Color tint)
        {
            // 八面体细分一次（18 个顶点方向），每个面独立顶点 → 平直切面（手绘矿块的块面感）
            Vector3[] d = { Vector3.up, Vector3.down, Vector3.left, Vector3.right, Vector3.forward, Vector3.back };
            int[,] f = { { 0, 4, 3 }, { 0, 3, 5 }, { 0, 5, 2 }, { 0, 2, 4 }, { 1, 3, 4 }, { 1, 5, 3 }, { 1, 2, 5 }, { 1, 4, 2 } };
            for (int i = 0; i < 8; i++)
            {
                var a = d[f[i, 0]]; var b = d[f[i, 1]]; var e = d[f[i, 2]];
                var ab = (a + b).normalized; var be = (b + e).normalized; var ea = (e + a).normalized;
                Tri(a, ab, ea); Tri(ab, b, be); Tri(ea, be, e); Tri(ab, be, ea);
            }
            void Tri(Vector3 p0, Vector3 p1, Vector3 p2)
            {
                Vector3 P(Vector3 dir)
                {
                    int hx = Mathf.RoundToInt(dir.x * 100f), hy = Mathf.RoundToInt(dir.y * 100f) * 7 + Mathf.RoundToInt(dir.z * 100f);
                    float jitter = 0.72f + Hash01(hx, hy, seed) * 0.5f;
                    var q = Vector3.Scale(dir * jitter, size) + c;
                    q.y = Mathf.Max(q.y + size.y * 0.35f, 0f);
                    return q;
                }
                int i0 = v.Count;
                v.Add(P(p0)); v.Add(P(p1)); v.Add(P(p2));
                float shade = 0.85f + Hash01(i0, 3, seed) * 0.3f;
                var cc = tint * shade; cc.a = 1f;
                col.Add(cc); col.Add(cc); col.Add(cc);
                t.Add(i0); t.Add(i0 + 2); t.Add(i0 + 1);
            }
        }

        static void AddCrystal(List<Vector3> v, List<Color> col, List<int> t, Vector3 basePos, Quaternion tilt, float w, float h, Color c)
        {
            const int sides = 6;
            float bodyH = h * 0.72f;
            var tip = basePos + tilt * new Vector3(0f, h, 0f);
            for (int s = 0; s < sides; s++)
            {
                float a0 = s * Mathf.PI * 2f / sides, a1 = (s + 1) * Mathf.PI * 2f / sides;
                var b0 = basePos + tilt * new Vector3(Mathf.Cos(a0) * w, 0f, Mathf.Sin(a0) * w);
                var b1 = basePos + tilt * new Vector3(Mathf.Cos(a1) * w, 0f, Mathf.Sin(a1) * w);
                var u0 = basePos + tilt * new Vector3(Mathf.Cos(a0) * w, bodyH, Mathf.Sin(a0) * w);
                var u1 = basePos + tilt * new Vector3(Mathf.Cos(a1) * w, bodyH, Mathf.Sin(a1) * w);
                float shade = 0.75f + 0.25f * Mathf.Cos(a0 - 2.4f);
                var cc = c * shade; cc.a = 1f;
                var ct = Color.Lerp(c, Color.white, 0.35f); ct.a = 1f;
                int i = v.Count;
                v.Add(b0); v.Add(b1); v.Add(u1); v.Add(u0);
                col.Add(cc); col.Add(cc); col.Add(cc); col.Add(cc);
                t.Add(i); t.Add(i + 3); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 1);
                int j = v.Count;
                v.Add(u0); v.Add(u1); v.Add(tip);
                col.Add(ct); col.Add(ct); col.Add(ct);
                t.Add(j); t.Add(j + 2); t.Add(j + 1);
            }
        }

        static Mesh Finish(string name, List<Vector3> v, List<Color> c, List<int> t)
        {
            var m = new Mesh { name = name };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetTriangles(t, 0);
            var uv = new Vector2[v.Count];
            for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(v[i].x * 0.1f, v[i].z * 0.1f);
            m.uv = uv;
            m.RecalculateNormals();
            m.RecalculateTangents();
            m.RecalculateBounds();
            return m;
        }

        // ---------------------------------------------------------------- 每帧

        public void Step(float dt)
        {
            if (!_waterMat) return;
            _waterTime += Mathf.Min(dt, 0.1f);
            _waterMat.SetFloat("_WaterTime", _waterTime);
        }

        public void Dispose()
        {
            for (int i = 0; i < _owned.Count; i++)
                if (_owned[i])
                {
                    if (Application.isPlaying) UnityEngine.Object.Destroy(_owned[i]);
                    else UnityEngine.Object.DestroyImmediate(_owned[i]);
                }
            _owned.Clear();
            if (_root)
            {
                if (Application.isPlaying) UnityEngine.Object.Destroy(_root.gameObject);
                else UnityEngine.Object.DestroyImmediate(_root.gameObject);
            }
        }
    }
}
