using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Core
{
    public enum ArmorType { Light, Medium, Heavy, Building }
    public enum WeaponType { Rifle, AP, HE }

    [Serializable]
    public class UnitDef
    {
        public string id;
        public string name;
        public string faction;
        public float hp;
        public string armor;
        public float speed;
        public float view;
        public float damage;
        public float attackInterval;
        public float range;
        public float projectileSpeed;
        public int cost;
        public float buildTime;
        public float splash;

        public ArmorType ArmorType => ParseArmor(armor);
        public WeaponType Weapon => id switch
        {
            "tank" => WeaponType.AP,
            "sniper" => WeaponType.AP,
            "bunker" => WeaponType.HE,
            _ => WeaponType.Rifle
        };

        public static ArmorType ParseArmor(string s) => s switch
        {
            "light" => ArmorType.Light,
            "medium" => ArmorType.Medium,
            "heavy" => ArmorType.Heavy,
            "building" => ArmorType.Building,
            _ => ArmorType.Light
        };
    }

    [Serializable]
    public class FactionDef
    {
        public string id;
        public string name;
        public string archetype;
        public float hpBonus;
        public float speedBonus;
        public string signatureUnit;
        public string passive;
        public string activeSkill;
    }

    [Serializable]
    public class CardDef
    {
        public string id;
        public string name;
        public string type;
        public int cost;
        public float castRange;
        public float radius;
        public string effect;
        /// <summary>pure_stat | server_roll | nojudge</summary>
        public string judge_mode;
        public bool server_roll;
        public float judgeParam;
    }

    [Serializable]
    public class CounterTable
    {
        public Dictionary<WeaponType, Dictionary<ArmorType, float>> matrix;
        public Dictionary<ArmorType, float> fallback;

        public float Multiplier(WeaponType w, ArmorType a)
        {
            if (matrix != null && matrix.TryGetValue(w, out var row) &&
                row.TryGetValue(a, out var m))
                return m;
            if (fallback != null && fallback.TryGetValue(a, out var f))
                return f;
            return 1f;
        }
    }
}
