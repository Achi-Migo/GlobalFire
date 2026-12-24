using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UI;
using GlobalFire;
using GlobalFire.Core;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Presentation.Audio;
using GlobalFire.UI;

namespace GlobalFire.Tests
{
    public class Phase2UiAndAudioTests : GameTestBase
    {
        string _prevLang;

        [SetUp]
        public void SetupPhase2()
        {
            _prevLang = Loc.CurrentLanguage;
            Loc.Init("zh-CN");
            EventBus.Clear();
            BattleView.Reset();
            InputBindingConfig.SetActive(InputBindingConfig.CreateDefault());
        }

        [TearDown]
        public void TeardownPhase2()
        {
            Loc.SetLanguage(string.IsNullOrEmpty(_prevLang) ? "zh-CN" : _prevLang);
            InputBindingConfig.SetActive(InputBindingConfig.CreateDefault());
            BattleView.Reset();
            EventBus.Clear();
        }

        [Test]
        public void 五层UguiCanvas分区与Static零Raycast与侧边栏比例合规()
        {
            var data = DataManager.Boot(TestPaths.DataDir);
            Assert.IsTrue(data.IsLoaded);

            var hudGo = new GameObject("Phase2_HudRoot");
            try
            {
                var hud = hudGo.AddComponent<HudRenderer>();
                var ugui = hud.UguiView;
                Assert.IsNotNull(ugui);
                Assert.IsTrue(ugui.HasBuilt);

                Assert.LessOrEqual(ugui.CanvasCount, 6, "UGUI Canvas 总数必须 <= 6");
                Assert.AreEqual(5, ugui.CanvasCount, "应精确拆分为 5 层 Canvas");
                Assert.IsNotNull(ugui.StaticFrameCanvas);
                Assert.IsNotNull(ugui.SemiStaticTabsCanvas);
                Assert.IsNotNull(ugui.DynamicReadoutCanvas);
                Assert.IsNotNull(ugui.BuildGridCanvas);
                Assert.IsNotNull(ugui.OverlayModalCanvas);

                Assert.IsNull(ugui.StaticFrameCanvas.GetComponent<GraphicRaycaster>(),
                    "StaticFrameCanvas 禁止挂载 GraphicRaycaster");
                foreach (var g in ugui.StaticFrameCanvas.GetComponentsInChildren<Graphic>(true))
                    Assert.IsFalse(g.raycastTarget, $"StaticFrameCanvas 图形 {g.name} 必须关闭 raycastTarget");

                var scaler = ugui.StaticFrameCanvas.GetComponent<CanvasScaler>();
                Assert.IsNotNull(scaler);
                Assert.AreEqual(new Vector2(1920f, 1080f), scaler.referenceResolution);
                Assert.GreaterOrEqual(ugui.SidebarWidthRatio, 0.15f);
                Assert.LessOrEqual(ugui.SidebarWidthRatio, 0.18f);

                Canvas.ForceUpdateCanvases();
                Assert.IsNull(ugui.TopBarRectTransform, "对局顶栏应撤出战场");
                Assert.IsNull(ugui.InfoRectTransform, "左下信息板应撤出战场");
                Assert.IsNotNull(ugui.SidebarRectTransform);
                Assert.IsNotNull(ugui.RadarRectTransform);
                Assert.IsNotNull(ugui.ControlsRectTransform, "暂停与倍速应落在侧栏底部");

                Assert.IsTrue(HasNamed(hudGo.transform, "CreditBoxFrame"), "侧栏应保留资金区");
                Assert.IsTrue(HasNamed(hudGo.transform, "RadarFrame"), "侧栏应保留方形雷达");
                Assert.IsTrue(HasNamed(hudGo.transform, "BtnRepair"), "侧栏应有维修键");
                Assert.IsTrue(HasNamed(hudGo.transform, "BtnSell"), "侧栏应有出售键");
                Assert.IsTrue(HasNamed(hudGo.transform, "BtnLobby"), "侧栏应有选项键");
                Assert.IsTrue(HasNamed(hudGo.transform, "Tab_0"));
                Assert.IsTrue(HasNamed(hudGo.transform, "Tab_3"));
                Assert.IsTrue(HasNamed(hudGo.transform, "BuildSlot_0"));
                Assert.IsTrue(HasNamed(hudGo.transform, "PowerWell"), "侧栏左侧应有电力条");
                Assert.IsFalse(HasNamed(hudGo.transform, "TopBarFrame"));
                Assert.IsFalse(HasNamed(hudGo.transform, "InfoPanelFrame"));
                Assert.IsFalse(HasNamed(hudGo.transform, "ControlsBar"));

                var credit = FindNamed(hudGo.transform, "CreditBoxFrame");
                var radar = FindNamed(hudGo.transform, "RadarFrame");
                var repair = FindNamed(hudGo.transform, "BtnRepair");
                var tab0 = FindNamed(hudGo.transform, "Tab_0");
                var slot0 = FindNamed(hudGo.transform, "BuildSlot_0");
                Assert.IsFalse(Overlaps(credit, radar), "资金区与雷达不应重叠");
                Assert.IsFalse(Overlaps(radar, repair), "雷达与维修键不应重叠");
                Assert.IsFalse(Overlaps(repair, tab0), "功能键与页签不应重叠");
                Assert.IsFalse(Overlaps(tab0, slot0), "页签与建造格不应重叠");
            }
            finally
            {
                Object.DestroyImmediate(hudGo);
            }
        }

        static bool HasNamed(Transform root, string name) => FindNamed(root, name) != null;

        static RectTransform FindNamed(Transform root, string name)
        {
            var all = root.GetComponentsInChildren<Transform>(true);
            for (int i = 0; i < all.Length; i++)
                if (all[i].name == name) return all[i] as RectTransform ?? all[i].GetComponent<RectTransform>();
            return null;
        }

        static bool Overlaps(RectTransform a, RectTransform b)
        {
            if (a == null || b == null) return false;
            Assert.IsTrue(HudRenderer.TryGetImGuiScreenRect(a, out var ra), a.name + " 应能映射到屏幕矩形");
            Assert.IsTrue(HudRenderer.TryGetImGuiScreenRect(b, out var rb), b.name + " 应能映射到屏幕矩形");
            return ra.Overlaps(rb);
        }

        [Test]
        public void 脏驱动与先比后写防止无变化每帧Rebuild()
        {
            var data = DataManager.Boot(TestPaths.DataDir);
            var w = NewWorld(801, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
            w.Combat.Spawn("rifle", 0, MapBuilder.PlayerSpawn(0));

            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);

            var hudGo = new GameObject("Phase2_DirtyTest");
            try
            {
                var hud = hudGo.AddComponent<HudRenderer>();
                var ugui = hud.UguiView;
                hud.Model.Apply(frame);
                int rev1 = hud.Model.Revision;

                ugui.SyncView(frame, data, 0f);
                int writesAfterFirstSync = ugui.DirtyWriteCount;
                Assert.Greater(writesAfterFirstSync, 0);

                // 帧未变：Apply 不应涨 Revision，SyncView 写入次数必须为 0
                hud.Model.Apply(frame);
                Assert.AreEqual(rev1, hud.Model.Revision, "相同帧状态不应递增 Revision");
                ugui.SyncView(frame, data, 0f);
                Assert.AreEqual(writesAfterFirstSync, ugui.DirtyWriteCount, "无脏状态变化时禁止写 UGUI 属性");

                // 资金变化后才允许触发脏写
                w.Economy.Resources[0] += 250;
                frame.Capture(w, 0, fogOfWar: false);
                hud.Model.Apply(frame);
                Assert.Greater(hud.Model.Revision, rev1);
                ugui.SyncView(frame, data, 0f);
                Assert.Greater(ugui.DirtyWriteCount, writesAfterFirstSync);
                Assert.That(ugui.DisplayedCreditText, Does.Contain("1050"));
            }
            finally
            {
                Object.DestroyImmediate(hudGo);
            }
        }

        [Test]
        public void 四页签切换与BuildTime队列进度与取消退款()
        {
            var data = DataManager.Boot(TestPaths.DataDir);
            var w = NewWorld(802, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);

            var hudGo = new GameObject("Phase2_TabsAndQueue");
            try
            {
                var hud = hudGo.AddComponent<HudRenderer>();
                var ugui = hud.UguiView;
                hud.UiState.Frame = frame;
                hud.Model.Apply(frame);

                Assert.AreEqual(HudTab.Defense, ugui.ActiveTab, "默认页签应为建筑");
                ugui.SelectTab(HudTab.Defense);
                Assert.AreEqual(HudTab.Defense, ugui.ActiveTab);
                ugui.SelectTab(HudTab.Production);
                Assert.AreEqual(HudTab.Production, ugui.ActiveTab);
                ugui.SelectTab(HudTab.Tactical);
                Assert.AreEqual(HudTab.Tactical, ugui.ActiveTab);
                ugui.SelectTab(HudTab.Intel);
                Assert.AreEqual(HudTab.Intel, ugui.ActiveTab);
                ugui.SelectTab(HudTab.Production);
                Assert.AreEqual(HudTab.Production, ugui.ActiveTab);

                w.Combat.Spawn("hq", 0, MapBuilder.PlayerHq(0));
                w.Combat.Spawn("hq", 1, MapBuilder.PlayerHq(1));
                w.Economy.Resources[0] = 2000;
                var o1 = w.QueueTrainUnit(0, "rifle", MapBuilder.PlayerSpawn(0));
                var o2 = w.QueueTrainUnit(0, "rifle", MapBuilder.PlayerSpawn(0));
                Assert.IsNotNull(o1);
                Assert.IsNotNull(o2);
                Advance(w, 30);
                frame.Capture(w, 0, fogOfWar: false);
                hud.Model.Apply(frame);
                Assert.AreEqual(2, hud.Model.GetQueueCount("rifle"));
                Assert.AreEqual(0.5f, hud.Model.GetHeadProgress01("rifle"), 0.05f);

                PlayerCommand? canceled = null;
                hud.UiState.Submit = cmd => canceled = cmd;
                ugui.SyncView(frame, data, 0f);
                Assert.IsTrue(ugui.TryCancelSlot(0, out int refunded));
                Assert.AreEqual(o1.PaidCost, refunded);
                Assert.IsTrue(canceled.HasValue);
                Assert.AreEqual(CommandKind.CancelTrain, canceled.Value.Kind);
                Assert.AreEqual(o2.OrderId, canceled.Value.IntA);
            }
            finally
            {
                Object.DestroyImmediate(hudGo);
            }
        }

        [Test]
        public void 无手柄时键盘轴不得推动镜头()
        {
            Assert.AreEqual(Vector2.zero, RtsCamera.FilterGamepadAxis(false, 1f, -1f, 0.2f));
            Assert.AreNotEqual(Vector2.zero, RtsCamera.FilterGamepadAxis(true, 1f, 0f, 0.2f));
        }

        [Test]
        public void 大厅动态读取全部八阵营并支持中英切换与色盲模式()
        {
            var data = DataManager.Boot(TestPaths.DataDir);
            Assert.AreEqual(8, data.Factions.Count);

            var hudGo = new GameObject("Phase2_LobbyAndLoc");
            try
            {
                var hud = hudGo.AddComponent<HudRenderer>();
                var ugui = hud.UguiView;
                hud.UiState.ShowLobby = true;

                var w = NewWorld(803, (0, "china"), (1, "italy"));
                var frame = new PresentationFrame();
                frame.Capture(w, 0, fogOfWar: false);
                hud.Model.Apply(frame);
                ugui.SyncView(frame, data, 0f);

                Assert.AreEqual(8, ugui.FactionButtonCount, "大厅应动态读取全部 8 个阵营");
                foreach (var fid in data.Factions.Keys)
                    Assert.IsTrue(ugui.HasFactionButton(fid), $"大厅缺少阵营按钮: {fid}");

                Assert.AreEqual("全球烽火", ugui.DisplayedTitleText);
                ugui.ToggleLanguage();
                Assert.AreEqual("en-US", Loc.CurrentLanguage);
                ugui.SyncView(frame, data, 0f);
                Assert.AreEqual("GLOBAL FIRE", ugui.DisplayedTitleText);

                ugui.ColorblindMode = true;
                ugui.SyncView(frame, data, 0f);
                Assert.IsTrue(ugui.ColorblindMode);
            }
            finally
            {
                Object.DestroyImmediate(hudGo);
            }
        }

        [Test]
        public void 双键位预设零冲突与一键切换与Tab热键联动()
        {
            var cfg = InputBindingConfig.CreateDefault();
            Assert.AreEqual(KeyPreset.ClassicRa2, cfg.Preset, "默认预设应为经典红警 2");
            Assert.IsFalse(cfg.HasConflicts(), "经典红警 2 预设必须零键位冲突");
            Assert.AreEqual(KeyCode.Q, cfg.GetKey(InputActionId.TabDefense));
            Assert.AreEqual(KeyCode.W, cfg.GetKey(InputActionId.TabProduction));
            Assert.AreEqual(KeyCode.E, cfg.GetKey(InputActionId.TabTactical));
            Assert.AreEqual(KeyCode.R, cfg.GetKey(InputActionId.TabIntel));
            Assert.AreEqual(KeyCode.H, cfg.GetKey(InputActionId.CameraHome));
            Assert.AreEqual(KeyCode.T, cfg.GetKey(InputActionId.SelectSameType));
            Assert.AreEqual(KeyCode.UpArrow, cfg.GetKey(InputActionId.PanUp));
            Assert.AreEqual(KeyCode.None, cfg.GetKey(InputActionId.TrainTank));
            Assert.AreEqual(KeyCode.None, cfg.GetKey(InputActionId.AttackMove));
            Assert.AreEqual(0, cfg.ResolveTabIndex(k => k == KeyCode.Q));
            Assert.AreEqual(1, cfg.ResolveTabIndex(k => k == KeyCode.W));
            Assert.AreEqual(2, cfg.ResolveTabIndex(k => k == KeyCode.E));
            Assert.AreEqual(3, cfg.ResolveTabIndex(k => k == KeyCode.R));

            // 一键切换现代 RTS 预设且保留个人偏好
            cfg.EdgeScrollEnabled = false;
            cfg.ColorblindMode = true;
            Assert.AreEqual(KeyPreset.ModernRts, cfg.TogglePreset());
            Assert.IsFalse(cfg.HasConflicts(), "现代 RTS 预设必须零键位冲突");
            Assert.IsFalse(cfg.EdgeScrollEnabled);
            Assert.IsTrue(cfg.ColorblindMode);
            Assert.AreEqual(KeyCode.Q, cfg.GetKey(InputActionId.TrainRifle));
            Assert.AreEqual(KeyCode.W, cfg.GetKey(InputActionId.TrainTank));
            Assert.AreEqual(KeyCode.A, cfg.GetKey(InputActionId.AttackMove));
            Assert.AreEqual(KeyCode.UpArrow, cfg.GetKey(InputActionId.PanUp));
            Assert.AreEqual(KeyCode.None, cfg.GetKey(InputActionId.TabProduction));

            // JSON 往返保留预设与 KeyCode.None
            string json = cfg.ToJson();
            var loaded = new InputBindingConfig();
            Assert.IsTrue(loaded.FromJson(json));
            Assert.AreEqual(KeyPreset.ModernRts, loaded.Preset);
            Assert.AreEqual(KeyCode.None, loaded.GetKey(InputActionId.TabProduction));
            Assert.AreEqual(KeyCode.W, loaded.GetKey(InputActionId.TrainTank));

            // 切回经典红警 2
            Assert.AreEqual(KeyPreset.ClassicRa2, loaded.TogglePreset());
            Assert.AreEqual(KeyCode.H, loaded.GetKey(InputActionId.CameraHome));
            Assert.IsFalse(loaded.HasConflicts());
        }

        [Test]
        public void 改键配置持久化与边缘滚屏灵敏度与手柄轮盘交互()
        {
            var cfg = InputBindingConfig.CreateDefault();
            cfg.ApplyPreset(KeyPreset.ModernRts);
            Assert.IsTrue(cfg.TryRebind(InputActionId.TrainRifle, KeyCode.Z, allowSwap: true));
            Assert.AreEqual(KeyCode.Z, cfg.GetKey(InputActionId.TrainRifle));
            Assert.IsFalse(cfg.TryRebind(InputActionId.TrainRifle, KeyCode.None));

            // 同类冲突自动交换
            Assert.IsTrue(cfg.TryRebind(InputActionId.TrainTank, KeyCode.Z, allowSwap: true));
            Assert.AreEqual(KeyCode.Z, cfg.GetKey(InputActionId.TrainTank));
            Assert.AreEqual(KeyCode.W, cfg.GetKey(InputActionId.TrainRifle));

            cfg.EdgeScrollEnabled = false;
            cfg.CameraPanSensitivity = 1.75f;

            string tempPath = Path.Combine(Path.GetTempPath(), "gf_input_cfg_test.json");
            try
            {
                cfg.SaveToFile(tempPath);
                var loaded = new InputBindingConfig();
                Assert.IsTrue(loaded.LoadFromFile(tempPath));
                Assert.AreEqual(KeyCode.Z, loaded.GetKey(InputActionId.TrainTank));
                Assert.AreEqual(KeyCode.W, loaded.GetKey(InputActionId.TrainRifle));
                Assert.IsFalse(loaded.EdgeScrollEnabled);
                Assert.AreEqual(1.75f, loaded.CameraPanSensitivity, 0.001f);
            }
            finally
            {
                if (File.Exists(tempPath)) File.Delete(tempPath);
            }

            // 边缘滚屏与灵敏度
            var camGo = new GameObject("Phase2_Cam");
            try
            {
                var cam = camGo.AddComponent<Camera>();
                cam.pixelRect = new Rect(0, 0, 1280, 720);
                var rig = camGo.AddComponent<RtsCamera>();
                rig.InputConfig = cfg;
                rig.Home();

                Assert.AreEqual(Vector2.zero, rig.ComputeEdgeScrollAxis(new Vector2(2f, 360f), cam.pixelRect, overHud: false));
                cfg.EdgeScrollEnabled = true;
                var edgeAxis = rig.ComputeEdgeScrollAxis(new Vector2(2f, 360f), cam.pixelRect, overHud: false);
                Assert.Less(edgeAxis.x, 0f);
                Assert.AreEqual(Vector2.zero, rig.ComputeEdgeScrollAxis(new Vector2(2f, 360f), cam.pixelRect, overHud: true));

                Vector2 beforePan = rig.CurrentFocus;
                rig.PanByAxis(Vector2.right, 0.05f);
                Assert.Greater(rig.CurrentFocus.x, beforePan.x);
            }
            finally
            {
                Object.DestroyImmediate(camGo);
            }

            // 手柄光标与 8 扇区轮盘
            var data = DataManager.Boot(TestPaths.DataDir);
            var w = NewWorld(804, (0, "china"), (1, "italy"));
            MapBuilder.Build(w);
            var frame = new PresentationFrame();
            frame.Capture(w, 0, fogOfWar: false);

            int submittedTrains = 0;
            BattleView.Submit = cmd => { if (cmd.Kind == CommandKind.Train) submittedTrains++; };

            var pcGo = new GameObject("Phase2_PC");
            try
            {
                var pc = pcGo.AddComponent<PlayerController>();
                pc.StepGamepadInput(frame, new Vector2(1f, 0f), Vector2.zero, false, false, false, false, 0.05f);
                Assert.IsTrue(pc.GamepadCursorVisible);
                Assert.Greater(pc.GamepadCursorPos.x, 0f);

                // 打开轮盘并选扇区 0（rifle）+ 确认提交
                pc.StepGamepadInput(frame, Vector2.zero, Vector2.up, toggleRadial: true, confirmPressed: false, cancelPressed: false, attackMovePressed: false, 0.02f);
                Assert.IsTrue(pc.GamepadRadialOpen);
                Assert.AreEqual(0, pc.GamepadRadialIndex);

                pc.StepGamepadInput(frame, Vector2.zero, Vector2.up, toggleRadial: false, confirmPressed: true, cancelPressed: false, attackMovePressed: false, 0.02f);
                Assert.IsFalse(pc.GamepadRadialOpen);
                Assert.AreEqual(1, submittedTrains);
            }
            finally
            {
                Object.DestroyImmediate(pcGo);
            }
        }

        [Test]
        public void AudioService四轨限流空间衰减持久化与离线Wav加载()
        {
            var go = new GameObject("Phase2_Audio");
            try
            {
                var svc = go.AddComponent<AudioService>();
                svc.HeadlessMode = true;

                float simTime = 10f;
                svc.SetClockForTest(() => simTime);

                // 默认非永久静音
                Assert.IsFalse(svc.IsMuted(AudioBus.Master));
                Assert.Greater(svc.EffectiveVolume(AudioBus.SFX), 0f);

                svc.SetVolume(AudioBus.Master, 0.5f);
                svc.SetVolume(AudioBus.SFX, 0.8f);
                Assert.AreEqual(0.4f, svc.EffectiveVolume(AudioBus.SFX), 0.001f);
                svc.SetMuted(AudioBus.SFX, true);
                Assert.AreEqual(0f, svc.EffectiveVolume(AudioBus.SFX), 0.001f);
                svc.SetMuted(AudioBus.SFX, false);

                // JSON 持久化往返
                string json = svc.ToJson();
                svc.SetVolume(AudioBus.Master, 0.1f);
                Assert.IsTrue(svc.FromJson(json));
                Assert.AreEqual(0.5f, svc.GetVolume(AudioBus.Master), 0.001f);

                // 地面焦点距离衰减
                svc.ListenerFocus = Vector2.zero;
                Assert.AreEqual(1f, svc.ComputeSpatialAttenuation(new Vector2(10f, 0f)), 0.001f);
                float midAtten = svc.ComputeSpatialAttenuation(new Vector2(300f, 0f));
                Assert.Greater(midAtten, 0.05f);
                Assert.Less(midAtten, 1f);
                Assert.AreEqual(0f, svc.ComputeSpatialAttenuation(new Vector2(1200f, 0f)), 0.001f);

                // 单类 SFX <= 3 并发限流
                Assert.IsTrue(svc.PlaySfx("sfx_rifle", Vector2.zero, 1f, 0.5f));
                Assert.IsTrue(svc.PlaySfx("sfx_rifle", Vector2.zero, 1f, 0.5f));
                Assert.IsTrue(svc.PlaySfx("sfx_rifle", Vector2.zero, 1f, 0.5f));
                Assert.IsFalse(svc.PlaySfx("sfx_rifle", Vector2.zero, 1f, 0.5f), "同类别第 4 个并发音效必须被限流");
                Assert.AreEqual(3, svc.GetCategoryActiveCount("sfx_rifle"));

                // 全局总并发 <= 24 限流
                for (int c = 0; c < 7; c++)
                {
                    for (int k = 0; k < 3; k++)
                        Assert.IsTrue(svc.PlaySfx($"cat_{c}", Vector2.zero, 1f, 0.5f));
                }
                Assert.AreEqual(24, svc.ActiveVoiceCount);
                Assert.IsFalse(svc.PlayUi("sfx_ui_click", 1f, 0.5f), "超过全局 24 并发上限必须拒绝");

                // 时钟推进过期后恢复可用
                simTime += 0.6f;
                Assert.AreEqual(0, svc.ActiveVoiceCount);
                Assert.IsTrue(svc.PlayUi("sfx_ui_click", 1f, 0.2f));

                // 离线烘焙免费 .wav 资源可被 Resources.Load 读取
                string[] clips =
                {
                    "sfx_rifle", "sfx_tank_cannon", "sfx_prism_beam", "sfx_tesla_arc",
                    "sfx_explosion", "sfx_ui_click", "sfx_build_complete", "sfx_alert"
                };
                foreach (var name in clips)
                    Assert.IsNotNull(Resources.Load<AudioClip>(name), $"缺少离线烘焙音效资源: {name}");
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
        // ---- GF-P1-15：经典模式 EVA 提示事件与音效映射 ----

        static readonly EvaAlertKind[] AllEvaKinds =
        {
            EvaAlertKind.ConstructionComplete, EvaAlertKind.UnitReady, EvaAlertKind.LowPower,
            EvaAlertKind.HarvesterUnderAttack, EvaAlertKind.BaseUnderAttack, EvaAlertKind.BuildingLost
        };

        static System.Collections.Generic.List<EvaAlertKind> Kinds(System.Collections.Generic.List<EvaAlert> a)
        {
            var k = new System.Collections.Generic.List<EvaAlertKind>();
            foreach (var x in a) k.Add(x.Kind);
            return k;
        }

        [Test]
        public void 经典模式EVA提示由帧差检测()
        {
            var w = new GameWorld(Data, 15, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "P0");
            w.AddPlayer(1, "soviets", "P1");
            w.Combat.Spawn("ra2_gi", 1, new Vector2(600f, 900f));
            var frame = new PresentationFrame();
            var det = new EvaAlertDetector();
            var outA = new System.Collections.Generic.List<EvaAlert>();
            float now = 0f;

            int Step(float dt = 0.1f)
            {
                now += dt;
                outA.Clear();
                frame.Capture(w, 0);
                return det.Detect(frame, now, outA);
            }

            Assert.AreEqual(0, Step(), "首帧只建立基线");

            var plant = w.Combat.Spawn("ra2_allied_power_plant", 0, new Vector2(-100f, -100f));
            Step();
            CollectionAssert.AreEqual(new[] { EvaAlertKind.ConstructionComplete }, Kinds(outA));

            w.Combat.Spawn("ra2_gi", 0, new Vector2(-80f, -100f));
            Step(1.5f);
            CollectionAssert.AreEqual(new[] { EvaAlertKind.UnitReady }, Kinds(outA));

            plant.ApplyDamage(50f);
            Step();
            CollectionAssert.AreEqual(new[] { EvaAlertKind.BaseUnderAttack }, Kinds(outA));
            plant.ApplyDamage(50f);
            Assert.AreEqual(0, Step(), "遇袭提示有冷却");
            plant.ApplyDamage(50f);
            Step(det.UnderAttackCooldown + 0.5f);
            CollectionAssert.AreEqual(new[] { EvaAlertKind.BaseUnderAttack }, Kinds(outA));

            var miner = w.Combat.Spawn("ra2_chrono_miner", 0, new Vector2(-60f, -100f));
            w.Combat.Spawn("ra2_allied_war_factory", 0, new Vector2(-140f, -100f));
            Step(1.5f);
            CollectionAssert.AreEquivalent(new[] { EvaAlertKind.UnitReady, EvaAlertKind.ConstructionComplete }, Kinds(outA));
            miner.ApplyDamage(30f);
            Step();
            CollectionAssert.AreEqual(new[] { EvaAlertKind.HarvesterUnderAttack }, Kinds(outA));

            // 发电厂被毁：建筑丢失 + 电力不足（战车工厂仍耗电）
            plant.ApplyDamage(plant.Hp + 1f);
            Step(1.5f);
            CollectionAssert.AreEquivalent(new[] { EvaAlertKind.BuildingLost, EvaAlertKind.LowPower }, Kinds(outA));
            Assert.AreEqual(0, Step(1.5f), "低电只在上升沿提示一次");

            // 敌方单位变化不触发本方提示
            w.Combat.Spawn("ra2_soviet_barracks", 1, new Vector2(600f, 880f));
            Assert.AreEqual(0, Step(1.5f));
        }

        [Test]
        public void 原创模式不产生EVA提示()
        {
            var w = new GameWorld(Data, 16, GameModeIds.GlobalFireOriginal);
            w.AddPlayer(0, "russia", "P0");
            w.AddPlayer(1, "italy", "P1");
            var frame = new PresentationFrame();
            var det = new EvaAlertDetector();
            var outA = new System.Collections.Generic.List<EvaAlert>();
            frame.Capture(w, 0);
            Assert.AreEqual(0, det.Detect(frame, 0f, outA));
            w.Combat.Spawn("tank", 0, Vector2.zero);
            frame.Capture(w, 0);
            Assert.AreEqual(0, det.Detect(frame, 2f, outA));
            Assert.AreEqual(0, outA.Count);
        }

        [Test]
        public void EVA提示音效映射与串行播放()
        {
            var go = new GameObject("Phase2_Eva");
            try
            {
                var svc = go.AddComponent<AudioService>();
                svc.HeadlessMode = true;
                float t = 100f;
                svc.SetClockForTest(() => t);
                svc.ClearActiveVoices();

                var clips = new System.Collections.Generic.HashSet<string>();
                foreach (var k in AllEvaKinds)
                {
                    var clip = AudioService.EvaClipFor(k);
                    Assert.IsNotEmpty(clip, k.ToString());
                    Assert.IsTrue(clips.Add(clip), $"{k} 音效不得复用");
                    Assert.IsNotNull(Resources.Load<AudioClip>(clip), $"缺少原创 EVA 音效资源: {clip}");
                }

                Assert.IsTrue(svc.PlayEva(EvaAlertKind.UnitReady, 1f, 0.5f));
                Assert.IsFalse(svc.PlayEva(EvaAlertKind.LowPower, 1f, 0.5f), "EVA 同一时刻只播一条");
                Assert.AreEqual(1, svc.GetCategoryActiveCount(AudioService.EvaCategory));
                t += 0.6f;
                var batch = new System.Collections.Generic.List<EvaAlert>
                {
                    new EvaAlert { Kind = EvaAlertKind.BaseUnderAttack },
                    new EvaAlert { Kind = EvaAlertKind.BuildingLost }
                };
                Assert.AreEqual(1, svc.ConsumeEvaAlerts(batch));

                t += 5f;
                svc.SetMuted(AudioBus.UI, true);
                Assert.IsFalse(svc.PlayEva(EvaAlertKind.ConstructionComplete), "UI 总线静音时不播放");
                svc.SetMuted(AudioBus.UI, false);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
