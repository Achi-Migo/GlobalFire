using System;
using System.Collections.Concurrent;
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
    /// 场景装配与主生命周期入口：协调数据加载、确定性逻辑线程、网络桥接与表现层同步。
    /// 逻辑推进、遭遇战 AI 与 Photon 桥接已分别拆至 Match/SkirmishAiDirector/NetworkMatchBridge。
    /// </summary>
    public partial class GameBootstrap : MonoBehaviour
    {
        public static GameWorld World { get; private set; }
        public static bool IsReady => World != null;
        public static volatile bool NetworkGateOpen;

        public float TimeScaleMultiplier = 1f;
        public bool AutoPlay = true;

        public enum NetMode { None, Host, Client }
        [SerializeField] NetMode _netMode = NetMode.None;
        [Range(0.5f, 16f)] public float GameSpeedBonus = 4f;

        bool _rpcSelfTest;
        MoveProbe _moveProbe;
        bool _netGateLogged;
        volatile int _netTickSnapshot;

        readonly SkirmishAiDirector _ai = new();
        readonly NetworkMatchBridge _net = new();
        readonly FrameExchange _exchange = new();
        readonly ConcurrentQueue<PlayerCommand> _local = new();
        readonly Dictionary<int, Transform> _visuals = new();
        readonly List<(int owner, UnitRuntime unit)> _miners = new();
        readonly List<int> _removed = new();
        readonly HashSet<int> _seen = new();

        Vector2 _refinery0, _refinery1;
        Transform _root;
        PlayerController _player;

        volatile bool _player0AiAssist = true;
        volatile bool _pureHuman10Hz;
        volatile bool _userSetSpeed;
        volatile bool _clearCaptureAssignPending;
        volatile bool _pendingRestart;
        volatile float _simSpeed = 4f;

        int _matchCounter;
        string _sessionName = "GlobalFireMatch";
        string _localFactionId = "china";
        bool _hasPendingReconfig;
        NetMode _pendingNetMode;
        string _pendingSession;
        string _pendingFaction;
        bool _pendingPureHuman;

        Thread _logicThread;
        volatile bool _logicRun;

        static string _traceRoleSuffix = "";
        static string TracePath => Path.Combine(Application.persistentDataPath, $"runtime_trace{_traceRoleSuffix}.log");

        static void Trace(string msg)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(TracePath) ?? ".");
                File.AppendAllText(TracePath, $"{DateTime.Now:HH:mm:ss.fff} {msg}\n");
            }
            catch { }
            Debug.Log(msg);
        }

        void Awake()
        {
            NetworkGateOpen = false;
            BattleView.Reset();

            var args = Environment.GetCommandLineArgs();
            foreach (var a in args)
            {
                if (a == "-gfhost") _traceRoleSuffix = ".host";
                if (a == "-gfclient") _traceRoleSuffix = ".client";
            }
            try { File.WriteAllText(TracePath, ""); } catch { }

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
                if (args[i] == "-gfhost") _netMode = NetMode.Host;
                if (args[i] == "-gfclient") _netMode = NetMode.Client;
                if (args[i] == "-gfrpctest") _rpcSelfTest = true;
            }

            _sessionName = Environment.GetEnvironmentVariable("GF_SESSION")?.Trim();
            if (string.IsNullOrEmpty(_sessionName)) _sessionName = "GlobalFireMatch";

            if (_netMode != NetMode.None && Array.IndexOf(args, "-gfmovetest") >= 0)
            {
                Application.runInBackground = true;
                _moveProbe = new MoveProbe();
                GameSpeedBonus = 1f;
                _simSpeed = 1f;
            }
            else if (_netMode != NetMode.None && !_rpcSelfTest)
            {
                // 正式真人联机局默认采用 10Hz 纯手操，严禁托管 AI 抢操作
                _pureHuman10Hz = true;
                _player0AiAssist = false;
                GameSpeedBonus = 1f;
                _simSpeed = 1f;
            }

            Trace($"BOOTSTRAP_AWAKE autoplay={AutoPlay} speed={GameSpeedBonus} net={_netMode}");
            Application.targetFrameRate = 60;

            var data = DataManager.Boot(null, useResources: true);
            Trace($"DATA_LOADED loaded={data.IsLoaded} units={data.Units.Count} factions={data.Factions.Count} cards={data.Cards.Count} errors={data.LoadErrors.Count}");
            if (!data.IsLoaded)
            {
                Debug.LogError("Data load failed: " + string.Join("\n", data.LoadErrors));
                return;
            }
            Loc.Init();

            CreateWorldInstance(data, 20261211UL);
            ConfigureCapture(args);
            _root = new GameObject("Units").transform;
            if (!_legacy) _pool = _root.gameObject.AddComponent<UnitPool>();

            PublishFrame();
            BattleView.Frame = _exchange.Read();
            BattleView.Submit = SubmitIntent;
            EventBus.Subscribe<StructureCaptured>(OnCaptured);
            EventBus.Subscribe<GameEnded>(OnEnded);

            int rebuilt = RebuildAllVisuals();
            Trace($"WORLD_READY units={World.Combat.Units.Count} points={World.Economy.Points.Count} visuals={rebuilt}");
        }

        void CreateWorldInstance(DataManager data, ulong seed)
        {
            World = new GameWorld(data, seed);
            bool p0Ai = _moveProbe == null && _netMode == NetMode.None && _player0AiAssist;
            bool p1Ai = _moveProbe == null && _netMode == NetMode.None;
            string f0 = _netMode == NetMode.Client ? "china" : _localFactionId;
            string f1 = _netMode == NetMode.Client ? _localFactionId : "italy";
            World.AddPlayer(0, f0, "PlayerA", isAi: p0Ai);
            World.AddPlayer(1, f1, "PlayerB", isAi: p1Ai);

            if (_moveProbe != null) _moveProbe.Spawn(World);
            else SetupStandardWorld();
        }

        int RebuildAllVisuals()
        {
            int rebuilt = 0;
            foreach (var u in World.Combat.Units)
            {
                if (u.IsDead || _visuals.ContainsKey(u.Id)) continue;
                CreateVisual(u.Id, u.DefId, u.OwnerId);
                rebuilt++;
            }
            return rebuilt;
        }

        void SetupStandardWorld()
        {
            MapBuilder.BuildWithNav(World, out _);
            Trace($"NAV_READY blocked={World.Nav.BlockedCells} walkable={World.Nav.WalkableCells}");

            World.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            World.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            _miners.Clear();
            for (int p = 0; p < 2; p++)
            {
                var spawn = MapBuilder.PlayerSpawn(p);
                for (int i = 0; i < 2; i++)
                {
                    var offset = new Vector2(i * 40f - 20f, 0f);
                    var m = World.Combat.Spawn("miner", p, spawn + offset);
                    if (m != null) _miners.Add((p, m));
                }
            }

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

            if (!_pureHuman10Hz)
            {
                foreach (var u in World.Combat.Units)
                {
                    if (u.IsBuilding || u.DefId == "miner") continue;
                    u.HasMoveOrder = true;
                    u.MoveTarget = u.OwnerId == 0 ? new Vector2(0, 200) : new Vector2(0, -200);
                }
            }
        }

        void PublishFrame() => _exchange.Publish(World, _netMode == NetMode.Client ? 1 : 0);

        void SubmitIntent(PlayerCommand cmd)
        {
            if (BattleView.Frame.IsOver) return;
            cmd.PlayerId = BattleView.Frame.PlayerId;
            if (_netMode != NetMode.None)
            {
                if (NetworkGateOpen && CommandRelay.IsActive && NetworkMatchBridge.NetworkReady(_netMode))
                    CommandRelay.Instance.SendCommand(cmd);
                return;
            }
            if (_local.Count < 128) _local.Enqueue(cmd);
        }

        void ProcessLocal()
        {
            if (_local.IsEmpty) return;
            var exec = new CommandExecutor(World);
            while (_local.TryDequeue(out var cmd))
            {
                int before = World.Economy.Resources[cmd.PlayerId];
                if (exec.Execute(cmd))
                    Trace($"VISUAL_ACTION kind={cmd.Kind.ToString().ToLowerInvariant()} before={before} after={World.Economy.Resources[cmd.PlayerId]}");
            }
            PublishFrame();
        }

        void OnCaptured(StructureCaptured e) =>
            Trace($"CAPTURED structure={e.StructureId} kind={e.Kind} owner={e.OwnerId}");

        void OnEnded(GameEnded e) =>
            Trace($"GAME_ENDED winner={e.WinnerId} reason={e.Reason} score={e.FinalScore} tick={World.Tick}");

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
            float scale = defId switch
            {
                "hq" => 48f, "oilrig" => 36f, "beacon" => 28f, "bunker" => 26f,
                "tank" => 18f, "miner" => 14f, "sniper" => 12f, _ => 12f
            };
            var cube = GameObject.CreatePrimitive(
                def.DefArmorIsBuilding() ? PrimitiveType.Cube : PrimitiveType.Capsule);
            cube.transform.SetParent(go.transform, false);
            cube.transform.localScale = Vector3.one * scale;
            var rend = cube.GetComponent<Renderer>();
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

            if (_netMode != NetMode.None)
                _net.Start(_netMode, _sessionName, _rpcSelfTest, _moveProbe != null, Trace);
        }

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
                if (cam.GetComponent<RtsCamera>() == null)
                    cam.gameObject.AddComponent<RtsCamera>();
                _cameraRig = cam.GetComponent<RtsCamera>();
            }

            var hudGo = new GameObject("HUD");
            _hud = hudGo.AddComponent<HudRenderer>();

            var inputGo = new GameObject("PlayerController");
            _player = inputGo.AddComponent<PlayerController>();
            _player.Cam = cam;

            if (_scene == null)
            {
                BattleView.CanControlMatch = _netMode == NetMode.None;
                BattleView.IsPaused = !AutoPlay;
                BattleView.SimSpeed = _simSpeed;
                BattleView.AiAssist = _player0AiAssist;
                BattleView.SoundEnabled = !BattleFeedback.MuteSounds;
                BattleView.LobbySessionName = _sessionName;
                BattleView.LobbyFactionId = _localFactionId;
                BattleView.LobbyHuman10Hz = _pureHuman10Hz;
                BattleView.LobbyStatusText = _net.StatusSummary(_netMode);
                BattleView.TogglePause = TogglePause;
                BattleView.SetSpeed = SetSimSpeed;
                BattleView.ToggleAiAssist = ToggleAiAssist;
                BattleView.ToggleSound = ToggleSound;
                BattleView.RestartMatch = RequestRestart;
                BattleView.NotifyHumanInput = OnHumanInput;
                BattleView.ApplyLobbyConfig = QueueLobbyReconfig;
            }
            Trace("UI_READY hud=true controller=true camera=" + (cam != null));
        }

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
                BattleView.PushNotice(Loc.Get("notice.manual_takeover"));
            }
        }

        void TogglePause()
        {
            if (_netMode != NetMode.None || _scene != null) return;
            AutoPlay = !AutoPlay;
            BattleView.IsPaused = !AutoPlay;
            BattleView.PushNotice(Loc.Get(AutoPlay ? "notice.match_resumed" : "notice.match_paused"));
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
            BattleView.PushNotice(Loc.Get(_player0AiAssist ? "notice.ai_assist_on" : "notice.manual_mode_on"));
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

        void QueueLobbyReconfig(int modeChoice, string sessionName, string factionId, bool pureHuman10Hz)
        {
            if (_scene != null) return;
            _pendingNetMode = modeChoice == 1 ? NetMode.Host : modeChoice == 2 ? NetMode.Client : NetMode.None;
            _pendingSession = string.IsNullOrWhiteSpace(sessionName) ? "GlobalFireMatch" : sessionName.Trim();
            _pendingFaction = string.IsNullOrWhiteSpace(factionId) ? "china" : factionId;
            _pendingPureHuman = pureHuman10Hz;
            _hasPendingReconfig = true;
        }

        void ApplyPendingLobbyReconfig()
        {
            _hasPendingReconfig = false;
            _logicRun = false;
            _logicThread?.Join(1000);
            _net.Shutdown();
            NetworkGateOpen = false;
            _netGateLogged = false;

            _netMode = _pendingNetMode;
            _sessionName = _pendingSession;
            _localFactionId = _pendingFaction;
            _pureHuman10Hz = _pendingPureHuman;

            RebuildMatch(_netMode == NetMode.None && !_pureHuman10Hz);
            if (_netMode != NetMode.None)
                _net.Start(_netMode, _sessionName, false, false, Trace);
        }

        void RestartSinglePlayerMatch()
        {
            _pendingRestart = false;
            _logicRun = false;
            _logicThread?.Join(1000);
            RebuildMatch(aiAssistOnStart: false);
        }

        void RebuildMatch(bool aiAssistOnStart)
        {
            while (_local.TryDequeue(out _)) { }
            _ai.Clear();
            _clearCaptureAssignPending = false;
            _miners.Clear();
            _net.ResetQueues();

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
            CreateWorldInstance(data, 20261211UL + (ulong)_matchCounter);
            RebuildAllVisuals();

            BattleView.SelectedId = -1;
            BattleView.SelectedIds.Clear();
            BattleView.PendingCardId = null;
            BattleView.PendingBuildId = null;
            BattleView.Notices.Clear();

            AutoPlay = true;
            _player0AiAssist = aiAssistOnStart;
            _userSetSpeed = true;
            _simSpeed = 1f;
            GameSpeedBonus = 1f;
            BattleView.CanControlMatch = _netMode == NetMode.None;
            BattleView.IsPaused = false;
            BattleView.AiAssist = _player0AiAssist;
            BattleView.SimSpeed = 1f;
            BattleView.LobbySessionName = _sessionName;
            BattleView.LobbyFactionId = _localFactionId;
            BattleView.LobbyHuman10Hz = _pureHuman10Hz;
            BattleView.LobbyStatusText = _net.StatusSummary(_netMode);

            PublishFrame();
            BattleView.Frame = _exchange.Read();
            _cameraRig?.Home();
            BattleView.PushNotice(_netMode == NetMode.None
                ? Loc.Get("notice.match_started")
                : Loc.Get("notice.joined_room", _sessionName));
            StartLogicThread();
            Trace($"WORLD_RESTARTED match={_matchCounter} mode={_netMode} units={World.Combat.Units.Count}");
        }

        void StartLogicThread()
        {
            _logicRun = true;
            _logicThread = new Thread(LogicLoop) { IsBackground = true, Name = "GlobalFireLogic" };
            _logicThread.Start();
        }

        void LogicLoop()
        {
            int n = 0;
            while (_logicRun)
            {
                int stepMs = _netMode != NetMode.None
                    ? ((_moveProbe != null || _rpcSelfTest) ? 8 : 100)
                    : Mathf.Clamp(Mathf.RoundToInt(100f / Mathf.Max(0.5f, _simSpeed)), 8, 200);
                try
                {
                    if (World == null || World.IsOver) { Thread.Sleep(20); continue; }

                    if (_netMode != NetMode.None && !NetworkMatchBridge.NetworkReady(_netMode))
                    {
                        Thread.Sleep(50);
                        continue;
                    }
                    if (_netMode != NetMode.None && !_netGateLogged)
                    {
                        _netGateLogged = true;
                        NetworkGateOpen = true;
                        _net.AttachHeartbeat(_netMode, Trace);
                        Trace($"NET_GATE_OPEN mode={_netMode} players={CommandRelay.Instance?.ConnectedPlayers ?? 0}");
                    }

                    ProcessLocal();
                    if (!AutoPlay) { Thread.Sleep(50); continue; }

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

                    if (_clearCaptureAssignPending)
                    {
                        _ai.Clear();
                        _clearCaptureAssignPending = false;
                    }
                    if (n % 20 == 0)
                    {
                        bool ai0 = _player0AiAssist && (!_pureHuman10Hz || _netMode == NetMode.None);
                        bool ai1 = _netMode == NetMode.None || _rpcSelfTest;
                        _ai.Step(World, ai0, ai1);
                    }

                    _netTickSnapshot = World.Tick;
                    if (_netMode != NetMode.None)
                    {
                        _net.PumpCommands(World, _moveProbe, Trace);
                        // 校验和心跳（P4）：仅联机模式，每 100 tick 一次；单机零开销直通
                        _net.TickChecksumHeartbeat(World, Trace);
                    }
                    World.Step();
                    PublishFrame();
                    n++;

                    if (n == 1) Trace($"LOGIC_THREAD_START tick={World.Tick}");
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

        void Update()
        {
            if (World == null) return;
            if (_hasPendingReconfig)
            {
                ApplyPendingLobbyReconfig();
                return;
            }
            if (_pendingRestart)
            {
                RestartSinglePlayerMatch();
                return;
            }

            if (_moveProbe != null)
            {
                if (!NetworkMatchBridge.NetworkReady(_netMode)) return;
                if (!NetworkGateOpen)
                {
                    NetworkGateOpen = true;
                    _net.AttachHeartbeat(_netMode, Trace);
                    Trace($"NET_GATE_OPEN mode={_netMode} players={CommandRelay.Instance.ConnectedPlayers}");
                }
                _netTickSnapshot = World.Tick;
                _net.ProcessHostInbox(_netTickSnapshot, moveOnly: true, Trace);
                _net.FlushChecksumReport();
                // movetest 模式下 LogicLoop 不跑 World.Step，心跳计算挂进 MoveProbe
                // 的每逻辑步 pump 回调，保证 NET_CHECKSUM 对账在 E2E 验收中可观测。
                _moveProbe.Update(World, CommandRelay.Instance, _visuals, () =>
                {
                    _net.PumpCommands(World, _moveProbe, Trace);
                    _net.TickChecksumHeartbeat(World, Trace);
                });
                return;
            }

            if (_netMode != NetMode.None)
            {
                _net.ProcessHostInbox(_netTickSnapshot, moveOnly: false, Trace);
                // 校验和上报必须主线程调 Rpc（逻辑线程只入队）
                _net.FlushChecksumReport();
                BattleView.LobbyStatusText = _net.StatusSummary(_netMode);
            }

            SyncVisuals();
        }

        void SyncVisuals()
        {
            var frame = BattleView.Frame = _exchange.Read();
            _seen.Clear();
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                _seen.Add(u.Id);
                if (!_visuals.TryGetValue(u.Id, out var t) || t == null)
                {
                    CreateVisual(u.Id, u.DefId, u.OwnerId);
                    t = _visuals[u.Id];
                }
                t.position = new Vector3(u.Position.x, 0.5f, u.Position.y);
                if (!u.IsBuilding && u.Velocity.sqrMagnitude > 0.0001f)
                    t.rotation = Quaternion.LookRotation(new Vector3(u.Velocity.x, 0, u.Velocity.y));
            }
            _removed.Clear();
            foreach (var pair in _visuals) if (!_seen.Contains(pair.Key)) _removed.Add(pair.Key);
            foreach (int id in _removed)
            {
                if (_pool != null) _pool.Release(_visuals[id]);
                else Destroy(_visuals[id].gameObject);
                _visuals.Remove(id);
            }
        }

        void OnDestroy()
        {
            _logicRun = false;
            _logicThread?.Join(1000);
            _net.Shutdown();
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
