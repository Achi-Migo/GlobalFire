using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Units;
using GlobalFire.Economy;
using GlobalFire;
using GlobalFire.UI;
using GlobalFire.Net;
using GlobalFire.Presentation;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 场景入口：在真实渲染环境下启动一局，并驱动可视化单位。
    /// 数据从 Resources 加载（构建产物用）；编辑器下回落 Assets/Data。
    /// </summary>
    public partial class GameBootstrap : MonoBehaviour
    {
        public static GameWorld World { get; private set; }
        public static bool IsReady => World != null;

        /// <summary>联机开局门控是否已开（逻辑线程置位，主线程自检读取）。</summary>
        public static volatile bool NetworkGateOpen;

        public float TimeScaleMultiplier = 1f;
        public bool AutoPlay = true;

        /// <summary>联机模式：None 单机，Host 当主机，Client 加入。</summary>
        public enum NetMode { None, Host, Client }
        [SerializeField] NetMode _netMode = NetMode.None;

        /// <summary>仅 -gfrpctest 时启用：挂 Rpc 自检组件，验证端到端指令收发。</summary>
        bool _rpcSelfTest;
        MoveProbe _moveProbe;

        // 联机指令处理（权威中继 + 全网广播模型）：
        // _netHostValidator 仅 Host 主线程用（校验 inbox 后盖 apply-tick 并广播）；
        // _netScheduler / _netExecutor 两端逻辑线程用（按盖章 tick 应用到本地确定性世界）。
        CommandValidator _netHostValidator;
        CommandScheduler _netScheduler;
        CommandExecutor _netExecutor;
        bool _netGateLogged;

        /// <summary>逻辑线程每步发布的权威 tick 快照，供主线程 Host 校验读，避免跨线程碰 World。</summary>
        volatile int _netTickSnapshot;

        readonly Dictionary<int, Transform> _visuals = new();
        readonly List<(int owner, UnitRuntime unit)> _miners = new();
        Vector2 _refinery0, _refinery1;
        Transform _root;

        // 联机双进程共用 persistentDataPath，按角色分离 trace，避免 Client 启动清空 Host 日志
        static string _traceRoleSuffix = "";
        static string TracePath => Path.Combine(Application.persistentDataPath, $"runtime_trace{_traceRoleSuffix}.log");

        static void Trace(string msg)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TracePath) ?? ".");
                File.AppendAllText(TracePath, $"{DateTime.Now:HH:mm:ss.fff} {msg}\n");
            }
            catch { /* 追踪失败不影响游戏 */ }
            Debug.Log(msg);
        }

        volatile bool _player0AiAssist = true;
        volatile bool _userSetSpeed;
        volatile bool _clearCaptureAssignPending;
        volatile bool _pendingRestart;
        volatile float _simSpeed = 4f;
        int _matchCounter;

        void Awake()
        {
            NetworkGateOpen = false;
            BattleView.Reset();
            // 先确定联机角色后缀，让本进程的 trace 写到独立文件，再清空它
            foreach (var a in Environment.GetCommandLineArgs())
            {
                if (a == "-gfhost") _traceRoleSuffix = ".host";
                if (a == "-gfclient") _traceRoleSuffix = ".client";
            }
            try { File.WriteAllText(TracePath, ""); } catch { }
            // 支持通过命令行环境变量控制（便于自动化截图与慢速观察）
            var args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-pause") AutoPlay = false;
                if (args[i] == "-speed" && float.TryParse(args[i + 1], out var sp))
                {
                    GameSpeedBonus = Mathf.Clamp(sp, 0.5f, 32f);
                    _userSetSpeed = true;
                }
            }
            _simSpeed = GameSpeedBonus;

            for (int i = 0; i < args.Length; i++)
            {
                // 联机参数刻意加 gf 前缀：-host/-client 是 Unity/Fusion Multi-Peer 的
                // 内置保留参数（会被引擎拦截并要求 <slave_index> <ip:port>），直接用会冲突。
                if (args[i] == "-gfhost") _netMode = NetMode.Host;
                if (args[i] == "-gfclient") _netMode = NetMode.Client;
                if (args[i] == "-gfrpctest") _rpcSelfTest = true;
            }

            if (_netMode != NetMode.None && Array.IndexOf(args, "-gfmovetest") >= 0)
            {
                Application.runInBackground = true;
                _moveProbe = new MoveProbe();
                GameSpeedBonus = 1f;
                _simSpeed = 1f;
            }
            Trace($"BOOTSTRAP_AWAKE autoplay={AutoPlay} speed={GameSpeedBonus} net={_netMode}");
            Application.targetFrameRate = 60;

            var data = DataManager.Boot(null, useResources: true);
            Trace($"DATA_LOADED loaded={data.IsLoaded} units={data.Units.Count} factions={data.Factions.Count} cards={data.Cards.Count} errors={data.LoadErrors.Count}");
            if (!data.IsLoaded)
            {
                Debug.LogError("数据加载失败: " + string.Join("\n", data.LoadErrors));
                return;
            }

            World = new GameWorld(data, 20261211);
            World.AddPlayer(0, "china", "PlayerA", isAi: _moveProbe == null);
            World.AddPlayer(1, "italy", "PlayerB", isAi: _moveProbe == null);

            if (_moveProbe != null) _moveProbe.Spawn(World);
            else SetupStandardWorld();

            ConfigureCapture(args);
            _root = new GameObject("Units").transform;
            if (!_legacy) _pool = _root.gameObject.AddComponent<UnitPool>();

            // 先订阅再补建：开局单位的 Spawn 发生在订阅之前，
            // 若不补建则画面上看不到任何单位。
            PublishFrame();
            BattleView.Frame = _exchange.Read();
            BattleView.Submit = SubmitIntent;
            EventBus.Subscribe<StructureCaptured>(OnCaptured);
            EventBus.Subscribe<GameEnded>(OnEnded);

            int rebuilt = 0;
            foreach (var u in World.Combat.Units)
            {
                if (u.IsDead) continue;
                if (_visuals.ContainsKey(u.Id)) continue;
                CreateVisual(u.Id, u.DefId, u.OwnerId);
                rebuilt++;
            }

            Trace($"WORLD_READY units={World.Combat.Units.Count} points={World.Economy.Points.Count} visuals={rebuilt}");
        }

        void SetupStandardWorld()
        {
            // 建立地图点位，同时启用确定性栅格寻路（绕开障碍）
            MapBuilder.BuildWithNav(World, out _);
            Trace($"NAV_READY blocked={World.Nav.BlockedCells} walkable={World.Nav.WalkableCells}");

            World.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            World.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            // 每方 2 辆矿车保证经济闭环
            _miners.Clear();
            var rig = World.Economy.FindPoint(StructureKind.OilRig);
            for (int p = 0; p < 2; p++)
            {
                var spawn = MapBuilder.PlayerSpawn(p);
                for (int i = 0; i < 2; i++)
                {
                    // 矿车横向排开，间距 40，避免视觉重叠
                    var offset = new Vector2(i * 40f - 20f, 0f);
                    var m = World.Combat.Spawn("miner", p, spawn + offset);
                    if (m != null) _miners.Add((p, m));
                }
            }

            // 初始部队：每方 8 个战斗单位（+2 矿车=10 单位），网格展开，间距 60。
            // 用 Combat.Spawn 直接生成而非 TrainUnit：后者有资源门（TrySpend），
            // 开局资金买不起 8 个会静默失败，导致每方不足 10 单位、破坏 M1 的确定性。
            // 初始兵力属于场景初始化（矿车也是 Spawn 的），不走玩家经济。
            const int initialCombatPerSide = 8;
            for (int i = 0; i < initialCombatPerSide; i++)
            {
                var ox = (i - (initialCombatPerSide - 1) / 2f) * 60f;
                var oy = 60f;
                var defId = i % 2 == 0 ? "tank" : "rifle";
                World.Combat.Spawn(defId, 0, MapBuilder.PlayerSpawn(0) + new Vector2(ox, oy));
                World.Combat.Spawn(defId, 1, MapBuilder.PlayerSpawn(1) + new Vector2(-ox, -oy));
            }

            _refinery0 = MapBuilder.PlayerSpawn(0);
            _refinery1 = MapBuilder.PlayerSpawn(1);

            // 给部队前压指令（不含矿车）
            foreach (var u in World.Combat.Units)
            {
                if (u.IsBuilding || u.DefId == "miner") continue;
                u.HasMoveOrder = true;
                u.MoveTarget = u.OwnerId == 0 ? new Vector2(0, 200) : new Vector2(0, -200);
            }
        }

        readonly FrameExchange _exchange = new();
        readonly System.Collections.Concurrent.ConcurrentQueue<PlayerCommand> _local = new();
        readonly List<int> _removed = new();
        readonly HashSet<int> _seen = new();
        void PublishFrame() => _exchange.Publish(World, _netMode == NetMode.Client ? 1 : 0);
        void SubmitIntent(PlayerCommand cmd)
        {
            if (BattleView.Frame.IsOver) return;
            cmd.PlayerId = BattleView.Frame.PlayerId;
            if (_netMode != NetMode.None)
            {
                if (NetworkGateOpen && CommandRelay.IsActive && NetworkReady()) CommandRelay.Instance.SendCommand(cmd);
                return;
            }
            if (_local.Count < 128) _local.Enqueue(cmd);
        }
        void ProcessLocal()
        {
            if (_local.IsEmpty) return;
            _netExecutor ??= new CommandExecutor(World);
            while (_local.TryDequeue(out var cmd))
            {
                int before = World.Economy.Resources[0];
                if (_netExecutor.Execute(cmd))
                    Trace($"VISUAL_ACTION kind={cmd.Kind.ToString().ToLowerInvariant()} before={before} after={World.Economy.Resources[0]}");
            }
            PublishFrame();
        }

        void OnCaptured(StructureCaptured e)
        {
            Trace($"CAPTURED structure={e.StructureId} kind={e.Kind} owner={e.OwnerId}");
        }

        void OnEnded(GameEnded e)
        {
            Trace($"GAME_ENDED winner={e.WinnerId} reason={e.Reason} score={e.FinalScore} tick={World.Tick}");
        }

        void CreateVisual(int id, string defId, int ownerId)
        {
            if (_pool != null)
            {
                _visuals[id] = _pool.Rent(id, defId, ownerId);
                return;
            }
            var go = new GameObject($"{defId}#{id}");
            go.transform.SetParent(_root, false);

            var def = World.Data.Unit(defId);
            // 视觉尺寸：地图跨度 2048，单位需足够大才能在俯瞰视角下辨识
            float scale = defId switch
            {
                "hq" => 48f,
                "oilrig" => 36f,
                "beacon" => 28f,
                "bunker" => 26f,
                "tank" => 18f,
                "miner" => 14f,
                "sniper" => 12f,
                _ => 12f
            };

            var cube = GameObject.CreatePrimitive(
                def.DefArmorIsBuilding() ? PrimitiveType.Cube : PrimitiveType.Capsule);
            cube.transform.SetParent(go.transform, false);
            cube.transform.localScale = Vector3.one * scale;

            var rend = cube.GetComponent<Renderer>();
            // 只用 URP Lit（文档红线：禁止 HDRP 专属 API）
            var urpLit = Shader.Find("Universal Render Pipeline/Lit");
            var mat = new Material(urpLit != null ? urpLit : Shader.Find("Sprites/Default"));
            var tint = ownerId == 0 ? new Color(0.2f, 0.55f, 1f)
                     : ownerId == 1 ? new Color(1f, 0.35f, 0.25f)
                     : new Color(0.6f, 0.6f, 0.55f);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", tint);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", tint);
            rend.material = mat;

            _visuals[id] = go.transform;
        }

        int _frames;

        void Start()
        {
            Trace($"LIFECYCLE_START enabled={enabled} activeInHierarchy={gameObject.activeInHierarchy} isReady={IsReady}");
            if (World == null) return;

            if (_moveProbe == null)
            {
                SetupUI();
                if (!_legacy)
                {
                    gameObject.AddComponent<TerrainView>();
                    gameObject.AddComponent<BattleFeedback>();
                    if (_scene != null) StartCoroutine(VisualRun());
                }
                StartLogicThread();
            }
            else SyncVisuals();

            // 联机模式：启动 Photon Runner
            if (_netMode != NetMode.None) StartNetworking();
        }

        /// <summary>启动 Photon 联机。</summary>
        void StartNetworking()
        {
            var go = new GameObject("PhotonTransport");
            var transport = go.AddComponent<GlobalFire.Net.PhotonTransport>();

            if (_netMode == NetMode.Host)
            {
                Trace("NET_START mode=Host");
                transport.StartHost();
            }
            else
            {
                Trace("NET_START mode=Client");
                transport.StartClient();
            }

            if (_rpcSelfTest || _moveProbe != null)
            {
                var test = new GameObject("NetRpcSelfTest").AddComponent<NetRpcSelfTest>();
                test.MoveOnly = _moveProbe != null;
                Trace(test.MoveOnly ? "MOVE_SELFTEST armed hz=10 perSide=10" : "RPC_SELFTEST armed");
            }
        }

        /// <summary>
        /// 挂载 HUD 与玩家输入。
        ///
        /// 无头环境（-batchmode / CI）下跳过，因为 IMGUI 与 Input 在无显示时
        /// 既不能工作也容易产生日志噪音；逻辑与测试不受影响。
        /// </summary>
        void SetupUI()
        {
            if (Application.isBatchMode)
            {
                Trace("UI_SKIPPED_HEADLESS batchmode=true");
                return;
            }

            var cam = Camera.main;
            if (cam == null)
                Trace("UI_WARN 未找到主相机，HUD 仍会渲染但无法拾取");
            else
            {
                // 相机控制器：WASD 平移、滚轮缩放、空格回中
                if (cam.GetComponent<RtsCamera>() == null)
                    cam.gameObject.AddComponent<RtsCamera>();
                _cameraRig=cam.GetComponent<RtsCamera>();
            }

            var hudGo = new GameObject("HUD");
            var hud = hudGo.AddComponent<HudRenderer>();
            _hud = hud;

            var inputGo = new GameObject("PlayerController");
            var pc = inputGo.AddComponent<PlayerController>();
            pc.Cam = cam;

            _player = pc;

            if (_netMode == NetMode.None && _scene == null)
            {
                BattleView.CanControlMatch = true;
                BattleView.IsPaused = !AutoPlay;
                BattleView.SimSpeed = _simSpeed;
                BattleView.AiAssist = _player0AiAssist;
                BattleView.SoundEnabled = !BattleFeedback.MuteSounds;
                BattleView.TogglePause = TogglePause;
                BattleView.SetSpeed = SetSimSpeed;
                BattleView.ToggleAiAssist = ToggleAiAssist;
                BattleView.ToggleSound = ToggleSound;
                BattleView.RestartMatch = RequestRestart;
                BattleView.NotifyHumanInput = OnHumanInput;
            }
            Trace("UI_READY hud=true controller=true camera=" + (cam != null));
        }
        PlayerController _player;

        void OnHumanInput()
        {
            if (_netMode != NetMode.None || _scene != null || Application.isBatchMode) return;
            if (_player0AiAssist)
            {
                _player0AiAssist = false;
                _clearCaptureAssignPending = true;
                BattleView.AiAssist = false;
                if (!_userSetSpeed)
                {
                    _simSpeed = 1f;
                    GameSpeedBonus = 1f;
                    BattleView.SimSpeed = 1f;
                }
                BattleView.PushNotice("指挥权已手动接管（1x 战术速率）");
            }
        }

        void TogglePause()
        {
            if (_netMode != NetMode.None || _scene != null) return;
            AutoPlay = !AutoPlay;
            BattleView.IsPaused = !AutoPlay;
            BattleView.PushNotice(AutoPlay ? "战局继续推进" : "战局已暂停");
        }

        void SetSimSpeed(float speed)
        {
            if (_netMode != NetMode.None || _scene != null) return;
            _userSetSpeed = true;
            _simSpeed = Mathf.Clamp(speed, 0.5f, 16f);
            GameSpeedBonus = _simSpeed;
            BattleView.SimSpeed = _simSpeed;
        }

        void ToggleAiAssist()
        {
            if (_netMode != NetMode.None || _scene != null) return;
            _player0AiAssist = !_player0AiAssist;
            if (!_player0AiAssist) _clearCaptureAssignPending = true;
            BattleView.AiAssist = _player0AiAssist;
            BattleView.PushNotice(_player0AiAssist ? "已开启 AI 辅助托管" : "已切换为纯手动指挥");
        }

        void ToggleSound()
        {
            BattleFeedback.MuteSounds = !BattleFeedback.MuteSounds;
            BattleView.SoundEnabled = !BattleFeedback.MuteSounds;
        }

        void RequestRestart()
        {
            if (_netMode != NetMode.None || _scene != null) return;
            _pendingRestart = true;
        }

        void RestartSinglePlayerMatch()
        {
            _pendingRestart = false;
            _logicRun = false;
            _logicThread?.Join(1000);
            while (_local.TryDequeue(out _)) { }
            _captureAssign.Clear();
            _clearCaptureAssignPending = false;
            _miners.Clear();
            _netExecutor = null;

            foreach (var pair in _visuals)
            {
                if (!pair.Value) continue;
                if (_pool != null) _pool.Release(pair.Value);
                else Destroy(pair.Value.gameObject);
            }
            _visuals.Clear();

            UnitRuntime.ResetIds();
            _matchCounter++;
            var data = DataManager.Instance ?? DataManager.Boot(null, useResources: true);
            World = new GameWorld(data, 20261211UL + (ulong)_matchCounter);
            World.AddPlayer(0, "china", "PlayerA", isAi: false);
            World.AddPlayer(1, "italy", "PlayerB", isAi: true);
            SetupStandardWorld();

            foreach (var u in World.Combat.Units)
                if (!u.IsDead) CreateVisual(u.Id, u.DefId, u.OwnerId);

            BattleView.SelectedId = -1;
            BattleView.SelectedIds.Clear();
            BattleView.PendingCardId = null;
            BattleView.Notices.Clear();

            AutoPlay = true;
            _player0AiAssist = false;
            _userSetSpeed = true;
            _simSpeed = 1f;
            GameSpeedBonus = 1f;
            BattleView.IsPaused = false;
            BattleView.AiAssist = false;
            BattleView.SimSpeed = 1f;

            PublishFrame();
            BattleView.Frame = _exchange.Read();
            _cameraRig?.Home();
            BattleView.PushNotice("新战局已展开，请指挥官部署");
            StartLogicThread();
            Trace($"WORLD_RESTARTED match={_matchCounter} units={World.Combat.Units.Count}");
        }

        /// <summary>
        /// 简化占点 AI：每方在有敌人接战时优先作战；否则派员去占最近的未占领信标。
        /// 目的：让信标计分与胜利条件在冒烟中真实跑通。
        /// </summary>
        readonly Dictionary<int, int> _captureAssign = new();   // unitId -> beaconId

        void SugarRushAI()
        {
            if (_clearCaptureAssignPending)
            {
                _captureAssign.Clear();
                _clearCaptureAssignPending = false;
            }
            for (int owner = 0; owner < 2; owner++)
            {
                if (owner == 0 && !_player0AiAssist) continue;
                CapturePoint best = null;
                float bestDist = float.MaxValue;
                foreach (var p in World.Economy.Points)
                {
                    if (p.Destroyed || p.Kind != StructureKind.Beacon) continue;
                    if (p.OwnerId == owner) continue;
                    float minD = float.MaxValue;
                    foreach (var u in World.Combat.Units)
                    {
                        if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;
                        var d = (u.Position - p.Position).magnitude;
                        if (d < minD) minD = d;
                    }
                    if (minD < bestDist) { bestDist = minD; best = p; }
                }
                if (best == null) continue;

                // 派最近的两个非建筑单位前往
                int assigned = 0;
                foreach (var u in World.Combat.Units)
                {
                    if (assigned >= 2) break;
                    if (u.IsDead || u.OwnerId != owner || u.IsBuilding || u.DefId == "miner") continue;
                    // 已在派往同一信标的单位不重复派发，避免每 tick 重置
                    if (_captureAssign.TryGetValue(u.Id, out var assignedId) && assignedId == best.Id)
                    {
                        assigned++;
                        continue;
                    }

                    u.TargetUnitId = -1;                    // 优先占点，解除交战
                    u.HasMoveOrder = true;
                    u.MoveTarget = best.Position;
                    _captureAssign[u.Id] = best.Id;
                    assigned++;
                }
            }
        }

        Thread _logicThread;
        volatile bool _logicRun;

        /// <summary>
        /// 逻辑推进放在独立线程：与渲染完全解耦，
        /// 渲染线程卡在着色器编译时逻辑仍按固定步长推进（确定性要求）。
        /// </summary>
        void StartLogicThread()
        {
            _logicRun = true;
            _logicThread = new Thread(LogicLoop)
            {
                IsBackground = true,
                Name = "GlobalFireLogic"
            };
            _logicThread.Start();
        }

        void LogicLoop()
        {
            int n = 0;
            while (_logicRun)
            {
                int stepMs = _netMode != NetMode.None
                    ? 8
                    : Mathf.Clamp(Mathf.RoundToInt(100f / Mathf.Max(0.5f, _simSpeed)), 8, 200);
                try
                {
                    if (World == null || World.IsOver) { Thread.Sleep(20); continue; }

                    // 联机门控：网络未就绪前不推进本地模拟。
                    // 否则 12x 加速会在 Photon 连入、relay 生成前就把一局打完。
                    // Host 等 relay 激活且 2 名玩家到齐；Client 等 relay 激活即可。
                    if (_netMode != NetMode.None && !NetworkReady())
                    {
                        Thread.Sleep(50);
                        continue;
                    }
                    if (_netMode != NetMode.None && !_netGateLogged)
                    {
                        _netGateLogged = true;
                        NetworkGateOpen = true;
                        Trace($"NET_GATE_OPEN mode={_netMode} players={CommandRelay.Instance?.ConnectedPlayers ?? 0}");
                    }

                    // AutoPlay=false 时冻结逻辑，便于观察开局布阵与截图
                    ProcessLocal();
                    if (!AutoPlay) { Thread.Sleep(50); continue; }

                    // 矿车状态机（包含玩家新造矿车，在逻辑步推进之前更新）
                    var rigPoint = World.Economy.FindPoint(StructureKind.OilRig);
                    if (rigPoint != null)
                    {
                        var units = World.Combat.Units;
                        for (int i = 0; i < units.Count; i++)
                        {
                            var u = units[i];
                            if (u.IsDead || u.DefId != "miner") continue;
                            World.UpdateMiner(u, rigPoint, u.OwnerId == 0 ? _refinery0 : _refinery1);
                        }
                    }

                    if (n % 20 == 0) SugarRushAI();   // 每 0.5 秒派兵一次
                    _netTickSnapshot = World.Tick;     // 供主线程 Host 校验读的权威 tick
                    PumpNetworkCommands();             // 两端：应用已确认指令到本地确定性世界
                    World.Step();
                    PublishFrame();
                    n++;
                    if (n == 1) Trace($"LOGIC_THREAD_START tick={World.Tick}");
                    if (n % 400 == 0)
                    {
                        var rig2 = World.Economy.FindPoint(StructureKind.OilRig);
                        int aliveMiners = 0, totalMiners = 0;
                        foreach (var u in World.Combat.Units)
                        {
                            if (u.DefId != "miner") continue;
                            totalMiners++;
                            if (!u.IsDead) aliveMiners++;
                        }
                        Trace($"ECON rigOwner={rig2?.OwnerId} minersAlive={aliveMiners}/{totalMiners}");
                    }
                    if (n % 200 == 0)
                        Trace($"TICK tick={World.Tick} t={World.Time:F1}s alive={World.Combat.CountAlive(0)}v{World.Combat.CountAlive(1)} res0={World.Economy.Resources[0]}");
                }
                catch (Exception e)
                {
                    Trace($"LOGIC_THREAD_ERROR {e.GetType().Name}: {e.Message}");
                    _logicRun = false;
                }
                Thread.Sleep(stepMs);
            }
        }

        /// <summary>
        /// 消费 CommandRelay 收到的联机指令（仅 Host 生效）。
        /// Client 端 relay 没有 StateAuthority、inbox 为空，直接返回。
        /// 在逻辑线程每个 World.Step() 前调用：先校验（防作弊/越界/超频），
        /// 再由 CommandExecutor 应用到权威 GameWorld。
        /// </summary>
        /// <summary>
        /// 联机开局门控：relay 已生成；Host 还需 2 名玩家到齐才开模拟。
        /// 所有读取都走缓存的普通字段/volatile，避免逻辑线程直接访问 Fusion 对象。
        /// </summary>
        bool NetworkReady()
        {
            if (!CommandRelay.IsActive) return false;
            var relay = CommandRelay.Instance;
            if (relay == null) return false;

            if (_netMode == NetMode.Host)
                return relay.IsHost && relay.ConnectedPlayers >= 2;
            return !relay.IsHost;
        }

        /// <summary>
        /// Host 主线程：取出待校验指令，轻量校验后广播全网。
        /// 在 Unity 主线程（Update）调用，保证 Fusion Rpc 发送不跨线程。
        /// 资源/UnitCap/越权等硬门由两端逻辑线程的 CommandExecutor 确定性兜底。
        /// </summary>
        void ProcessHostInbox()
        {
            if (!CommandRelay.IsActive) return;
            var relay = CommandRelay.Instance;
            if (relay == null || !relay.IsHost) return;

            // Fusion may split the one-shot Move submission across frames. Stamp it as one batch.
            if (_moveProbe != null && relay.InboxCount < NetRpcSelfTest.MoveCommands) return;
            var inbox = relay.DrainInbox();
            if (inbox == null || inbox.Count == 0) return;

            _netHostValidator ??= new CommandValidator();
            int batchTick = _netTickSnapshot;
            int applyTick = batchTick + CommandScheduler.ApplyDelayTicks;
            int accepted = 0, rejected = 0;
            for (int i = 0; i < inbox.Count; i++)
            {
                var cmd = inbox[i];   // 结构体副本，可安全改写

                // 校验用客户端自报的原始 tick（现在普遍是 0），必须在盖章之前，
                // 否则会被「指令来自未来 tick」规则误杀。
                var err = _moveProbe != null && cmd.Kind != CommandKind.Move
                    ? "move_only" : _netHostValidator.Validate(cmd, batchTick);
                if (err != null)
                {
                    rejected++;
                    Trace($"NET_CMD_REJECT {err}");
                    continue;
                }

                // M3-2 盖章：把执行 tick 统一改写成「当前权威 tick + 固定缓冲」。
                // 两端都等本地 tick 追上这个值才执行，消除「Host tick35 / Client tick6
                // 应用同一条指令」的异步错位。
                cmd.Tick = applyTick;

                relay.Broadcast(cmd);   // 权威指令广播给全网（含 Host 自己）
                accepted++;
            }
            _netHostValidator.PruneBefore(batchTick);
            if (accepted > 0 || rejected > 0)
                Trace($"NET_HOST_ACCEPT accepted={accepted} rejected={rejected} tick={batchTick}");
        }

        /// <summary>
        /// 两端逻辑线程：把 Host 已确认并广播的指令按权威 apply-tick 执行。
        /// 指令到达后先进调度器，只有本地 World.Tick 追上盖章 tick 时才真正应用，
        /// 保证两端由同一个逻辑帧、同一顺序生效（M3-2 tick 对齐）。
        /// 在逻辑线程每个 World.Step() 前调用。
        /// </summary>
        void PumpNetworkCommands()
        {
            if (!CommandRelay.IsActive) return;
            var relay = CommandRelay.Instance;
            if (relay == null) return;

            _netScheduler ??= new CommandScheduler();

            var confirmed = relay.DrainConfirmed();
            if (confirmed != null && confirmed.Count > 0)
                _netScheduler.EnqueueRange(confirmed);

            if (_netScheduler.PendingCount == 0) return;

            _netExecutor ??= new CommandExecutor(World);

            // Executor 内含资源门(TrySpend)、UnitCap、Move 越权保护，两端确定性判定
            var (applied, rejected, late) = _netScheduler.ExecuteDue(World, _netExecutor);
            if (applied > 0 || rejected > 0 || late > 0)
            {
                Trace($"NET_CMD_APPLIED applied={applied} rejected={rejected} late={late} tick={World.Tick}" +
                      (_moveProbe != null ? " kind=Move" : ""));
                _moveProbe?.RecordApplied(World.Tick, applied, rejected, late);
            }
        }



        void Update()
        {
            if (World == null) return;
            if (_pendingRestart)
            {
                RestartSinglePlayerMatch();
                return;
            }

            if (_moveProbe != null)
            {
                if (!NetworkReady()) return;
                if (!NetworkGateOpen)
                {
                    NetworkGateOpen = true;
                    Trace($"NET_GATE_OPEN mode={_netMode} players={CommandRelay.Instance.ConnectedPlayers}");
                }
                _netTickSnapshot = World.Tick;
                ProcessHostInbox();
                _moveProbe.Update(World, CommandRelay.Instance, _visuals, PumpNetworkCommands);
                return;
            }

            // Host 在主线程处理待校验指令并广播（Fusion Rpc 发送须在主线程）
            if (_netMode != NetMode.None) ProcessHostInbox();

            SyncVisuals();   // 仅同步表现，不推进逻辑

        }
        [Range(0.5f, 16f)] public float GameSpeedBonus = 4f;
        void SyncVisuals()
        {
            var frame = BattleView.Frame = _exchange.Read();
            _seen.Clear();
            for(int i=0;i<frame.Units.Count;i++)
            {
                var u=frame.Units[i];
                _seen.Add(u.Id);
                if(!_visuals.TryGetValue(u.Id,out var t) || t==null)
                {
                    CreateVisual(u.Id,u.DefId,u.OwnerId);
                    t=_visuals[u.Id];
                }
                t.position=new Vector3(u.Position.x,0.5f,u.Position.y);
                if(!u.IsBuilding && u.Velocity.sqrMagnitude>0.0001f)
                    t.rotation=Quaternion.LookRotation(new Vector3(u.Velocity.x,0,u.Velocity.y));
            }
            _removed.Clear();
            foreach(var pair in _visuals) if(!_seen.Contains(pair.Key)) _removed.Add(pair.Key);
            foreach(int id in _removed)
            {
                if(_pool!=null) _pool.Release(_visuals[id]);
                else Destroy(_visuals[id].gameObject);
                _visuals.Remove(id);
            }
        }

        void OnDestroy()
        {
            _logicRun = false;
            _logicThread?.Join(1000);
            BattleView.Reset();
            EventBus.Unsubscribe<StructureCaptured>(OnCaptured);
            EventBus.Unsubscribe<GameEnded>(OnEnded);
        }
    }

    static class UnitDefExtensions
    {
        public static bool DefArmorIsBuilding(this GlobalFire.Core.UnitDef d) =>
            d.armor == "building";
    }
}
