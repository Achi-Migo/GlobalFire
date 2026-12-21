using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Units;
using GlobalFire.UI;

namespace GlobalFire.Tests
{
    /// <summary>
    /// 编队系统（ControlGroup）纯逻辑测试：编入/加入/选中/死亡清理。
    /// 键位决策：Ctrl+数字编入（替换）、Ctrl+Shift+数字加入、裸数字选中组。
    /// </summary>
    public class ControlGroupTests
    {
        [Test]
        public void 编入组后成员可读出()
        {
            var groups = new ControlGroups(10);
            groups.Assign(0, 1, additive: false);   // 替换：组内只有 1
            groups.Assign(0, 2, additive: true);    // 加入：组内 1、2

            Assert.AreEqual(2, groups.Members(0).Count);
            CollectionAssert.AreEqual(new[] { 1, 2 }, groups.Members(0));
        }

        [Test]
        public void 替换语义编入会清空旧成员()
        {
            var groups = new ControlGroups(10);
            groups.Assign(1, 10, additive: false);
            groups.Assign(1, 11, additive: false);
            groups.Assign(1, 12, additive: false);   // 替换：清空后只留 12

            CollectionAssert.AreEqual(new[] { 12 }, groups.Members(1));
        }

        [Test]
        public void 加入语义保留旧成员并去重()
        {
            var groups = new ControlGroups(10);
            groups.Assign(2, 20, additive: false);
            groups.Assign(2, 21, additive: true);
            groups.Assign(2, 20, additive: true);   // 重复加入不产生第二条

            CollectionAssert.AreEqual(new[] { 20, 21 }, groups.Members(2));
        }

        [Test]
        public void 组号越界与非法单位号被忽略()
        {
            var groups = new ControlGroups(10);
            groups.Assign(-1, 1, false);
            groups.Assign(10, 1, false);
            groups.Assign(0, 0, false);
            groups.Assign(0, -5, false);
            Assert.IsFalse(groups.HasAnyMember());
        }

        [Test]
        public void 死亡清理按存活名单移除成员()
        {
            var groups = new ControlGroups(10);
            groups.Assign(0, 1, false);
            groups.Assign(0, 2, true);
            groups.Assign(0, 3, true);

            var alive = new HashSet<int> { 1, 3 };
            int removed = groups.PruneAlive(alive);

            Assert.AreEqual(1, removed);
            CollectionAssert.AreEqual(new[] { 1, 3 }, groups.Members(0));
        }

        [Test]
        public void 全灭组不再含存活单位()
        {
            var groups = new ControlGroups(10);
            groups.Assign(3, 7, false);
            groups.PruneAlive(new HashSet<int>());

            Assert.IsFalse(groups.HasAlive(3, new HashSet<int>()));
            Assert.AreEqual(0, groups.Members(3).Count);
        }

        [Test]
        public void 空组选中返回空成员表()
        {
            var groups = new ControlGroups(10);
            Assert.AreEqual(0, groups.Members(5).Count);
            Assert.IsFalse(groups.HasAnyMember());
        }

        [Test]
        public void 组数上限受构造参数约束()
        {
            var groups = new ControlGroups(3);
            groups.Assign(2, 1, false);
            groups.Assign(3, 2, false);   // 越界：忽略
            Assert.AreEqual(1, groups.Members(2).Count);
            Assert.AreEqual(0, groups.Members(3).Count);
        }
    }

    /// <summary>
    /// 攻击移动（attack-move）逻辑测试：
    /// 移动中索敌触发 / 到达清除 / 双端指令一致性（CommandExecutor 同一份代码）。
    /// </summary>
    public class AttackMoveTests : GameTestBase
    {
        /// <summary>
        /// 可推进的战斗世界：地图 + 双方 hq（避免 CheckEndConditions 因
        /// "无 hq 且全灭"提前判负，Step 空转）。hq 放在地图两端，与测试单位拉开距离。
        /// </summary>
        GameWorld NewCombatWorld()
        {
            var w = NewWorld(4242, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            return w;
        }

        [Test]
        public void 攻击移动指令经执行器写入独立状态()
        {
            var w = NewCombatWorld();
            var u = w.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            var exec = new CommandExecutor(w);
            var cmd = CommandCodec.FromAttackMove(new AttackMoveCommand
            {
                PlayerId = 0, Tick = 1, UnitId = u.Id, TargetX = 100f, TargetY = 100f
            });

            Assert.IsTrue(exec.Execute(cmd));
            Assert.IsTrue(u.HasAttackMoveOrder);
            Assert.IsFalse(u.HasMoveOrder);
            Assert.AreEqual(-1, u.TargetUnitId);
            Assert.AreEqual(new Vector2(100f, 100f), u.AttackMoveTarget);
        }

        [Test]
        public void 攻击移动越权与无效单位被拒绝()
        {
            var w = NewCombatWorld();
            var u = w.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            var exec = new CommandExecutor(w);

            // 越权：玩家 1 指挥玩家 0 的单位
            Assert.IsFalse(exec.Execute(CommandCodec.FromAttackMove(new AttackMoveCommand
            {
                PlayerId = 1, Tick = 1, UnitId = u.Id, TargetX = 10f, TargetY = 10f
            })));
            // 不存在单位
            Assert.IsFalse(exec.Execute(CommandCodec.FromAttackMove(new AttackMoveCommand
            {
                PlayerId = 0, Tick = 1, UnitId = 9999, TargetX = 10f, TargetY = 10f
            })));
            Assert.IsFalse(u.HasAttackMoveOrder);
        }

        [Test]
        public void 移动中遇敌自动开火_击杀后继续前往目标点()
        {
            var w = NewCombatWorld();
            // 步枪兵射程 12；从 (0,0) 攻击移动到 (60,0)，途中 (30,0) 放一个敌方步枪兵。
            // 交战模型：双方都会索敌（我方沿路索敌半径=射程×1.5=24，敌方自由索敌半径=4×视野=64），
            // 互相前压到射程内（距离≈12）对射；我方击杀敌人后攻击移动状态保留、继续前往 (60,0)。
            var u = w.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            var enemy = w.Combat.Spawn("rifle", 1, new Vector2(30f, 0f));
            u.HasAttackMoveOrder = true;
            u.AttackMoveTarget = new Vector2(60f, 0f);

            bool engaged = false;
            bool killed = false;
            for (int i = 0; i < 600 && !w.IsOver; i++)
            {
                w.Step();
                if (u.TargetUnitId == enemy.Id && !engaged) engaged = true;
                if (enemy.IsDead) { killed = true; break; }
            }

            Assert.IsTrue(engaged, "沿路索敌必须触发攻击");
            Assert.IsTrue(killed, "攻击移动单位必须能击杀途经敌人");
            // 击杀后攻击移动状态应保留（继续前往目标点），且单位已推进到交战位置附近
            Assert.IsTrue(u.HasAttackMoveOrder, "击杀后攻击移动状态应保留");
            // 交战点≈x=9.2（双方前压到射程内对射），单位应已离开起点推进到交战区域
            Assert.Greater(u.Position.x, 5f, "单位应已推进到交战位置");
        }

        [Test]
        public void 纯移动与攻击移动语义区分_无敌人时纯移动直达目标点()
        {
            // 既有实现里移动指令的单位仍会被 4 倍射程索敌（红警式"移动中遭遇战"），
            // 因此"不索敌"语义用无敌人场景验证：纯移动直达目标点、不产生攻击目标。
            var w = NewCombatWorld();
            var u = w.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            u.HasMoveOrder = true;
            u.MoveTarget = new Vector2(60f, 0f);

            // rifle speed=4.0，step=0.1s：60 单位需 150 tick；给 200 tick 余量
            for (int i = 0; i < 200 && u.HasMoveOrder; i++) w.Step();

            Assert.IsFalse(u.HasMoveOrder, "前置：移动应已到达");
            Assert.AreEqual(-1, u.TargetUnitId, "无敌人时纯移动不得产生攻击目标");
            Assert.AreEqual(60f, u.Position.x, 1.5f, "纯移动到达目标点即停");
        }

        [Test]
        public void 到达阈值内清除攻击移动状态()
        {
            var w = NewCombatWorld();
            float arrive = w.AttackMoveArriveDist;   // 数据表阈值（含钳制，(0,1]）
            var u = w.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            u.HasAttackMoveOrder = true;
            u.AttackMoveTarget = new Vector2(20f, 0f);

            // rifle speed=4.0：20 单位需 50 tick；给 200 tick 余量
            bool cleared = false;
            for (int i = 0; i < 200 && !cleared; i++)
            {
                w.Step();
                if (!u.HasAttackMoveOrder) cleared = true;
            }

            Assert.IsTrue(cleared, "到达目标点必须清除攻击移动状态");
            Assert.LessOrEqual((u.Position - u.AttackMoveTarget).magnitude, arrive + 1f,
                "清除时单位应位于目标点附近");
        }

        [Test]
        public void 双端指令一致性_同指令双世界推演结果相同()
        {
            // 联机语义基础：同一指令在两个独立世界推演，结果必须逐字段一致。
            // 用"同一世界重放"避免跨世界 id 序列差异（MapBuilder/经济初始化可能
            // 消耗不同数量的 UnitRuntime id，导致双世界 id 不对应）。
            // 做法：世界 A 跑指令+推演 → 记录状态；重建世界 B（同种子同序列）
            // 重放同一指令+推演 → 状态必须与 A 完全一致。
            UnitRuntime.ResetIds();
            var a = NewCombatWorld();
            var ua = a.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            a.Combat.Spawn("rifle", 1, new Vector2(25f, 0f));
            var cmd = CommandCodec.FromAttackMove(new AttackMoveCommand
            {
                PlayerId = 0, Tick = 1, UnitId = ua.Id, TargetX = 80f, TargetY = 0f
            });
            Assert.IsTrue(new CommandExecutor(a).Execute(cmd));
            Advance(a, 150);
            var (aAm, aTarget, aTgt, aPos, aHp) =
                (ua.HasAttackMoveOrder, ua.AttackMoveTarget, ua.TargetUnitId, ua.Position, ua.Hp);

            // 重放：重建世界并执行同一指令序列
            UnitRuntime.ResetIds();
            var b = NewCombatWorld();
            var ub = b.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            b.Combat.Spawn("rifle", 1, new Vector2(25f, 0f));
            Assert.AreEqual(ua.Id, ub.Id, "同种子重放单位 id 必须对应");
            Assert.IsTrue(new CommandExecutor(b).Execute(cmd));
            Advance(b, 150);

            Assert.AreEqual(aAm, ub.HasAttackMoveOrder);
            Assert.AreEqual(aTarget, ub.AttackMoveTarget);
            Assert.AreEqual(aTgt, ub.TargetUnitId);
            Assert.AreEqual(aPos, ub.Position);
            Assert.AreEqual(aHp, ub.Hp);
        }

        [Test]
        public void 攻击移动索敌半径来自数据表()
        {
            var w = NewCombatWorld();
            var u = w.Combat.Spawn("rifle", 0, new Vector2(0, 0));
            float expected = Mathf.Max(u.Def.range, u.Def.view) * Data.Gameplay.attackMoveAcquireFactor;
            Assert.AreEqual(expected, w.AttackMoveAcquireRange(u), 0.001f);
        }

        [Test]
        public void 攻击移动指令编解码往返一致()
        {
            var c = new AttackMoveCommand
            {
                PlayerId = 1, Tick = 77, UnitId = 42, TargetX = -123.5f, TargetY = 456.25f
            };
            var generic = CommandCodec.FromAttackMove(c);
            Assert.AreEqual(CommandKind.AttackMove, generic.Kind);
            var back = CommandCodec.ToAttackMove(generic);
            Assert.AreEqual(c.UnitId, back.UnitId);
            Assert.AreEqual(c.TargetX, back.TargetX);
            Assert.AreEqual(c.TargetY, back.TargetY);
            Assert.AreEqual(c.Tick, back.Tick);
        }
    }

    /// <summary>
    /// 校验和心跳（ChecksumHeartbeat）可测部分：触发条件、同 tick 配对、
    /// 比对回调、异 tick 丢弃。网络交换本身由桥接层负责，这里只测纯逻辑。
    /// </summary>
    public class ChecksumHeartbeatTests : GameTestBase
    {
        /// <summary>
        /// 构造可推进的世界：双方各一个存活单位，避免 CheckEndConditions
        /// 因"无 hq 且全灭"提前判负导致 Step 空转（tick 不增长）。
        /// </summary>
        GameWorld NewProgressWorld()
        {
            var w = NewWorld(9, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("rifle", 0, new Vector2(-100f, -100f));
            w.Combat.Spawn("rifle", 1, new Vector2(100f, 100f));
            return w;
        }

        [Test]
        public void 触发条件为整百tick()
        {
            Assert.IsFalse(ChecksumHeartbeat.ShouldCompute(0));
            Assert.IsFalse(ChecksumHeartbeat.ShouldCompute(1));
            Assert.IsFalse(ChecksumHeartbeat.ShouldCompute(99));
            Assert.IsTrue(ChecksumHeartbeat.ShouldCompute(ChecksumHeartbeat.IntervalTicks));
            Assert.IsTrue(ChecksumHeartbeat.ShouldCompute(ChecksumHeartbeat.IntervalTicks * 3));
        }

        [Test]
        public void 同tick双端值齐备即比对一致()
        {
            var w = NewProgressWorld();
            Advance(w, ChecksumHeartbeat.IntervalTicks);

            uint? mismatch = null, match = null;
            var hb = new ChecksumHeartbeat(
                onMismatch: (t, a, b) => mismatch = a ^ b,
                onMatch: (t, v) => match = v);

            uint local = hb.Tick(w).GetValueOrDefault();
            Assert.AreNotEqual(0u, local);
            Assert.IsNull(match);   // 对端值未到，不应比对

            hb.ReceivePeer(local, w.Tick);   // 同 tick 对端值到达 → 一致
            Assert.IsNotNull(match);
            Assert.IsNull(mismatch);
        }

        [Test]
        public void 同tick双端值不同触发不一致回调()
        {
            var w = NewProgressWorld();
            Advance(w, ChecksumHeartbeat.IntervalTicks);

            // ChecksumHeartbeat 不一致时会 Debug.LogError（NET_CHECKSUM_MISMATCH），
            // EditMode 下未 Expect 的错误日志会被 NUnit 判定为失败，这里显式忽略。
            UnityEngine.TestTools.LogAssert.Expect(LogType.Error,
                new System.Text.RegularExpressions.Regex("NET_CHECKSUM_MISMATCH"));

            uint? mismatched = null;
            var hb = new ChecksumHeartbeat(onMismatch: (t, a, b) => mismatched = a ^ b);

            hb.Tick(w);
            hb.ReceivePeer(0xDEADBEEFu, w.Tick);   // 伪造对端值

            Assert.IsNotNull(mismatched);
            Assert.AreNotEqual(0u, mismatched.Value);
        }

        [Test]
        public void 异tick对端值不触发比对_同tick才生效()
        {
            var w = NewProgressWorld();
            Advance(w, ChecksumHeartbeat.IntervalTicks);

            int compared = 0;
            var hb = new ChecksumHeartbeat(onMatch: (t, v) => compared++);

            hb.Tick(w);   // 本端 tick=100 已计算
            hb.ReceivePeer(123u, w.Tick + ChecksumHeartbeat.IntervalTicks);   // 对端 tick=200
            Assert.AreEqual(0, compared, "异 tick 的对端值不得参与比对");

            // 下一个心跳周期（tick=200）：对端值先到暂存，本端计算后同 tick 配对比对
            Advance(w, ChecksumHeartbeat.IntervalTicks);
            hb.ReceivePeer(WorldChecksum.Compute(w), w.Tick);   // 对端先报 tick=200 的值
            Assert.AreEqual(0, compared, "本端未计算前不得比对");
            hb.Tick(w);
            Assert.AreEqual(1, compared, "同 tick 双端值齐备后才比对");
        }

        [Test]
        public void 非心跳tick不计算()
        {
            var w = NewProgressWorld();
            Advance(w, 37);

            var hb = new ChecksumHeartbeat();
            Assert.IsNull(hb.Tick(w));   // tick=37 非整百
            Assert.IsNull(hb.Tick(w));
        }

        [Test]
        public void 校验和计算不改变世界状态()
        {
            var w = NewProgressWorld();
            Advance(w, ChecksumHeartbeat.IntervalTicks);

            uint before = WorldChecksum.Compute(w);
            var hb = new ChecksumHeartbeat();
            hb.Tick(w);
            uint after = WorldChecksum.Compute(w);

            Assert.AreEqual(before, after, "心跳计算必须只读，不得改变任何世界状态");
        }
    }
}