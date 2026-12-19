using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Presentation
{
    // Frame-driven combat feedback. Selection ring and HP stay on the selected token.
    // Hits, deaths and captures are inferred from consecutive PresentationFrame snapshots.
    [DefaultExecutionOrder(20)]
    public sealed class BattleFeedback : MonoBehaviour
    {
        public static bool MuteSounds = true;

        static readonly Color Ring = new Color32(96, 255, 160, 230);
        static readonly Color HpBack = new Color32(20, 26, 24, 220);
        static readonly Color HpFill = new Color32(120, 230, 120, 255);
        static readonly Color HpLow = new Color32(255, 120, 90, 255);
        static readonly Color HitTint = new Color32(255, 214, 120, 255);
        static readonly Color DeathTint = new Color32(255, 90, 70, 255);
        static readonly Color CaptureTint = new Color32(255, 196, 81, 255);

        const int MaxFx = 24;

        GameObject _ring, _hpBack, _hpFill;
        Material _ringMat, _hpBackMat, _hpFillMat;
        readonly List<Material> _owned = new();
        readonly Stack<Fx> _idle = new();
        readonly List<Fx> _live = new();
        readonly Dictionary<int, float> _hp = new();
        readonly Dictionary<int, Vector2> _pos = new();
        readonly Dictionary<int, int> _owners = new();
        int _lastTick = int.MinValue;
        AudioSource _audio;
        AudioClip _hitClip, _deathClip, _captureClip;

        sealed class Fx
        {
            public Transform Root;
            public Renderer Rend;
            public Material Mat;
            public float Age, Life;
            public Vector3 Origin;
            public float Scale;
        }

        void Awake()
        {
            _ring = MakeFlat("SelectRing", Ring, out _ringMat);
            _hpBack = MakeBar("HpBack", HpBack, out _hpBackMat);
            _hpFill = MakeBar("HpFill", HpFill, out _hpFillMat);
            SetChrome(false);
            if (!MuteSounds) ArmAudio();
        }

        void ArmAudio()
        {
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            _hitClip = Tone(880, 0.05f, 0.18f);
            _deathClip = Tone(140, 0.16f, 0.28f);
            _captureClip = Tone(520, 0.12f, 0.22f);
        }

        static AudioClip Tone(float hz, float seconds, float volume)
        {
            int rate = 22050;
            int n = Mathf.Max(64, Mathf.RoundToInt(seconds * rate));
            var data = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)rate;
                float env = 1f - i / (float)n;
                data[i] = Mathf.Sin(2f * Mathf.PI * hz * t) * env * volume;
            }
            var clip = AudioClip.Create("fx-" + hz, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        GameObject MakeFlat(string name, Color color, out Material mat)
        {
            var go = new GameObject(name);
            var mesh = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            mesh.transform.SetParent(go.transform, false);
            mesh.transform.localPosition = Vector3.zero;
            mesh.transform.localScale = new Vector3(6f, 0.15f, 6f);
            Destroy(mesh.GetComponent<Collider>());
            mat = Unlit(name, color);
            mesh.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        GameObject MakeBar(string name, Color color, out Material mat)
        {
            var go = new GameObject(name);
            var quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.transform.SetParent(go.transform, false);
            quad.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            Destroy(quad.GetComponent<Collider>());
            mat = Unlit(name, color);
            quad.GetComponent<Renderer>().sharedMaterial = mat;
            return go;
        }

        static void Paint(Material m, Color color)
        {
            if (!m) return;
            if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
            if (m.HasProperty("_Color")) m.SetColor("_Color", color);
            m.color = color;
        }

        Material Unlit(string name, Color color)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Color")
                         ?? Shader.Find("Standard");
            if (!shader) shader = Shader.Find("Sprites/Default");
            if (!shader) throw new System.InvalidOperationException("no unlit/lit shader for BattleFeedback");
            var m = new Material(shader) { name = "Feedback/" + name };
            Paint(m, color);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.08f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.02f);
            _owned.Add(m);
            return m;
        }

        void LateUpdate()
        {
            var f = BattleView.Frame;
            UpdateSelection(f);
            if (f == null) return;
            if (f.Tick != _lastTick)
            {
                Diff(f);
                _lastTick = f.Tick;
            }
            StepFx();
        }

        void UpdateSelection(PresentationFrame f)
        {
            int sel = BattleView.SelectedId;
            if (f == null || sel < 0) { SetChrome(false); return; }
            UnitView target = default;
            bool found = false;
            for (int i = 0; i < f.Units.Count; i++)
                if (f.Units[i].Id == sel) { target = f.Units[i]; found = true; break; }
            if (!found) { SetChrome(false); return; }

            var pos = new Vector3(target.Position.x, 0f, target.Position.y);
            _ring.transform.position = pos + Vector3.up * 0.2f;
            _ring.transform.rotation = Quaternion.identity;

            float frac = target.MaxHp > 0f ? Mathf.Clamp01(target.Hp / target.MaxHp) : 1f;
            var barPos = pos + Vector3.up * (target.IsBuilding ? 40f : 24f);
            _hpBack.transform.position = barPos;
            _hpBack.transform.rotation = Quaternion.LookRotation(Vector3.forward, Vector3.up);
            _hpBack.transform.localScale = new Vector3(14f, 1.6f, 1f);
            _hpFill.transform.position = barPos + Vector3.right * (-7f + 7f * frac);
            _hpFill.transform.rotation = _hpBack.transform.rotation;
            _hpFill.transform.localScale = new Vector3(14f * frac, 1.0f, 1f);
            Paint(_hpFillMat, frac > 0.35f ? HpFill : HpLow);
            SetChrome(true);
        }

        void Diff(PresentationFrame f)
        {
            var seen = new HashSet<int>();
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                seen.Add(u.Id);
                if (_hp.TryGetValue(u.Id, out var prev) && u.Hp < prev - 0.4f)
                    Burst(u.Position, HitTint, 0.28f, 8f, _hitClip);
                _hp[u.Id] = u.Hp;
                _pos[u.Id] = u.Position;
            }
            var dead = new List<int>();
            foreach (var kv in _hp)
                if (!seen.Contains(kv.Key)) dead.Add(kv.Key);
            for (int i = 0; i < dead.Count; i++)
            {
                int id = dead[i];
                var p = _pos.TryGetValue(id, out var at) ? at : Vector2.zero;
                Burst(p, DeathTint, 0.45f, 16f, _deathClip);
                _hp.Remove(id);
                _pos.Remove(id);
            }

            for (int i = 0; i < f.Points.Count; i++)
            {
                var p = f.Points[i];
                if (_owners.TryGetValue(p.Id, out var prev) && prev != p.OwnerId && p.OwnerId >= 0)
                    Burst(p.Position, CaptureTint, 0.55f, 22f, _captureClip);
                _owners[p.Id] = p.OwnerId;
            }
        }

        void Burst(Vector2 map, Color color, float life, float scale, AudioClip clip)
        {
            if (_live.Count >= MaxFx && _idle.Count == 0)
            {
                var oldest = _live[0];
                _live.RemoveAt(0);
                Recycle(oldest);
            }
            var fx = _idle.Count > 0 ? _idle.Pop() : SpawnFx();
            fx.Age = 0f;
            fx.Life = life;
            fx.Scale = scale;
            fx.Origin = new Vector3(map.x, 1.2f, map.y);
            fx.Root.position = fx.Origin;
            fx.Root.localScale = Vector3.one * 2f;
            Paint(fx.Mat, color);
            fx.Root.gameObject.SetActive(true);
            _live.Add(fx);
            if (!MuteSounds && _audio && clip) _audio.PlayOneShot(clip, 0.35f);
        }

        Fx SpawnFx()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Fx";
            go.transform.SetParent(transform, false);
            Destroy(go.GetComponent<Collider>());
            var mat = Unlit("Fx", Color.white);
            var rend = go.GetComponent<Renderer>();
            rend.sharedMaterial = mat;
            go.SetActive(false);
            return new Fx { Root = go.transform, Rend = rend, Mat = mat };
        }

        void StepFx()
        {
            for (int i = _live.Count - 1; i >= 0; i--)
            {
                var fx = _live[i];
                fx.Age += Time.unscaledDeltaTime;
                float t = fx.Life <= 0f ? 1f : Mathf.Clamp01(fx.Age / fx.Life);
                float s = Mathf.Lerp(2f, fx.Scale, t);
                fx.Root.localScale = new Vector3(s, s * 0.45f, s);
                var c = fx.Mat.HasProperty("_BaseColor") ? fx.Mat.GetColor("_BaseColor") : fx.Mat.color;
                c.a = 1f - t;
                Paint(fx.Mat, c);
                if (t >= 1f)
                {
                    _live.RemoveAt(i);
                    Recycle(fx);
                }
            }
        }

        void Recycle(Fx fx)
        {
            fx.Root.gameObject.SetActive(false);
            _idle.Push(fx);
        }

        void SetChrome(bool on)
        {
            if (_ring) _ring.SetActive(on);
            if (_hpBack) _hpBack.SetActive(on);
            if (_hpFill) _hpFill.SetActive(on);
        }

        void OnDestroy()
        {
            for (int i = 0; i < _owned.Count; i++)
                if (_owned[i]) Destroy(_owned[i]);
            if (_hitClip) Destroy(_hitClip);
            if (_deathClip) Destroy(_deathClip);
            if (_captureClip) Destroy(_captureClip);
        }
    }
}
