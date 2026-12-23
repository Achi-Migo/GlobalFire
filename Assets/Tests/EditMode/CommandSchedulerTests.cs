using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// CommandScheduler 测试：验证已确认指令只在盖章 tick 生效，且两端由同一帧、
    /// 同一顺序应用。这是 M3-2（tick 对齐）的正确性依据，也是 checksum 心跳
    /// 能产生有意义比对结果的前提。
    /// </summary>
    public class CommandSchedulerTests : GameTestBase
    {
        GameWorld OneWorld(ulong seed)
        {
            var w = NewWorld(seed, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            // 必须放 HQ：否则 CheckEndConditions 第一步就判定 hq_destroyed 结束，
            // IsOver=true 后 Step 不再推进，Tick 永远停在 0，盖章指令永远不会到期。
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            return w;
        }

        [Test]
        public void 指令只在盖章tick生效且双端一致()
        {
            // 注意：UnitRuntime._nextId 是进程级静态计数器，同进程内两个世界会共享它。
            // 训练会 Spawn 新单位并消耗该计数，因此两个世界必须「各自完整跑完」再对比，
            // 各自起点都 ResetIds；交错推进会让两端新单位拿到不同 Id，校验和必然不等
            //（真实双进程各自独立进程，不存在此问题，这里只是单测的构造约束）。
            var a = RunTrainAt40();
            var b = RunTrainAt40();

            Assert.AreEqual(WorldChecksum.Compute(a), WorldChecksum.Compute(b),
                "两端在同一帧执行同一条指令后，世界校验和必须相同");
        }

        /// <summary>
        /// 构造一个世界，塞入盖章 tick=40 的步枪兵训练指令，推进到 tick 40 并执行。
        /// 返回该世界；同时通过 RunTrainAt40.Probe 暴露中间断言所需的数据。
        /// </summary>
        GameWorld RunTrainAt40()
        {
            UnitRuntime.ResetIds();
            var w = OneWorld(909);

            var spawn = MapBuilder.PlayerSpawn(0);
            var cmd = CommandCodec.FromTrain(new TrainCommand
            {
                PlayerId = 0, Tick = 40, DefId = "rifle", SpawnX = spawn.x, SpawnY = spawn.y
            });

            var sched = new CommandScheduler();
            sched.Enqueue(cmd);
            var exec = new CommandExecutor(w);

            // 推进到 tick 39：盖章 tick 未到，不应产生新单位
            Advance(w, 39);
            int before = w.Combat.CountAlive(0);
            var (ap0, rj0, late0) = sched.ExecuteDue(w, exec);
            Assert.AreEqual(0, ap0, "tick 39 时指令尚未到期，不应执行");
            Assert.AreEqual(0, rj0);
            Assert.AreEqual(0, late0, "不应有迟到指令");
            Assert.AreEqual(before, w.Combat.CountAlive(0), "未到期时不应产生新单位");

            // 再推进 1 步到 tick 40：同一帧到期并执行
            Advance(w, 1);
            Assert.AreEqual(40, w.Tick, "前置：应已推进到盖章 tick");
            var (ap1, rj1, late1) = sched.ExecuteDue(w, exec);
            Assert.AreEqual(1, ap1, "tick 40 应执行该训练指令");
            Assert.AreEqual(0, rj1);
            Assert.AreEqual(0, late1, "按时执行不应记迟到");
            Assert.AreEqual(before, w.Combat.CountAlive(0), "训练指令到期后应先入队");
            Assert.AreEqual(1, w.GetProductionQueue(0).Count);
            int ticksRequired = Mathf.RoundToInt(w.Data.Unit("rifle").buildTime / w.Clock.FixedStep);
            Advance(w, ticksRequired);
            Assert.AreEqual(before + 1, w.Combat.CountAlive(0), "buildTime 到期后应产生 1 个新单位");
            Assert.AreEqual(0, sched.PendingCount, "执行后队列应清空");

            return w;
        }

        [Test]
        public void 同一tick的多条指令按入队顺序执行()
        {
            var w = OneWorld(313);
            var u = w.Combat.Spawn("rifle", 0, new Vector2(-100f, -100f));
            var exec = new CommandExecutor(w);
            var sched = new CommandScheduler();

            var first = CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = 10, UnitId = u.Id, TargetX = -400f, TargetY = -400f
            });
            var second = CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = 10, UnitId = u.Id, TargetX = -700f, TargetY = -700f
            });
            sched.Enqueue(first);
            sched.Enqueue(second);

            Advance(w, 10);
            var (applied, rejected, late) = sched.ExecuteDue(w, exec);
            Assert.AreEqual(2, applied, "同 tick 两条移动指令都应执行");
            Assert.AreEqual(0, rejected);
            Assert.AreEqual(0, late);

            // 后入队的指令应最后生效（写指针压缩不能颠倒顺序）
            Assert.AreEqual(new Vector2(-700f, -700f), u.MoveTarget,
                "最终目标应是后入队的第二条指令");
            Assert.IsTrue(u.HasMoveOrder);
        }

        [Test]
        public void 迟到指令仍执行并标记late()
        {
            var w = OneWorld(77);
            var u = w.Combat.Spawn("rifle", 0, new Vector2(-50f, -50f));
            var exec = new CommandExecutor(w);
            var sched = new CommandScheduler();

            Advance(w, 20);   // 本地已到 tick 20

            sched.Enqueue(CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = 10, UnitId = u.Id, TargetX = 300f, TargetY = 300f
            }));

            var (applied, rejected, late) = sched.ExecuteDue(w, exec);
            Assert.AreEqual(1, applied, "迟到指令应执行而不是丢弃（丢弃会静默分叉）");
            Assert.AreEqual(0, rejected);
            Assert.AreEqual(1, late, "本地 tick 已越过盖章值时应记 late");
            Assert.AreEqual(new Vector2(300f, 300f), u.MoveTarget);
        }

        [Test]
        public void 未到期指令保留在队列()
        {
            var w = OneWorld(555);
            var exec = new CommandExecutor(w);
            var sched = new CommandScheduler();

            sched.Enqueue(CommandCodec.FromMove(new MoveCommand
            {
                PlayerId = 0, Tick = 100, UnitId = 1, TargetX = 0f, TargetY = 0f
            }));

            var (applied, _, _) = sched.ExecuteDue(w, exec);
            Assert.AreEqual(0, applied);
            Assert.AreEqual(1, sched.PendingCount, "未到期指令必须留在队列等待");

            Advance(w, 100);
            var (applied2, _, _) = sched.ExecuteDue(w, exec);
            Assert.AreEqual(1, applied2, "tick 追上后应执行");
            Assert.AreEqual(0, sched.PendingCount, "执行后队列应清空");
        }
    }
}
