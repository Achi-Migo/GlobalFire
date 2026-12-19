using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Presentation
{
    // Local Y is height, positive Z is the nose. All dimensions are visual only.
    internal sealed partial class TokenMesh
    {
        const int Ink=0, Rubber=1, Steel=2, Silver=3, Bone=4, Ochre=5, Gold=6,
            Glass=7, Ice=8, Skin=9, Olive=10, Sand=11, Team=12, Deep=13, Light=14, Shade=15;
        readonly List<Vector3> vertices = new();
        readonly List<Vector2> uv = new();
        readonly List<int> indices = new();
        const int Swatches = 16;

        public static Texture2D Palette(int side)
        {
            // Point filtered, no mip bleed. Same swatch indices on both teams permit mesh reuse.
            int[] rgb = {0x172434,0x2B3741,0x4D6171,0x99B1B7,0xFFF5D6,0xE8862C,0xFFD258,
                0x184C62,0x74ECFF,0xF6AC68,0x637853,0xCFBB8B,0x2396FF,0x17488C,0x83D9FF,0x293333};
            if (side == 1) { rgb[Team]=0xFC5346; rgb[Deep]=0x962D3B; rgb[Light]=0xFFAC76; }
            if (side == 2) { rgb[Team]=0x9FA481; rgb[Deep]=0x505A4F; rgb[Light]=0xF1DEA5; }
            var tex = new Texture2D(Swatches, 1, TextureFormat.RGBA32, false, false)
            {
                name = "Token palette " + side, filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            for (int i = 0; i < Swatches; i++)
            {
                int c = rgb[i];
                tex.SetPixel(i, 0, new Color32((byte)(c >> 16), (byte)(c >> 8), (byte)c, 255));
            }
            tex.Apply(false, true);
            return tex;
        }

        public static Mesh Build(string kind)
        {
            var m = new TokenMesh();
            switch (kind)
            {
                case "hq": m.Headquarters(); break;
                case "bunker": m.Outpost(); break;
                case "miner": m.Hauler(); break;
                case "tank": m.Armor(); break;
                default: m.Scout(kind == "sniper"); break;
            }
            var mesh = new Mesh { name = "Tabletop / " + kind };
            mesh.SetVertices(m.vertices);
            mesh.SetUVs(0, m.uv);
            mesh.SetTriangles(m.indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        // Faces have independent vertices for crisp facets without hard-normal imports.
        void Face(int color, params Vector3[] points)
        {
            int start = vertices.Count;
            var sample = new Vector2((color + .5f) / Swatches, .5f);
            foreach (var v in points) { vertices.Add(v); uv.Add(sample); }
            for (int i = 2; i < points.Length; i++)
            {
                indices.Add(start); indices.Add(start + i - 1); indices.Add(start + i);
            }
        }

        // Clockwise XZ rings as viewed on the plan, wound towards +Y in Unity.
        void Solid(int color, Vector3 origin, Quaternion rotation, Vector3[] rim,
                   float height, float taper, float bevel)
        {
            int n = rim.Length;
            var bottom = new Vector3[n];
            var shoulder = new Vector3[n];
            var top = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                bottom[i] = origin + rotation * (rim[i] - Vector3.up * (height / 2));
                shoulder[i] = origin + rotation * (rim[i] * taper + Vector3.up * (height / 2 - bevel));
                var pinched = rim[i];
                if (bevel > 0f) pinched -= pinched.normalized * bevel;
                top[i] = origin + rotation * (pinched * taper + Vector3.up * (height / 2));
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Face(color, bottom[i], bottom[j], shoulder[j], shoulder[i]);
                if (bevel > 0f) Face(color, shoulder[i], shoulder[j], top[j], top[i]);
            }
            Face(color, top);
            System.Array.Reverse(bottom);
            Face(color, bottom);
        }

        // Chamfered footprint, optionally sloped side walls and soft-cut upper edge.
        void Block(int c, float x,float y,float z, float w,float h,float d,
                   float cut = 0f, float taper = 1f, float bevel = 0f, float yaw = 0f, float pitch = 0f)
        {
            float a = w * .5f, b = d * .5f, k = Mathf.Min(cut, Mathf.Min(a,b) * .9f);
            Vector3[] rim = k > 0 ? new Vector3[]
            {
                new(a,0,b-k),new(a,0,-b+k),new(a-k,0,-b),new(-a+k,0,-b),
                new(-a,0,-b+k),new(-a,0,b-k),new(-a+k,0,b),new(a-k,0,b)
            } : new Vector3[] { new(a,0,b),new(a,0,-b),new(-a,0,-b),new(-a,0,b) };
            Solid(c, new Vector3(x,y,z), Quaternion.Euler(pitch,yaw,0), rim, h, taper, bevel);
        }

        void Round(int c,float x,float y,float z, float w,float h,float d,
                   float taper = 1f, int sides = 10, float pitch = 0f, float roll = 0f)
        {
            var rim = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = (i + .5f) * 2 * Mathf.PI / sides;
                rim[i] = new Vector3(w * .5f * Mathf.Cos(angle), 0, -d * .5f * Mathf.Sin(angle));
            }
            Solid(c, new Vector3(x,y,z), Quaternion.Euler(pitch,0,roll), rim, h, taper, 0);
        }

        // Opaque contact footprint still grounds the miniature when low quality disables shadows.
        void Foot(float w,float d) => Round(Shade,-.5f,-.04f,.5f,w,.08f,d,1,14);

        void Chevron(float x, float y, float z, float size)
        {
            for (int s = -1; s <= 1; s+=2)
                Block(Bone,x + s * size * .18f,y,z, size * .49f,.22f,size * .16f,yaw:s * 32);
        }
    }
}
