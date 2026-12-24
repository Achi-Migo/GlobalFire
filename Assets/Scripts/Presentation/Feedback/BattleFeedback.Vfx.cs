using UnityEngine;

namespace GlobalFire.Presentation
{
    // Modern RA2-style combat VFX on pooled URP particle layers (VfxParticles). Every effect is inferred from
    // PresentationFrame diffs; all variation is hash(id, tick, k) so replays look identical and the simulation
    // is never touched. Legacy mesh FX in BattleFeedback.cs remain as the fallback when the VFX shader/textures
    // are unavailable (VfxOn == false).
    public sealed partial class BattleFeedback
    {
        VfxParticles _vfx;
        bool VfxOn => _vfx != null && _vfx.Ready;
        /// <summary>Live particles across all VFX layers (0 when the particle kit is unavailable).</summary>
        public int LiveVfxParticles => _vfx != null ? _vfx.LiveParticles : 0;
        public bool VfxReady => VfxOn;

        // Tints applied to the painted (premultiplied) textures. Fire/flash colour lives in the textures.
        static readonly Color32 CWhite = new Color32(255, 255, 255, 255);
        static readonly Color32 CSoot = new Color32(70, 64, 60, 215);
        static readonly Color32 CSmoke = new Color32(140, 134, 126, 200);
        static readonly Color32 CDirt = new Color32(196, 160, 116, 165);
        static readonly Color32 CDust = new Color32(214, 192, 154, 150);
        static readonly Color32 CBurnSmoke = new Color32(92, 86, 80, 190);
        static readonly Color32 CSparkHot = new Color32(255, 196, 104, 255);
        static readonly Color32 CSparkBlue = new Color32(150, 205, 255, 255);
        static readonly Color32 CGlowFire = new Color32(255, 146, 52, 255);
        static readonly Color32 CGlowMuzzle = new Color32(255, 196, 120, 255);
        static readonly Color32 CGlowTesla = new Color32(96, 160, 255, 255);
        static readonly Color32 CGlowPrism = new Color32(180, 236, 255, 255);
        static readonly Color32 CShock = new Color32(255, 214, 160, 230);
        static readonly Color32 COre = new Color32(255, 214, 96, 255);
        static readonly Color32 CMarkerMove = new Color32(110, 255, 130, 255);
        static readonly Color32 CMarkerAttack = new Color32(255, 84, 60, 255);

        static readonly Color TeslaOuterHdr = new Color(0.40f, 1.25f, 3.60f, 0.95f);
        static readonly Color TeslaCoreHdr = new Color(2.40f, 3.10f, 4.40f, 1.00f);

        // ------------------------------------------------------------------ delayed events (impacts, chains)
        enum Pending : byte { RifleImpact, CannonImpact, HeavyImpact, RocketImpact, V3Impact, FlakBurst, BuildingBlast, BuildingFinale, SmokeColumn, SecondaryBlast }

        struct PendingFx
        {
            public float At;
            public Pending Kind;
            public Vector3 Pos;
            public float Scale;
            public int Seed;
            public bool Flag;
        }

        const int MaxPending = 96;
        readonly PendingFx[] _pending = new PendingFx[MaxPending];
        int _pendingCount;
        float _vfxClock;

        // Move / attack order click feedback from PlayerController (presentation-only, no simulation input)
        static bool s_orderQueued;
        static Vector2 s_orderAt;
        static bool s_orderAttack;

        /// <summary>Called by the input layer after an order is issued; draws the RA2-style click marker.</summary>
        public static void NotifyOrder(Vector2 target, bool isAttack)
        {
            s_orderQueued = true;
            s_orderAt = target;
            s_orderAttack = isAttack;
        }

        void InitVfx()
        {
            // Capture-only A/B switch: GFVFXLEGACY=1 keeps the pre-particle mesh FX for before/after review.
            if (System.Environment.GetEnvironmentVariable("GFVFXLEGACY") == "1") return;
            _vfx = new VfxParticles(_fxRoot);
        }

        void DisposeVfx()
        {
            _vfx?.Dispose();
            _vfx = null;
        }

        void ClearVfx()
        {
            _pendingCount = 0;
            _vfx?.Clear();
        }

        void Schedule(float delay, Pending kind, Vector3 pos, float scale, int seed, bool flag = false)
        {
            if (_pendingCount >= MaxPending) return; // budget: drop the newest rather than stall
            _pending[_pendingCount++] = new PendingFx { At = _vfxClock + delay, Kind = kind, Pos = pos, Scale = scale, Seed = seed, Flag = flag };
        }

        void StepVfx(float dt)
        {
            _vfxClock += dt;
            if (s_orderQueued)
            {
                s_orderQueued = false;
                if (VfxOn) SpawnOrderMarker(s_orderAt, s_orderAttack);
            }
            for (int i = _pendingCount - 1; i >= 0; i--)
            {
                if (_pending[i].At > _vfxClock) continue;
                var p = _pending[i];
                _pending[i] = _pending[--_pendingCount];
                if (VfxOn) RunPending(p);
            }
        }

        void RunPending(in PendingFx p)
        {
            switch (p.Kind)
            {
                case Pending.RifleImpact: VfxBulletImpact(p.Pos, p.Seed, p.Flag, 1f); break;
                case Pending.CannonImpact: VfxShellImpact(p.Pos, p.Seed, p.Flag, 1f); break;
                case Pending.HeavyImpact: VfxShellImpact(p.Pos, p.Seed, p.Flag, 1.35f); break;
                case Pending.RocketImpact: VfxShellImpact(p.Pos, p.Seed, p.Flag, 1.15f); break;
                case Pending.V3Impact: VfxExplosion(new Vector3(p.Pos.x, 0.9f, p.Pos.z), 1.45f, p.Seed, debris: true, scorch: true, light: true); break;
                case Pending.FlakBurst: VfxFlakBurst(p.Pos, p.Seed); break;
                case Pending.BuildingBlast: VfxExplosion(p.Pos, p.Scale, p.Seed, debris: true, scorch: false, light: false); break;
                case Pending.BuildingFinale: VfxExplosion(p.Pos, p.Scale, p.Seed, debris: true, scorch: true, light: true); break;
                case Pending.SmokeColumn: VfxSmokeColumn(p.Pos, p.Scale, p.Seed); break;
                case Pending.SecondaryBlast: VfxExplosion(p.Pos, p.Scale, p.Seed, debris: false, scorch: false, light: false); break;
            }
        }

        // ------------------------------------------------------------------ emit helpers
        static uint USeed(int seed, int k) => HashU32((uint)seed * 2654435761u ^ (uint)(k + 1) * 0x85EBCA6Bu);
        static float Rot(int seed, int k) => Hash01(seed, k) * 360f;

        void Emit(VfxParticles.Layer layer, Vector3 pos, Vector3 vel, float size, float life, Color32 c, int seed, int k, float spin = 0f)
        {
            _vfx.Emit(layer, pos, vel, size, life, c, Rot(seed, k), spin * HashSigned(seed, k + 101), USeed(seed, k));
        }

        Vector3 HemiDir(int seed, int k, float upBias)
        {
            float a = Hash01(seed, k) * Mathf.PI * 2f;
            float up = upBias + (1f - upBias) * Hash01(seed, k + 37);
            float h = Mathf.Sqrt(Mathf.Max(0f, 1f - up * up));
            return new Vector3(Mathf.Cos(a) * h, up, Mathf.Sin(a) * h);
        }

        void EmitSparks(Vector3 at, int count, float speed, float size, float life, Color32 c, int seed, float upBias = 0.25f)
        {
            for (int k = 0; k < count; k++)
            {
                Vector3 d = HemiDir(seed, k * 3 + 1, upBias);
                float s = speed * (0.55f + 0.75f * Hash01(seed, k * 3 + 2));
                Emit(VfxParticles.Layer.Spark, at, d * s, size * (0.7f + 0.6f * Hash01(seed, k * 3 + 3)),
                    life * (0.6f + 0.6f * Hash01(seed, k * 3 + 4)), c, seed, k * 5 + 700);
            }
        }

        // ------------------------------------------------------------------ explosions
        /// <summary>
        /// Layered explosion. scale 1 = medium vehicle (fireball ~30 m). Flash glow + flipbook fireballs + ground
        /// shockwave + hot sparks + tumbling debris + painted smoke billows + dirt kick-up + embers + scorch decal.
        /// </summary>
        void VfxExplosion(Vector3 ground, float scale, int seed, bool debris, bool scorch, bool light)
        {
            float s = scale;
            Vector3 c = ground + Vector3.up * (5.5f * s);
            if (light) SpawnFlashLight(c, new Color(1f, 0.58f, 0.26f), 8f * Mathf.Min(1.6f, s), 95f * s, 0.5f);

            Emit(VfxParticles.Layer.Glow, c, Vector3.zero, 42f * s, 0.28f, CGlowFire, seed, 1);
            Emit(VfxParticles.Layer.Fireball, c, Vector3.up * (6f * s), 46f * s, 1.05f + 0.15f * s, CWhite, seed, 2, 20f);
            for (int k = 0; k < 3; k++)
            {
                Vector3 o = new Vector3(HashSigned(seed, 10 + k) * 9f, 2f + Hash01(seed, 20 + k) * 7f, HashSigned(seed, 30 + k) * 9f) * s;
                Emit(VfxParticles.Layer.Fireball, c + o, o * 1.6f + Vector3.up * 4f * s, (24f + Hash01(seed, 40 + k) * 10f) * s,
                    0.75f + 0.25f * Hash01(seed, 50 + k), CWhite, seed, 60 + k, 40f);
            }
            Emit(VfxParticles.Layer.Shock, ground + Vector3.up * 0.8f, Vector3.zero, 86f * s, 0.42f, CShock, seed, 3);
            EmitSparks(c, Mathf.RoundToInt(14 * Mathf.Clamp(s, 0.6f, 1.8f)), 95f * s, 2.2f * s, 0.75f, CSparkHot, seed + 11, 0.2f);
            // slow embers drifting up
            for (int k = 0; k < 6; k++)
            {
                Vector3 d = HemiDir(seed + 7, k, 0.6f);
                Emit(VfxParticles.Layer.Spark, c + d * 6f * s, d * 22f * s, 1.3f * s, 1.3f + 0.6f * Hash01(seed, 300 + k), CSparkHot, seed, 310 + k);
            }
            if (debris)
            {
                int n = Mathf.RoundToInt(9 * Mathf.Clamp(s, 0.6f, 2f));
                for (int k = 0; k < n; k++)
                {
                    Vector3 d = HemiDir(seed + 3, k, 0.45f);
                    float sp = (38f + 40f * Hash01(seed, 400 + k)) * Mathf.Sqrt(s);
                    Emit(VfxParticles.Layer.Debris, c + d * 3f, d * sp, (2.6f + 2.6f * Hash01(seed, 420 + k)) * s,
                        1.5f + 0.5f * Hash01(seed, 440 + k), CWhite, seed, 460 + k, 520f);
                }
            }
            for (int k = 0; k < 5; k++)
            {
                Vector3 o = new Vector3(HashSigned(seed, 500 + k) * 10f, 4f + k * 3f, HashSigned(seed, 510 + k) * 10f) * s;
                Vector3 v = new Vector3(HashSigned(seed, 520 + k) * 6f, 9f + 5f * Hash01(seed, 530 + k), HashSigned(seed, 540 + k) * 6f) * s;
                Emit(VfxParticles.Layer.Smoke, c + o, v, (24f + 8f * Hash01(seed, 550 + k)) * s, 2.8f + 0.9f * Hash01(seed, 560 + k),
                    k < 2 ? CSoot : CSmoke, seed, 570 + k, 22f);
            }
            for (int k = 0; k < 6; k++)
            {
                float a = (k / 6f + Hash01(seed, 600 + k) * 0.1f) * Mathf.PI * 2f;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Emit(VfxParticles.Layer.Smoke, ground + d * 8f * s + Vector3.up * 3f * s, d * 30f * s + Vector3.up * 4f,
                    19f * s, 1.0f + 0.3f * Hash01(seed, 610 + k), CDirt, seed, 620 + k, 30f);
            }
            if (scorch)
                Emit(VfxParticles.Layer.Scorch, ground + Vector3.up * 0.35f, Vector3.zero, 36f * s, 16f, CWhite, seed, 700);
        }

        void VfxSmallDeath(Vector3 ground, int seed)
        {
            // Infantry: no gore, a quick dust puff + spark (readable at RTS zoom).
            Emit(VfxParticles.Layer.Glow, ground + Vector3.up * 4f, Vector3.zero, 12f, 0.16f, CGlowMuzzle, seed, 1);
            for (int k = 0; k < 3; k++)
            {
                Vector3 d = HemiDir(seed, k, 0.3f);
                Emit(VfxParticles.Layer.Smoke, ground + Vector3.up * 3f + d * 2f, d * 10f + Vector3.up * 3f, 9f, 1.0f, CDust, seed, 10 + k, 40f);
            }
            EmitSparks(ground + Vector3.up * 4f, 3, 30f, 1.2f, 0.35f, CSparkHot, seed + 3);
        }

        void VfxSmokeColumn(Vector3 at, float scale, int seed)
        {
            for (int k = 0; k < 2; k++)
            {
                Vector3 o = new Vector3(HashSigned(seed, k) * 6f, 0f, HashSigned(seed, k + 9) * 6f) * scale;
                Emit(VfxParticles.Layer.Smoke, at + o, new Vector3(3f, 16f + 5f * Hash01(seed, k + 3), 2f) * scale,
                    (20f + 6f * Hash01(seed, k + 5)) * scale, 3.4f, CSoot, seed, 20 + k, 18f);
            }
            Emit(VfxParticles.Layer.Fire, at + Vector3.up * 2f, Vector3.up * 6f, 16f * scale, 0.9f, CWhite, seed, 40);
        }

        void VfxFlakBurst(Vector3 at, int seed)
        {
            Emit(VfxParticles.Layer.Glow, at, Vector3.zero, 14f, 0.14f, CGlowMuzzle, seed, 1);
            Emit(VfxParticles.Layer.Smoke, at, Vector3.up * 2f, 10f, 1.1f, CSoot, seed, 2, 30f);
            EmitSparks(at, 4, 26f, 1.1f, 0.3f, CSparkHot, seed + 5, -0.2f);
        }

        void VfxBulletImpact(Vector3 at, int seed, bool hard, float s)
        {
            if (hard)
            {
                EmitSparks(at, 3, 34f * s, 1.2f, 0.28f, CSparkHot, seed, 0.1f);
                Emit(VfxParticles.Layer.Glow, at, Vector3.zero, 6f * s, 0.08f, CGlowMuzzle, seed, 9);
            }
            else
            {
                Vector3 g = new Vector3(at.x, 1.5f, at.z);
                Emit(VfxParticles.Layer.Smoke, g, Vector3.up * 7f, 6.5f * s, 0.55f, CDirt, seed, 1, 60f);
                EmitSparks(g, 2, 22f * s, 0.9f, 0.22f, CSparkHot, seed + 3, 0.5f);
            }
        }

        void VfxShellImpact(Vector3 at, int seed, bool hard, float s)
        {
            Emit(VfxParticles.Layer.Glow, at, Vector3.zero, 26f * s, 0.18f, CGlowFire, seed, 1);
            Emit(VfxParticles.Layer.Fireball, at, Vector3.up * 5f, 15f * s, 0.6f, CWhite, seed, 2, 50f);
            EmitSparks(at, Mathf.RoundToInt(7 * s), 60f * s, 1.6f, 0.5f, CSparkHot, seed + 1, 0.15f);
            if (!hard)
            {
                Vector3 g = new Vector3(at.x, 1.2f, at.z);
                for (int k = 0; k < 3; k++)
                {
                    Vector3 d = HemiDir(seed, k + 20, 0.55f);
                    Emit(VfxParticles.Layer.Smoke, g + d * 2f, d * 18f * s, 11f * s, 1.0f + 0.3f * Hash01(seed, k + 30), CDirt, seed, k + 40, 40f);
                }
                Emit(VfxParticles.Layer.Scorch, new Vector3(at.x, 0.36f, at.z), Vector3.zero, 12f * s, 8f, CWhite, seed, 60);
            }
            else
            {
                Emit(VfxParticles.Layer.Smoke, at, Vector3.up * 8f, 12f * s, 1.3f, CSoot, seed, 70, 30f);
            }
        }

        // ------------------------------------------------------------------ weapons
        /// <summary>Particle-era weapon dispatch. Returns false when the VFX kit is unavailable.</summary>
        bool FireWeaponVfxModern(UnitView shooter, Vector2 targetPos, string targetDef, bool targetBuilding, int tick)
        {
            if (!VfxOn) return false;
            var sp = VfxProfiles.Get(shooter.DefId, shooter.IsBuilding);
            var tp = VfxProfiles.Get(targetDef, targetBuilding);
            if (sp.Weapon == VfxProfiles.Weapon.None) return true;

            Vector3 sFlat = new Vector3(shooter.Position.x, 0f, shooter.Position.y);
            Vector3 tFlat = new Vector3(targetPos.x, 0f, targetPos.y);
            Vector3 dir = tFlat - sFlat;
            float flatLen = dir.magnitude;
            Vector3 dn = flatLen > 0.001f ? dir / flatLen : Vector3.forward;
            int seed = shooter.Id * 73856093 ^ tick * 19349663;

            Vector3 muzzle = sFlat + Vector3.up * sp.MuzzleY + dn * Mathf.Min(sp.MuzzleFwd, flatLen * 0.4f);
            // spread hits over the target's body so volleys don't stack on one pixel
            float spread = Mathf.Min(tp.Radius * 0.45f, 6f);
            Vector3 impact = tFlat + Vector3.up * tp.ImpactY +
                new Vector3(HashSigned(seed, 901) * spread, 0f, HashSigned(seed, 902) * spread);
            bool hard = targetBuilding || tp.Death != VfxProfiles.Death.Infantry;

            switch (sp.Weapon)
            {
                case VfxProfiles.Weapon.Rifle:
                case VfxProfiles.Weapon.Mg:
                {
                    bool mg = sp.Weapon == VfxProfiles.Weapon.Mg;
                    Emit(VfxParticles.Layer.Muzzle, muzzle, Vector3.zero, mg ? 7f : 5f, 0.07f, CWhite, seed, 1);
                    Emit(VfxParticles.Layer.Glow, muzzle, Vector3.zero, mg ? 10f : 7f, 0.09f, CGlowMuzzle, seed, 2);
                    FireInfantryTracers(muzzle, impact, dn, seed);
                    Schedule(0.09f, Pending.RifleImpact, impact, 1f, seed, hard);
                    if (mg) Schedule(0.16f, Pending.RifleImpact, impact + new Vector3(HashSigned(seed, 3) * 3f, 0f, HashSigned(seed, 4) * 3f), 1f, seed + 5, hard);
                    break;
                }
                case VfxProfiles.Weapon.Flak:
                    Emit(VfxParticles.Layer.Muzzle, muzzle, Vector3.zero, 7f, 0.08f, CWhite, seed, 1);
                    FireInfantryTracers(muzzle, impact + Vector3.up * 8f, dn, seed);
                    for (int k = 0; k < 3; k++)
                        Schedule(0.10f + k * 0.07f, Pending.FlakBurst,
                            impact + new Vector3(HashSigned(seed, 10 + k) * 7f, 7f + 5f * Hash01(seed, 20 + k), HashSigned(seed, 30 + k) * 7f), 1f, seed + k);
                    break;
                case VfxProfiles.Weapon.Cannon:
                case VfxProfiles.Weapon.HeavyCannon:
                {
                    bool heavy = sp.Weapon == VfxProfiles.Weapon.HeavyCannon;
                    Vector3 right = Vector3.Cross(Vector3.up, dn);
                    int barrels = heavy ? 2 : 1;
                    for (int b = 0; b < barrels; b++)
                    {
                        Vector3 m = muzzle + (heavy ? right * (b == 0 ? -2.4f : 2.4f) : Vector3.zero);
                        VfxCannonMuzzle(m, dn, seed + b * 13, heavy);
                        SpawnBeam(BeamKind.ShellTracer, m, impact, CannonTracerHdr, 0.6f, 2.0f, 0.13f, 0.36f, 0f, seed + b);
                    }
                    Quaternion ringTilt = Quaternion.LookRotation(dn, Vector3.up) * Quaternion.Euler(68f, 0f, 0f);
                    SpawnRing(muzzle + dn * 2.2f, ringTilt, CannonShockHdr, 2.4f, heavy ? 17f : 13.5f, 230f, 0.22f, additive: true);
                    SpawnFlashLight(muzzle + dn * 1.4f, new Color(1f, 0.72f, 0.38f), 6f, 60f, 0.16f);
                    Schedule(0.12f, heavy ? Pending.HeavyImpact : Pending.CannonImpact, impact, 1f, seed, hard);
                    break;
                }
                case VfxProfiles.Weapon.Rocket:
                case VfxProfiles.Weapon.V3:
                {
                    bool v3 = sp.Weapon == VfxProfiles.Weapon.V3;
                    VfxRocketLaunch(muzzle, impact, dn, seed, v3);
                    if (v3) Schedule(0.55f, Pending.V3Impact, new Vector3(impact.x, 0.9f, impact.z), 1f, seed);
                    else Schedule(0.22f, Pending.RocketImpact, impact, 1f, seed, hard);
                    break;
                }
                case VfxProfiles.Weapon.Tesla:
                    VfxTeslaStrike(muzzle, impact, seed);
                    break;
                case VfxProfiles.Weapon.Prism:
                    VfxPrismStrike(muzzle, impact, seed, shooter.IsBuilding, hard);
                    break;
            }
            return true;
        }

        void VfxCannonMuzzle(Vector3 m, Vector3 dn, int seed, bool heavy)
        {
            float s = heavy ? 1.25f : 1f;
            Emit(VfxParticles.Layer.Muzzle, m + dn * 2.5f, dn * 8f, 15f * s, 0.10f, CWhite, seed, 1);
            Emit(VfxParticles.Layer.Glow, m + dn * 1.5f, Vector3.zero, 24f * s, 0.12f, CGlowMuzzle, seed, 2);
            for (int k = 0; k < 3; k++)
            {
                Vector3 v = dn * (16f + 10f * k) + Vector3.up * (3f + 2f * Hash01(seed, 10 + k)) +
                            new Vector3(HashSigned(seed, 20 + k), 0f, HashSigned(seed, 30 + k)) * 4f;
                Emit(VfxParticles.Layer.Smoke, m + dn * (2f + k * 1.5f), v * s, (7f + 2f * k) * s, 0.9f + 0.25f * k, CSmoke, seed, 40 + k, 50f);
            }
            EmitSparks(m + dn * 2f, 3, 50f, 1.1f, 0.2f, CSparkHot, seed + 77, -0.2f);
        }

        void VfxRocketLaunch(Vector3 muzzle, Vector3 impact, Vector3 dn, int seed, bool v3)
        {
            Emit(VfxParticles.Layer.Glow, muzzle, Vector3.zero, v3 ? 30f : 14f, 0.18f, CGlowFire, seed, 1);
            Emit(VfxParticles.Layer.Smoke, muzzle, Vector3.up * 4f, v3 ? 18f : 9f, 1.2f, CSmoke, seed, 2, 40f);
            int n = v3 ? 16 : 8;
            float arc = v3 ? Mathf.Clamp(Vector3.Distance(muzzle, impact) * 0.35f, 20f, 70f) : 3f;
            Vector3 prev = muzzle;
            for (int k = 1; k <= n; k++)
            {
                float t = k / (float)n;
                Vector3 p = Vector3.Lerp(muzzle, impact, t) + Vector3.up * (4f * arc * t * (1f - t));
                // older segments (near the launcher) get longer life so the trail reads as a stream
                float life = (v3 ? 2.0f : 1.0f) * (1.15f - 0.5f * t);
                Emit(VfxParticles.Layer.Smoke, p, Vector3.up * 2.5f + new Vector3(HashSigned(seed, k), 0f, HashSigned(seed, k + 50)) * 2f,
                    (v3 ? 9f : 5f) + 3f * t, life, CSmoke, seed, 100 + k, 60f);
                if (k % 2 == 0)
                    Emit(VfxParticles.Layer.Spark, p, (p - prev) * 2f, v3 ? 2.4f : 1.4f, 0.25f, CSparkHot, seed, 200 + k);
                prev = p;
            }
            SpawnBeam(BeamKind.ShellTracer, muzzle, impact + Vector3.up * (v3 ? 0f : 0f), CannonTracerHdr,
                v3 ? 1.4f : 0.8f, v3 ? 3.2f : 1.8f, v3 ? 0.5f : 0.2f, 0.3f, 0f, seed);
        }

        void VfxTeslaStrike(Vector3 top, Vector3 impact, int seed)
        {
            // main bolt (outer glow + white core) and two forked branches
            SpawnBeam(BeamKind.LightningArc, top, impact, TeslaOuterHdr, 8.5f, 6.5f, 0.40f, 1f, 6.5f, seed);
            SpawnBeam(BeamKind.LightningArc, top, impact, TeslaCoreHdr, 2.6f, 2.0f, 0.36f, 1f, 6.5f, seed);
            SpawnBeam(BeamKind.LightningArc, top, impact, TeslaOuterHdr, 3.2f, 2.4f, 0.32f, 1f, 8.5f, seed + 57);
            for (int b = 0; b < 2; b++)
            {
                float t = 0.35f + 0.3f * b + 0.1f * Hash01(seed, 10 + b);
                Vector3 from = Vector3.Lerp(top, impact, t);
                Vector3 to = from + new Vector3(HashSigned(seed, 20 + b) * 14f, -4f - 8f * Hash01(seed, 30 + b), HashSigned(seed, 40 + b) * 14f);
                SpawnBeam(BeamKind.LightningArc, from, to, TeslaOuterHdr, 3.4f, 1.0f, 0.24f, 1f, 3.6f, seed + 100 + b);
            }
            Emit(VfxParticles.Layer.Glow, top, Vector3.zero, 30f, 0.36f, CGlowTesla, seed, 1);
            Emit(VfxParticles.Layer.Star, top, Vector3.zero, 18f, 0.22f, CSparkBlue, seed, 2);
            Emit(VfxParticles.Layer.Glow, impact, Vector3.zero, 34f, 0.36f, CGlowTesla, seed, 3);
            Emit(VfxParticles.Layer.Star, impact, Vector3.zero, 16f, 0.25f, CSparkBlue, seed, 4);
            EmitSparks(impact, 10, 70f, 1.5f, 0.45f, CSparkBlue, seed + 9, 0.2f);
            Emit(VfxParticles.Layer.Scorch, new Vector3(impact.x, 0.36f, impact.z), Vector3.zero, 9f, 6f, CWhite, seed, 5);
            SpawnFlashLight(impact, new Color(0.45f, 0.65f, 1f), 7f, 70f, 0.26f);
        }

        void VfxPrismStrike(Vector3 muzzle, Vector3 impact, int seed, bool tower, bool hard)
        {
            float outerW = tower ? 3.2f : 2.2f;
            float coreW = tower ? 1.1f : 0.72f;
            SpawnBeam(BeamKind.PrismBeam, muzzle, impact, PrismOuterHdr, outerW, outerW * 0.75f, 0.26f, 1f, 0f, seed);
            SpawnBeam(BeamKind.PrismBeam, muzzle, impact, PrismCoreHdr, coreW, coreW * 0.7f, 0.21f, 1f, 0f, seed + 1);
            Emit(VfxParticles.Layer.Star, muzzle, Vector3.zero, tower ? 20f : 12f, 0.22f, CGlowPrism, seed, 1);
            Emit(VfxParticles.Layer.Glow, muzzle, Vector3.zero, tower ? 22f : 12f, 0.22f, CGlowPrism, seed, 2);
            Emit(VfxParticles.Layer.Glow, impact, Vector3.zero, 24f, 0.24f, CGlowPrism, seed, 3);
            EmitSparks(impact, 8, 60f, 1.4f, 0.4f, CGlowPrism, seed + 7, 0.25f);
            if (!hard) Emit(VfxParticles.Layer.Scorch, new Vector3(impact.x, 0.36f, impact.z), Vector3.zero, 10f, 7f, CWhite, seed, 4);
            else Emit(VfxParticles.Layer.Smoke, impact, Vector3.up * 6f, 9f, 0.9f, CSmoke, seed, 5, 30f);
            SpawnFlashLight(muzzle, new Color(0.62f, 0.86f, 1f), 5f, 54f, 0.20f);
        }

        // ------------------------------------------------------------------ damage, death, ambient
        void VfxHit(UnitView u, int tick)
        {
            var p = VfxProfiles.Get(u.DefId, u.IsBuilding);
            int seed = u.Id * 7919 ^ tick * 104729;
            Vector3 at = new Vector3(u.Position.x, p.ImpactY, u.Position.y);
            if (p.Death == VfxProfiles.Death.Infantry) return; // bullet impacts already read; avoid clutter on squads
            EmitSparks(at, 3, 36f, 1.2f, 0.25f, CSparkHot, seed, 0.2f);
        }

        void VfxDamageState(UnitView u, int tick, float ratio)
        {
            var p = VfxProfiles.Get(u.DefId, u.IsBuilding);
            if (p.Death == VfxProfiles.Death.Infantry) return;
            bool critical = ratio <= 0.25f;
            int phase = HashMod(u.Id, 6);
            int seed = u.Id * 1307 ^ tick * 4999;
            Vector2 pos = u.Position;

            if (u.IsBuilding)
            {
                // 1-3 burning anchors spread over the footprint (stable per building id)
                int anchors = critical ? Mathf.Clamp(Mathf.RoundToInt(p.Radius / 7f), 2, 3) : 1;
                for (int a = 0; a < anchors; a++)
                {
                    Vector3 an = new Vector3(pos.x + HashSigned(u.Id, 50 + a) * p.Radius * 0.55f,
                        p.SmokeY * (0.35f + 0.35f * Hash01(u.Id, 60 + a)),
                        pos.y + HashSigned(u.Id, 70 + a) * p.Radius * 0.4f);
                    if (critical || (tick + phase + a) % 2 == 0)
                    {
                        float fs = (critical ? 24f : 16f) * (0.85f + 0.3f * Hash01(seed, 10 + a));
                        Emit(VfxParticles.Layer.Fire, an + Vector3.up * 3f, Vector3.up * (5f + 3f * Hash01(seed, a)), fs, 0.95f, CWhite, seed, 20 + a);
                        if (critical)
                            Emit(VfxParticles.Layer.Fire, an + new Vector3(HashSigned(seed, 90 + a) * 4f, 2f, HashSigned(seed, 95 + a) * 3f),
                                Vector3.up * 7f, fs * 0.7f, 0.8f, CWhite, seed, 25 + a);
                    }
                    if ((tick + phase + a) % (critical ? 2 : 4) == 0)
                        Emit(VfxParticles.Layer.Smoke, an + Vector3.up * 8f,
                            new Vector3(3.5f + HashSigned(seed, 30 + a) * 2f, 13f + 4f * Hash01(seed, 40 + a), 2.5f),
                            critical ? 22f : 16f, 3.2f, critical ? CBurnSmoke : CSmoke, seed, 80 + a, 20f);
                }
                if (critical && (tick + phase) % 7 == 0)
                    EmitSparks(new Vector3(pos.x, p.SmokeY * 0.7f, pos.y), 3, 30f, 1.1f, 0.6f, CSparkHot, seed + 3, 0.6f);
                return;
            }

            Vector3 top = new Vector3(pos.x + HashSigned(seed, 1) * 2f, p.SmokeY, pos.y + HashSigned(seed, 2) * 2f);
            if (critical)
            {
                if ((tick + phase) % 2 == 0)
                    Emit(VfxParticles.Layer.Fire, top, Vector3.up * 5f, 14f, 0.8f, CWhite, seed, 3);
                if ((tick + phase) % 3 == 0)
                    Emit(VfxParticles.Layer.Smoke, top + Vector3.up * 3f, new Vector3(3f, 12f, 2f), 12f, 2.4f, CSoot, seed, 4, 25f);
            }
            else if ((tick + phase) % 5 == 0)
            {
                Emit(VfxParticles.Layer.Smoke, top, new Vector3(2.5f, 10f, 2f), 9f, 2.0f, CSmoke, seed, 5, 25f);
            }
        }

        void VfxDeath(PrevUnitInfo info, int unitId, int tick)
        {
            var p = VfxProfiles.Get(info.DefId, info.IsBuilding);
            int seed = unitId * 2654435 ^ tick * 159733;
            Vector3 ground = new Vector3(info.Position.x, 0.9f, info.Position.y);
            switch (p.Death)
            {
                case VfxProfiles.Death.Infantry:
                    VfxSmallDeath(ground, seed);
                    break;
                case VfxProfiles.Death.Light:
                    VfxExplosion(ground, 0.8f, seed, debris: true, scorch: true, light: true);
                    break;
                case VfxProfiles.Death.Medium:
                    VfxExplosion(ground, 1.0f, seed, debris: true, scorch: true, light: true);
                    break;
                case VfxProfiles.Death.Heavy:
                    VfxExplosion(ground, 1.25f, seed, debris: true, scorch: true, light: true);
                    Schedule(0.28f, Pending.SecondaryBlast, ground + new Vector3(HashSigned(seed, 1) * 6f, 0f, HashSigned(seed, 2) * 6f), 0.8f, seed + 1);
                    break;
                default:
                    VfxBuildingDestruction(ground, p, seed);
                    break;
            }
        }

        void VfxBuildingDestruction(Vector3 ground, VfxProfiles.Profile p, int seed)
        {
            // Chain of blasts across the footprint, then a big finale, then a lingering smoke column.
            float size = Mathf.Clamp(p.Radius / 11f, 0.6f, 2.2f);
            int blasts = 2 + Mathf.Clamp(Mathf.RoundToInt(p.Radius / 6f), 1, 4);
            for (int k = 0; k < blasts; k++)
            {
                Vector3 o = new Vector3(HashSigned(seed, 10 + k) * p.Radius * 0.7f, 0f, HashSigned(seed, 20 + k) * p.Radius * 0.55f);
                Schedule(0.05f + k * 0.17f + 0.06f * Hash01(seed, 30 + k), Pending.BuildingBlast, ground + o,
                    0.6f + 0.25f * Hash01(seed, 40 + k), seed + 101 * k);
            }
            float finaleAt = 0.12f + blasts * 0.17f;
            Schedule(finaleAt, Pending.BuildingFinale, ground, 1.15f * size, seed + 7);
            for (int k = 0; k < 7; k++)
                Schedule(finaleAt + 0.25f + k * 0.4f, Pending.SmokeColumn,
                    ground + Vector3.up * (6f + 3f * size), size, seed + 900 + k);
            Emit(VfxParticles.Layer.Scorch, ground + new Vector3(HashSigned(seed, 3) * 4f, 0.3f, HashSigned(seed, 4) * 4f),
                Vector3.zero, p.Radius * 2.6f, 18f, CWhite, seed, 5);
            SpawnFlashLight(ground + Vector3.up * 8f, new Color(1f, 0.55f, 0.24f), 7f, 80f * size, 0.6f);
        }

        void VfxConstructionDust(UnitView u)
        {
            var p = VfxProfiles.Get(u.DefId, true);
            int seed = u.Id * 6151 ^ 0x5bd1e995;
            int n = Mathf.Clamp(Mathf.RoundToInt(p.Radius * 0.6f), 6, 12);
            for (int k = 0; k < n; k++)
            {
                float a = (k + 0.3f * Hash01(seed, k)) / n * Mathf.PI * 2f;
                Vector3 d = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                Vector3 at = new Vector3(u.Position.x, 2.2f, u.Position.y) + d * p.Radius * 0.85f;
                Emit(VfxParticles.Layer.Smoke, at, d * (14f + 6f * Hash01(seed, 40 + k)) + Vector3.up * 3f,
                    p.Radius * 0.9f + 6f, 1.6f + 0.4f * Hash01(seed, 80 + k), CDust, seed, 100 + k, 35f);
            }
            for (int k = 0; k < 3; k++)
                Emit(VfxParticles.Layer.Smoke, new Vector3(u.Position.x, 4f + k * 3f, u.Position.y), Vector3.up * 8f,
                    p.Radius * 0.8f, 1.8f, CDust, seed, 200 + k, 20f);
            Emit(VfxParticles.Layer.Shock, new Vector3(u.Position.x, 0.8f, u.Position.y), Vector3.zero, p.Radius * 3.4f, 0.5f, CDust, seed, 300);
        }

        void VfxHarvesterSparkle(UnitView u, int tick)
        {
            int seed = u.Id * 2909 ^ tick * 7333;
            Vector3 at = new Vector3(u.Position.x + HashSigned(seed, 1) * 11f, 2.5f + 4f * Hash01(seed, 2), u.Position.y + HashSigned(seed, 3) * 8f);
            Emit(VfxParticles.Layer.Star, at, Vector3.up * 2f, 5f + 4f * Hash01(seed, 4), 0.55f, COre, seed, 5);
            if (tick % 3 == 0)
                Emit(VfxParticles.Layer.Smoke, new Vector3(u.Position.x + HashSigned(seed, 6) * 8f, 1.5f, u.Position.y + HashSigned(seed, 7) * 6f),
                    Vector3.up * 3f, 8f, 1.0f, CDust, seed, 8, 30f);
        }

        void VfxTeslaIdle(UnitView u, int tick)
        {
            var p = VfxProfiles.Get(u.DefId, true);
            int seed = u.Id * 4093 ^ tick * 977;
            bool reactor = p.Weapon != VfxProfiles.Weapon.Tesla;
            Vector3 top = new Vector3(u.Position.x, p.SmokeY, u.Position.y);
            Vector3 to = top + new Vector3(HashSigned(seed, 1) * p.Radius * 0.5f, -p.SmokeY * (0.25f + 0.2f * Hash01(seed, 2)),
                HashSigned(seed, 3) * p.Radius * 0.4f);
            SpawnBeam(BeamKind.LightningArc, top, to, TeslaOuterHdr, reactor ? 1.6f : 1.2f, 0.5f, 0.16f, 1f, reactor ? 2.4f : 1.6f, seed);
            Emit(VfxParticles.Layer.Glow, top, Vector3.zero, reactor ? 16f : 10f, 0.2f, CGlowTesla, seed, 4);
        }

        void SpawnOrderMarker(Vector2 target, bool attack)
        {
            int seed = Mathf.RoundToInt(target.x * 31f) ^ Mathf.RoundToInt(target.y * 17f) ^ (int)(_vfxClock * 60f);
            Vector3 at = new Vector3(target.x, 1.1f, target.y);
            Color32 c = attack ? CMarkerAttack : CMarkerMove;
            _vfx.Emit(VfxParticles.Layer.Marker, at, Vector3.zero, 36f, 0.7f, c, 45f, 0f, USeed(seed, 1));
            Emit(VfxParticles.Layer.Shock, at, Vector3.zero, 30f, 0.4f, c, seed, 2);
            Emit(VfxParticles.Layer.Glow, at + Vector3.up * 1.5f, Vector3.zero, 12f, 0.25f, c, seed, 3);
        }

        // Ambient per-unit emitters called from Diff (cheap: cadence-gated, hash-phased)
        void VfxAmbient(UnitView u, int tick)
        {
            if (u.State == Units.UnitState.Mining)
                VfxHarvesterSparkle(u, tick);
            if (u.IsBuilding && VfxProfiles.TryGet(u.DefId, out var p))
            {
                bool coil = p.Weapon == VfxProfiles.Weapon.Tesla;
                bool reactor = u.DefId == "ra2_tesla_reactor";
                if ((coil || reactor) && u.TargetUnitId < 0)
                {
                    int period = reactor ? 7 : 13;
                    if ((tick + HashMod(u.Id, period)) % period == 0) VfxTeslaIdle(u, tick);
                }
            }
        }
        /// <summary>Capture / preview only (VFX proof sequences); plays one effect directly. Never called in matches.</summary>
        public void PreviewEffect(string kind, Vector2 at, Vector2 to, int seed)
        {
            if (!VfxOn) return;
            Vector3 g = new Vector3(at.x, 0.9f, at.y);
            switch (kind)
            {
                case "explosion":
                    VfxExplosion(g, 1.3f, seed, debris: true, scorch: true, light: true);
                    break;
                case "building":
                    VfxBuildingDestruction(g, VfxProfiles.Get("ra2_allied_war_factory", true), seed);
                    break;
                case "tesla":
                {
                    var p = VfxProfiles.Get("ra2_tesla_coil", true);
                    VfxTeslaStrike(new Vector3(at.x, p.MuzzleY, at.y), new Vector3(to.x, 6f, to.y), seed);
                    break;
                }
                case "dust":
                    VfxConstructionDust(new UnitView { Id = seed, DefId = "ra2_allied_war_factory", Position = at, IsBuilding = true });
                    break;
                case "marker":
                    SpawnOrderMarker(at, false);
                    SpawnOrderMarker(to, true);
                    break;
                case "cannon":
                {
                    var shooter = new UnitView { Id = seed, DefId = "ra2_rhino", Position = at, TargetUnitId = -1 };
                    FireWeaponVfxModern(shooter, to, "ra2_grizzly", false, seed);
                    break;
                }
            }
        }

        // ------------------------------------------------------------------ weapon cadence / beams
        static readonly int PropIntensity = Shader.PropertyToID("_Intensity");

        static float VfxMaxRange(string defId)
        {
            if (!VfxProfiles.TryGet(defId, out var p)) return MaxWeaponVisualRange(defId);
            return p.Weapon switch
            {
                VfxProfiles.Weapon.V3 => 110f,
                VfxProfiles.Weapon.Prism => 60f,
                VfxProfiles.Weapon.Tesla => 56f,
                VfxProfiles.Weapon.Rocket => 48f,
                VfxProfiles.Weapon.Cannon or VfxProfiles.Weapon.HeavyCannon => 42f,
                _ => 36f
            };
        }

        static float VfxEngagedRange(string defId) =>
            VfxProfiles.TryGet(defId, out _) ? VfxMaxRange(defId) * 0.7f : EngagedVisualRange(defId);

        static int VfxMinCooldown(string defId)
        {
            if (!VfxProfiles.TryGet(defId, out var p)) return MinVisualCooldownTicks(defId);
            return p.Weapon switch
            {
                VfxProfiles.Weapon.V3 => 40,
                VfxProfiles.Weapon.Cannon or VfxProfiles.Weapon.HeavyCannon => 12,
                VfxProfiles.Weapon.Tesla or VfxProfiles.Weapon.Prism => 12,
                VfxProfiles.Weapon.Rocket => 10,
                VfxProfiles.Weapon.Flak => 6,
                VfxProfiles.Weapon.Mg => 3,
                _ => 4
            };
        }

        static int VfxCadence(string defId)
        {
            if (!VfxProfiles.TryGet(defId, out var p)) return WeaponCadenceTicks(defId);
            return p.Weapon switch
            {
                VfxProfiles.Weapon.V3 => 60,
                VfxProfiles.Weapon.Cannon or VfxProfiles.Weapon.HeavyCannon => 20,
                VfxProfiles.Weapon.Tesla or VfxProfiles.Weapon.Prism => 18,
                VfxProfiles.Weapon.Rocket => 15,
                VfxProfiles.Weapon.Flak => 10,
                VfxProfiles.Weapon.Mg => 4,
                _ => 6
            };
        }

        void ConfigureBeamLook(BeamFx fx)
        {
            if (!VfxOn)
            {
                fx.Line.sharedMaterial = _matBeamAdditive;
                return;
            }
            bool arc = fx.Kind == BeamKind.LightningArc;
            fx.Line.sharedMaterial = arc ? _vfx.ArcMaterial : _vfx.BeamMaterial;
            fx.Line.textureMode = arc ? LineTextureMode.Tile : LineTextureMode.Stretch;
        }

        /// <summary>HDR beam colour for the VFX shader: normalised vertex colour + per-renderer intensity.
        /// Tracers fade to transparent at the tail.</summary>
        void ApplyBeamColor(BeamFx fx, Color c)
        {
            if (!VfxOn)
            {
                ApplyRendererColor(fx.Line, c);
                return;
            }
            float m = Mathf.Max(1f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
            var lc = new Color(c.r / m, c.g / m, c.b / m, Mathf.Clamp01(c.a));
            bool streak = fx.Kind == BeamKind.ShellTracer || fx.Kind == BeamKind.RifleTracer;
            fx.Line.startColor = streak ? new Color(lc.r, lc.g, lc.b, 0f) : lc;
            fx.Line.endColor = lc;
            _mpb.Clear();
            _mpb.SetFloat(PropIntensity, m);
            fx.Line.SetPropertyBlock(_mpb);
        }
    }
}
