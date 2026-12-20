using UnityEngine;

namespace GlobalFire.Presentation
{
    // Classic Red Alert 2 HD 3D silhouettes (1:1 military proportions, unmistakable from 56 deg RTS view).
    // Local +Y is up, +Z is nose/forward. All dimensions are visual only.
    internal sealed partial class TokenMesh
    {
        // Classic RA2 Construction Yard (建造厂)
        void Headquarters()
        {
            Foot(33.5f, 29.5f);

            // 1. Heavy octagonal reinforced concrete & steel foundation pad
            Block(ConcreteDark, 0f, 0.95f, 0f, 31.6f, 1.9f, 27.6f, cut: 3.8f, bevel: 0.35f);
            Block(Concrete,     0f, 2.25f, 0f, 28.8f, 1.1f, 24.8f, cut: 3.2f, bevel: 0.25f);

            // Hazard corner bumpers & front/rear blast curbs
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Block(Hazard, sx * 13.1f, 2.15f, sz * 11.1f, 4.4f, 1.45f, 1.7f, yaw: sx * sz * -45f);
            Block(Gunmetal, 0f, 2.0f,  13.2f, 17.0f, 1.1f, 1.2f);
            Block(Gunmetal, 0f, 2.0f, -13.2f, 17.0f, 1.1f, 1.2f);

            // 2. Iconic left industrial corrugated arched bay hall
            const float hallX = -6.9f;
            ArchHall(Steel, hallX, 2.75f, -0.3f, 12.2f, 6.8f, 4.4f, 19.6f, 6);

            // Corrugated dark steel structural roof ribs
            float[] ribZ = { -8.6f, -4.4f, -0.2f, 4.0f, 8.2f };
            for (int i = 0; i < ribZ.Length; i++)
                ArchHall(Gunmetal, hallX, 2.75f, ribZ[i], 12.9f, 6.95f, 4.65f, 0.92f, 6);

            // Bold team-colored roof ridge & side eaves armor stripes
            Block(Team,  hallX, 14.15f, -0.3f, 4.8f, 0.95f, 17.6f, bevel: 0.25f);
            Block(Light, hallX, 14.70f, -0.3f, 2.1f, 0.40f, 15.0f);
            Block(Deep,  hallX - 6.35f, 6.6f, -0.3f, 0.7f, 2.6f, 18.0f);
            Block(Team,  hallX - 6.55f, 6.6f, -0.3f, 0.45f, 1.2f, 15.6f);

            // Front (+Z) dark recessed armored blast bay door & floodlights
            Block(Gunmetal, hallX, 6.2f, 9.75f, 9.0f, 6.8f, 0.9f);
            Block(Ink,      hallX, 5.5f, 10.05f, 6.8f, 5.3f, 0.65f);
            Block(Hazard,   hallX, 8.85f, 10.15f, 7.8f, 1.05f, 0.85f);
            Block(GlowWarm, hallX - 3.6f, 10.3f, 9.95f, 1.5f, 0.85f, 0.65f);
            Block(GlowWarm, hallX + 3.6f, 10.3f, 9.95f, 1.5f, 0.85f, 0.65f);

            // 3. Central open construction assembly platform (+X, +Z)
            const float padX = 5.3f, padZ = 3.2f;
            Block(ConcreteDark, padX, 2.95f, padZ, 12.2f, 0.55f, 13.0f, cut: 1.0f);
            Block(Hazard, padX,       3.10f, padZ + 6.3f, 11.4f, 0.65f, 1.1f);
            Block(Hazard, padX + 5.9f, 3.10f, padZ,       1.1f, 0.65f, 11.6f);
            // Assembly skid rails & in-progress hull frame on platform
            Block(Gunmetal, padX - 2.6f, 3.45f, padZ, 0.9f, 0.65f, 9.2f);
            Block(Gunmetal, padX + 2.6f, 3.45f, padZ, 0.9f, 0.65f, 9.2f);
            Block(Steel,    padX, 4.35f, padZ + 0.4f, 5.6f, 1.4f, 6.4f, cut: 0.9f, bevel: 0.3f);
            Block(Team,     padX, 5.20f, padZ + 0.4f, 3.8f, 0.65f, 4.2f, cut: 0.5f);
            Block(GlowWarm, padX + 4.8f, 4.2f, padZ + 4.8f, 1.2f, 1.1f, 1.2f);

            // 4. Side/rear control & power annex
            const float ctrlX = 4.6f, ctrlZ = -7.6f;
            Block(Steel, ctrlX, 6.3f, ctrlZ, 10.6f, 7.2f, 7.6f, cut: 1.2f, taper: 0.94f, bevel: 0.6f);
            Block(Deep,  ctrlX, 10.3f, ctrlZ, 8.6f, 1.4f, 5.8f, cut: 0.8f);
            Block(Team,  ctrlX, 11.15f, ctrlZ, 6.8f, 0.75f, 4.2f, cut: 0.5f);
            Chevron(ctrlX, 11.65f, ctrlZ + 0.2f, 3.4f, Light);
            // Armored observation window & cyan telemetry strip facing the assembly deck
            Block(Glass,    ctrlX - 0.6f, 7.4f, ctrlZ + 3.7f, 6.0f, 2.0f, 0.8f, pitch: -14f);
            Block(GlowCyan, ctrlX - 0.6f, 5.6f, ctrlZ + 3.85f, 5.2f, 0.65f, 0.5f);

            // Rear industrial power turbine vents & exhaust stacks
            Round(Gunmetal, -2.4f, 8.2f, -10.8f, 2.1f, 10.8f, 2.1f, taper: 0.88f, sides: 8);
            Round(Chrome,   -2.4f, 13.7f, -10.8f, 2.3f, 0.8f, 2.3f, sides: 8);
            Round(Gunmetal, -5.2f, 7.6f, -10.8f, 2.1f, 9.6f, 2.1f, taper: 0.88f, sides: 8);
            Round(Chrome,   -5.2f, 12.5f, -10.8f, 2.3f, 0.8f, 2.3f, sides: 8);

            // 5. Iconic heavy yellow industrial gantry crane arm leaning over the assembly bay
            const float craneX = 10.2f, craneZ = -5.6f;
            Round(Gunmetal,    craneX, 4.6f, craneZ, 5.4f, 3.8f, 5.4f, taper: 0.90f, sides: 8);
            Block(CraneYellow, craneX, 8.1f, craneZ, 5.6f, 3.4f, 6.4f, cut: 0.9f, bevel: 0.45f, yaw: -32f);
            Block(Hazard,      craneX + 1.5f, 7.8f, craneZ - 2.3f, 4.4f, 2.1f, 1.4f, yaw: -32f);
            Block(Team,        craneX - 0.8f, 9.9f, craneZ + 0.5f, 3.2f, 0.7f, 3.6f, yaw: -32f);
            Block(Glass,       craneX - 1.6f, 8.6f, craneZ + 2.0f, 2.2f, 1.5f, 1.0f, yaw: -32f);
            Block(GlowWarm,    craneX - 1.2f, 10.3f, craneZ + 1.5f, 1.0f, 0.7f, 1.0f);

            // Dual parallel yellow lattice boom chords reaching over central assembly platform
            var boomStartL = new Vector3(craneX - 1.4f, 9.2f, craneZ + 0.2f);
            var boomStartR = new Vector3(craneX + 0.6f, 9.2f, craneZ - 1.1f);
            var boomTipL   = new Vector3(2.8f, 22.8f, 3.4f);
            var boomTipR   = new Vector3(4.5f, 22.8f, 2.2f);
            Tube(CraneYellow, boomStartL, boomTipL, 0.85f, 0.58f, 6);
            Tube(CraneYellow, boomStartR, boomTipR, 0.85f, 0.58f, 6);
            // Crane cross-truss struts
            for (int k = 1; k <= 4; k++)
            {
                float t = k / 5f;
                Vector3 a = Vector3.Lerp(boomStartL, boomTipL, t);
                Vector3 b = Vector3.Lerp(boomStartR, boomTipR, t);
                Tube(Gunmetal, a, b, 0.34f, 0.34f, 6);
                if (k < 4)
                {
                    Vector3 nextB = Vector3.Lerp(boomStartR, boomTipR, (k + 1) / 5f);
                    Tube(Gunmetal, a, nextB, 0.24f, 0.24f, 6);
                }
            }
            // Hydraulic lift cylinder supporting the crane boom
            Tube(Gunmetal, new Vector3(craneX - 0.5f, 6.2f, craneZ + 1.8f),
                           Vector3.Lerp(boomStartL, boomTipL, 0.38f), 0.62f, 0.55f, 8);
            Tube(Chrome,   Vector3.Lerp(boomStartL, boomTipL, 0.22f),
                           Vector3.Lerp(boomStartL, boomTipL, 0.44f), 0.38f, 0.38f, 8);

            // Crane pulley head, steel hoist cable & hazard hook block above assembly pad
            Vector3 headPos = (boomTipL + boomTipR) * 0.5f;
            Block(Hazard,   headPos.x, headPos.y + 0.4f, headPos.z, 3.2f, 1.8f, 2.4f, cut: 0.4f, yaw: -32f);
            Round(Gunmetal, headPos.x, headPos.y - 0.7f, headPos.z, 1.6f, 1.4f, 1.6f, sides: 8, roll: 90f);
            Tube(Chrome,    new Vector3(headPos.x, headPos.y - 1.1f, headPos.z),
                            new Vector3(headPos.x, 11.4f, headPos.z), 0.22f, 0.22f, 6);
            Block(Hazard,      headPos.x, 10.6f, headPos.z, 2.4f, 1.6f, 1.6f, cut: 0.3f, yaw: -32f);
            Block(CraneYellow, headPos.x, 9.4f,  headPos.z, 1.2f, 1.1f, 0.9f, yaw: -32f);

            // 6. Side radar mast on rear-left roof shoulder
            const float radX = -10.8f, radZ = -7.8f;
            Round(Gunmetal, radX, 13.0f, radZ, 2.4f, 3.0f, 2.4f, taper: 0.8f, sides: 8);
            Tube(Chrome,    new Vector3(radX, 14.3f, radZ), new Vector3(radX, 24.4f, radZ), 0.42f, 0.24f, 8);
            Round(Team,     radX + 0.4f, 22.0f, radZ + 0.8f, 4.4f, 0.9f, 4.4f, taper: 0.55f, sides: 10, pitch: 65f, yaw: 20f);
            Round(Chrome,   radX + 0.5f, 22.1f, radZ + 1.0f, 2.2f, 0.5f, 2.2f, sides: 8, pitch: 65f, yaw: 20f);
            Round(GlowCyan, radX, 24.8f, radZ, 1.1f, 1.1f, 1.1f, sides: 8);
        }

        // Classic RA2 Pillbox / Prism Defense (防御碉堡)
        void Outpost()
        {
            Foot(24.0f, 23.0f);

            // 1. Thick octagonal reinforced concrete foundation pad
            Block(ConcreteDark, 0f, 0.85f, 0f, 22.4f, 1.7f, 21.4f, cut: 5.0f, bevel: 0.35f);
            Block(Concrete,     0f, 2.05f, 0f, 19.6f, 1.0f, 18.6f, cut: 4.4f, bevel: 0.25f);

            // 2. Stacked sandbag berm segments encircling the pillbox base
            for (int i = 0; i < 8; i++)
            {
                float ang = (i * 45f + 22.5f) * Mathf.Deg2Rad;
                float r = 9.4f;
                float sx = Mathf.Sin(ang) * r;
                float sz = Mathf.Cos(ang) * r;
                float yaw = i * 45f + 22.5f;
                // Lower sandbag course
                Block(Sandbag,  sx, 3.05f, sz, 5.4f, 1.65f, 2.3f, cut: 0.55f, taper: 0.88f, bevel: 0.45f, yaw: yaw);
                // Upper staggered sandbag course (slightly recessed on the main front firing arc)
                float topH = (i == 0 || i == 7) ? 1.05f : 1.45f;
                Block(ArmorTan, sx * 0.96f, 4.15f, sz * 0.96f, 4.7f, topH, 1.95f, cut: 0.45f, taper: 0.85f, bevel: 0.40f, yaw: yaw);
            }

            // 3. Heavy sloped octagonal reinforced concrete bunker body
            Block(Concrete, 0f, 5.65f, 0f, 15.8f, 6.4f, 15.0f, cut: 4.0f, taper: 0.86f, bevel: 1.05f);
            // Corner structural concrete buttresses
            for (int sx = -1; sx <= 1; sx += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                    Block(ConcreteDark, sx * 5.6f, 5.2f, sz * 5.3f, 2.4f, 5.6f, 2.4f, cut: 0.4f, taper: 0.82f, yaw: 45f);

            // 4. Recessed dark armored firing embrasure slits (front + flanks)
            Block(Gunmetal, 0f, 6.1f, 7.15f, 8.8f, 2.7f, 1.2f, cut: 0.3f);
            Block(Ink,      0f, 6.1f, 7.55f, 7.4f, 1.45f, 0.75f);
            Block(Hazard,   0f, 4.55f, 7.45f, 7.6f, 0.75f, 0.95f);

            for (int sx = -1; sx <= 1; sx += 2)
            {
                Block(Gunmetal, sx * 7.5f, 6.1f, 0.2f, 1.2f, 2.3f, 6.8f);
                Block(Ink,      sx * 7.9f, 6.1f, 0.2f, 0.7f, 1.25f, 5.4f);
            }

            // 5. Heavy riveted steel armored roof collar with team-colored identification bands
            Block(Steel, 0f, 9.25f, 0f, 13.0f, 1.4f, 12.4f, cut: 3.2f, taper: 0.94f, bevel: 0.45f);
            Block(Deep,  0f, 10.15f, 0f, 11.4f, 0.9f, 10.8f, cut: 2.8f);
            Block(Team,  0f, 10.55f, 0f, 11.9f, 0.85f, 11.3f, cut: 2.9f);

            // 6. Twin-barrel heavy defensive turret / tactical emitter crown
            Round(Gunmetal, 0f, 11.3f, -0.3f, 8.8f, 1.5f, 8.8f, sides: 10);
            Block(Steel,    0f, 12.8f, -0.3f, 8.6f, 2.7f, 8.8f, cut: 2.0f, taper: 0.84f, bevel: 0.75f);
            Block(Team,     0f, 14.3f, -0.3f, 5.8f, 0.75f, 5.6f, cut: 1.2f, bevel: 0.2f);
            Block(Light,    0f, 14.75f, -0.4f, 3.2f, 0.35f, 2.8f, cut: 0.5f);

            // Commander's riveted armored roof hatch & periscope
            Round(Steel,  -1.6f, 14.55f, -1.6f, 2.4f, 0.9f, 2.4f, sides: 8);
            Round(Chrome, -1.6f, 15.25f, -1.6f, 0.9f, 0.8f, 0.9f, sides: 6);

            // Twin heavy defensive autocannon barrels pointing +Z
            Block(Gunmetal, 0f, 12.7f, 4.1f, 4.6f, 1.9f, 1.6f, cut: 0.3f);
            for (int s = -1; s <= 1; s += 2)
            {
                float bx = s * 1.35f;
                Tube(Gunmetal, new Vector3(bx, 12.7f, 4.4f),  new Vector3(bx, 12.7f, 8.2f),  0.66f, 0.58f, 8);
                Tube(Chrome,   new Vector3(bx, 12.7f, 7.6f),  new Vector3(bx, 12.7f, 11.4f), 0.50f, 0.44f, 8);
                Tube(Gunmetal, new Vector3(bx, 12.7f, 11.1f), new Vector3(bx, 12.7f, 12.4f), 0.56f, 0.52f, 8);
                Round(Ink,     bx, 12.7f, 12.45f, 0.65f, 0.3f, 0.65f, sides: 6, pitch: 90f);
            }

            // Right-side prism / tactical targeting optic pod
            Block(Gunmetal, 4.7f, 13.0f, 0.6f, 1.9f, 1.9f, 3.2f, cut: 0.35f);
            Round(GlowCyan, 4.7f, 13.0f, 2.25f, 1.35f, 0.6f, 1.35f, sides: 8, pitch: 90f);
            Block(GlowCyan, 0f, 13.9f, 3.6f, 2.6f, 0.55f, 0.6f);
        }

        // Classic RA2 War Miner / Chrono Miner (武装采矿车)
        void Hauler()
        {
            Foot(19.0f, 27.0f);

            // 1. Heavy dual-side armored caterpillar treads & road wheel housings
            for (int s = -1; s <= 1; s += 2)
            {
                float tx = s * 6.9f;
                // Main track body
                Block(Rubber, tx, 2.65f, -0.4f, 4.3f, 4.9f, 19.6f, cut: 0.6f, bevel: 0.4f);
                // Sloped front & rear track drive sprocket ramps
                Wedge(Rubber, tx, 2.75f,  10.4f, 4.1f, 4.4f, 2.6f, yaw: 0f);
                Wedge(Rubber, tx, 2.75f, -11.2f, 4.1f, 4.4f, 2.6f, yaw: 180f);
                // Visible road wheel hubs along outer track face
                for (int w = 0; w < 4; w++)
                {
                    float wz = -7.0f + w * 4.6f;
                    Round(Gunmetal, tx + s * 2.15f, 2.1f, wz, 2.6f, 0.65f, 2.6f, sides: 8, roll: 90f);
                    Round(Chrome,   tx + s * 2.40f, 2.1f, wz, 1.1f, 0.40f, 1.1f, sides: 6, roll: 90f);
                }
                // Heavy armored mudguard track fenders
                Block(ArmorOlive, tx, 5.45f, -0.2f, 4.8f, 1.25f, 20.6f, cut: 0.7f, bevel: 0.35f);
                Block(Team,       tx + s * 1.95f, 5.55f, 6.2f, 1.15f, 1.05f, 5.2f);
            }

            // Lower armored chassis frame
            Block(ArmorDark, 0f, 3.8f, -0.5f, 10.6f, 3.4f, 21.4f, cut: 1.0f);

            // 2. Massive open rear dump hopper visibly heaped with bright gold ore
            const float hopZ = -3.6f;
            // Outer armored hopper walls (left, right, rear, front bulkhead)
            Block(Deep,     0f, 6.2f, hopZ, 12.2f, 3.2f, 14.0f, cut: 1.2f);
            Block(Team,    -6.0f, 8.2f, hopZ, 1.4f, 3.4f, 13.4f, roll: -10f);
            Block(Team,     6.0f, 8.2f, hopZ, 1.4f, 3.4f, 13.4f, roll:  10f);
            Block(Steel,    0f,   8.0f, hopZ - 6.7f, 12.4f, 3.4f, 1.4f, pitch: -12f);
            Block(Steel,    0f,   8.1f, hopZ + 6.7f, 11.8f, 3.6f, 1.3f);
            // Reinforced steel top hopper rails & rear hazard tailgate
            Block(Steel,   -6.35f, 9.9f, hopZ, 1.1f, 0.8f, 13.8f);
            Block(Steel,    6.35f, 9.9f, hopZ, 1.1f, 0.8f, 13.8f);
            Block(Hazard,   0f,    5.1f, hopZ - 7.3f, 11.4f, 1.5f, 1.0f);

            // Bright gold ore mound heaped high inside the hopper (instant overhead silhouette!)
            Block(OreShadow, 0f,    8.3f, hopZ,        9.8f, 2.4f, 11.2f, cut: 1.8f, taper: 0.82f);
            Block(GoldOre,   0f,    9.8f, hopZ + 0.3f, 8.4f, 2.5f, 9.4f,  cut: 2.0f, taper: 0.72f, bevel: 0.8f);
            Block(GoldOre,  -2.2f, 10.7f, hopZ - 1.6f, 4.4f, 2.2f, 4.8f,  cut: 1.0f, taper: 0.65f, yaw: 24f);
            Block(GoldOre,   2.3f, 10.9f, hopZ + 1.4f, 4.6f, 2.4f, 4.6f,  cut: 1.1f, taper: 0.60f, yaw: -18f);
            Block(GoldOre,   0.1f, 11.6f, hopZ - 0.1f, 4.2f, 2.1f, 4.4f,  cut: 1.0f, taper: 0.55f, yaw: 40f);
            Block(OreShadow, 2.6f, 10.1f, hopZ - 2.6f, 3.4f, 1.8f, 3.6f,  cut: 0.8f, taper: 0.65f, yaw: 14f);
            Block(GoldOre,  -2.4f, 10.2f, hopZ + 2.4f, 3.6f, 1.9f, 3.5f,  cut: 0.8f, taper: 0.60f, yaw: -32f);

            // 3. Forward armored cab with tinted glass visor & headlights
            const float cabZ = 6.9f;
            Block(ArmorOlive, 0f, 8.0f, cabZ, 10.8f, 5.4f, 6.4f, cut: 1.3f, taper: 0.88f, bevel: 0.75f);
            Block(Steel,      0f, 10.8f, cabZ - 0.2f, 8.6f, 0.9f, 5.2f, cut: 0.9f);
            // Sloped tinted cab windshield visor & center armored mullion
            Block(Glass,    0f, 8.75f, cabZ + 3.05f, 7.6f, 2.2f, 0.95f, pitch: -18f);
            Block(Gunmetal, 0f, 8.75f, cabZ + 3.30f, 0.85f, 2.4f, 0.65f, pitch: -18f);
            // Front armored headlights & side team stripes
            Block(GlowWarm, -3.5f, 6.3f, cabZ + 3.3f, 1.5f, 1.0f, 0.7f);
            Block(GlowWarm,  3.5f, 6.3f, cabZ + 3.3f, 1.5f, 1.0f, 0.7f);
            Block(Team,     -5.45f, 7.8f, cabZ, 0.6f, 2.1f, 4.4f);
            Block(Team,      5.45f, 7.8f, cabZ, 0.6f, 2.1f, 4.4f);

            // 4. Twin vertical heavy diesel exhaust stacks behind cab
            for (int s = -1; s <= 1; s += 2)
            {
                Tube(Gunmetal, new Vector3(s * 5.2f, 6.0f, 3.6f), new Vector3(s * 5.2f, 12.6f, 3.3f), 0.72f, 0.64f, 8);
                Tube(Chrome,   new Vector3(s * 5.2f, 7.2f, 3.55f), new Vector3(s * 5.2f, 10.6f, 3.4f), 0.86f, 0.86f, 8);
            }

            // 5. Compact top defensive War Miner autocannon turret
            Round(Gunmetal, 0f, 11.7f, cabZ - 0.3f, 4.8f, 1.4f, 4.8f, sides: 8);
            Block(Team,     0f, 12.8f, cabZ - 0.3f, 4.4f, 1.7f, 4.4f, cut: 0.9f, bevel: 0.35f);
            Block(Light,    0f, 13.75f, cabZ - 0.4f, 2.4f, 0.4f, 2.2f);
            Round(GlowCyan, -1.5f, 13.2f, cabZ + 1.4f, 0.9f, 0.7f, 0.9f, sides: 6);
            for (int s = -1; s <= 1; s += 2)
                Tube(Gunmetal, new Vector3(s * 0.75f, 12.7f, cabZ + 1.8f),
                               new Vector3(s * 0.75f, 12.7f, cabZ + 5.8f), 0.42f, 0.36f, 6);

            // 6. Unmistakable wide front mechanical ore scoop / jaws tilted forward (+Z)
            Block(Steel,       0f, 3.0f, 12.6f, 14.2f, 2.3f, 3.8f, pitch: 22f);
            Block(Hazard,      0f, 2.3f, 14.2f, 13.6f, 1.15f, 1.35f, pitch: 22f);
            Block(CraneYellow, -6.9f, 3.9f, 12.8f, 1.3f, 3.6f, 4.4f, pitch: 18f);
            Block(CraneYellow,  6.9f, 3.9f, 12.8f, 1.3f, 3.6f, 4.4f, pitch: 18f);
            // Articulated hydraulic scoop arms & pistons
            for (int s = -1; s <= 1; s += 2)
            {
                Tube(Gunmetal, new Vector3(s * 5.8f, 6.2f, 9.2f),  new Vector3(s * 6.8f, 4.4f, 12.8f), 0.65f, 0.55f, 6);
                Tube(Chrome,   new Vector3(s * 5.2f, 7.2f, 9.5f),  new Vector3(s * 6.6f, 5.2f, 12.2f), 0.38f, 0.38f, 6);
            }
            // Five heavy steel digger teeth jutting forward along +Z
            for (int i = -2; i <= 2; i++)
            {
                float fx = i * 2.85f;
                Wedge(Chrome,   fx, 1.85f, 15.3f, 1.25f, 1.45f, 2.4f, yaw: 0f);
                Block(Gunmetal, fx, 1.55f, 14.1f, 1.45f, 0.90f, 1.1f);
            }
        }

        // Classic RA2 Rhino / Grizzly Heavy Battle Tank (主战坦克)
        void Armor()
        {
            Foot(21.0f, 26.5f);

            // 1. Wide protruding armored side track housings (classic chunky RA2 stance)
            for (int s = -1; s <= 1; s += 2)
            {
                float tx = s * 7.3f;
                // Heavy rubber caterpillar track pod
                Block(Rubber, tx, 2.65f, -0.3f, 4.7f, 4.8f, 20.6f, cut: 0.55f, bevel: 0.35f);
                // Angled front & rear track sprocket ramps
                Wedge(Rubber, tx, 2.75f,  10.9f, 4.5f, 4.5f, 2.7f, yaw: 0f);
                Wedge(Rubber, tx, 2.75f, -11.5f, 4.5f, 4.5f, 2.7f, yaw: 180f);
                // Visible road wheels along outer track flank
                for (int w = 0; w < 5; w++)
                {
                    float wz = -7.8f + w * 3.85f;
                    Round(Gunmetal, tx + s * 2.35f, 2.0f, wz, 2.45f, 0.65f, 2.45f, sides: 8, roll: 90f);
                    Round(Chrome,   tx + s * 2.60f, 2.0f, wz, 0.95f, 0.35f, 0.95f, sides: 6, roll: 90f);
                }
                // Heavy overhanging armored track skirts & mudguards
                Block(ArmorOlive, tx, 5.55f, -0.2f, 5.2f, 1.35f, 22.8f, cut: 0.8f, bevel: 0.35f);
                Block(ArmorDark,  tx + s * 2.45f, 4.35f, -0.2f, 0.65f, 1.85f, 18.8f);
                // Crisp team-colored front mudguard markings
                Block(Team,       tx, 6.30f,  7.4f, 4.0f, 0.45f, 4.2f);
                Block(Gunmetal,   tx, 5.55f, 11.4f, 4.8f, 1.10f, 1.5f, pitch: 26f);
            }

            // 2. Heavy sloped glacis hull, engine deck louvers & rear twin exhaust drums
            Block(ArmorDark,  0f, 3.65f, -0.6f, 11.0f, 3.5f, 20.6f, cut: 0.9f);
            Block(ArmorOlive, 0f, 6.35f, -1.6f, 11.4f, 3.2f, 16.4f, cut: 1.1f, taper: 0.95f, bevel: 0.45f);
            // Sloped front glacis wedge
            Wedge(ArmorOlive, 0f, 6.20f, 9.2f, 11.2f, 3.3f, 5.4f, yaw: 0f);
            // Crisp team-colored armor identification panel on front glacis
            Block(Team,     0f, 6.65f, 8.9f, 6.2f, 0.55f, 3.4f, pitch: 31f);
            Block(Light,    0f, 6.85f, 9.1f, 3.0f, 0.35f, 1.2f, pitch: 31f);
            // Armored front headlights & tow shackles
            for (int s = -1; s <= 1; s += 2)
            {
                Block(Gunmetal, s * 4.5f, 6.55f, 10.6f, 1.5f, 1.15f, 1.3f);
                Block(GlowWarm, s * 4.5f, 6.55f, 11.25f, 1.0f, 0.70f, 0.45f);
                Block(Chrome,   s * 3.1f, 4.55f, 11.65f, 0.9f, 0.85f, 1.4f);
            }

            // Rear raised engine deck with slatted cooling louvers
            Block(Steel, 0f, 8.05f, -6.9f, 9.8f, 1.0f, 6.0f, cut: 0.8f);
            for (int g = 0; g < 4; g++)
                Block(Ink, 0f, 8.60f, -8.8f + g * 1.25f, 7.6f, 0.35f, 0.65f);

            // Iconic RA2 twin rear cylindrical exhaust / fuel drums
            for (int s = -1; s <= 1; s += 2)
            {
                Round(Gunmetal,  s * 2.9f, 6.75f, -11.3f, 2.5f, 4.6f, 2.5f, sides: 10, roll: 90f);
                Round(ArmorDark, s * 2.9f, 6.75f, -11.3f, 2.7f, 0.8f, 2.7f, sides: 10, roll: 90f);
            }

            // 3. Compact blocky-beveled classic RA2 heavy turret
            const float turZ = 0.8f;
            Round(Gunmetal,   0f, 8.35f, turZ, 10.0f, 0.9f, 10.0f, sides: 12);
            Block(ArmorOlive, 0f, 10.65f, turZ, 11.2f, 4.4f, 12.2f, cut: 2.5f, taper: 0.84f, bevel: 0.95f);
            // Sloped turret front cheek armor plates
            Block(Steel, -3.4f, 10.5f, turZ + 4.8f, 3.8f, 3.2f, 2.2f, yaw: -18f, pitch: -12f);
            Block(Steel,  3.4f, 10.5f, turZ + 4.8f, 3.8f, 3.2f, 2.2f, yaw:  18f, pitch: -12f);

            // Crisp team-colored turret roof & cheek identification panels
            Block(Team,  -2.9f, 12.95f, turZ + 0.6f, 3.1f, 0.55f, 6.8f, cut: 0.4f);
            Block(Team,   2.9f, 12.95f, turZ + 0.6f, 3.1f, 0.55f, 6.8f, cut: 0.4f);
            Block(Light,  0f,   13.05f, turZ - 2.4f, 5.8f, 0.45f, 1.5f);

            // Rear turret stowage bustle rack & rolled tarp
            Block(Gunmetal, 0f, 10.8f, turZ - 6.7f, 7.8f, 2.4f, 2.5f, cut: 0.6f);
            Round(ArmorTan, 0f, 11.8f, turZ - 7.1f, 1.7f, 6.2f, 1.7f, sides: 8, roll: 90f);

            // Side smoke-grenade launchers
            for (int s = -1; s <= 1; s += 2)
                Block(Gunmetal, s * 5.65f, 10.8f, turZ + 1.8f, 1.1f, 1.4f, 2.2f, yaw: s * 18f);

            // Offset commander's cupola hatch, pintle MG & radio whip antenna
            Round(Steel,    -1.9f, 13.45f, turZ - 0.8f, 3.6f, 1.3f, 3.6f, taper: 0.9f, sides: 10);
            Round(Deep,     -1.9f, 14.15f, turZ - 0.8f, 2.6f, 0.5f, 2.6f, sides: 8);
            Tube(Gunmetal,  new Vector3(-0.3f, 13.8f, turZ + 0.3f), new Vector3(-0.3f, 14.2f, turZ + 3.4f), 0.30f, 0.24f, 6);
            Tube(Chrome,    new Vector3(-3.9f, 12.6f, turZ - 4.4f), new Vector3(-4.4f, 18.8f, turZ - 5.2f), 0.20f, 0.08f, 6);

            // 4. Thick heavy straight main cannon barrel with muzzle brake + coaxial barrel
            Block(Gunmetal, 0f, 10.75f, turZ + 5.7f, 4.4f, 2.9f, 2.5f, cut: 0.5f, bevel: 0.35f);
            Tube(Gunmetal,  new Vector3(0f, 10.8f, turZ + 5.8f),  new Vector3(0f, 10.8f, turZ + 10.8f), 1.35f, 1.14f, 10);
            Tube(Steel,     new Vector3(0f, 10.8f, turZ + 10.4f), new Vector3(0f, 10.8f, turZ + 18.2f), 0.96f, 0.86f, 10);
            // Heavy slotted RA2 muzzle brake & bore
            Block(Gunmetal, 0f, 10.8f, turZ + 19.0f, 2.45f, 2.15f, 2.5f, cut: 0.45f, bevel: 0.25f);
            Round(Ink,      0f, 10.8f, turZ + 20.3f, 1.25f, 0.35f, 1.25f, sides: 8, pitch: 90f);
            // Coaxial MG barrel beside mantlet
            Tube(Chrome,    new Vector3(1.85f, 10.85f, turZ + 6.0f), new Vector3(1.85f, 10.85f, turZ + 9.8f), 0.30f, 0.25f, 6);
        }

        // Classic RA2 GI / Conscript Infantry (步枪兵) & British Sniper (狙击手)
        void Scout(bool sniper)
        {
            if (sniper)
            {
                BuildSniper();
                return;
            }
            BuildRifleman();
        }

        void BuildRifleman()
        {
            Foot(9.0f, 9.0f);

            // 1. Boots & legs in grounded combat stance
            Block(Rubber,     -1.7f, 0.95f,  1.15f, 2.1f, 1.9f, 3.0f, cut: 0.35f);
            Block(Rubber,      1.7f, 0.95f, -1.05f, 2.1f, 1.9f, 3.0f, cut: 0.35f);
            Tube(ArmorOlive,  new Vector3(-1.7f, 1.7f,  0.9f), new Vector3(-1.4f, 5.5f,  0.3f), 1.15f, 1.25f, 8);
            Tube(ArmorOlive,  new Vector3( 1.7f, 1.7f, -0.9f), new Vector3( 1.4f, 5.5f, -0.3f), 1.15f, 1.25f, 8);

            // 2. Armored torso vest, utility belt, pouches & tactical field backpack
            Block(ArmorOlive, 0f, 7.55f, 0f, 5.2f, 4.7f, 3.6f, cut: 0.8f, taper: 1.04f, bevel: 0.45f);
            Block(ArmorDark,  0f, 7.75f, 0.35f, 4.5f, 3.7f, 3.5f, cut: 0.6f, bevel: 0.35f);
            Block(ArmorTan,   0f, 5.55f, 0.1f,  5.5f, 1.1f, 3.9f, cut: 0.5f);
            // Front ammo pouches
            Block(ArmorTan,  -1.4f, 5.75f, 2.05f, 1.35f, 1.3f, 0.9f);
            Block(ArmorTan,   1.4f, 5.75f, 2.05f, 1.35f, 1.3f, 0.9f);
            // Bulky GI field backpack + bedroll
            Block(ArmorTan,   0f, 7.85f, -2.55f, 4.0f, 3.8f, 2.2f, cut: 0.5f, bevel: 0.35f);
            Round(ArmorDark,  0f, 10.05f, -2.55f, 1.35f, 4.3f, 1.35f, sides: 8, roll: 90f);

            // 3. Distinct team-colored shoulder pads & chest insignia
            Block(Team,  -3.05f, 9.15f,  0.1f, 2.1f, 2.1f, 3.1f, cut: 0.45f, bevel: 0.35f);
            Block(Team,   3.05f, 9.15f,  0.1f, 2.1f, 2.1f, 3.1f, cut: 0.45f, bevel: 0.35f);
            Block(Light, -3.15f, 10.05f, 0.1f, 1.6f, 0.45f, 2.2f);
            Block(Light,  3.15f, 10.05f, 0.1f, 1.6f, 0.45f, 2.2f);
            Block(Team,   0f,    8.45f,  2.05f, 2.8f, 1.4f, 0.55f);

            // 4. Head & classic RA2 steel combat helmet with brim
            Round(Skin,      0f, 11.45f,  0.3f, 3.1f, 2.8f, 3.2f, sides: 10);
            Round(ArmorDark, 0f, 12.60f,  0.2f, 4.5f, 0.85f, 4.7f, taper: 0.92f, sides: 10); // helmet brim
            Round(Steel,     0f, 13.55f,  0.2f, 4.0f, 1.85f, 4.1f, taper: 0.62f, sides: 10, bevel: 0.4f);
            Round(Team,      0f, 12.95f,  0.2f, 4.25f, 0.65f, 4.35f, sides: 10);            // faction helmet band

            // 5. Arms gripping forward-pointing assault rifle (+Z)
            Tube(ArmorOlive, new Vector3( 2.85f, 8.7f,  0.2f), new Vector3( 2.15f, 7.6f,  2.8f), 0.95f, 0.80f, 8);
            Round(Skin,      2.05f, 7.55f, 3.05f, 1.2f, 1.1f, 1.2f, sides: 6);
            Tube(ArmorOlive, new Vector3(-2.85f, 8.7f,  0.4f), new Vector3( 0.65f, 7.5f,  4.1f), 0.95f, 0.78f, 8);
            Round(Skin,      1.15f, 7.45f, 4.45f, 1.2f, 1.1f, 1.2f, sides: 6);

            // Assault rifle aligned cleanly toward +Z
            const float gx = 1.45f, gy = 7.95f;
            Block(Wood,     gx, gy - 0.15f, 1.35f, 0.75f, 1.25f, 2.5f);                     // stock
            Block(Gunmetal, gx, gy,         3.95f, 0.90f, 1.20f, 3.5f, cut: 0.15f);          // receiver
            Block(Gunmetal, gx, gy - 1.15f, 4.55f, 0.65f, 1.55f, 1.0f, pitch: 18f);          // magazine
            Tube(Steel,     new Vector3(gx, gy + 0.15f, 5.5f), new Vector3(gx, gy + 0.15f, 9.1f), 0.36f, 0.30f, 6);
            Block(Gunmetal, gx, gy + 0.65f, 8.35f, 0.35f, 0.75f, 0.45f);                     // front sight post
            Round(Ink,      gx, gy + 0.15f, 9.15f, 0.42f, 0.25f, 0.42f, sides: 6, pitch: 90f);
        }

        void BuildSniper()
        {
            Foot(9.8f, 11.4f);

            // 1. Low-profile crouched recon stance
            Block(Rubber,    -1.9f, 0.85f,  2.15f, 2.0f, 1.7f, 2.8f, cut: 0.35f);
            Block(Rubber,     1.8f, 0.85f, -2.25f, 2.0f, 1.7f, 2.8f, cut: 0.35f);
            Tube(ArmorDark,  new Vector3(-1.85f, 1.5f,  2.0f), new Vector3(-1.5f, 4.3f,  0.8f), 1.05f, 1.15f, 8);
            Tube(ArmorDark,  new Vector3( 1.75f, 1.5f, -2.0f), new Vector3( 1.3f, 4.3f, -0.7f), 1.05f, 1.15f, 8);

            // 2. Forward-crouched torso with team chest insignia
            Block(ArmorDark,  0f, 6.25f, 0.25f, 4.8f, 4.1f, 3.6f, cut: 0.7f, bevel: 0.4f, pitch: 20f);
            Block(Team,       0f, 6.95f, 2.15f, 2.7f, 1.5f, 0.6f, pitch: 20f);
            Block(Light,      0f, 7.25f, 2.35f, 1.5f, 0.55f, 0.4f, pitch: 20f);

            // 3. Draped olive/camo recon cloak / cape (distinct triangular overhead silhouette)
            Wedge(ArmorDark,  0f, 6.15f, -2.55f, 6.8f, 5.2f, 4.6f, yaw: 180f);
            Block(ArmorOlive, 0f, 8.20f, -0.55f, 6.8f, 1.5f, 4.5f, cut: 1.2f, taper: 0.85f, bevel: 0.4f, pitch: 12f);
            Block(ArmorTan,  -2.2f, 6.55f, -2.25f, 2.1f, 3.8f, 1.4f, pitch: -24f, yaw: -16f);
            Block(ArmorTan,   2.2f, 6.55f, -2.25f, 2.1f, 3.8f, 1.4f, pitch: -24f, yaw:  16f);
            // Crisp team shoulder tabs on cloak mantle
            Block(Team,      -2.85f, 8.85f,  0.15f, 1.85f, 0.9f, 2.6f, cut: 0.35f);
            Block(Team,       2.85f, 8.85f,  0.15f, 1.85f, 0.9f, 2.6f, cut: 0.35f);

            // 4. Low crouched head & classic wide-brimmed recon boonie hat
            Round(Skin,       0f, 9.45f,  1.25f, 2.9f, 2.5f, 3.0f, sides: 10);
            Round(ArmorTan,   0f, 10.35f, 1.15f, 5.8f, 0.55f, 5.6f, taper: 0.95f, sides: 12, pitch: 6f); // wide boonie brim
            Round(ArmorOlive, 0f, 11.15f, 1.10f, 3.4f, 1.35f, 3.5f, taper: 0.78f, sides: 10, pitch: 6f); // boonie crown
            Round(Team,       0f, 10.75f, 1.12f, 3.65f, 0.45f, 3.75f, sides: 10, pitch: 6f);             // team hatband

            // 5. Arms & unmistakably extra-long scoped anti-materiel sniper rifle + optical scope + bipod
            Tube(ArmorDark, new Vector3( 2.65f, 7.6f, 0.4f), new Vector3( 1.95f, 6.6f, 3.1f), 0.88f, 0.72f, 8);
            Round(Skin,     1.75f, 6.55f, 3.35f, 1.1f, 1.0f, 1.1f, sides: 6);
            Tube(ArmorDark, new Vector3(-2.65f, 7.6f, 0.7f), new Vector3( 0.85f, 6.5f, 5.1f), 0.88f, 0.72f, 8);
            Round(Skin,     1.20f, 6.50f, 5.35f, 1.1f, 1.0f, 1.1f, sides: 6);

            const float rx = 1.25f, ry = 7.05f;
            Block(Wood,     rx, ry - 0.10f,  0.15f, 0.75f, 1.30f, 3.6f);                     // long sniper stock
            Block(Gunmetal, rx, ry + 0.05f,  4.05f, 0.95f, 1.30f, 4.4f, cut: 0.18f);         // heavy receiver
            Block(Gunmetal, rx, ry - 1.00f,  4.35f, 0.70f, 1.25f, 1.45f);                    // box magazine
            // Extra-long heavy fluted anti-materiel barrel reaching z = +15.8
            Tube(Steel,     new Vector3(rx, ry + 0.15f, 6.0f),  new Vector3(rx, ry + 0.15f, 14.3f), 0.44f, 0.34f, 8);
            // Rectangular heavy muzzle brake & bore
            Block(Gunmetal, rx, ry + 0.15f, 15.05f, 1.25f, 0.95f, 1.65f, cut: 0.18f);
            Round(Ink,      rx, ry + 0.15f, 15.90f, 0.52f, 0.25f, 0.52f, sides: 6, pitch: 90f);

            // Prominent high-mounted optical sniper scope with glowing cyan objective lens
            Block(Chrome,   rx, ry + 0.90f, 3.15f, 0.45f, 0.70f, 0.45f);
            Block(Chrome,   rx, ry + 0.90f, 5.45f, 0.45f, 0.70f, 0.45f);
            Tube(Gunmetal,  new Vector3(rx, ry + 1.45f, 1.85f), new Vector3(rx, ry + 1.45f, 6.85f), 0.48f, 0.62f, 8);
            Round(GlowCyan, rx, ry + 1.45f, 6.95f, 0.96f, 0.35f, 0.96f, sides: 8, pitch: 90f);

            // Deployed twin V-shaped front bipod legs
            Tube(Chrome, new Vector3(rx, ry - 0.30f, 9.2f), new Vector3(rx - 1.95f, 1.2f, 10.6f), 0.22f, 0.18f, 6);
            Tube(Chrome, new Vector3(rx, ry - 0.30f, 9.2f), new Vector3(rx + 1.95f, 1.2f, 10.6f), 0.22f, 0.18f, 6);
        }
    }
}
