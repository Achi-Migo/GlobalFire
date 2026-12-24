using NUnit.Framework;
using UnityEngine;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Presentation;
using GlobalFire.UI;

namespace GlobalFire.Tests
{
    /// <summary>
    /// HUD 数据模型测试。
    /// HudModel 刻意不持有 UnityEngine.UI 引用，因此可在 EditMode 直接验证。
    /// </summary>
    public class HudModelTests
    {
        HudModel _hud;

        [SetUp]
        public void Setup()
        {
            EventBus.Clear();
            _hud = new HudModel { PlayerId = 0 };
            _hud.Bind();
        }

        [TearDown]
        public void Teardown()
        {
            _hud.Unbind();
            EventBus.Clear();
        }

        [Test]
        public void 资源事件只处理本玩家()
        {
            EventBus.Publish(new ResourceChanged { OwnerId = 0, Amount = 500, TacticalPoints = 30 });
            EventBus.DrainMainThread();
            Assert.AreEqual(500, _hud.Resources);
            Assert.AreEqual(30, _hud.TacticalPoints);

            // 敌方事件不应改动本地数值
            EventBus.Publish(new ResourceChanged { OwnerId = 1, Amount = 9999, TacticalPoints = 888 });
            EventBus.DrainMainThread();
            Assert.AreEqual(500, _hud.Resources, "敌方资源变化不应影响本玩家 HUD");
            Assert.AreEqual(30, _hud.TacticalPoints);
        }

        [Test]
        public void 出兵与阵亡正确增减双方兵力()
        {
            EventBus.Publish(new UnitSpawned { UnitId = 1, OwnerId = 0, DefId = "rifle" });
            EventBus.Publish(new UnitSpawned { UnitId = 2, OwnerId = 0, DefId = "tank" });
            EventBus.Publish(new UnitSpawned { UnitId = 3, OwnerId = 1, DefId = "rifle" });
            EventBus.DrainMainThread();

            Assert.AreEqual(2, _hud.AliveUnits, "本方应有 2 个单位");
            Assert.AreEqual(1, _hud.EnemyAlive, "敌方应有 1 个单位");

            EventBus.Publish(new UnitDied { UnitId = 1, OwnerId = 0, DefId = "rifle", KillerId = 3 });
            EventBus.DrainMainThread();
            Assert.AreEqual(1, _hud.AliveUnits);
            Assert.AreEqual(1, _hud.EnemyAlive);
        }

        [Test]
        public void 兵力计数不会降到负数()
        {
            // 没有出兵就直接报阵亡，属于异常数据
            EventBus.Publish(new UnitDied { UnitId = 99, OwnerId = 0, DefId = "rifle", KillerId = -1 });
            EventBus.Publish(new UnitDied { UnitId = 98, OwnerId = 1, DefId = "rifle", KillerId = -1 });
            EventBus.DrainMainThread();

            Assert.AreEqual(0, _hud.AliveUnits, "本方兵力不应为负");
            Assert.AreEqual(0, _hud.EnemyAlive, "敌方兵力不应为负");
        }

        [Test]
        public void 占领事件写入日志且区分敌我()
        {
            EventBus.Publish(new StructureCaptured { StructureId = 1, OwnerId = 0, Kind = "Beacon" });
            EventBus.DrainMainThread();
            Assert.That(_hud.Feed[^1], Does.Contain("我方"));

            EventBus.Publish(new StructureCaptured { StructureId = 2, OwnerId = 1, Kind = "OilRig" });
            EventBus.DrainMainThread();
            Assert.That(_hud.Feed[^1], Does.Contain("敌方"));
        }

        [Test]
        public void 卡牌反噬在日志中标记()
        {
            EventBus.Publish(new CardActivated { OwnerId = 0, CardId = "mis_fire", Backfired = true });
            EventBus.DrainMainThread();
            Assert.That(_hud.Feed[^1], Does.Contain("反噬"));

            EventBus.Publish(new CardActivated { OwnerId = 0, CardId = "tea_time", Backfired = false });
            EventBus.DrainMainThread();
            Assert.That(_hud.Feed[^1], Does.Not.Contain("反噬"));
        }

        [Test]
        public void 对局结束写入结果字段()
        {
            EventBus.Publish(new GameEnded { WinnerId = 0, Reason = "beacon_score", FinalScore = 1002 });
            EventBus.DrainMainThread();

            Assert.IsTrue(_hud.IsOver);
            Assert.AreEqual(0, _hud.WinnerId);
            Assert.AreEqual("beacon_score", _hud.EndReason);
        }

        [Test]
        public void 日志容量受限且淘汰最旧条目()
        {
            const int capacity = 6;
            for (int i = 0; i < 20; i++)
                EventBus.Publish(new UnitSpawned { UnitId = i, OwnerId = 0, DefId = $"u{i}" });
            EventBus.DrainMainThread();

            Assert.LessOrEqual(_hud.Feed.Count, capacity, $"日志应限制在 {capacity} 条，实际 {_hud.Feed.Count}");
            // 最旧的应已被淘汰：最后 6 条对应 defId u14..u19
            Assert.That(_hud.Feed[0], Does.Contain("u14"), $"最旧保留条目应更新为 u14，实际 {_hud.Feed[0]}");
            Assert.That(_hud.Feed[^1], Does.Contain("u19"));
        }

        [Test]
        public void 时间格式化正确()
        {
            var world = NewWorld();
            world.Clock.Reset();
            for (int i = 0; i < 9000; i++) world.Clock.Advance();   // 900.0 秒

            var frame = new PresentationFrame();
            frame.Capture(world, 0, fogOfWar: false);
            _hud.Apply(frame);
            Assert.AreEqual("15:00", _hud.TimeText, $"900 秒应格式化为 15:00，实际 {_hud.TimeText}");

            world.Clock.Reset();
            for (int i = 0; i < 654; i++) world.Clock.Advance();    // 65.4 秒
            frame.Capture(world, 0, fogOfWar: false);
            _hud.Apply(frame);
            Assert.AreEqual("01:05", _hud.TimeText, $"65.4 秒应格式化为 01:05，实际 {_hud.TimeText}");
        }

        [Test]
        public void Unbind后不再响应事件()
        {
            _hud.Unbind();

            EventBus.Publish(new UnitSpawned { UnitId = 5, OwnerId = 0, DefId = "tank" });
            EventBus.Publish(new GameEnded { WinnerId = 1, Reason = "time_limit", FinalScore = 0 });
            EventBus.DrainMainThread();

            Assert.AreEqual(0, _hud.AliveUnits, "解绑后不应再响应出兵");
            Assert.IsFalse(_hud.IsOver, "解绑后不应再响应结束");
        }

        [Test]
        public void 全量同步与事件增量结果一致()
        {
            var world = NewWorld();
            world.Economy.Resources[0] = 1234;
            world.Economy.TacticalPoints[0] = 56;
            world.Economy.Score[0] = 789f;
            for (int i = 0; i < 3; i++) world.Combat.Spawn("rifle", 0, Vector2.zero);
            for (int i = 0; i < 2; i++) world.Combat.Spawn("rifle", 1, Vector2.one);
            MapBuilder.Build(world);

            var frame = new PresentationFrame();
            frame.Capture(world, 0, fogOfWar: false);
            _hud.Apply(frame);

            Assert.AreEqual(1234, _hud.Resources);
            Assert.AreEqual(56, _hud.TacticalPoints);
            Assert.AreEqual(789, _hud.Score);
            Assert.AreEqual(3, _hud.AliveUnits);
            Assert.AreEqual(2, _hud.EnemyAlive);
            Assert.GreaterOrEqual(_hud.BeaconsTotal, 3, "应统计到地图上的信标");
        }

        // --------------------- GF-P1-10 经典四页签侧边栏 ---------------------

        static DataManager LoadData()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            return data;
        }

        static GameWorld NewClassicWorld(DataManager data)
        {
            var w = new GameWorld(data, 310, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "A");
            w.AddPlayer(1, "soviets", "B");
            w.Combat.Spawn("hq", 1, MapBuilder.PlayerSpawn(1));
            w.Economy.Resources[0] = 20000;
            return w;
        }

        [Test]
        public void 经典页签分类()
        {
            var data = LoadData();
            Assert.AreEqual((int)HudModel.ClassicTab.Building, HudModel.ClassifyClassic(data, "ra2_allied_power_plant"));
            Assert.AreEqual((int)HudModel.ClassicTab.Building, HudModel.ClassifyClassic(data, "ra2_allied_barracks"));
            string defense = null;
            foreach (var b in data.Buildings.Values)
                if (b.tab == "defense" && !b.hiddenFromSidebar) { defense = b.id; break; }
            Assert.IsNotNull(defense, "应至少存在一个防御页签建筑");
            Assert.AreEqual((int)HudModel.ClassicTab.Defense, HudModel.ClassifyClassic(data, defense));
            Assert.AreEqual((int)HudModel.ClassicTab.Infantry, HudModel.ClassifyClassic(data, "ra2_gi"));
            Assert.AreEqual((int)HudModel.ClassicTab.Infantry, HudModel.ClassifyClassic(data, "ra2_conscript"));
            Assert.AreEqual((int)HudModel.ClassicTab.Vehicle, HudModel.ClassifyClassic(data, "ra2_grizzly"));
            Assert.AreEqual((int)HudModel.ClassicTab.Vehicle, HudModel.ClassifyClassic(data, "ra2_rhino"));
            Assert.AreEqual(-1, HudModel.ClassifyClassic(data, "rifle"), "原创单位不进入经典页签");
            string yard = data.Construction.constructionYardDefId;
            Assert.AreEqual(data.Buildings[yard].hiddenFromSidebar ? -1 : (int)HudModel.ClassicTab.Building,
                HudModel.ClassifyClassic(data, yard));
            Assert.AreEqual(4, HudModel.ClassicTabLocKeys.Length);
        }

        [Test]
        public void 经典页签按阵营过滤且四页签非空()
        {
            var data = LoadData();
            var items = new System.Collections.Generic.List<string>();
            foreach (var side in new[] { "allies", "soviets" })
            {
                for (int tab = 0; tab < 4; tab++)
                {
                    HudModel.ClassicTabItems(data, side, tab, items);
                    Assert.Greater(items.Count, 0, $"{side} 页签 {tab} 不应为空");
                    foreach (var id in items)
                    {
                        Assert.AreEqual(tab, HudModel.ClassifyClassic(data, id));
                        string s = data.Buildings.TryGetValue(id, out var b) && !string.IsNullOrEmpty(b.side) ? b.side : data.Units[id].faction;
                        Assert.IsFalse((s == "allies" || s == "soviets") && s != side, $"{id} 不应出现在 {side}");
                    }
                }
            }
            HudModel.ClassicTabItems(data, "allies", (int)HudModel.ClassicTab.Infantry, items);
            CollectionAssert.Contains(items, "ra2_gi");
            CollectionAssert.DoesNotContain(items, "ra2_conscript");
        }

        [Test]
        public void 经典槽位状态_锁定_可建_建造中_暂停_就绪()
        {
            var data = LoadData();
            var w = NewClassicWorld(data);
            const string plant = "ra2_allied_power_plant";
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);
            Assert.IsTrue(frame.ClassicConstruction);
            Assert.AreEqual("allies", frame.ClassicSide);
            Assert.AreEqual(HudModel.ClassicSlotStatus.Locked, HudModel.ClassicSlotState(frame, plant, out _), "无建造厂时锁定");

            w.Combat.Spawn(data.Construction.constructionYardDefId, 0, MapBuilder.PlayerSpawn(0));
            frame.Capture(w, 0, fogOfWar: false);
            Assert.AreEqual(HudModel.ClassicSlotStatus.Available, HudModel.ClassicSlotState(frame, plant, out _));
            var items = new System.Collections.Generic.List<string>();
            HudModel.ClassicTabItems(data, frame.ClassicSide, (int)HudModel.ClassicTab.Building, items, frame);
            Assert.AreEqual(plant, items[0], "已解锁条目排在前面（电厂造价最低）");

            Assert.IsTrue(w.StartConstruction(0, plant));
            w.Step();
            frame.Capture(w, 0, fogOfWar: false);
            Assert.AreEqual(HudModel.ClassicSlotStatus.Building, HudModel.ClassicSlotState(frame, plant, out float p1));
            Assert.Greater(p1, 0f);
            Assert.AreEqual(1, frame.ClassicSlots.Count);
            Assert.AreEqual("building", frame.ClassicSlots[0].Tab);

            Assert.IsTrue(w.ToggleConstructionPause(0, plant));
            frame.Capture(w, 0, fogOfWar: false);
            Assert.AreEqual(HudModel.ClassicSlotStatus.Paused, HudModel.ClassicSlotState(frame, plant, out _));
            Assert.IsTrue(w.ToggleConstructionPause(0, plant));

            for (int i = 0; i < 5000 && HudModel.ClassicSlotState(frame, plant, out _) != HudModel.ClassicSlotStatus.Ready; i++)
            {
                w.Step();
                frame.Capture(w, 0, fogOfWar: false);
            }
            Assert.AreEqual(HudModel.ClassicSlotStatus.Ready, HudModel.ClassicSlotState(frame, plant, out float p2));
            Assert.AreEqual(1f, p2, 1e-4f);
        }

        [Test]
        public void 原创模式保留原页签数据()
        {
            var w = NewWorld();
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);
            Assert.IsFalse(frame.ClassicConstruction);
            Assert.AreEqual(0, frame.ClassicSlots.Count);
            Assert.AreEqual(HudModel.ClassicSlotStatus.Locked, HudModel.ClassicSlotState(frame, "rifle", out _));
        }

        static GameWorld NewWorld()
        {
            var data = new DataManager(TestPaths.DataDir);
            data.Load();
            var w = new GameWorld(data, 300);
            w.AddPlayer(0, "china", "A");
            w.AddPlayer(1, "italy", "B");
            return w;
        }
    }
}
