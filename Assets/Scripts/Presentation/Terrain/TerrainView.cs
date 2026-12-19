using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Economy;

namespace GlobalFire.Presentation
{
    // Tactical-table terrain. Reads PointView only; obstacle boxes come from MapBuilder.Obstacles
    // as visual silhouettes and do not change navigation or economy.
    [DefaultExecutionOrder(10)]
    public sealed class TerrainView : MonoBehaviour
    {
        static readonly Color GroundTint = new Color32(88, 102, 84, 255);
        static readonly Color SandTint = new Color32(196, 168, 112, 255);
        static readonly Color MountainTint = new Color32(62, 70, 64, 255);
        static readonly Color RuinTint = new Color32(92, 86, 74, 255);
        static readonly Color RimTint = new Color32(36, 42, 38, 255);
        static readonly Color PadBlue = new Color32(48, 78, 92, 255);
        static readonly Color PadRed = new Color32(92, 54, 48, 255);
        static readonly Color Neutral = new Color32(120, 118, 104, 255);
        static readonly Color Blue = new Color32(85, 191, 255, 255);
        static readonly Color Red = new Color32(255, 113, 84, 255);
        static readonly Color Gold = new Color32(255, 196, 81, 255);
        static readonly Color Oil = new Color32(42, 48, 52, 255);
        static readonly Color Ore = new Color32(154, 132, 86, 255);

        Transform _root;
        readonly List<Material> _owned = new();
        readonly Dictionary<int, Marker> _markers = new();
        Material _groundMat, _sandMat, _mtnMat, _ruinMat, _rimMat, _pad0, _pad1;
        Material _neutralMat, _blueMat, _redMat, _goldMat, _oilMat, _oreMat, _steelMat;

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
            AllocMats();
            BuildTable();
            BuildRoads();
            BuildObstacles();
            BuildHeadquartersPads();
            BuildRim();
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
            _groundMat = Mat("Ground", GroundTint);
            _sandMat = Mat("Sand", SandTint);
            _mtnMat = Mat("Mountain", MountainTint);
            _ruinMat = Mat("Ruin", RuinTint);
            _rimMat = Mat("Rim", RimTint);
            _pad0 = Mat("Pad0", PadBlue);
            _pad1 = Mat("Pad1", PadRed);
            _neutralMat = Mat("Neutral", Neutral);
            _blueMat = Mat("Blue", Blue);
            _redMat = Mat("Red", Red);
            _goldMat = Mat("Gold", Gold);
            _oilMat = Mat("Oil", Oil);
            _oreMat = Mat("Ore", Ore);
            _steelMat = Mat("Steel", new Color32(90, 104, 112, 255));
        }

        Material Mat(string name, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(shader) { name = "Terrain/" + name, color = color };
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.12f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.02f);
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
            // Three lanes suggested in sand, not simulation geometry.
            Strip("LaneMid", 0f, 0f, 72f, half * 1.7f);
            Strip("LaneWest", -280f, 40f, 56f, half * 1.35f);
            Strip("LaneEast", 280f, -40f, 56f, half * 1.35f);
            Strip("CrossSouth", 0f, -700f, 520f, 48f);
            Strip("CrossNorth", 0f, 700f, 520f, 48f);
            Strip("Spine", 0f, 0f, 48f, 220f);
        }

        void Strip(string name, float x, float z, float width, float length)
        {
            Box(name, _root, new Vector3(x, 0.08f, z), new Vector3(width, 0.16f, length), _sandMat, PrimitiveType.Cube);
        }

        void BuildObstacles()
        {
            int i = 0;
            foreach (var (center, size) in MapBuilder.Obstacles)
            {
                bool mountain = size.x >= 160f;
                var mat = mountain ? _mtnMat : _ruinMat;
                float h = mountain ? 28f : 14f;
                Box($"Obstacle#{i}", _root,
                    new Vector3(center.x, h * 0.5f, center.y),
                    new Vector3(size.x, h, size.y),
                    mat, PrimitiveType.Cube);
                i++;
            }
        }

        void BuildHeadquartersPads()
        {
            for (int id = 0; id < 2; id++)
            {
                var p = MapBuilder.PlayerHq(id);
                var mat = id == 0 ? _pad0 : _pad1;
                Box($"Pad#{id}", _root, new Vector3(p.x, 0.12f, p.y), new Vector3(96f, 0.24f, 88f), mat, PrimitiveType.Cube);
                Box($"Apron#{id}", _root, new Vector3(p.x, 0.18f, p.y + (id == 0 ? 36f : -36f)),
                    new Vector3(48f, 0.2f, 28f), _sandMat, PrimitiveType.Cube);
            }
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

        void LateUpdate()
        {
            var f = BattleView.Frame;
            if (f == null) return;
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
            for (int i = 0; i < _owned.Count; i++)
                if (_owned[i]) Destroy(_owned[i]);
        }
    }
}
