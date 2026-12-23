using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Runtime;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    public class WorldSnapshotTests : GameTestBase
    {
        [Test]
        public void 空世界快照序列化与反序列化后校验和及后续500tick完全一致()
        {
            var world = NewWorld(12345UL, (0, "china"), (1, "italy"));
            var snap = WorldSnapshot.Capture(world);
            byte[] bytes = snap.ToBytes();
            var parsed = WorldSnapshot.FromBytes(bytes);

            Assert.AreEqual(snap.Tick, parsed.Tick);
            Assert.AreEqual(snap.Checksums, parsed.Checksums);

            var restored = parsed.Restore(Data);
            Assert.AreEqual(WorldChecksum.Compute(world), WorldChecksum.Compute(restored));
            Assert.AreEqual(WorldChecksum.ComputeBreakdown(world), WorldChecksum.ComputeBreakdown(restored));

            for (int t = 0; t < 500; t++)
            {
                world.Step();
                restored.Step();
            }

            Assert.AreEqual(world.Tick, restored.Tick);
            Assert.AreEqual(WorldChecksum.ComputeBreakdown(world), WorldChecksum.ComputeBreakdown(restored));
        }

        [Test]
        public void 激战中途含8阵营与技能队列卡牌3档情报矿车寻路恢复后继续跑500tick校验和完全一致()
        {
            // 8 阵营全覆盖：4 组对阵组合均在激战中途快照、跨字节序列化重建、再步进 500 tick
            var matchups = new (string p0, string p1, ulong seed)[]
            {
                ("china", "italy", 9001UL),
                ("france", "germany", 9002UL),
                ("usa", "russia", 9003UL),
                ("japan", "uk", 9004UL)
            };

            foreach (var (f0, f1, seed) in matchups)
            {
                UnitRuntime.ResetIds();
                var world = NewWorld(seed, (0, f0), (1, f1));
                MapBuilder.BuildWithNav(world, out _);

                world.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
                world.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
                world.RegisterRefinery(0, MapBuilder.PlayerSpawn(0));
                world.RegisterRefinery(1, MapBuilder.PlayerSpawn(1));

                var miner0 = world.Combat.Spawn("miner", 0, MapBuilder.PlayerSpawn(0) + new Vector2(15f, 10f));
                var miner1 = world.Combat.Spawn("miner", 1, MapBuilder.PlayerSpawn(1) - new Vector2(15f, 10f));

                // 双方生成混合兵种并下达绕障碍移动 / 攻击移动指令（触发 Nav A* _paths）
                var exec = new CommandExecutor(world);
                var p0Units = new List<UnitRuntime>();
                var p1Units = new List<UnitRuntime>();
                for (int i = 0; i < 4; i++)
                {
                    var defId = i % 2 == 0 ? "tank" : "rifle";
                    var u0 = world.Combat.Spawn(defId, 0, new Vector2(-340f + i * 25f, -340f));
                    var u1 = world.Combat.Spawn(defId, 1, new Vector2(340f - i * 25f, 340f));
                    p0Units.Add(u0);
                    p1Units.Add(u1);
                }

                // 绕过障碍的路径移动与攻击移动
                Assert.IsTrue(exec.Execute(CommandCodec.FromMove(new MoveCommand
                {
                    PlayerId = 0, Tick = world.Tick, UnitId = p0Units[0].Id, TargetX = 280f, TargetY = 260f
                })));
                Assert.IsTrue(exec.Execute(CommandCodec.FromAttackMove(new AttackMoveCommand
                {
                    PlayerId = 1, Tick = world.Tick, UnitId = p1Units[0].Id, TargetX = -280f, TargetY = -260f
                })));
                Assert.IsTrue(exec.Execute(CommandCodec.FromMoveBatch(new MoveBatchCommand
                {
                    PlayerId = 0, Tick = world.Tick,
                    UnitIds = new[] { p0Units[1].Id, p0Units[2].Id },
                    TargetX = 0f, TargetY = 340f
                })));

                // 先跑 40 tick：矿车进入采矿/返回阶段，单位沿 Nav 路径行进，部分单位接战
                Advance(world, 40);

                // 生产队列（正在倒计时中）
                Assert.NotNull(world.QueueTrainUnit(0, "rifle", MapBuilder.PlayerSpawn(0)));
                Assert.NotNull(world.QueueTrainUnit(1, "tank", MapBuilder.PlayerSpawn(1)));

                // 触发双方阵营主动技能（进入冷却 + 产生单位 Buff / Spawn / ArmorBoost）
                world.TriggerActiveSkill(0, p0Units[0].Position);
                world.TriggerActiveSkill(1, p1Units[0].Position);

                // 补充足够战术点后释放战术卡与 3 档情报卡
                world.Economy.AddTactical(0, 3000);
                world.Economy.AddTactical(1, 3000);
                Assert.IsTrue(world.Cards.TryCast(0, "french_salute", p0Units[0].Position, world.Clock));
                Assert.IsTrue(world.Cards.TryCast(1, "tea_time", p1Units[0].Position, world.Clock));
                Assert.IsTrue(world.Cards.TryCast(0, "mis_fire", p0Units[0].Position, world.Clock));

                Assert.IsTrue(world.Intel.TryPurchase(0, "heat_scan", world.Economy, world.Clock));
                Assert.IsTrue(world.Intel.TryPurchase(0, "spy_satellite", world.Economy, world.Clock));
                Assert.IsTrue(world.Intel.TryPurchase(1, "god_view", world.Economy, world.Clock));

                // 再跑 25 tick 进入激战与技能持续期内
                Advance(world, 25);

                Assert.Greater(world.PathCount, 0, $"{f0}vs{f1} 应存在活动 Nav 路径状态");
                Assert.Greater(world.Intel.Issued.Count, 0, $"{f0}vs{f1} 应存在未过期情报记录");
                Assert.Greater(world.Cards.CastLog.Count, 0, $"{f0}vs{f1} 应存在卡牌释放日志");

                // 捕获快照 → 字节序列化 → 字节反序列化 → 重建全新 GameWorld
                var snap = WorldSnapshot.Capture(world);
                byte[] bytes = snap.ToBytes();
                var parsed = WorldSnapshot.FromBytes(bytes);
                var restored = parsed.Restore(Data);

                var csOrig = WorldChecksum.ComputeBreakdown(world);
                var csRest = WorldChecksum.ComputeBreakdown(restored);
                Assert.AreEqual(csOrig, csRest, $"{f0}vs{f1} 恢复瞬间 5 大子系统与总校验和必须 bit-level 完全一致");
                Assert.AreEqual(miner0.State, restored.Combat.FindById(miner0.Id).State);
                Assert.AreEqual(miner1.CarryFraction, restored.Combat.FindById(miner1.Id).CarryFraction);
                Assert.AreEqual(world.GetProductionQueue(0).Count, restored.GetProductionQueue(0).Count);
                Assert.AreEqual(world.Intel.Issued.Count, restored.Intel.Issued.Count);

                // 双世界独立继续步进 500 tick，在多个检查点对比校验和
                for (int step = 1; step <= 500 && !world.IsOver && !restored.IsOver; step++)
                {
                    world.Step();
                    restored.Step();
                    if (step % 100 == 0 || step == 500)
                    {
                        var bOrig = WorldChecksum.ComputeBreakdown(world);
                        var bRest = WorldChecksum.ComputeBreakdown(restored);
                        Assert.AreEqual(bOrig, bRest,
                            $"{f0}vs{f1} 恢复后继续步进 +{step} tick 出现分叉: {ChecksumRingBuffer.DiagnoseMismatch(in bOrig, in bRest)}");
                    }
                }

                Assert.AreEqual(WorldChecksum.ComputeBreakdown(world), WorldChecksum.ComputeBreakdown(restored),
                    $"{f0}vs{f1} 500 tick 结束时双世界校验和必须 100% 一致");
            }
        }

        [Test]
        public void WorldChecksum补齐漏折叠状态并能通过环形缓存精确定位分叉子系统()
        {
            GameWorld MakeTwin(out GameWorld b)
            {
                UnitRuntime.ResetIds();
                var a = NewWorld(555UL, (0, "china"), (1, "germany"));
                MapBuilder.BuildWithNav(a, out _);
                a.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
                a.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
                var ua = a.Combat.Spawn("tank", 0, new Vector2(-100f, -100f));
                a.MoveStep(ua, new Vector2(100f, 100f), 1f);
                a.QueueTrainUnit(0, "rifle", MapBuilder.PlayerSpawn(0));
                a.Economy.AddTactical(0, 1000);
                a.Intel.TryPurchase(0, "heat_scan", a.Economy, a.Clock);
                a.Cards.TryCast(0, "tea_time", ua.Position, a.Clock);

                b = WorldSnapshot.FromBytes(WorldSnapshot.Capture(a).ToBytes()).Restore(Data);
                return a;
            }

            // 1. 补全漏折叠字段检出：Players / _paths / Intel.Issued / CastLog / _captureEvents / ProductionQueues
            {
                var a = MakeTwin(out var b);
                b.SetPlayerAi(1, true);
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Meta }, da.DiffSubsystems(in db));
            }
            {
                var a = MakeTwin(out var b);
                b.PathFor(b.Combat.Units[0].Id).Cursor++;
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Units }, da.DiffSubsystems(in db));
            }
            {
                var a = MakeTwin(out var b);
                b.Intel.Issued[0].ExpiresAt += 1.0f;
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Meta }, da.DiffSubsystems(in db));
            }
            {
                var a = MakeTwin(out var b);
                b.Cards.CastLog.Add((0, "tea_time", 1.2f));
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Meta }, da.DiffSubsystems(in db));
            }
            {
                var a = MakeTwin(out var b);
                b.Economy.RestoreCaptureEvent(0, 0);
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Points }, da.DiffSubsystems(in db));
            }
            {
                var a = MakeTwin(out var b);
                b.GetProductionQueue(0)[0].RemainingTime -= 0.5f;
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Eco }, da.DiffSubsystems(in db));
            }
            {
                var a = MakeTwin(out var b);
                b.Combat.Rng.NextRaw();
                var da = WorldChecksum.ComputeBreakdown(a);
                var db = WorldChecksum.ComputeBreakdown(b);
                Assert.AreNotEqual(da.Total, db.Total);
                CollectionAssert.AreEqual(new[] { ChecksumSubsystem.Rng }, da.DiffSubsystems(in db));
            }

            // 2. 多 tick 滑动窗口环形缓存：容量淘汰与最早分叉 tick/子系统精确定位
            var wA = MakeTwin(out var wB);
            var ringA = new ChecksumRingBuffer(capacity: 16);
            var ringB = new ChecksumRingBuffer(capacity: 16);

            for (int t = 0; t < 20; t++)
            {
                wA.Step();
                wB.Step();
                if (t == 12)
                {
                    // 在第 12 步只注入 Eco 漂移，随后继续推进 7 个 tick
                    wB.Economy.AddResource(1, 77);
                }
                ringA.Record(wA);
                ringB.Record(wB);
            }

            Assert.AreEqual(16, ringA.Count, "滑动窗口容量满后 Count 应固定为 Capacity");
            Assert.IsFalse(ringA.TryGet(1, out _), "超出滑动窗口的旧 tick 应已被覆盖淘汰");
            Assert.IsTrue(ringA.TryGetLatest(out var latestA));
            Assert.AreEqual(wA.Tick, latestA.Tick);

            Assert.IsTrue(ringA.TryFindFirstDivergence(ringB, out int divergeTick, out var subs, out var detail));
            Assert.AreEqual(13, divergeTick, "应准确定位到注入漂移后的首个分叉 tick");
            CollectionAssert.Contains(subs, ChecksumSubsystem.Eco);
            StringAssert.Contains("Eco", detail);
        }

        [Test]
        public void 分片快照乱序与重复接收重组及端到端自检通道通过()
        {
            var world = NewWorld(2026UL, (0, "usa"), (1, "russia"));
            MapBuilder.BuildWithNav(world, out _);
            world.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            world.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var u0 = world.Combat.Spawn("tank", 0, new Vector2(-120f, -120f));
            world.MoveStep(u0, new Vector2(120f, 120f), 1f);
            world.QueueTrainUnit(0, "rifle", MapBuilder.PlayerSpawn(0));
            Advance(world, 30);

            var snap = WorldSnapshot.Capture(world);
            var bytes = snap.ToBytes();

            // 损坏字节应被完整性校验拒绝
            var corrupted = (byte[])bytes.Clone();
            corrupted[corrupted.Length / 2] ^= 0x5A;
            Assert.IsFalse(WorldSnapshot.TryFromBytes(corrupted, out _, out var corruptErr));
            StringAssert.Contains("snapshot_integrity_mismatch", corruptErr);

            // 使用较小分片尺寸强制拆成多个分片，先投递最后一片+逆序+重复片，验证乱序重组
            var chunks = SnapshotChunker.Split(bytes, snapshotId: 10u, snap.Tick, snap.Checksum, maxChunkBytes: 128);
            Assert.Greater(chunks.Count, 3, "应拆分为多个分片以覆盖乱序边界");

            var reassembler = new SnapshotReassembler();
            // 先投递过旧 snapshotId 被拒绝；再投递最后一片与重复片
            var staleChunk = new SnapshotChunk(10u, snap.Tick, snap.Checksum, bytes.Length, 128, 0, chunks.Count, chunks[0].Payload);
            Assert.IsTrue(reassembler.AcceptChunk(in staleChunk, out _));

            // 用更高 snapshotId=11 抢占并逆序投递所有分片（含重复）
            var chunks11 = SnapshotChunker.Split(bytes, snapshotId: 11u, snap.Tick, snap.Checksum, maxChunkBytes: 128);
            for (int i = chunks11.Count - 1; i >= 0; i--)
            {
                var c = chunks11[i];
                Assert.IsTrue(reassembler.AcceptChunk(in c, out var err), err);
                Assert.IsTrue(reassembler.AcceptChunk(in c, out err), "重复分片应幂等接受");
            }
            Assert.IsTrue(reassembler.IsComplete);
            Assert.IsTrue(reassembler.TryRestore(Data, out var restored, out var restoredSnap, out var restoreErr), restoreErr);
            Assert.AreEqual(WorldChecksum.Compute(world), WorldChecksum.Compute(restored));
            Assert.AreEqual(snap.Checksum, restoredSnap.Checksum);

            // SnapshotChunker 与 NetworkMatchBridge 端到端自检接口验证
            var (relayOk, relayDetail) = SnapshotChunker.SelfTestChunkChannel(world, Data, chunkBytes: 256);
            Assert.IsTrue(relayOk, relayDetail);

            var traces = new List<string>();
            var selfTest = NetworkMatchBridge.RunSnapshotReconnectSelfTest(world, Data, chunkBytes: 256, forwardTicks: 100, traces.Add);
            Assert.IsTrue(selfTest.Success, selfTest.Diagnostic);
            Assert.AreEqual(selfTest.SourceChecksum, selfTest.RestoredChecksum);
            Assert.AreEqual(selfTest.PostStepSourceChecksum, selfTest.PostStepRestoredChecksum);
            Assert.Greater(selfTest.ChunkCount, 1);
            Assert.That(traces, Has.Some.Contains("NET_SNAPSHOT_SELFTEST ok"));
        }

        [Test]
        public void 联机掉线支持确定性AI托管开关与SkirmishAiDirector指令流接管()
        {
            var world = NewWorld(888UL, (0, "china"), (1, "france"));
            MapBuilder.BuildWithNav(world, out _);
            world.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            world.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var p1Unit = world.Combat.Spawn("tank", 1, MapBuilder.PlayerSpawn(1));

            var bridge = new NetworkMatchBridge();
            var logs = new List<string>();

            // 1. 开关关闭时，远端掉线不得自动接管
            bridge.EnableAiTakeoverOnDisconnect = false;
            bridge.HandleRemotePlayerLeft(1, "player_left:2", logs.Add);
            Assert.IsFalse(bridge.IsAiTakeoverActive);
            Assert.IsFalse(world.FindPlayer(1).IsAI);

            // 2. 开启开关并触发远端掉线（OnPlayerLeft），启用玩家 1 AI 托管
            bridge.EnableAiTakeoverOnDisconnect = true;
            bridge.HandleRemotePlayerLeft(1, "player_left:2", logs.Add);
            Assert.IsTrue(bridge.IsAiTakeoverActive);
            Assert.IsTrue(bridge.IsPlayerAiTakeover(1));
            Assert.That(logs, Has.Some.Contains("NET_AI_TAKEOVER_ENABLED player=1 reason=player_left:2"));

            // 3. 在 tick 对齐点驱动 SkirmishAiDirector 生成标准指令，不直接篡改 UnitRuntime
            var cmds = new List<PlayerCommand>();
            Advance(world, 20 - (world.Tick % 20)); // 对齐 20 tick 间隔
            int emitted = bridge.StepAiTakeover(world, cmds.Add, stepIntervalTicks: 20);
            Assert.AreEqual(1, emitted);
            Assert.AreEqual(CommandKind.Move, cmds[0].Kind);
            Assert.AreEqual(1, cmds[0].PlayerId);
            Assert.AreEqual(p1Unit.Id, cmds[0].IntA);
            Assert.IsFalse(p1Unit.HasMoveOrder, "AI 托管只能下发指令，不得直接写 UnitRuntime");

            var exec = new CommandExecutor(world);
            Assert.IsTrue(exec.Execute(cmds[0]));
            Assert.IsTrue(p1Unit.HasMoveOrder);

            var hijacked = cmds[0];
            hijacked.PlayerId = 0;
            p1Unit.HasMoveOrder = false;
            Assert.IsFalse(exec.Execute(hijacked), "托管指令若被改写成 Host 身份必须拒绝");
            Assert.IsTrue(NetworkMatchBridge.CanAcceptHostTakeoverCommand(true, 1, false, true));
            Assert.IsFalse(NetworkMatchBridge.CanAcceptHostTakeoverCommand(true, 1, false, false));
            Assert.IsFalse(NetworkMatchBridge.CanAcceptHostTakeoverCommand(false, 1, false, true));

            // 4. 玩家重连恢复后关闭托管开关，恢复真人控制状态
            bridge.SetAiTakeover(1, false, world, reason: "reconnected", trace: logs.Add);
            Assert.IsFalse(bridge.IsAiTakeoverActive);
            Assert.IsFalse(world.FindPlayer(1).IsAI);
            Assert.That(logs, Has.Some.Contains("NET_AI_TAKEOVER_DISABLED player=1 reason=reconnected"));
        }
    }
}
