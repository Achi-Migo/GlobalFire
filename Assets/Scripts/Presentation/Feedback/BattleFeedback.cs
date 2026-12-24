using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.Presentation
{
    // Frame-driven Red Alert 2 combat VFX & feedback.
    // Floating 3-tier HP bar stays on the primary selected token (selection rings are owned by PlayerController).
    // Weapon beams, cannon shockwaves, tracers, lightning arcs, smoke/fire damage states, and 3-part death explosions
    // are inferred purely from consecutive PresentationFrame snapshots and UnitView.TargetUnitId.
    [DefaultExecutionOrder(20)]
    public sealed partial class BattleFeedback : MonoBehaviour
    {
        public static bool MuteSounds = true;

        // Floating HP bar palette
        static readonly Color HpBorder = new Color(0.05f, 0.07f, 0.09f, 0.96f);
        static readonly Color HpBack = new Color(0.11f, 0.14f, 0.17f, 0.92f);
        static readonly Color HpFill = new Color(0.32f, 0.95f, 0.42f, 1.0f);
        static readonly Color HpWarn = new Color(1.00f, 0.78f, 0.22f, 1.0f);
        static readonly Color HpLow = new Color(0.98f, 0.28f, 0.22f, 1.0f);

        // HDR combat palette (values > 1.0 drive URP HDR Bloom)
        static readonly Color PrismOuterHdr = new Color(0.35f, 2.35f, 3.40f, 0.90f);
        static readonly Color PrismCoreHdr = new Color(3.10f, 3.60f, 4.10f, 1.00f);
        static readonly Color PrismSparkHdr = new Color(0.55f, 2.60f, 3.60f, 1.00f);

        static readonly Color CannonFlashHdr = new Color(3.40f, 2.05f, 0.42f, 1.00f);
        static readonly Color CannonTracerHdr = new Color(3.20f, 1.85f, 0.35f, 1.00f);
        static readonly Color CannonShockHdr = new Color(2.35f, 1.75f, 0.95f, 0.78f);

        static readonly Color RifleTracerHdr = new Color(2.90f, 2.35f, 0.75f, 0.95f);
        static readonly Color RifleFlashHdr = new Color(2.80f, 2.15f, 0.65f, 0.95f);

        static readonly Color LightningOuterHdr = new Color(0.45f, 1.95f, 3.85f, 0.92f);
        static readonly Color LightningCoreHdr = new Color(2.95f, 3.45f, 4.20f, 1.00f);

        static readonly Color FireballHotHdr = new Color(3.85f, 2.75f, 1.05f, 1.00f);
        static readonly Color FireballCoolHdr = new Color(2.15f, 0.42f, 0.08f, 0.85f);
        static readonly Color DeathShockHdr = new Color(2.95f, 1.48f, 0.40f, 0.88f);
        static readonly Color HitSparkHdr = new Color(2.85f, 1.75f, 0.45f, 1.00f);
        static readonly Color FlameBurstHdr = new Color(3.10f, 1.45f, 0.24f, 0.95f);
        static readonly Color CaptureShockHdr = new Color(2.80f, 2.15f, 0.55f, 0.88f);

        static readonly Color SmokeDark = new Color(0.14f, 0.15f, 0.17f, 0.80f);
        static readonly Color SmokeMid = new Color(0.24f, 0.26f, 0.29f, 0.68f);

        // Capped pool budgets (strict performance & memory limits)
        const int MaxBeams = 48;
        const int MaxRings = 24;
        const int MaxBlasts = 48;
        const int MaxSmoke = 48;
        const int LightningSegments = 9; // 10 vertices
        /// <summary>GF-P1-18 炮火 / 爆炸点光源池上限（URP 逐物体附加光源上限为 4，池小以控制开销）。</summary>
        public const int MaxFlashLights = 6;

        static readonly int PropBaseColor = Shader.PropertyToID("_BaseColor");
        static readonly int PropColor = Shader.PropertyToID("_Color");

        enum BeamKind : byte
        {
            PrismBeam,
            ShellTracer,
            RifleTracer,
            LightningArc
        }

        sealed class BeamFx
        {
            public GameObject Go;
            public LineRenderer Line;
            public Vector3[] Points;
            public BeamKind Kind;
            public Vector3 Start;
            public Vector3 End;
            public Color BaseColor;
            public float StartWidth;
            public float EndWidth;
            public float StreakFraction;
            public float JitterAmp;
            public int Seed;
            public float Age;
            public float Life;
        }

        sealed class RingFx
        {
            public GameObject Go;
            public Transform Root;
            public MeshRenderer Rend;
            public Vector3 Origin;
            public Quaternion BaseRot;
            public Color BaseColor;
            public float StartScale;
            public float EndScale;
            public float SpinSpeed;
            public float Age;
            public float Life;
        }

        sealed class BlastFx
        {
            public GameObject Go;
            public Transform Root;
            public MeshRenderer Rend;
            public Vector3 Origin;
            public Vector3 Velocity;
            public Vector3 AxisScale;
            public Quaternion BaseRot;
            public Color StartColor;
            public Color EndColor;
            public float StartScale;
            public float EndScale;
            public float Age;
            public float Life;
        }

        sealed class SmokeFx
        {
            public GameObject Go;
            public Transform Root;
            public MeshRenderer Rend;
            public Vector3 Origin;
            public Vector3 Drift;
            public Color BaseColor;
            public float StartScale;
            public float EndScale;
            public float RiseSpeed;
            public float SwirlAmp;
            public float SwirlPhase;
            public float Age;
            public float Life;
        }

        struct PrevUnitInfo
        {
            public Vector2 Position;
            public string DefId;
            public bool IsBuilding;
        }

        // Owned procedural assets (disposed cleanly in OnDestroy)
        Mesh _ringMesh;
        Mesh _sphereMesh;
        Mesh _quadMesh;
        Material _matAdditive;
        Material _matAlpha;
        Material _matBeamAdditive;
        Material _hpBorderMat;
        Material _hpBackMat;
        Material _hpFillMat;
        readonly List<Material> _ownedMats = new(8);
        MaterialPropertyBlock _mpb;

        // Floating HP bar chrome & FX container
        Transform _fxRoot;
        Transform _hpRoot;
        Transform _hpBorder;
        Transform _hpBack;
        Transform _hpFill;

        // Pools (reused without runtime GC allocations)
        readonly Stack<BeamFx> _beamIdle = new(MaxBeams);
        readonly List<BeamFx> _beamLive = new(MaxBeams);
        readonly Stack<RingFx> _ringIdle = new(MaxRings);
        readonly List<RingFx> _ringLive = new(MaxRings);
        readonly Stack<BlastFx> _blastIdle = new(MaxBlasts);
        readonly List<BlastFx> _blastLive = new(MaxBlasts);
        readonly Stack<SmokeFx> _smokeIdle = new(MaxSmoke);
        readonly List<SmokeFx> _smokeLive = new(MaxSmoke);
        readonly Stack<FlashLightFx> _lightIdle = new(MaxFlashLights);
        readonly List<FlashLightFx> _lightLive = new(MaxFlashLights);

        sealed class FlashLightFx
        {
            public Light Light;
            public float Age, Life, Peak;
        }

        /// <summary>当前亮着的炮火 / 爆炸点光源数（不超过 MaxFlashLights）。</summary>
        public int LiveFlashLights => _lightLive.Count;

        // Diff tracking containers (reused every tick, zero per-tick allocations)
        readonly Dictionary<int, float> _prevHp = new(128);
        readonly Dictionary<int, PrevUnitInfo> _prevInfo = new(128);
        readonly Dictionary<int, int> _owners = new(16);
        readonly Dictionary<int, int> _lastFireTick = new(128);
        readonly Dictionary<int, UnitView> _frameUnits = new(128);
        readonly Dictionary<int, PrevUnitInfo> _diedThisTick = new(32);
        readonly HashSet<int> _seenIds = new(128);
        readonly HashSet<int> _damagedIds = new(64);
        readonly List<int> _deadIds = new(32);

        int _lastTick = int.MinValue;
        int _fxSerial;
        float _lastIntelExpiresAt;
        AudioSource _audio;
        AudioClip _hitClip, _deathClip, _captureClip;

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            var fxContainer = new GameObject("BattleFeedback_FxPool");
            fxContainer.transform.SetParent(transform, false);
            _fxRoot = fxContainer.transform;

            _ringMesh = BuildRingMesh(32, 0.56f, 1.0f);
            _sphereMesh = BuildSphereMesh(10, 12);
            _quadMesh = BuildQuadMesh();

            _matAdditive = CreateFxMaterial("FxAdditive", additive: true, queueOffset: 100);
            _matAlpha = CreateFxMaterial("FxAlpha", additive: false, queueOffset: 20);
            _matBeamAdditive = CreateFxMaterial("BeamAdditive", additive: true, queueOffset: 120);

            _hpBorderMat = CreateBarMaterial("HpBorder", HpBorder, 190);
            _hpBackMat = CreateBarMaterial("HpBack", HpBack, 195);
            _hpFillMat = CreateBarMaterial("HpFill", HpFill, 200);

            BuildHealthBar();
            SetChrome(false);
            InitVfx();
            if (!MuteSounds) EnsureAudio();
        }

        void EnsureAudio()
        {
            if (_audio != null) return;
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.playOnAwake = false;
            _audio.spatialBlend = 0f;
            _hitClip = Tone(880f, 0.05f, 0.18f);
            _deathClip = Tone(140f, 0.18f, 0.28f);
            _captureClip = Tone(520f, 0.14f, 0.22f);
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

        static Shader ResolveShader()
        {
            var shader = Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Universal Render Pipeline/Lit")
                         ?? Shader.Find("Sprites/Default")
                         ?? Shader.Find("Unlit/Color");
            if (!shader) throw new System.InvalidOperationException("no URP/Unlit/Sprites shader for BattleFeedback");
            return shader;
        }

        Material CreateFxMaterial(string name, bool additive, int queueOffset)
        {
            var shader = ResolveShader();
            var m = new Material(shader) { name = "Feedback/" + name };
            PaintMaterial(m, Color.white);
            ConfigureTransparent(m, additive, queueOffset);
            _ownedMats.Add(m);
            return m;
        }

        Material CreateBarMaterial(string name, Color color, int queueOffset)
        {
            var shader = ResolveShader();
            var m = new Material(shader) { name = "Feedback/" + name };
            PaintMaterial(m, color);
            ConfigureTransparent(m, additive: false, queueOffset: queueOffset);
            _ownedMats.Add(m);
            return m;
        }

        static void ConfigureTransparent(Material m, bool additive, int queueOffset)
        {
            if (m.HasProperty("_Surface")) m.SetFloat("_Surface", 1f);
            if (m.HasProperty("_Blend")) m.SetFloat("_Blend", additive ? 2f : 0f);
            if (m.HasProperty("_SrcBlend")) m.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            if (m.HasProperty("_DstBlend")) m.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            if (m.HasProperty("_ZWrite")) m.SetFloat("_ZWrite", 0f);
            if (m.HasProperty("_Cull")) m.SetFloat("_Cull", (float)CullMode.Off);
            if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.0f);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.0f);
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.SetOverrideTag("RenderType", "Transparent");
            m.renderQueue = (int)RenderQueue.Transparent + queueOffset;
        }

        static void PaintMaterial(Material m, Color color)
        {
            if (!m) return;
            if (m.HasProperty(PropBaseColor)) m.SetColor(PropBaseColor, color);
            if (m.HasProperty(PropColor)) m.SetColor(PropColor, color);
            m.color = color;
        }

        void ApplyRendererColor(Renderer r, Color color)
        {
            _mpb.Clear();
            _mpb.SetColor(PropBaseColor, color);
            _mpb.SetColor(PropColor, color);
            r.SetPropertyBlock(_mpb);
        }

        void BuildHealthBar()
        {
            var rootGo = new GameObject("BattleFeedback_HpBar");
            _hpRoot = rootGo.transform;
            _hpBorder = MakeBarLayer("HpBorder", _hpBorderMat, _hpRoot);
            _hpBack = MakeBarLayer("HpBack", _hpBackMat, _hpRoot);
            _hpFill = MakeBarLayer("HpFill", _hpFillMat, _hpRoot);
        }

        Transform MakeBarLayer(string name, Material mat, Transform parent)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = _quadMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return go.transform;
        }

        void LateUpdate()
        {
            var f = BattleView.Frame;
            if (!MuteSounds) EnsureAudio();
            UpdateSelection(f);
            if (f == null)
            {
                StepFx();
                return;
            }
            if (f.Tick != _lastTick)
            {
                if (f.Tick < _lastTick)
                    ResetTracking();

                HandleIntelEvents(f);
                Diff(f);
                _lastTick = f.Tick;
            }
            StepFx();
        }

        void ResetTracking()
        {
            _prevHp.Clear();
            _prevInfo.Clear();
            _owners.Clear();
            _lastFireTick.Clear();
            _lastIntelExpiresAt = 0f;
            RecycleAllFx();
        }

        void HandleIntelEvents(PresentationFrame f)
        {
            if (string.IsNullOrEmpty(f.ActiveIntelCardId) || f.ActiveIntelExpiresAt <= _lastIntelExpiresAt + 0.05f)
                return;

            _lastIntelExpiresAt = f.ActiveIntelExpiresAt;
            if (f.ActiveIntelIsFake)
            {
                BattleView.PushNotice("被骗了！黑市情报回传疑似假目标！");
                Play(_deathClip);
                if (f.IntelBlips.Count > 0)
                    SpawnIntelLightning(f.IntelBlips[0].Position, f.Tick);
            }
            else
            {
                BattleView.PushNotice($"情报接入 [{f.ActiveIntelCardId}]：已锁定 {f.IntelBlips.Count} 处敌军");
                Play(_captureClip);
                int count = Mathf.Min(3, f.IntelBlips.Count);
                for (int i = 0; i < count; i++)
                    SpawnIntelLightning(f.IntelBlips[i].Position, f.Tick + i * 17);
            }
        }

        void UpdateSelection(PresentationFrame f)
        {
            int sel = BattleView.SelectedId;
            if (f == null || sel < 0 || !_hpRoot) { SetChrome(false); return; }

            UnitView target = default;
            bool found = false;
            for (int i = 0; i < f.Units.Count; i++)
            {
                if (f.Units[i].Id == sel) { target = f.Units[i]; found = true; break; }
            }
            if (!found) { SetChrome(false); return; }

            float frac = target.MaxHp > 0f ? Mathf.Clamp01(target.Hp / target.MaxHp) : 1f;
            float lift = target.DefId == "hq" ? 42f : target.IsBuilding ? 24f : target.DefId == "tank" ? 22f : 20f;
            float barW = target.DefId == "hq" ? 24f : target.IsBuilding ? 19f : 15f;
            float barH = 1.85f;
            float pad = 0.55f;

            var pos = new Vector3(target.Position.x, lift, target.Position.y);
            var cam = Camera.main;
            Quaternion facing = cam != null ? cam.transform.rotation : CameraProjection.Active.Rotation;

            _hpRoot.position = pos;
            _hpRoot.rotation = facing;

            // Layer cleanly along local -Z (towards camera) to eliminate z-fighting
            _hpBorder.localPosition = Vector3.zero;
            _hpBorder.localScale = new Vector3(barW + pad * 2f, barH + pad * 2f, 1f);

            _hpBack.localPosition = new Vector3(0f, 0f, -0.05f);
            _hpBack.localScale = new Vector3(barW, barH, 1f);

            float fillW = Mathf.Max(0.01f, barW * frac);
            _hpFill.localPosition = new Vector3(-barW * 0.5f + fillW * 0.5f, 0f, -0.10f);
            _hpFill.localScale = new Vector3(fillW, barH * 0.78f, 1f);
            _hpFill.gameObject.SetActive(frac > 0.001f);

            PaintMaterial(_hpFillMat, frac > 0.5f ? HpFill : frac > 0.25f ? HpWarn : HpLow);
            SetChrome(true);
        }

        void Diff(PresentationFrame f)
        {
            _seenIds.Clear();
            _damagedIds.Clear();
            _frameUnits.Clear();
            _deadIds.Clear();
            _diedThisTick.Clear();

            // 1. Index current units & detect hits / damage states
            int unitCount = f.Units.Count;
            for (int i = 0; i < unitCount; i++)
            {
                var u = f.Units[i];
                _seenIds.Add(u.Id);
                _frameUnits[u.Id] = u;

                float ratio = u.MaxHp > 0f ? u.Hp / u.MaxHp : 1f;
                bool tookHit = _prevHp.TryGetValue(u.Id, out float prevVal) && u.Hp < prevVal - 0.4f;
                if (VfxOn)
                {
                    // Particle-era feedback (BattleFeedback.Vfx.cs); legacy mesh FX below stay as fallback.
                    if (u.IsBuilding && _lastTick != int.MinValue && !_prevHp.ContainsKey(u.Id))
                        VfxConstructionDust(u);
                    if (tookHit)
                    {
                        _damagedIds.Add(u.Id);
                        VfxHit(u, f.Tick);
                        Play(_hitClip);
                    }
                    if (ratio <= 0.50f)
                        VfxDamageState(u, f.Tick, ratio);
                    VfxAmbient(u, f.Tick);
                }
                else if (tookHit)
                {
                    _damagedIds.Add(u.Id);
                    SpawnHitSpark(u);
                    Play(_hitClip);

                    if (ratio <= 0.25f)
                        SpawnCriticalDamageFx(u, f.Tick);
                    else if (ratio <= 0.50f)
                        SpawnYellowSmokeFx(u, f.Tick);
                }
                else if (ratio <= 0.25f)
                {
                    // Ongoing critical damage: fiery orange-gold flames + dark smoke
                    int phase = HashMod(u.Id, 5);
                    if ((f.Tick + phase) % 5 == 0)
                        SpawnCriticalDamageFx(u, f.Tick);
                }
                else if (ratio <= 0.50f)
                {
                    // Ongoing yellow-HP damage: billowing dark grey smoke puffs
                    int phase = HashMod(u.Id, 8);
                    if ((f.Tick + phase) % 8 == 0)
                        SpawnYellowSmokeFx(u, f.Tick);
                }

                _prevHp[u.Id] = u.Hp;
                _prevInfo[u.Id] = new PrevUnitInfo
                {
                    Position = u.Position,
                    DefId = u.DefId,
                    IsBuilding = u.IsBuilding
                };
            }

            // 2. Detect unit destructions -> 3-part death explosions
            foreach (var kv in _prevHp)
            {
                if (!_seenIds.Contains(kv.Key))
                    _deadIds.Add(kv.Key);
            }
            for (int i = 0; i < _deadIds.Count; i++)
            {
                int id = _deadIds[i];
                PrevUnitInfo info = _prevInfo.TryGetValue(id, out var cached)
                    ? cached
                    : new PrevUnitInfo { Position = Vector2.zero, DefId = "rifle", IsBuilding = false };
                _diedThisTick[id] = info;
                if (VfxOn) VfxDeath(info, id, f.Tick);
                else SpawnDeathExplosion(info, id, f.Tick);
                Play(_deathClip);
                _prevHp.Remove(id);
                _prevInfo.Remove(id);
                _lastFireTick.Remove(id);
            }

            // 3. Real Shooter -> Target weapon beams, cannon shockwaves & tracer bursts
            for (int i = 0; i < unitCount; i++)
            {
                var shooter = f.Units[i];
                if (shooter.TargetUnitId < 0) continue;

                Vector2 targetPos;
                string targetDef;
                bool targetBuilding;
                bool targetHitOrDied = false;

                if (_frameUnits.TryGetValue(shooter.TargetUnitId, out var liveTarget))
                {
                    targetPos = liveTarget.Position;
                    targetDef = liveTarget.DefId;
                    targetBuilding = liveTarget.IsBuilding;
                    targetHitOrDied = _damagedIds.Contains(liveTarget.Id);
                }
                else if (_diedThisTick.TryGetValue(shooter.TargetUnitId, out var deadTarget))
                {
                    targetPos = deadTarget.Position;
                    targetDef = deadTarget.DefId;
                    targetBuilding = deadTarget.IsBuilding;
                    targetHitOrDied = true;
                }
                else
                {
                    continue;
                }

                float dist = Vector2.Distance(shooter.Position, targetPos);
                if (dist < 0.5f || dist > VfxMaxRange(shooter.DefId)) continue;

                int minCooldown = VfxMinCooldown(shooter.DefId);
                int lastFired = _lastFireTick.TryGetValue(shooter.Id, out int lt) ? lt : -999;
                if (f.Tick - lastFired < minCooldown) continue;

                bool inEngagedRange = dist <= VfxEngagedRange(shooter.DefId);
                int cadence = VfxCadence(shooter.DefId);
                bool cadenceDue = inEngagedRange && ((f.Tick + HashMod(shooter.Id, cadence)) % cadence == 0);

                if (!targetHitOrDied && !cadenceDue) continue;

                _lastFireTick[shooter.Id] = f.Tick;
                FireWeaponVfx(shooter, targetPos, targetDef, targetBuilding, f.Tick);
            }

            // 4. Structure / Capture Point ownership changes -> lightning arc + shockwave
            int pointCount = f.Points.Count;
            for (int i = 0; i < pointCount; i++)
            {
                var p = f.Points[i];
                if (_owners.TryGetValue(p.Id, out int prevOwner) && prevOwner != p.OwnerId && p.OwnerId >= 0)
                {
                    SpawnCaptureVfx(p.Position, p.Id, f.Tick);
                    Play(_captureClip);
                    string who = p.OwnerId == f.PlayerId ? "我方" : "敌方";
                    string kind = p.Kind == Economy.StructureKind.OilRig ? "超级油井"
                                : p.Kind == Economy.StructureKind.Beacon ? "胜利信标"
                                : "分矿点";
                    BattleView.PushNotice($"{who}占领 {kind}");
                }
                _owners[p.Id] = p.OwnerId;
            }
        }

        // --------------------- Weapon VFX Dispatchers ---------------------

        void FireWeaponVfx(UnitView shooter, Vector2 targetPos, string targetDef, bool targetBuilding, int tick)
        {
            if (FireWeaponVfxModern(shooter, targetPos, targetDef, targetBuilding, tick)) return;
            Vector3 sFlat = new Vector3(shooter.Position.x, 0f, shooter.Position.y);
            Vector3 tFlat = new Vector3(targetPos.x, 0f, targetPos.y);
            Vector3 dir = (tFlat - sFlat);
            float flatLen = dir.magnitude;
            Vector3 dirNorm = flatLen > 0.001f ? dir / flatLen : Vector3.forward;

            float muzzleY = MuzzleHeight(shooter.DefId, shooter.IsBuilding);
            float muzzleFwd = MuzzleForwardOffset(shooter.DefId);
            float impactY = ImpactHeight(targetDef, targetBuilding);

            Vector3 muzzle = sFlat + Vector3.up * muzzleY + dirNorm * Mathf.Min(muzzleFwd, flatLen * 0.4f);
            Vector3 impact = tFlat + Vector3.up * impactY;

            int seed = shooter.Id * 73856093 ^ tick * 19349663;

            switch (shooter.DefId)
            {
                case "sniper":
                case "bunker":
                    FirePrismLaser(muzzle, impact, shooter.DefId == "bunker", seed);
                    break;

                case "tank":
                    FireTankCannon(muzzle, impact, dirNorm, seed);
                    break;

                default:
                    FireInfantryTracers(muzzle, impact, dirNorm, seed);
                    break;
            }
        }

        // Dual-layer HDR cyan-white focused Prism / High-Energy Laser Beam + impact spark burst
        void FirePrismLaser(Vector3 muzzle, Vector3 impact, bool heavyBunker, int seed)
        {
            float outerW = heavyBunker ? 2.9f : 2.2f;
            float coreW = heavyBunker ? 0.95f : 0.72f;
            float beamLife = heavyBunker ? 0.25f : 0.22f;

            SpawnBeam(BeamKind.PrismBeam, muzzle, impact, PrismOuterHdr, outerW, outerW * 0.72f, beamLife, 1f, 0f, seed);
            SpawnBeam(BeamKind.PrismBeam, muzzle, impact, PrismCoreHdr, coreW, coreW * 0.65f, beamLife * 0.82f, 1f, 0f, seed + 1);

            SpawnFlashLight(muzzle, new Color(0.62f, 0.86f, 1f), 5f, 54f, 0.20f);
            // Muzzle prism lens flash
            SpawnBlast(muzzle, Vector3.zero, Vector3.one, Quaternion.identity,
                PrismCoreHdr, PrismOuterHdr, 1.4f, heavyBunker ? 5.2f : 3.8f, 0.14f);

            // Cyan impact spark burst (main flash + 2 scattered HDR sparks)
            SpawnBlast(impact, Vector3.up * 2.5f, Vector3.one, Quaternion.identity,
                PrismCoreHdr, PrismSparkHdr, 1.8f, heavyBunker ? 7.5f : 5.8f, 0.18f);

            for (int k = 0; k < 2; k++)
            {
                Vector3 scatter = new Vector3(
                    HashSigned(seed, k * 3 + 1) * 18f,
                    7f + Hash01(seed, k * 3 + 2) * 14f,
                    HashSigned(seed, k * 3 + 3) * 18f);
                SpawnBlast(impact, scatter, new Vector3(0.65f, 0.65f, 1.4f), Quaternion.LookRotation(scatter.normalized),
                    PrismCoreHdr, PrismSparkHdr, 1.1f, 2.8f, 0.19f);
            }
        }

        // Tank heavy cannon: golden-orange HDR muzzle blast + RA2 air shockwave ring + glowing golden shell tracer
        void FireTankCannon(Vector3 muzzle, Vector3 impact, Vector3 dirNorm, int seed)
        {
            Quaternion aimRot = Quaternion.LookRotation(dirNorm, Vector3.up);

            // 1. Elongated golden-orange HDR muzzle blast flash
            SpawnBlast(muzzle + dirNorm * 1.4f, dirNorm * 10f, new Vector3(0.85f, 0.85f, 1.95f), aimRot,
                FireballHotHdr, CannonFlashHdr, 2.6f, 7.6f, 0.14f);

            // 2. Expanding translucent air shockwave ring at cannon muzzle (tilted slightly upward for RTS camera readability)
            Quaternion ringTilt = Quaternion.LookRotation(dirNorm, Vector3.up) * Quaternion.Euler(68f, 0f, 0f);
            SpawnRing(muzzle + dirNorm * 2.2f, ringTilt, CannonShockHdr, 2.4f, 14.5f, 230f, 0.24f, additive: true);
            SpawnFlashLight(muzzle + dirNorm * 1.4f, new Color(1f, 0.72f, 0.38f), 6f, 60f, 0.18f);

            // 3. Fast glowing golden shell tracer streak flying from muzzle to target
            SpawnBeam(BeamKind.ShellTracer, muzzle, impact, CannonTracerHdr, 0.45f, 1.75f, 0.14f, 0.34f, 0f, seed);

            // 4. Fiery orange impact spark on target
            SpawnBlast(impact, Vector3.up * 4f, new Vector3(1.1f, 0.8f, 1.1f), Quaternion.identity,
                FireballHotHdr, FireballCoolHdr, 2.0f, 8.2f, 0.20f);
        }

        // Infantry rifle tracer burst: crisp short warm-yellow machine-gun tracer streaks + tiny muzzle spark
        void FireInfantryTracers(Vector3 muzzle, Vector3 impact, Vector3 dirNorm, int seed)
        {
            Vector3 right = Vector3.Cross(Vector3.up, dirNorm);
            if (right.sqrMagnitude < 0.001f) right = Vector3.right;
            else right.Normalize();

            // Primary crisp tracer streak
            Vector3 jitterA = right * (HashSigned(seed, 11) * 1.8f) + Vector3.up * (HashSigned(seed, 12) * 1.2f);
            SpawnBeam(BeamKind.RifleTracer, muzzle, impact + jitterA, RifleTracerHdr, 0.20f, 0.68f, 0.11f, 0.28f, 0f, seed);

            // Secondary burst round slightly offset
            Vector3 jitterB = right * (HashSigned(seed, 21) * 2.4f) + Vector3.up * (HashSigned(seed, 22) * 1.5f);
            SpawnBeam(BeamKind.RifleTracer, muzzle + dirNorm * 1.6f, impact + jitterB, RifleTracerHdr, 0.18f, 0.56f, 0.13f, 0.24f, 0f, seed + 7);

            // Crisp micro muzzle flash
            SpawnBlast(muzzle, dirNorm * 4f, new Vector3(0.75f, 0.75f, 1.4f), Quaternion.LookRotation(dirNorm, Vector3.up),
                RifleFlashHdr, HitSparkHdr, 1.1f, 2.9f, 0.08f);
        }

        // --------------------- Damage, Explosions, Lightning & Smoke ---------------------

        void SpawnHitSpark(UnitView u)
        {
            Vector3 at = new Vector3(u.Position.x, ImpactHeight(u.DefId, u.IsBuilding), u.Position.y);
            SpawnBlast(at, Vector3.up * 3f, Vector3.one, Quaternion.identity,
                HitSparkHdr, FireballCoolHdr, 1.5f, 5.2f, 0.16f);
        }

        void SpawnYellowSmokeFx(UnitView u, int tick)
        {
            int seed = u.Id * 911 ^ tick * 3571;
            float baseH = SmokeAnchorHeight(u.DefId, u.IsBuilding);
            float spread = u.IsBuilding ? 5.5f : 2.6f;
            Vector3 origin = new Vector3(
                u.Position.x + HashSigned(seed, 1) * spread,
                baseH,
                u.Position.y + HashSigned(seed, 2) * spread);
            Vector3 drift = new Vector3(
                2.5f + HashSigned(seed, 3) * 3.5f,
                0f,
                1.8f + HashSigned(seed, 4) * 3.5f);
            float startS = u.IsBuilding ? 3.8f : 2.6f;
            float endS = u.IsBuilding ? 11.5f : 8.2f;
            SpawnSmoke(origin, drift, SmokeMid, startS, endS, 14f, 1.6f, Hash01(seed, 5) * 6.28f, 0.92f);
        }

        void SpawnCriticalDamageFx(UnitView u, int tick)
        {
            int seed = u.Id * 1307 ^ tick * 4999;
            float baseH = SmokeAnchorHeight(u.DefId, u.IsBuilding);
            float spread = u.IsBuilding ? 5.0f : 2.2f;
            Vector3 origin = new Vector3(
                u.Position.x + HashSigned(seed, 1) * spread,
                baseH,
                u.Position.y + HashSigned(seed, 2) * spread);

            // Fiery HDR orange-gold flame burst
            SpawnBlast(origin, new Vector3(HashSigned(seed, 3) * 3f, 11f, HashSigned(seed, 4) * 3f),
                new Vector3(0.9f, 1.35f, 0.9f), Quaternion.identity,
                FireballHotHdr, FlameBurstHdr, 2.2f, u.IsBuilding ? 9.5f : 6.4f, 0.34f);

            // Thick dark billowing soot smoke above flames
            Vector3 drift = new Vector3(
                3.0f + HashSigned(seed, 5) * 4.0f,
                0f,
                2.0f + HashSigned(seed, 6) * 4.0f);
            SpawnSmoke(origin + Vector3.up * 2.5f, drift, SmokeDark,
                u.IsBuilding ? 4.4f : 3.0f, u.IsBuilding ? 13.5f : 9.6f, 17f, 2.0f, Hash01(seed, 7) * 6.28f, 1.05f);
        }

        // Dramatic 3-part Death Explosion:
        // (1) Bright HDR orange-white fireball core (+ shrapnel embers)
        // (2) Rapidly expanding translucent ground shockwave ring
        // (3) Lingering rising dark mushroom smoke plume
        void SpawnDeathExplosion(PrevUnitInfo info, int unitId, int tick)
        {
            int seed = unitId * 2654435 ^ tick * 159733;
            bool large = info.IsBuilding || info.DefId == "hq" || info.DefId == "tank";
            float scaleMul = info.DefId == "hq" ? 1.55f : info.IsBuilding ? 1.32f : info.DefId == "tank" ? 1.15f : 0.85f;
            Vector3 ground = new Vector3(info.Position.x, 0.9f, info.Position.y);
            Vector3 center = ground + Vector3.up * (large ? 6.5f : 4.5f);

            SpawnFlashLight(center, new Color(1f, 0.56f, 0.24f), 8f * scaleMul, 90f * scaleMul, 0.45f);
            // Part 1: Bright HDR orange-white fireball core + secondary bursts
            SpawnBlast(center, Vector3.up * 6f, new Vector3(1.15f, 0.88f, 1.15f), Quaternion.identity,
                FireballHotHdr, FireballCoolHdr, 3.5f * scaleMul, 19.5f * scaleMul, 0.38f);
            SpawnBlast(center + Vector3.up * 3f, Vector3.up * 12f, new Vector3(0.95f, 1.15f, 0.95f), Quaternion.identity,
                FireballHotHdr, FlameBurstHdr, 2.4f * scaleMul, 14.0f * scaleMul, 0.30f);

            // Part 2: Rapidly expanding ground shockwave ring
            SpawnRing(ground, Quaternion.identity, DeathShockHdr,
                4.0f * scaleMul, 34.0f * scaleMul, 115f, 0.44f, additive: true);

            // Part 3: Lingering rising dark mushroom smoke plume (3 staggered puffs)
            for (int k = 0; k < 3; k++)
            {
                Vector3 offset = new Vector3(
                    HashSigned(seed, k * 4 + 1) * 5.0f * scaleMul,
                    3.0f + k * 4.5f,
                    HashSigned(seed, k * 4 + 2) * 5.0f * scaleMul);
                Vector3 drift = new Vector3(
                    HashSigned(seed, k * 4 + 3) * 6.5f,
                    0f,
                    HashSigned(seed, k * 4 + 4) * 6.5f);
                SpawnSmoke(ground + offset, drift, k == 0 ? SmokeDark : SmokeMid,
                    (4.5f + k * 1.4f) * scaleMul,
                    (17.5f + k * 4.5f) * scaleMul,
                    18f + k * 5.5f,
                    2.6f,
                    Hash01(seed, 30 + k) * 6.28f,
                    1.15f + k * 0.22f);
            }

            // High-energy electrical discharge arc on heavy tank / building destruction
            if (large)
            {
                Vector3 arcTop = center + new Vector3(HashSigned(seed, 50) * 10f, 36f * scaleMul, HashSigned(seed, 51) * 10f);
                SpawnLightningBolt(arcTop, center, 3.6f * scaleMul, 0.28f, seed + 99);
            }
        }

        void SpawnCaptureVfx(Vector2 pos, int pointId, int tick)
        {
            int seed = pointId * 48271 ^ tick * 16807;
            Vector3 ground = new Vector3(pos.x, 1.0f, pos.y);
            Vector3 sky = ground + new Vector3(HashSigned(seed, 1) * 14f, 88f, HashSigned(seed, 2) * 14f);

            SpawnLightningBolt(sky, ground + Vector3.up * 4f, 5.2f, 0.38f, seed);
            SpawnRing(ground, Quaternion.identity, CaptureShockHdr, 5.5f, 44.0f, 95f, 0.56f, additive: true);
            SpawnBlast(ground + Vector3.up * 4f, Vector3.up * 8f, new Vector3(1.2f, 0.8f, 1.2f), Quaternion.identity,
                LightningCoreHdr, CaptureShockHdr, 3.0f, 18.0f, 0.36f);
        }

        void SpawnIntelLightning(Vector2 pos, int seed)
        {
            Vector3 ground = new Vector3(pos.x, 1.1f, pos.y);
            Vector3 sky = ground + new Vector3(HashSigned(seed, 3) * 10f, 76f, HashSigned(seed, 4) * 10f);

            SpawnLightningBolt(sky, ground + Vector3.up * 3f, 4.4f, 0.32f, seed);
            SpawnRing(ground, Quaternion.identity, LightningOuterHdr, 3.5f, 24.0f, 140f, 0.40f, additive: true);
        }

        void SpawnLightningBolt(Vector3 from, Vector3 to, float jitterAmp, float life, int seed)
        {
            SpawnBeam(BeamKind.LightningArc, from, to, LightningOuterHdr, 2.3f, 1.4f, life, 1f, jitterAmp, seed);
            SpawnBeam(BeamKind.LightningArc, from, to, LightningCoreHdr, 0.85f, 0.55f, life * 0.85f, 1f, jitterAmp, seed);
        }

        // --------------------- Pooled Spawners ---------------------

        /// <summary>GF-P1-18：短促的炮火 / 爆炸点光源（URP 附加光源，池化复用；满池时复用最早的一盏）。</summary>
        public void SpawnFlashLight(Vector3 position, Color color, float intensity, float range, float life)
        {
            FlashLightFx fx;
            if (_lightIdle.Count > 0) fx = _lightIdle.Pop();
            else if (_lightLive.Count < MaxFlashLights)
            {
                var go = new GameObject("FlashLight");
                go.transform.SetParent(_fxRoot ? _fxRoot : transform, false);
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.shadows = LightShadows.None;
                fx = new FlashLightFx { Light = light };
            }
            else
            {
                fx = _lightLive[0];
                _lightLive.RemoveAt(0);
            }
            fx.Light.transform.position = position;
            fx.Light.color = color;
            fx.Light.range = range;
            fx.Light.intensity = intensity;
            fx.Light.enabled = true;
            fx.Peak = intensity;
            fx.Age = 0f;
            fx.Life = Mathf.Max(0.01f, life);
            _lightLive.Add(fx);
        }

        /// <summary>推进点光源衰减（二次衰减），到期回收入池。</summary>
        public void AdvanceFlashLights(float dt)
        {
            for (int i = _lightLive.Count - 1; i >= 0; i--)
            {
                var fx = _lightLive[i];
                fx.Age += dt;
                float t = fx.Age / fx.Life;
                if (t >= 1f)
                {
                    if (fx.Light) fx.Light.enabled = false;
                    _lightLive.RemoveAt(i);
                    _lightIdle.Push(fx);
                    continue;
                }
                float k = 1f - t;
                if (fx.Light) fx.Light.intensity = fx.Peak * k * k;
            }
        }

        void SpawnBeam(BeamKind kind, Vector3 start, Vector3 end, Color color,
            float startWidth, float endWidth, float life, float streakFraction, float jitterAmp, int seed)
        {
            if (_beamLive.Count >= MaxBeams && _beamIdle.Count == 0)
            {
                var oldest = _beamLive[0];
                _beamLive.RemoveAt(0);
                RecycleBeam(oldest);
            }
            var fx = _beamIdle.Count > 0 ? _beamIdle.Pop() : AllocateBeam();
            fx.Kind = kind;
            fx.Start = start;
            fx.End = end;
            fx.BaseColor = color;
            fx.StartWidth = startWidth;
            fx.EndWidth = endWidth;
            fx.StreakFraction = streakFraction;
            fx.JitterAmp = jitterAmp;
            fx.Seed = seed;
            fx.Age = 0f;
            fx.Life = Mathf.Max(0.04f, life);

            int verts = kind == BeamKind.LightningArc ? LightningSegments + 1 : 2;
            fx.Line.positionCount = verts;
            fx.Line.startWidth = startWidth;
            fx.Line.endWidth = endWidth;
            ConfigureBeamLook(fx);
            WriteBeamGeometry(fx, 0f);
            ApplyBeamColor(fx, color);
            fx.Go.SetActive(true);
            _beamLive.Add(fx);
        }

        BeamFx AllocateBeam()
        {
            var go = new GameObject("FxBeam#" + (++_fxSerial));
            go.transform.SetParent(_fxRoot, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.alignment = LineAlignment.View;
            lr.textureMode = LineTextureMode.Stretch;
            lr.numCapVertices = 3;
            lr.numCornerVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            lr.lightProbeUsage = LightProbeUsage.Off;
            lr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            lr.sharedMaterial = _matBeamAdditive;
            lr.startColor = Color.white;
            lr.endColor = Color.white;
            go.SetActive(false);
            return new BeamFx
            {
                Go = go,
                Line = lr,
                Points = new Vector3[LightningSegments + 1]
            };
        }

        void SpawnRing(Vector3 origin, Quaternion baseRot, Color color,
            float startScale, float endScale, float spinSpeed, float life, bool additive)
        {
            if (_ringLive.Count >= MaxRings && _ringIdle.Count == 0)
            {
                var oldest = _ringLive[0];
                _ringLive.RemoveAt(0);
                RecycleRing(oldest);
            }
            var fx = _ringIdle.Count > 0 ? _ringIdle.Pop() : AllocateRing();
            fx.Origin = origin;
            fx.BaseRot = baseRot;
            fx.BaseColor = color;
            fx.StartScale = startScale;
            fx.EndScale = endScale;
            fx.SpinSpeed = spinSpeed;
            fx.Age = 0f;
            fx.Life = Mathf.Max(0.05f, life);

            fx.Rend.sharedMaterial = additive ? _matAdditive : _matAlpha;
            fx.Root.position = origin;
            fx.Root.rotation = baseRot;
            fx.Root.localScale = Vector3.one * startScale;
            ApplyRendererColor(fx.Rend, color);
            fx.Go.SetActive(true);
            _ringLive.Add(fx);
        }

        RingFx AllocateRing()
        {
            var go = new GameObject("FxRing#" + (++_fxSerial));
            go.transform.SetParent(_fxRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = _ringMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _matAdditive;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            go.SetActive(false);
            return new RingFx { Go = go, Root = go.transform, Rend = mr };
        }

        void SpawnBlast(Vector3 origin, Vector3 velocity, Vector3 axisScale, Quaternion baseRot,
            Color startColor, Color endColor, float startScale, float endScale, float life)
        {
            if (_blastLive.Count >= MaxBlasts && _blastIdle.Count == 0)
            {
                var oldest = _blastLive[0];
                _blastLive.RemoveAt(0);
                RecycleBlast(oldest);
            }
            var fx = _blastIdle.Count > 0 ? _blastIdle.Pop() : AllocateBlast();
            fx.Origin = origin;
            fx.Velocity = velocity;
            fx.AxisScale = axisScale;
            fx.BaseRot = baseRot;
            fx.StartColor = startColor;
            fx.EndColor = endColor;
            fx.StartScale = startScale;
            fx.EndScale = endScale;
            fx.Age = 0f;
            fx.Life = Mathf.Max(0.04f, life);

            fx.Root.position = origin;
            fx.Root.rotation = baseRot;
            fx.Root.localScale = axisScale * startScale;
            ApplyRendererColor(fx.Rend, startColor);
            fx.Go.SetActive(true);
            _blastLive.Add(fx);
        }

        BlastFx AllocateBlast()
        {
            var go = new GameObject("FxBlast#" + (++_fxSerial));
            go.transform.SetParent(_fxRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = _sphereMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _matAdditive;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            go.SetActive(false);
            return new BlastFx { Go = go, Root = go.transform, Rend = mr };
        }

        void SpawnSmoke(Vector3 origin, Vector3 drift, Color baseColor,
            float startScale, float endScale, float riseSpeed, float swirlAmp, float swirlPhase, float life)
        {
            if (_smokeLive.Count >= MaxSmoke && _smokeIdle.Count == 0)
            {
                var oldest = _smokeLive[0];
                _smokeLive.RemoveAt(0);
                RecycleSmoke(oldest);
            }
            var fx = _smokeIdle.Count > 0 ? _smokeIdle.Pop() : AllocateSmoke();
            fx.Origin = origin;
            fx.Drift = drift;
            fx.BaseColor = baseColor;
            fx.StartScale = startScale;
            fx.EndScale = endScale;
            fx.RiseSpeed = riseSpeed;
            fx.SwirlAmp = swirlAmp;
            fx.SwirlPhase = swirlPhase;
            fx.Age = 0f;
            fx.Life = Mathf.Max(0.15f, life);

            fx.Root.position = origin;
            fx.Root.localScale = Vector3.one * startScale;
            ApplyRendererColor(fx.Rend, new Color(baseColor.r, baseColor.g, baseColor.b, 0.05f));
            fx.Go.SetActive(true);
            _smokeLive.Add(fx);
        }

        SmokeFx AllocateSmoke()
        {
            var go = new GameObject("FxSmoke#" + (++_fxSerial));
            go.transform.SetParent(_fxRoot, false);
            go.AddComponent<MeshFilter>().sharedMesh = _sphereMesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _matAlpha;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            go.SetActive(false);
            return new SmokeFx { Go = go, Root = go.transform, Rend = mr };
        }

        // --------------------- Frame Stepper (Zero Allocations) ---------------------

        void StepFx()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.08f);
            if (dt <= 0f) return;
            AdvanceFlashLights(dt);
            StepVfx(dt);

            // 1. Beams, tracers & lightning bolts
            for (int i = _beamLive.Count - 1; i >= 0; i--)
            {
                var fx = _beamLive[i];
                fx.Age += dt;
                float t = Mathf.Clamp01(fx.Age / fx.Life);
                if (t >= 1f)
                {
                    _beamLive.RemoveAt(i);
                    RecycleBeam(fx);
                    continue;
                }

                WriteBeamGeometry(fx, t);

                float fade = 1f - t * t;
                if (fx.Kind == BeamKind.PrismBeam)
                {
                    float widthFade = Mathf.Lerp(1f, 0.22f, t);
                    fx.Line.startWidth = fx.StartWidth * widthFade;
                    fx.Line.endWidth = fx.EndWidth * widthFade;
                }
                else if (fx.Kind == BeamKind.LightningArc)
                {
                    // Deterministic high-frequency electric flicker
                    float flicker = 0.72f + 0.28f * Mathf.Sin(fx.Age * 75f + fx.Seed);
                    fade *= flicker;
                    fx.Line.startWidth = fx.StartWidth * (1f - 0.55f * t);
                    fx.Line.endWidth = fx.EndWidth * (1f - 0.55f * t);
                }

                Color c = fx.BaseColor;
                c.r *= fade;
                c.g *= fade;
                c.b *= fade;
                c.a *= fade;
                ApplyBeamColor(fx, c);
            }

            // 2. Shockwave rings
            for (int i = _ringLive.Count - 1; i >= 0; i--)
            {
                var fx = _ringLive[i];
                fx.Age += dt;
                float t = Mathf.Clamp01(fx.Age / fx.Life);
                if (t >= 1f)
                {
                    _ringLive.RemoveAt(i);
                    RecycleRing(fx);
                    continue;
                }

                float easeOut = 1f - (1f - t) * (1f - t);
                float s = Mathf.Lerp(fx.StartScale, fx.EndScale, easeOut);
                fx.Root.position = fx.Origin;
                fx.Root.rotation = fx.BaseRot * Quaternion.Euler(0f, fx.Age * fx.SpinSpeed, 0f);
                fx.Root.localScale = new Vector3(s, 1f, s);

                float fade = (1f - t) * (1f - 0.35f * t);
                Color c = fx.BaseColor;
                c.r *= fade;
                c.g *= fade;
                c.b *= fade;
                c.a *= fade;
                ApplyRendererColor(fx.Rend, c);
            }

            // 3. Fireballs, muzzle flashes & sparks
            for (int i = _blastLive.Count - 1; i >= 0; i--)
            {
                var fx = _blastLive[i];
                fx.Age += dt;
                float t = Mathf.Clamp01(fx.Age / fx.Life);
                if (t >= 1f)
                {
                    _blastLive.RemoveAt(i);
                    RecycleBlast(fx);
                    continue;
                }

                float easeOut = 1f - (1f - t) * (1f - t);
                float s = Mathf.Lerp(fx.StartScale, fx.EndScale, easeOut);
                fx.Root.position = fx.Origin + fx.Velocity * (fx.Age * (1f - 0.35f * t));
                fx.Root.localScale = fx.AxisScale * s;

                Color c = Color.Lerp(fx.StartColor, fx.EndColor, t);
                float fade = 1f - t * t;
                c.r *= fade;
                c.g *= fade;
                c.b *= fade;
                c.a *= fade;
                ApplyRendererColor(fx.Rend, c);
            }

            // 4. Billowing smoke plumes
            for (int i = _smokeLive.Count - 1; i >= 0; i--)
            {
                var fx = _smokeLive[i];
                fx.Age += dt;
                float t = Mathf.Clamp01(fx.Age / fx.Life);
                if (t >= 1f)
                {
                    _smokeLive.RemoveAt(i);
                    RecycleSmoke(fx);
                    continue;
                }

                float swirlX = Mathf.Sin(fx.Age * 3.8f + fx.SwirlPhase) * fx.SwirlAmp * t;
                float swirlZ = Mathf.Cos(fx.Age * 3.3f + fx.SwirlPhase) * fx.SwirlAmp * t;
                fx.Root.position = fx.Origin
                    + Vector3.up * (fx.RiseSpeed * fx.Age * (1f - 0.25f * t))
                    + fx.Drift * fx.Age
                    + new Vector3(swirlX, 0f, swirlZ);

                float s = Mathf.Lerp(fx.StartScale, fx.EndScale, Mathf.Sqrt(t));
                fx.Root.localScale = new Vector3(s, s * 0.78f, s);

                // Smooth billow fade-in (0..0.15) then gradual dissolve (0.15..1.0)
                float alphaEnv = t < 0.15f ? (t / 0.15f) : (1f - (t - 0.15f) / 0.85f);
                Color c = fx.BaseColor;
                c.a = fx.BaseColor.a * alphaEnv * alphaEnv;
                ApplyRendererColor(fx.Rend, c);
            }
        }

        void WriteBeamGeometry(BeamFx fx, float t)
        {
            if (fx.Kind == BeamKind.PrismBeam)
            {
                fx.Line.SetPosition(0, fx.Start);
                fx.Line.SetPosition(1, fx.End);
                return;
            }

            if (fx.Kind == BeamKind.ShellTracer || fx.Kind == BeamKind.RifleTracer)
            {
                // Flying streak segment moving rapidly from Start -> End
                float headT = Mathf.Clamp01(t * (1f + fx.StreakFraction));
                float tailT = Mathf.Clamp01(headT - fx.StreakFraction);
                fx.Line.SetPosition(0, Vector3.Lerp(fx.Start, fx.End, tailT));
                fx.Line.SetPosition(1, Vector3.Lerp(fx.Start, fx.End, headT));
                return;
            }

            // Procedural jagged lightning bolt with deterministic sinusoidal + hash offsets
            Vector3 span = fx.End - fx.Start;
            Vector3 axis = span.sqrMagnitude > 0.001f ? span.normalized : Vector3.down;
            Vector3 perpA = Vector3.Cross(axis, Vector3.forward);
            if (perpA.sqrMagnitude < 0.01f) perpA = Vector3.Cross(axis, Vector3.right);
            perpA.Normalize();
            Vector3 perpB = Vector3.Cross(axis, perpA).normalized;

            int stepBand = Mathf.FloorToInt(fx.Age * 24f);
            fx.Points[0] = fx.Start;
            fx.Points[LightningSegments] = fx.End;

            for (int k = 1; k < LightningSegments; k++)
            {
                float frac = k / (float)LightningSegments;
                float envelope = Mathf.Sin(frac * Mathf.PI); // pin endpoints, widest jagged bend mid-bolt
                float waveA = Mathf.Sin(frac * 15.7f + fx.Age * 38f + fx.Seed * 0.13f);
                float hashA = HashSigned(fx.Seed + stepBand * 31, k * 2 + 1);
                float hashB = HashSigned(fx.Seed + stepBand * 31, k * 2 + 2);
                float offA = (hashA * 0.65f + waveA * 0.35f) * fx.JitterAmp * envelope;
                float offB = hashB * fx.JitterAmp * 0.65f * envelope;
                fx.Points[k] = Vector3.Lerp(fx.Start, fx.End, frac) + perpA * offA + perpB * offB;
            }
            fx.Line.SetPositions(fx.Points);
        }

        void RecycleBeam(BeamFx fx)
        {
            fx.Go.SetActive(false);
            _beamIdle.Push(fx);
        }

        void RecycleRing(RingFx fx)
        {
            fx.Go.SetActive(false);
            _ringIdle.Push(fx);
        }

        void RecycleBlast(BlastFx fx)
        {
            fx.Go.SetActive(false);
            _blastIdle.Push(fx);
        }

        void RecycleSmoke(SmokeFx fx)
        {
            fx.Go.SetActive(false);
            _smokeIdle.Push(fx);
        }

        void RecycleAllFx()
        {
            AdvanceFlashLights(float.MaxValue);
            ClearVfx();
            for (int i = _beamLive.Count - 1; i >= 0; i--) RecycleBeam(_beamLive[i]);
            _beamLive.Clear();
            for (int i = _ringLive.Count - 1; i >= 0; i--) RecycleRing(_ringLive[i]);
            _ringLive.Clear();
            for (int i = _blastLive.Count - 1; i >= 0; i--) RecycleBlast(_blastLive[i]);
            _blastLive.Clear();
            for (int i = _smokeLive.Count - 1; i >= 0; i--) RecycleSmoke(_smokeLive[i]);
            _smokeLive.Clear();
        }

        void Play(AudioClip clip)
        {
            if (!MuteSounds && _audio && clip) _audio.PlayOneShot(clip, 0.35f);
        }

        void SetChrome(bool on)
        {
            if (_hpRoot) _hpRoot.gameObject.SetActive(on);
        }

        // --------------------- Procedural Meshes ---------------------

        // Flat annulus / ring mesh on XZ plane for RA2 muzzle & explosion shockwaves
        static Mesh BuildRingMesh(int segments, float innerR, float outerR)
        {
            int vertCount = segments * 2;
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[segments * 6];

            for (int i = 0; i < segments; i++)
            {
                float a = (i / (float)segments) * Mathf.PI * 2f;
                float cs = Mathf.Cos(a);
                float sn = Mathf.Sin(a);
                float rIn = innerR + 0.055f * Mathf.Sin(a * 6f);
                int v0 = i * 2;
                int v1 = v0 + 1;

                verts[v0] = new Vector3(cs * rIn, 0f, sn * rIn);
                verts[v1] = new Vector3(cs * outerR, 0.05f, sn * outerR);
                norms[v0] = Vector3.up;
                norms[v1] = Vector3.up;
                uvs[v0] = new Vector2(i / (float)segments, 0f);
                uvs[v1] = new Vector2(i / (float)segments, 1f);

                int next = ((i + 1) % segments) * 2;
                int t = i * 6;
                tris[t] = v0;
                tris[t + 1] = v1;
                tris[t + 2] = next + 1;
                tris[t + 3] = v0;
                tris[t + 4] = next + 1;
                tris[t + 5] = next;
            }

            var mesh = new Mesh { name = "Feedback/ShockwaveRing" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        // Lightweight procedural UV sphere for fireballs, sparks, and smoke plumes (no Collider overhead)
        static Mesh BuildSphereMesh(int stacks, int slices)
        {
            int vertCount = (stacks + 1) * (slices + 1);
            var verts = new Vector3[vertCount];
            var norms = new Vector3[vertCount];
            var uvs = new Vector2[vertCount];
            var tris = new int[stacks * slices * 6];

            int vi = 0;
            for (int y = 0; y <= stacks; y++)
            {
                float v = y / (float)stacks;
                float phi = v * Mathf.PI;
                float sinPhi = Mathf.Sin(phi);
                float cosPhi = Mathf.Cos(phi);
                for (int x = 0; x <= slices; x++)
                {
                    float u = x / (float)slices;
                    float theta = u * Mathf.PI * 2f;
                    var dir = new Vector3(sinPhi * Mathf.Cos(theta), cosPhi, sinPhi * Mathf.Sin(theta));
                    verts[vi] = dir * 0.5f;
                    norms[vi] = dir;
                    uvs[vi] = new Vector2(u, v);
                    vi++;
                }
            }

            int ti = 0;
            int stride = slices + 1;
            for (int y = 0; y < stacks; y++)
            {
                for (int x = 0; x < slices; x++)
                {
                    int a = y * stride + x;
                    int b = a + stride;
                    tris[ti++] = a;
                    tris[ti++] = b;
                    tris[ti++] = a + 1;
                    tris[ti++] = a + 1;
                    tris[ti++] = b;
                    tris[ti++] = b + 1;
                }
            }

            var mesh = new Mesh { name = "Feedback/FxSphere" };
            mesh.vertices = verts;
            mesh.normals = norms;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }

        static Mesh BuildQuadMesh()
        {
            var mesh = new Mesh { name = "Feedback/HpQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f)
            };
            mesh.normals = new[]
            {
                Vector3.back, Vector3.back, Vector3.back, Vector3.back
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f)
            };
            mesh.triangles = new[] { 0, 2, 1, 0, 3, 2 };
            mesh.RecalculateBounds();
            return mesh;
        }

        // --------------------- Unit Geometry & Deterministic Helpers ---------------------

        static float MuzzleHeight(string defId, bool isBuilding) => defId switch
        {
            "tank" => 11.2f,
            "sniper" => 9.2f,
            "bunker" => 7.2f,
            "miner" => 9.5f,
            "hq" => 22.0f,
            _ => isBuilding ? 8.5f : 9.0f
        };

        static float MuzzleForwardOffset(string defId) => defId switch
        {
            "tank" => 13.5f,
            "bunker" => 10.5f,
            "sniper" => 9.0f,
            "miner" => 7.5f,
            _ => 5.5f
        };

        static float ImpactHeight(string defId, bool isBuilding) => defId switch
        {
            "hq" => 16.0f,
            "bunker" => 7.0f,
            "tank" => 8.2f,
            "miner" => 7.5f,
            _ => isBuilding ? 8.0f : 7.0f
        };

        static float SmokeAnchorHeight(string defId, bool isBuilding) => defId switch
        {
            "hq" => 26.0f,
            "bunker" => 10.5f,
            "tank" => 12.5f,
            "miner" => 11.5f,
            _ => isBuilding ? 12.0f : 9.5f
        };

        static float MaxWeaponVisualRange(string defId) => defId switch
        {
            "sniper" => 44f,
            "bunker" => 34f,
            "tank" => 34f,
            _ => 28f
        };

        static float EngagedVisualRange(string defId) => defId switch
        {
            "sniper" => 28f,
            "bunker" => 21f,
            "tank" => 21f,
            _ => 17f
        };

        static int MinVisualCooldownTicks(string defId) => defId switch
        {
            "tank" => 14,
            "sniper" => 12,
            "bunker" => 8,
            "miner" => 8,
            _ => 4
        };

        static int WeaponCadenceTicks(string defId) => defId switch
        {
            "tank" => 20,
            "sniper" => 18,
            "bunker" => 11,
            "miner" => 10,
            _ => 6
        };

        static uint HashU32(uint x)
        {
            x ^= x >> 16;
            x *= 0x7FEB352Du;
            x ^= x >> 15;
            x *= 0x846CA68Bu;
            x ^= x >> 16;
            return x;
        }

        static float Hash01(int a, int b)
        {
            uint h = HashU32((uint)a * 2654435761u ^ ((uint)b * 2246822519u + 0x9E3779B9u));
            return (h & 0x00FFFFFFu) * (1f / 16777215f);
        }

        static float HashSigned(int a, int b) => Hash01(a, b) * 2f - 1f;

        static int HashMod(int id, int mod)
        {
            if (mod <= 1) return 0;
            uint h = HashU32((uint)id * 2654435761u);
            return (int)(h % (uint)mod);
        }

        static void DisposeObj(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }

        void OnDestroy()
        {
            DisposeVfx();
            if (_fxRoot) DisposeObj(_fxRoot.gameObject);
            if (_hpRoot) DisposeObj(_hpRoot.gameObject);
            for (int i = 0; i < _ownedMats.Count; i++) DisposeObj(_ownedMats[i]);
            _ownedMats.Clear();
            DisposeObj(_ringMesh);
            DisposeObj(_sphereMesh);
            DisposeObj(_quadMesh);
            DisposeObj(_hitClip);
            DisposeObj(_deathClip);
            DisposeObj(_captureClip);
        }
    }
}
