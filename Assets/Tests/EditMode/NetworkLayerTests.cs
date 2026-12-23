using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// 网络层测试。全部基于 mock，不依赖 Photon SDK 或真实服务器。
    /// 这样在拿到 SDK 之前就能把协议、状态机、校验逻辑验证到位。
    /// </summary>
    public class NetworkLayerTests
    {
        // -------------------------------------------- Photon 配置

        [Test]
        public void AppId格式校验有效()
        {
            Assert.IsTrue(PhotonConfig.LooksValid("2547b7c2-e593-408c-a431-632c6f0d4725"));

            Assert.IsFalse(PhotonConfig.LooksValid(""), "空串应无效");
            Assert.IsFalse(PhotonConfig.LooksValid(null), "null 应无效");
            Assert.IsFalse(PhotonConfig.LooksValid("2547b7c2e593408ca431632c6f0d4725"), "缺连字符应无效");
            Assert.IsFalse(PhotonConfig.LooksValid("2547b7c2-e593-408c-a431-632c6f0d472"), "长度不足应无效");
            Assert.IsFalse(PhotonConfig.LooksValid("2547b7c2-e593-408c-a431-632c6f0d472z"), "含非法字符应无效");
        }

        [Test]
        public void 未配置AppId时可检测()
        {
            // 测试环境下通常没有配置，但即使配置了也不影响本断言的意义：
            // 只要 IsConfigured 与 AppId 非空一致即可
            Assert.AreEqual(!string.IsNullOrEmpty(PhotonConfig.AppId), PhotonConfig.IsConfigured,
                "IsConfigured 应与 AppId 非空一致");
        }

        [Test]
        public void 默认走Host模式()
        {
            // 原型阶段默认 Host 模式（玩家当主机，零服务器成本）
            Assert.IsTrue(PhotonConfig.UseHostMode, "默认应为 Host 模式");
        }

        // -------------------------------------------- 状态机

        [Test]
        public void 正常状态迁移链路()
        {
            var sm = new SessionStateMachine();
            Assert.AreEqual(SessionState.Offline, sm.State);

            Assert.IsTrue(sm.TryTransition(SessionState.Lobby));
            Assert.IsTrue(sm.TryTransition(SessionState.Connecting));
            Assert.IsTrue(sm.TryTransition(SessionState.InMatch));
            Assert.IsTrue(sm.TryTransition(SessionState.Ended));
            Assert.IsTrue(sm.TryTransition(SessionState.Offline));
        }

        [Test]
        public void 非法状态迁移被拒绝()
        {
            var sm = new SessionStateMachine();
            // 不能从 Offline 直接跳 InMatch
            Assert.IsFalse(sm.TryTransition(SessionState.InMatch), "Offline → InMatch 应被拒绝");
            Assert.AreEqual(SessionState.Offline, sm.State, "非法迁移不应改变状态");
            Assert.That(sm.LastError, Does.Contain("非法"), "应记录错误原因");
        }

        [Test]
        public void 状态变化回调被触发()
        {
            var sm = new SessionStateMachine();
            SessionState from = SessionState.Offline, to = SessionState.Offline;
            int calls = 0;
            sm.StateChanged += (f, t) => { from = f; to = t; calls++; };

            sm.TryTransition(SessionState.Lobby);
            Assert.AreEqual(1, calls);
            Assert.AreEqual(SessionState.Offline, from);
            Assert.AreEqual(SessionState.Lobby, to);

            // 非法迁移不应触发回调
            sm.TryTransition(SessionState.InMatch);
            Assert.AreEqual(1, calls, "非法迁移不应触发回调");
        }

        [Test]
        public void 任意状态可进入掉线()
        {
            foreach (var s in new[] { SessionState.Offline, SessionState.Lobby,
                                      SessionState.Connecting, SessionState.InMatch })
            {
                var sm = new SessionStateMachine();
                // 驱动到目标状态
                if (s != SessionState.Offline) sm.TryTransition(SessionState.Lobby);
                if (s == SessionState.Connecting) sm.TryTransition(SessionState.Connecting);
                if (s == SessionState.InMatch)
                {
                    sm.TryTransition(SessionState.Connecting);
                    sm.TryTransition(SessionState.InMatch);
                }

                sm.Fail("网络中断");
                Assert.AreEqual(SessionState.Disconnected, sm.State, $"从 {s} 应能进入掉线");
                Assert.AreEqual("网络中断", sm.LastError);
            }
        }

        [Test]
        public void 掉线后可按原流程恢复连接()
        {
            var sm = new SessionStateMachine();
            sm.TryTransition(SessionState.Lobby);
            sm.TryTransition(SessionState.Connecting);
            sm.Fail("超时");

            Assert.AreEqual(SessionState.Disconnected, sm.State);
            Assert.IsTrue(sm.TryTransition(SessionState.Lobby), "掉线应能回大厅");
            Assert.IsTrue(sm.TryTransition(SessionState.Connecting), "应能重新连接");
        }

        // -------------------------------------------- 指令编解码

        [Test]
        public void 移动指令编解码无损()
        {
            var move = new MoveCommand { PlayerId = 0, Tick = 42, UnitId = 7, TargetX = 120.5f, TargetY = -330f };
            var generic = CommandCodec.FromMove(move);
            var back = CommandCodec.ToMove(generic);

            Assert.AreEqual(move.PlayerId, back.PlayerId);
            Assert.AreEqual(move.Tick, back.Tick);
            Assert.AreEqual(move.UnitId, back.UnitId);
            Assert.AreEqual(move.TargetX, back.TargetX);
            Assert.AreEqual(move.TargetY, back.TargetY);
        }

        [Test]
        public void 各指令类型标记正确()
        {
            Assert.AreEqual(CommandKind.Move, CommandCodec.FromMove(new MoveCommand()).Kind);
            Assert.AreEqual(CommandKind.Train, CommandCodec.FromTrain(new TrainCommand { DefId = "rifle" }).Kind);
            Assert.AreEqual(CommandKind.Build, CommandCodec.FromBuild(new BuildCommand { DefId = "bunker" }).Kind);
            Assert.AreEqual(CommandKind.Card, CommandCodec.FromCard(new CardCommand { CardId = "tea_time" }).Kind);
        }

        [Test]
        public void 训练指令保留字符串字段()
        {
            var g = CommandCodec.FromTrain(new TrainCommand { PlayerId = 1, DefId = "tank", SpawnX = 10f, SpawnY = 20f });
            Assert.AreEqual("tank", g.StrA);
            Assert.AreEqual(1, g.PlayerId);
            Assert.AreEqual(10f, g.X);
            Assert.AreEqual(20f, g.Y);
        }

        // -------------------------------------------- 指令校验

        [Test]
        public void 合法指令通过校验()
        {
            var v = new CommandValidator();
            var cmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 10, UnitId = 1, TargetX = 50f, TargetY = 50f });
            Assert.IsNull(v.Validate(cmd, authoritativeTick: 10));
        }

        [Test]
        public void 非法玩家号被拒绝()
        {
            var v = new CommandValidator();
            var cmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 5 });
            Assert.IsNotNull(v.Validate(cmd, 10), "玩家号越界应被拒绝");

            cmd = CommandCodec.FromMove(new MoveCommand { PlayerId = -1 });
            Assert.IsNotNull(v.Validate(cmd, 10), "负数玩家号应被拒绝");
        }

        [Test]
        public void 未来tick指令被拒绝()
        {
            var v = new CommandValidator();
            var cmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 100 });
            Assert.IsNotNull(v.Validate(cmd, authoritativeTick: 10),
                "远超服务端 tick 的指令应被拒绝（防作弊）");

            var ok = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 11 });
            Assert.IsNull(v.Validate(ok, 10), "轻微超前应容忍（网络抖动）");
        }

        [Test]
        public void 越界坐标被拒绝()
        {
            var v = new CommandValidator();
            var cmd = CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = 5, TargetX = MapBuilder.Half + 100f, TargetY = 0f
            });
            Assert.IsNotNull(v.Validate(cmd, 5), "坐标超出地图应被拒绝");
        }

        [Test]
        public void 单tick指令过多被拒绝()
        {
            var v = new CommandValidator();
            v.MaxCommandsPerTick = 3;

            for (int i = 0; i < 3; i++)
            {
                var okCmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 1, UnitId = i });
                Assert.IsNull(v.Validate(okCmd, 1), $"第 {i + 1} 条应通过");
            }

            var over = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 1 });
            Assert.IsNotNull(v.Validate(over, 1), "超出上限应被拒绝");
        }

        [Test]
        public void 旧tick计数可清理()
        {
            var v = new CommandValidator();
            for (int i = 0; i < 2; i++)
                v.Validate(CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 3 }), 3);

            v.PruneBefore(4);

            // 清理后旧 tick 不再占用配额，新 tick 正常
            var cmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 10 });
            Assert.IsNull(v.Validate(cmd, 10));
        }

        [Test]
        public void 同一权威tick内伪造客户端tick不能绕过限流()
        {
            var v = new CommandValidator();
            v.MaxCommandsPerTick = 3;
            for (int i = 0; i < 3; i++)
            {
                var okCmd = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 1 + i, UnitId = i });
                Assert.IsNull(v.Validate(okCmd, 20), $"第 {i + 1} 条应通过");
            }
            var over = CommandCodec.FromMove(new MoveCommand { PlayerId = 0, Tick = 99 });
            Assert.IsNotNull(v.Validate(over, 20), "同一权威 tick 内更换客户端 tick 仍应被限流");
        }

        // -------------------------------------------- 指令执行

        [Test]
        public void 移动指令被执行()
        {
            var w = NewWorld();
            var u = w.Combat.Spawn("rifle", 0, Vector2.zero);
            var exec = new CommandExecutor(w);

            var cmd = CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = w.Tick, UnitId = u.Id, TargetX = 100f, TargetY = 50f
            });

            Assert.IsTrue(exec.Execute(cmd));
            Assert.IsTrue(u.HasMoveOrder);
            Assert.AreEqual(new Vector2(100f, 50f), u.MoveTarget);
        }

        [Test]
        public void 越权操作他人单位被拒绝()
        {
            var w = NewWorld();
            var mine = w.Combat.Spawn("rifle", 0, Vector2.zero);
            var theirs = w.Combat.Spawn("rifle", 1, Vector2.one);
            var exec = new CommandExecutor(w);

            // 玩家 0 试图操作玩家 1 的单位
            var cmd = CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = w.Tick, UnitId = theirs.Id, TargetX = 0f, TargetY = 0f
            });

            Assert.IsFalse(exec.Execute(cmd), "越权指令应被拒绝");
            Assert.IsFalse(theirs.HasMoveOrder, "敌方单位不应被操控");
        }

        [Test]
        public void 训练指令被执行()
        {
            var w = NewWorld();
            w.Economy.Resources[0] = 2000;
            var exec = new CommandExecutor(w);

            var before = w.Combat.CountAlive(0);
            var cmd = CommandCodec.FromTrain(new TrainCommand
            {
                PlayerId = 0, Tick = w.Tick, DefId = "rifle", SpawnX = 0f, SpawnY = 0f
            });

            Assert.IsTrue(exec.Execute(cmd));
            Assert.AreEqual(before, w.Combat.CountAlive(0), "训练指令应先入队，不得立刻出兵");
            Assert.AreEqual(1, w.GetProductionQueue(0).Count);
        }

        [Test]
        public void 资源不足的训练指令执行失败()
        {
            var w = NewWorld();
            w.Economy.Resources[0] = 1;
            var exec = new CommandExecutor(w);

            var cmd = CommandCodec.FromTrain(new TrainCommand
            {
                PlayerId = 0, Tick = w.Tick, DefId = "tank", SpawnX = 0f, SpawnY = 0f
            });

            Assert.IsFalse(exec.Execute(cmd));
        }

        [Test]
        public void 卡牌指令被执行()
        {
            var w = NewWorld();
            w.Economy.TacticalPoints[0] = 2000;
            var enemy = w.Combat.Spawn("rifle", 1, Vector2.zero);

            var exec = new CommandExecutor(w);
            var cmd = CommandCodec.FromCard(new CardCommand
            {
                PlayerId = 0, Tick = w.Tick, CardId = "french_salute", TargetX = 0f, TargetY = 0f
            });

            Assert.IsTrue(exec.Execute(cmd));
            Assert.Greater(enemy.StunUntil, w.Clock.Now, "敌方应被眩晕");
        }

        [Test]
        public void 显式移动指令清除旧目标实现撤退()
        {
            var w = NewWorld();
            var mine = w.Combat.Spawn("rifle", 0, Vector2.zero);
            var enemy = w.Combat.Spawn("rifle", 1, new Vector2(5, 0));
            mine.TargetUnitId = enemy.Id;

            var exec = new CommandExecutor(w);
            var cmd = CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = w.Tick, UnitId = mine.Id, TargetX = -30f, TargetY = -30f
            });

            Assert.IsTrue(exec.Execute(cmd));
            Assert.AreEqual(-1, mine.TargetUnitId, "显式移动撤退应解除旧接敌锁定");
            Assert.IsTrue(mine.HasMoveOrder);
        }

        [Test]
        public void 集火攻击指令锁定敌方目标()
        {
            var w = NewWorld();
            var mine = w.Combat.Spawn("tank", 0, Vector2.zero);
            var enemy = w.Combat.Spawn("tank", 1, new Vector2(20, 20));
            var exec = new CommandExecutor(w);

            var cmd = new PlayerCommand
            {
                Kind = CommandKind.Move, PlayerId = 0, Tick = w.Tick,
                IntA = mine.Id, StrA = $"atk:{enemy.Id}", X = enemy.Position.x, Y = enemy.Position.y
            };

            Assert.IsTrue(exec.Execute(cmd));
            Assert.AreEqual(enemy.Id, mine.TargetUnitId, "集火指令应锁定敌方单位");
        }

        [Test]
        public void 未知兵种训练指令安全拒绝不抛异常()
        {
            var w = NewWorld();
            var exec = new CommandExecutor(w);
            var cmd = CommandCodec.FromTrain(new TrainCommand
            {
                PlayerId = 0, Tick = w.Tick, DefId = "nonexistent_unit", SpawnX = 0f, SpawnY = 0f
            });
            Assert.IsFalse(exec.Execute(cmd));
        }

        [Test]
        public void 混合自检指令在标准开局世界可全部执行()
        {
            var w = NewWorld();
            MapBuilder.BuildWithNav(w, out _);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var spawn = MapBuilder.PlayerSpawn(1);
            var ids = new System.Collections.Generic.List<int>();
            ids.Add(w.Combat.Spawn("miner", 1, spawn + new Vector2(-20f, 0f)).Id);
            ids.Add(w.Combat.Spawn("miner", 1, spawn + new Vector2(20f, 0f)).Id);
            for (int i = 0; i < 8; i++)
            {
                var ox = (i - 3.5f) * 60f;
                var u = w.Combat.Spawn(i % 2 == 0 ? "tank" : "rifle", 1, spawn + new Vector2(-ox, -60f));
                ids.Add(u.Id);
            }
            w.Economy.Resources[1] = 800;
            w.Economy.TacticalPoints[1] = 300;
            for (int t = 0; t < 70; t++) w.Step();
            var exec = new CommandExecutor(w);
            int moved = 0;
            foreach (var id in ids)
            {
                if (moved >= 10) break;
                Assert.IsTrue(exec.Execute(new PlayerCommand
                {
                    Kind = CommandKind.Move, PlayerId = 1, IntA = id, X = -120f + moved * 8f, Y = 200f
                }), "Move " + id);
                moved++;
            }
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Train, PlayerId = 1, StrA = "rifle", X = spawn.x, Y = spawn.y }), "Train1");
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Train, PlayerId = 1, StrA = "rifle", X = spawn.x + 30f, Y = spawn.y }), "Train2");
            Assert.IsTrue(w.CanBuildAt(1, "bunker", new Vector2(spawn.x + 90f, spawn.y - 90f)), "CanBuild bunker");
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Build, PlayerId = 1, StrA = "bunker", X = spawn.x + 90f, Y = spawn.y - 90f }), "Build");
            var hq = MapBuilder.PlayerHq(1);
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Card, PlayerId = 1, StrA = "french_salute", X = hq.x, Y = hq.y }), "Card");
        }

        static GameWorld NewWorld()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            var w = new GameWorld(data, 910);
            w.AddPlayer(0, "china", "A");
            w.AddPlayer(1, "italy", "B");
            return w;
        }
    }
}
