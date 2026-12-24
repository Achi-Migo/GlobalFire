using UnityEngine;
using GlobalFire.Presentation;

namespace GlobalFire.UI
{
    public enum PowerBarState
    {
        Normal = 0,
        Tight = 1,
        Low = 2
    }

    /// <summary>
    /// GF-P1-19 经典侧边栏的纯表现计算：资金滚动计数、真实电力条、雷达断电判定、遇袭指示脉冲。
    /// 只读 PresentationFrame / 传入的数值，不接触模拟世界与随机数，便于 EditMode 单测。
    /// </summary>
    public static class ClassicSidebarLogic
    {
        /// <summary>资金滚动最低速度（每秒），保证尾段不拖沓。</summary>
        public const float CreditTickMinPerSecond = 400f;
        /// <summary>滚动速度 = 剩余差额 / 该时间常数（先快后慢，再由最低速度收尾）。</summary>
        public const float CreditTickCatchUpSeconds = 0.35f;
        /// <summary>电力条顶部留白比例（满格 = max(发电, 耗电) × 该值）。</summary>
        public const float PowerBarHeadroom = 1.25f;
        /// <summary>耗电 / 发电 达到该比例时显示黄色（临界）。</summary>
        public const float PowerTightRatio = 0.85f;
        /// <summary>遇袭指示与雷达脉冲持续时长（秒）。</summary>
        public const float AttackAlertSeconds = 4f;
        public const float RadarPingSeconds = 3f;

        /// <summary>资金显示值向目标值滚动一步；dt&lt;=0 时不动。</summary>
        public static int StepCredits(int shown, int target, float deltaTime)
        {
            if (shown == target || deltaTime <= 0f) return shown;
            int diff = target - shown;
            int abs = diff > 0 ? diff : -diff;
            float speed = Mathf.Max(CreditTickMinPerSecond, abs / CreditTickCatchUpSeconds);
            int step = Mathf.Max(1, Mathf.CeilToInt(speed * deltaTime));
            if (step >= abs) return target;
            return diff > 0 ? shown + step : shown - step;
        }

        /// <summary>
        /// 真实电力条：亮格数表示发电量，drainMark 为耗电量所在格（-1 表示无耗电）。
        /// 刻度按 max(发电, 耗电) 加留白自适应，避免数值大时满格、小时空格。
        /// </summary>
        public static void ComputePowerBar(int output, int drain, bool lowPower, int segments,
            out int lit, out int drainMark, out PowerBarState state)
        {
            int segs = Mathf.Max(1, segments);
            int o = Mathf.Max(0, output);
            int d = Mathf.Max(0, drain);
            float full = Mathf.Max(1, Mathf.Max(o, d)) * PowerBarHeadroom;
            float perSeg = full / segs;
            lit = Mathf.Clamp(Mathf.RoundToInt(o / perSeg), 0, segs);
            drainMark = d <= 0 ? -1 : Mathf.Clamp(Mathf.CeilToInt(d / perSeg) - 1, 0, segs - 1);
            if (lowPower || d > o) state = PowerBarState.Low;
            else if (d > 0 && d >= o * PowerTightRatio) state = PowerBarState.Tight;
            else state = PowerBarState.Normal;
        }

        /// <summary>经典模式：雷达未通电或没有雷达建筑时小地图黑屏。</summary>
        public static bool IsRadarOffline(PresentationFrame frame) =>
            frame != null && frame.ClassicConstruction && frame.ClassicPower && !frame.RadarOnline;

        /// <summary>遇袭指示闪烁：每 0.5 秒切换一次，返回是否点亮。</summary>
        public static bool AlertBlinkOn(float age) => age >= 0f && ((int)(age * 2f) & 1) == 0;

        /// <summary>雷达脉冲环半径（像素），随时间由 2 扩到 maxRadius。</summary>
        public static int PingRadius(float age, int maxRadius)
        {
            float t = Mathf.Repeat(Mathf.Max(0f, age), 1f);
            return Mathf.Max(2, Mathf.RoundToInt(2f + t * (maxRadius - 2)));
        }
    }
}
