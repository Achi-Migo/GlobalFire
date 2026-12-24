using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Presentation
{
    /// <summary>Presentation-only VFX profile per defId (weapon look, muzzle/impact heights, death size).
    /// Loaded from Resources/VFX/vfx_profiles.json; unknown ids fall back to generic infantry/vehicle/building values.</summary>
    public static class VfxProfiles
    {
        public enum Weapon : byte { None, Rifle, Mg, Flak, Cannon, HeavyCannon, Rocket, V3, Tesla, Prism }
        public enum Death : byte { Infantry, Light, Medium, Heavy, Building }

        public struct Profile
        {
            public Weapon Weapon;
            public Death Death;
            public float MuzzleY, MuzzleFwd, ImpactY, SmokeY, Radius;
        }

        [System.Serializable]
        sealed class Row
        {
            public string id = "";
            public string weapon = "rifle";
            public string death = "infantry";
            public float muzzleY = 6f, muzzleFwd = 4f, impactY = 5f, smokeY = 8f, radius = 3f;
        }

        [System.Serializable]
        sealed class Table
        {
            public int version = 1;
            public Row[] profiles = System.Array.Empty<Row>();
        }

        static Dictionary<string, Profile> _byId;

        public static int Count { get { Ensure(); return _byId.Count; } }

        public static bool TryGet(string defId, out Profile p)
        {
            Ensure();
            if (defId != null && _byId.TryGetValue(defId, out p)) return true;
            p = default;
            return false;
        }

        public static Profile Get(string defId, bool isBuilding)
        {
            if (TryGet(defId, out var p)) return p;
            return isBuilding
                ? new Profile { Weapon = Weapon.None, Death = Death.Building, MuzzleY = 10f, MuzzleFwd = 0f, ImpactY = 8f, SmokeY = 14f, Radius = 11f }
                : new Profile { Weapon = Weapon.Rifle, Death = Death.Light, MuzzleY = 7f, MuzzleFwd = 5f, ImpactY = 6f, SmokeY = 9f, Radius = 6f };
        }

        static void Ensure()
        {
            if (_byId != null) return;
            _byId = new Dictionary<string, Profile>(64);
            var ta = Resources.Load<TextAsset>(VfxParticles.ResourceDir + "vfx_profiles");
            if (ta == null) return;
            Table t;
            try { t = JsonUtility.FromJson<Table>(ta.text); }
            catch (System.Exception) { return; }
            if (t?.profiles == null) return;
            foreach (var r in t.profiles)
            {
                if (string.IsNullOrEmpty(r.id)) continue;
                _byId[r.id] = new Profile
                {
                    Weapon = ParseWeapon(r.weapon),
                    Death = ParseDeath(r.death),
                    MuzzleY = r.muzzleY,
                    MuzzleFwd = r.muzzleFwd,
                    ImpactY = r.impactY,
                    SmokeY = r.smokeY,
                    Radius = Mathf.Max(1f, r.radius)
                };
            }
        }

        static Weapon ParseWeapon(string s) => s switch
        {
            "none" => Weapon.None,
            "mg" => Weapon.Mg,
            "flak" => Weapon.Flak,
            "cannon" => Weapon.Cannon,
            "heavy_cannon" => Weapon.HeavyCannon,
            "rocket" => Weapon.Rocket,
            "v3" => Weapon.V3,
            "tesla" => Weapon.Tesla,
            "prism" => Weapon.Prism,
            _ => Weapon.Rifle
        };

        static Death ParseDeath(string s) => s switch
        {
            "light" => Death.Light,
            "medium" => Death.Medium,
            "heavy" => Death.Heavy,
            "building" => Death.Building,
            _ => Death.Infantry
        };
    }
}
