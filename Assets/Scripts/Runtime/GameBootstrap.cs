using System;
using System.Collections.Generic;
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
    /// 场景装配与主生命周期入口：协调数据加载、MatchSessionRunner 逻辑线程、网络桥接与表现层同步。
    /// 逻辑推进、遭遇战 AI 与 Photon 桥接已分别拆至 MatchSessionRunner/SkirmishAiDirector/NetworkMatchBridge。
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

        readonly MatchSessionRunner _runner = new();
        readonly NetworkMatchBridge _net = new();
        readonly Dictionary<int, Transform> _visuals = new();
        readonly List<int> _removed = new();
        readonly HashSet<int> _seen = new();

        Transform _root;
        PlayerController _player;

        int _matchCounter;
        int _configuredSimHz = 10;
        ulong _seedOverride;
        // -gfmode <id>：显式指定对局模式（如 globalfire_original）；为空时用 gamemodes.json 默认（classic_ra2）。
        string _cliGameModeId;
        /// <summary>测试钩子：未传 -gfmode 时使用的对局模式（null = gamemodes.json 默认）。原创模式契约的 PlayMode 测试用它固定模式。</summary>
        public static string GameModeOverride;
        string _sessionName = "GlobalFireMatch";
        string _localFactionId = "";
        bool _hasPendingReconfig;
        bool _pendingRestart;
        NetMode _pendingNetMode;
        string _pendingSession;
        string _pendingFaction;
        bool _pendingPureHuman;

        static void Trace(string msg) => MatchSessionRunner.Trace(msg);

        void Awake()
        {
            NetworkGateOpen = false;
            BattleView.Reset();
            World = null;

            var args = Environment.GetCommandLineArgs();
            string traceSuffix = "";
            foreach (var a in args)
            {
                if (a == "-gfhost") traceSuffix = ".host";
                if (a == "-gfclient") traceSuffix = ".client";
            }
            MatchSessionRunner.InitTrace(traceSuffix, truncate: true);

            string cliFaction = null;
            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-gfhost") _netMode = NetMode.Host;
                if (args[i] == "-gfclient") _netMode = NetMode.Client;
                if (args[i] == "-gfrpctest") _rpcSelfTest = true;
                if (args[i] == "-pause") AutoPlay = false;
                if (args[i] == "-speed" && i + 1 < args.Length && float.TryParse(args[i + 1], out var sp))
                {
                    GameSpeedBonus = Mathf.Clamp(sp, 0.5f, 32f);
                    _runner.UserSetSpeed = true;
                }
                if (args[i] == "-gffaction" && i + 1 < args.Length)
                    cliFaction = args[i + 1];
                if (args[i] == "-gfmode" && i + 1 < args.Length)
                    _cliGameModeId = args[i + 1];
                if (args[i] == "-gfseed" && i + 1 < args.Length && ulong.TryParse(args[i + 1], out var cliSeed) && cliSeed != 0)
                    _seedOverride = cliSeed;
                if (args[i] == "-gfsimhz" && i + 1 < args.Length && int.TryParse(args[i + 1], out var cliHz) && cliHz > 0)
                    _configuredSimHz = Mathf.Clamp(cliHz, 1, 125);
            }
            if (_seedOverride == 0)
            {
                var envSeed = Environment.GetEnvironmentVariable("GF_SEED");
                if (!string.IsNullOrWhiteSpace(envSeed) && ulong.TryParse(envSeed.Trim(), out var parsedSeed) && parsedSeed != 0)
                    _seedOverride = parsedSeed;
            }
            var envHz = Environment.GetEnvironmentVariable("GF_SIM_HZ");
            if (!string.IsNullOrWhiteSpace(envHz) && int.TryParse(envHz.Trim(), out var parsedHz) && parsedHz > 0)
                _configuredSimHz = Mathf.Clamp(parsedHz, 1, 125);

            _runner.SimSpeed = GameSpeedBonus;
            _runner.SimHz = _configuredSimHz;
            _runner.NetMode = _netMode;
            _runner.RpcSelfTest = _rpcSelfTest;

            _sessionName = Environment.GetEnvironmentVariable("GF_SESSION")?.Trim();
            if (string.IsNullOrEmpty(_sessionName)) _sessionName = "GlobalFireMatch";

            if (_netMode != NetMode.None && Array.IndexOf(args, "-gfmovetest") >= 0)
            {
                Application.runInBackground = true;
                _moveProbe = new MoveProbe();
                _net.EnableAiTakeoverOnDisconnect = false;
                GameSpeedBonus = 1f;
                _runner.SimSpeed = 1f;
            }
            else if (_netMode != NetMode.None && !_rpcSelfTest)
            {
                // 正式真人联机局默认采用 10Hz 纯手操，严禁托管 AI 抢操作；远端掉线时允许按开关托管
                _runner.PureHuman10Hz = true;
                _runner.Player0AiAssist = false;
                _net.EnableAiTakeoverOnDisconnect = true;
                GameSpeedBonus = 1f;
                _runner.SimSpeed = 1f;
            }
            else if (_netMode != NetMode.None && _rpcSelfTest)
            {
                _net.EnableAiTakeoverOnDisconnect = false;
            }

            var injectSpec = NetConditionConfig.ResolveSpecFromEnvironmentAndArgs(args);
            var injectConfig = NetConditionConfig.Parse(injectSpec);
            int delayTicks = CommandScheduler.ConfigureFromStartup(
                args,
                fastCadence: _moveProbe != null || _rpcSelfTest,
                injectConfig: injectConfig);

            Trace($"BOOTSTRAP_AWAKE autoplay={AutoPlay} speed={GameSpeedBonus} net={_netMode} delayTicks={delayTicks} inject={injectConfig.IsEnabled}");
            Application.targetFrameRate = 60;

            var data = DataManager.Boot(null, useResources: true);
            Trace($"DATA_LOADED loaded={data.IsLoaded} units={data.Units.Count} factions={data.Factions.Count} cards={data.Cards.Count} errors={data.LoadErrors.Count}");
            if (!data.IsLoaded)
            {
                Debug.LogError("Data load failed: " + string.Join("\n", data.LoadErrors));
                return;
            }
            Loc.Init();

            _localFactionId = ResolveValidFaction(
                data,
                cliFaction,
                preferredIndex: _netMode == NetMode.Client ? 1 : 0);

            _runner.AutoPlay = AutoPlay;
            _root = new GameObject("Units").transform;
            if (!_legacy) _pool = _root.gameObject.AddComponent<UnitPool>();

            BattleView.Submit = SubmitIntent;
            EventBus.Subscribe<StructureCaptured>(OnCaptured);
            EventBus.Subscribe<GameEnded>(OnEnded);

            if (_netMode == NetMode.None)
            {
                var soloHandshake = BuildMatchHandshake(data);
                CreateWorldInstance(data, soloHandshake);
                ConfigureCapture(args);
                PublishFrame();
                BattleView.Frame = _runner.ReadFrame();

                int rebuilt = RebuildAllVisuals();
                Trace($"WORLD_READY units={World.Combat.Units.Count} points={World.Economy.Points.Count} visuals={rebuilt}");
            }
            else
            {
                ConfigureCapture(args);
            }
        }

        static string PickDefaultFaction(DataManager data, int preferredIndex, string excludeId = null)
        {
            if (data != null && data.Factions != null && data.Factions.Count > 0)
            {
                string firstNonExcluded = null;
                string firstAny = null;
                int idx = 0;
                foreach (var key in data.Factions.Keys)
                {
                    if (firstAny == null) firstAny = key;
                    if (!string.IsNullOrEmpty(excludeId) && string.Equals(key, excludeId, StringComparison.Ordinal))
                        continue;
                    if (firstNonExcluded == null) firstNonExcluded = key;
                    if (idx == preferredIndex) return key;
                    idx++;
                }
                return firstNonExcluded ?? firstAny ?? "";
            }
            return "";
        }

        static string ResolveValidFaction(DataManager data, string requested, int preferredIndex, string excludeId = null)
        {
            if (!string.IsNullOrWhiteSpace(requested) &&
                data != null && data.Factions != null &&
                data.Factions.ContainsKey(requested.Trim()))
            {
                return requested.Trim();
            }
            return PickDefaultFaction(data, preferredIndex, excludeId);
        }

        MatchHandshake BuildMatchHandshake(DataManager data, string p1FactionOverride = null)
        {
            string p0 = ResolveValidFaction(data, _localFactionId, preferredIndex: 0);
            string p1 = ResolveValidFaction(data, p1FactionOverride, preferredIndex: 1, excludeId: p0);
            ulong seed = _seedOverride != 0
                ? _seedOverride
                : MatchHandshake.GenerateSeed((ulong)(++_matchCounter));
            return new MatchHandshake
            {
                Seed = seed,
                P0FactionId = p0,
                P1FactionId = p1,
                MapId = BattleView.ActiveMapId,
                WeatherId = BattleView.ActiveWeatherId,
                SimHz = _configuredSimHz,
                GameModeId = data.ResolveGameMode(_cliGameModeId ?? GameModeOverride).id
            };
        }

        /// <summary>
        /// 模式专属阵营（factions.json 带 gameMode，如 classic_ra2 的 allies / soviets）。该模式有专属阵营时开局阵营必须取自其中，
        /// 否则经典 AI（按阵营取建造顺序）与侧边栏阵营过滤都会失效；模式无专属阵营时返回 null（沿用原创 8 国）。
        /// </summary>
        static string ResolveModeFaction(DataManager data, string modeId, string requested, int preferredIndex, string excludeId = null)
        {
            string first = null, pick = null;
            int idx = 0;
            foreach (var kv in data.ModeFactions)
            {
                if (kv.Value == null || kv.Value.gameMode != modeId) continue;
                if (!string.IsNullOrWhiteSpace(requested) && string.Equals(kv.Key, requested.Trim(), StringComparison.Ordinal))
                    return kv.Key;
                if (string.Equals(kv.Key, excludeId, StringComparison.Ordinal)) continue;
                first ??= kv.Key;
                if (idx == preferredIndex && pick == null) pick = kv.Key;
                idx++;
            }
            return pick ?? first;
        }

        MatchHandshake NormalizeHandshake(DataManager data, MatchHandshake handshake)
        {
            string modeId = data.ResolveGameMode(handshake.GameModeId).id;
            string p0 = ResolveModeFaction(data, modeId, handshake.P0FactionId, preferredIndex: 0)
                        ?? ResolveValidFaction(data, handshake.P0FactionId, preferredIndex: 0);
            string p1 = ResolveModeFaction(data, modeId, handshake.P1FactionId, preferredIndex: 1, excludeId: p0)
                        ?? ResolveValidFaction(data, handshake.P1FactionId, preferredIndex: 1, excludeId: p0);
            var map = MapWeatherCatalog.GetMap(handshake.MapId);
            var weather = MapWeatherCatalog.GetWeather(
                string.IsNullOrEmpty(handshake.WeatherId) ? map.DefaultWeatherId : handshake.WeatherId);
            return new MatchHandshake
            {
                Seed = handshake.Seed == 0 ? MatchHandshake.GenerateSeed((ulong)(++_matchCounter)) : handshake.Seed,
                P0FactionId = p0,
                P1FactionId = p1,
                MapId = map.MapId,
                WeatherId = weather.Id,
                SimHz = handshake.SimHz > 0 ? Mathf.Clamp(handshake.SimHz, 1, 125) : 10,
                GameModeId = modeId
            };
        }

        void CreateWorldInstance(DataManager data, MatchHandshake handshake)
        {
            var normalized = NormalizeHandshake(data, handshake);
            BattleView.ActiveMapId = normalized.MapId;
            BattleView.ActiveWeatherId = normalized.WeatherId;
            if (!_rpcSelfTest && _moveProbe == null && _netMode != NetMode.None)
                _runner.SimHz = normalized.SimHz;

            World = new GameWorld(data, normalized.Seed, normalized.GameModeId);
            CameraProjection.Select(World.Mode?.cameraProjection);
            bool p0Ai = _moveProbe == null && _netMode == NetMode.None && _runner.Player0AiAssist;
            bool p1Ai = _moveProbe == null && _netMode == NetMode.None;
            World.AddPlayer(0, normalized.P0FactionId, "PlayerA", isAi: p0Ai);
            World.AddPlayer(1, normalized.P1FactionId, "PlayerB", isAi: p1Ai);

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

            // classic_ra2：按 maps.json 出生点生成开局单位（每方一辆 MCV），不再生成原创模式的 HQ / 矿车 / 坦克 / 步兵。
            var classicMap = MapBuilder.ClassicMap(World);
            if (classicMap != null)
            {
                int spawned = MapBuilder.SpawnClassicStart(World);
                Trace($"CLASSIC_START map={classicMap.id} units={spawned}");
                return;
            }

            World.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            World.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));

            for (int p = 0; p < 2; p++)
            {
                var spawn = MapBuilder.PlayerSpawn(p);
                World.RegisterRefinery(p, spawn);
                for (int i = 0; i < 2; i++)
                {
                    var offset = new Vector2(i * 40f - 20f, 0f);
                    World.Combat.Spawn("miner", p, spawn + offset);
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

            if (!_runner.PureHuman10Hz)
            {
                foreach (var u in World.Combat.Units)
                {
                    if (u.IsBuilding || u.DefId == "miner") continue;
                    u.HasMoveOrder = true;
                    u.MoveTarget = u.OwnerId == 0 ? new Vector2(0, 200) : new Vector2(0, -200);
                }
            }
        }

        void PublishFrame()
        {
            if (_moveProbe != null && World != null)
            {
                var frame = BattleView.Frame ?? new PresentationFrame();
                frame.Capture(World, _netMode == NetMode.Client ? 1 : 0, fogOfWar: false);
                BattleView.Frame = frame;
                return;
            }
            _runner.PublishFrame(World, _netMode == NetMode.Client ? 1 : 0);
        }

        void SubmitIntent(PlayerCommand cmd)
        {
            if (BattleView.Frame.IsOver) return;
            cmd.PlayerId = BattleView.Frame.PlayerId;
            if (cmd.Tick <= 0) cmd.Tick = BattleView.Frame.Tick;
            if (_netMode != NetMode.None)
            {
                if (NetworkGateOpen && CommandRelay.IsActive && NetworkMatchBridge.NetworkReady(_netMode))
                    CommandRelay.Instance.SendCommand(cmd);
                return;
            }
            _runner.EnqueueLocal(cmd);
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
            if (_netMode == NetMode.None && World == null) return;

            if (_moveProbe == null)
            {
                SetupUI();
                if (!_legacy)
                {
                    var terrain = gameObject.AddComponent<TerrainView>();
                    // GF-P1-18：classic_ra2 按 maps.json 构建地图舞台（只传数据 MapDef，不向表现层暴露 GameWorld）
                    terrain.ApplyClassicTerrain(MapBuilder.ClassicMap(World));
                    gameObject.AddComponent<BattleFeedback>();
                    if (_netMode == NetMode.None && _scene != null) StartCoroutine(VisualRun());
                }
                if (_netMode == NetMode.None)
                {
                    _runner.AutoPlay = AutoPlay;
                    _runner.Start(() => World, _net, Trace, hasMoveProbe: false);
                }
            }
            else if (World != null)
            {
                SyncVisuals();
            }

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
                Trace("UI_WARN MainCamera missing; HUD renders without world picking");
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
                BattleView.SimSpeed = _runner.SimSpeed;
                BattleView.AiAssist = _runner.Player0AiAssist;
                BattleView.SoundEnabled = !BattleFeedback.MuteSounds;
                BattleView.LobbySessionName = _sessionName;
                BattleView.LobbyFactionId = _localFactionId;
                BattleView.LobbyHuman10Hz = _runner.PureHuman10Hz;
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
            if (_runner.Player0AiAssist)
            {
                _runner.Player0AiAssist = false;
                _runner.RequestClearAiCaptureAssign();
                BattleView.AiAssist = false;
                if (!_runner.UserSetSpeed)
                {
                    _runner.SimSpeed = 1f;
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
            _runner.AutoPlay = AutoPlay;
            BattleView.IsPaused = !AutoPlay;
            BattleView.PushNotice(Loc.Get(AutoPlay ? "notice.match_resumed" : "notice.match_paused"));
        }

        void SetSimSpeed(float speed)
        {
            if (_netMode != NetMode.None || _scene != null) return;
            _runner.UserSetSpeed = true;
            float clamped = Mathf.Clamp(speed, 0.5f, 16f);
            _runner.SimSpeed = clamped;
            GameSpeedBonus = clamped;
            BattleView.SimSpeed = clamped;
        }

        void ToggleAiAssist()
        {
            if (_netMode != NetMode.None || _scene != null) return;
            bool next = !_runner.Player0AiAssist;
            _runner.Player0AiAssist = next;
            if (!next) _runner.RequestClearAiCaptureAssign();
            BattleView.AiAssist = next;
            BattleView.PushNotice(Loc.Get(next ? "notice.ai_assist_on" : "notice.manual_mode_on"));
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
            var data = DataManager.Instance;
            string fallbackFaction = PickDefaultFaction(data, 0);
            _pendingNetMode = modeChoice == 1 ? NetMode.Host : modeChoice == 2 ? NetMode.Client : NetMode.None;
            _pendingSession = string.IsNullOrWhiteSpace(sessionName) ? "GlobalFireMatch" : sessionName.Trim();
            _pendingFaction = string.IsNullOrWhiteSpace(factionId) ? fallbackFaction : factionId;
            _pendingPureHuman = pureHuman10Hz;
            _runner.SetAiDifficulty(BattleView.State.AiDifficultyLevel);
            _hasPendingReconfig = true;
        }

        void ApplyPendingLobbyReconfig()
        {
            _hasPendingReconfig = false;
            if (!_runner.Stop(1000))
            {
                Trace("RECONFIG_ABORTED logic thread did not terminate within 1000ms");
                return;
            }
            _net.Shutdown();
            NetworkGateOpen = false;
            _runner.NetGateLogged = false;

            _netMode = _pendingNetMode;
            _runner.NetMode = _netMode;
            _sessionName = _pendingSession;
            _localFactionId = _pendingFaction;
            _runner.PureHuman10Hz = _pendingPureHuman;

            if (_netMode == NetMode.None)
            {
                RebuildMatch(!_runner.PureHuman10Hz);
                return;
            }

            ClearVisualsAndWorld();
            BattleView.CanControlMatch = false;
            BattleView.IsPaused = false;
            BattleView.AiAssist = false;
            BattleView.SimSpeed = 1f;
            BattleView.LobbySessionName = _sessionName;
            BattleView.LobbyFactionId = _localFactionId;
            BattleView.LobbyHuman10Hz = _runner.PureHuman10Hz;
            BattleView.LobbyStatusText = _net.StatusSummary(_netMode);
            BattleView.Frame = new PresentationFrame { LocalFactionId = _localFactionId };
            BattleView.PushNotice(Loc.Get("notice.joined_room", _sessionName));

            _net.Start(_netMode, _sessionName, false, false, Trace);
        }

        void ClearVisualsAndWorld(bool resetHandshake = true)
        {
            _runner.ClearLocal();
            _runner.ClearAi();
            _net.ResetQueues(resetHandshake);

            foreach (var pair in _visuals)
            {
                if (!pair.Value) continue;
                if (_pool != null) _pool.Release(pair.Value);
                else Destroy(pair.Value.gameObject);
            }
            _visuals.Clear();
            UnitRuntime.ResetIds();
            World = null;

            BattleView.SelectedId = -1;
            BattleView.SelectedIds.Clear();
            BattleView.PendingCardId = null;
            BattleView.PendingBuildId = null;
            BattleView.PendingAttackMove = false;
            BattleView.Notices.Clear();
        }

        void ApplyNetworkHandshakeAndStartWorld(MatchHandshake handshake)
        {
            if (!_runner.Stop(1000))
            {
                Trace("HANDSHAKE_ABORTED old logic thread did not terminate within 1000ms");
                return;
            }

            _net.NotifyHandshakeReady();
            ClearVisualsAndWorld(resetHandshake: false);

            var data = DataManager.Instance ?? DataManager.Boot(null, useResources: true);
            var normalized = NormalizeHandshake(data, handshake);
            CreateWorldInstance(data, normalized);
            int rebuilt = RebuildAllVisuals();

            AutoPlay = true;
            _runner.AutoPlay = true;
            _runner.Player0AiAssist = false;
            _runner.NetMode = _netMode;
            _runner.SimHz = normalized.SimHz;
            BattleView.CanControlMatch = false;
            BattleView.IsPaused = false;
            BattleView.AiAssist = false;
            BattleView.SimSpeed = 1f;
            BattleView.LobbySessionName = _sessionName;
            BattleView.LobbyFactionId = _localFactionId;
            BattleView.LobbyHuman10Hz = _runner.PureHuman10Hz;
            BattleView.LobbyStatusText = _net.StatusSummary(_netMode);

            PublishFrame();
            if (_moveProbe == null) BattleView.Frame = _runner.ReadFrame();
            _cameraRig?.Home();

            Trace($"NET_HANDSHAKE_APPLIED role={_netMode} seed={normalized.Seed} p0={World.FindPlayer(0)?.FactionId} p1={World.FindPlayer(1)?.FactionId} map={BattleView.ActiveMapId} weather={BattleView.ActiveWeatherId} hz={_runner.SimHz}");
            Trace($"WORLD_READY units={World.Combat.Units.Count} points={World.Economy.Points.Count} visuals={rebuilt}");

            _net.NotifyMatchStarted();
            if (_moveProbe == null)
                _runner.Start(() => World, _net, Trace, hasMoveProbe: false);
            else
                SyncVisuals();
        }

        void RestartSinglePlayerMatch()
        {
            _pendingRestart = false;
            if (!_runner.Stop(1000))
            {
                Trace("RESTART_ABORTED logic thread did not terminate within 1000ms");
                return;
            }
            RebuildMatch(aiAssistOnStart: false);
        }

        void RebuildMatch(bool aiAssistOnStart)
        {
            if (!_runner.Stop(1000))
            {
                Trace("REBUILD_ABORTED old logic thread did not terminate within 1000ms");
                return;
            }

            ClearVisualsAndWorld();
            var data = DataManager.Instance ?? DataManager.Boot(null, useResources: true);
            var soloHandshake = BuildMatchHandshake(data);
            CreateWorldInstance(data, soloHandshake);
            RebuildAllVisuals();

            AutoPlay = true;
            _runner.AutoPlay = true;
            _runner.Player0AiAssist = aiAssistOnStart;
            _runner.UserSetSpeed = true;
            _runner.SimSpeed = 1f;
            _runner.NetMode = _netMode;
            GameSpeedBonus = 1f;
            BattleView.CanControlMatch = _netMode == NetMode.None;
            BattleView.IsPaused = false;
            BattleView.AiAssist = _runner.Player0AiAssist;
            BattleView.SimSpeed = 1f;
            BattleView.LobbySessionName = _sessionName;
            BattleView.LobbyFactionId = _localFactionId;
            BattleView.LobbyHuman10Hz = _runner.PureHuman10Hz;
            BattleView.LobbyStatusText = _net.StatusSummary(_netMode);

            PublishFrame();
            if (_moveProbe == null) BattleView.Frame = _runner.ReadFrame();
            _cameraRig?.Home();
            BattleView.PushNotice(_netMode == NetMode.None
                ? Loc.Get("notice.match_started")
                : Loc.Get("notice.joined_room", _sessionName));
            _runner.Start(() => World, _net, Trace, hasMoveProbe: false);
            Trace($"WORLD_RESTARTED match={_matchCounter} mode={_netMode} units={World.Combat.Units.Count}");
        }

        void Update()
        {
            _runner.AutoPlay = AutoPlay;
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

            if (_netMode != NetMode.None)
            {
                BattleView.LobbyStatusText = _net.StatusSummary(_netMode);
                if (_net.PumpHandshake(
                    _netMode,
                    _localFactionId,
                    clientFaction => BuildMatchHandshake(
                        DataManager.Instance ?? DataManager.Boot(null, useResources: true),
                        clientFaction),
                    out var receivedHandshake,
                    Trace))
                {
                    ApplyNetworkHandshakeAndStartWorld(receivedHandshake);
                }

                if (World == null) return;

                if (_moveProbe != null)
                {
                    if (!NetworkMatchBridge.NetworkReady(_netMode)) return;
                    if (!NetworkGateOpen)
                    {
                        NetworkGateOpen = true;
                        _net.AttachHeartbeat(_netMode, Trace);
                        Trace($"NET_GATE_OPEN mode={_netMode} players={CommandRelay.Instance.ConnectedPlayers}");
                    }
                    int probeTick = World.Tick;
                    _net.ProcessHostInbox(probeTick, moveOnly: true, Trace);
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

                _net.UpdateReconnectAndTakeover(_netMode, World, _runner.NetTickSnapshot, Trace);
                _net.FlushTakeoverCommands();
                _net.FlushSnapshotChunks();
                _net.PollInboundSnapshotChunks(Trace);

                if (_netMode == NetMode.Client)
                {
                    if (_net.TryConsumePendingReconnectWorld(
                        DataManager.Instance ?? DataManager.Boot(null, useResources: true),
                        out var restoredWorld,
                        out var restoredSnap,
                        out var restoreErr))
                    {
                        if (_runner.Stop(1000))
                        {
                            foreach (var pair in _visuals)
                            {
                                if (!pair.Value) continue;
                                if (_pool != null) _pool.Release(pair.Value);
                                else Destroy(pair.Value.gameObject);
                            }
                            _visuals.Clear();
                            World = restoredWorld;
                            RebuildAllVisuals();
                            PublishFrame();
                            BattleView.Frame = _runner.ReadFrame();
                            Trace($"NET_SNAPSHOT_RECOVERED tick={restoredSnap.Tick} checksum={restoredSnap.Checksum:X8}");
                            _runner.Start(() => World, _net, Trace, hasMoveProbe: false);
                        }
                    }
                    else if (!string.IsNullOrEmpty(restoreErr))
                    {
                        Trace($"NET_SNAPSHOT_RECOVER_FAIL {restoreErr}");
                    }
                }

                _net.ProcessHostInbox(_runner.NetTickSnapshot, moveOnly: false, Trace);
                // 校验和上报必须主线程调 Rpc（逻辑线程只入队）
                _net.FlushChecksumReport();
                BattleView.LobbyStatusText = _net.StatusSummary(_netMode);
                SyncVisuals();
                return;
            }

            if (World == null) return;
            SyncVisuals();
        }

        void SyncVisuals()
        {
            var frame = _moveProbe != null && BattleView.Frame != null
                ? BattleView.Frame
                : (BattleView.Frame = _runner.ReadFrame());
            var mainCam = Camera.main;
            var dt = Time.deltaTime;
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
                if (_pool != null && _pool.SyncUnit(t, in u, mainCam, dt))
                    continue;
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
            _runner.Stop(1000);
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
