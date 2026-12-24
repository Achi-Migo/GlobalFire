using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Units;

namespace GlobalFire.Tests
{
    /// <summary>
    /// GF-P1-05：红警2 经典建造。MCV 展开/收起、计时建造、低电减速、暂停与取消退款、
    /// 非法放置拒绝、出售返还、科技前置锁定、阵营过滤、指令接线、快照/校验和与原创模式隔离。
    /// </summary>
    public class Ra2ConstructionTests : GameTestBase
    {
        const string Plant = "ra2_allied_power_plant";
        const string Barracks = "ra2_allied_barracks";
        const string Refinery = "ra2_allied_refinery";
        const string WarFactory = "ra2_allied_war_factory";
        const string Radar = "ra2_allied_radar";
        const string SovietReactor = "ra2_tesla_reactor";

        string Mcv => Data.Construction.mcvDefId;
        string Yard => Data.Construction.constructionYardDefId;
        float Cell => Data.Construction.cellWorldSize;
        static Vector2 Base => MapBuilder.PlayerSpawn(0);

        GameWorld NewClassic(ulong seed, string mode = GameModeIds.ClassicRa2)
        {
            var w = new GameWorld(Data, seed, mode);
            if (mode == GameModeIds.ClassicRa2)
            {
                w.AddPlayer(0, "allies", "P0");
                w.AddPlayer(1, "soviets", "P1");
            }
            else
            {
                w.AddPlayer(0, "russia", "P0");
                w.AddPlayer(1, "italy", "P1");
            }
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));   // 对手存活，避免全灭判负提前结束
            w.Economy.Resources[0] = 20000;
            w.Economy.Resources[1] = 20000;
            return w;
        }

        UnitRuntime DeployYard(GameWorld w)
        {
            var mcv = w.Combat.Spawn(Mcv, 0, Base);
            var yard = w.DeployUnit(0, mcv.Id);
            Assert.IsNotNull(yard, "基地车应能在空地展开");
            return yard;
        }

        static void StepSeconds(GameWorld w, float seconds)
        {
            int n = Mathf.CeilToInt(seconds / w.Clock.FixedStep);
            for (int i = 0; i < n; i++) w.Step();
        }

        /// <summary>紧贴建造厂东侧（间隙 gapCells 格）放置的位置。</summary>
        Vector2 EastOfYard(string defId, float gapCells = 0.5f, float dy = 0f)
        {
            var yard = Data.Buildings[Yard];
            var b = Data.Buildings[defId];
            float x = (yard.FootprintW + b.FootprintW) * Cell * 0.5f + gapCells * Cell;
            return Base + new Vector2(x, dy);
        }

        UnitRuntime BuildAndPlace(GameWorld w, string defId, Vector2 pos)
        {
            Assert.IsTrue(w.StartConstruction(0, defId), $"应能开始建造 {defId}");
            StepSeconds(w, Data.Buildings[defId].buildTime / w.Power.ProductionMultiplier(0) + 0.5f);
            Assert.IsTrue(w.Construction.FindSlotForDef(0, defId).Ready, $"{defId} 应已完成计时");
            var u = w.PlaceConstruction(0, defId, pos);
            Assert.IsNotNull(u, $"{defId} 应能放置在 {pos}");
            return u;
        }

        [Test]
        public void 建筑数据加载并合并进单位表()
        {
            Assert.IsTrue(Data.IsLoaded, string.Join("; ", Data.LoadErrors));
            Assert.AreEqual(Data.Power.buildings.Length, Data.Buildings.Count, "buildings.json 应覆盖 power.json 中全部经典建筑");
            foreach (var b in Data.Buildings.Values)
            {
                Assert.AreSame(b, Data.Units[b.id]);
                Assert.IsNotNull(Data.Power.Find(b.id), b.id);
                Assert.AreEqual(GameModeIds.ClassicRa2, b.gameMode);
                StringAssert.DoesNotContain("yuri", b.id.ToLowerInvariant());
            }
            Assert.IsTrue(Data.Units.ContainsKey(Mcv));
            CollectionAssert.Contains(Data.Buildings[WarFactory].requires, Refinery, "战车工厂需矿石精炼厂");
            CollectionAssert.Contains(Data.Buildings[Barracks].requires, Plant, "兵营需发电厂");
            Assert.IsTrue(Data.GameModes[GameModeIds.ClassicRa2].classicConstructionEnabled);
            Assert.IsFalse(Data.GameModes[GameModeIds.GlobalFireOriginal].classicConstructionEnabled);
        }

        [Test]
        public void MCV展开为建造厂并可收起()
        {
            var w = NewClassic(1);
            var mcv = w.Combat.Spawn(Mcv, 0, Base);
            mcv.ApplyDamage(mcv.MaxHp * 0.5f);
            var yard = w.DeployUnit(0, mcv.Id);
            Assert.IsNotNull(yard);
            Assert.AreEqual(Yard, yard.DefId);
            Assert.IsTrue(mcv.IsDead, "展开后基地车移除");
            Assert.AreEqual(Base, yard.Position);
            Assert.AreEqual(0.5f, yard.Hp / yard.MaxHp, 0.01f, "展开保留生命比例");
            Assert.IsNull(w.DeployUnit(1, yard.Id), "不能操作他人单位");

            var back = w.DeployUnit(0, yard.Id);
            Assert.IsNotNull(back);
            Assert.AreEqual(Mcv, back.DefId);
            Assert.IsTrue(yard.IsDead);
            w.Step();
            Assert.IsFalse(w.IsOver);
        }

        [Test]
        public void MCV展开位置被占用时拒绝()
        {
            var w = NewClassic(2);
            DeployYard(w);
            var mcv2 = w.Combat.Spawn(Mcv, 0, Base + new Vector2(Cell, 0f));
            Assert.IsNull(w.DeployUnit(0, mcv2.Id), "与现有建造厂重叠应拒绝展开");
            Assert.IsFalse(mcv2.IsDead);
        }

        [Test]
        public void 计时建造_完成后才可放置()
        {
            var w = NewClassic(3);
            DeployYard(w);
            int before = w.Economy.Resources[0];
            Assert.IsTrue(w.StartConstruction(0, Plant));
            Assert.AreEqual(before - Data.Buildings[Plant].cost, w.Economy.Resources[0], "开始建造即扣款");
            Assert.IsFalse(w.StartConstruction(0, Plant), "同一页签同时只能建造一座");

            var slot = w.Construction.FindSlotForDef(0, Plant);
            StepSeconds(w, Data.Buildings[Plant].buildTime * 0.5f);
            Assert.IsFalse(slot.Ready);
            Assert.AreEqual(0.5f, slot.Progress, 0.02f);
            Assert.IsNull(w.PlaceConstruction(0, Plant, EastOfYard(Plant)), "未完成不可放置");

            StepSeconds(w, Data.Buildings[Plant].buildTime * 0.5f + 0.2f);
            Assert.IsTrue(slot.Ready);
            var pp = w.PlaceConstruction(0, Plant, EastOfYard(Plant));
            Assert.IsNotNull(pp);
            Assert.IsNull(w.Construction.FindSlotForDef(0, Plant), "放置后清空页签");
            w.Step();
            Assert.AreEqual(Data.Power.Find(Plant).powerOutput, w.Power.Get(0).Output);
        }

        [Test]
        public void 低电按曲线减慢建造()
        {
            var w = NewClassic(4);
            DeployYard(w);
            w.Combat.Spawn(Radar, 0, Base + new Vector2(0f, -200f));   // 只耗电不发电
            w.Step();
            float mul = w.Power.ProductionMultiplier(0);
            Assert.Less(mul, 1f, "无发电应处于低电");

            Assert.IsTrue(w.StartConstruction(0, Plant));
            var slot = w.Construction.FindSlotForDef(0, Plant);
            float t = Data.Buildings[Plant].buildTime;
            StepSeconds(w, t);
            Assert.IsFalse(slot.Ready, "低电下按原时长不能完成");
            Assert.AreEqual(t * (1f - mul), slot.RemainingTime, 0.15f);
        }

        [Test]
        public void 暂停与取消退款()
        {
            var w = NewClassic(5);
            DeployYard(w);
            int start = w.Economy.Resources[0];
            Assert.IsTrue(w.StartConstruction(0, Plant));
            var slot = w.Construction.FindSlotForDef(0, Plant);
            StepSeconds(w, 1f);
            Assert.IsTrue(w.ToggleConstructionPause(0, Plant));
            float frozen = slot.RemainingTime;
            StepSeconds(w, 2f);
            Assert.AreEqual(frozen, slot.RemainingTime, 1e-4f, "暂停时不推进");
            Assert.IsTrue(w.ToggleConstructionPause(0, Plant));
            StepSeconds(w, 1f);
            Assert.Less(slot.RemainingTime, frozen);

            Assert.IsTrue(w.CancelConstruction(0, Plant));
            Assert.AreEqual(start, w.Economy.Resources[0], "取消全额退还已付金额");
            Assert.IsNull(w.Construction.FindSlotForDef(0, Plant));
            Assert.IsFalse(w.CancelConstruction(0, Plant));
        }

        [Test]
        public void 非法放置被拒绝且保留待放置()
        {
            var w = NewClassic(6);
            DeployYard(w);
            Assert.IsTrue(w.StartConstruction(0, Plant));
            StepSeconds(w, Data.Buildings[Plant].buildTime + 0.5f);

            Assert.IsNull(w.PlaceConstruction(0, Plant, Base + new Vector2(400f, 0f)), "超出邻接半径");
            Assert.IsNull(w.PlaceConstruction(0, Plant, Base + new Vector2(Cell, 0f)), "与建造厂重叠");
            Assert.IsNull(w.PlaceConstruction(0, Plant, new Vector2(-300f, -300f)), "障碍物上");
            Assert.IsNull(w.PlaceConstruction(0, Plant, new Vector2(float.NaN, 0f)), "非法坐标");
            Assert.IsNull(w.PlaceConstruction(0, Barracks, EastOfYard(Barracks)), "未建造的建筑不可放置");
            w.Ore.AddCell(EastOfYard(Plant), gem: false);
            Assert.IsNull(w.PlaceConstruction(0, Plant, EastOfYard(Plant)), "不可压占矿格");
            Assert.IsTrue(w.Construction.FindSlotForDef(0, Plant).Ready, "拒绝后保留待放置条目");
            Assert.IsNotNull(w.PlaceConstruction(0, Plant, EastOfYard(Plant, 0.5f, 6f * Cell)));
        }

        [Test]
        public void 出售返还比例()
        {
            var w = NewClassic(7);
            DeployYard(w);
            var pp = BuildAndPlace(w, Plant, EastOfYard(Plant));
            int before = w.Economy.Resources[0];
            Assert.IsTrue(w.SellBuilding(0, pp.Id));
            Assert.AreEqual(before + Mathf.RoundToInt(Data.Buildings[Plant].cost * Data.Gameplay.sellRefundRatio),
                w.Economy.Resources[0]);
            w.Step();
            Assert.AreEqual(0, w.Power.Get(0).Output, "出售后不再发电");
        }

        [Test]
        public void 科技前置锁定与阵营过滤()
        {
            var w = NewClassic(8);
            Assert.IsFalse(w.StartConstruction(0, Plant), "没有建造厂不能建造");
            DeployYard(w);
            Assert.IsFalse(w.StartConstruction(0, Barracks), "兵营需发电厂");
            Assert.IsFalse(w.StartConstruction(0, SovietReactor), "盟军不能建苏军建筑");
            Assert.IsFalse(w.StartConstruction(0, Yard), "建造厂只能由基地车展开");
            Assert.IsNull(w.QueueTrainUnit(0, Mcv, Base), "基地车需战车工厂");

            BuildAndPlace(w, Plant, EastOfYard(Plant));
            Assert.IsTrue(w.Construction.IsUnlocked(w, 0, Barracks));
            Assert.IsFalse(w.Construction.IsUnlocked(w, 0, WarFactory), "战车工厂需精炼厂与兵营");
            BuildAndPlace(w, Barracks, EastOfYard(Barracks, 0.5f, 3f * Cell));
            Assert.IsFalse(w.Construction.IsUnlocked(w, 0, WarFactory), "仍缺精炼厂");
            BuildAndPlace(w, Refinery, EastOfYard(Refinery, 0.5f, -5f * Cell));
            Assert.IsTrue(w.Construction.IsUnlocked(w, 0, WarFactory));
            BuildAndPlace(w, WarFactory, Base + new Vector2(0f, -6f * Cell));
            Assert.IsNotNull(w.QueueTrainUnit(0, Mcv, Base), "有战车工厂后可生产基地车");
        }

        [Test]
        public void 失去建造厂时暂停计时()
        {
            var w = NewClassic(9);
            var yard = DeployYard(w);
            Assert.IsTrue(w.StartConstruction(0, Plant));
            var slot = w.Construction.FindSlotForDef(0, Plant);
            w.Combat.Spawn("rifle", 0, Base + new Vector2(0f, -100f));   // 保持存活
            yard.ApplyDamage(yard.Hp + 1f);
            w.Step();
            float r = slot.RemainingTime;
            StepSeconds(w, 2f);
            Assert.AreEqual(r, slot.RemainingTime, 1e-4f);
        }

        [Test]
        public void 指令执行器接线()
        {
            var w = NewClassic(10);
            var exec = new CommandExecutor(w);
            var mcv = w.Combat.Spawn(Mcv, 0, Base);
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Deploy, PlayerId = 0, IntA = mcv.Id }));
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.ConstructStart, PlayerId = 0, StrA = Plant }));
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.ConstructPause, PlayerId = 0, StrA = Plant }));
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.ConstructPause, PlayerId = 0, StrA = Plant }));
            StepSeconds(w, Data.Buildings[Plant].buildTime + 0.5f);
            var pos = EastOfYard(Plant);
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.Build, PlayerId = 0, StrA = Plant, X = pos.x, Y = pos.y }),
                "Build 指令在经典模式下放置已完成建筑");
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.ConstructStart, PlayerId = 0, StrA = Barracks }));
            Assert.IsTrue(exec.Execute(new PlayerCommand { Kind = CommandKind.ConstructCancel, PlayerId = 0, StrA = Barracks }));
            Assert.IsFalse(exec.Execute(new PlayerCommand { Kind = CommandKind.ConstructStart, PlayerId = 1, StrA = Plant }),
                "苏军玩家不能建盟军建筑");
        }

        [Test]
        public void 建造队列进入快照与校验和()
        {
            var w = NewClassic(11);
            DeployYard(w);
            Assert.IsTrue(w.StartConstruction(0, Plant));
            StepSeconds(w, 2f);
            Assert.IsTrue(w.ToggleConstructionPause(0, Plant));

            var restored = WorldSnapshot.FromBytes(WorldSnapshot.Capture(w).ToBytes()).Restore(Data);
            Assert.AreEqual(WorldChecksum.Compute(w), WorldChecksum.Compute(restored));
            var a = w.Construction.FindSlotForDef(0, Plant);
            var b = restored.Construction.FindSlotForDef(0, Plant);
            Assert.IsNotNull(b);
            Assert.AreEqual(a.RemainingTime, b.RemainingTime);
            Assert.IsTrue(b.Paused);

            Assert.IsTrue(w.ToggleConstructionPause(0, Plant));
            Assert.IsTrue(restored.ToggleConstructionPause(0, Plant));
            for (int i = 0; i < 50; i++) { w.Step(); restored.Step(); }
            Assert.AreEqual(WorldChecksum.Compute(w), WorldChecksum.Compute(restored));

            uint before = WorldChecksum.Compute(w);
            Assert.IsTrue(w.CancelConstruction(0, Plant));
            Assert.AreNotEqual(before, WorldChecksum.Compute(w), "建造队列变化应反映到校验和");
        }

        [Test]
        public void 原创模式不受影响()
        {
            var w = NewClassic(12, GameModeIds.GlobalFireOriginal);
            Assert.IsFalse(w.Construction.Enabled);
            w.Combat.Spawn(Yard, 0, Base);
            Assert.IsFalse(w.StartConstruction(0, Plant));
            Assert.IsNull(w.BuildStructure(0, Plant, EastOfYard(Plant)), "原创模式不能即时建造经典建筑");
            Assert.IsNull(w.QueueTrainUnit(0, Mcv, Base), "原创模式不能生产基地车");
            var mcv = w.Combat.Spawn(Mcv, 0, Base + new Vector2(0f, -200f));
            Assert.IsNull(w.DeployUnit(0, mcv.Id));
            Assert.IsNotNull(w.BuildStructure(0, "bunker", Base + new Vector2(200f, 0f)), "原有即时建造保持不变");
        }
    }
}
