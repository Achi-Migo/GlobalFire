using System.Collections.Generic;
using GlobalFire.Net;
using GlobalFire.Presentation;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.UI
{
    /// <summary>Input and demo actions share the same ownership checks and submission path.</summary>
    public class PlayerController : MonoBehaviour
    {
        public GameWorld World; // Bootstrap compatibility only. Input reads the display frame.
        public Camera Cam;
        public event System.Action SelectionChanged;
        static readonly Plane Ground = new(Vector3.up, Vector3.zero);
        Transform _ring, _destination;
        Mesh _dial;
        Material _selectInk, _orderInk;
        float _orderTime = -10f;

        void Start()
        {
            if (Cam == null) Cam = Camera.main;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) return;
            _dial = DialMesh();
            _selectInk = Ink(shader, new Color(0.28f, 0.95f, 0.88f));
            _orderInk = Ink(shader, new Color(1f, 0.69f, 0.21f));
            _ring = Marker("Selection", _selectInk);
            _destination = Marker("Move target", _orderInk);
        }

        void Update()
        {
            var frame = BattleView.Frame;
            if (frame == null || frame.IsOver) { ClearSelection(); return; }
            if (Input.GetKeyDown(KeyCode.Escape)) ClearSelection();
            bool select = Input.GetMouseButtonDown(0), move = Input.GetMouseButtonDown(1);
            if ((!select && !move) || Cam == null) return;
            Vector2 pixel = Input.mousePosition;
            if (!Cam.pixelRect.Contains(pixel) || BattleView.OverHud?.Invoke(pixel) == true) return;
            if (select) SelectUnit(Pick(frame, pixel));
            else
            {
                var ray = Cam.ScreenPointToRay(pixel);
                if (!Ground.Raycast(ray, out float distance)) return;
                var p = ray.GetPoint(distance);
                OrderMove(new Vector2(p.x, p.z));
            }
        }

        // Mesh-only units: pick a screen capsule from ground to roof, with a minimum pixel target.
        int Pick(PresentationFrame frame, Vector2 pixel)
        {
            int id = -1;
            float best = float.PositiveInfinity;
            for (int i = 0; i < frame.Units.Count; ++i)
            {
                UnitView u = frame.Units[i];
                if (u.OwnerId != frame.PlayerId || u.Hp <= 0) continue;
                float height = u.DefId == "hq" ? 33f : u.IsBuilding ? 13f : u.DefId == "miner" ? 13f : u.DefId == "tank" ? 11f : 18f;
                var root = new Vector3(u.Position.x, 0f, u.Position.y);
                var foot = Cam.WorldToScreenPoint(root);
                if (foot.z <= 0) continue;
                Vector2 span = Cam.WorldToScreenPoint(root + Vector3.up * height) - foot;
                Vector2 delta = pixel - (Vector2)foot;
                float t = Mathf.Clamp01(Vector2.Dot(delta, span) / Mathf.Max(0.001f, span.sqrMagnitude));
                float d = (delta - span * t).sqrMagnitude;
                float radius = Mathf.Max(11f, (Cam.WorldToScreenPoint(root + Cam.transform.right * Radius(u)) - foot).magnitude);
                if (d > radius * radius || d >= best) continue;
                best = d;
                id = u.Id;
            }
            return id;
        }

        static float Radius(UnitView u) => u.DefId == "hq" ? 37f : u.IsBuilding ? 21f :
            (u.DefId == "miner" || u.DefId == "tank") ? 17f : 9f;

        static bool Owned(int id, out UnitView unit)
        {
            var frame = BattleView.Frame;
            if (id >= 0 && frame != null && !frame.IsOver)
                for (int i = 0; i < frame.Units.Count; ++i)
                {
                    var u = frame.Units[i];
                    if (u.Id != id || u.OwnerId != frame.PlayerId || u.Hp <= 0) continue;
                    unit = u;
                    return true;
                }
            unit = default;
            return false;
        }

        public void SelectUnit(int id)
        {
            if (!Owned(id, out _)) { ClearSelection(); return; }
            bool changed = BattleView.SelectedId != id;
            BattleView.SelectedId = id;
            Debug.Log($"VISUAL_ACTION kind=select id={id}");
            if (changed) SelectionChanged?.Invoke();
        }

        public void ClearSelection()
        {
            if (BattleView.SelectedId < 0) return;
            BattleView.SelectedId = -1;
            SelectionChanged?.Invoke();
        }

        public void OrderMove(Vector2 target)
        {
            if (!Owned(BattleView.SelectedId, out var u) || u.IsBuilding || BattleView.Submit == null) return;
            if (!(Mathf.Abs(target.x) <= MapBuilder.Half && Mathf.Abs(target.y) <= MapBuilder.Half)) return;
            BattleView.Submit(new PlayerCommand { Kind = CommandKind.Move, PlayerId = u.OwnerId,
                Tick = 0, IntA = u.Id, StrA = "", X = target.x, Y = target.y });
            if (_destination == null) return;
            _destination.position = new Vector3(target.x, 0.95f, target.y);
            _orderTime = Time.unscaledTime;
        }

        void LateUpdate()
        {
            bool selected = Owned(BattleView.SelectedId, out var u);
            if (!selected) ClearSelection();
            if (_ring == null) return;
            float minSize = Cam != null && Cam.orthographic ? 21f * Cam.orthographicSize / Mathf.Max(Cam.pixelHeight, 1) : 0f;
            _ring.gameObject.SetActive(selected);
            if (selected)
            {
                _ring.position = new Vector3(u.Position.x, 0.8f, u.Position.y);
                _ring.localScale = Vector3.one * Mathf.Max(minSize, Radius(u));
            }
            float age = (Time.unscaledTime - _orderTime) / 1.25f;
            bool showOrder = age >= 0f && age < 1f && BattleView.Frame != null && !BattleView.Frame.IsOver;
            _destination.gameObject.SetActive(showOrder);
            if (!showOrder) return;
            float scale = Mathf.Lerp(1.65f, 1f, Mathf.SmoothStep(0f, 1f, age * 3f));
            scale *= 1f - Mathf.SmoothStep(0f, 1f, (age - 0.8f) * 5f);
            _destination.localScale = Vector3.one * (Mathf.Max(minSize, 11f) * scale);
            _destination.rotation = Quaternion.Euler(0, 45f + age * 90f, 0);
        }

        Transform Marker(string label, Material ink)
        {
            var go = new GameObject(label);
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = _dial;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ink;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            go.SetActive(false);
            return go.transform;
        }

        static Material Ink(Shader shader, Color tint)
        {
            var m = new Material(shader);
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", 0f);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", tint.linear * 0.85f);
            return m;
        }

        // Four interrupted arcs with inward bearing marks, one mesh shared by both indicators.
        static Mesh DialMesh()
        {
            var vertices = new List<Vector3>(176);
            var triangles = new List<int>(480);
            for (int k = 0; k < 4; k++)
            {
                int start = vertices.Count;
                for (int j = 0; j <= 18; ++j)
                {
                    float a = (k * 90f + 9f + j * 4f) * Mathf.Deg2Rad;
                    var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    vertices.Add(dir * (j <= 2 || j >= 16 ? 0.86f : 0.925f));
                    vertices.Add(dir);
                    if (j == 0) continue;
                    int p = start + 2 * (j - 1);
                    triangles.Add(p); triangles.Add(p + 1); triangles.Add(p + 2);
                    triangles.Add(p + 2); triangles.Add(p + 1); triangles.Add(p + 3);
                }
                int mark = vertices.Count;
                var turn = Quaternion.Euler(0, k * 90f, 0);
                vertices.Add(turn * new Vector3(-0.11f, 0f, 1.13f));
                vertices.Add(turn * new Vector3(0.11f, 0f, 1.13f));
                vertices.Add(turn * new Vector3(0, 0f, 0.84f));
                triangles.Add(mark); triangles.Add(mark + 1); triangles.Add(mark + 2);
            }
            var mesh = new Mesh { name = "Bearing dial" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        void OnDisable() => ClearSelection();
        void OnDestroy()
        {
            if (_ring != null) Destroy(_ring.gameObject);
            if (_destination != null) Destroy(_destination.gameObject);
            if (_dial != null) Destroy(_dial);
            if (_selectInk != null) Destroy(_selectInk);
            if (_orderInk != null) Destroy(_orderInk);
        }
    }
}
