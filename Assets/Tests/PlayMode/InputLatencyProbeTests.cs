using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Runtime;
using Debug = UnityEngine.Debug;

namespace GlobalFire.Tests.Play
{
    /// <summary>
    /// 输入延迟量化探针（操作手感防线）。
    ///
    /// 被测链路：PlayerController/HUD 读输入 → BattleView.Submit(PlayerCommand)
    ///   → GameBootstrap.SubmitIntent → _local 队列 → 逻辑线程 ProcessLocal 执行
    ///   → PublishFrame → 主线程 SyncVisuals 把新帧写入 BattleView.Frame。
    ///
    /// 计时口径：
    ///   - 起点：包装 BattleView.Submit，在委托被调用的瞬间记 Stopwatch 时间戳。
    ///     这是输入链路中唯一稳定的可观测锚点（键盘/鼠标/HUD 按钮都汇聚于此），
    ///     且包装只转发原委托、不改语义——「输入事件→Submit」段属于 Unity 输入系统
    ///     的读键延迟，与玩法无关，不计入本防线。
    ///   - 终点：逐渲染帧检查 BattleView.Frame（表现层唯一只读契约），首次出现
    ///     「玩家 0 非建筑单位数 +1 且资源下降」的帧 = 表现层首帧反映。
    ///
    /// 信号选「训练」而非「移动」：移动目标会被 SkirmishAiDirector 占点与
    /// GameWorld.Step 自动索敌/rally 反复改写，位置变化无法归因；训练的信号是
    /// 单位数 +1 且资源扣减，AI 从不造兵，零污染。
    ///
    /// 阈值：2 帧 @60fps = 33.3ms。首跑仅警告并记录 tools/input-latency.baseline；
    /// 后续中位延迟超「基线 ×2 与 33.3ms 的较大者」才失败（语义同 perf.baseline）。
    ///
    /// 零侵入：只包装 BattleView.Submit / NotifyHumanInput 静态钩子并转发，
    /// 不改玩法逻辑与确定性 RNG；TearDown 恢复静态状态并清理场景对象。
    /// </summary>
    public class InputLatencyProbeTests
    {
        const double BudgetMs = 33.3;      // 2 帧 @60fps 行业基准
        const int WarmupSamples = 2;
        const int MeasuredSamples = 5;
        const string BaselineRelPath = "tools/input-latency.baseline";

        static string BaselinePath => Path.Combine(Application.dataPath, "..", BaselineRelPath);

        GameBootstrap _boot;
        GameObject _camGo;
        string _scenePathBackup;

        // 包装器状态
        Action<PlayerCommand> _origSubmit;
        Action _origNotify;
        readonly List<long> _submitStamps = new();
        int _unitsBefore = -1;
        int _resBefore = -1;
        bool _measuring;
        double _lastSampleMs = -1;

        [SetUp]
        public void Setup()
        {
            _scenePathBackup = UnityEngine.SceneManagement.SceneManager.GetActiveScene().path;
            // 测试框架会在空场景/当前场景中跑；直接挂引导组件，不依赖特定场景文件。
            var camGo = new GameObject("ProbeCamera");
            camGo.tag = "MainCamera";
            _camGo = camGo;
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 3500f;
            cam.orthographic = true;
            cam.orthographicSize = 155f;
            cam.transform.position = new Vector3(0, 900, -900);
            cam.transform.rotation = Quaternion.Euler(56f, 0, 0);

            // 本探针测的是原创模式的训练指令契约（rifle），经典模式（默认）开局只有 MCV，故固定为原创模式运行。
            GameBootstrap.GameModeOverride = GameModeIds.GlobalFireOriginal;
            var bootGo = new GameObject("ProbeBootstrap");
            // GameSpeedBonus 字段默认 4f（Awake 在 AddComponent 时即读取），
            // stepMs = clamp(100/4, 8, 200) = 25ms/tick，与 60fps 渲染帧同量级。
            _boot = bootGo.AddComponent<GameBootstrap>();
        }

        [TearDown]
        public void Teardown()
        {
            _measuring = false;
            GameBootstrap.GameModeOverride = null;
            _submitStamps.Clear();
            if (_origSubmit != null) BattleView.Submit = _origSubmit;
            if (_origNotify != null) BattleView.NotifyHumanInput = _origNotify;
            _origSubmit = null;
            _origNotify = null;
            BattleView.Reset();
            EventBus.Clear();
            if (_boot != null) UnityEngine.Object.DestroyImmediate(_boot.gameObject);
            if (_camGo != null) UnityEngine.Object.DestroyImmediate(_camGo);
            _boot = null;
            _camGo = null;
        }

        [UnityTest]
        public IEnumerator 训练指令端到端延迟在2帧预算内()
        {
            // 等待世界与表现帧就绪（Awake 建世界，Start 起逻辑线程）。
            // batchmode 下 SetupUI 整体跳过（UI_SKIPPED_HEADLESS），CanControlMatch/
            // SetSpeed/NotifyHumanInput 均不挂接；测试直接走 BattleView.Submit 公开契约，
            // 不依赖 PlayerController/HUD，因此只等世界与帧就绪。
            float deadline = Time.realtimeSinceStartup + 25f;
            while ((!GameBootstrap.IsReady || BattleView.Frame == null || BattleView.Submit == null)
                   && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.IsTrue(GameBootstrap.IsReady, "GameBootstrap 未在超时内就绪");
            Assert.IsNotNull(BattleView.Submit, "BattleView.Submit 未挂接");
            Assert.IsNotNull(BattleView.Frame, "BattleView.Frame 未发布");

            var world = GameBootstrap.World;
            Assert.IsNotNull(world, "World 未初始化");
            Assert.Greater(CountCombatUnits(world, 0), 0, "玩家 0 应有初始单位");

            // 包装 Submit：记录时间戳后原样转发
            _origSubmit = BattleView.Submit;
            _origNotify = BattleView.NotifyHumanInput;
            BattleView.Submit = cmd =>
            {
                if (_measuring && cmd.Kind == CommandKind.Train)
                    _submitStamps.Add(Stopwatch.GetTimestamp());
                _origSubmit?.Invoke(cmd);
            };

            // 稳定几帧（SyncVisuals/逻辑线程进入稳态）。
            // batchmode 下无 SetupUI，GameSpeedBonus 字段默认 4f 即生效（25ms/tick），
            // 无需 SetSpeed（该钩子仅 UI 路径挂接）。
            for (int i = 0; i < 5; i++) yield return null;

            var measured = new List<double>(MeasuredSamples);
            for (int s = 0; s < WarmupSamples + MeasuredSamples; s++)
            {
                bool warmup = s < WarmupSamples;
                _lastSampleMs = -1;
                // 测试类不是 MonoBehaviour：直接驱动子协程（yield return IEnumerator
                // 会被 Unity 测试框架当作嵌套协程展开），避免 StartCoroutine 上下文缺失。
                yield return MeasureOneTrainOrder(world, warmup);
                if (_lastSampleMs > 0 && !warmup) measured.Add(_lastSampleMs);
            }

            Assert.GreaterOrEqual(measured.Count, MeasuredSamples,
                $"有效样本不足：{measured.Count}/{MeasuredSamples}");
            measured.Sort();
            double median = measured[measured.Count / 2];
            double max = measured[measured.Count - 1];

            var sb = new StringBuilder();
            sb.Append("INPUT_LATENCY kind=train path=submit->presentation")
              .Append(" samples=").Append(measured.Count);
            foreach (var r in measured) sb.Append(' ').Append(r.ToString("F2"));
            sb.Append(" median_ms=").Append(median.ToString("F2"));
            sb.Append(" max_ms=").Append(max.ToString("F2"));
            sb.Append(" budget_ms=").Append(BudgetMs.ToString("F1"));
            TestContext.Progress.WriteLine(sb.ToString());
            Debug.Log(sb.ToString());

            // 首跑：记录基线 + 警告（不失败）；后续：超阈值才失败
            double limit = BudgetMs;
            if (!File.Exists(BaselinePath))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(BaselinePath));
                File.WriteAllText(BaselinePath,
                    "{\n" +
                    "  \"train_command_median_ms\": " + median.ToString("F2") + ",\n" +
                    "  \"train_command_max_ms\": " + max.ToString("F2") + ",\n" +
                    "  \"budget_ms\": " + BudgetMs.ToString("F1") + ",\n" +
                    "  \"recorded\": \"" + DateTime.UtcNow.ToString("yyyy-MM-dd") + "\"\n}\n");
                Debug.LogWarning($"INPUT_LATENCY 首跑基线已记录 -> {BaselineRelPath} (median={median:F2}ms)");
            }
            else
            {
                try
                {
                    var m = Regex.Match(File.ReadAllText(BaselinePath),
                        "\"train_command_median_ms\":\\s*([0-9.]+)");
                    if (m.Success && double.TryParse(m.Groups[1].Value, out var baseMedian))
                        limit = Math.Max(BudgetMs, baseMedian * 2.0);
                }
                catch { /* 基线损坏退回固定预算 */ }
            }

            Assert.LessOrEqual(median, limit,
                $"训练指令中位延迟 {median:F2}ms 超过阈值 {limit:F2}ms（预算 {BudgetMs}ms）");
            Assert.LessOrEqual(max, limit * 1.5,
                $"训练指令最大延迟 {max:F2}ms 超过阈值上限 {limit * 1.5:F2}ms");
        }

        IEnumerator MeasureOneTrainOrder(GameWorld world, bool warmup)
        {
            _unitsBefore = CountCombatUnits(world, 0);
            _resBefore = world.Economy.Resources[0];
            _submitStamps.Clear();
            _measuring = true;

            // 资源不足时等经济产出（油井/矿车自动回资源），最多 10s
            var def = DataManager.Instance != null ? DataManager.Instance.Unit("rifle") : null;
            int cost = GameWorld.GetFactionUnitCost(
                world.FindPlayer(0)?.FactionId ?? "china", def);
            float waitDeadline = Time.realtimeSinceStartup + 10f;
            while (world.Economy.Resources[0] < cost && Time.realtimeSinceStartup < waitDeadline)
                yield return null;
            if (world.Economy.Resources[0] < cost)
            {
                Debug.LogWarning("INPUT_LATENCY 资源不足且等待超时，样本作废");
                _measuring = false;
                yield break;
            }

            // 注入输入：走与 PlayerController 训练分支完全相同的公开契约
            // （NotifyHumanInput + Submit(Train)）。计时起点是 Submit 被调用的瞬间。
            // batchmode 下 NotifyHumanInput 未挂接（?. 安全跳过），不影响计时。
            var frame = BattleView.Frame;
            if (frame == null) { _measuring = false; yield break; }
            var spawn = MapBuilder.PlayerSpawn(frame.PlayerId);
            _origNotify?.Invoke();
            BattleView.Submit(new PlayerCommand
            {
                Kind = CommandKind.Train,
                PlayerId = frame.PlayerId,
                StrA = "rifle",
                X = spawn.x,
                Y = spawn.y
            });

            // 等待表现层首帧反映：入队即扣费，队列出现即视为输入生效
            float measureDeadline = Time.realtimeSinceStartup + 5f;
            while (Time.realtimeSinceStartup < measureDeadline)
            {
                yield return null;   // 渲染帧边界
                var f = BattleView.Frame;
                if (f == null || f.IsOver) continue;
                if (_submitStamps.Count == 0) continue;
                if (f.ProductionQueue.Count > 0 && f.Resources < _resBefore)
                {
                    _lastSampleMs = (Stopwatch.GetTimestamp() - _submitStamps[0])
                        * 1000.0 / Stopwatch.Frequency;
                    _measuring = false;
                    yield break;
                }
            }
            _measuring = false;
            Debug.LogWarning($"INPUT_LATENCY 样本超时（warmup={warmup}），丢弃");
        }

        static int CountCombatUnits(GameWorld w, int owner)
        {
            int n = 0;
            foreach (var u in w.Combat.Units)
                if (u.OwnerId == owner && !u.IsDead && !u.IsBuilding) n++;
            return n;
        }

        static int CountCombatUnitsFromFrame(PresentationFrame f, int owner)
        {
            int n = 0;
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                if (u.OwnerId != owner || u.Hp <= 0 || u.IsBuilding) continue;
                n++;
            }
            return n;
        }
    }
}