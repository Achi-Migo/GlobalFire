using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;
using Fusion;
using Fusion.Sockets;

namespace GlobalFire.Net
{
    /// <summary>
    /// Photon 传输适配器：把 PlayerCommand 收发接到 Fusion，并实现 INetworkRunnerCallbacks 响应掉线与房间关闭。
    ///
    /// 设计要点：本类只负责"传输"，不解释指令语义。
    /// 指令的校验与执行仍在 CommandValidator / CommandExecutor，
    /// 这样即使换掉 Fusion 也不会影响玩法逻辑。
    ///
    /// AppId 不从资产读取，而是启动时由 PhotonConfig 注入，
    /// 避免密钥进版本库。
    /// </summary>
    public class PhotonTransport : MonoBehaviour, INetworkRunnerCallbacks
    {
        public static PhotonTransport Instance { get; private set; }

        NetworkRunner _runner;
        int _sessionEpoch;
        readonly SessionStateMachine _state = new SessionStateMachine();
        readonly List<PlayerCommand> _pending = new();

        /// <summary>本地玩家编号（0 或 1）。</summary>
        public int LocalPlayerId { get; private set; } = -1;

        public SessionStateMachine State => _state;
        public bool IsRunning => _runner != null && _runner.IsRunning;
        public bool HasRunner => _runner != null;

        /// <summary>收到的远端指令（每个 tick 处理完清空）。</summary>
        public IReadOnlyList<PlayerCommand> PendingCommands => _pending;

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            Shutdown();
            if (Instance == this) Instance = null;
        }

        /// <summary>检查 AppId 是否就绪，未就绪返回错误原因。</summary>
        public static string CheckReady()
        {
            var id = PhotonConfig.AppId;
            if (string.IsNullOrEmpty(id))
                return "未配置 Photon AppId（设置环境变量 PHOTON_APP_ID 或写入 photon_appid.txt）";
            if (!PhotonConfig.LooksValid(id))
                return $"AppId 格式非法：{id}";
            return null;
        }

        /// <summary>启动 Host（本机既是服务端也是客户端）。</summary>
        public async void StartHost(string sessionOverride = null)
        {
            var err = CheckReady();
            if (err != null)
            {
                _state.Fail(err);
                Debug.LogError($"[Photon] {err}");
                return;
            }

            LocalPlayerId = 0;
            await StartRunner(GameMode.Host, sessionOverride);
        }

        /// <summary>加入已有 Host 的房间。</summary>
        public async void StartClient(string sessionOverride = null)
        {
            var err = CheckReady();
            if (err != null)
            {
                _state.Fail(err);
                Debug.LogError($"[Photon] {err}");
                return;
            }

            LocalPlayerId = 1;
            await StartRunner(GameMode.Client, sessionOverride);
        }

        async System.Threading.Tasks.Task StartRunner(GameMode mode, string sessionOverride = null)
        {
            // 先清理残留 runner 与递增 epoch，防止重入或异步 StartGame 完成后污染新会话
            CleanupRunner();
            int myEpoch = ++_sessionEpoch;

            // 注入 AppId 到 Photon 全局设置。
            // 资产 PhotonAppSettings.asset 里的 AppIdFusion 故意留空（不进版本库），
            // 因此必须在这里从本地配置写入，否则 Fusion 会以 InvalidAuthentication 失败。
            var injected = InjectAppId();
            if (!injected)
            {
                _state.Fail("AppId 注入失败");
                return;
            }

            if (_state.State == SessionState.Offline) _state.TryTransition(SessionState.Lobby);
            else if (_state.State == SessionState.Disconnected || _state.State == SessionState.Ended)
                _state.TryTransition(SessionState.Lobby);
            _state.TryTransition(SessionState.Connecting);

            var go = new GameObject("PhotonRunner");
            var runner = go.AddComponent<NetworkRunner>();
            runner.ProvideInput = true;
            runner.AddCallbacks(this);
            _runner = runner;

            // 接管当前已加载的场景（NetworkSceneManagerDefault.FindSceneToTakeOver），
            // 而不是重新加载场景 0——否则会重启 GameBootstrap。
            // 场景里的 CommandRelay 是场景 NetworkObject，接管时自动注册，无需 Spawn。
            var activeBuildIndex = SceneManager.GetActiveScene().buildIndex;
            var scene = SceneRef.FromIndex(activeBuildIndex);

            try
            {
                var session = !string.IsNullOrWhiteSpace(sessionOverride)
                    ? sessionOverride.Trim()
                    : Environment.GetEnvironmentVariable("GF_SESSION")?.Trim();
                if (string.IsNullOrEmpty(session)) session = "GlobalFireMatch";
                Debug.Log($"[Photon] session={session} mode={mode}");
                var result = await runner.StartGame(new StartGameArgs
                {
                    GameMode = mode,
                    SessionName = session,
                    Scene = scene,
                    PlayerCount = 2,
                });

                if (myEpoch != _sessionEpoch || this == null || _runner != runner)
                {
                    DisposeRunnerInstance(runner);
                    return;
                }

                if (result.Ok)
                {
                    _state.TryTransition(SessionState.WaitingPeers);
                    Debug.Log($"[Photon] 已进入对局 mode={mode} player={LocalPlayerId} relayActive={CommandRelay.IsActive}");
                }
                else
                {
                    _state.Fail(result.ShutdownReason.ToString());
                    Debug.LogError($"[Photon] 启动失败: {result.ShutdownReason}");
                    CleanupRunner();
                }
            }
            catch (Exception e)
            {
                if (myEpoch != _sessionEpoch || this == null || _runner != runner)
                {
                    DisposeRunnerInstance(runner);
                    return;
                }
                _state.Fail(e.Message);
                Debug.LogError($"[Photon] 异常: {e.Message}");
                CleanupRunner();
            }
        }

        void CleanupRunner()
        {
            var runner = _runner;
            _runner = null;
            DisposeRunnerInstance(runner);
        }

        void DisposeRunnerInstance(NetworkRunner runner)
        {
            if (runner == null) return;
            GameObject runnerGo = null;
            try { runnerGo = runner.gameObject; } catch { }
            try { runner.RemoveCallbacks(this); } catch { }
            try { runner.Shutdown(); } catch { }
            if (runnerGo != null)
            {
                if (Application.isPlaying) Destroy(runnerGo);
                else DestroyImmediate(runnerGo);
            }
        }

        /// <summary>
        /// 把 PhotonConfig 里的 AppId 写入 Photon 全局设置。
        /// 返回是否成功。
        /// </summary>
        static bool InjectAppId()
        {
            var appId = PhotonConfig.AppId;
            if (string.IsNullOrEmpty(appId))
            {
                Debug.LogError("[Photon] AppId 为空，无法注入");
                return false;
            }

            try
            {
                var settings = Fusion.Photon.Realtime.PhotonAppSettings.Global;
                if (settings == null)
                {
                    Debug.LogError("[Photon] PhotonAppSettings.Global 为 null（Resources 里缺资产）");
                    return false;
                }

                settings.AppSettings.AppIdFusion = appId;

                // 关键：把固定区域真正写进 AppSettings，保证 Host/Client 落在同一云区。
                // 之前只打印 Region 没赋值，两端各自选最优区会因区域漂移而 GameNotFound。
                // "best" 时清空 FixedRegion，交还 Photon 最优区逻辑。
                settings.AppSettings.FixedRegion =
                    PhotonConfig.Region == "best" ? null : PhotonConfig.Region;

                Debug.Log($"[Photon] AppId 已注入 len={appId.Length} fixedRegion={settings.AppSettings.FixedRegion ?? "<best>"}");
                return true;
            }
            catch (System.Exception e)
            {
                Debug.LogError($"[Photon] 注入 AppId 异常: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// 发送一条指令。联机时转发给场景里的 CommandRelay（走 Rpc）；
        /// Runner 未运行时入本地队列，保持单机/联机调用接口统一。
        /// </summary>
        public void Send(PlayerCommand cmd)
        {
            if (CommandRelay.IsActive)
            {
                CommandRelay.Instance.SendCommand(cmd);
                return;
            }

            // 单机或 Relay 尚未就绪：本地缓存
            _pending.Add(cmd);
        }

        /// <summary>取出并清空本 tick 的指令。</summary>
        public List<PlayerCommand> DrainCommands()
        {
            var copy = new List<PlayerCommand>(_pending);
            _pending.Clear();
            return copy;
        }

        public void NotifyHandshakeReady()
        {
            if (_state.State == SessionState.WaitingPeers)
                _state.TryTransition(SessionState.Ready);
        }

        public void NotifyMatchStarted()
        {
            if (_state.State == SessionState.WaitingPeers)
                _state.TryTransition(SessionState.Ready);
            if (_state.State == SessionState.Ready)
                _state.TryTransition(SessionState.InMatch);
        }

        public void Shutdown()
        {
            _sessionEpoch++;
            CleanupRunner();
            _state.Reset();
            _pending.Clear();
        }

        // ---- INetworkRunnerCallbacks ----

        public void OnPlayerJoined(NetworkRunner runner, PlayerRef player) { }

        public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
        {
            if (runner != _runner) return;
            Debug.LogWarning($"[Photon] 玩家离开 player={player.AsIndex}");
            if ((_state.State == SessionState.InMatch || _state.State == SessionState.Ready || _state.State == SessionState.WaitingPeers) &&
                player != runner.LocalPlayer)
                _state.Fail($"player_left:{player.AsIndex}");
        }

        public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
        {
            if (runner != _runner) return;
            Debug.LogWarning($"[Photon] 服务器断开连接: {reason}");
            _state.Fail($"disconnected:{reason}");
        }

        public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
        {
            if (runner != _runner) return;
            _runner = null;
            if (runner != null)
            {
                try
                {
                    var go = runner.gameObject;
                    if (go != null)
                    {
                        if (Application.isPlaying) Destroy(go);
                        else DestroyImmediate(go);
                    }
                }
                catch { }
            }
            if (_state.State == SessionState.InMatch || _state.State == SessionState.Connecting ||
                _state.State == SessionState.WaitingPeers || _state.State == SessionState.Ready ||
                (shutdownReason != ShutdownReason.Ok && _state.State != SessionState.Offline && _state.State != SessionState.Disconnected))
            {
                _state.Fail($"shutdown:{shutdownReason}");
            }
        }

        public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason)
        {
            if (runner != _runner) return;
            Debug.LogWarning($"[Photon] 连接失败: {reason}");
        }

        public void OnInput(NetworkRunner runner, NetworkInput input) { }
        public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
        public void OnConnectedToServer(NetworkRunner runner) { }
        public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token) { }
#pragma warning disable CS0618
        public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
#pragma warning restore CS0618
        public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList) { }
        public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
        public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
        public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ReadOnlySpan<byte> data) { }
        public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
        public void OnSceneLoadDone(NetworkRunner runner) { }
        public void OnSceneLoadStart(NetworkRunner runner) { }
        public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
    }
}
