using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.Presentation
{
    // Drives 1 (hull/building) or 2 (hull + turret) HD-2D lit billboard planes via MaterialPropertyBlock.
    // Zero per-frame allocations, zero simulation-world dependency, deterministic from PresentationFrame.UnitView.
    public sealed class UnitSpriteRig : MonoBehaviour
    {
        static readonly int FrameUvId = Shader.PropertyToID("_FrameUV");
        static readonly int TeamColorId = Shader.PropertyToID("_TeamColor");
        static readonly int HitFlashId = Shader.PropertyToID("_HitFlash");
        static readonly int DamageLevelId = Shader.PropertyToID("_DamageLevel");

        MeshFilter hullFilter;
        MeshRenderer hullRenderer;
        Transform hullTransform;

        MeshFilter turretFilter;
        MeshRenderer turretRenderer;
        Transform turretTransform;

        MeshFilter shadowFilter;
        MeshRenderer shadowRenderer;
        Transform shadowTransform;
        static Mesh sharedShadowQuad;
        static Material sharedShadowMat;
        static Texture2D sharedShadowTex;

        MaterialPropertyBlock hullBlock;
        MaterialPropertyBlock turretBlock;

        UnitSpriteDef activeDef;
        Color activeTeamColor = Color.white;
        float lastHp = -1f;
        float hitFlash;

        public UnitSpriteDef ActiveDef => activeDef;
        public Vector4 LastHullFrameUV { get; private set; } = new Vector4(1f, 1f, 0f, 0f);
        public Vector4 LastTurretFrameUV { get; private set; } = new Vector4(1f, 1f, 0f, 0f);
        public float LastDamageLevel { get; private set; }
        public bool HasActiveTurret => activeDef != null && activeDef.HasTurret && turretRenderer != null && turretRenderer.enabled;

        public void Bind(
            UnitSpriteDef def,
            Mesh sharedQuad,
            Material hullMaterial,
            Material turretMaterial,
            Color teamColor)
        {
            EnsureNodes(sharedQuad);
            activeDef = def;
            activeTeamColor = teamColor;
            lastHp = -1f;
            hitFlash = 0f;
            LastDamageLevel = 0f;

            hullTransform.localPosition = new Vector3(0f, def.GroundOffset, 0f);
            hullTransform.localScale = new Vector3(def.WorldSize.x, def.WorldSize.y, 1f);
            hullRenderer.sharedMaterial = hullMaterial;
            hullRenderer.enabled = true;
            BindContactShadow(def);

            bool useTurret = def.HasTurret && def.Turret.IsValid && turretMaterial != null;
            if (useTurret)
            {
                turretTransform.localPosition = new Vector3(
                    def.Turret.LocalOffset.x,
                    def.GroundOffset + def.Turret.LocalOffset.y,
                    def.Turret.LocalOffset.z);
                turretTransform.localScale = new Vector3(def.WorldSize.x, def.WorldSize.y, 1f);
                turretRenderer.sharedMaterial = turretMaterial;
                turretRenderer.enabled = true;
            }
            else if (turretRenderer != null)
            {
                turretRenderer.enabled = false;
            }

            ApplyDefaultBillboard(null);
            ApplyLayerProps(hullRenderer, hullBlock,
                UnitSpriteDef.ComputeFrameUV(0f, def.Hull.Directions, def.Hull.Cols, def.Hull.Rows),
                teamColor, 0f, 0f);
            if (useTurret)
            {
                ApplyLayerProps(turretRenderer, turretBlock,
                    UnitSpriteDef.ComputeFrameUV(0f, def.Turret.Directions, def.Turret.Cols, def.Turret.Rows),
                    teamColor, 0f, 0f);
            }
        }

        public void Sync(in UnitView view, Camera cam, float deltaTime)
        {
            if (activeDef == null || hullRenderer == null) return;

            ApplyDefaultBillboard(cam);

            if (lastHp >= 0f && view.Hp < lastHp - 0.01f)
                hitFlash = 1f;
            else if (hitFlash > 0f)
                hitFlash = Mathf.Max(0f, hitFlash - Mathf.Max(0f, deltaTime) * 6.5f);
            lastHp = view.Hp;

            float maxHp = Mathf.Max(1f, view.MaxHp);
            float damageRatio = 1f - Mathf.Clamp01(view.Hp / maxHp);
            LastDamageLevel = damageRatio;

            float hullAngle = ResolveHullAngle(in view);
            LastHullFrameUV = UnitSpriteDef.ComputeFrameUV(
                hullAngle, activeDef.Hull.Directions, activeDef.Hull.Cols, activeDef.Hull.Rows);
            ApplyLayerProps(hullRenderer, hullBlock, LastHullFrameUV, activeTeamColor, hitFlash, damageRatio);

            if (HasActiveTurret)
            {
                LastTurretFrameUV = UnitSpriteDef.ComputeFrameUV(
                    view.TurretAngle, activeDef.Turret.Directions, activeDef.Turret.Cols, activeDef.Turret.Rows);
                ApplyLayerProps(turretRenderer, turretBlock, LastTurretFrameUV, activeTeamColor, hitFlash, damageRatio);
            }
        }

        public void ResetForPool()
        {
            activeDef = null;
            lastHp = -1f;
            hitFlash = 0f;
            LastDamageLevel = 0f;
            LastHullFrameUV = new Vector4(1f, 1f, 0f, 0f);
            LastTurretFrameUV = new Vector4(1f, 1f, 0f, 0f);
            if (hullRenderer != null) hullRenderer.enabled = false;
            if (turretRenderer != null) turretRenderer.enabled = false;
            if (shadowRenderer != null) shadowRenderer.enabled = false;
        }

        void BindContactShadow(UnitSpriteDef def)
        {
            EnsureShadowNode();
            float span = Mathf.Max(def.WorldSize.x, def.WorldSize.y);
            shadowTransform.localPosition = new Vector3(0f, 0.04f, 0f);
            shadowTransform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shadowTransform.localScale = new Vector3(span * 0.92f, span * 0.58f, 1f);
            shadowRenderer.enabled = true;
        }

        void EnsureShadowNode()
        {
            if (shadowTransform != null) return;
            var go = new GameObject("HD2D_ContactShadow");
            shadowTransform = go.transform;
            shadowTransform.SetParent(transform, false);
            shadowFilter = go.AddComponent<MeshFilter>();
            shadowRenderer = go.AddComponent<MeshRenderer>();
            shadowFilter.sharedMesh = EnsureShadowQuad();
            shadowRenderer.sharedMaterial = EnsureShadowMaterial();
            shadowRenderer.shadowCastingMode = ShadowCastingMode.Off;
            shadowRenderer.receiveShadows = false;
            shadowRenderer.lightProbeUsage = LightProbeUsage.Off;
            shadowRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        static Mesh EnsureShadowQuad()
        {
            if (sharedShadowQuad) return sharedShadowQuad;
            sharedShadowQuad = new Mesh { name = "HD2D_ContactShadowQuad" };
            sharedShadowQuad.vertices = new[]
            {
                new Vector3(-0.5f, -0.5f, 0f),
                new Vector3( 0.5f, -0.5f, 0f),
                new Vector3(-0.5f,  0.5f, 0f),
                new Vector3( 0.5f,  0.5f, 0f),
            };
            sharedShadowQuad.uv = new[]
            {
                new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f)
            };
            sharedShadowQuad.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            sharedShadowQuad.RecalculateBounds();
            return sharedShadowQuad;
        }

        static Material EnsureShadowMaterial()
        {
            if (sharedShadowMat) return sharedShadowMat;
            const int n = 64;
            sharedShadowTex = new Texture2D(n, n, TextureFormat.RGBA32, false)
            {
                name = "HD2D_ContactShadowTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            var px = new Color32[n * n];
            float cx = (n - 1) * 0.5f;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = (x - cx) / cx;
                float dy = (y - cx) / cx;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a = Mathf.Clamp01(1f - r);
                a = a * a * 0.78f;
                px[y * n + x] = new Color32(8, 10, 12, (byte)Mathf.RoundToInt(a * 255f));
            }
            sharedShadowTex.SetPixels32(px);
            sharedShadowTex.Apply(false, true);
            var shader = Shader.Find("Sprites/Default")
                         ?? Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Unlit/Transparent");
            sharedShadowMat = new Material(shader) { name = "HD2D_ContactShadow" };
            if (sharedShadowMat.HasProperty("_MainTex")) sharedShadowMat.SetTexture("_MainTex", sharedShadowTex);
            if (sharedShadowMat.HasProperty("_BaseMap")) sharedShadowMat.SetTexture("_BaseMap", sharedShadowTex);
            if (sharedShadowMat.HasProperty("_Color")) sharedShadowMat.SetColor("_Color", Color.white);
            if (sharedShadowMat.HasProperty("_BaseColor")) sharedShadowMat.SetColor("_BaseColor", Color.white);
            sharedShadowMat.renderQueue = 2450;
            return sharedShadowMat;
        }

        static float ResolveHullAngle(in UnitView view)
        {
            if (!view.IsBuilding && view.Velocity.sqrMagnitude > 0.0001f)
                return Mathf.Atan2(view.Velocity.x, view.Velocity.y) * Mathf.Rad2Deg;
            return view.FacingAngle;
        }

        void ApplyDefaultBillboard(Camera cam)
        {
            Quaternion rot = cam != null
                ? cam.transform.rotation
                : Quaternion.Euler(56f, 0f, 0f);
            if (hullTransform != null) hullTransform.rotation = rot;
            if (turretTransform != null && turretRenderer != null && turretRenderer.enabled)
                turretTransform.rotation = rot;
        }

        static void ApplyLayerProps(
            MeshRenderer renderer,
            MaterialPropertyBlock block,
            Vector4 frameUv,
            Color teamColor,
            float flash,
            float damage)
        {
            block.Clear();
            block.SetVector(FrameUvId, frameUv);
            block.SetColor(TeamColorId, teamColor);
            block.SetFloat(HitFlashId, flash);
            block.SetFloat(DamageLevelId, damage);
            renderer.SetPropertyBlock(block);
        }

        void EnsureNodes(Mesh sharedQuad)
        {
            if (hullBlock == null) hullBlock = new MaterialPropertyBlock();
            if (turretBlock == null) turretBlock = new MaterialPropertyBlock();

            if (hullTransform == null)
            {
                var go = new GameObject("HD2D_Hull");
                hullTransform = go.transform;
                hullTransform.SetParent(transform, false);
                hullFilter = go.AddComponent<MeshFilter>();
                hullRenderer = go.AddComponent<MeshRenderer>();
                ConfigureRenderer(hullRenderer);
            }
            hullFilter.sharedMesh = sharedQuad;

            if (turretTransform == null)
            {
                var go = new GameObject("HD2D_Turret");
                turretTransform = go.transform;
                turretTransform.SetParent(transform, false);
                turretFilter = go.AddComponent<MeshFilter>();
                turretRenderer = go.AddComponent<MeshRenderer>();
                ConfigureRenderer(turretRenderer);
                turretRenderer.enabled = false;
            }
            turretFilter.sharedMesh = sharedQuad;
        }

        static void ConfigureRenderer(MeshRenderer r)
        {
            r.shadowCastingMode = ShadowCastingMode.On;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }
    }
}
