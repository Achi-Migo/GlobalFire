using System.Linq;
using UnityEngine;
using GlobalFire.Runtime;

namespace GlobalFire.Net
{
    /// <summary>
    /// Rpc 端到端自检（仅在 -gfrpctest 命令行参数下由 GameBootstrap 挂载）。
    ///
    /// 规格：Client 在联机门控开启那一帧一次性发出一组混合指令——
    /// 10 Move + 2 Train(rifle) + 1 Build(bunker) + 1 Card(french_salute)。
    /// 经 Host 权威校验后全网广播，两端各自的确定性逻辑线程执行同一批已确认指令。
    ///
    /// 卡牌选 french_salute：耗战术点 200（初始 300，够放一次），judge_mode=pure_stat
    /// 不掷骰，双端确定性一致；TryCast 无论范围内是否有敌人都会扣战术点并写 CastLog，
    /// 因此双端用「战术点余额 + CastLog 条数」即可对账卡牌是否同步执行。
    ///
    /// 可观测判定（trace 按角色分离为 runtime_trace.host.log / .client.log）：
    ///   Host 出现 NET_HOST_ACCEPT accepted=14 rejected=0；
    ///   两端 NET_CMD_APPLIED applied=14 rejected=0；
    ///   两端 [RpcTest] 本地统计的单位/建筑数、战术点、CastLog 完全一致。
    /// 不带参数时此组件不存在，不污染正式玩法。
    /// </summary>
    public class NetRpcSelfTest : MonoBehaviour
    {
        internal const int MoveCommands = 10;
        public bool MoveOnly { get; set; }
        const string CardId = "french_salute";
        const int CardCost = 200;
        const float ObserveDelaySeconds = 22f;

        bool _sent;
        bool _observed;
        float _observeTimer;
        int _baseUnits = -1;
        int _baseBuildings = -1;
        int _baseTactical = -1;
        int _baseCastLog = -1;

        void Update()
        {
            if (!CommandRelay.IsActive || CommandRelay.Instance == null) return;
            var relay = CommandRelay.Instance;
            if (GameBootstrap.World == null) return;
            if (!GameBootstrap.NetworkGateOpen) return;    // 等门控开启，模拟尚未接战

            if (MoveOnly)
            {
                if (!relay.IsHost) SendMixedCommands(relay);
                enabled = false;
                return;
            }

            // 两端在门控首帧各自记录基线（与是否发送无关，保证报告对称）
            if (_baseUnits < 0)
            {
                (_baseUnits, _baseBuildings) = CountPlayer1(GameBootstrap.World);
                (_baseTactical, _baseCastLog) = CountCardState(GameBootstrap.World);
            }

            // ---- Client 一次性发混合指令（Host 不发，只接收/校验/广播）----
            if (!_sent && !relay.IsHost)
            {
                _sent = true;
                SendMixedCommands(relay);
            }
            if (relay.IsHost) _sent = true;                // Host 无需发送，直接进入观察阶段

            // ---- 两端各自延迟后打印本地世界统计，做一致性对比 ----
            _observeTimer += Time.deltaTime;
            if (!_observed && _observeTimer >= ObserveDelaySeconds)
            {
                _observed = true;
                ReportLocalState(relay);
            }
        }

        void SendMixedCommands(CommandRelay relay)
        {
            var world = GameBootstrap.World;

            // 1) 10 条移动：玩家1 的存活单位（门控刚开，单位远隔未接战，应能凑齐）
            int sendTick = world.Tick;
            int moved = 0;
            foreach (var u in world.Combat.Units)
            {
                if (moved >= MoveCommands) break;
                if (u.OwnerId != 1 || u.IsDead || u.IsBuilding) continue;
                relay.SendCommand(new PlayerCommand
                {
                    Kind = CommandKind.Move,
                    PlayerId = relay.LocalPlayerId,
                    Tick = sendTick,
                    IntA = u.Id,
                    StrA = "",
                    X = MoveOnly ? u.Position.x : -120f + moved * 8f,
                    Y = MoveOnly ? u.Position.y - 80f : 200f
                });
                moved++;
            }

            if (MoveOnly)
            {
                Debug.Log($"[MoveTest] Client sent Move={moved}");
                return;
            }

            // 2) 2 条训练：rifle（60/个），落点为玩家1 出生点
            var spawn = MapBuilder.PlayerSpawn(1);
            for (int i = 0; i < 2; i++)
            {
                relay.SendCommand(new PlayerCommand
                {
                    Kind = CommandKind.Train,
                    PlayerId = relay.LocalPlayerId,
                    Tick = sendTick,
                    StrA = "rifle",
                    X = spawn.x + i * 30f,
                    Y = spawn.y
                });
            }

            // 3) 1 条建造：bunker（300），落在出生点侧后方，地图 ±1024 内
            relay.SendCommand(new PlayerCommand
            {
                Kind = CommandKind.Build,
                PlayerId = relay.LocalPlayerId,
                Tick = sendTick,
                StrA = "bunker",
                X = spawn.x + 90f,
                Y = spawn.y - 90f
            });

            // 4) 1 张卡牌：french_salute。训练改为入队后出生点附近不再立刻出现新兵，
            // 目标改为主基地，保证延迟落地时仍满足 castRange<=20。
            var hq = MapBuilder.PlayerHq(1);
            relay.SendCommand(new PlayerCommand
            {
                Kind = CommandKind.Card,
                PlayerId = relay.LocalPlayerId,
                Tick = sendTick,
                StrA = CardId,
                X = hq.x,
                Y = hq.y
            });

            Debug.Log($"[RpcTest] Client 发送混合指令：Move={moved} Train=2 Build=1 Card=1({CardId})" +
                      $"（基线 units={_baseUnits} buildings={_baseBuildings} tactical={_baseTactical} castLog={_baseCastLog}）");
        }

        void ReportLocalState(CommandRelay relay)
        {
            var world = GameBootstrap.World;
            var (units, buildings) = CountPlayer1(world);
            var (tactical, castLog) = CountCardState(world);
            string role = relay.IsHost ? "Host" : "Client";
            Debug.Log($"[RpcTest] {role} 本地统计 玩家1: 战斗单位={units} 建筑={buildings} " +
                      $"战术点={tactical}(基线{_baseTactical},期望{_baseTactical - CardCost}) " +
                      $"CastLog={castLog}(基线{_baseCastLog}) " +
                      $"（单位基线 units={_baseUnits} buildings={_baseBuildings}）");
        }

        static (int units, int buildings) CountPlayer1(GameWorld world)
        {
            int units = world.Combat.Units.Count(u => u.OwnerId == 1 && !u.IsDead && !u.IsBuilding);
            int buildings = world.Combat.Units.Count(u => u.OwnerId == 1 && !u.IsDead && u.IsBuilding);
            return (units, buildings);
        }

        static (int tactical, int castLog) CountCardState(GameWorld world)
        {
            int tactical = world.Economy.TacticalPoints.TryGetValue(1, out var t) ? t : -1;
            int castLog = world.Cards.CastLog.Count(c => c.owner == 1);
            return (tactical, castLog);
        }
    }
}
