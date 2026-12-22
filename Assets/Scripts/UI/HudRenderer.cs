using UnityEngine;
using UnityEngine.UI;
using GlobalFire.Core;
using GlobalFire.Presentation;

namespace GlobalFire.UI
{
    /// <summary>
    /// 经典原版红警 2 高清保形右侧指挥边栏控制器：
    /// 全面托管至 5 层动静分区 <see cref="UguiHudView"/>，下线原大块 OnGUI 绘制，
    /// 并保持对外公开的 TrainRect / MapRect / SidebarRect（经 RectTransformUtility 映射回 IMGUI 左上角坐标系）
    /// 与 BattleView.OverHud 契约完全兼容。
    /// </summary>
    public class HudRenderer : MonoBehaviour
    {
        public HudModel Model = new();
        HudUiState _uiState;
        public HudUiState UiState
        {
            get => _uiState ?? BattleView.State;
            set => _uiState = value ?? BattleView.State;
        }

        public UguiHudView UguiView
        {
            get
            {
                EnsureUgui();
                return _ugui;
            }
        }

        public Rect TrainRect =>
            _ugui != null && TryGetImGuiScreenRect(_ugui.TrainSlot0RectTransform, out var r)
                ? r
                : layout.Train;

        public Rect MapRect =>
            _ugui != null && TryGetImGuiScreenRect(_ugui.RadarRectTransform, out var r)
                ? r
                : layout.Map;

        public Rect SidebarRect =>
            _ugui != null && TryGetImGuiScreenRect(_ugui.SidebarRectTransform, out var r)
                ? r
                : layout.Sidebar;

        public struct Layout
        {
            public Rect Sidebar, CreditBar, PowerGauge, Map, Train, Info, Orders, Top, Tactical, Controls, BlackMarket;

            public Layout(float w, float h)
            {
                float sideW = Mathf.Clamp(w * 0.175f, 168f, 236f);
                float sideX = w - sideW - 6f;
                Sidebar = new Rect(sideX, 6f, sideW, h - 12f);

                CreditBar = new Rect(sideX + 8f, 12f, sideW - 16f, 28f);

                float mapSize = Mathf.Clamp(Mathf.Min(sideW - 20f, h * 0.225f), 96f, 180f);
                Map = new Rect(sideX + (sideW - mapSize) * 0.5f, CreditBar.yMax + 8f, mapSize, mapSize);

                float railTop = Map.yMax + 34f;
                float railH = Mathf.Max(140f, h - railTop - 16f);
                PowerGauge = new Rect(sideX + 8f, railTop, 12f, railH);

                float gridX = sideX + 24f;
                float gridW = sideW - 32f;
                float ordersH = Mathf.Clamp(railH * 0.52f, 108f, 218f);
                Orders = new Rect(gridX, railTop, gridW, ordersH);

                float cardGap = 4f;
                float cardW = (gridW - cardGap - 8f) * 0.5f;
                float cardH = Mathf.Clamp((ordersH - 26f - cardGap * 2f) / 3f, 26f, 58f);
                Train = new Rect(gridX + 4f, Orders.y + 22f, cardW, cardH);

                float tacY = Orders.yMax + 6f;
                float rem = Mathf.Max(88f, h - tacY - 16f);
                float tacH = Mathf.Clamp((rem - 6f) * 0.52f, 44f, 104f);
                Tactical = new Rect(gridX, tacY, gridW, tacH);

                float bmY = Tactical.yMax + 6f;
                float bmH = Mathf.Max(40f, h - bmY - 16f);
                BlackMarket = new Rect(gridX, bmY, gridW, bmH);

                float fieldW = Mathf.Max(260f, sideX - 24f);
                Top = new Rect(12f, 10f, fieldW, 38f);
                float ctrlW = Mathf.Min(508f, fieldW);
                Controls = new Rect(Top.xMax - ctrlW, Top.yMax + 6f, ctrlW, 26f);

                float infoW = Mathf.Min(388f, fieldW);
                Info = new Rect(12f, h - 84f, infoW, 72f);
            }
        }

        static readonly Vector3[] s_corners = new Vector3[4];

        Layout layout;
        UguiHudView _ugui;
        Camera _cam;
        RtsCamera _rig;
        int _lastTickChecked = -1;
        bool _inspectField;

        void Awake()
        {
            EnsureUgui();
        }

        void OnEnable()
        {
            EnsureUgui();
            UiState.OverHud = Over;
        }

        void OnDisable()
        {
            if (UiState.OverHud == Over) UiState.OverHud = null;
        }

        void Start()
        {
            _cam = Camera.main;
            if (_cam) _rig = _cam.GetComponent<RtsCamera>();
        }

        RtsCamera ResolveCameraRig()
        {
            if (_rig != null) return _rig;
            if (_cam == null) _cam = Camera.main;
            if (_cam != null) _rig = _cam.GetComponent<RtsCamera>();
            return _rig;
        }

        void EnsureUgui()
        {
            if (_ugui != null) return;
            _ugui = GetComponent<UguiHudView>();
            if (_ugui == null) _ugui = gameObject.AddComponent<UguiHudView>();
            _ugui.Initialize(Model, UiState, ResolveCameraRig, () => _inspectField = true);
        }

        void LateUpdate()
        {
            EnsureUgui();
            EventBus.DrainMainThread();
            layout = new Layout(Screen.width, Screen.height);
            var f = UiState.Frame;
            if (f != null)
            {
                if (!f.IsOver && f.Tick < _lastTickChecked)
                {
                    _inspectField = false;
                    _ugui.SetInspectField(false);
                }
                _lastTickChecked = f.Tick;
                Model.Apply(f);
            }

            _ugui.SyncView(f, DataManager.Instance ?? DataManager.LatestValid, Time.unscaledDeltaTime);
        }

        bool Over(Vector2 screen)
        {
            if (UiState.ShowLobby || (Model.IsOver && !_inspectField)) return true;

            if (_ugui != null && Screen.width >= 600 && Screen.height >= 400
                && TryGetImGuiScreenRect(_ugui.SidebarRectTransform, out var sideImGui)
                && sideImGui.width <= Screen.width * 0.25f)
            {
                if (ContainsScreenPoint(_ugui.SidebarRectTransform, screen)
                    || ContainsScreenPoint(_ugui.TopBarRectTransform, screen)
                    || ContainsScreenPoint(_ugui.InfoRectTransform, screen))
                    return true;
                if (UiState.CanControlMatch && Screen.width >= 760
                    && ContainsScreenPoint(_ugui.ControlsRectTransform, screen))
                    return true;
                return false;
            }

            var p = new Vector2(screen.x, Screen.height - screen.y);
            if (layout.Sidebar.Contains(p) || layout.Top.Contains(p) || layout.Info.Contains(p))
                return true;
            if (UiState.CanControlMatch && Screen.width >= 760 && layout.Controls.Contains(p))
                return true;
            return false;
        }

        static bool ContainsScreenPoint(RectTransform rt, Vector2 screenBottomLeft)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(rt, screenBottomLeft, null);
        }

        /// <summary>
        /// 将 ScreenSpaceOverlay UGUI RectTransform 的世界四角通过 RectTransformUtility
        /// 映射到与 IMGUI 一致的左上角坐标系屏幕矩形。
        /// </summary>
        public static bool TryGetImGuiScreenRect(RectTransform rt, out Rect rect)
        {
            if (rt == null || Screen.width <= 0 || Screen.height <= 0 || !rt.gameObject.activeInHierarchy)
            {
                rect = default;
                return false;
            }

            rt.GetWorldCorners(s_corners);
            float minX = float.MaxValue, minY = float.MaxValue;
            float maxX = float.MinValue, maxY = float.MinValue;
            for (int i = 0; i < 4; i++)
            {
                Vector2 sp = RectTransformUtility.WorldToScreenPoint(null, s_corners[i]);
                if (sp.x < minX) minX = sp.x;
                if (sp.y < minY) minY = sp.y;
                if (sp.x > maxX) maxX = sp.x;
                if (sp.y > maxY) maxY = sp.y;
            }

            float w = maxX - minX;
            float h = maxY - minY;
            if (w < 1f || h < 1f)
            {
                rect = default;
                return false;
            }

            rect = new Rect(minX, Screen.height - maxY, w, h);
            return true;
        }

        public static Vector2 MapWorld(Rect r, Vector2 p) =>
            new Vector2((p.x - r.center.x) * 2f * MapBuilder.Half / r.width,
                        (r.center.y - p.y) * 2f * MapBuilder.Half / r.height);

        public static string Result(int winner, int local) =>
            winner < 0 ? Loc.Get("result.draw") : winner == local ? Loc.Get("result.victory") : Loc.Get("result.defeat");
    }
}
