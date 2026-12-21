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
        public string nameKey;
        public string descKey;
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

        public string DisplayName => !string.IsNullOrEmpty(nameKey) ? Loc.GetOr(nameKey, name) : name;
        public string DisplayDesc => !string.IsNullOrEmpty(descKey) ? Loc.GetOr(descKey, string.Empty) : string.Empty;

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
        public string nameKey;
        public string descKey;
        public string archetype;
        public float hpBonus;
        public float speedBonus;
        public string signatureUnit;
        public string passive;
        public string activeSkill;

        public string DisplayName => !string.IsNullOrEmpty(nameKey) ? Loc.GetOr(nameKey, name) : name;
        public string DisplayPassive => !string.IsNullOrEmpty(descKey) ? Loc.GetOr(descKey, passive) : passive;
    }

    [Serializable]
    public class CardDef
    {
        public string id;
        public string name;
        public string nameKey;
        public string descKey;
        public string type;
        public int cost;
        public float castRange;
        public float radius;
        public string effect;
        /// <summary>pure_stat | server_roll | nojudge</summary>
        public string judge_mode;
        public bool server_roll;
        public float judgeParam;

        public string DisplayName => !string.IsNullOrEmpty(nameKey) ? Loc.GetOr(nameKey, name) : name;
        public string DisplayEffect => !string.IsNullOrEmpty(descKey) ? Loc.GetOr(descKey, effect) : effect;
    }

    /// <summary>
    /// 全局战斗/操作数值（gameplay.json）。数据驱动红线：到达阈值、攻击移动
    /// 索敌半径、编队键位数等一律来自数据表，禁止在代码里写死。
    /// </summary>
    [Serializable]
    public class GameplaySettings
    {
        /// <summary>攻击移动指令的到达判定阈值（米）。距目标点小于该值即清除状态。</summary>
        public float attackMoveArriveDist = 2f;
        /// <summary>攻击移动沿路索敌相对武器射程的放大系数（红警式"边走边打"的提前量）。</summary>
        public float attackMoveAcquireFactor = 1.5f;
        /// <summary>编队组数量（键位 1-9/0，共 10 组）。</summary>
        public int controlGroupCount = 10;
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
