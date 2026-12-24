using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.Presentation
{
    /// <summary>
    /// Pooled URP particle layers for combat VFX (flipbook fireballs, painted smoke, fire, sparks, debris,
    /// shockwaves, scorch decals, muzzle flashes, glints, order markers). One ParticleSystem per layer, all
    /// emission is explicit through <see cref="Emit"/> with hash-derived parameters, so effects never touch
    /// simulation state or any global RNG. Textures/shader live in Assets/Art/VFX/Resources/VFX (procedural,
    /// tools/art/vfx/gen_vfx_textures.py). If the shader or a texture is missing, <see cref="Ready"/> stays false
    /// and BattleFeedback keeps its legacy mesh FX.
    /// </summary>
    public sealed class VfxParticles
    {
        public enum Layer : byte
        {
            Scorch, Smoke, Fireball, Fire, Debris, Shock, Glow, Spark, Muzzle, Star, Marker, Count
        }

        public const string ResourceDir = "VFX/";
        public const string ShaderName = "GlobalFire/VFX/Particle";

        /// <summary>Hard cap per layer (sum = total live-particle budget, ~1.3k quads).</summary>
        static readonly int[] Caps = { 40, 220, 72, 110, 120, 24, 120, 320, 40, 90, 12 };

        public bool Ready { get; private set; }

        Transform _root;
        readonly ParticleSystem[] _systems = new ParticleSystem[(int)Layer.Count];
        readonly List<Object> _owned = new(32);
        static readonly List<ParticleSystemVertexStream> FlipbookStreams = new()
        {
            ParticleSystemVertexStream.Position,
            ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV,
            ParticleSystemVertexStream.UV2,
            ParticleSystemVertexStream.AnimBlend
        };

        static readonly List<ParticleSystemVertexStream> PlainStreams = new()
        {
            ParticleSystemVertexStream.Position,
            ParticleSystemVertexStream.Color,
            ParticleSystemVertexStream.UV
        };

        public Material ArcMaterial { get; private set; }
        public Material BeamMaterial { get; private set; }

        public VfxParticles(Transform parent)
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null || !shader.isSupported) return;

            var root = new GameObject("VfxParticles").transform;
            root.SetParent(parent, false);
            _root = root;
            var ground = new GameObject("VfxGroundPlane").transform;
            ground.SetParent(root, false);
            ground.position = new Vector3(0f, 0.4f, 0f);

            for (int i = 0; i < (int)Layer.Count; i++)
            {
                var layer = (Layer)i;
                var tex = Resources.Load<Texture2D>(ResourceDir + TextureFor(layer));
                if (tex == null) { Dispose(); return; }
                tex.wrapMode = TextureWrapMode.Clamp;
                var mat = MakeMaterial(shader, tex, "VFX/" + layer, IntensityFor(layer), QueueFor(layer));
                _systems[i] = Build(root, layer, mat, ground);
            }

            var arcTex = Resources.Load<Texture2D>(ResourceDir + "vfx_arc");
            var beamTex = Resources.Load<Texture2D>(ResourceDir + "vfx_beam");
            if (arcTex == null || beamTex == null) { Dispose(); return; }
            arcTex.wrapMode = TextureWrapMode.Repeat;
            beamTex.wrapMode = TextureWrapMode.Clamp;
            ArcMaterial = MakeMaterial(shader, arcTex, "VFX/Arc", 1.0f, 3020);
            ArcMaterial.mainTextureScale = new Vector2(0.06f, 1f); // LineTextureMode.Tile: one arc tile per ~16 m
            BeamMaterial = MakeMaterial(shader, beamTex, "VFX/Beam", 1.0f, 3020);
            Ready = true;
        }

        static string TextureFor(Layer l) => l switch
        {
            Layer.Scorch => "vfx_scorch",
            Layer.Smoke => "vfx_smoke_8x8",
            Layer.Fireball => "vfx_explosion_8x8",
            Layer.Fire => "vfx_fire_8x8",
            Layer.Debris => "vfx_debris_4x4",
            Layer.Shock => "vfx_shockwave",
            Layer.Glow => "vfx_glow",
            Layer.Spark => "vfx_spark",
            Layer.Muzzle => "vfx_muzzle_4x1",
            Layer.Star => "vfx_star",
            _ => "vfx_marker"
        };

        // Values above 1 push the premultiplied colour into HDR so URP Bloom picks up fire / flashes.
        static float IntensityFor(Layer l) => l switch
        {
            Layer.Fireball => 1.9f,
            Layer.Fire => 2.2f,
            Layer.Glow => 2.6f,
            Layer.Spark => 3.0f,
            Layer.Muzzle => 2.8f,
            Layer.Star => 2.6f,
            Layer.Shock => 1.4f,
            Layer.Marker => 1.6f,
            _ => 1.0f
        };

        // Scorch decals draw first (depth-tested under unit standees); additive light on top.
        static int QueueFor(Layer l) => l switch
        {
            Layer.Scorch => 2990,
            Layer.Smoke => 3010,
            Layer.Debris => 3011,
            Layer.Fireball => 3012,
            Layer.Fire => 3013,
            Layer.Shock => 3005,
            Layer.Marker => 3004,
            _ => 3030
        };

        Material MakeMaterial(Shader shader, Texture2D tex, string name, float intensity, int queue)
        {
            var m = new Material(shader) { name = name, mainTexture = tex, renderQueue = queue };
            m.SetFloat("_Intensity", intensity);
            _owned.Add(m);
            return m;
        }

        ParticleSystem Build(Transform root, Layer layer, Material mat, Transform ground)
        {
            var go = new GameObject("Vfx_" + layer);
            go.SetActive(false);
            go.transform.SetParent(root, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.playOnAwake = false;
            main.duration = 1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.useUnscaledTime = true;
            main.maxParticles = Caps[(int)layer];
            main.startSpeed = 0f;
            main.startLifetime = 1f;
            main.startSize = 1f;
            main.gravityModifier = layer switch
            {
                Layer.Debris => 6.5f,
                Layer.Spark => 2.2f,
                _ => 0f
            };

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sortMode = layer == Layer.Smoke || layer == Layer.Fireball || layer == Layer.Fire
                ? ParticleSystemSortMode.YoungestInFront
                : ParticleSystemSortMode.None;
            r.minParticleSize = 0f;
            r.maxParticleSize = 4f; // fraction of the viewport; big explosions must not clamp
            switch (layer)
            {
                case Layer.Scorch:
                case Layer.Shock:
                case Layer.Marker:
                    r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                    break;
                case Layer.Spark:
                    r.renderMode = ParticleSystemRenderMode.Stretch;
                    r.velocityScale = 0.045f;
                    r.lengthScale = 1.6f;
                    break;
                default:
                    r.renderMode = ParticleSystemRenderMode.Billboard;
                    break;
            }

            // Flipbooks with frame blending
            var tsa = ps.textureSheetAnimation;
            switch (layer)
            {
                case Layer.Smoke:
                case Layer.Fireball:
                case Layer.Fire:
                    tsa.enabled = true;
                    tsa.numTilesX = 8;
                    tsa.numTilesY = 8;
                    tsa.animation = ParticleSystemAnimationType.WholeSheet;
                    tsa.frameOverTime = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0f, 1f, 1f));
                    tsa.cycleCount = 1;
                    r.SetActiveVertexStreams(FlipbookStreams);
                    mat.EnableKeyword("GF_FLIPBOOK_BLEND");
                    break;
                case Layer.Debris:
                    tsa.enabled = true;
                    tsa.numTilesX = 4;
                    tsa.numTilesY = 4;
                    tsa.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                    tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 15.99f);
                    break;
                case Layer.Muzzle:
                    tsa.enabled = true;
                    tsa.numTilesX = 4;
                    tsa.numTilesY = 1;
                    tsa.frameOverTime = new ParticleSystem.MinMaxCurve(0f);
                    tsa.startFrame = new ParticleSystem.MinMaxCurve(0f, 3.99f);
                    break;
            }

            if (!mat.IsKeywordEnabled("GF_FLIPBOOK_BLEND")) r.SetActiveVertexStreams(PlainStreams);

            // Size over lifetime
            var sol = ps.sizeOverLifetime;
            AnimationCurve size = layer switch
            {
                Layer.Smoke => new AnimationCurve(new Keyframe(0f, 0.45f), new Keyframe(0.35f, 0.95f), new Keyframe(1f, 1.35f)),
                Layer.Fireball => new AnimationCurve(new Keyframe(0f, 0.85f), new Keyframe(1f, 1.15f)),
                Layer.Fire => new AnimationCurve(new Keyframe(0f, 0.8f), new Keyframe(1f, 1.15f)),
                Layer.Glow => new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.12f, 1f), new Keyframe(1f, 0.35f)),
                Layer.Spark => new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.25f)),
                Layer.Shock => new AnimationCurve(new Keyframe(0f, 0.12f, 0f, 3.2f), new Keyframe(1f, 1f, 0f, 0f)),
                Layer.Scorch => new AnimationCurve(new Keyframe(0f, 0.55f), new Keyframe(0.02f, 1f), new Keyframe(1f, 1.04f)),
                Layer.Muzzle => new AnimationCurve(new Keyframe(0f, 0.65f), new Keyframe(0.35f, 1.1f), new Keyframe(1f, 0.8f)),
                Layer.Star => new AnimationCurve(new Keyframe(0f, 0f), new Keyframe(0.3f, 1f), new Keyframe(1f, 0f)),
                Layer.Marker => new AnimationCurve(new Keyframe(0f, 1.7f, 0f, -3.5f), new Keyframe(0.45f, 0.85f), new Keyframe(1f, 0.95f)),
                _ => null
            };
            if (size != null)
            {
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, size);
            }

            // Colour/alpha envelope over lifetime (vertex alpha scales premultiplied rgb and occlusion together)
            var col = ps.colorOverLifetime;
            Gradient g = layer switch
            {
                Layer.Smoke => Fade(0.10f, 0.55f),
                Layer.Fireball => Fade(0.0f, 0.92f),
                Layer.Fire => Fade(0.08f, 0.8f),
                Layer.Glow => Fade(0.0f, 0.15f),
                Layer.Spark => Fade(0.0f, 0.6f),
                Layer.Debris => Fade(0.0f, 0.8f),
                Layer.Shock => Fade(0.0f, 0.25f),
                Layer.Scorch => Fade(0.02f, 0.72f),
                Layer.Muzzle => Fade(0.0f, 0.3f),
                Layer.Marker => Fade(0.0f, 0.55f),
                _ => null
            };
            if (g != null)
            {
                col.enabled = true;
                col.color = new ParticleSystem.MinMaxGradient(g);
            }

            // Air drag on smoke / sparks / fire so bursts decelerate naturally
            if (layer == Layer.Smoke || layer == Layer.Spark || layer == Layer.Fire || layer == Layer.Fireball || layer == Layer.Glow)
            {
                var lv = ps.limitVelocityOverLifetime;
                lv.enabled = true;
                lv.limit = new ParticleSystem.MinMaxCurve(1000f);
                lv.drag = new ParticleSystem.MinMaxCurve(layer == Layer.Spark ? 1.2f : layer == Layer.Smoke ? 0.9f : 2.0f);
                lv.multiplyDragByParticleSize = false;
                lv.multiplyDragByParticleVelocity = false;
            }

            if (layer == Layer.Debris)
            {
                var c = ps.collision;
                c.enabled = true;
                c.type = ParticleSystemCollisionType.Planes;
                c.SetPlane(0, ground);
                c.bounce = new ParticleSystem.MinMaxCurve(0.28f);
                c.dampen = new ParticleSystem.MinMaxCurve(0.55f);
                c.lifetimeLoss = new ParticleSystem.MinMaxCurve(0f);
                c.radiusScale = 0.25f;
                c.sendCollisionMessages = false;
            }

            main.useUnscaledTime = true;
            ps.useAutoRandomSeed = false;
            ps.randomSeed = 0x6F1A3u + (uint)layer * 7919u;
            go.SetActive(true);
            ps.Play(false);
            return ps;
        }

        static Gradient Fade(float fadeIn, float holdUntil)
        {
            var gr = new Gradient();
            var ak = fadeIn > 0f
                ? new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, fadeIn), new GradientAlphaKey(1f, Mathf.Max(fadeIn + 0.01f, holdUntil)), new GradientAlphaKey(0f, 1f) }
                : new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, Mathf.Max(0.01f, holdUntil)), new GradientAlphaKey(0f, 1f) };
            gr.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) }, ak);
            return gr;
        }

        /// <summary>Emit one particle. All variation must come from the caller's hash of frame data.</summary>
        public void Emit(Layer layer, Vector3 position, Vector3 velocity, float size, float life, Color32 color,
            float rotationDeg, float angularVelocityDeg, uint seed)
        {
            if (!Ready) return;
            var ps = _systems[(int)layer];
            if (ps == null) return;
            var ep = new ParticleSystem.EmitParams
            {
                position = position,
                velocity = velocity,
                startSize = size,
                startLifetime = Mathf.Max(0.02f, life),
                startColor = color,
                rotation = rotationDeg,
                angularVelocity = angularVelocityDeg,
                randomSeed = seed | 1u,
                applyShapeToPosition = false
            };
            ps.Emit(ep, 1);
        }

        public int LiveParticles
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _systems.Length; i++)
                    if (_systems[i] != null) n += _systems[i].particleCount;
                return n;
            }
        }

        public int LiveIn(Layer layer) => _systems[(int)layer] != null ? _systems[(int)layer].particleCount : 0;

        public static int TotalCap
        {
            get { int n = 0; for (int i = 0; i < Caps.Length; i++) n += Caps[i]; return n; }
        }

        public void Clear()
        {
            for (int i = 0; i < _systems.Length; i++)
                if (_systems[i] != null) _systems[i].Clear(false);
        }

        public void Dispose()
        {
            Ready = false;
            for (int i = 0; i < _systems.Length; i++) _systems[i] = null;
            if (_root != null) Destroy(_root.gameObject);
            _root = null;
            foreach (var o in _owned) Destroy(o);
            _owned.Clear();
            ArcMaterial = null;
            BeamMaterial = null;
        }

        static void Destroy(Object o)
        {
            if (!o) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }
    }
}
