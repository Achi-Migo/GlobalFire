using System;
using UnityEngine;
using GlobalFire.Net;

namespace GlobalFire.Runtime
{
    /// <summary>
    /// 联机桥接层：管理 Photon Fusion 启动、开局门控、Host 校验盖章与按 Tick 指令泵入。
    /// </summary>
    internal sealed class NetworkMatchBridge
    {
        CommandValidator _validator;
        CommandScheduler _scheduler;
        CommandExecutor _executor;
        PhotonTransport _transport;
        GameObject _transportGo;
        GameObject _selfTestGo;

        public void ResetQueues()
        {
            _validator = null;
            _scheduler = null;
            _executor = null;
        }

        public void Start(GameBootstrap.NetMode mode, string sessionName, bool rpcSelfTest, bool moveOnly, Action<string> trace)
        {
            Shutdown();
            if (mode == GameBootstrap.NetMode.None) return;

            _transportGo = new GameObject("PhotonTransport");
            _transport = _transportGo.AddComponent<PhotonTransport>();

            if (mode == GameBootstrap.NetMode.Host)
            {
                trace?.Invoke("NET_START mode=Host");
                _transport.StartHost(sessionName);
            }
            else
            {
                trace?.Invoke("NET_START mode=Client");
                _transport.StartClient(sessionName);
            }

            if (rpcSelfTest || moveOnly)
            {
                _selfTestGo = new GameObject("NetRpcSelfTest");
                var test = _selfTestGo.AddComponent<NetRpcSelfTest>();
                test.MoveOnly = moveOnly;
                trace?.Invoke(test.MoveOnly ? "MOVE_SELFTEST armed hz=10 perSide=10" : "RPC_SELFTEST armed");
            }
        }

        public void Shutdown()
        {
            if (_transport != null) _transport.Shutdown();
            if (_transportGo != null) UnityEngine.Object.Destroy(_transportGo);
            if (_selfTestGo != null) UnityEngine.Object.Destroy(_selfTestGo);
            _transport = null;
            _transportGo = null;
            _selfTestGo = null;
            ResetQueues();
        }

        public static bool NetworkReady(GameBootstrap.NetMode mode)
        {
            if (!CommandRelay.IsActive) return false;
            var relay = CommandRelay.Instance;
            if (relay == null) return false;
            if (mode == GameBootstrap.NetMode.Host)
                return relay.IsHost && relay.ConnectedPlayers >= 2;
            return !relay.IsHost;
        }

        public string StatusSummary(GameBootstrap.NetMode mode)
        {
            if (mode == GameBootstrap.NetMode.None) return "单机模式";
            if (_transport != null && _transport.State.State == SessionState.Disconnected)
                return $"连接异常：{_transport.State.LastError}";
            if (!CommandRelay.IsActive) return "正在连接 Photon 房间…";
            var relay = CommandRelay.Instance;
            int players = relay != null ? relay.ConnectedPlayers : 0;
            return NetworkReady(mode)
                ? $"联机已同步 ({mode}, 玩家 {players}/2)"
                : $"等待对手加入 ({mode}, 玩家 {players}/2)";
        }

        public void ProcessHostInbox(int authoritativeTick, bool moveOnly, Action<string> trace)
        {
            if (!CommandRelay.IsActive) return;
            var relay = CommandRelay.Instance;
            if (relay == null || !relay.IsHost) return;

            if (moveOnly && relay.InboxCount < NetRpcSelfTest.MoveCommands) return;
            var inbox = relay.DrainInbox();
            if (inbox == null || inbox.Count == 0) return;

            _validator ??= new CommandValidator();
            int applyTick = authoritativeTick + CommandScheduler.ApplyDelayTicks;
            int accepted = 0, rejected = 0;

            for (int i = 0; i < inbox.Count; i++)
            {
                var cmd = inbox[i];
                var err = moveOnly && cmd.Kind != CommandKind.Move
                    ? "move_only"
                    : _validator.Validate(cmd, authoritativeTick);
                if (err != null)
                {
                    rejected++;
                    trace?.Invoke($"NET_CMD_REJECT {err}");
                    continue;
                }
                cmd.Tick = applyTick;
                relay.Broadcast(cmd);
                accepted++;
            }
            _validator.PruneBefore(authoritativeTick);
            if (accepted > 0 || rejected > 0)
                trace?.Invoke($"NET_HOST_ACCEPT accepted={accepted} rejected={rejected} tick={authoritativeTick}");
        }

        public void PumpCommands(GameWorld world, MoveProbe moveProbe, Action<string> trace)
        {
            if (!CommandRelay.IsActive || world == null) return;
            var relay = CommandRelay.Instance;
            if (relay == null) return;

            _scheduler ??= new CommandScheduler();
            var confirmed = relay.DrainConfirmed();
            if (confirmed != null && confirmed.Count > 0)
                _scheduler.EnqueueRange(confirmed);

            if (_scheduler.PendingCount == 0) return;

            _executor ??= new CommandExecutor(world);
            var (applied, rejected, late) = _scheduler.ExecuteDue(world, _executor);
            if (applied > 0 || rejected > 0 || late > 0)
            {
                trace?.Invoke($"NET_CMD_APPLIED applied={applied} rejected={rejected} late={late} tick={world.Tick}" +
                              (moveProbe != null ? " kind=Move" : ""));
                moveProbe?.RecordApplied(world.Tick, applied, rejected, late);
            }
        }
    }
}
