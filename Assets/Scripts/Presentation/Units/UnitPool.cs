using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace GlobalFire.Presentation
{
    // One visible renderer per token, one mesh per silhouette, one palette per side.
    public sealed class UnitPool : MonoBehaviour
    {
        readonly Stack<Transform> idle = new();
        readonly Dictionary<Transform, MeshRenderer> renderers = new();
        readonly HashSet<Transform> leased = new();
        readonly Dictionary<string, Mesh> shapes = new();
        readonly Material[] paints = new Material[3];
        readonly Texture2D[] palettes = new Texture2D[3];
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
            var palette = palettes[side] = TokenMesh.Palette(side);
            var mat = paints[side] = new Material(Shader.Find("Universal Render Pipeline/Lit"))
            {
                name = "Enamel / " + side,
                enableInstancing = true
            };
            mat.SetTexture("_BaseMap", palette);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", 0.19f);
            mat.SetFloat("_Metallic", 0.05f);
        }

        void OnDestroy()
        {
            foreach (var mesh in shapes.Values) DisposeAsset(mesh);
            foreach (var mat in paints) DisposeAsset(mat);
            foreach (var palette in palettes) DisposeAsset(palette);
        }

        static void DisposeAsset(Object obj)
        {
            if (!obj) return;
            if (Application.isPlaying) Destroy(obj);
            else DestroyImmediate(obj);
        }
    }
}
