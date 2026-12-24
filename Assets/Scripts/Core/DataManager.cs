using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GlobalFire.Core
{
    /// <summary>
    /// 数据驱动加载器。所有数值必须来自 JSON，禁止代码内写死。
    /// </summary>
    public class DataManager
    {
        public static DataManager Instance { get; private set; }
        /// <summary>最近一次校验通过的 DataManager（供无 Boot 上下文的测试静态查找回退）。</summary>
        public static DataManager LatestValid { get; private set; }

        public Dictionary<string, UnitDef> Units { get; } = new();
        public Dictionary<string, FactionDef> Factions { get; } = new();
        /// <summary>模式专属阵营（factions.json 中带 gameMode 的条目，如 classic_ra2 的 allies/soviets）。</summary>
        public Dictionary<string, FactionDef> ModeFactions { get; } = new();
        /// <summary>红警2 经典电力配置（power.json）。</summary>
        public PowerSettings Power { get; private set; } = new();
        /// <summary>红警2 经典建筑（buildings.json，GF-P1-05）；同时合并进 Units 供生成。</summary>
        public Dictionary<string, BuildingDef> Buildings { get; } = new();
        /// <summary>buildings.json 根配置（格尺寸、邻接半径、建造厂/基地车 id、页签）。</summary>
        public BuildingTable Construction { get; private set; } = new();
        /// <summary>classic_ra2 遭遇战 AI 参数（ai.json，GF-P1-12）。</summary>
        public AiTable Ai { get; private set; } = new();
        /// <summary>遭遇战地图（maps.json，GF-P1-13）。</summary>
        public MapTable Maps { get; private set; } = new();
        public Dictionary<string, CardDef> Cards { get; } = new();
        public CounterTable Counters { get; private set; } = new();

        /// <summary>全局战斗/操作数值（gameplay.json）：攻击移动阈值/索敌系数、编队组数等。</summary>
        public GameplaySettings Gameplay { get; private set; } = new();

        /// <summary>对局模式表（gamemodes.json）。</summary>
        public Dictionary<string, GameModeDef> GameModes { get; } = new();
        /// <summary>数据表声明的默认模式（Phase 1 为 classic_ra2）。</summary>
        public string DefaultGameModeId { get; private set; }

        public List<string> LoadErrors { get; } = new();
        public bool IsLoaded { get; private set; }

        readonly string _root;
        readonly bool _useResources;

        /// <param name="dataRoot">绝对路径（编辑器/测试用）</param>
        /// <param name="useResources">true 时用 Resources.Load（构建产物用）</param>
        public DataManager(string dataRoot = null, bool useResources = false)
        {
            _root = dataRoot;
            _useResources = useResources;
        }

        public static DataManager Boot(string dataRoot = null, bool useResources = false)
        {
            var dm = new DataManager(dataRoot, useResources);
            dm.Load();
            Instance = dm;
            return dm;
        }

        public void Load()
        {
            LoadErrors.Clear();
            try
            {
                Units.Clear();
                Factions.Clear();
                ModeFactions.Clear();
                Cards.Clear();
                Buildings.Clear();

                foreach (var u in ReadArray<UnitDef>("units.json"))
                {
                    if (string.IsNullOrEmpty(u.id))
                        LoadErrors.Add("units.json 存在空 id");
                    else if (!Units.TryAdd(u.id, u))
                        LoadErrors.Add($"units.json 存在重复 id: '{u.id}'");
                }
                foreach (var f in ReadArray<FactionDef>("factions.json"))
                {
                    if (string.IsNullOrEmpty(f.id))
                        LoadErrors.Add("factions.json 存在空 id");
                    else if (!string.IsNullOrEmpty(f.gameMode))
                    {
                        if (Factions.ContainsKey(f.id) || !ModeFactions.TryAdd(f.id, f))
                            LoadErrors.Add($"factions.json 存在重复 id: '{f.id}'");
                    }
                    else if (ModeFactions.ContainsKey(f.id) || !Factions.TryAdd(f.id, f))
                        LoadErrors.Add($"factions.json 存在重复 id: '{f.id}'");
                }
                foreach (var c in ReadArray<CardDef>("cards.json"))
                {
                    if (string.IsNullOrEmpty(c.id))
                        LoadErrors.Add("cards.json 存在空 id");
                    else if (!Cards.TryAdd(c.id, c))
                        LoadErrors.Add($"cards.json 存在重复 id: '{c.id}'");
                }

                Counters = ReadCounters("counters.json");

                LoadPower();
                LoadBuildings();
                LoadAi();
                LoadMaps();

                GameModes.Clear();
                DefaultGameModeId = null;
                var mRaw = ReadRaw("gamemodes.json").Trim();
                var modeTable = string.IsNullOrEmpty(mRaw) ? null : JsonUtility.FromJson<GameModeTable>(mRaw);
                if (modeTable?.modes == null || modeTable.modes.Length == 0)
                {
                    LoadErrors.Add("gamemodes.json 解析为空或格式错误");
                }
                else
                {
                    foreach (var m in modeTable.modes)
                    {
                        if (m == null || string.IsNullOrEmpty(m.id))
                            LoadErrors.Add("gamemodes.json 存在空 id");
                        else if (!GameModes.TryAdd(m.id, m))
                            LoadErrors.Add($"gamemodes.json 存在重复 id: '{m.id}'");
                    }
                    DefaultGameModeId = modeTable.defaultMode;
                    if (string.IsNullOrEmpty(DefaultGameModeId) || !GameModes.ContainsKey(DefaultGameModeId))
                        LoadErrors.Add($"gamemodes.json defaultMode '{DefaultGameModeId}' 未定义");
                }

                var gRaw = ReadRaw("gameplay.json").Trim();
                if (string.IsNullOrEmpty(gRaw))
                {
                    LoadErrors.Add("gameplay.json 为空");
                    Gameplay = new GameplaySettings();
                }
                else
                {
                    var parsed = JsonUtility.FromJson<GameplaySettings>(gRaw);
                    if (parsed == null)
                    {
                        LoadErrors.Add("gameplay.json 解析失败");
                        Gameplay = new GameplaySettings();
                    }
                    else
                    {
                        Gameplay = parsed;
                    }
                }

                Validate();
                ValidateBuildings();
                IsLoaded = LoadErrors.Count == 0;
                if (IsLoaded) LatestValid = this;
            }
            catch (Exception e)
            {
                LoadErrors.Add($"加载异常: {e.Message}");
                IsLoaded = false;
            }
        }

        void LoadPower()
        {
            var raw = ReadRaw("power.json").Trim();
            var parsed = string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<PowerSettings>(raw);
            if (parsed == null)
            {
                LoadErrors.Add("power.json 为空或解析失败");
                Power = new PowerSettings();
                return;
            }
            Power = parsed;
            if (parsed.lowPowerRatio <= 0f) LoadErrors.Add("power.json lowPowerRatio 必须 > 0");
            if (parsed.radarMinRatio < 0f || parsed.defenseMinRatio < 0f)
                LoadErrors.Add("power.json radarMinRatio/defenseMinRatio 不得为负");
            var curve = parsed.productionSpeedCurve;
            if (curve == null || curve.Length == 0)
                LoadErrors.Add("power.json productionSpeedCurve 为空");
            else
            {
                for (int i = 0; i < curve.Length; i++)
                {
                    if (curve[i].multiplier <= 0f || curve[i].multiplier > 1f)
                        LoadErrors.Add($"power.json 曲线点 {i} multiplier 必须在 (0,1]");
                    if (i > 0 && curve[i].ratio >= curve[i - 1].ratio)
                        LoadErrors.Add("power.json productionSpeedCurve 必须按 ratio 严格降序");
                }
            }
            var seen = new HashSet<string>();
            foreach (var b in parsed.buildings ?? Array.Empty<BuildingPowerDef>())
            {
                if (b == null || string.IsNullOrEmpty(b.defId)) { LoadErrors.Add("power.json 存在空 defId"); continue; }
                if (!seen.Add(b.defId)) LoadErrors.Add($"power.json 存在重复 defId: '{b.defId}'");
                if (b.powerOutput < 0 || b.powerDrain < 0) LoadErrors.Add($"power.json '{b.defId}' 电力数值不得为负");
                if (b.side != "allies" && b.side != "soviets" && b.side != "both")
                    LoadErrors.Add($"power.json '{b.defId}' side 非法: '{b.side}'");
            }
        }

        static readonly string[] TerrainTypes = { "grass", "dirt", "water", "cliff" };

        void LoadMaps()
        {
            var raw = ReadRaw("maps.json").Trim();
            var parsed = string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<MapTable>(raw);
            if (parsed?.maps == null || parsed.maps.Length == 0)
            {
                LoadErrors.Add("maps.json 为空或解析失败");
                Maps = new MapTable();
                return;
            }
            Maps = parsed;
            if (parsed.DefaultClassic == null)
                LoadErrors.Add($"maps.json defaultClassicMapId '{parsed.defaultClassicMapId}' 未定义");
            var ids = new HashSet<string>();
            foreach (var m in parsed.maps)
            {
                if (m == null || string.IsNullOrEmpty(m.id)) { LoadErrors.Add("maps.json 存在空 id"); continue; }
                if (!ids.Add(m.id)) LoadErrors.Add($"maps.json 存在重复 id: '{m.id}'");
                if (m.spawns == null || m.spawns.Length < 2) LoadErrors.Add($"maps.json '{m.id}' 出生点不足 2 个");
                if (m.oreSpacing <= 0f) LoadErrors.Add($"maps.json '{m.id}' oreSpacing 必须 > 0");
                if (m.spawns != null)
                    foreach (var s in m.spawns)
                    {
                        if (s?.startUnits == null) continue;
                        foreach (var u in s.startUnits)
                            if (string.IsNullOrEmpty(u) || !Units.ContainsKey(u))
                                LoadErrors.Add($"maps.json '{m.id}' 出生点 {s.player} 引用未知单位: '{u}'");
                    }
                if (m.orePatches != null)
                    foreach (var p in m.orePatches)
                        if (p == null || p.radius < 0) LoadErrors.Add($"maps.json '{m.id}' 矿区半径非法");
                if (System.Array.IndexOf(TerrainTypes, m.defaultTerrain) < 0)
                    LoadErrors.Add($"maps.json '{m.id}' defaultTerrain 非法: '{m.defaultTerrain}'");
                if (m.terrain != null)
                    foreach (var r in m.terrain)
                        if (r == null || System.Array.IndexOf(TerrainTypes, r.type) < 0 || r.w <= 0f || r.h <= 0f)
                            LoadErrors.Add($"maps.json '{m.id}' 地形区域非法: '{r?.type}'");
            }
        }

        void LoadAi()
        {
            var raw = ReadRaw("ai.json").Trim();
            var parsed = string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<AiTable>(raw);
            if (parsed?.sides == null || parsed.difficulties == null || parsed.difficulties.Length == 0)
            {
                LoadErrors.Add("ai.json 为空或解析失败");
                Ai = new AiTable();
                return;
            }
            Ai = parsed;
            if (parsed.placementStep <= 0f || parsed.placementRings <= 0)
                LoadErrors.Add("ai.json placementStep/placementRings 必须 > 0");
            foreach (var d in parsed.difficulties)
            {
                if (d == null) { LoadErrors.Add("ai.json 存在空难度档"); continue; }
                if (d.decisionIntervalTicks <= 0 || d.attackIntervalTicks <= 0 || d.attackWaveSize <= 0)
                    LoadErrors.Add($"ai.json 难度 {d.level} 周期/波次必须 > 0");
            }
            foreach (var s in parsed.sides)
            {
                if (s == null || string.IsNullOrEmpty(s.side)) { LoadErrors.Add("ai.json 存在空阵营"); continue; }
                CheckAiIds(s.side, new[] { s.powerPlant });
                CheckAiIds(s.side, s.buildOrder);
                CheckAiIds(s.side, s.defenses);
                CheckAiIds(s.side, s.infantry);
                CheckAiIds(s.side, s.vehicles);
            }
        }

        void CheckAiIds(string side, string[] ids)
        {
            if (ids == null) return;
            foreach (var id in ids)
                if (string.IsNullOrEmpty(id) || !Units.ContainsKey(id))
                    LoadErrors.Add($"ai.json 阵营 {side} 引用未知定义: '{id}'");
        }

        void LoadBuildings()
        {
            var raw = ReadRaw("buildings.json").Trim();
            var parsed = string.IsNullOrEmpty(raw) ? null : JsonUtility.FromJson<BuildingTable>(raw);
            if (parsed?.buildings == null || parsed.buildings.Length == 0)
            {
                LoadErrors.Add("buildings.json 为空或解析失败");
                Construction = new BuildingTable();
                return;
            }
            Construction = parsed;
            if (parsed.cellWorldSize <= 0f) LoadErrors.Add("buildings.json cellWorldSize 必须 > 0");
            if (parsed.buildRadius <= 0f) LoadErrors.Add("buildings.json buildRadius 必须 > 0");
            var tabs = new HashSet<string>(parsed.tabs ?? Array.Empty<string>());
            if (tabs.Count == 0) LoadErrors.Add("buildings.json tabs 为空");
            foreach (var b in parsed.buildings)
            {
                if (b == null || string.IsNullOrEmpty(b.id)) { LoadErrors.Add("buildings.json 存在空 id"); continue; }
                if (!Buildings.TryAdd(b.id, b) || !Units.TryAdd(b.id, b))
                {
                    LoadErrors.Add($"buildings.json 存在重复 id（或与 units.json 冲突）: '{b.id}'");
                    continue;
                }
                if (b.side != "allies" && b.side != "soviets" && b.side != "both")
                    LoadErrors.Add($"buildings.json '{b.id}' side 非法: '{b.side}'");
                if (!tabs.Contains(b.tab)) LoadErrors.Add($"buildings.json '{b.id}' tab 非法: '{b.tab}'");
                if (b.footprint == null || b.footprint.Length != 2 || b.footprint[0] <= 0 || b.footprint[1] <= 0)
                    LoadErrors.Add($"buildings.json '{b.id}' footprint 必须为两个正整数");
                if (b.armor != "building" || b.speed != 0f) LoadErrors.Add($"buildings.json '{b.id}' 必须为 building 护甲且 speed=0");
                if (b.cost <= 0) LoadErrors.Add($"buildings.json '{b.id}' 造价必须 > 0");
                if (!b.hiddenFromSidebar && b.buildTime <= 0f) LoadErrors.Add($"buildings.json '{b.id}' buildTime 必须 > 0");
                if (b.gameMode != GameModeIds.ClassicRa2) LoadErrors.Add($"buildings.json '{b.id}' gameMode 必须为 classic_ra2");
            }
        }

        /// <summary>buildings.json 交叉校验（在全部表加载后执行）：前置、电力条目、建造厂/基地车引用。</summary>
        void ValidateBuildings()
        {
            if (Buildings.Count == 0) return;
            var c = Construction;
            if (string.IsNullOrEmpty(c.constructionYardDefId) || !Buildings.ContainsKey(c.constructionYardDefId))
                LoadErrors.Add($"buildings.json constructionYardDefId '{c.constructionYardDefId}' 未定义");
            if (string.IsNullOrEmpty(c.mcvDefId) || !Units.TryGetValue(c.mcvDefId, out var mcv) || mcv.speed <= 0f)
                LoadErrors.Add($"buildings.json mcvDefId '{c.mcvDefId}' 未定义或不可移动");
            foreach (var b in Buildings.Values)
            {
                if (Power?.Find(b.id) == null) LoadErrors.Add($"buildings.json '{b.id}' 在 power.json 中缺少电力条目");
                if (!string.IsNullOrEmpty(b.undeployTo) && !Units.ContainsKey(b.undeployTo))
                    LoadErrors.Add($"buildings.json '{b.id}' undeployTo '{b.undeployTo}' 未定义");
            }
            foreach (var u in Units.Values)
            {
                if (u.requires == null) continue;
                foreach (var group in u.requires)
                {
                    if (string.IsNullOrEmpty(group)) { LoadErrors.Add($"单位 {u.id} requires 存在空项"); continue; }
                    foreach (var alt in group.Split('|'))
                        if (!Buildings.ContainsKey(alt)) LoadErrors.Add($"单位 {u.id} 前置 '{alt}' 不是 buildings.json 中的建筑");
                }
            }
        }

        string ReadRaw(string file)
        {
            if (_useResources)
            {
                var key = "Data/" + Path.GetFileNameWithoutExtension(file);
                var ta = Resources.Load<TextAsset>(key);
                if (ta == null)
                    throw new FileNotFoundException($"Resources 缺少 {key}");
                return ta.text;
            }

            var path = Path.Combine(_root ?? "Assets/Data", file);
            if (!File.Exists(path))
                throw new FileNotFoundException($"找不到数据文件: {path}");
            return File.ReadAllText(path);
        }

        T[] ReadArray<T>(string file)
        {
            // Unity JsonUtility 不支持顶层数组，包一层
            var raw = ReadRaw(file).Trim();
            var wrapped = raw.StartsWith("[") ? "{\"items\":" + raw + "}" : raw;
            var holder = JsonUtility.FromJson<ArrayHolder<T>>(wrapped);
            var arr = holder?.items ?? Array.Empty<T>();
            if (arr.Length == 0)
                LoadErrors.Add($"{file} 解析为空或格式错误");
            return arr;
        }

        [Serializable]
        class ArrayHolder<T>
        {
            public T[] items;
        }

        CounterTable ReadCounters(string file)
        {
            var raw = ReadRaw(file).Trim();
            var table = new CounterTable { matrix = new() };

            // JsonUtility 无法反序列化 Dictionary，手工解析给定向量的形态
            var parsed = SimpleJson.ParseObject(raw);
            if (parsed == null)
            {
                LoadErrors.Add($"{file} 解析为空或非对象");
                return table;
            }

            foreach (var kv in parsed)
            {
                if (kv.Value is not Dictionary<string, object> dictVal)
                {
                    LoadErrors.Add($"{file} 条目 '{kv.Key}' 必须为对象");
                    continue;
                }

                // classic_ra2 护甲×弹头矩阵（GF-P1-07 数据；GF-P1-08 接入战斗）：弹头 → 红警2 护甲 → 倍率
                if (kv.Key == GameModeIds.ClassicRa2)
                {
                    table.classic = new Dictionary<string, Dictionary<string, float>>();
                    foreach (var whKv in dictVal)
                    {
                        if (whKv.Value is not Dictionary<string, object> whRow)
                        {
                            LoadErrors.Add($"{file} classic_ra2 弹头 '{whKv.Key}' 必须为对象");
                            continue;
                        }
                        var classicRow = new Dictionary<string, float>();
                        foreach (var a in whRow)
                        {
                            float m = Convert.ToSingle(a.Value);
                            if (m <= 0f || m > 2f) LoadErrors.Add($"{file} classic_ra2 {whKv.Key}×{a.Key} 倍率越界: {m}");
                            classicRow[a.Key] = m;
                        }
                        table.classic[whKv.Key] = classicRow;
                    }
                    continue;
                }

                if (kv.Key == "default")
                {
                    var def = new Dictionary<ArmorType, float>();
                    foreach (var inner in dictVal)
                    {
                        if (!TryParseArmorStrict(inner.Key, out var armor))
                        {
                            LoadErrors.Add($"{file} default 存在未知护甲 '{inner.Key}'");
                            continue;
                        }
                        def[armor] = Convert.ToSingle(inner.Value);
                    }
                    table.fallback = def;
                    continue;
                }

                if (!Enum.TryParse<WeaponType>(kv.Key, true, out var w))
                {
                    LoadErrors.Add($"{file} 存在未知武器类型 '{kv.Key}'");
                    continue;
                }

                var row = new Dictionary<ArmorType, float>();
                foreach (var inner in dictVal)
                {
                    if (!TryParseArmorStrict(inner.Key, out var armor))
                    {
                        LoadErrors.Add($"{file} {kv.Key} 存在未知护甲 '{inner.Key}'");
                        continue;
                    }
                    row[armor] = Convert.ToSingle(inner.Value);
                }
                table.matrix[w] = row;
            }
            return table;
        }

        static bool TryParseArmorStrict(string key, out ArmorType armor)
        {
            switch (key)
            {
                case "light": armor = ArmorType.Light; return true;
                case "medium": armor = ArmorType.Medium; return true;
                case "heavy": armor = ArmorType.Heavy; return true;
                case "building": armor = ArmorType.Building; return true;
                default: armor = ArmorType.Light; return false;
            }
        }

        static bool TryParseWeaponStrict(string key)
        {
            switch ((key ?? string.Empty).ToLowerInvariant())
            {
                case "rifle":
                case "ap":
                case "he":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// 数据校验：卡牌判定、克制矩阵、Gameplay 数值、单位与阵营合法性。
        /// </summary>
        void Validate()
        {
            var gp = Gameplay;
            if (gp != null)
            {
                if (string.IsNullOrEmpty(gp.harvesterDefId) || gp.refineryDefIds == null || gp.refineryDefIds.Length == 0)
                    LoadErrors.Add("gameplay.json 缺少 harvesterDefId/refineryDefIds");
                if (gp.harvesterCapacity <= 0 || gp.harvestPerSecond <= 0f || gp.unloadPerSecond <= 0f ||
                    gp.gemValueMultiplier <= 0f || gp.oreCellCapacity <= 0 || gp.gemCellCapacity <= 0 ||
                    gp.harvestArriveDist <= 0f || gp.refineryDockDist <= 0f)
                    LoadErrors.Add("gameplay.json 矿区/采矿车参数必须为正");
                if (gp.oreRegenPerSecond < 0f || gp.gemRegenPerSecond < 0f || gp.freeHarvesterPerRefinery < 0 ||
                    gp.harvesterReplaceDelay < 0f)
                    LoadErrors.Add("gameplay.json 矿石再生/补车参数不得为负");
            }

            var allowed = new[] { "pure_stat", "server_roll", "nojudge" };

            foreach (var c in Cards.Values)
            {
                if (string.IsNullOrEmpty(c.judge_mode) || Array.IndexOf(allowed, c.judge_mode) < 0)
                    LoadErrors.Add($"卡牌 {c.id} 的 judge_mode 非法: '{c.judge_mode}'");
                if (c.judge_mode == "server_roll" && !c.server_roll)
                    LoadErrors.Add($"卡牌 {c.id} 声明 server_roll 但 server_roll=false");
                if (c.judge_mode != "server_roll" && c.server_roll)
                    LoadErrors.Add($"卡牌 {c.id} server_roll=true 但 judge_mode 不是 server_roll");
                if (c.judge_mode == "server_roll" && (c.judgeParam <= 0 || c.judgeParam >= 1))
                    LoadErrors.Add($"卡牌 {c.id} judgeParam 应在 (0,1) 之间，实际 {c.judgeParam}");
                if (c.cost < 0)
                    LoadErrors.Add($"卡牌 {c.id} 造价非法: {c.cost}");
                if (c.castRange < 0)
                    LoadErrors.Add($"卡牌 {c.id} 施法射程非法: {c.castRange}");
                if (c.radius < 0)
                    LoadErrors.Add($"卡牌 {c.id} 半径非法: {c.radius}");
                if (c.effectDuration < 0)
                    LoadErrors.Add($"卡牌 {c.id} 持续时间非法: {c.effectDuration}");
                if (c.type == "intel")
                {
                    if (c.intelTier < 0)
                        LoadErrors.Add($"情报卡 {c.id} intelTier 非法: {c.intelTier}");
                    if (c.intelRadius < 0)
                        LoadErrors.Add($"情报卡 {c.id} intelRadius 非法: {c.intelRadius}");
                    if (c.intelFakeOffset < 0)
                        LoadErrors.Add($"情报卡 {c.id} intelFakeOffset 非法: {c.intelFakeOffset}");
                }
            }

            foreach (var u in Units.Values)
            {
                if (u.hp <= 0) LoadErrors.Add($"单位 {u.id} 生命值非法: {u.hp}");
                if (u.attackInterval < 0) LoadErrors.Add($"单位 {u.id} 攻击间隔非法");
                if (u.cost < 0) LoadErrors.Add($"单位 {u.id} 造价非法: {u.cost}");
                if (u.range < 0) LoadErrors.Add($"单位 {u.id} 射程非法: {u.range}");
                if (u.damage < 0) LoadErrors.Add($"单位 {u.id} 伤害非法: {u.damage}");
                if (u.speed < 0) LoadErrors.Add($"单位 {u.id} 移速非法: {u.speed}");
                if (u.view < 0) LoadErrors.Add($"单位 {u.id} 视野非法: {u.view}");
                if (u.buildTime < 0) LoadErrors.Add($"单位 {u.id} 建造时间非法: {u.buildTime}");
                if (u.splash < 0) LoadErrors.Add($"单位 {u.id} 溅射半径非法: {u.splash}");
                if (!TryParseArmorStrict(u.armor, out _))
                    LoadErrors.Add($"单位 {u.id} 护甲类型非法: '{u.armor}'");
                if (!string.IsNullOrEmpty(u.weapon) && !TryParseWeaponStrict(u.weapon))
                    LoadErrors.Add($"单位 {u.id} 武器类型非法: '{u.weapon}'");
            }

            foreach (var f in Factions.Values)
            {
                if (!Units.ContainsKey(f.signatureUnit))
                    LoadErrors.Add($"阵营 {f.id} 的 signatureUnit '{f.signatureUnit}' 不存在");
                if (f.misfireChance < 0f || f.misfireChance >= 1f)
                    LoadErrors.Add($"阵营 {f.id} misfireChance 越界: {f.misfireChance}");
                if (f.misfireStunDuration < 0f)
                    LoadErrors.Add($"阵营 {f.id} misfireStunDuration 非法: {f.misfireStunDuration}");
                if (f.lowHpThreshold < 0f || f.lowHpThreshold > 1f)
                    LoadErrors.Add($"阵营 {f.id} lowHpThreshold 越界: {f.lowHpThreshold}");
                if (f.hitGraceDuration < 0f)
                    LoadErrors.Add($"阵营 {f.id} hitGraceDuration 非法: {f.hitGraceDuration}");
                if (f.skill != null)
                {
                    if (f.skill.cooldown < 0f)
                        LoadErrors.Add($"阵营 {f.id} 技能冷却非法: {f.skill.cooldown}");
                    if (f.skill.castRange < 0f)
                        LoadErrors.Add($"阵营 {f.id} 技能射程非法: {f.skill.castRange}");
                    if (f.skill.radius < 0f)
                        LoadErrors.Add($"阵营 {f.id} 技能半径非法: {f.skill.radius}");
                    if (f.skill.duration < 0f)
                        LoadErrors.Add($"阵营 {f.id} 技能持续时间非法: {f.skill.duration}");
                    if (f.skill.backfireChance < 0f || f.skill.backfireChance >= 1f)
                        LoadErrors.Add($"阵营 {f.id} 技能反噬率越界: {f.skill.backfireChance}");
                    if (!string.IsNullOrEmpty(f.skill.spawnDefId) && !Units.ContainsKey(f.skill.spawnDefId))
                        LoadErrors.Add($"阵营 {f.id} 技能召唤单位 '{f.skill.spawnDefId}' 不存在");
                }
            }

            // Counters 完整性与合法性校验
            if (Counters == null || Counters.matrix == null || Counters.matrix.Count == 0)
            {
                LoadErrors.Add("counters.json 克制矩阵为空");
            }
            else
            {
                foreach (WeaponType w in Enum.GetValues(typeof(WeaponType)))
                {
                    if (!Counters.matrix.TryGetValue(w, out var row) || row == null)
                    {
                        LoadErrors.Add($"counters.json 缺少武器类型 {w}");
                        continue;
                    }
                    foreach (ArmorType a in Enum.GetValues(typeof(ArmorType)))
                    {
                        if (!row.TryGetValue(a, out var mult))
                            LoadErrors.Add($"counters.json 缺少 {w}->{a} 倍率");
                        else if (float.IsNaN(mult) || float.IsInfinity(mult) || mult <= 0f)
                            LoadErrors.Add($"counters.json {w}->{a} 倍率非法: {mult}");
                    }
                }
                if (Counters.fallback == null || Counters.fallback.Count == 0)
                {
                    LoadErrors.Add("counters.json 缺少 default 回退行");
                }
                else
                {
                    foreach (ArmorType a in Enum.GetValues(typeof(ArmorType)))
                    {
                        if (!Counters.fallback.TryGetValue(a, out var mult))
                            LoadErrors.Add($"counters.json default 缺少护甲 {a}");
                        else if (float.IsNaN(mult) || float.IsInfinity(mult) || mult <= 0f)
                            LoadErrors.Add($"counters.json default->{a} 倍率非法: {mult}");
                    }
                }
            }

            // Gameplay 数值校验
            if (Gameplay == null)
            {
                LoadErrors.Add("gameplay.json 为空");
            }
            else
            {
                if (float.IsNaN(Gameplay.attackMoveArriveDist) || Gameplay.attackMoveArriveDist <= 0f)
                    LoadErrors.Add($"gameplay.json attackMoveArriveDist 非法: {Gameplay.attackMoveArriveDist}");
                if (float.IsNaN(Gameplay.attackMoveAcquireFactor) || Gameplay.attackMoveAcquireFactor < 1f)
                    LoadErrors.Add($"gameplay.json attackMoveAcquireFactor 应 >= 1，实际 {Gameplay.attackMoveAcquireFactor}");
                if (Gameplay.controlGroupCount < 1 || Gameplay.controlGroupCount > 10)
                    LoadErrors.Add($"gameplay.json controlGroupCount 应在 [1,10] 内，实际 {Gameplay.controlGroupCount}");
                if (Gameplay.defaultUnitCap < 1)
                    LoadErrors.Add($"gameplay.json defaultUnitCap 应 >= 1，实际 {Gameplay.defaultUnitCap}");
                if (float.IsNaN(Gameplay.armorBoostDamageMultiplier) || Gameplay.armorBoostDamageMultiplier <= 0f || Gameplay.armorBoostDamageMultiplier > 1f)
                    LoadErrors.Add($"gameplay.json armorBoostDamageMultiplier 应在 (0,1] 内，实际 {Gameplay.armorBoostDamageMultiplier}");
                if (float.IsNaN(Gameplay.splashDamageRatio) || Gameplay.splashDamageRatio < 0f || Gameplay.splashDamageRatio > 1f)
                    LoadErrors.Add($"gameplay.json splashDamageRatio 应在 [0,1] 内，实际 {Gameplay.splashDamageRatio}");
                if (!string.IsNullOrEmpty(Gameplay.intelFakeDefId) && !Units.ContainsKey(Gameplay.intelFakeDefId))
                    LoadErrors.Add($"gameplay.json intelFakeDefId '{Gameplay.intelFakeDefId}' 不存在");
                if (float.IsNaN(Gameplay.repairHpPerSecond) || Gameplay.repairHpPerSecond <= 0f)
                    LoadErrors.Add($"gameplay.json repairHpPerSecond 非法: {Gameplay.repairHpPerSecond}");
                if (float.IsNaN(Gameplay.repairCostPerHp) || Gameplay.repairCostPerHp <= 0f)
                    LoadErrors.Add($"gameplay.json repairCostPerHp 非法: {Gameplay.repairCostPerHp}");
                if (float.IsNaN(Gameplay.sellRefundRatio) || Gameplay.sellRefundRatio <= 0f || Gameplay.sellRefundRatio > 1f)
                    LoadErrors.Add($"gameplay.json sellRefundRatio 应在 (0,1] 内，实际 {Gameplay.sellRefundRatio}");
            }
        }

        public UnitDef Unit(string id) =>
            Units.TryGetValue(id, out var u) ? u : throw new KeyNotFoundException($"未知单位: {id}");

        public CardDef Card(string id) =>
            Cards.TryGetValue(id, out var c) ? c : throw new KeyNotFoundException($"未知卡牌: {id}");

        /// <summary>
        /// 解析对局模式：未知/空 id 回退到数据默认模式；未加载模式表时回退旧行为（原创玩法全开）。
        /// </summary>
        public GameModeDef ResolveGameMode(string id)
        {
            if (!string.IsNullOrEmpty(id) && GameModes.TryGetValue(id, out var m)) return m;
            if (!string.IsNullOrEmpty(DefaultGameModeId) && GameModes.TryGetValue(DefaultGameModeId, out var d)) return d;
            return GameModeDef.LegacyOriginal();
        }

        public FactionDef Faction(string id) =>
            Factions.TryGetValue(id, out var f) ? f : throw new KeyNotFoundException($"未知阵营: {id}");
    }
}
