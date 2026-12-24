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
        public string category;
        public string weapon;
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
        /// <summary>限定对局模式（如 classic_ra2）；为空表示不限。GF-P1-05。</summary>
        public string gameMode;
        /// <summary>前置建筑：每项须拥有一座存活建筑；单项内用 "|" 分隔可替代项。GF-P1-05。</summary>
        public string[] requires;
        /// <summary>红警2 护甲类型（counters.json classic_ra2 的列）。GF-P1-07/08。</summary>
        public string ra2Armor;
        /// <summary>红警2 弹头（counters.json classic_ra2 的行）。</summary>
        public string warhead;
        /// <summary>生产建筑 id（"|" 分隔可替代项）。</summary>
        public string producer;
        /// <summary>经典特殊能力：capture（工程师占领/修理建筑）、c4（谭雅爆破建筑）。</summary>
        public string ability;
        /// <summary>可被履带载具碾压（步兵）。GF-P1-14。</summary>
        public bool crushable;
        /// <summary>移动时碾压敌方 crushable 步兵（履带载具）。GF-P1-14。</summary>
        public bool crusher;
        /// <summary>可进驻可驻军建筑（步兵）。GF-P1-14。</summary>
        public bool canGarrison;
        /// <summary>可驻军容量（民用建筑）；0 表示不可驻军。GF-P1-14。</summary>
        public int garrisonCapacity;

        public string DisplayName => !string.IsNullOrEmpty(nameKey) ? Loc.GetOr(nameKey, name) : name;
        public string DisplayDesc => !string.IsNullOrEmpty(descKey) ? Loc.GetOr(descKey, string.Empty) : string.Empty;

        public ArmorType ArmorType => ParseArmor(armor);
        public WeaponType Weapon => ParseWeapon(weapon);
        public bool IsInfantry => !string.IsNullOrEmpty(category)
            ? string.Equals(category, "infantry", StringComparison.OrdinalIgnoreCase)
            : (ArmorType == ArmorType.Light && speed > 0f);

        public static WeaponType ParseWeapon(string s) => (s ?? string.Empty).ToLowerInvariant() switch
        {
            "ap" => WeaponType.AP,
            "he" => WeaponType.HE,
            "rifle" => WeaponType.Rifle,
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
    public class SkillDef
    {
        public string effectType;
        public float cooldown = 20f;
        public float castRange;
        public float radius = 8f;
        public float duration;
        public float power;
        public float secondaryPower;
        public float backfireChance;
        public string spawnDefId;
        public int spawnCount;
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

        // 全数据化阵营被动数值（缺省平滑回退至中性值）
        public float infantryCostMultiplier = 1f;
        public float misfireChance;
        public float misfireStunDuration;
        public float buildingDamageMultiplier = 1f;
        public float reloadMultiplier = 1f;
        public float gatherMultiplier = 1f;
        public int unitCapBonus;
        public float lowHpThreshold;
        public float lowHpDamageMultiplier = 1f;
        public float hitGraceDuration;
        public SkillDef skill;
        /// <summary>非空时为该模式专属阵营（如 classic_ra2 的 allies/soviets），不进入原创 8 国表。</summary>
        public string gameMode;

        public string DisplayName => !string.IsNullOrEmpty(nameKey) ? Loc.GetOr(nameKey, name) : name;
        public string DisplayPassive => !string.IsNullOrEmpty(descKey) ? Loc.GetOr(descKey, passive) : passive;

        public float EffectiveInfantryCostMultiplier => infantryCostMultiplier > 0f ? infantryCostMultiplier : 1f;
        public float EffectiveBuildingDamageMultiplier => buildingDamageMultiplier > 0f ? buildingDamageMultiplier : 1f;
        public float EffectiveReloadMultiplier => reloadMultiplier > 0f ? reloadMultiplier : 1f;
        public float EffectiveGatherMultiplier => gatherMultiplier > 0f ? gatherMultiplier : 1f;
        public float EffectiveLowHpDamageMultiplier => lowHpDamageMultiplier > 0f ? lowHpDamageMultiplier : 1f;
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

        // 通用效果与情报分层参数
        public string effectType;
        public string targetFilter;
        public float effectDuration;
        public float effectValue;
        public int intelTier = -1;
        public float intelRadius;
        public float intelFakeOffset = 12f;
        public bool intelRevealType = true;

        public string DisplayName => !string.IsNullOrEmpty(nameKey) ? Loc.GetOr(nameKey, name) : name;
        public string DisplayEffect => !string.IsNullOrEmpty(descKey) ? Loc.GetOr(descKey, effect) : effect;
    }

    /// <summary>
    /// 全局战斗/操作数值（gameplay.json）。数据驱动红线：到达阈值、攻击移动
    /// 索敌半径、编队键位数、索敌权重与溅射比例等一律来自数据表，禁止在代码里写死。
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
        /// <summary>默认基础人口上限。</summary>
        public int defaultUnitCap = 60;
        /// <summary>索敌威胁评分：正在攻击自身的敌人权重。</summary>
        public float targetAttackingSelfWeight = 100f;
        /// <summary>索敌威胁评分：克制倍率乘数。</summary>
        public float targetCounterWeight = 30f;
        /// <summary>索敌威胁评分：建筑目标减分。</summary>
        public float targetBuildingPenalty = 20f;
        /// <summary>临时护甲增益期间实受伤害倍率（如红茶时间 0.65）。</summary>
        public float armorBoostDamageMultiplier = 0.65f;
        /// <summary>溅射伤害占主伤害比例。</summary>
        public float splashDamageRatio = 0.35f;
        /// <summary>静止单位自由索敌范围相对视野/射程的放大倍数。</summary>
        public float autoAcquireRangeMultiplier = 4f;
        /// <summary>假情报伪造单位类型替换概率。</summary>
        public float intelFakeTypeSwapChance = 0.5f;
        /// <summary>低阶情报屏蔽单位类型时上报的占位 DefId。</summary>
        public string intelMaskedDefId = "unknown";
        /// <summary>假情报随机替换使用的伪造 DefId。</summary>
        public string intelFakeDefId = "rifle";
        /// <summary>建筑维修每秒回复生命。</summary>
        public float repairHpPerSecond = 80f;
        /// <summary>建筑维修每回复 1 点生命消耗的资金。</summary>
        public float repairCostPerHp = 0.35f;
        /// <summary>出售建筑时按造价返还的比例。</summary>
        public float sellRefundRatio = 0.5f;

        // ---- 红警2 经典矿区（classic_ra2）----
        /// <summary>采矿车单位 defId。</summary>
        public string harvesterDefId = "miner";
        /// <summary>矿石精炼厂 defId 列表。</summary>
        public string[] refineryDefIds = { "ra2_allied_refinery", "ra2_soviet_refinery" };
        /// <summary>采矿车满载资金量。</summary>
        public int harvesterCapacity = 1000;
        /// <summary>每秒采集矿石单位。</summary>
        public float harvestPerSecond = 200f;
        /// <summary>精炼厂每秒卸货入账资金。</summary>
        public float unloadPerSecond = 500f;
        /// <summary>宝石矿相对矿石的价值倍率。</summary>
        public float gemValueMultiplier = 2f;
        /// <summary>单个矿石/宝石地块容量（矿石单位）。</summary>
        public int oreCellCapacity = 1500;
        public int gemCellCapacity = 1000;
        /// <summary>每秒再生矿量（0=不再生）。</summary>
        public float oreRegenPerSecond = 3f;
        public float gemRegenPerSecond;
        /// <summary>到达矿点判定距离（米）。</summary>
        public float harvestArriveDist = 1.5f;
        /// <summary>精炼厂停靠卸货距离（米）。</summary>
        public float refineryDockDist = 14f;
        /// <summary>每座精炼厂建成赠送的采矿车数量。</summary>
        public int freeHarvesterPerRefinery = 1;
        /// <summary>采矿车全灭且仍有精炼厂时补车延迟（秒）。</summary>
        public float harvesterReplaceDelay = 30f;
        /// <summary>工程师与目标建筑占地矩形的间隙 ≤ 该值即占领/修理（米）。GF-P1-08。</summary>
        public float engineerCaptureRange = 6f;
        /// <summary>谭雅与目标建筑占地矩形的间隙 ≤ 该值即安放 C4 爆破（米）。</summary>
        public float c4Range = 6f;
        /// <summary>黑幕/迷雾格边长（米）。GF-P1-09。</summary>
        public float shroudCellSize = 16f;

        // ---- GF-P1-14 老兵晋升 / 碾压 / 驻军 ----
        /// <summary>累计击杀造价 ≥ 自身造价 × 该倍数 → 老兵。</summary>
        public float veteranXpRatio = 1f;
        /// <summary>累计击杀造价 ≥ 自身造价 × 该倍数 → 精英。</summary>
        public float eliteXpRatio = 2f;
        public float veteranDamageMultiplier = 1.1f;
        public float eliteDamageMultiplier = 1.25f;
        /// <summary>受到伤害倍率（&lt;1 为护甲提升）。</summary>
        public float veteranArmorMultiplier = 0.75f;
        public float eliteArmorMultiplier = 0.6f;
        /// <summary>攻击间隔倍率（&lt;1 为射速提升）。</summary>
        public float veteranReloadMultiplier = 0.9f;
        public float eliteReloadMultiplier = 0.75f;
        /// <summary>精英每秒自愈生命值。</summary>
        public float eliteSelfHealPerSecond = 4f;
        /// <summary>履带载具碾压半径（米）。</summary>
        public float crushRadius = 2f;
        /// <summary>步兵与可驻军建筑占地矩形间隙 ≤ 该值即进驻（米）。</summary>
        public float garrisonEnterRange = 6f;
        /// <summary>驻军步兵射程加成（米）。</summary>
        public float garrisonRangeBonus = 4f;
        /// <summary>撤出驻军时的排布间距（米）。</summary>
        public float garrisonEjectSpacing = 2.5f;
    }

    /// <summary>对局模式 id 常量（gamemodes.json）。</summary>
    public static class GameModeIds
    {
        /// <summary>Phase 1 默认：纯红警2经典循环（禁用卡牌/情报/信标计分/8 国技能）。</summary>
        public const string ClassicRa2 = "classic_ra2";
        /// <summary>原创《全球烽火》玩法（8 国/卡牌/信标/据点），保留给 Phase 2 扩展模式。</summary>
        public const string GlobalFireOriginal = "globalfire_original";
    }

    /// <summary>对局模式定义（gamemodes.json）：以开关隔离原创玩法，不删除任何数据与代码路径。</summary>
    [Serializable]
    public class GameModeDef
    {
        public string id;
        public string name;
        public bool cardsEnabled;
        public bool intelEnabled;
        public bool beaconScoringEnabled;
        public bool factionAbilitiesEnabled;
        /// <summary>红警2 经典电力（power.json）：发电/耗电、低电减速、雷达/防御断电。</summary>
        public bool classicPowerEnabled;
        /// <summary>红警2 经典矿区/采矿车经济。</summary>
        public bool oreEconomyEnabled;
        /// <summary>据点/主基地（油井、扩张点）收入；classic_ra2 关闭，由采矿收入替代。</summary>
        public bool pointIncomeEnabled;
        /// <summary>红警2 经典建造：MCV 展开、计时建造队列、放置邻接、科技前置（buildings.json）。</summary>
        public bool classicConstructionEnabled;
        /// <summary>红警2 经典战斗：护甲×弹头矩阵（counters.json classic_ra2）、工程师占领、谭雅 C4。GF-P1-08。</summary>
        public bool classicCombatEnabled;
        /// <summary>红警2 经典黑幕（未探索）与战争迷雾（已探索不可见），以及“无雷达建筑则小地图离线”。GF-P1-09。</summary>
        public bool shroudEnabled;
        /// <summary>红警2 全歼胜利：一方失去全部计入的建筑与单位即判负，不再按主基地/信标/时间结算。GF-P1-11。</summary>
        public bool annihilationVictoryEnabled;
        /// <summary>全歼判定中不计入的单位/建筑定义（例如若规定采矿车或 MCV 不算存活，就列在此处）。</summary>
        public string[] annihilationExcludedDefIds;
        /// <summary>开局资金（gamemodes.json）；0 / 缺省时沿用原创模式的 800。classic_ra2 取红警2 遭遇战默认 10000。</summary>
        public int startingCredits;
        /// <summary>相机投影预设（CameraProjection）：classic_ra2 = "ra2_dimetric"（红警2式 2:1 斜视角）；缺省 = 旧 56° 近俯视。</summary>
        public string cameraProjection;

        /// <summary>未加载 gamemodes.json 的轻量 DataManager 回退：保持旧行为（全部开启）。</summary>
        public static GameModeDef LegacyOriginal() => new GameModeDef
        {
            id = GameModeIds.GlobalFireOriginal,
            name = "GlobalFire Original",
            cardsEnabled = true,
            intelEnabled = true,
            beaconScoringEnabled = true,
            factionAbilitiesEnabled = true
        };
    }

    [Serializable]
    public class GameModeTable
    {
        public string defaultMode;
        public GameModeDef[] modes;
    }

    /// <summary>电力曲线点：供电比（发电/耗电）不低于 ratio 时生产速度倍率为 multiplier。</summary>
    [Serializable]
    public class PowerCurvePoint
    {
        public float ratio;
        public float multiplier;
    }

    /// <summary>建筑电力条目（power.json）。</summary>
    [Serializable]
    public class BuildingPowerDef
    {
        public string defId;
        /// <summary>allies | soviets | both</summary>
        public string side;
        public int powerOutput;
        public int powerDrain;
        /// <summary>base | power | production | economy | radar | tech | defense</summary>
        public string category;
    }

    /// <summary>红警2 经典电力配置（power.json，仅 classic_ra2 使用）。</summary>
    [Serializable]
    public class PowerSettings
    {
        /// <summary>供电比低于该值即为低电。</summary>
        public float lowPowerRatio;
        /// <summary>按 ratio 降序排列的生产减速曲线。</summary>
        public PowerCurvePoint[] productionSpeedCurve;
        /// <summary>雷达（小地图）工作所需的最低供电比。</summary>
        public float radarMinRatio;
        /// <summary>耗电防御建筑工作所需的最低供电比。</summary>
        public float defenseMinRatio;
        public BuildingPowerDef[] buildings;

        public BuildingPowerDef Find(string defId)
        {
            if (buildings == null || string.IsNullOrEmpty(defId)) return null;
            foreach (var b in buildings)
                if (b != null && b.defId == defId) return b;
            return null;
        }

        /// <summary>按曲线取生产速度倍率（取第一个 ratio ≤ 当前供电比的点）。</summary>
        public float ProductionMultiplier(float powerRatio)
        {
            if (productionSpeedCurve == null || productionSpeedCurve.Length == 0) return 1f;
            foreach (var pt in productionSpeedCurve)
                if (powerRatio >= pt.ratio) return pt.multiplier;
            return productionSpeedCurve[productionSpeedCurve.Length - 1].multiplier;
        }
    }

    /// <summary>红警2 经典建筑定义（buildings.json）。继承 UnitDef 数值字段，合并进 DataManager.Units 以便生成。</summary>
    [Serializable]
    public class BuildingDef : UnitDef
    {
        /// <summary>allies / soviets / both。</summary>
        public string side;
        /// <summary>侧边栏建造页签（buildings.json tabs）：building / defense。</summary>
        public string tab;
        /// <summary>占地格数 [宽, 高]，世界尺寸 = 格数 × cellWorldSize。</summary>
        public int[] footprint;
        /// <summary>不出现在侧边栏（如建造厂只能由基地车展开）。</summary>
        public bool hiddenFromSidebar;
        /// <summary>可收起为的单位 id（建造厂 → 基地车）；为空则不可收起。</summary>
        public string undeployTo;

        public int FootprintW => footprint != null && footprint.Length >= 2 ? footprint[0] : 1;
        public int FootprintH => footprint != null && footprint.Length >= 2 ? footprint[1] : 1;
    }

    /// <summary>maps.json 出生点：玩家编号、坐标与开局单位（红警2：一辆 MCV）。GF-P1-13。</summary>
    [Serializable]
    public class MapSpawnDef
    {
        public int player;
        public float x;
        public float y;
        public string[] startUnits;
        public Vector2 Position => new Vector2(x, y);
    }

    /// <summary>maps.json 矿区：中心、半径（格，(2r+1)² 个矿格）与是否宝石矿。</summary>
    [Serializable]
    public class MapOrePatchDef
    {
        public float x;
        public float y;
        public int radius = 1;
        public bool gem;
        public Vector2 Position => new Vector2(x, y);
    }

    /// <summary>maps.json 地形区域（矩形，中心+尺寸）：grass / dirt / water / cliff，供 HD-2D 地形表现与寻路阻挡。</summary>
    [Serializable]
    public class MapTerrainRegion
    {
        public string type;
        public float x;
        public float y;
        public float w;
        public float h;
        public bool passable = true;
        public bool Contains(Vector2 p) => Mathf.Abs(p.x - x) <= w * 0.5f && Mathf.Abs(p.y - y) <= h * 0.5f;
    }

    /// <summary>maps.json 单张遭遇战地图。</summary>
    [Serializable]
    public class MapDef
    {
        public string id;
        public string name;
        public string gameMode;
        public string symmetry;
        public float oreSpacing = 8f;
        public string defaultTerrain = "grass";
        public MapSpawnDef[] spawns;
        public MapOrePatchDef[] orePatches;
        public MapTerrainRegion[] terrain;

        public MapSpawnDef Spawn(int player)
        {
            if (spawns == null) return null;
            foreach (var s in spawns)
                if (s != null && s.player == player) return s;
            return null;
        }

        /// <summary>坐标处地形类型：后写的区域覆盖先写的区域，均未命中时为 defaultTerrain。</summary>
        public string TerrainAt(Vector2 p)
        {
            string t = defaultTerrain;
            if (terrain != null)
                foreach (var r in terrain)
                    if (r != null && r.Contains(p)) t = r.type;
            return t;
        }

        public bool IsPassable(Vector2 p)
        {
            bool ok = true;
            if (terrain != null)
                foreach (var r in terrain)
                    if (r != null && r.Contains(p)) ok = r.passable;
            return ok;
        }
    }

    /// <summary>maps.json 根对象。</summary>
    [Serializable]
    public class MapTable
    {
        public string defaultClassicMapId;
        public MapDef[] maps;

        public MapDef Find(string id)
        {
            if (maps == null || string.IsNullOrEmpty(id)) return null;
            foreach (var m in maps)
                if (m != null && m.id == id) return m;
            return null;
        }

        public MapDef DefaultClassic => Find(defaultClassicMapId);
    }

    /// <summary>ai.json 难度档（GF-P1-12）。</summary>
    [Serializable]
    public class AiDifficultyDef
    {
        public int level;
        public int decisionIntervalTicks = 20;
        public int harvesterTarget = 2;
        public int maxDefenses = 1;
        public int maxProductionQueue = 2;
        public int attackWaveSize = 6;
        public int firstAttackTick = 2400;
        public int attackIntervalTicks = 1500;
        public float defendRadius = 220f;
    }

    /// <summary>ai.json 阵营建造顺序与兵种偏好（GF-P1-12）。</summary>
    [Serializable]
    public class AiSideDef
    {
        public string side;
        public string powerPlant;
        public string[] buildOrder;
        public string[] defenses;
        public string[] infantry;
        public string[] vehicles;
    }

    /// <summary>ai.json 根对象：classic_ra2 遭遇战 AI（GF-P1-12）。</summary>
    [Serializable]
    public class AiTable
    {
        public float placementStep = 36f;
        public int placementRings = 6;
        public int powerMargin;
        public AiDifficultyDef[] difficulties;
        public AiSideDef[] sides;

        public AiDifficultyDef Difficulty(int level)
        {
            if (difficulties == null || difficulties.Length == 0) return new AiDifficultyDef { level = level };
            AiDifficultyDef best = difficulties[0];
            foreach (var d in difficulties)
            {
                if (d == null) continue;
                if (d.level == level) return d;
                if (d.level <= level && d.level > best.level) best = d;
            }
            return best;
        }

        public AiSideDef Side(string side)
        {
            if (sides == null || string.IsNullOrEmpty(side)) return null;
            foreach (var s in sides)
                if (s != null && s.side == side) return s;
            return null;
        }
    }

    /// <summary>buildings.json 根对象。</summary>
    [Serializable]
    public class BuildingTable
    {
        public float cellWorldSize;
        /// <summary>放置邻接半径：新建筑与己方任一存活建筑占地矩形的间隙上限（世界单位）。</summary>
        public float buildRadius;
        public bool requireConstructionYard;
        public string constructionYardDefId;
        public string mcvDefId;
        public string[] tabs;
        public BuildingDef[] buildings;
    }

    [Serializable]
    public class CounterTable
    {
        public Dictionary<WeaponType, Dictionary<ArmorType, float>> matrix;
        public Dictionary<ArmorType, float> fallback;
        /// <summary>classic_ra2 矩阵：弹头 → 红警2 护甲 → 倍率（GF-P1-07 数据）。</summary>
        public Dictionary<string, Dictionary<string, float>> classic;

        public bool TryClassic(string warhead, string ra2Armor, out float m)
        {
            m = 1f;
            return !string.IsNullOrEmpty(warhead) && !string.IsNullOrEmpty(ra2Armor) &&
                   classic != null && classic.TryGetValue(warhead, out var row) && row.TryGetValue(ra2Armor, out m);
        }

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
