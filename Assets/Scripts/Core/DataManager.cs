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

        public Dictionary<string, UnitDef> Units { get; } = new();
        public Dictionary<string, FactionDef> Factions { get; } = new();
        public Dictionary<string, CardDef> Cards { get; } = new();
        public CounterTable Counters { get; private set; } = new();

        /// <summary>全局战斗/操作数值（gameplay.json）：攻击移动阈值/索敌系数、编队组数等。</summary>
        public GameplaySettings Gameplay { get; private set; } = new();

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
                Cards.Clear();

                foreach (var u in ReadArray<UnitDef>("units.json"))
                    Units[u.id] = u;
                foreach (var f in ReadArray<FactionDef>("factions.json"))
                    Factions[f.id] = f;
                foreach (var c in ReadArray<CardDef>("cards.json"))
                    Cards[c.id] = c;

                Counters = ReadCounters("counters.json");

                // gameplay.json 缺失/字段缺省时回退到 GameplaySettings 字段默认值，
                // 保证旧数据目录与旧测试不受影响；数值本身仍以数据表为准。
                try
                {
                    var gRaw = ReadRaw("gameplay.json").Trim();
                    var parsed = JsonUtility.FromJson<GameplaySettings>(gRaw);
                    Gameplay = parsed ?? new GameplaySettings();
                }
                catch
                {
                    Gameplay = new GameplaySettings();
                }

                Validate();
                IsLoaded = LoadErrors.Count == 0;
            }
            catch (Exception e)
            {
                LoadErrors.Add($"加载异常: {e.Message}");
                IsLoaded = false;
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
            foreach (var kv in parsed)
            {
                if (kv.Key == "default")
                {
                    var def = new Dictionary<ArmorType, float>();
                    foreach (var inner in (Dictionary<string, object>)kv.Value)
                        def[UnitDef.ParseArmor(inner.Key)] = Convert.ToSingle(inner.Value);
                    table.fallback = def;
                    continue;
                }

                WeaponType w;
                try { w = Enum.Parse<WeaponType>(kv.Key, true); }
                catch { continue; }

                var row = new Dictionary<ArmorType, float>();
                foreach (var inner in (Dictionary<string, object>)kv.Value)
                    row[UnitDef.ParseArmor(inner.Key)] = Convert.ToSingle(inner.Value);
                table.matrix[w] = row;
            }
            return table;
        }

        /// <summary>
        /// 数据校验：所有卡牌必须有合法 judge_mode；server_roll 必须真值一致。
        /// </summary>
        void Validate()
        {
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
            }

            foreach (var u in Units.Values)
            {
                if (u.hp <= 0) LoadErrors.Add($"单位 {u.id} 生命值非法: {u.hp}");
                if (u.attackInterval < 0) LoadErrors.Add($"单位 {u.id} 攻击间隔非法");
            }

            foreach (var f in Factions.Values)
            {
                if (!Units.ContainsKey(f.signatureUnit))
                    LoadErrors.Add($"阵营 {f.id} 的 signatureUnit '{f.signatureUnit}' 不存在");
            }
        }

        public UnitDef Unit(string id) =>
            Units.TryGetValue(id, out var u) ? u : throw new KeyNotFoundException($"未知单位: {id}");

        public CardDef Card(string id) =>
            Cards.TryGetValue(id, out var c) ? c : throw new KeyNotFoundException($"未知卡牌: {id}");

        public FactionDef Faction(string id) =>
            Factions.TryGetValue(id, out var f) ? f : throw new KeyNotFoundException($"未知阵营: {id}");
    }
}
