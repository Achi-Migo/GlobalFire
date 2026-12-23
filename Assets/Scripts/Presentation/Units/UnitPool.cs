using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.Presentation
{
    // One visible renderer per token, one mesh per silhouette, one PBR military paint per side.
    // Supports optional HD-2D multi-direction UnitSpriteRig via UnitSpriteCatalog, falling back
    // seamlessly to procedural TokenMesh when no sprite definition is registered for a DefId.
    public sealed class UnitPool : MonoBehaviour
    {
        readonly Stack<Transform> idle = new();
        readonly Dictionary<Transform, MeshRenderer> renderers = new();
        readonly Dictionary<Transform, UnitSpriteRig> activeRigs = new();
        readonly HashSet<Transform> leased = new();
        readonly Dictionary<string, Mesh> shapes = new();
        readonly Dictionary<string, Material> spriteMaterials = new();
        readonly Material[] paints = new Material[3];
        readonly Texture2D[] palettes = new Texture2D[3];
        Texture2D metallicGlossAtlas;
        Texture2D detailAlbedoMap;
        Texture2D bumpMap;
        Mesh sharedSpriteQuad;
        UnitSpriteCatalog spriteCatalog;
        bool triedResourceCatalog;
        bool hasExplicitCatalog;

        public int Peak { get; private set; }

        public bool UseHd2dSprites { get; set; } = true;

        public UnitSpriteCatalog SpriteCatalog
        {
            get
            {
                if (!UseHd2dSprites && !hasExplicitCatalog)
                    return null;
                if (!spriteCatalog && UseHd2dSprites && !triedResourceCatalog && Application.isPlaying)
                {
                    triedResourceCatalog = true;
                    spriteCatalog = Resources.Load<UnitSpriteCatalog>(UnitSpriteCatalog.DefaultResourcePath);
                }
                return spriteCatalog;
            }
            set
            {
                spriteCatalog = value;
                triedResourceCatalog = true;
                hasExplicitCatalog = value != null;
            }
        }

        public Transform Rent(int id, string defId, int ownerId)
        {
            int side = ownerId == 0 ? 0 : ownerId == 1 ? 1 : 2;

            Transform t = null;
            while (idle.Count != 0 && !t) t = idle.Pop();
            if (!t)
            {
                t = new GameObject("Token").transform;
                t.SetParent(transform, false);
                t.gameObject.AddComponent<MeshFilter>();
                var renderer = t.gameObject.AddComponent<MeshRenderer>();
                renderer.shadowCastingMode = ShadowCastingMode.On;
                renderer.receiveShadows = true;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                renderers.Add(t, renderer);
            }
            t.name = $"{defId}#{id}";
            t.localPosition = Vector3.zero;
            t.localScale = Vector3.one;

            var catalog = SpriteCatalog;
            if (catalog != null && catalog.TryGet(defId, out var spriteDef))
            {
                t.localRotation = Quaternion.identity;
                renderers[t].enabled = false;
                var rig = t.GetComponent<UnitSpriteRig>();
                if (!rig) rig = t.gameObject.AddComponent<UnitSpriteRig>();

                var quad = EnsureSharedSpriteQuad();
                var hullMat = GetOrCreateSpriteMaterial(spriteDef.DefId, "hull", spriteDef.Hull);
                Material turretMat = spriteDef.HasTurret && spriteDef.Turret.IsValid
                    ? GetOrCreateSpriteMaterial(spriteDef.DefId, "turret", spriteDef.Turret)
                    : null;
                rig.Bind(spriteDef, quad, hullMat, turretMat, catalog.ResolveTeamColor(ownerId));
                activeRigs[t] = rig;
            }
            else
            {
                if (activeRigs.TryGetValue(t, out var oldRig))
                {
                    oldRig.ResetForPool();
                    activeRigs.Remove(t);
                }
                else
                {
                    var existingRig = t.GetComponent<UnitSpriteRig>();
                    if (existingRig) existingRig.ResetForPool();
                }

                string kind = defId switch
                {
                    "hq" or "bunker" or "miner" or "tank" or "sniper" => defId,
                    _ => "rifle"
                };
                if (!shapes.TryGetValue(kind, out var mesh))
                    shapes.Add(kind, mesh = TokenMesh.Build(kind));
                if (!paints[side]) CreatePaint(side);

                t.localRotation = side == 1 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
                t.GetComponent<MeshFilter>().sharedMesh = mesh;
                renderers[t].sharedMaterial = paints[side];
                renderers[t].enabled = true;
            }

            t.gameObject.SetActive(true);
            leased.Add(t);
            Peak = Mathf.Max(Peak, leased.Count);
            return t;
        }

        public bool SyncUnit(Transform t, in UnitView view, Camera cam, float deltaTime)
        {
            if (!t || !activeRigs.TryGetValue(t, out var rig) || !rig) return false;
            rig.Sync(in view, cam, deltaTime);
            return true;
        }

        public void Release(Transform t)
        {
            if (!t || !leased.Remove(t)) return;
            if (activeRigs.TryGetValue(t, out var rig))
            {
                if (rig) rig.ResetForPool();
                activeRigs.Remove(t);
            }
            t.gameObject.SetActive(false);
            idle.Push(t);
        }

        Material GetOrCreateSpriteMaterial(string defId, string part, in SpriteAtlasLayer layer)
        {
            string key = $"{defId}:{part}";
            if (spriteMaterials.TryGetValue(key, out var existing) && existing)
                return existing;

            var templateMat = Resources.Load<Material>("HD2D/HD2D_UnitLit_Template");
            var shader = (templateMat != null ? templateMat.shader : null)
                      ?? Shader.Find("GlobalFire/HD2D/UnitLit")
                      ?? Shader.Find("Universal Render Pipeline/Lit")
                      ?? Shader.Find("Standard");
            var mat = new Material(shader)
            {
                name = $"HD2D_{defId}_{part}",
                enableInstancing = true
            };
            if (layer.Albedo && mat.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", layer.Albedo);
            if (layer.Normal && mat.HasProperty("_NormalMap")) mat.SetTexture("_NormalMap", layer.Normal);
            if (layer.Mste && mat.HasProperty("_MSTEMap")) mat.SetTexture("_MSTEMap", layer.Mste);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", Color.white);
            spriteMaterials[key] = mat;
            return mat;
        }

        Mesh EnsureSharedSpriteQuad()
        {
            if (sharedSpriteQuad) return sharedSpriteQuad;
            var mesh = new Mesh { name = "HD2D_UnitQuad" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, 0f),
                new Vector3( 0.5f, 0f, 0f),
                new Vector3(-0.5f, 1f, 0f),
                new Vector3( 0.5f, 1f, 0f),
            };
            mesh.normals = new[]
            {
                -Vector3.forward, -Vector3.forward, -Vector3.forward, -Vector3.forward
            };
            mesh.tangents = new[]
            {
                new Vector4(1f, 0f, 0f, -1f),
                new Vector4(1f, 0f, 0f, -1f),
                new Vector4(1f, 0f, 0f, -1f),
                new Vector4(1f, 0f, 0f, -1f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
            };
            mesh.triangles = new[] { 0, 2, 1, 2, 3, 1 };
            mesh.RecalculateBounds();
            sharedSpriteQuad = mesh;
            return sharedSpriteQuad;
        }

        void CreatePaint(int side)
        {
            EnsureSharedSurfaceMaps();
            var palette = palettes[side] = TokenMesh.Palette(side);
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var mat = paints[side] = new Material(shader)
            {
                name = "MilitarySteel / " + side,
                enableInstancing = true
            };

            mat.SetTexture("_BaseMap", palette);
            mat.SetColor("_BaseColor", Color.white);
            // Painted military steel baseline: modulated per-swatch by metallicGlossAtlas
            // so armor catches sunlight & storm lightning while rubber/concrete stay matte.
            mat.SetFloat("_Metallic", 0.35f);
            mat.SetFloat("_Smoothness", 0.58f);
            mat.SetTexture("_MetallicGlossMap", metallicGlossAtlas);
            mat.EnableKeyword("_METALLICSPECGLOSSMAP");

            mat.SetTexture("_BumpMap", bumpMap);
            mat.SetFloat("_BumpScale", 0.32f);
            mat.EnableKeyword("_NORMALMAP");

            mat.SetTexture("_DetailAlbedoMap", detailAlbedoMap);
            mat.SetTextureScale("_DetailAlbedoMap", new Vector2(8f, 4f));
            mat.SetFloat("_DetailAlbedoMapScale", 0.42f);
            mat.EnableKeyword("_DETAIL_MULX2");

            mat.SetFloat("_SpecularHighlights", 1f);
            mat.SetFloat("_EnvironmentReflections", 1f);
        }

        void EnsureSharedSurfaceMaps()
        {
            if (!metallicGlossAtlas) metallicGlossAtlas = TokenMesh.MetallicGlossAtlas();
            if (!detailAlbedoMap) detailAlbedoMap = CreateDetailAlbedo();
            if (!bumpMap) bumpMap = CreateMicroBump();
        }

        static Texture2D CreateDetailAlbedo()
        {
            // 256x256 linear procedural metallic wear map centered at 0.5 linear (neutral for _DETAIL_MULX2).
            const int size = 256;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int rowBase = y * size;
                float scratchRow = (Hash01(0, y, 71) - 0.5f) * 0.06f;
                for (int x = 0; x < size; x++)
                {
                    float fine = (Hash01(x, y, 13) - 0.5f) * 0.07f;
                    float brush = (Hash01((x >> 3) & 31, y, 37) - 0.5f) * 0.08f + scratchRow;
                    float coarse = (Hash01((x >> 4) & 15, (y >> 4) & 15, 97) - 0.5f) * 0.06f;
                    // Subtle machined seam lines at tile edges
                    float seam = (x == 0 || x == size - 1 || y == 0 || y == size - 1) ? -0.06f : 0f;
                    float v = Mathf.Clamp(0.50f + fine + brush + coarse + seam, 0.38f, 0.62f);
                    byte b = (byte)Mathf.RoundToInt(v * 255f);
                    pixels[rowBase + x] = new Color32(b, b, b, 255);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Token micro wear detail",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        static Texture2D CreateMicroBump()
        {
            // 256x256 linear tangent-space micro-bump for rolled military steel & subtle rivets.
            const int size = 256;
            var height = new float[size * size];
            for (int y = 0; y < size; y++)
            {
                int rowBase = y * size;
                float band = (Hash01(0, y >> 1, 131) - 0.5f) * 0.25f;
                for (int x = 0; x < size; x++)
                {
                    float grain = (Hash01(x, y, 53) - 0.5f) * 0.35f;
                    float rolled = (Hash01((x >> 2) & 63, y, 89) - 0.5f) * 0.35f + band;
                    float hammer = (Hash01((x >> 3) & 31, (y >> 3) & 31, 157) - 0.5f) * 0.30f;
                    height[rowBase + x] = grain + rolled + hammer;
                }
            }

            const float strength = 0.65f;
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                int yD = (y - 1 + size) & (size - 1);
                int yU = (y + 1) & (size - 1);
                int rowBase = y * size;
                for (int x = 0; x < size; x++)
                {
                    int xL = (x - 1 + size) & (size - 1);
                    int xR = (x + 1) & (size - 1);
                    float dx = (height[rowBase + xR] - height[rowBase + xL]) * strength;
                    float dy = (height[yU * size + x] - height[yD * size + x]) * strength;
                    var n = new Vector3(-dx, -dy, 1f).normalized;
                    byte nr = (byte)Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f);
                    byte ng = (byte)Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f);
                    byte nb = (byte)Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f);
                    // Alpha = 255 keeps UnpackNormalmapRGorAG (x * a) and UnpackNormalRGB identical.
                    pixels[rowBase + x] = new Color32(nr, ng, nb, 255);
                }
            }

            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true)
            {
                name = "Token steel micro bump",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Repeat
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        static float Hash01(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) / 16777215f;
        }

        void OnDestroy()
        {
            foreach (var mesh in shapes.Values) DisposeAsset(mesh);
            shapes.Clear();
            foreach (var mat in spriteMaterials.Values) DisposeAsset(mat);
            spriteMaterials.Clear();
            DisposeAsset(sharedSpriteQuad);
            sharedSpriteQuad = null;
            for (int i = 0; i < paints.Length; i++)
            {
                DisposeAsset(paints[i]);
                paints[i] = null;
            }
            for (int i = 0; i < palettes.Length; i++)
            {
                DisposeAsset(palettes[i]);
                palettes[i] = null;
            }
            DisposeAsset(metallicGlossAtlas);
            DisposeAsset(detailAlbedoMap);
            DisposeAsset(bumpMap);
            metallicGlossAtlas = null;
            detailAlbedoMap = null;
            bumpMap = null;
            idle.Clear();
            leased.Clear();
            renderers.Clear();
            activeRigs.Clear();
        }

        static void DisposeAsset(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
