using System;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Intel;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// Phase 1 Batch 1A 验收测试：
    /// 8 阵营全数据化被动与 ISkill 主动技能、speedBonus、全卡牌与 castRange 拦截、
    /// 3 档黑市情报梯度/签名/过期清理、buildTime 生产队列与取消退款。
    /// </summary>
    public class Phase1DataDrivenTests : GameTestBase
    {
        [Test]
        public void 单位Weapon从数据表解析且缺省平滑回退Rifle()
        {
            Assert.AreEqual(WeaponType.Rifle, Data.Unit("rifle").Weapon);
            Assert.AreEqual(WeaponType.Rifle, Data.Unit("miner").Weapon);
            Assert.AreEqual(WeaponType.AP, Data.Unit("tank").Weapon);
            Assert.AreEqual(WeaponType.AP, Data.Unit("sniper").Weapon);
            Assert.AreEqual(WeaponType.HE, Data.Unit("bunker").Weapon);

            // 缺省 weapon 字段平滑回退为 Rifle
            var fallbackDef = JsonUtility.FromJson<UnitDef>(
                "{\"id\":\"custom_tank\",\"hp\":500,\"armor\":\"light\",\"speed\":3,\"attackInterval\":1}");
            Assert.AreEqual(WeaponType.Rifle, fallbackDef.Weapon);
        }

        [Test]
        public void 八阵营被动_中国折扣_俄国人口_法国建筑减伤_德国装填_日本玉碎_英国受击间隔_美国采集_移速加成()
        {
            // 1. 中国步兵折扣 vs 非步兵原价
            var wCnRu = NewWorld(501, (0, "china"), (1, "russia"));
            Assert.AreEqual(Mathf.RoundToInt(Data.Unit("rifle").cost * 0.85f), wCnRu.GetUnitCost(0, Data.Unit("rifle")));
            Assert.AreEqual(Mathf.RoundToInt(Data.Unit("sniper").cost * 0.85f), wCnRu.GetUnitCost(0, Data.Unit("sniper")));
            Assert.AreEqual(Data.Unit("tank").cost, wCnRu.GetUnitCost(0, Data.Unit("tank")));
            Assert.AreEqual(Data.Unit("miner").cost, wCnRu.GetUnitCost(0, Data.Unit("miner")));

            // 2. 俄国人海战术：单位上限 +10
            Assert.AreEqual(Data.Gameplay.defaultUnitCap, wCnRu.FindPlayer(0).UnitCap);
            Assert.AreEqual(Data.Gameplay.defaultUnitCap + 10, wCnRu.FindPlayer(1).UnitCap);

            // 3. 法国工事加成：建筑受伤更低
            var wFrDe = NewWorld(502, (0, "france"), (1, "germany"));
            var frBunker = wFrDe.Combat.Spawn("bunker", 0, Vector2.zero);
            var deBunker = wFrDe.Combat.Spawn("bunker", 1, new Vector2(50, 0));
            var attacker = wFrDe.Combat.Spawn("tank", 1, new Vector2(5, 0));
            Assert.Less(wFrDe.Combat.ComputeDamage(attacker, frBunker),
                        wFrDe.Combat.ComputeDamage(attacker, deBunker),
                        "法国建筑应享受数据表减伤");

            // 4. 德国精密工艺：装填时间 -12%
            var deTank = wFrDe.Combat.Spawn("tank", 1, new Vector2(10, 0));
            var frTank = wFrDe.Combat.Spawn("tank", 0, new Vector2(12, 0));
            wFrDe.Combat.PerformAttack(deTank, frTank, wFrDe.Clock);
            Assert.AreEqual(deTank.Def.attackInterval * 0.88f, deTank.AttackCooldown - wFrDe.Clock.Now, 0.001f);

            // 5. 日本玉碎：HP < 20% 时伤害 +30%；且 speedBonus (+0.15) 显著快于俄国 (-0.15)
            var wJpRu = NewWorld(503, (0, "japan"), (1, "russia"));
            var jpRifle = wJpRu.Combat.Spawn("rifle", 0, Vector2.zero);
            var ruRifle = wJpRu.Combat.Spawn("rifle", 1, new Vector2(0, 100));
            var dummy = wJpRu.Combat.Spawn("tank", 1, new Vector2(5, 0));

            float hpBeforeFull = dummy.Hp;
            wJpRu.Combat.PerformAttack(jpRifle, dummy, wJpRu.Clock);
            float fullHpDmg = hpBeforeFull - dummy.Hp;

            jpRifle.SetHpForTest(jpRifle.MaxHp * 0.10f);
            jpRifle.AttackCooldown = 0f;
            float hpBeforeLow = dummy.Hp;
            wJpRu.Combat.PerformAttack(jpRifle, dummy, wJpRu.Clock);
            float lowHpDmg = hpBeforeLow - dummy.Hp;
            Assert.AreEqual(fullHpDmg * 1.30f, lowHpDmg, 0.05f, "日本生命低于20%应触发+30%伤害");

            // speedBonus 实测生效
            var jpRunner = wJpRu.Combat.Spawn("rifle", 0, Vector2.zero);
            var ruRunner = wJpRu.Combat.Spawn("rifle", 1, Vector2.zero);
            for (int i = 0; i < 20; i++)
            {
                wJpRu.MoveStep(jpRunner, new Vector2(200, 0), 0.5f);
                wJpRu.MoveStep(ruRunner, new Vector2(200, 0), 0.5f);
                wJpRu.Clock.Advance();
            }
            Assert.Greater(jpRunner.Position.x, ruRunner.Position.x * 1.25f, "日本 speedBonus(+15%) 应明显快于俄国(-15%)");

            // 6. 意大利故障概率：射击有 8% 概率卡壳 1.5s
            var wIt = NewWorld(504, (0, "italy"), (1, "uk"));
            var itTank = wIt.Combat.Spawn("tank", 0, Vector2.zero);
            var ukTarget = wIt.Combat.Spawn("bunker", 1, new Vector2(5, 0));
            int misfires = 0;
            for (int i = 0; i < 200; i++)
            {
                itTank.StunUntil = 0f;
                itTank.AttackCooldown = 0f;
                ukTarget.SetHpForTest(ukTarget.MaxHp);
                wIt.Combat.PerformAttack(itTank, ukTarget, wIt.Clock);
                if (itTank.IsStunned(wIt.Clock)) misfires++;
            }
            Assert.That(misfires, Is.InRange(5, 30), $"意大利 200 次攻击卡壳 {misfires} 次，应在 8% 合理区间");

            // 7. 英国红茶时间：受击后触发短暂护甲加成，降低连续受击伤害
            var wUk = NewWorld(505, (0, "uk"), (1, "china"));
            var ukUnit = wUk.Combat.Spawn("tank", 0, Vector2.zero);
            var cnAttacker = wUk.Combat.Spawn("tank", 1, new Vector2(5, 0));
            float beforeFirst = ukUnit.Hp;
            wUk.Combat.PerformAttack(cnAttacker, ukUnit, wUk.Clock);
            float firstHit = beforeFirst - ukUnit.Hp;
            Assert.IsTrue(ukUnit.HasArmorBoost(wUk.Clock), "英国单位受击后应进入受击间隔保护");
            float beforeSecond = ukUnit.Hp;
            wUk.Combat.PerformAttack(cnAttacker, ukUnit, wUk.Clock);
            float secondHit = beforeSecond - ukUnit.Hp;
            Assert.Less(secondHit, firstHit * 0.75f, "保护窗口内后续受击伤害应降低");

            // 8. 美国后勤充沛：资源采集 +10%
            var wUsa = NewWorld(506, (0, "usa"), (1, "china"));
            wUsa.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            wUsa.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            var exp = wUsa.Economy.AddPoint(StructureKind.Expansion, new Vector2(100, 0), 10f);
            exp.OwnerId = 0;
            int usaResBefore = wUsa.Economy.Resources[0];
            Advance(wUsa, 100); // 10s * 8/s * 1.10 = 88
            Assert.AreEqual(88, wUsa.Economy.Resources[0] - usaResBefore, "美国分矿产出应为 +10%");
        }

        [Test]
        public void 八阵营ISkill注册表与主动技能全部生效且受冷却与射程约束()
        {
            var probeWorld = NewWorld(600, (0, "china"), (1, "italy"));
            Assert.AreEqual(8, probeWorld.Combat.SkillRegistry.Count, "8 阵营主动技能应全量注册到 ISkill 注册表");
            foreach (var f in Data.Factions.Values)
                Assert.IsTrue(probeWorld.Combat.SkillRegistry.ContainsKey(f.activeSkill), $"缺少注册技能 {f.activeSkill}");

            // China: fortify (建筑回血 + 护甲提升 + 冷却拦截)
            var wCn = NewWorld(601, (0, "china"), (1, "italy"));
            var cnBunker = wCn.Combat.Spawn("bunker", 0, Vector2.zero);
            cnBunker.ApplyDamage(400f);
            float hpBefore = cnBunker.Hp;
            Assert.IsTrue(wCn.TriggerActiveSkill(0, Vector2.zero));
            Assert.Greater(cnBunker.Hp, hpBefore, "中国 fortify 应修复建筑");
            Assert.IsTrue(cnBunker.HasArmorBoost(wCn.Clock), "中国 fortify 应提供护甲增益");
            Assert.IsFalse(wCn.TriggerActiveSkill(0, Vector2.zero), "冷却期内应禁止重复释放");

            // Italy: mis_fire (超距拦截 + 范围伤害)
            var wIt = NewWorld(602, (0, "italy"), (1, "china"));
            var itUnit = wIt.Combat.Spawn("rifle", 0, Vector2.zero);
            var itEnemy = wIt.Combat.Spawn("tank", 1, new Vector2(10, 0));
            Assert.IsFalse(wIt.TriggerActiveSkill(0, new Vector2(100, 0)), "意大利技能超距应拒绝且不进冷却");
            Assert.IsTrue(wIt.TriggerActiveSkill(0, itEnemy.Position));
            Assert.IsTrue(itEnemy.Hp < itEnemy.MaxHp || itUnit.Hp < itUnit.MaxHp, "意大利主动技能应造成范围伤害");

            // France: white_flag (超距拦截 + 范围眩晕)
            var wFr = NewWorld(603, (0, "france"), (1, "germany"));
            wFr.Combat.Spawn("rifle", 0, Vector2.zero);
            var frEnemy = wFr.Combat.Spawn("rifle", 1, new Vector2(10, 0));
            Assert.IsFalse(wFr.TriggerActiveSkill(0, new Vector2(100, 0)), "法国技能超距应拒绝");
            Assert.IsTrue(wFr.TriggerActiveSkill(0, frEnemy.Position));
            Assert.IsTrue(frEnemy.IsStunned(wFr.Clock), "法国主动技能应眩晕敌方单位");

            // Germany: blitz (加速 + 装填重置)
            var wDe = NewWorld(604, (0, "germany"), (1, "usa"));
            var deTank = wDe.Combat.Spawn("tank", 0, Vector2.zero);
            deTank.AttackCooldown = 99f;
            float baseSpeed = wDe.Combat.GetEffectiveSpeed(deTank, wDe.Clock);
            Assert.IsTrue(wDe.TriggerActiveSkill(0, Vector2.zero));
            Assert.Greater(wDe.Combat.GetEffectiveSpeed(deTank, wDe.Clock), baseSpeed, "德国 blitz 应提升移动速度");
            Assert.LessOrEqual(deTank.AttackCooldown, wDe.Clock.Now, "德国 blitz 应重置攻击冷却");

            // USA: airlift (空投增援 2 步兵)
            var wUs = NewWorld(605, (0, "usa"), (1, "russia"));
            int usBefore = wUs.Combat.CountAlive(0);
            Assert.IsTrue(wUs.TriggerActiveSkill(0, new Vector2(20, 20)));
            Assert.AreEqual(usBefore + 2, wUs.Combat.CountAlive(0), "美国 airlift 应空投 2 名步兵");

            // Russia: human_wave (召唤 3 步兵)
            int ruBefore = wUs.Combat.CountAlive(1);
            Assert.IsTrue(wUs.TriggerActiveSkill(1, new Vector2(-20, -20)));
            Assert.AreEqual(ruBefore + 3, wUs.Combat.CountAlive(1), "俄国 human_wave 应增援 3 名步兵");

            // Japan: banzai (攻击与移速提升)
            var wJp = NewWorld(606, (0, "japan"), (1, "uk"));
            var jpRifle = wJp.Combat.Spawn("rifle", 0, Vector2.zero);
            float baseDmgMult = wJp.Combat.GetUnitDamageMultiplier(jpRifle, wJp.Clock);
            float baseJpSpeed = wJp.Combat.GetEffectiveSpeed(jpRifle, wJp.Clock);
            Assert.IsTrue(wJp.TriggerActiveSkill(0, Vector2.zero));
            Assert.Greater(wJp.Combat.GetUnitDamageMultiplier(jpRifle, wJp.Clock), baseDmgMult, "日本 banzai 应提升伤害倍率");
            Assert.Greater(wJp.Combat.GetEffectiveSpeed(jpRifle, wJp.Clock), baseJpSpeed, "日本 banzai 应提升移速");

            // UK: tea_time (护甲提升 + 微量恢复)
            var ukRifle = wJp.Combat.Spawn("rifle", 1, Vector2.zero);
            ukRifle.ApplyDamage(50f);
            float ukHpBefore = ukRifle.Hp;
            Assert.IsTrue(wJp.TriggerActiveSkill(1, Vector2.zero));
            Assert.IsTrue(ukRifle.HasArmorBoost(wJp.Clock), "英国 tea_time 技能应授予护甲增益");
            Assert.Greater(ukRifle.Hp, ukHpBefore, "英国 tea_time 技能应提供生命恢复");
        }

        [Test]
        public void 卡牌CastRange超距拦截且不扣战术点_范围内正常生效()
        {
            var w = NewWorld(701, (0, "china"), (1, "italy"));
            w.Economy.TacticalPoints[0] = 2000;
            w.Combat.Spawn("rifle", 0, Vector2.zero);
            var farEnemy = w.Combat.Spawn("rifle", 1, new Vector2(100, 0));
            var nearEnemy = w.Combat.Spawn("rifle", 1, new Vector2(12, 0));

            int tpBefore = w.Economy.TacticalPoints[0];
            Assert.IsFalse(w.Cards.TryCast(0, "french_salute", farEnemy.Position, w.Clock), "french_salute castRange=20 应拦截 100m 释放");
            Assert.IsFalse(w.Cards.TryCast(0, "pasta_slip", farEnemy.Position, w.Clock), "pasta_slip castRange=18 应拦截 100m 释放");
            Assert.IsFalse(w.Cards.TryCast(0, "emergency_repair", new Vector2(100, 0), w.Clock), "emergency_repair castRange=16 应拦截 100m 释放");
            Assert.IsFalse(w.Cards.TryCast(0, "mis_fire", farEnemy.Position, w.Clock), "mis_fire castRange=22 应拦截 100m 释放");
            Assert.AreEqual(tpBefore, w.Economy.TacticalPoints[0], "超距拦截绝对不能扣除战术点");

            // castRange=0 全图卡在任意距离都放行
            Assert.IsTrue(w.Cards.TryCast(0, "tea_time", new Vector2(100, 0), w.Clock));

            // 射程内正常生效
            Assert.IsTrue(w.Cards.TryCast(0, "french_salute", nearEnemy.Position, w.Clock));
            Assert.IsTrue(nearEnemy.IsStunned(w.Clock));
        }

        [Test]
        public void 黑市三档情报梯度_假情报率不倒挂_签名全字段折叠_过期自动清理()
        {
            var w = NewWorld(801, (0, "china"), (1, "italy"));
            // 己方在 (-60, -700)；近敌在 (-60, -600) [100m]，中距敌在 (-60, 0) [700m]，远敌在 (60, 700) [1405m]
            w.Combat.Spawn("hq", 0, new Vector2(-60, -700));
            var nearEnemy = w.Combat.Spawn("tank", 1, new Vector2(-60, -600));
            var midEnemy = w.Combat.Spawn("sniper", 1, new Vector2(-60, 0));
            var farEnemy = w.Combat.Spawn("hq", 1, new Vector2(60, 700));

            // 1. 梯度半径与类型精度
            IntelSystem.IntelPackage t0Real = null, t1Real = null, t2Real = null;
            for (int i = 0; i < 60 && (t0Real == null || t1Real == null || t2Real == null); i++)
            {
                if (t0Real == null) { var p = w.Intel.Purchase(0, 0, w.Clock); if (p != null && !p.IsFake) t0Real = p; }
                if (t1Real == null) { var p = w.Intel.Purchase(0, 1, w.Clock); if (p != null && !p.IsFake) t1Real = p; }
                if (t2Real == null) { var p = w.Intel.Purchase(0, 2, w.Clock); if (p != null && !p.IsFake) t2Real = p; }
            }
            Assert.IsNotNull(t0Real);
            Assert.IsNotNull(t1Real);
            Assert.IsNotNull(t2Real);

            Assert.AreEqual(1, t0Real.Contacts.Count, "Tier 0 热力扫描(radius=250) 只应覆盖近距离敌人");
            Assert.AreEqual(nearEnemy.Id, t0Real.Contacts[0].UnitId);
            Assert.AreEqual(Data.Gameplay.intelMaskedDefId, t0Real.Contacts[0].ReportedDefId, "Tier 0 不应揭示精确兵种");

            Assert.AreEqual(2, t1Real.Contacts.Count, "Tier 1 间谍卫星(radius=900) 应覆盖近/中距敌人但不覆盖全图远端");
            Assert.AreEqual(3, t2Real.Contacts.Count, "Tier 2 上帝视角(radius=0) 应揭示全图全部 3 个敌方单位");
            Assert.AreEqual(farEnemy.DefId, t2Real.Contacts[2].ReportedDefId);

            // 2. 时长与假情报率配置不倒挂 (Tier 0 > Tier 1 > Tier 2)
            Assert.Greater(Data.Card("heat_scan").judgeParam, Data.Card("spy_satellite").judgeParam);
            Assert.Greater(Data.Card("spy_satellite").judgeParam, Data.Card("god_view").judgeParam);
            Assert.Less(Data.Card("heat_scan").effectDuration, Data.Card("spy_satellite").effectDuration);
            Assert.Less(Data.Card("spy_satellite").effectDuration, Data.Card("god_view").effectDuration);

            // 统计 god_view 真实假情报率（配置 5%，500 次抽样应明显低于 15%）
            int godFakes = 0;
            for (int i = 0; i < 500; i++)
            {
                var p = w.Intel.Purchase(0, 2, w.Clock);
                if (p != null && p.IsFake) godFakes++;
            }
            float godFakeRate = godFakes / 500f;
            Assert.That(godFakeRate, Is.InRange(0.01f, 0.12f), $"god_view 假情报率 {godFakeRate:P1} 应接近 5%");

            // 3. Hash 必须折叠 ExpiresAt / CardId / ReportedDefId / IsReal
            ulong origHash = t2Real.PayloadHash;
            Assert.IsTrue(IntelSystem.VerifySignature(t2Real));

            t2Real.ExpiresAt += 10f;
            Assert.IsFalse(IntelSystem.VerifySignature(t2Real), "篡改 ExpiresAt 必须使签名失效");
            t2Real.ExpiresAt -= 10f;

            t2Real.CardId = "heat_scan";
            Assert.IsFalse(IntelSystem.VerifySignature(t2Real), "篡改 CardId 必须使签名失效");
            t2Real.CardId = "god_view";

            t2Real.Contacts[0].ReportedDefId = "bunker";
            Assert.IsFalse(IntelSystem.VerifySignature(t2Real), "篡改 ReportedDefId 必须使签名失效");
            t2Real.Contacts[0].ReportedDefId = nearEnemy.DefId;

            t2Real.Contacts[0].IsReal = !t2Real.Contacts[0].IsReal;
            Assert.IsFalse(IntelSystem.VerifySignature(t2Real), "篡改 IsReal 必须使签名失效");
            t2Real.Contacts[0].IsReal = true;
            Assert.AreEqual(origHash, IntelSystem.Hash(t2Real));

            // 4. 过期记录清理：推进超过 20 秒后 Issued 应被清空
            Advance(w, 205);
            Assert.AreEqual(0, w.Intel.Issued.Count, "过期情报记录应由 Step 自动清理");
        }

        [Test]
        public void 生产队列按BuildTime倒计时产出_支持取消全额退款与直调兼容()
        {
            var w = NewWorld(901, (0, "china"), (1, "italy"));
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            w.Economy.Resources[0] = 2000;
            w.Economy.Resources[1] = 2000;

            int rifleCostCn = w.GetUnitCost(0, Data.Unit("rifle"));
            float rifleBuildTime = Data.Unit("rifle").buildTime; // 6.0s -> 60 ticks

            int resBefore = w.Economy.Resources[0];
            var o1 = w.QueueTrainUnit(0, "rifle", new Vector2(-50, -50));
            var o2 = w.QueueTrainUnit(0, "rifle", new Vector2(-50, -50));
            Assert.IsNotNull(o1);
            Assert.IsNotNull(o2);
            Assert.AreEqual(2, w.GetProductionQueue(0).Count);
            Assert.AreEqual(resBefore - rifleCostCn * 2, w.Economy.Resources[0], "入队时应立即扣除阵营折后费用");

            // 取消第二项应全额退款
            Assert.IsTrue(w.CancelTrainUnit(0, o2.OrderId));
            Assert.AreEqual(1, w.GetProductionQueue(0).Count);
            Assert.AreEqual(resBefore - rifleCostCn, w.Economy.Resources[0], "取消生产应全额退还扣费");
            Assert.IsFalse(w.CancelTrainUnit(0, o2.OrderId), "重复取消同一订单应返回 false");

            // 推进 59 tick（5.9s）尚未产出
            int ticksRequired = Mathf.RoundToInt(rifleBuildTime / w.Clock.FixedStep);
            Advance(w, ticksRequired - 1);
            Assert.AreEqual(0, w.Combat.CountAlive(0), "buildTime 未到时不得提前产出");
            Assert.AreEqual(1, w.GetProductionQueue(0).Count);

            // 第 60 tick（6.0s）精确产出
            Advance(w, 1);
            Assert.AreEqual(1, w.Combat.CountAlive(0), "buildTime 到期应精确产出 1 个单位");
            Assert.AreEqual(0, w.GetProductionQueue(0).Count);

            // 队列人口上限拦截（不扣费）
            w.Players[0].UnitCap = 1;
            int resAtCap = w.Economy.Resources[0];
            Assert.IsNull(w.QueueTrainUnit(0, "rifle", Vector2.zero), "达到人口上限应拒绝入队");
            Assert.AreEqual(resAtCap, w.Economy.Resources[0], "拒绝入队不得扣费");

            // 保留 TrainUnit / BuildStructure 直调兼容
            Assert.IsNotNull(w.TrainUnit(1, "rifle", Vector2.zero));
            Assert.IsNotNull(w.BuildStructure(1, "bunker", new Vector2(-180f, -680f)));
        }

        [Test]
        public void 权威训练与建造拒绝总部中立与非法坐标()
        {
            var w = NewWorld(902, (0, "china"), (1, "italy"));
            MapBuilder.BuildWithNav(w, out _);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
            w.Economy.Resources[0] = 5000;

            Assert.IsNull(w.TrainUnit(0, "hq", MapBuilder.PlayerSpawn(0)));
            Assert.IsNull(w.QueueTrainUnit(0, "hq", MapBuilder.PlayerSpawn(0)));
            Assert.IsNull(w.QueueTrainUnit(0, "bunker", MapBuilder.PlayerSpawn(0)));
            Assert.IsFalse(w.CanBuildAt(0, "hq", new Vector2(-200f, -680f)));
            Assert.IsNull(w.BuildStructure(0, "hq", new Vector2(-200f, -680f)));
            Assert.IsFalse(w.CanBuildAt(0, "oilrig", new Vector2(-200f, -680f)));
            Assert.IsFalse(w.CanBuildAt(0, "beacon", new Vector2(-200f, -680f)));
            Assert.IsFalse(w.CanBuildAt(0, "bunker", new Vector2(float.NaN, 0f)));

            var exec = new GlobalFire.Net.CommandExecutor(w);
            Assert.IsFalse(exec.Execute(new GlobalFire.Net.PlayerCommand
            {
                Kind = GlobalFire.Net.CommandKind.Train, PlayerId = 0, StrA = "hq", X = 900f, Y = 900f
            }));
            Assert.IsTrue(exec.Execute(new GlobalFire.Net.PlayerCommand
            {
                Kind = GlobalFire.Net.CommandKind.Train, PlayerId = 0, StrA = "rifle", X = 900f, Y = 900f
            }));
            Assert.AreEqual(1, w.GetProductionQueue(0).Count);
            Assert.AreNotEqual(new Vector2(900f, 900f), w.GetProductionQueue(0)[0].SpawnPos,
                "Host 应忽略客户端上报的训练坐标");
        }
    }
}
