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
        string _sessionName = "GlobalFireMatch";
        string _localFactionId = "china";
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

            var args = Environment.GetCommandLineArgs();
            string traceSuffix = "";
            foreach (var a in args)
            {
                if (a == "-gfhost") traceSuffix = ".host";
                if (a == "-gfclient") traceSuffix = ".client";
            }
            MatchSessionRunner.InitTrace(traceSuffix, truncate: true);

            for (int i = 0; i < args.Length - 1; i++)
            {
                if (args[i] == "-pause") AutoPlay = false;
                if (args[i] == "-speed" && float.TryParse(args[i + 1], out var sp))
                {
                    GameSpeedBonus = Mathf.Clamp(sp, 0.5f, 32f);
                    _runner.UserSetSpeed = true;
                }
            }
            _runner.SimSpeed = GameSpeedBonus;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "-gfhost") _netMode = NetMode.Host;
                if (args[i] == "-gfclient") _netMode = NetMode.Client;
                if (args[i] == "-gfrpctest") _rpcSelfTest = true;
            }
            if (_netMode == NetMode.Client && _localFactionId == "china")
                _localFactionId = "italy";
            _runner.NetMode = _netMode;
            _runner.RpcSelfTest = _rpcSelfTest;

            _sessionName = Environment.GetEnvironmentVariable("GF_SESSION")?.Trim();
            if (string.IsNullOrEmpty(_sessionName)) _sessionName = "GlobalFireMatch";

            if (_netMode != NetMode.None && Array.IndexOf(args, "-gfmovetest") >= 0)
            {
                Application.runInBackground = true;
                _moveProbe = new MoveProbe();
                GameSpeedBonus = 1f;
                _runner.SimSpeed = 1f;
            }
            else if (_netMode != NetMode.None && !_rpcSelfTest)
            {
                // 正式真人联机局默认采用 10Hz 纯手操，严禁托管 AI 抢操作
                _runner.PureHuman10Hz = true;
                _runner.Player0AiAssist = false;
                GameSpeedBonus = 1f;
                _runner.SimSpeed = 1f;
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
            _runner.AutoPlay = AutoPlay;
            _root = new GameObject("Units").transform;
            if (!_legacy) _pool = _root.gameObject.AddComponent<UnitPool>();

            PublishFrame();
            BattleView.Frame = _runner.ReadFrame();
            BattleView.Submit = SubmitIntent;
            EventBus.Subscribe<StructureCaptured>(OnCaptured);
            EventBus.Subscribe<GameEnded>(OnEnded);

            int rebuilt = RebuildAllVisuals();
            Trace($"WORLD_READY units={World.Combat.Units.Count} points={World.Economy.Points.Count} visuals={rebuilt}");
        }

        void CreateWorldInstance(DataManager data, ulong seed)
        {
            World = new GameWorld(data, seed);
            bool p0Ai = _moveProbe == null && _netMode == NetMode.None && _runner.Player0AiAssist;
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

        void PublishFrame() => _runner.PublishFrame(World, _netMode == NetMode.Client ? 1 : 0);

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
                _runner.AutoPlay = AutoPlay;
                _runner.Start(() => World, _net, Trace, hasMoveProbe: false);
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
            _pendingNetMode = modeChoice == 1 ? NetMode.Host : modeChoice == 2 ? NetMode.Client : NetMode.None;
            _pendingSession = string.IsNullOrWhiteSpace(sessionName) ? "GlobalFireMatch" : sessionName.Trim();
            _pendingFaction = string.IsNullOrWhiteSpace(factionId) ? "china" : factionId;
            _pendingPureHuman = pureHuman10Hz;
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

            RebuildMatch(_netMode == NetMode.None && !_runner.PureHuman10Hz);
            if (_netMode != NetMode.None)
                _net.Start(_netMode, _sessionName, false, false, Trace);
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

            _runner.ClearLocal();
            _runner.ClearAi();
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
            BattleView.PendingAttackMove = false;
            BattleView.Notices.Clear();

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
            BattleView.Frame = _runner.ReadFrame();
            _cameraRig?.Home();
            BattleView.PushNotice(_netMode == NetMode.None
                ? Loc.Get("notice.match_started")
                : Loc.Get("notice.joined_room", _sessionName));
            _runner.Start(() => World, _net, Trace, hasMoveProbe: false);
            Trace($"WORLD_RESTARTED match={_matchCounter} mode={_netMode} units={World.Combat.Units.Count}");
        }

        void Update()
        {
            if (World == null) return;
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

            if (_netMode != NetMode.None)
            {
                _net.ProcessHostInbox(_runner.NetTickSnapshot, moveOnly: false, Trace);
                // 校验和上报必须主线程调 Rpc（逻辑线程只入队）
                _net.FlushChecksumReport();
                BattleView.LobbyStatusText = _net.StatusSummary(_netMode);
            }

            SyncVisuals();
        }

        void SyncVisuals()
        {
            var frame = BattleView.Frame = _runner.ReadFrame();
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
