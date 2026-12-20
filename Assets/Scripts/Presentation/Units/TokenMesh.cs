using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Presentation
{
    // Local +Y is height, +Z is nose/forward. All dimensions are visual only.
    internal sealed partial class TokenMesh
    {
        const int
            Ink = 0,          // Deep recessed shadow / blast bay interior / muzzle bore
            Rubber = 1,       // Heavy ribbed caterpillar treads & rubber tires
            Gunmetal = 2,     // Dark machined steel: barrels, frames, trusses
            Steel = 3,        // Rolled weathered military steel & industrial roofs
            Chrome = 4,       // Bright machined metal: hydraulics, radar, trim
            Concrete = 5,     // Reinforced bunker & foundation concrete
            ConcreteDark = 6, // Dark blast apron & weathered slab concrete
            Sandbag = 7,      // Burlap sandbag defensive berms
            Hazard = 8,       // Classic RA2 black & yellow diagonal hazard stripes
            CraneYellow = 9,  // Heavy industrial construction machinery yellow
            GoldOre = 10,     // Bright faceted gold ore nuggets
            OreShadow = 11,   // Deep bronze/amber ore pile crevices
            ArmorOlive = 12,  // Classic RA2 olive-drab armored vehicle & GI plate
            ArmorDark = 13,   // Dark olive-slate recesses, skirts & sniper cloak
            ArmorTan = 14,    // Field khaki/tan canvas, webbing & stowage
            Glass = 15,       // Tinted armored cab visor & optics
            GlowCyan = 16,    // Cool cyan work beacon / prism targeting lens
            GlowWarm = 17,    // Warm floodlight / vehicle headlight
            Skin = 18,        // Infantry face & hands
            Wood = 19,        // Rifle stock / timber trim
            Team = 20,        // Faction primary paint (Allied Royal Blue / Soviet Crimson)
            Deep = 21,        // Faction dark trim / shadowed armor hull
            Light = 22,       // Faction bright highlight stripe & roof badge
            Shade = 23;       // Grounded contact shadow skirt

        const int Swatches = 24;
        const int AtlasCols = 8;
        const int AtlasRows = 4;
        const int TileSize = 64;
        const float CellPad = 0.08f;

        enum PatternKind
        {
            Matte,
            BrushedSteel,
            PanelArmor,
            RibbedTread,
            ConcreteSpeck,
            WovenBurlap,
            HazardStripe,
            OreFacet,
            GlassGlint,
            LampGlow,
            WoodGrain
        }

        readonly struct SwatchSpec
        {
            public readonly int Rgb;
            public readonly float Metallic;
            public readonly float Smoothness;
            public readonly PatternKind Pattern;

            public SwatchSpec(int rgb, float metallic, float smoothness, PatternKind pattern)
            {
                Rgb = rgb;
                Metallic = metallic;
                Smoothness = smoothness;
                Pattern = pattern;
            }
        }

        readonly List<Vector3> vertices = new();
        readonly List<Vector2> uv = new();
        readonly List<int> indices = new();

        static SwatchSpec[] BuildSpecs(int side)
        {
            var specs = new SwatchSpec[Swatches];
            specs[Ink]          = new SwatchSpec(0x14191F, 0.14f, 0.24f, PatternKind.Matte);
            specs[Rubber]       = new SwatchSpec(0x23292F, 0.08f, 0.30f, PatternKind.RibbedTread);
            specs[Gunmetal]     = new SwatchSpec(0x3B454F, 0.72f, 0.76f, PatternKind.BrushedSteel);
            specs[Steel]        = new SwatchSpec(0x6C7B88, 0.56f, 0.70f, PatternKind.PanelArmor);
            specs[Chrome]       = new SwatchSpec(0xB8C7D1, 0.84f, 0.90f, PatternKind.BrushedSteel);
            specs[Concrete]     = new SwatchSpec(0x949186, 0.04f, 0.28f, PatternKind.ConcreteSpeck);
            specs[ConcreteDark] = new SwatchSpec(0x64635C, 0.05f, 0.26f, PatternKind.ConcreteSpeck);
            specs[Sandbag]      = new SwatchSpec(0xBDA980, 0.02f, 0.24f, PatternKind.WovenBurlap);
            specs[Hazard]       = new SwatchSpec(0xE8B927, 0.28f, 0.62f, PatternKind.HazardStripe);
            specs[CraneYellow]  = new SwatchSpec(0xE2A420, 0.38f, 0.68f, PatternKind.PanelArmor);
            specs[GoldOre]      = new SwatchSpec(0xF8CB44, 0.80f, 0.92f, PatternKind.OreFacet);
            specs[OreShadow]    = new SwatchSpec(0xB67D1A, 0.64f, 0.76f, PatternKind.OreFacet);
            specs[ArmorOlive]   = new SwatchSpec(0x5E704F, 0.36f, 0.64f, PatternKind.PanelArmor);
            specs[ArmorDark]    = new SwatchSpec(0x3E4B36, 0.28f, 0.52f, PatternKind.PanelArmor);
            specs[ArmorTan]     = new SwatchSpec(0x8F8467, 0.08f, 0.34f, PatternKind.WovenBurlap);
            specs[Glass]        = new SwatchSpec(0x1B4C6A, 0.32f, 0.98f, PatternKind.GlassGlint);
            specs[GlowCyan]     = new SwatchSpec(0x6EF0FF, 0.12f, 0.98f, PatternKind.LampGlow);
            specs[GlowWarm]     = new SwatchSpec(0xFFE082, 0.12f, 0.98f, PatternKind.LampGlow);
            specs[Skin]         = new SwatchSpec(0xDDA374, 0.02f, 0.34f, PatternKind.Matte);
            specs[Wood]         = new SwatchSpec(0x63422B, 0.04f, 0.38f, PatternKind.WoodGrain);
            specs[Team]         = new SwatchSpec(0x1E7BE8, 0.42f, 0.72f, PatternKind.PanelArmor);
            specs[Deep]         = new SwatchSpec(0x13427E, 0.38f, 0.64f, PatternKind.PanelArmor);
            specs[Light]        = new SwatchSpec(0x74CBFF, 0.34f, 0.80f, PatternKind.BrushedSteel);
            specs[Shade]        = new SwatchSpec(0x1C2327, 0.02f, 0.20f, PatternKind.Matte);

            if (side == 1)
            {
                // Soviet crimson-red military paint
                specs[Team]  = new SwatchSpec(0xDC342C, 0.42f, 0.72f, PatternKind.PanelArmor);
                specs[Deep]  = new SwatchSpec(0x7F1B20, 0.38f, 0.64f, PatternKind.PanelArmor);
                specs[Light] = new SwatchSpec(0xFF9370, 0.34f, 0.80f, PatternKind.BrushedSteel);
            }
            else if (side == 2)
            {
                // Neutral garrison khaki-olive
                specs[Team]  = new SwatchSpec(0x9FA57B, 0.30f, 0.56f, PatternKind.PanelArmor);
                specs[Deep]  = new SwatchSpec(0x4F594C, 0.26f, 0.48f, PatternKind.PanelArmor);
                specs[Light] = new SwatchSpec(0xEBD89B, 0.22f, 0.64f, PatternKind.BrushedSteel);
            }
            return specs;
        }

        public static Texture2D Palette(int side)
        {
            var specs = BuildSpecs(side);
            int width = AtlasCols * TileSize;
            int height = AtlasRows * TileSize;
            var pixels = new Color32[width * height];
            var fill = new Color32(40, 46, 52, 255);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = fill;

            for (int s = 0; s < Swatches; s++)
            {
                var spec = specs[s];
                int col = s % AtlasCols;
                int row = s / AtlasCols;
                float br = ((spec.Rgb >> 16) & 0xFF) / 255f;
                float bg = ((spec.Rgb >> 8) & 0xFF) / 255f;
                float bb = (spec.Rgb & 0xFF) / 255f;

                for (int ly = 0; ly < TileSize; ly++)
                {
                    float v = (ly + 0.5f) / TileSize;
                    int py = row * TileSize + ly;
                    int rowBase = py * width + col * TileSize;
                    for (int lx = 0; lx < TileSize; lx++)
                    {
                        float u = (lx + 0.5f) / TileSize;
                        Color c = ShadeSwatchPixel(br, bg, bb, spec.Pattern, lx, ly, u, v, s);
                        pixels[rowBase + lx] = (Color32)c;
                    }
                }
            }

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, false)
            {
                name = "Token palette " + side,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        public static Texture2D MetallicGlossAtlas()
        {
            // Shared across all teams: same swatch grid layout as Palette(side).
            // R = Metallic, A = Smoothness multiplier (multiplied by material _Smoothness).
            const int cell = 32;
            int width = AtlasCols * cell;
            int height = AtlasRows * cell;
            var specs = BuildSpecs(0);
            var pixels = new Color32[width * height];
            var fill = new Color32(48, 0, 0, 96);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = fill;

            for (int s = 0; s < Swatches; s++)
            {
                var spec = specs[s];
                int col = s % AtlasCols;
                int row = s / AtlasCols;
                for (int ly = 0; ly < cell; ly++)
                {
                    int py = row * cell + ly;
                    int rowBase = py * width + col * cell;
                    for (int lx = 0; lx < cell; lx++)
                    {
                        float n = Hash01(lx, ly, s * 17 + 3) - 0.5f;
                        float streak = (Hash01(lx / 3, ly, s * 13 + 7) - 0.5f) * 0.10f;
                        float edge = (lx <= 2 || lx >= cell - 3 || ly <= 2 || ly >= cell - 3) ? 0.08f : 0f;
                        float met = Mathf.Clamp01(spec.Metallic + n * 0.08f + edge * 0.5f);
                        float sm = Mathf.Clamp01(spec.Smoothness + streak + n * 0.07f);
                        if (spec.Pattern == PatternKind.HazardStripe)
                        {
                            bool darkStripe = (((lx + ly) / 5) & 1) == 0;
                            if (darkStripe) { met *= 0.45f; sm *= 0.65f; }
                        }
                        byte mr = (byte)Mathf.RoundToInt(met * 255f);
                        byte sa = (byte)Mathf.RoundToInt(sm * 255f);
                        pixels[rowBase + lx] = new Color32(mr, mr, mr, sa);
                    }
                }
            }

            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            {
                name = "Token metallic gloss atlas",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            tex.SetPixels32(pixels);
            tex.Apply(false, true);
            return tex;
        }

        static Color ShadeSwatchPixel(float r, float g, float b, PatternKind kind,
                                      int lx, int ly, float u, float v, int seed)
        {
            float n = Hash01(lx, ly, seed * 31 + 5) - 0.5f;
            float mul = 1f;
            float add = 0f;

            switch (kind)
            {
                case PatternKind.BrushedSteel:
                {
                    float streak = (Hash01(lx / 4, ly, seed * 19 + 1) - 0.5f) * 0.14f;
                    float grad = (v - 0.5f) * 0.08f;
                    mul = 1f + streak + grad + n * 0.05f;
                    break;
                }
                case PatternKind.PanelArmor:
                {
                    float grain = (Hash01(lx / 2, ly / 2, seed * 23 + 9) - 0.5f) * 0.09f;
                    float edgeDist = Mathf.Min(Mathf.Min(u, 1f - u), Mathf.Min(v, 1f - v));
                    float panelSeam = edgeDist < 0.09f ? -0.10f : (edgeDist < 0.14f ? 0.06f : 0f);
                    bool rivet = (lx == 10 || lx == TileSize - 11) && (ly == 10 || ly == TileSize - 11);
                    float rivetBoost = rivet ? 0.12f : 0f;
                    mul = 1f + grain + panelSeam + rivetBoost + n * 0.04f;
                    break;
                }
                case PatternKind.RibbedTread:
                {
                    float rib = ((ly / 6) & 1) == 0 ? 0.14f : -0.18f;
                    float groove = (Mathf.Abs(lx - TileSize * 0.5f) < 3f) ? -0.14f : 0f;
                    mul = 1f + rib + groove + n * 0.08f;
                    break;
                }
                case PatternKind.ConcreteSpeck:
                {
                    float coarse = (Hash01(lx / 3, ly / 3, seed * 29 + 11) - 0.5f) * 0.16f;
                    float seam = (lx == TileSize / 2 || ly == TileSize / 2) ? -0.07f : 0f;
                    mul = 1f + coarse + seam + n * 0.12f;
                    break;
                }
                case PatternKind.WovenBurlap:
                {
                    float weave = (((lx / 2) + (ly / 2)) & 1) == 0 ? 0.07f : -0.07f;
                    mul = 1f + weave + n * 0.10f;
                    break;
                }
                case PatternKind.HazardStripe:
                {
                    int band = (lx + ly) / 10;
                    if ((band & 1) == 0)
                    {
                        float d = 0.11f + n * 0.03f;
                        return new Color(d, d, d * 1.08f, 1f);
                    }
                    mul = 1f + n * 0.07f;
                    break;
                }
                case PatternKind.OreFacet:
                {
                    float cell = Hash01(lx / 8, ly / 8, seed * 41 + 3);
                    float glint = cell > 0.78f ? 0.24f : (cell < 0.25f ? -0.18f : (cell - 0.5f) * 0.22f);
                    mul = 1f + glint + n * 0.08f;
                    add = cell > 0.88f ? 0.10f : 0f;
                    break;
                }
                case PatternKind.GlassGlint:
                {
                    float diag = Mathf.Abs((u + v) - 1.05f);
                    float sheen = diag < 0.14f ? (1f - diag / 0.14f) * 0.42f : 0f;
                    float grad = (v - 0.35f) * 0.20f;
                    mul = 1f + grad;
                    add = sheen;
                    break;
                }
                case PatternKind.LampGlow:
                {
                    float dx = u - 0.5f, dy = v - 0.5f;
                    float radial = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy) * 1.6f);
                    mul = 0.88f + radial * 0.20f;
                    add = radial * 0.16f;
                    break;
                }
                case PatternKind.WoodGrain:
                {
                    float streak = (Hash01(lx / 6, ly, seed * 37 + 5) - 0.5f) * 0.18f;
                    mul = 1f + streak + n * 0.06f;
                    break;
                }
                default:
                    mul = 1f + n * 0.05f;
                    break;
            }

            return new Color(
                Mathf.Clamp01(r * mul + add),
                Mathf.Clamp01(g * mul + add),
                Mathf.Clamp01(b * mul + add),
                1f);
        }

        static float Hash01(int x, int y, int seed)
        {
            uint h = (uint)(x * 374761393 + y * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            h ^= h >> 16;
            return (h & 0x00FFFFFFu) / 16777215f;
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
            var mesh = new Mesh { name = "RA2 / " + kind };
            mesh.SetVertices(m.vertices);
            mesh.SetUVs(0, m.uv);
            mesh.SetTriangles(m.indices, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            mesh.RecalculateTangents();
            return mesh;
        }

        // Independent vertices per face for razor-sharp military facets & clean planar swatch UVs.
        void Face(int color, params Vector3[] points)
        {
            int count = points.Length;
            if (count < 3) return;
            int start = vertices.Count;

            Vector3 n = Vector3.Cross(points[1] - points[0], points[2] - points[0]);
            if (n.sqrMagnitude < 1e-8f) n = Vector3.up;
            else n.Normalize();

            Vector3 refAxis = Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.forward;
            Vector3 uAxis = Vector3.Cross(refAxis, n).normalized;
            Vector3 vAxis = Vector3.Cross(n, uAxis).normalized;

            float minU = float.MaxValue, maxU = float.MinValue;
            float minV = float.MaxValue, maxV = float.MinValue;
            for (int i = 0; i < count; i++)
            {
                float pu = Vector3.Dot(points[i], uAxis);
                float pv = Vector3.Dot(points[i], vAxis);
                if (pu < minU) minU = pu;
                if (pu > maxU) maxU = pu;
                if (pv < minV) minV = pv;
                if (pv > maxV) maxV = pv;
            }
            float spanU = Mathf.Max(1e-3f, maxU - minU);
            float spanV = Mathf.Max(1e-3f, maxV - minV);

            int col = color % AtlasCols;
            int row = color / AtlasCols;
            float u0 = (col + CellPad) / AtlasCols;
            float v0 = (row + CellPad) / AtlasRows;
            float uSpan = (1f - 2f * CellPad) / AtlasCols;
            float vSpan = (1f - 2f * CellPad) / AtlasRows;

            for (int i = 0; i < count; i++)
            {
                Vector3 p = points[i];
                float nu = (Vector3.Dot(p, uAxis) - minU) / spanU;
                float nv = (Vector3.Dot(p, vAxis) - minV) / spanV;
                vertices.Add(p);
                uv.Add(new Vector2(u0 + nu * uSpan, v0 + nv * vSpan));
            }
            for (int i = 2; i < count; i++)
            {
                indices.Add(start);
                indices.Add(start + i - 1);
                indices.Add(start + i);
            }
        }

        // Clockwise XZ rings as viewed from +Y, wound outward in Unity left-handed space.
        void Solid(int color, Vector3 origin, Quaternion rotation, Vector3[] rim,
                   float height, float taper, float bevel)
        {
            int n = rim.Length;
            var bottom = new Vector3[n];
            var shoulder = new Vector3[n];
            var top = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                bottom[i] = origin + rotation * (rim[i] - Vector3.up * (height * 0.5f));
                shoulder[i] = origin + rotation * (rim[i] * taper + Vector3.up * (height * 0.5f - bevel));
                var pinched = rim[i];
                if (bevel > 0f && pinched.sqrMagnitude > 1e-6f)
                    pinched -= pinched.normalized * Mathf.Min(bevel, pinched.magnitude * 0.65f);
                top[i] = origin + rotation * (pinched * taper + Vector3.up * (height * 0.5f));
            }
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Face(color, bottom[i], bottom[j], shoulder[j], shoulder[i]);
                if (bevel > 0f) Face(color, shoulder[i], shoulder[j], top[j], top[i]);
            }
            Face(color, top);
            Array.Reverse(bottom);
            Face(color, bottom);
        }

        // Chamfered block with optional taper, upper bevel, yaw, pitch, and roll.
        void Block(int c, float x, float y, float z, float w, float h, float d,
                   float cut = 0f, float taper = 1f, float bevel = 0f,
                   float yaw = 0f, float pitch = 0f, float roll = 0f)
        {
            float a = w * 0.5f, b = d * 0.5f, k = Mathf.Min(cut, Mathf.Min(a, b) * 0.9f);
            Vector3[] rim = k > 0f ? new Vector3[]
            {
                new(a, 0f, b - k), new(a, 0f, -b + k), new(a - k, 0f, -b), new(-a + k, 0f, -b),
                new(-a, 0f, -b + k), new(-a, 0f, b - k), new(-a + k, 0f, b), new(a - k, 0f, b)
            } : new Vector3[] { new(a, 0f, b), new(a, 0f, -b), new(-a, 0f, -b), new(-a, 0f, b) };
            Solid(c, new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, roll), rim, h, taper, bevel);
        }

        // Elliptical cylinder / frustum with optional bevel and full Euler orientation.
        void Round(int c, float x, float y, float z, float w, float h, float d,
                   float taper = 1f, int sides = 10, float pitch = 0f, float roll = 0f,
                   float yaw = 0f, float bevel = 0f)
        {
            var rim = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = (i + 0.5f) * 2f * Mathf.PI / sides;
                rim[i] = new Vector3(w * 0.5f * Mathf.Cos(angle), 0f, -d * 0.5f * Mathf.Sin(angle));
            }
            Solid(c, new Vector3(x, y, z), Quaternion.Euler(pitch, yaw, roll), rim, h, taper, bevel);
        }

        // Point-to-point tapered barrel / girder / strut / limb segment.
        void Tube(int c, Vector3 a, Vector3 b, float rA, float rB, int sides = 8)
        {
            Vector3 delta = b - a;
            float len = delta.magnitude;
            if (len < 1e-4f) return;
            Vector3 dir = delta / len;
            Quaternion rot = Vector3.Dot(Vector3.up, dir) < -0.9995f
                ? Quaternion.Euler(180f, 0f, 0f)
                : Quaternion.FromToRotation(Vector3.up, dir);
            float baseR = Mathf.Max(rA, 1e-4f);
            float taper = Mathf.Max(0.05f, rB / baseR);
            var rim = new Vector3[sides];
            for (int i = 0; i < sides; i++)
            {
                float angle = (i + 0.5f) * 2f * Mathf.PI / sides;
                rim[i] = new Vector3(baseR * Mathf.Cos(angle), 0f, -baseR * Mathf.Sin(angle));
            }
            Solid(c, (a + b) * 0.5f, rot, rim, len, taper, 0f);
        }

        // Sloped armor wedge: full height at -Z, sloping smoothly down to floor at +Z.
        void Wedge(int c, float x, float y, float z, float w, float h, float d, float yaw = 0f)
        {
            float hw = w * 0.5f, hh = h * 0.5f, hd = d * 0.5f;
            var origin = new Vector3(x, y, z);
            var rot = Quaternion.Euler(0f, yaw, 0f);
            Vector3 T(float px, float py, float pz) => origin + rot * new Vector3(px, py, pz);

            Vector3 bL = T(-hw, -hh, -hd);
            Vector3 bR = T( hw, -hh, -hd);
            Vector3 fL = T(-hw, -hh,  hd);
            Vector3 fR = T( hw, -hh,  hd);
            Vector3 tL = T(-hw,  hh, -hd);
            Vector3 tR = T( hw,  hh, -hd);

            Face(c, bR, bL, tL, tR); // -Z back
            Face(c, bL, bR, fR, fL); // -Y bottom
            Face(c, tL, fL, fR, tR); // +Y/+Z sloped glacis
            Face(c, bL, fL, tL);     // -X left
            Face(c, fR, bR, tR);     // +X right
        }

        // Classic RA2 arched Quonset / industrial construction bay hall extruded along Z.
        void ArchHall(int c, float x, float y, float z, float w, float wallH, float archH, float d, int segs = 6)
        {
            float hw = w * 0.5f;
            float hd = d * 0.5f;
            var profile = new List<Vector2>(segs + 3)
            {
                new(-hw, 0f),
                new(-hw, wallH)
            };
            for (int i = 1; i < segs; i++)
            {
                float t = (float)i / segs;
                float ang = Mathf.PI * (1f - t); // pi -> 0 (left to right)
                profile.Add(new Vector2(Mathf.Cos(ang) * hw, wallH + Mathf.Sin(ang) * archH));
            }
            profile.Add(new Vector2(hw, wallH));
            profile.Add(new Vector2(hw, 0f));

            int m = profile.Count;
            var back = new Vector3[m];
            var front = new Vector3[m];
            for (int i = 0; i < m; i++)
            {
                back[i]  = new Vector3(x + profile[i].x, y + profile[i].y, z - hd);
                front[i] = new Vector3(x + profile[i].x, y + profile[i].y, z + hd);
            }

            // Side and roof strips
            for (int i = 0; i < m; i++)
            {
                int j = (i + 1) % m;
                Face(c, back[i], front[i], front[j], back[j]);
            }
            // -Z back gable
            Face(c, back);
            // +Z front gable (reversed for +Z outward normal)
            Array.Reverse(front);
            Face(c, front);
        }

        // Grounded contact shadow skirt keeping units anchored even when shadows are softened.
        void Foot(float w, float d) => Round(Shade, 0f, 0.04f, 0f, w, 0.08f, d, 1f, 16);

        void Chevron(float x, float y, float z, float size, int color = Light)
        {
            for (int s = -1; s <= 1; s += 2)
                Block(color, x + s * size * 0.19f, y, z, size * 0.50f, 0.35f, size * 0.18f, yaw: s * 32f);
        }
    }
}
