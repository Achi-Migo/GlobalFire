using NUnit.Framework;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Presentation;
using GlobalFire.UI;

namespace GlobalFire.Tests
{
    /// <summary>GF-P1-19：经典侧边栏 HUD（资金滚动、真实电力条、雷达断电 / 黑幕、遇袭指示）。</summary>
    public class ClassicSidebarHudTests : GameTestBase
    {
        [Test]
        public void 资金滚动计数单调逼近且有限时间追平()
        {
            Assert.AreEqual(500, ClassicSidebarLogic.StepCredits(500, 2500, 0f), "dt=0 不滚动");
            Assert.AreEqual(700, ClassicSidebarLogic.StepCredits(700, 700, 0.1f));

            int shown = 500;
            int prev = shown;
            int steps = 0;
            while (shown != 2500 && steps < 100)
            {
                shown = ClassicSidebarLogic.StepCredits(shown, 2500, 0.05f);
                Assert.Greater(shown, prev, "上涨时单调递增");
                Assert.LessOrEqual(shown, 2500, "不得越过目标");
                prev = shown;
                steps++;
            }
            Assert.AreEqual(2500, shown);
            Assert.LessOrEqual(steps * 0.05f, 1.5f, "2000 差额在 1.5 秒内追平");

            int down = ClassicSidebarLogic.StepCredits(1000, 990, 0.016f);
            Assert.Less(down, 1000);
            Assert.GreaterOrEqual(down, 990, "扣款时向下滚动且不越过目标");
        }

        [Test]
        public void 真实电力条按发电耗电换算刻度与状态()
        {
            ClassicSidebarLogic.ComputePowerBar(200, 50, false, 20, out int lit, out int mark, out var st);
            Assert.AreEqual(16, lit, "满刻度 = max × 1.25，发电 200 → 16 格");
            Assert.AreEqual(3, mark, "耗电 50 落在第 4 格");
            Assert.AreEqual(PowerBarState.Normal, st);

            ClassicSidebarLogic.ComputePowerBar(200, 180, false, 20, out _, out _, out st);
            Assert.AreEqual(PowerBarState.Tight, st, "耗电 ≥ 85% 发电为临界");

            ClassicSidebarLogic.ComputePowerBar(100, 150, true, 20, out lit, out mark, out st);
            Assert.AreEqual(PowerBarState.Low, st);
            Assert.Less(lit, mark + 1, "低电时耗电刻度高于发电亮格");

            ClassicSidebarLogic.ComputePowerBar(0, 0, false, 20, out lit, out mark, out st);
            Assert.AreEqual(0, lit);
            Assert.AreEqual(-1, mark, "无耗电不画刻度");
            Assert.AreEqual(PowerBarState.Normal, st);

            Assert.IsTrue(ClassicSidebarLogic.AlertBlinkOn(0.1f));
            Assert.IsFalse(ClassicSidebarLogic.AlertBlinkOn(0.6f));
            Assert.AreEqual(2, ClassicSidebarLogic.PingRadius(0f, 9));
            Assert.Greater(ClassicSidebarLogic.PingRadius(0.9f, 9), ClassicSidebarLogic.PingRadius(0.2f, 9));
        }

        [Test]
        public void 经典侧边栏雷达断电黑屏与遇袭指示及资金滚动()
        {
            var w = new GameWorld(Data, 23, GameModeIds.ClassicRa2);
            w.AddPlayer(0, "allies", "P0");
            w.AddPlayer(1, "soviets", "P1");
            var plant = w.Combat.Spawn("ra2_allied_power_plant", 0, new Vector2(-100f, -100f));
            var frame = new PresentationFrame();
            frame.Capture(w, 0);
            Assert.IsTrue(frame.ClassicConstruction && frame.ClassicPower && frame.ShroudEnabled);

            var hudGo = new GameObject("ClassicSidebar_Hud");
            try
            {
                var hud = hudGo.AddComponent<HudRenderer>();
                var ugui = hud.UguiView;
                hud.Model.Apply(frame);
                ugui.SyncView(frame, Data, 0.1f);
                Assert.IsTrue(ugui.RadarOfflineVisible, "没有雷达建筑时小地图黑屏");
                Assert.IsFalse(ugui.AttackAlertActive);

                w.Combat.Spawn("ra2_allied_radar", 0, new Vector2(-140f, -100f));
                frame.Capture(w, 0);
                hud.Model.Apply(frame);
                ugui.SyncView(frame, Data, 0.1f);
                Assert.IsFalse(ugui.RadarOfflineVisible, "雷达建成且供电后恢复");

                // 资金滚动：不瞬间跳变，若干帧后追平
                int before = ugui.ShownCredits;
                w.Economy.Resources[0] += 1000;
                frame.Capture(w, 0);
                hud.Model.Apply(frame);
                ugui.SyncView(frame, Data, 0.1f);
                int target = hud.Model.EffectiveDisplayCredits;
                Assert.Greater(ugui.ShownCredits, before);
                Assert.Less(ugui.ShownCredits, target, "资金计数应滚动而非瞬间跳到目标");
                for (int i = 0; i < 20; i++) ugui.SyncView(frame, Data, 0.1f);
                Assert.AreEqual(target, ugui.ShownCredits);
                Assert.That(ugui.DisplayedCreditText, Does.Contain(target.ToString()));

                // 基地遇袭：侧边栏闪烁指示 + 雷达脉冲，超时后消失
                plant.ApplyDamage(50f);
                frame.Capture(w, 0);
                hud.Model.Apply(frame);
                ugui.SyncView(frame, Data, 0.1f);
                Assert.IsTrue(ugui.AttackAlertActive, "基地遇袭应显示指示");
                Assert.AreEqual(1, ugui.ActiveRadarPingCount);
                for (int i = 0; i < 50; i++) ugui.SyncView(frame, Data, 0.1f);
                Assert.IsFalse(ugui.AttackAlertActive, "指示超时后熄灭");
                Assert.AreEqual(0, ugui.ActiveRadarPingCount);
            }
            finally
            {
                Object.DestroyImmediate(hudGo);
            }
        }
    }
}
