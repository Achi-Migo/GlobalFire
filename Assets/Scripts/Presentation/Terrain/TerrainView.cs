using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using GlobalFire.Economy;
using GlobalFire.Core;

namespace GlobalFire.Presentation
{
    // Tactical-table terrain with procedural PBR surfaces, multi-map weather & atmosphere presets,
    // and runtime URP post-processing (HDR Bloom + ACES Tonemapping + Vignette).
    // Reads PointView only; obstacle geometry comes from MapBuilder.Obstacles as visual silhouettes
    // and never changes simulation navigation, economy, or determinism.
    [DefaultExecutionOrder(10)]
    public sealed class TerrainView : MonoBehaviour
    {
        static readonly Color Neutral = new Color32(138, 136, 124, 255);
        static readonly Color Blue = new Color32(72, 186, 255, 255);
        static readonly Color Red = new Color32(246, 86, 68, 255);
        static readonly Color Gold = new Color32(255, 202, 84, 255);
        static readonly Color Oil = new Color32(46, 52, 58, 255);
        static readonly Color Ore = new Color32(204, 168, 76, 255);
        static readonly Color LightningBlue = new Color32(198, 226, 255, 255);
        static readonly Color WeatheredRoadTarget = new Color(0.54f, 0.50f, 0.43f, 1f);

        static readonly (Vector2 pos, Vector2 size)[] PuddleSpots =
        {
            (new Vector2(-110f, -150f), new Vector2(68f, 44f)),
            (new Vector2( 110f,  150f), new Vector2(68f, 44f)),
            (new Vector2( 140f, -220f), new Vector2(54f, 38f)),
            (new Vector2(-140f,  220f), new Vector2(54f, 38f)),
            (new Vector2( -50f,  -40f), new Vector2(46f, 32f)),
            (new Vector2(  50f,   40f), new Vector2(46f, 32f)),
            (new Vector2(-240f, -520f), new Vector2(64f, 40f)),
            (new Vector2( 240f,  520f), new Vector2(64f, 40f)),
        };

        // 不规则多瓣积水洼相对排布（中心主洼 + 3 处偏置延伸副瓣，消除呆板几何椭圆感）
        static readonly (Vector2 offset, Vector2 scale, float rotY)[] PuddleLobes =
        {
            (new Vector2( 0.00f,  0.00f), new Vector2(0.76f, 0.68f),  12f),
            (new Vector2( 0.24f,  0.14f), new Vector2(0.52f, 0.44f), -26f),
            (new Vector2(-0.22f, -0.15f), new Vector2(0.48f, 0.42f),  34f),
            (new Vector2(-0.14f,  0.22f), new Vector2(0.36f, 0.30f), -42f),
            (new Vector2( 0.16f, -0.22f), new Vector2(0.34f, 0.28f),  58f),
        };

        public string ActiveMapId { get; private set; } = "mediterranean_sun";
        public string ActiveWeatherId { get; private set; } = "sunny_coast";
        public bool WetPuddlesActive => _puddleRoot && _puddleRoot.gameObject.activeSelf;

        Transform _root;
        Transform _puddleRoot;
        ParticleSystem _rainFx;
        Light _sunLight;
        Camera _postConfiguredCam;
        WeatherPreset _weather;
        TerrainTextures _textures;
        float _stormClock;
        float _rippleClock;

        ScriptableObject _postVolumeProfile;
        object _bloomComponent;
        object _vignetteComponent;
        readonly List<ScriptableObject> _ownedVolumeComponents = new();
        readonly List<Material> _owned = new();
        readonly List<Mesh> _ownedMeshes = new();
        readonly Dictionary<int, Marker> _markers = new();

        Material _groundMat, _sandMat, _mtnMat, _mtnCapMat, _ruinMat, _rubbleMat, _rimMat;
        Material _pad0, _pad1, _puddleMat, _puddleRimMat;
        Material _neutralMat, _blueMat, _redMat, _goldMat, _oilMat, _oreMat, _steelMat, _darkSteelMat, _hazardMat, _landingMat, _rainMat;

        struct Marker
        {
            public Transform Root;
            public Renderer Flag;
            public Renderer Glow;
            public StructureKind Kind;
        }

        void Awake()
        {
            MuteDefaultGround();
            var go = new GameObject("Terrain");
            go.transform.SetParent(transform, false);
            _root = go.transform;

            _weather = MapWeatherCatalog.GetWeather(BattleView.ActiveWeatherId);
            ActiveMapId = MapWeatherCatalog.GetMap(BattleView.ActiveMapId).MapId;
            ActiveWeatherId = _weather.Id;

            _textures = new TerrainTextures();
            AllocMats();
            BuildTable();
            BuildRoads();
            BuildPuddles();
            BuildObstacles();
            BuildHeadquartersPads();
            BuildRim();
            BuildRainEmitter();
            BuildPostProcessing();
            ApplyWeather(_weather.Id);
        }

        void MuteDefaultGround()
        {
            foreach (var r in FindObjectsOfType<Renderer>())
            {
                if (r && r.gameObject.name == "Ground") r.enabled = false;
            }
        }

        void AllocMats()
        {
            _groundMat = Mat("Ground", _weather.GroundTint, _weather.SurfaceSmoothness, 0.06f);
            ApplyPbr(_groundMat, _textures.GrassDirtAlbedo, _textures.GrassDirtNormal, new Vector2(42f, 42f), 0.58f);

            _sandMat = Mat("Sand", RoadTone(_weather), _weather.SurfaceSmoothness * 0.92f, 0.08f);
            ApplyPbr(_sandMat, _textures.RoadAsphaltAlbedo, _textures.RoadAsphaltNormal, Vector2.one, 0.95f);

            _mtnMat = Mat("Mountain", _weather.MountainTint, _weather.SurfaceSmoothness * 0.72f, 0.06f);
            ApplyPbr(_mtnMat, _textures.RockMountainAlbedo, _textures.RockMountainNormal, new Vector2(2.2f, 1.4f), 1.30f);

            _mtnCapMat = Mat("MountainCap", MountainCapTone(_weather.MountainTint), _weather.SurfaceSmoothness * 0.65f, 0.05f);
            ApplyPbr(_mtnCapMat, _textures.RockMountainAlbedo, _textures.RockMountainNormal, new Vector2(1.6f, 1.2f), 1.18f);

            _ruinMat = Mat("Ruin", _weather.RuinTint, _weather.SurfaceSmoothness * 0.82f, 0.12f);
            ApplyPbr(_ruinMat, _textures.RuinWallAlbedo, _textures.RuinWallNormal, new Vector2(2.0f, 1.4f), 1.12f);

            _rubbleMat = Mat("Rubble", RubbleTone(_weather.RuinTint), _weather.SurfaceSmoothness * 0.76f, 0.08f);
            ApplyPbr(_rubbleMat, _textures.RockMountainAlbedo, _textures.RockMountainNormal, new Vector2(2.4f, 2.4f), 1.05f);

            _rimMat = Mat("Rim", _weather.RimTint, 0.28f, 0.26f);
            ApplyPbr(_rimMat, _textures.ConcretePadAlbedo, _textures.ConcretePadNormal, new Vector2(18f, 1f), 0.75f);

            _pad0 = Mat("Pad0", _weather.PadBlue, _weather.SurfaceSmoothness + 0.02f, 0.08f);
            ApplyPbr(_pad0, _textures.ConcretePadAlbedo, _textures.ConcretePadNormal, Vector2.one, 0.62f);

            _pad1 = Mat("Pad1", _weather.PadRed, _weather.SurfaceSmoothness + 0.02f, 0.08f);
            ApplyPbr(_pad1, _textures.ConcretePadAlbedo, _textures.ConcretePadNormal, Vector2.one, 0.62f);

            _puddleMat = Mat("Puddle", PuddleTone(_weather.PuddleTint), Mathf.Clamp01(_weather.PuddleSmoothness + 0.04f), 0.58f);
            ApplyNormalOnly(_puddleMat, _textures.PuddleRippleNormal, new Vector2(3.5f, 3.5f), 0.48f);

            _puddleRimMat = Mat("PuddleRim", PuddleRimTone(_weather.GroundTint), Mathf.Clamp01(_weather.SurfaceSmoothness + 0.22f), 0.18f);
            ApplyPbr(_puddleRimMat, _textures.GrassDirtAlbedo, _textures.GrassDirtNormal, new Vector2(2.0f, 2.0f), 0.65f);

            _neutralMat = Mat("Neutral", Neutral);
            _blueMat = Mat("Blue", Blue, 0.42f, 0.28f);
            _redMat = Mat("Red", Red, 0.42f, 0.28f);
            _goldMat = Mat("Gold", Gold, 0.50f, 0.35f);
            _oilMat = Mat("Oil", Oil, 0.46f, 0.42f);
            _oreMat = Mat("Ore", Ore, 0.38f, 0.36f);
            _steelMat = Mat("Steel", new Color32(108, 122, 134, 255), 0.52f, 0.62f);
            _darkSteelMat = Mat("DarkSteel", new Color32(54, 62, 70, 255), 0.44f, 0.68f);
            _hazardMat = Mat("Hazard", new Color32(214, 166, 46, 255), 0.32f, 0.14f);
            _landingMat = Mat("LandingMark", new Color32(176, 170, 154, 255), 0.24f, 0.08f);
        }

        static Color RoadTone(WeatherPreset w)
        {
            Color c = w.RoadTint;
            if (w.Id == "sunny_coast")
                return Color.Lerp(c, WeatheredRoadTarget, 0.22f);
            if (w.Id == "dusk_ember")
                return Color.Lerp(c, new Color(0.58f, 0.48f, 0.38f, 1f), 0.22f);
            return c;
        }

        static Color MountainCapTone(Color baseMountain) =>
            Color.Lerp(baseMountain, new Color(0.76f, 0.78f, 0.76f, 1f), 0.26f);

        static Color RubbleTone(Color baseRuin) =>
            new Color(baseRuin.r * 0.76f, baseRuin.g * 0.75f, baseRuin.b * 0.73f, 1f);

        static Color PuddleTone(Color puddle) =>
            new Color(puddle.r * 0.68f, puddle.g * 0.76f, puddle.b * 0.86f, 1f);

        static Color PuddleRimTone(Color ground) =>
            new Color(ground.r * 0.52f, ground.g * 0.54f, ground.b * 0.56f, 1f);

        static void ApplyPbr(Material m, Texture2D albedo, Texture2D normal, Vector2 tiling, float bumpScale)
        {
            if (!m) return;
            if (albedo)
            {
                if (m.HasProperty("_BaseMap"))
                {
                    m.SetTexture("_BaseMap", albedo);
                    m.SetTextureScale("_BaseMap", tiling);
                }
                if (m.HasProperty("_MainTex"))
                {
                    m.SetTexture("_MainTex", albedo);
                    m.SetTextureScale("_MainTex", tiling);
                }
            }
            ApplyNormalOnly(m, normal, tiling, bumpScale);
        }

        static void ApplyNormalOnly(Material m, Texture2D normal, Vector2 tiling, float bumpScale)
        {
            if (!m || !normal) return;
            if (m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", normal);
                m.SetTextureScale("_BumpMap", tiling);
            }
            if (m.HasProperty("_BumpScale"))
                m.SetFloat("_BumpScale", bumpScale);
            m.EnableKeyword("_NORMALMAP");
        }

        static void Tint(Material m, Color color, float smoothness, float metallic = -1f)
        {
            if (!m) return;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            m.color = color;
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smoothness);
            if (metallic >= 0f && m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        }

        Material Mat(string name, Color color, float smoothness = 0.24f, float metallic = 0.08f)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Sprites/Default");
            var m = new Material(shader) { name = "Terrain/" + name, color = color };
            Tint(m, color, smoothness, metallic);
            _owned.Add(m);
            return m;
        }

        void BuildTable()
        {
            var half = MapBuilder.Half;
            // Unity Plane is 10×10; scale so the felt covers the 2048 map.
            Box("Felt", _root, Vector3.zero, new Vector3(half * 0.2f, 1f, half * 0.2f), _groundMat, PrimitiveType.Plane);
        }

        void BuildRoads()
        {
            float half = MapBuilder.Half;
            // Three lanes suggested in road/asphalt surface, not simulation geometry.
            Strip("LaneMid", 0f, 0f, 72f, half * 1.7f);
            Strip("LaneWest", -280f, 40f, 56f, half * 1.35f);
            Strip("LaneEast", 280f, -40f, 56f, half * 1.35f);
            Strip("CrossSouth", 0f, -700f, 520f, 48f);
            Strip("CrossNorth", 0f, 700f, 520f, 48f);
            Strip("Spine", 0f, 0f, 48f, 220f);
        }

        void Strip(string name, float x, float z, float width, float length)
        {
            // 统一将道路局部 X 设为路宽、局部 Z 设为路长，使双车辙与路肩沿东西/南北方向均自然对齐且零拉伸
            bool eastWest = width > length;
            float roadW = eastWest ? length : width;
            float roadL = eastWest ? width : length;
            var go = Box(name, _root, new Vector3(x, 0.08f, z), new Vector3(roadW, 0.16f, roadL), _sandMat, PrimitiveType.Cube);
            if (eastWest)
                go.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            ApplyRoadUvTiling(go, Mathf.Max(1f, roadL / 60f));
        }

        void ApplyRoadUvTiling(GameObject go, float lengthRepeats)
        {
            var mf = go.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) return;
            var mesh = Instantiate(mf.sharedMesh);
            mesh.name = go.name + "_RoadMesh";
            var normals = mesh.normals;
            var uvs = mesh.uv;
            for (int i = 0; i < uvs.Length && i < normals.Length; i++)
            {
                if (normals[i].y > 0.5f)
                    uvs[i] = new Vector2(uvs[i].x, uvs[i].y * lengthRepeats);
            }
            mesh.uv = uvs;
            mf.sharedMesh = mesh;
            _ownedMeshes.Add(mesh);
        }

        void BuildPuddles()
        {
            var container = new GameObject("WetPuddles");
            container.transform.SetParent(_root, false);
            _puddleRoot = container.transform;
            for (int i = 0; i < PuddleSpots.Length; i++)
            {
                var (pos, size) = PuddleSpots[i];
                var cluster = new GameObject($"Puddle#{i}");
                cluster.transform.SetParent(_puddleRoot, false);
                cluster.transform.localPosition = new Vector3(pos.x, 0f, pos.y);
                float clusterYaw = ((i & 1) == 0 ? 1f : -1f) * (14f + (i % 4) * 19f);
                cluster.transform.localRotation = Quaternion.Euler(0f, clusterYaw, 0f);

                for (int l = 0; l < PuddleLobes.Length; l++)
                {
                    var (off, sc, rotY) = PuddleLobes[l];
                    float lx = off.x * size.x;
                    float lz = off.y * size.y;
                    float sx = size.x * sc.x;
                    float sz = size.y * sc.y;

                    // 湿润暗泥外沿晕边（略宽、略低，过渡更自然）
                    var rim = Box($"Rim_{l}", cluster.transform,
                        new Vector3(lx, 0.176f, lz),
                        new Vector3(sx * 1.14f, 0.018f, sz * 1.14f),
                        _puddleRimMat, PrimitiveType.Cylinder);
                    rim.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);

                    // 高反光雨滴涟漪积水面
                    var water = Box($"Lobe_{l}", cluster.transform,
                        new Vector3(lx, 0.198f + l * 0.0012f, lz),
                        new Vector3(sx, 0.022f, sz),
                        _puddleMat, PrimitiveType.Cylinder);
                    water.transform.localRotation = Quaternion.Euler(0f, rotY, 0f);
                }
            }
            _puddleRoot.gameObject.SetActive(false);
        }

        void BuildObstacles()
        {
            int i = 0;
            foreach (var (center, size) in MapBuilder.Obstacles)
            {
                bool mountain = size.x >= 160f;
                float sign = (i & 1) == 0 ? 1f : -1f;

                if (mountain)
                {
                    // 保留 Obstacle#{i} 根体以严格满足 PlayMode 契约，并在上方叠构多级阶梯岩脊轮廓
                    float baseH = 11f;
                    Box($"Obstacle#{i}", _root,
                        new Vector3(center.x, baseH * 0.5f, center.y),
                        new Vector3(size.x, baseH, size.y),
                        _mtnMat, PrimitiveType.Cube);

                    var detail = new GameObject($"ObstacleDetail#{i}");
                    detail.transform.SetParent(_root, false);
                    detail.transform.localPosition = new Vector3(center.x, 0f, center.y);

                    Part("RidgeMid", detail.transform,
                        new Vector3(-10f * sign, 14f, 5f * sign),
                        new Vector3(size.x * 0.76f, 16f, size.y * 0.72f),
                        new Vector3(0f, 5f * sign, 0f), _mtnMat);

                    Part("RidgeHigh", detail.transform,
                        new Vector3(-18f * sign, 22f, -4f * sign),
                        new Vector3(size.x * 0.50f, 20f, size.y * 0.48f),
                        new Vector3(0f, -8f * sign, 0f), _mtnCapMat);

                    Part("PeakCrest", detail.transform,
                        new Vector3(-20f * sign, 31f, -6f * sign),
                        new Vector3(size.x * 0.28f, 16f, size.y * 0.26f),
                        new Vector3(0f, 14f * sign, 0f), _mtnCapMat);

                    Part("SubPeak", detail.transform,
                        new Vector3(28f * sign, 18f, 10f * sign),
                        new Vector3(size.x * 0.34f, 18f, size.y * 0.38f),
                        new Vector3(0f, -12f * sign, 0f), _mtnMat);

                    Part("SpurA", detail.transform,
                        new Vector3(44f * sign, 9f, -24f * sign),
                        new Vector3(size.x * 0.24f, 12f, size.y * 0.28f),
                        new Vector3(0f, 18f * sign, 0f), _mtnMat);

                    Part("SpurB", detail.transform,
                        new Vector3(-50f * sign, 8f, 28f * sign),
                        new Vector3(size.x * 0.22f, 11f, size.y * 0.24f),
                        new Vector3(0f, -15f * sign, 0f), _mtnCapMat);
                }
                else
                {
                    // 战损工业废墟：底层碎石混凝土基座保持 Obstacle#{i}，上方叠构多段残垣、厂房残塔与倒塌钢梁
                    float baseH = 4.2f;
                    Box($"Obstacle#{i}", _root,
                        new Vector3(center.x, baseH * 0.5f, center.y),
                        new Vector3(size.x, baseH, size.y),
                        _rubbleMat, PrimitiveType.Cube);

                    var detail = new GameObject($"ObstacleDetail#{i}");
                    detail.transform.SetParent(_root, false);
                    detail.transform.localPosition = new Vector3(center.x, 0f, center.y);

                    float hx = size.x * 0.5f;
                    float hz = size.y * 0.5f;

                    // 主受损厂房转角段
                    Part("HallBlock", detail.transform,
                        new Vector3(-hx * 0.34f * sign, 10.5f, -hz * 0.32f * sign),
                        new Vector3(size.x * 0.44f, 14f, size.y * 0.42f),
                        Vector3.zero, _ruinMat);

                    // 较高断壁塔楼 + 顶部钢铁屋架残框
                    Part("TowerStub", detail.transform,
                        new Vector3(-hx * 0.52f * sign, 14f, hz * 0.44f * sign),
                        new Vector3(size.x * 0.24f, 21f, size.y * 0.24f),
                        Vector3.zero, _ruinMat);
                    Part("TowerCollar", detail.transform,
                        new Vector3(-hx * 0.52f * sign, 24.8f, hz * 0.44f * sign),
                        new Vector3(size.x * 0.26f, 1.4f, size.y * 0.26f),
                        Vector3.zero, _darkSteelMat);

                    // 错落断壁围墙（L 形工业外墙）
                    Part("WallNorth", detail.transform,
                        new Vector3(hx * 0.14f * sign, 9.5f, hz * 0.68f * sign),
                        new Vector3(size.x * 0.58f, 12f, 10f),
                        Vector3.zero, _ruinMat);

                    Part("WallEast", detail.transform,
                        new Vector3(hx * 0.66f * sign, 8.2f, -hz * 0.06f * sign),
                        new Vector3(10f, 9.5f, size.y * 0.64f),
                        Vector3.zero, _ruinMat);

                    Part("WallLow", detail.transform,
                        new Vector3(hx * 0.22f * sign, 6.2f, -hz * 0.64f * sign),
                        new Vector3(size.x * 0.46f, 6.5f, 9f),
                        Vector3.zero, _ruinMat);

                    // 横跨院落的扭曲工业钢梁
                    Part("GirderA", detail.transform,
                        new Vector3(4f * sign, 13.5f, 6f * sign),
                        new Vector3(size.x * 0.52f, 2.2f, 3.2f),
                        new Vector3(0f, 14f * sign, -6f * sign), _darkSteelMat);

                    Part("GirderB", detail.transform,
                        new Vector3(10f * sign, 9.8f, -14f * sign),
                        new Vector3(3.0f, 2.0f, size.y * 0.44f),
                        new Vector3(5f * sign, -10f * sign, 0f), _darkSteelMat);

                    // 塌方碎石堆
                    Part("RubblePileA", detail.transform,
                        new Vector3(hx * 0.26f * sign, 5.8f, hz * 0.20f * sign),
                        new Vector3(size.x * 0.24f, 4.6f, size.y * 0.22f),
                        new Vector3(0f, 24f * sign, 0f), _rubbleMat);

                    Part("RubblePileB", detail.transform,
                        new Vector3(-hx * 0.14f * sign, 5.2f, hz * 0.46f * sign),
                        new Vector3(size.x * 0.20f, 3.6f, size.y * 0.18f),
                        new Vector3(0f, -18f * sign, 0f), _rubbleMat);
                }
                i++;
            }
        }

        void BuildHeadquartersPads()
        {
            for (int id = 0; id < 2; id++)
            {
                var p = MapBuilder.PlayerHq(id);
                var padMat = id == 0 ? _pad0 : _pad1;
                var factionMat = id == 0 ? _blueMat : _redMat;
                float dir = id == 0 ? 1f : -1f;

                // 保持 Pad#{id} 名称与尺寸契约不变
                Box($"Pad#{id}", _root, new Vector3(p.x, 0.12f, p.y), new Vector3(96f, 0.24f, 88f), padMat, PrimitiveType.Cube);
                var apron = Box($"Apron#{id}", _root, new Vector3(p.x, 0.18f, p.y + 36f * dir),
                    new Vector3(48f, 0.2f, 28f), _sandMat, PrimitiveType.Cube);
                ApplyRoadUvTiling(apron, 1f);

                var detail = new GameObject($"PadDetail#{id}");
                detail.transform.SetParent(_root, false);
                detail.transform.localPosition = new Vector3(p.x, 0f, p.y);

                // 重型钢铁护边围框（围绕 96×88 混凝土场坪）
                Box("CurbN", detail.transform, new Vector3(0f, 0.24f,  44.8f), new Vector3(99.6f, 0.48f, 2.2f), _steelMat, PrimitiveType.Cube);
                Box("CurbS", detail.transform, new Vector3(0f, 0.24f, -44.8f), new Vector3(99.6f, 0.48f, 2.2f), _steelMat, PrimitiveType.Cube);
                Box("CurbE", detail.transform, new Vector3( 48.8f, 0.24f, 0f), new Vector3(2.2f, 0.48f, 91.6f), _steelMat, PrimitiveType.Cube);
                Box("CurbW", detail.transform, new Vector3(-48.8f, 0.24f, 0f), new Vector3(2.2f, 0.48f, 91.6f), _steelMat, PrimitiveType.Cube);

                // 停机坪/出兵坪白色与警示黄引导标线
                Box("ApronTrim", detail.transform, new Vector3(0f, 0.29f, 50.4f * dir), new Vector3(50f, 0.08f, 1.8f), _hazardMat, PrimitiveType.Cube);
                Box("ApronSideL", detail.transform, new Vector3(-24.6f, 0.29f, 36f * dir), new Vector3(1.4f, 0.08f, 28f), _darkSteelMat, PrimitiveType.Cube);
                Box("ApronSideR", detail.transform, new Vector3( 24.6f, 0.29f, 36f * dir), new Vector3(1.4f, 0.08f, 28f), _darkSteelMat, PrimitiveType.Cube);
                Box("LandingLineN", detail.transform, new Vector3(0f, 0.26f,  26f), new Vector3(44f, 0.05f, 1.4f), _landingMat, PrimitiveType.Cube);
                Box("LandingLineS", detail.transform, new Vector3(0f, 0.26f, -26f), new Vector3(44f, 0.05f, 1.4f), _landingMat, PrimitiveType.Cube);
                Box("LandingLineE", detail.transform, new Vector3( 32f, 0.26f, 0f), new Vector3(1.4f, 0.05f, 38f), _landingMat, PrimitiveType.Cube);
                Box("LandingLineW", detail.transform, new Vector3(-32f, 0.26f, 0f), new Vector3(1.4f, 0.05f, 38f), _landingMat, PrimitiveType.Cube);

                // 四角阵营角标 + 8 根战术警戒立柱
                float[] xs = { -47.2f, 47.2f };
                float[] zs = { -43.2f, 43.2f };
                for (int cx = 0; cx < 2; cx++)
                {
                    for (int cz = 0; cz < 2; cz++)
                    {
                        float px = xs[cx];
                        float pz = zs[cz];
                        float sx = px < 0f ? 1f : -1f;
                        float sz = pz < 0f ? 1f : -1f;
                        Box($"CornerH_{cx}_{cz}", detail.transform, new Vector3(px + sx * 6f, 0.28f, pz), new Vector3(12f, 0.10f, 2.2f), factionMat, PrimitiveType.Cube);
                        Box($"CornerV_{cx}_{cz}", detail.transform, new Vector3(px, 0.28f, pz + sz * 6f), new Vector3(2.2f, 0.10f, 12f), factionMat, PrimitiveType.Cube);
                        BuildPerimeterPost(detail.transform, $"PostCorner_{cx}_{cz}", new Vector3(px, 0f, pz), factionMat);
                    }
                }
                BuildPerimeterPost(detail.transform, "PostMidE", new Vector3( 48.2f, 0f, 0f), _hazardMat);
                BuildPerimeterPost(detail.transform, "PostMidW", new Vector3(-48.2f, 0f, 0f), _hazardMat);
                BuildPerimeterPost(detail.transform, "PostBackL", new Vector3(-22f, 0f, -44.2f * dir), _hazardMat);
                BuildPerimeterPost(detail.transform, "PostBackR", new Vector3( 22f, 0f, -44.2f * dir), _hazardMat);
            }
        }

        void BuildPerimeterPost(Transform parent, string name, Vector3 pos, Material capMat)
        {
            Box(name + "_Base", parent, new Vector3(pos.x, 1.3f, pos.z), new Vector3(1.6f, 2.6f, 1.6f), _darkSteelMat, PrimitiveType.Cylinder);
            Box(name + "_Cap", parent, new Vector3(pos.x, 2.95f, pos.z), new Vector3(1.9f, 0.8f, 1.9f), capMat, PrimitiveType.Cube);
        }

        void BuildRim()
        {
            float h = MapBuilder.Half;
            float wall = 18f;
            Box("RimN", _root, new Vector3(0f, wall * 0.5f, h), new Vector3(h * 2f + 24f, wall, 16f), _rimMat, PrimitiveType.Cube);
            Box("RimS", _root, new Vector3(0f, wall * 0.5f, -h), new Vector3(h * 2f + 24f, wall, 16f), _rimMat, PrimitiveType.Cube);
            Box("RimE", _root, new Vector3(h, wall * 0.5f, 0f), new Vector3(16f, wall, h * 2f), _rimMat, PrimitiveType.Cube);
            Box("RimW", _root, new Vector3(-h, wall * 0.5f, 0f), new Vector3(16f, wall, h * 2f), _rimMat, PrimitiveType.Cube);
        }

        void BuildRainEmitter()
        {
            var go = new GameObject("WeatherRain");
            go.transform.SetParent(_root, false);
            go.transform.localPosition = new Vector3(0f, 180f, 0f);
            go.transform.localRotation = Quaternion.Euler(102f, -18f, 0f);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.maxParticles = 320;
            main.startLifetime = 1.05f;
            main.startSpeed = 240f;
            main.startSize = 0.9f;
            main.startColor = new Color(0.76f, 0.86f, 0.96f, 0.42f);
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = ps.emission;
            emission.rateOverTime = 0f;

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(520f, 380f, 10f);

            var rend = go.GetComponent<ParticleSystemRenderer>();
            if (rend != null)
            {
                rend.renderMode = ParticleSystemRenderMode.Stretch;
                rend.lengthScale = 6.5f;
                rend.velocityScale = 0.04f;
                var shader = Shader.Find("Universal Render Pipeline/Unlit")
                             ?? Shader.Find("Sprites/Default");
                if (shader != null)
                {
                    _rainMat = new Material(shader) { name = "Terrain/RainStreak" };
                    Tint(_rainMat, new Color(0.78f, 0.88f, 0.98f, 0.45f), 0f);
                    _owned.Add(_rainMat);
                    rend.sharedMaterial = _rainMat;
                }
            }

            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            _rainFx = ps;
        }

        // ------------------------------------------------------------ 运行时 URP 后处理卷（反射零编译耦合）

        void BuildPostProcessing()
        {
            try
            {
                var volumeType = Type.GetType("UnityEngine.Rendering.Volume, Unity.RenderPipelines.Core.Runtime");
                var profileType = Type.GetType("UnityEngine.Rendering.VolumeProfile, Unity.RenderPipelines.Core.Runtime");
                if (volumeType == null || profileType == null) return;

                var go = new GameObject("PostProcessVolume");
                go.transform.SetParent(_root, false);
                var vol = go.AddComponent(volumeType);
                if (!vol) return;

                SetPropOrField(vol, "isGlobal", true);
                SetPropOrField(vol, "priority", 10f);
                SetPropOrField(vol, "weight", 1f);

                _postVolumeProfile = ScriptableObject.CreateInstance(profileType);
                if (!_postVolumeProfile) return;
                _postVolumeProfile.name = "Terrain/RuntimePostProfile";

                var addMethod = profileType.GetMethod("Add", new[] { typeof(Type), typeof(bool) });
                if (addMethod != null)
                {
                    var bloomType = Type.GetType("UnityEngine.Rendering.Universal.Bloom, Unity.RenderPipelines.Universal.Runtime");
                    if (bloomType != null)
                    {
                        _bloomComponent = addMethod.Invoke(_postVolumeProfile, new object[] { bloomType, true });
                        if (_bloomComponent is ScriptableObject so) _ownedVolumeComponents.Add(so);
                        SetVolumeParam(_bloomComponent, "threshold", 0.90f);
                        SetVolumeParam(_bloomComponent, "intensity", 0.45f);
                        SetVolumeParam(_bloomComponent, "scatter", 0.65f);
                        SetVolumeParam(_bloomComponent, "clamp", 16f);
                    }

                    var toneType = Type.GetType("UnityEngine.Rendering.Universal.Tonemapping, Unity.RenderPipelines.Universal.Runtime");
                    var toneModeType = Type.GetType("UnityEngine.Rendering.Universal.TonemappingMode, Unity.RenderPipelines.Universal.Runtime");
                    if (toneType != null && toneModeType != null)
                    {
                        var tone = addMethod.Invoke(_postVolumeProfile, new object[] { toneType, true });
                        if (tone is ScriptableObject so) _ownedVolumeComponents.Add(so);
                        SetVolumeParam(tone, "mode", Enum.Parse(toneModeType, "ACES"));
                    }

                    var vigType = Type.GetType("UnityEngine.Rendering.Universal.Vignette, Unity.RenderPipelines.Universal.Runtime");
                    if (vigType != null)
                    {
                        _vignetteComponent = addMethod.Invoke(_postVolumeProfile, new object[] { vigType, true });
                        if (_vignetteComponent is ScriptableObject so) _ownedVolumeComponents.Add(so);
                        SetVolumeParam(_vignetteComponent, "color", new Color(0.03f, 0.04f, 0.06f, 1f));
                        SetVolumeParam(_vignetteComponent, "intensity", 0.16f);
                        SetVolumeParam(_vignetteComponent, "smoothness", 0.42f);
                    }
                }

                SetPropOrField(vol, "profile", _postVolumeProfile);
            }
            catch
            {
                // 无 URP Volume 运行时（如极简无头测试环境）安全跳过，不中断地形渲染
            }
        }

        void UpdatePostProcessingForWeather()
        {
            if (_bloomComponent == null && _vignetteComponent == null) return;
            float bloomIntensity = _weather.Id switch
            {
                "storm_thunder" => 0.68f,
                "dusk_ember" => 0.56f,
                "overcast_drizzle" => 0.50f,
                _ => 0.42f,
            };
            float vignetteIntensity = _weather.Id switch
            {
                "storm_thunder" => 0.24f,
                "dusk_ember" => 0.20f,
                "overcast_drizzle" => 0.18f,
                _ => 0.14f,
            };
            SetVolumeParam(_bloomComponent, "intensity", bloomIntensity);
            SetVolumeParam(_vignetteComponent, "intensity", vignetteIntensity);
        }

        void EnsureCameraPostProcessing(Camera cam)
        {
            if (!cam || cam == _postConfiguredCam) return;
            _postConfiguredCam = cam;
            cam.allowHDR = true;
            try
            {
                var uacdType = Type.GetType("UnityEngine.Rendering.Universal.UniversalAdditionalCameraData, Unity.RenderPipelines.Universal.Runtime");
                if (uacdType == null) return;
                var data = cam.GetComponent(uacdType);
                if (!data) data = cam.gameObject.AddComponent(uacdType);
                if (data)
                    SetPropOrField(data, "renderPostProcessing", true);
            }
            catch
            {
                // 安全兜底
            }
        }

        static void SetPropOrField(object target, string memberName, object value)
        {
            if (target == null) return;
            var t = target.GetType();
            var prop = t.GetProperty(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (prop != null && prop.CanWrite)
            {
                prop.SetValue(target, value);
                return;
            }
            var field = t.GetField(memberName, BindingFlags.Public | BindingFlags.Instance);
            if (field != null)
                field.SetValue(target, value);
        }

        static void SetVolumeParam(object component, string paramFieldName, object value)
        {
            if (component == null) return;
            var field = component.GetType().GetField(paramFieldName, BindingFlags.Public | BindingFlags.Instance);
            if (field == null) return;
            var param = field.GetValue(component);
            if (param == null) return;
            SetPropOrField(param, "overrideState", true);
            SetPropOrField(param, "value", value);
        }

        public void ApplyMap(string mapId)
        {
            var map = MapWeatherCatalog.GetMap(mapId);
            ActiveMapId = map.MapId;
            BattleView.ActiveMapId = map.MapId;
            ApplyWeather(map.DefaultWeatherId);
        }

        public void ApplyWeather(string weatherId)
        {
            _weather = MapWeatherCatalog.GetWeather(weatherId);
            ActiveWeatherId = _weather.Id;
            BattleView.ActiveWeatherId = _weather.Id;

            float roadSmooth = _weather.RainIntensity > 0.05f
                ? Mathf.Clamp01(_weather.SurfaceSmoothness * 1.08f)
                : _weather.SurfaceSmoothness * 0.90f;

            Tint(_groundMat, _weather.GroundTint, _weather.SurfaceSmoothness, 0.06f);
            Tint(_sandMat, RoadTone(_weather), roadSmooth, 0.08f);
            Tint(_mtnMat, _weather.MountainTint, _weather.SurfaceSmoothness * 0.72f, 0.06f);
            Tint(_mtnCapMat, MountainCapTone(_weather.MountainTint), _weather.SurfaceSmoothness * 0.65f, 0.05f);
            Tint(_ruinMat, _weather.RuinTint, _weather.SurfaceSmoothness * 0.82f, 0.12f);
            Tint(_rubbleMat, RubbleTone(_weather.RuinTint), _weather.SurfaceSmoothness * 0.76f, 0.08f);
            Tint(_rimMat, _weather.RimTint, 0.28f, 0.26f);
            Tint(_pad0, _weather.PadBlue, _weather.SurfaceSmoothness + 0.02f, 0.08f);
            Tint(_pad1, _weather.PadRed, _weather.SurfaceSmoothness + 0.02f, 0.08f);
            Tint(_puddleMat, PuddleTone(_weather.PuddleTint), Mathf.Clamp01(_weather.PuddleSmoothness + 0.04f), 0.58f);
            Tint(_puddleRimMat, PuddleRimTone(_weather.GroundTint), Mathf.Clamp01(_weather.SurfaceSmoothness + 0.22f), 0.18f);

            if (_puddleRoot)
                _puddleRoot.gameObject.SetActive(_weather.RainIntensity > 0.05f);

            EnsureSunLight();
            if (_sunLight)
            {
                _sunLight.color = _weather.SunColor;
                _sunLight.intensity = _weather.SunIntensity;
                // 斜视角预设把太阳偏航整体旋转，保持主光在屏幕左上（CameraProjection.SunYawOffset；旧投影为 0）
                var sun = _weather.SunEuler;
                _sunLight.transform.rotation = Quaternion.Euler(sun.x, sun.y + CameraProjection.Active.SunYawOffset, sun.z);
                _sunLight.shadows = LightShadows.Soft;
                _sunLight.shadowStrength = 0.78f;
            }

            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = _weather.AmbientSky;
            RenderSettings.ambientEquatorColor = _weather.AmbientEquator;
            RenderSettings.ambientGroundColor = _weather.AmbientGround;
            RenderSettings.fog = _weather.FogDensity > 0f;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = _weather.FogColor;
            RenderSettings.fogDensity = _weather.FogDensity;

            var cam = Camera.main;
            if (cam)
            {
                cam.backgroundColor = _weather.CameraBg;
                EnsureCameraPostProcessing(cam);
            }

            UpdatePostProcessingForWeather();
            ApplyCaptureStyleVisual();
            if (_classicEnv != null)
            {
                if (_puddleRoot) _puddleRoot.gameObject.SetActive(false);
                ApplyClassicEnvironmentLighting();
            }

            if (_rainFx)
            {
                var emission = _rainFx.emission;
                if (_weather.RainIntensity > 0.05f)
                {
                    emission.rateOverTime = 240f * _weather.RainIntensity;
                    if (!_rainFx.isPlaying) _rainFx.Play();
                }
                else
                {
                    emission.rateOverTime = 0f;
                    if (_rainFx.isPlaying) _rainFx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }

        void EnsureSunLight()
        {
            if (_sunLight) return;
            foreach (var l in FindObjectsOfType<Light>())
            {
                if (l && l.type == LightType.Directional) { _sunLight = l; return; }
            }
        }

        // Visual comparison presets (0 baseline / 1 classic HD / 2 perspective / 3 cinematic / 4 HD-2D slice).
        // Purely presentational: never touches the deterministic simulation.
        void ApplyCaptureStyleVisual()
        {
            int style = GlobalFire.Runtime.GameBootstrap.CaptureStyle;
            if (style <= 0) return;

            if (style == 1)
            {
                // Classic HD: brighter, cleaner READ-2 daytime with a touch more specular pop.
                if (_sunLight) { _sunLight.intensity *= 1.12f; _sunLight.shadows = LightShadows.Soft; }
                Tint(_groundMat, _weather.GroundTint * 1.10f, 0.30f, 0.06f);
                Tint(_sandMat, RoadTone(_weather) * 1.08f, 0.34f, 0.08f);
                return;
            }

            // Perspective styles: enable real-time soft shadows and tuned Bloom/Vignette grading.
            if (_sunLight)
            {
                _sunLight.shadows = LightShadows.Soft;
                _sunLight.shadowStrength = style == 3 ? 0.92f : style == 4 ? 0.86f : 0.80f;
                _sunLight.intensity *= style == 3 ? 1.06f : style == 4 ? 1.05f : 1.02f;
            }
            if (style == 4)
            {
                bool storm = _weather.Id == "storm_thunder";
                SetVolumeParam(_bloomComponent, "threshold", storm ? 0.76f : 0.82f);
                SetVolumeParam(_bloomComponent, "intensity", storm ? 0.70f : 0.54f);
                SetVolumeParam(_vignetteComponent, "intensity", storm ? 0.24f : 0.16f);
                return;
            }
            SetVolumeParam(_bloomComponent, "threshold", style == 3 ? 0.72f : 0.84f);
            SetVolumeParam(_bloomComponent, "intensity", style == 3 ? 0.82f : 0.62f);
            SetVolumeParam(_vignetteComponent, "intensity", style == 3 ? 0.30f : 0.22f);
            if (style == 3)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.ExponentialSquared;
                RenderSettings.fogDensity = Mathf.Max(RenderSettings.fogDensity, 0.00042f);
                Tint(_groundMat, _weather.GroundTint * 1.16f, 0.52f, 0.10f);
            }
        }

        void StepWeatherFx()
        {
            var cam = Camera.main;
            if (cam) EnsureCameraPostProcessing(cam);

            if (_weather.RainIntensity > 0.05f)
            {
                if (_rainFx && cam)
                {
                    var p = cam.transform.position;
                    _rainFx.transform.position = new Vector3(p.x, 180f, p.z + 80f);
                }

                // 湿润水洼雨滴涟漪法线微动
                if (_puddleMat && _puddleMat.HasProperty("_BumpMap"))
                {
                    _rippleClock += Time.unscaledDeltaTime * (0.08f + _weather.RainIntensity * 0.06f);
                    _puddleMat.SetTextureOffset("_BumpMap", new Vector2(_rippleClock * 0.35f, _rippleClock * 0.22f));
                }
            }

            if (_weather.LightningStrength > 0.01f)
            {
                _stormClock += Time.unscaledDeltaTime;
                // 确定性双频雷电脉冲（纯三角函数波形，严格符合确定性架构门禁）
                float wave = Mathf.Sin(_stormClock * 0.91f) * Mathf.Sin(_stormClock * 2.37f + 0.7f);
                float flash = wave > 0.92f ? Mathf.InverseLerp(0.92f, 1.0f, wave) * _weather.LightningStrength : 0f;
                EnsureSunLight();
                if (_sunLight)
                {
                    _sunLight.color = Color.Lerp(_weather.SunColor, LightningBlue, flash * 0.85f);
                    _sunLight.intensity = _weather.SunIntensity + flash * 1.45f;
                }
                RenderSettings.ambientSkyColor = Color.Lerp(_weather.AmbientSky, LightningBlue, flash * 0.55f);
            }
        }

        void LateUpdate()
        {
            if (!string.IsNullOrEmpty(BattleView.ActiveWeatherId) && BattleView.ActiveWeatherId != ActiveWeatherId)
                ApplyWeather(BattleView.ActiveWeatherId);

            StepWeatherFx();
            StepClassicWater();

            var f = BattleView.Frame;
            if (f == null || _classicEnv != null) return;
            foreach (var p in f.Points)
            {
                if (!_markers.TryGetValue(p.Id, out var m))
                {
                    m = MakeMarker(p);
                    _markers[p.Id] = m;
                }
                m.Root.position = new Vector3(p.Position.x, 0f, p.Position.y);
                var owner = p.OwnerId < 0 ? _neutralMat : p.OwnerId == 0 ? _blueMat : _redMat;
                if (p.ContestedBy >= 0) owner = _goldMat;
                if (m.Flag) m.Flag.sharedMaterial = owner;
                if (m.Glow) m.Glow.sharedMaterial = owner;
            }
        }

        Marker MakeMarker(PointView p)
        {
            var go = new GameObject($"Point#{p.Id}:{p.Kind}");
            go.transform.SetParent(_root, false);
            Renderer flag = null, glow = null;
            switch (p.Kind)
            {
                case StructureKind.OilRig:
                    Box("Base", go.transform, new Vector3(0f, 4f, 0f), new Vector3(22f, 8f, 22f), _oilMat, PrimitiveType.Cube);
                    Box("Derrick", go.transform, new Vector3(0f, 18f, 0f), new Vector3(4f, 22f, 4f), _steelMat, PrimitiveType.Cube);
                    glow = Box("Flame", go.transform, new Vector3(0f, 31f, 0f), new Vector3(3.4f, 6f, 3.4f), _goldMat, PrimitiveType.Cube).GetComponent<Renderer>();
                    break;
                case StructureKind.Expansion:
                    Box("Pit", go.transform, new Vector3(0f, 2.2f, 0f), new Vector3(20f, 4.4f, 16f), _oreMat, PrimitiveType.Cube);
                    Box("Heap", go.transform, new Vector3(6f, 5f, 0f), new Vector3(8f, 6f, 8f), _oreMat, PrimitiveType.Cube);
                    glow = Box("Mark", go.transform, new Vector3(-6f, 7f, 0f), new Vector3(3f, 8f, 3f), _neutralMat, PrimitiveType.Cylinder).GetComponent<Renderer>();
                    break;
                case StructureKind.Beacon:
                    Box("Plinth", go.transform, new Vector3(0f, 3f, 0f), new Vector3(10f, 6f, 10f), _steelMat, PrimitiveType.Cube);
                    var pole = Box("Pole", go.transform, new Vector3(0f, 16f, 0f), new Vector3(1.8f, 16f, 1.8f), _steelMat, PrimitiveType.Cylinder);
                    var banner = Box("Flag", go.transform, new Vector3(5f, 26f, 0f), new Vector3(10f, 6f, 0.7f), _neutralMat, PrimitiveType.Cube);
                    flag = banner.GetComponent<Renderer>();
                    glow = pole.GetComponent<Renderer>();
                    break;
                default:
                    Box("Stub", go.transform, new Vector3(0f, 6f, 0f), new Vector3(8f, 12f, 8f), _neutralMat, PrimitiveType.Cube);
                    break;
            }
            return new Marker { Root = go.transform, Flag = flag, Glow = glow, Kind = p.Kind };
        }

        // ---------------- GF-P1-18 · classic_ra2 地图舞台：maps.json 地形分区（泥地混合 / 岸线 + 水体 / 悬崖）与矿区晶簇 ----------------
        // 纯表现：只读 MapDef（数据），不触碰确定性逻辑；晶簇朝向用整数哈希，不使用随机数。

        public enum ClassicStageKind { DirtEdge, DirtBlend, Dirt, Shore, Water, Cliff, CliffCap, Ore, Gem }

        public struct ClassicStagePiece
        {
            public ClassicStageKind Kind;
            public Vector3 Position;
            public Vector3 Scale;
            public float Yaw;
        }

        static readonly Color ClassicDirt = new Color32(128, 100, 68, 255);
        static readonly Color ClassicShore = new Color32(192, 174, 128, 255);
        static readonly Color ClassicWater = new Color32(34, 92, 136, 255);
        static readonly Color ClassicGem = new Color32(112, 206, 236, 255);

        Transform _classicRoot;
        ClassicEnvironment _classicEnv;
        /// <summary>经典模式 Poly Haven 环境（地表混合 / 水面 / 3D 悬崖 / 装饰 / 晶簇）是否已启用；资源缺失时为 false 并回退旧舞台。</summary>
        public bool ClassicEnvironmentActive => _classicEnv != null;
        public ClassicEnvironment ClassicEnv => _classicEnv;
        Material _classicDirtMat, _classicDirtBlendMat, _classicDirtEdgeMat, _classicShoreMat, _classicWaterMat, _classicOreMat, _classicGemMat;
        float _waterClock;

        public string ClassicMapId { get; private set; }

        /// <summary>经典地图舞台布局（纯函数，便于 EditMode 测试）：每个地形分区 / 矿格对应的几何片。</summary>
        public static void LayoutClassicStage(MapDef map, List<ClassicStagePiece> pieces)
        {
            pieces.Clear();
            if (map == null) return;
            if (map.terrain != null)
            {
                foreach (var r in map.terrain)
                {
                    if (r == null) continue;
                    var c = new Vector3(r.x, 0f, r.y);
                    switch (r.type)
                    {
                        case "water":
                            // 浅色沙质岸线略大一圈，水面在其上，形成岸线过渡
                            pieces.Add(Piece(ClassicStageKind.Shore, c + Vector3.up * 0.23f, new Vector3(r.w * 1.16f, 0.012f, r.h * 1.16f)));
                            pieces.Add(Piece(ClassicStageKind.Water, c + Vector3.up * 0.25f, new Vector3(r.w, 0.012f, r.h)));
                            break;
                        case "cliff":
                            pieces.Add(Piece(ClassicStageKind.Cliff, c + Vector3.up * 13f, new Vector3(r.w, 26f, r.h)));
                            pieces.Add(Piece(ClassicStageKind.CliffCap, c + Vector3.up * 28f, new Vector3(r.w * 0.78f, 6f, r.h * 0.78f)));
                            break;
                        default:
                            // 泥地：外圈 → 中圈 → 内圈三层由草地色渐变到泥地色，模拟地形混合
                            pieces.Add(Piece(ClassicStageKind.DirtEdge, c + Vector3.up * 0.200f, new Vector3(r.w * 1.32f, 0.01f, r.h * 1.32f)));
                            pieces.Add(Piece(ClassicStageKind.DirtBlend, c + Vector3.up * 0.205f, new Vector3(r.w * 1.16f, 0.01f, r.h * 1.16f)));
                            pieces.Add(Piece(ClassicStageKind.Dirt, c + Vector3.up * 0.210f, new Vector3(r.w, 0.01f, r.h)));
                            break;
                    }
                }
            }
            if (map.orePatches == null) return;
            for (int i = 0; i < map.orePatches.Length; i++)
            {
                var p = map.orePatches[i];
                if (p == null) continue;
                var kind = p.gem ? ClassicStageKind.Gem : ClassicStageKind.Ore;
                // 与逻辑 MapBuilder.AddOrePatch 相同的矿格中心：(2r+1)² 格，间距 oreSpacing
                for (int dy = -p.radius; dy <= p.radius; dy++)
                    for (int dx = -p.radius; dx <= p.radius; dx++)
                    {
                        var cell = new Vector3(p.x + dx * map.oreSpacing, 0f, p.y + dy * map.oreSpacing);
                        int h = (dx * 73 + dy * 151 + i * 37) & 0x7fffffff;
                        float yaw = h % 90;
                        pieces.Add(Piece(kind, cell + Vector3.up * 2.1f, new Vector3(3.0f, 4.2f, 3.0f), yaw));
                        pieces.Add(Piece(kind, cell + new Vector3(1.8f, 1.4f, 1.2f), new Vector3(2.0f, 2.8f, 2.0f), yaw + 35f));
                    }
            }
        }

        static ClassicStagePiece Piece(ClassicStageKind kind, Vector3 pos, Vector3 scale, float yaw = 0f) =>
            new ClassicStagePiece { Kind = kind, Position = pos, Scale = scale, Yaw = yaw };

        /// <summary>classic_ra2：按 maps.json 构建地图舞台（泥地混合、岸线 + 波光水面、悬崖、矿/宝石晶簇），并启用日光实时软阴影。</summary>
        public void ApplyClassicTerrain(MapDef map)
        {
            if (map == null || _root == null) return;
            if (_classicRoot)
            {
                if (Application.isPlaying) Destroy(_classicRoot.gameObject);
                else DestroyImmediate(_classicRoot.gameObject);
            }
            EnsureClassicMats();
            var go = new GameObject($"ClassicTerrain:{map.id}");
            go.transform.SetParent(_root, false);
            _classicRoot = go.transform;
            ClassicMapId = map.id;

            _classicEnv?.Dispose();
            _classicEnv = ClassicEnvironment.TryBuild(map, _classicRoot, _textures.PuddleRippleNormal);
            if (_classicEnv != null)
            {
                HideOriginalModeStage();
                ApplyClassicEnvironmentLighting();
                if (Array.IndexOf(Environment.GetCommandLineArgs(), "-gfenvcam") >= 0 && !GetComponent<EnvReviewCamera>())
                    gameObject.AddComponent<EnvReviewCamera>();
                return;
            }

            var pieces = new List<ClassicStagePiece>(256);
            LayoutClassicStage(map, pieces);
            for (int i = 0; i < pieces.Count; i++)
            {
                var p = pieces[i];
                bool flat = p.Kind == ClassicStageKind.DirtEdge || p.Kind == ClassicStageKind.DirtBlend || p.Kind == ClassicStageKind.Dirt
                            || p.Kind == ClassicStageKind.Shore || p.Kind == ClassicStageKind.Water;
                var piece = Box($"{p.Kind}#{i}", _classicRoot, p.Position, p.Scale, ClassicMat(p.Kind),
                    flat ? PrimitiveType.Cylinder : PrimitiveType.Cube);
                if (p.Yaw != 0f) piece.transform.localRotation = Quaternion.Euler(0f, p.Yaw, 0f);
                if (flat) piece.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }

            // Style A 明快日光：主光实时软阴影，单位 / 建筑 / 悬崖贴地投影
            EnsureSunLight();
            if (_sunLight)
            {
                _sunLight.shadows = LightShadows.Soft;
                _sunLight.shadowStrength = Mathf.Max(_sunLight.shadowStrength, 0.78f);
            }
        }

        /// <summary>经典模式不显示原创模式的桌面舞台（毛毡地面、三路道路、HQ 停机坪、围墙、旧障碍体块、积水洼、据点标记）。</summary>
        void HideOriginalModeStage()
        {
            for (int i = 0; i < _root.childCount; i++)
            {
                var c = _root.GetChild(i);
                if (c == _classicRoot || c.name == "WeatherRain" || c.name == "PostProcessVolume") continue;
                c.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// 经典模式晴天光照：暖色主光 + 由 Poly Haven HDRI（kloofendal_48d_partly_cloudy_puresky）余弦积分得到的三色环境光
        /// （tools/art/blender/env/gf_env_sky.py → art/environment/sky_ambient.json），环境专用调色参数，轻微色彩分级。
        /// 雨天 / 雷暴等天气保持天气预设本身的光照。
        /// </summary>
        void ApplyClassicEnvironmentLighting()
        {
            // x 饱和度增量, y 亮部暖色, z 暗部冷色, w 对比度增量（只作用于环境着色器，单位保持原色以便跳出地面）
            Shader.SetGlobalVector("_GFEnvGrade", new Vector4(-0.06f, 0.60f, 0.70f, 0.10f));
            if (_classicEnv == null || _weather.RainIntensity > 0.05f) return;
            EnsureSunLight();
            if (_sunLight)
            {
                _sunLight.color = new Color(1.0f, 0.93f, 0.80f);
                _sunLight.intensity = 1.32f;
                _sunLight.shadows = LightShadows.Soft;
                _sunLight.shadowStrength = 0.80f;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            // HDRI 积分（归一化）：sky (0.884, 0.927, 1.000) / equator (0.247, 0.278, 0.360) / ground (0.314, 0.366, 0.217)
            RenderSettings.ambientSkyColor = new Color(0.884f, 0.927f, 1.000f) * 0.62f;
            RenderSettings.ambientEquatorColor = new Color(0.247f, 0.278f, 0.360f) * 1.45f;
            RenderSettings.ambientGroundColor = new Color(0.314f, 0.366f, 0.217f) * 0.85f;
            RenderSettings.fog = false;
            ApplyClassicColorGrade();
        }

        object _colorAdjust;

        void ApplyClassicColorGrade()
        {
            if (!_postVolumeProfile) return;
            try
            {
                if (_colorAdjust == null)
                {
                    var caType = Type.GetType("UnityEngine.Rendering.Universal.ColorAdjustments, Unity.RenderPipelines.Universal.Runtime");
                    var addMethod = _postVolumeProfile.GetType().GetMethod("Add", new[] { typeof(Type), typeof(bool) });
                    if (caType == null || addMethod == null) return;
                    _colorAdjust = addMethod.Invoke(_postVolumeProfile, new object[] { caType, true });
                    if (_colorAdjust is ScriptableObject so) _ownedVolumeComponents.Add(so);
                }
                SetVolumeParam(_colorAdjust, "postExposure", 0.06f);
                SetVolumeParam(_colorAdjust, "contrast", 10f);
                SetVolumeParam(_colorAdjust, "saturation", 6f);
                SetVolumeParam(_vignetteComponent, "intensity", 0.20f);
            }
            catch (Exception)
            {
                // 无 URP Volume 运行时安全跳过
            }
        }

        Material ClassicMat(ClassicStageKind kind) => kind switch
        {
            ClassicStageKind.DirtEdge => _classicDirtEdgeMat,
            ClassicStageKind.DirtBlend => _classicDirtBlendMat,
            ClassicStageKind.Dirt => _classicDirtMat,
            ClassicStageKind.Shore => _classicShoreMat,
            ClassicStageKind.Water => _classicWaterMat,
            ClassicStageKind.Cliff => _mtnMat,
            ClassicStageKind.CliffCap => _mtnCapMat,
            ClassicStageKind.Gem => _classicGemMat,
            _ => _classicOreMat,
        };

        void EnsureClassicMats()
        {
            if (_classicDirtMat) return;
            var ground = _weather.GroundTint;
            _classicDirtMat = Mat("ClassicDirt", ClassicDirt, 0.18f, 0.04f);
            ApplyPbr(_classicDirtMat, _textures.GrassDirtAlbedo, _textures.GrassDirtNormal, new Vector2(3f, 3f), 0.85f);
            _classicDirtBlendMat = Mat("ClassicDirtBlend", Color.Lerp(ground, ClassicDirt, 0.62f), 0.20f, 0.05f);
            ApplyPbr(_classicDirtBlendMat, _textures.GrassDirtAlbedo, _textures.GrassDirtNormal, new Vector2(3f, 3f), 0.72f);
            _classicDirtEdgeMat = Mat("ClassicDirtEdge", Color.Lerp(ground, ClassicDirt, 0.30f), 0.22f, 0.05f);
            ApplyPbr(_classicDirtEdgeMat, _textures.GrassDirtAlbedo, _textures.GrassDirtNormal, new Vector2(3f, 3f), 0.62f);
            _classicShoreMat = Mat("ClassicShore", ClassicShore, 0.34f, 0.06f);
            ApplyPbr(_classicShoreMat, _textures.GrassDirtAlbedo, _textures.GrassDirtNormal, new Vector2(2f, 2f), 0.55f);
            // 水面：高光滑度 + 涟漪法线，LateUpdate 中滚动法线并脉动光滑度形成波光
            _classicWaterMat = Mat("ClassicWater", ClassicWater, 0.92f, 0.22f);
            ApplyNormalOnly(_classicWaterMat, _textures.PuddleRippleNormal, new Vector2(6f, 6f), 0.42f);
            _classicOreMat = Mat("ClassicOre", Ore, 0.62f, 0.48f);
            Glow(_classicOreMat, Ore * 0.32f);
            _classicGemMat = Mat("ClassicGem", ClassicGem, 0.86f, 0.30f);
            Glow(_classicGemMat, ClassicGem * 0.45f);
        }

        static void Glow(Material m, Color emission)
        {
            if (!m || !m.HasProperty("_EmissionColor")) return;
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emission);
        }

        void StepClassicWater()
        {
            _classicEnv?.Step(Time.unscaledDeltaTime);
            if (!_classicWaterMat) return;
            _waterClock += Mathf.Min(Time.unscaledDeltaTime, 0.1f);
            var offset = new Vector2(_waterClock * 0.021f, _waterClock * 0.013f);
            if (_classicWaterMat.HasProperty("_BaseMap")) _classicWaterMat.SetTextureOffset("_BaseMap", offset);
            if (_classicWaterMat.HasProperty("_BumpMap")) _classicWaterMat.SetTextureOffset("_BumpMap", offset);
            if (_classicWaterMat.HasProperty("_Smoothness"))
                _classicWaterMat.SetFloat("_Smoothness", 0.86f + 0.10f * (0.5f + 0.5f * Mathf.Sin(_waterClock * 1.7f)));
        }

        static GameObject Part(string name, Transform parent, Vector3 pos, Vector3 scale, Vector3 euler, Material mat)
        {
            var go = Box(name, parent, pos, scale, mat, PrimitiveType.Cube);
            if (euler != Vector3.zero)
                go.transform.localRotation = Quaternion.Euler(euler);
            return go;
        }

        static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 scale, Material mat, PrimitiveType kind)
        {
            var go = GameObject.CreatePrimitive(kind);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localScale = scale;
            var col = go.GetComponent<Collider>();
            if (col) Destroy(col);
            go.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        void OnDestroy()
        {
            _classicEnv?.Dispose();
            _classicEnv = null;
            _textures?.Dispose();
            _textures = null;

            for (int i = 0; i < _ownedMeshes.Count; i++)
                if (_ownedMeshes[i]) Destroy(_ownedMeshes[i]);
            _ownedMeshes.Clear();

            for (int i = 0; i < _ownedVolumeComponents.Count; i++)
                if (_ownedVolumeComponents[i]) Destroy(_ownedVolumeComponents[i]);
            _ownedVolumeComponents.Clear();

            if (_postVolumeProfile)
            {
                Destroy(_postVolumeProfile);
                _postVolumeProfile = null;
            }

            for (int i = 0; i < _owned.Count; i++)
                if (_owned[i]) Destroy(_owned[i]);
            _owned.Clear();
        }
    }
}
