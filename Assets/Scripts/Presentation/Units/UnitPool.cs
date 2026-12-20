using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.Presentation
{
    // One visible renderer per token, one mesh per silhouette, one PBR military paint per side.
    public sealed class UnitPool : MonoBehaviour
    {
        readonly Stack<Transform> idle = new();
        readonly Dictionary<Transform, MeshRenderer> renderers = new();
        readonly HashSet<Transform> leased = new();
        readonly Dictionary<string, Mesh> shapes = new();
        readonly Material[] paints = new Material[3];
        readonly Texture2D[] palettes = new Texture2D[3];
        Texture2D metallicGlossAtlas;
        Texture2D detailAlbedoMap;
        Texture2D bumpMap;

        public int Peak { get; private set; }

        public Transform Rent(int id, string defId, int ownerId)
        {
            string kind = defId switch
            {
                "hq" or "bunker" or "miner" or "tank" or "sniper" => defId,
                _ => "rifle"
            };
            if (!shapes.TryGetValue(kind, out var mesh))
                shapes.Add(kind, mesh = TokenMesh.Build(kind));
            int side = ownerId == 0 ? 0 : ownerId == 1 ? 1 : 2;
            if (!paints[side]) CreatePaint(side);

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
            t.localRotation = side == 1 ? Quaternion.Euler(0, 180, 0) : Quaternion.identity;
            t.GetComponent<MeshFilter>().sharedMesh = mesh;
            renderers[t].sharedMaterial = paints[side];
            t.gameObject.SetActive(true);
            leased.Add(t);
            Peak = Mathf.Max(Peak, leased.Count);
            return t;
        }

        public void Release(Transform t)
        {
            if (!t || !leased.Remove(t)) return;
            t.gameObject.SetActive(false);
            idle.Push(t);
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
        }

        static void DisposeAsset(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
