using System.Collections.Generic;
using UnityEngine;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Units;

namespace GlobalFire.UI
{
    // CEO 终版拍板：经典原版红警 2 高清保形右侧指挥边栏（拉丝银灰钢甲倒角 + 深海蓝电光细边 + 高清晰中文）
    public class HudRenderer : MonoBehaviour
    {
        public HudModel Model = new();
        HudUiState _uiState;
        public HudUiState UiState
        {
            get => _uiState ?? BattleView.State;
            set => _uiState = value ?? BattleView.State;
        }
        public Rect TrainRect => layout.Train;
        public Rect MapRect => layout.Map;
        public Rect SidebarRect => layout.Sidebar;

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

        Layout layout;
        readonly string[] types = { "rifle", "tank", "sniper" };
        readonly string[] trainHotkeys = { "Q", "W", "E" };
        readonly string[] cardIds = { "french_salute", "pasta_slip", "tea_time", "mis_fire" };
        readonly string[] cardLabelKeys = { "card.french_salute.short", "card.pasta_slip.short", "card.tea_time.short", "card.mis_fire.short" };
        readonly string[] intelIds = { "heat_scan", "spy_satellite", "god_view", "emergency_repair" };
        readonly string[] intelLabelKeys = { "card.heat_scan.short", "card.spy_satellite.short", "card.god_view.short", "card.emergency_repair.short" };
        readonly string[] ra2TabKeys = { "hud.tab.production", "hud.tab.defense", "hud.tab.tactical", "hud.tab.intel" };

        // 经典原版红警 2 高清保形配色：拉丝银灰钢甲 × 深海蓝电光细边（清晰度与对比度增强）
        static readonly Color SteelOuter = new Color32(126, 138, 152, 255);
        static readonly Color SteelBody = new Color32(62, 72, 84, 250);
        static readonly Color SteelPlate = new Color32(84, 96, 112, 255);
        static readonly Color SteelHover = new Color32(106, 122, 140, 255);
        static readonly Color BevelHi = new Color32(182, 194, 208, 255);
        static readonly Color BevelLo = new Color32(28, 34, 42, 255);
        static readonly Color NavyRecess = new Color32(10, 22, 46, 255);
        static readonly Color DarkWell = new Color32(20, 26, 34, 255);
        static readonly Color BlueRim = new Color32(56, 152, 255, 255);
        static readonly Color BlueGlow = new Color32(96, 188, 255, 255);
        static readonly Color BlueTab = new Color32(24, 86, 184, 255);
        static readonly Color BlueTabActive = new Color32(48, 144, 255, 255);
        static readonly Color CrispWhite = new Color32(246, 250, 255, 255);
        static readonly Color DimSteel = new Color32(184, 196, 210, 255);
        static readonly Color BrightGold = new Color32(255, 214, 92, 255);
        static readonly Color AlliedBlue = new Color32(78, 194, 255, 255);
        static readonly Color SovietRed = new Color32(246, 82, 72, 255);
        static readonly Color PowerGreen = new Color32(64, 240, 96, 255);
        static readonly Color PowerYellow = new Color32(255, 212, 62, 255);
        static readonly Color PowerRed = new Color32(242, 62, 54, 255);
        static readonly Color CyanGlow = new Color32(84, 238, 232, 255);
        static readonly Color TextShadow = new Color(0f, 0f, 0f, 0.72f);

        GUIStyle label;
        static Font _uiFont;
        static bool _uiFontLoaded;
        HudIconAtlas _icons;
        Camera cam;
        RtsCamera rig;
        readonly Vector2[] corners = new Vector2[4];
        readonly Dictionary<string, int> _squadCounts = new();
        PresentationFrame f;
        bool _inspectField;
        int _lastTickChecked = -1;
        int _lobbyModeChoice;
        string _lobbyRoomDraft = "GlobalFireMatch";
        string _lobbyFactionDraft = "china";
        bool _lobbyHuman10HzDraft = true;

        void OnEnable() { UiState.OverHud = Over; }
        void OnDisable() { if (UiState.OverHud == Over) UiState.OverHud = null; }
        void OnDestroy() { _icons?.Dispose(); _icons = null; }
        void Start() { cam = Camera.main; if (cam) rig = cam.GetComponent<RtsCamera>(); }

        void LateUpdate()
        {
            EventBus.DrainMainThread();
            layout = new Layout(Screen.width, Screen.height);
            f = UiState.Frame;
            if (f != null)
            {
                if (!f.IsOver && f.Tick < _lastTickChecked) _inspectField = false;
                _lastTickChecked = f.Tick;
                Model.Apply(f);
            }
        }

        bool Over(Vector2 screen)
        {
            var p = new Vector2(screen.x, Screen.height - screen.y);
            if (UiState.ShowLobby || (Model.IsOver && !_inspectField)) return true;
            if (layout.Sidebar.Contains(p) || layout.Top.Contains(p) || layout.Info.Contains(p))
                return true;
            if (UiState.CanControlMatch && Screen.width >= 760 && layout.Controls.Contains(p))
                return true;
            return false;
        }

        static void Box(Rect r, Color c)
        {
            GUI.color = c;
            GUI.DrawTexture(r, Texture2D.whiteTexture);
            GUI.color = Color.white;
        }

        // 经典红警 2 拉丝银灰钢甲 3D 倒角边框（高清晰亮边 + 深阴影边，无暗黑魔改）
        static void BevelRect(Rect r, Color fill, Color topLeft, Color bottomRight, float border = 1f)
        {
            Box(r, fill);
            Box(new Rect(r.x, r.y, r.width, border), topLeft);
            Box(new Rect(r.x, r.y, border, r.height), topLeft);
            Box(new Rect(r.x, r.yMax - border, r.width, border), bottomRight);
            Box(new Rect(r.xMax - border, r.y, border, r.height), bottomRight);
        }

        void DrawBrushedOverlay(Rect r, Color tint)
        {
            var tex = _icons?.GetBrushedSteel();
            if (tex == null) return;
            GUI.color = tint;
            GUI.DrawTextureWithTexCoords(r, tex, new Rect(0f, 0f, r.width / 64f, r.height / 64f));
            GUI.color = Color.white;
        }

        void SteelPanel(Rect r, Color accent, bool sidebarFrame = false)
        {
            Box(new Rect(r.x + 2, r.y + 3, r.width, r.height), new Color(0, 0, 0, 0.34f));
            BevelRect(r, sidebarFrame ? SteelOuter : SteelBody, BevelHi, BevelLo, 2f);
            if (sidebarFrame)
            {
                // 机加工拉丝银钢微纹理覆层（还原原版红警 2 金属铝钢边栏质感）
                DrawBrushedOverlay(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), new Color(1f, 1f, 1f, 0.28f));
                var inner = new Rect(r.x + 3, r.y + 3, r.width - 6, r.height - 6);
                BevelRect(inner, SteelBody, BevelLo, BevelHi, 1f);
                DrawBrushedOverlay(new Rect(inner.x + 1, inner.y + 1, inner.width - 2, inner.height - 2), new Color(0.86f, 0.92f, 0.98f, 0.22f));
                // 顶部拉丝银光棱线 + 底部经典电光蓝灯条
                Box(new Rect(inner.x + 2, inner.y + 1, inner.width - 4, 1), new Color(0.88f, 0.94f, 1f, 0.32f));
                Box(new Rect(r.x + 24, r.yMax - 8, r.width - 48, 3), BlueRim);
                Box(new Rect(r.x + 34, r.yMax - 7, r.width - 68, 1), BlueGlow);
            }
            else
            {
                DrawBrushedOverlay(new Rect(r.x + 2, r.y + 2, r.width - 4, r.height - 4), new Color(0.88f, 0.94f, 1f, 0.20f));
                Box(new Rect(r.x + 2, r.y + 2, r.width - 4, 2), accent);
            }
        }

        // 清晰度增强文本绘制：增加 1px 深色锐化投影，日光/银灰钢板上均清晰锐利
        void Text(float x, float y, float w, string text, Color color, int size = 13, bool bold = false, bool center = false)
        {
            TextAlign(new Rect(x, y, w, size + 8), text, color, size, bold, center ? TextAnchor.MiddleCenter : TextAnchor.MiddleLeft);
        }

        void TextAlign(Rect rect, string text, Color color, int size, bool bold, TextAnchor align)
        {
            label.fontSize = size;
            label.fontStyle = bold ? FontStyle.Bold : FontStyle.Normal;
            label.alignment = align;
            label.normal.textColor = TextShadow;
            GUI.Label(new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height), text, label);
            label.normal.textColor = color;
            GUI.Label(rect, text, label);
        }

        static void Line(Vector2 a, Vector2 b, Color c)
        {
            var old = GUI.matrix;
            GUIUtility.RotateAroundPivot(Mathf.Atan2(b.y - a.y, b.x - a.x) * Mathf.Rad2Deg, a);
            Box(new Rect(a.x, a.y, Vector2.Distance(a, b), 1.5f), c);
            GUI.matrix = old;
        }

        static Font GetUiFont()
        {
            if (!_uiFontLoaded)
            {
                _uiFontLoaded = true;
                _uiFont = Resources.Load<Font>("NotoSansSC-Regular");
            }
            return _uiFont;
        }

        void OnGUI()
        {
            var data = DataManager.Instance;
            if (data == null || !data.IsLoaded || f == null || Screen.width < 600) return;
            var uiFont = GetUiFont();
            if (uiFont != null && GUI.skin != null && GUI.skin.font != uiFont)
                GUI.skin.font = uiFont;
            if (label == null)
            {
                label = new GUIStyle(GUI.skin.label) { wordWrap = false, clipping = TextClipping.Clip, padding = new RectOffset() };
                if (uiFont != null) label.font = uiFont;
            }
            else if (uiFont != null && label.font != uiFont)
            {
                label.font = uiFont;
            }
            _icons ??= new HudIconAtlas();
            GUI.depth = -20;

            DrawTopStrip();
            if (BattleView.CanControlMatch && Screen.width >= 760)
                DrawControls();

            DrawNotices();
            DrawRightCommandSidebar(data);
            DrawInfo(data);
            DrawTargetingBanner(data);

            if (BattleView.ShowLobby)
                DrawLobbyModal(data);
            else if (f.IsOver)
            {
                if (!_inspectField) DrawResult();
                else DrawInspectReturnBar();
            }
        }

        void DrawTopStrip()
        {
            var top = layout.Top;
            SteelPanel(top, BattleView.IsPaused ? SovietRed : BlueRim);
            float w = top.width;
            Text(top.x + 12, top.y + 7, 92, Loc.Get("hud.title"), BrightGold, 16, true);
            string capStr = f.UnitCap > 0 ? $"{Model.AliveUnits}/{f.UnitCap}" : $"{Model.AliveUnits}";
            Text(top.x + w * 0.17f, top.y + 8, w * 0.17f, Loc.Get("hud.forces", capStr), CrispWhite, 13, true);
            Text(top.x + w * 0.35f, top.y + 8, w * 0.18f, Loc.Get("hud.beacons", Model.BeaconsOwned, Model.BeaconsTotal), DimSteel, 13, true);
            float sx = top.x + w * 0.54f;
            float sw = w * 0.28f;
            Text(sx, top.y + 3, sw, Loc.Get("hud.score", Model.Score, $"{f.WinScore:0}"), CrispWhite, 12, true);
            BevelRect(new Rect(sx, top.y + 26, sw, 5), NavyRecess, BevelLo, BevelHi, 1f);
            Box(new Rect(sx + 1, top.y + 27, (sw - 2) * Mathf.Clamp01(f.Score / Mathf.Max(f.WinScore, 1)), 3), BrightGold);
            Text(top.xMax - 82, top.y + 7, 74, Model.TimeText, CrispWhite, 15, true, true);
        }

        void DrawRightCommandSidebar(DataManager data)
        {
            SteelPanel(layout.Sidebar, BlueRim, true);

            // 1. 顶部深海蓝高清内嵌资金栏（还原原版红警 2 资金框 + 战术点）
            var cr = layout.CreditBar;
            BevelRect(cr, NavyRecess, BlueRim, BlueRim, 2f);
            Text(cr.x + 8, cr.y + 3, cr.width * 0.58f, $"${Model.Resources}", CrispWhite, 15, true);
            Text(cr.x + cr.width * 0.56f, cr.y + 5, cr.width * 0.42f, Loc.Get("hud.tactical_points", Model.TacticalPoints), CyanGlow, 11, true, true);

            // 2. 经典蓝框战术雷达小地图
            DrawMap();

            // 3. 雷达下方经典金属倒角快捷按钮（回基地 / 建造地堡 / 作战大厅）
            float btnY = layout.Map.yMax + 6f;
            float btnW = (layout.Sidebar.width - 24f) / 3f;
            if (Pill(new Rect(layout.Sidebar.x + 8f, btnY, btnW - 2f, 22f), Loc.Get("hud.btn.home"), false, BlueGlow) && rig)
                rig.Home();
            if (Pill(new Rect(layout.Sidebar.x + 10f + btnW, btnY, btnW - 2f, 22f), Loc.Get("hud.btn.bunker"), BattleView.PendingBuildId == "bunker", CyanGlow))
            {
                var bDef = data.Unit("bunker");
                if (!f.IsOver && f.Resources >= bDef.cost)
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    BattleView.PendingCardId = null;
                    BattleView.PendingBuildId = BattleView.PendingBuildId == "bunker" ? null : "bunker";
                }
            }
            if (Pill(new Rect(layout.Sidebar.x + 12f + btnW * 2f, btnY, btnW - 4f, 22f), Loc.Get("hud.btn.lobby"), BattleView.ShowLobby, BrightGold))
            {
                _lobbyRoomDraft = string.IsNullOrEmpty(BattleView.LobbySessionName) ? "GlobalFireMatch" : BattleView.LobbySessionName;
                _lobbyFactionDraft = string.IsNullOrEmpty(BattleView.LobbyFactionId) ? "china" : BattleView.LobbyFactionId;
                _lobbyHuman10HzDraft = BattleView.LobbyHuman10Hz;
                BattleView.ShowLobby = !BattleView.ShowLobby;
            }

            // 4. 左侧经典红警竖向分段电力条（下红→中黄→上绿，高清凹槽发光格）
            DrawVerticalPowerGauge();

            // 5. 经典 4 蓝光分类页签 + 2 列高清晰建造网格
            DrawOrders(data);

            // 6. 战术卡牌 2×2 网格
            DrawTacticalStrip(data);

            // 7. 黑市情报 2×2 网格
            DrawBlackMarketBar(data);
        }

        void DrawVerticalPowerGauge()
        {
            var g = layout.PowerGauge;
            BevelRect(g, DarkWell, BevelLo, BevelHi, 1f);

            int segs = 20;
            float ratio = f.UnitCap > 0
                ? Mathf.Clamp01(1f - (float)Model.AliveUnits / Mathf.Max(1, f.UnitCap) * 0.55f)
                : 0.88f;
            float segH = (g.height - 4f) / segs;
            int lit = Mathf.RoundToInt(ratio * segs);
            for (int i = 0; i < segs; i++)
            {
                // 与原版红警 2 一致：底部为红、中部为黄、顶部为亮绿，电量充足时向上点亮至绿色区
                float y = g.yMax - 2f - (i + 1) * segH;
                bool on = i < lit;
                Color c = i < 6 ? PowerRed : i < 12 ? PowerYellow : PowerGreen;
                if (!on) c = new Color(c.r * 0.16f, c.g * 0.16f, c.b * 0.16f, 1f);
                Box(new Rect(g.x + 2, y + 1, g.width - 4, Mathf.Max(2f, segH - 2f)), c);
            }
        }

        void DrawControls()
        {
            var r = layout.Controls;
            SteelPanel(r, BattleView.AiAssist ? BrightGold : BlueGlow);
            float x = r.x + 6;
            float y = r.y + 4;
            float h = r.height - 8;

            if (Pill(new Rect(x, y, 52, h), Loc.Get(BattleView.IsPaused ? "hud.ctrl.resume" : "hud.ctrl.pause"), BattleView.IsPaused, SovietRed))
                BattleView.TogglePause?.Invoke();
            x += 56;

            float[] speeds = { 1f, 2f, 4f };
            for (int i = 0; i < speeds.Length; i++)
            {
                float sp = speeds[i];
                bool active = Mathf.Abs(BattleView.SimSpeed - sp) < 0.25f;
                if (Pill(new Rect(x, y, 34, h), $"{sp:0}x", active, BrightGold))
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    BattleView.SetSpeed?.Invoke(sp);
                }
                x += 38;
            }

            if (Pill(new Rect(x, y, 74, h), Loc.Get(BattleView.AiAssist ? "hud.ctrl.ai_assist" : "hud.ctrl.manual"), !BattleView.AiAssist, BlueGlow))
                BattleView.ToggleAiAssist?.Invoke();
            x += 78;

            if (Pill(new Rect(x, y, 52, h), Loc.Get(BattleView.SoundEnabled ? "hud.ctrl.sound_on" : "hud.ctrl.muted"), BattleView.SoundEnabled, BrightGold))
                BattleView.ToggleSound?.Invoke();
            x += 56;

            var curWeather = MapWeatherCatalog.GetWeather(BattleView.ActiveWeatherId);
            string curWeatherShort = Loc.GetOr($"weather.{curWeather.Id}.short", curWeather.ShortLabel);
            if (x + 68 <= r.xMax - 56 && Pill(new Rect(x, y, 66, h), Loc.Get("hud.ctrl.weather", curWeatherShort), curWeather.RainIntensity > 0.05f, CyanGlow))
            {
                string nextW = MapWeatherCatalog.NextWeatherId(BattleView.ActiveWeatherId);
                BattleView.ActiveWeatherId = nextW;
                var nextWeather = MapWeatherCatalog.GetWeather(nextW);
                string nextWeatherName = Loc.GetOr($"weather.{nextWeather.Id}.name", nextWeather.DisplayName);
                BattleView.PushNotice(Loc.Get("notice.weather_switched", nextWeatherName));
            }
            x += 70;

            if (Pill(new Rect(Mathf.Min(x, r.xMax - 56), y, 52, h), Loc.Get("hud.ctrl.restart"), false, CrispWhite))
                BattleView.RestartMatch?.Invoke();
        }

        bool Pill(Rect b, string caption, bool active, Color accent)
        {
            bool hover = b.Contains(Event.current.mousePosition);
            Color bg = active ? BlueTab : (hover ? SteelHover : SteelPlate);
            BevelRect(b, bg, active ? accent : BevelHi, BevelLo, 1f);
            Box(new Rect(b.x + 1, b.yMax - 2, b.width - 2, 2), active ? accent : BevelLo);
            Text(b.x, b.y, b.width, caption, active ? CrispWhite : CrispWhite, 11, active, true);
            return GUI.Button(b, GUIContent.none, GUIStyle.none);
        }

        void DrawNotices()
        {
            int count = BattleView.Notices.Count;
            if (count == 0) return;
            float h = count * 19 + 10;
            var r = new Rect(12, layout.Top.yMax + 8, 256, h);
            SteelPanel(r, BlueGlow);
            for (int i = 0; i < count; i++)
            {
                Color c = i == count - 1 ? CrispWhite : DimSteel;
                Text(r.x + 8, r.y + 5 + i * 19, r.width - 16, BattleView.Notices[i], c, 11, i == count - 1);
            }
        }

        void DrawTargetingBanner(DataManager data)
        {
            if (!string.IsNullOrEmpty(BattleView.PendingBuildId) && data.Units.TryGetValue(BattleView.PendingBuildId, out var pendingBuild))
            {
                var banner = new Rect(layout.Info.x, layout.Info.y - 28, layout.Info.width, 24);
                SteelPanel(banner, CyanGlow);
                Text(banner.x + 10, banner.y + 2, banner.width - 20,
                    Loc.Get("banner.build_place", pendingBuild.DisplayName), CyanGlow, 11, true);
            }
            else if (!string.IsNullOrEmpty(BattleView.PendingCardId) && data.Cards.TryGetValue(BattleView.PendingCardId, out var pending))
            {
                var banner = new Rect(layout.Info.x, layout.Info.y - 28, layout.Info.width, 24);
                SteelPanel(banner, BrightGold);
                Text(banner.x + 10, banner.y + 2, banner.width - 20,
                    Loc.Get("banner.card_target", pending.DisplayName), BrightGold, 11, true);
            }
            else if (BattleView.PendingAttackMove)
            {
                // 攻击移动待命横幅：复用 DrawTargetingBanner 机制，红色警示色与攻击指令一致
                var banner = new Rect(layout.Info.x, layout.Info.y - 28, layout.Info.width, 24);
                SteelPanel(banner, new Color(1f, 0.36f, 0.28f, 0.9f));
                Text(banner.x + 10, banner.y + 2, banner.width - 20,
                    Loc.Get("banner.attack_move"),
                    new Color(1f, 0.55f, 0.45f), 11, true);
            }
        }

        static Vector2 Pixel(Rect r, Vector2 p) => new Vector2(r.center.x + p.x * r.width / (2 * MapBuilder.Half), r.center.y - p.y * r.height / (2 * MapBuilder.Half));
        public static Vector2 MapWorld(Rect r, Vector2 p) => new Vector2((p.x - r.center.x) * 2 * MapBuilder.Half / r.width, (r.center.y - p.y) * 2 * MapBuilder.Half / r.height);

        void DrawMap()
        {
            var r = MapRect;
            // 原版红警 2 经典双层银钢倒角 + 电光蓝内框雷达
            BevelRect(new Rect(r.x - 4, r.y - 4, r.width + 8, r.height + 8), SteelPlate, BevelLo, BevelHi, 1f);
            BevelRect(new Rect(r.x - 2, r.y - 2, r.width + 4, r.height + 4), NavyRecess, BlueRim, BlueRim, 2f);
            Box(r, new Color32(10, 26, 46, 255));

            // 地形山脉/废墟障碍等高轮廓
            var obsFill = new Color(0.15f, 0.34f, 0.46f, 0.58f);
            var obsRim = new Color(0.30f, 0.58f, 0.74f, 0.52f);
            for (int i = 0; i < MapBuilder.Obstacles.Length; i++)
            {
                var (cPos, sz) = MapBuilder.Obstacles[i];
                var tl = Pixel(r, new Vector2(cPos.x - sz.x * 0.5f, cPos.y + sz.y * 0.5f));
                var br = Pixel(r, new Vector2(cPos.x + sz.x * 0.5f, cPos.y - sz.y * 0.5f));
                float rx0 = Mathf.Clamp(tl.x, r.x, r.xMax);
                float ry0 = Mathf.Clamp(tl.y, r.y, r.yMax);
                float rx1 = Mathf.Clamp(br.x, r.x, r.xMax);
                float ry1 = Mathf.Clamp(br.y, r.y, r.yMax);
                var obsRect = new Rect(rx0, ry0, Mathf.Max(2f, rx1 - rx0), Mathf.Max(2f, ry1 - ry0));
                Box(obsRect, obsFill);
                Box(new Rect(obsRect.x, obsRect.y, obsRect.width, 1f), obsRim);
            }

            // 三路推进战术通道暗线（连接双方主基地与西/中/东信标路线）
            Color laneCol = new Color(0.22f, 0.58f, 0.80f, 0.28f);
            var hq0 = Pixel(r, MapBuilder.PlayerHq(0));
            var hq1 = Pixel(r, MapBuilder.PlayerHq(1));
            var midS = Pixel(r, new Vector2(0f, -340f));
            var midN = Pixel(r, new Vector2(0f, 340f));
            var westP = Pixel(r, new Vector2(-320f, -120f));
            var eastP = Pixel(r, new Vector2(320f, 120f));
            Line(hq0, midS, laneCol);
            Line(midS, midN, laneCol);
            Line(midN, hq1, laneCol);
            Line(hq0, westP, laneCol);
            Line(westP, midN, laneCol);
            Line(hq1, eastP, laneCol);
            Line(eastP, midS, laneCol);

            // 雷达 6×6 坐标网格与中心十字准标
            Color grid = new Color32(28, 62, 94, 210);
            for (int i = 1; i < 6; i++)
            {
                Box(new Rect(r.x + r.width * i / 6f, r.y, 1f, r.height), grid);
                Box(new Rect(r.x, r.y + r.height * i / 6f, r.width, 1f), grid);
            }
            var midC = Pixel(r, Vector2.zero);
            Box(new Rect(midC.x - 5f, midC.y, 10f, 1f), new Color(0.32f, 0.78f, 0.96f, 0.45f));
            Box(new Rect(midC.x, midC.y - 5f, 1f, 10f), new Color(0.32f, 0.78f, 0.96f, 0.45f));

            // 确定性动态雷达扫描光带（仅驱动视觉表现）
            float sweepPhase = Mathf.Repeat(Time.unscaledTime * 0.36f, 1f);
            float sweepY = r.y + sweepPhase * r.height;
            for (int s = 1; s <= 4; s++)
            {
                float bandH = 3.5f;
                float by = sweepY - s * bandH;
                if (by + bandH <= r.y) continue;
                float cy = Mathf.Max(r.y, by);
                float ch = Mathf.Min(sweepY, by + bandH) - cy;
                if (ch > 0.2f)
                    Box(new Rect(r.x, cy, r.width, ch), new Color(0.22f, 0.78f, 1f, 0.16f / s));
            }
            Box(new Rect(r.x, Mathf.Clamp(sweepY, r.y, r.yMax - 1.2f), r.width, 1.2f), new Color(0.45f, 0.94f, 1f, 0.62f));

            // 资源矿点 / 超级油井 / 信标
            for (int i = 0; i < f.Points.Count; i++)
            {
                var point = f.Points[i];
                var v = Pixel(r, point.Position);
                float size = point.Kind == StructureKind.Expansion ? 3.5f : 5.5f;
                Color c = point.ContestedBy >= 0 ? BrightGold : point.OwnerId == 0 ? AlliedBlue : point.OwnerId == 1 ? SovietRed : BrightGold;
                Box(new Rect(v.x - size * 0.5f - 1f, v.y - size * 0.5f - 1f, size + 2f, size + 2f), new Color(0f, 0f, 0f, 0.65f));
                Box(new Rect(v.x - size * 0.5f, v.y - size * 0.5f, size, size), c);
                if (point.Kind != StructureKind.Expansion)
                    Box(new Rect(v.x - 0.8f, v.y - 0.8f, 1.6f, 1.6f), CrispWhite);
            }

            // 单位与主基地/防御建筑图标
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                var v = Pixel(r, u.Position);
                Color teamCol = u.OwnerId == 0 ? AlliedBlue : SovietRed;
                if (u.DefId == "hq")
                {
                    Box(new Rect(v.x - 4.5f, v.y - 4.5f, 9f, 9f), new Color(0f, 0f, 0f, 0.80f));
                    BevelRect(new Rect(v.x - 3.5f, v.y - 3.5f, 7f, 7f), teamCol, CrispWhite, BevelLo, 1f);
                    Box(new Rect(v.x - 1f, v.y - 1f, 2f, 2f), BrightGold);
                }
                else if (u.IsBuilding)
                {
                    Box(new Rect(v.x - 3.5f, v.y - 3.5f, 7f, 7f), new Color(0f, 0f, 0f, 0.72f));
                    Box(new Rect(v.x - 2.5f, v.y - 2.5f, 5f, 5f), teamCol);
                    Box(new Rect(v.x - 1f, v.y - 1f, 2f, 2f), CrispWhite);
                }
                else
                {
                    bool selected = BattleView.SelectedIds.Contains(u.Id);
                    float s = selected ? 4.5f : 3.5f;
                    if (selected)
                        Box(new Rect(v.x - s * 0.5f - 1f, v.y - s * 0.5f - 1f, s + 2f, s + 2f), CrispWhite);
                    Box(new Rect(v.x - s * 0.5f, v.y - s * 0.5f, s, s), teamCol);
                }
            }
            if (f.IntelBlips != null && f.IntelBlips.Count > 0)
            {
                float rem = Mathf.Clamp01((f.ActiveIntelExpiresAt - f.Time) / 3f);
                Color blipColor = f.ActiveIntelIsFake
                    ? new Color(1f, 0.35f, 0.25f, 0.35f + 0.65f * rem)
                    : new Color(1f, 0.88f, 0.25f, 0.98f);
                for (int i = 0; i < f.IntelBlips.Count; i++)
                {
                    var bv = Pixel(r, f.IntelBlips[i].Position);
                    Box(new Rect(bv.x - 2.5f, bv.y - 2.5f, 5f, 5f), blipColor);
                }
            }
            if (cam)
            {
                for (int i = 0; i < 4; i++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3(i == 1 || i == 2 ? 1 : 0, i >= 2 ? 1 : 0));
                    if (new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float distance))
                    {
                        var hit = ray.GetPoint(distance);
                        var v = Pixel(r, new Vector2(hit.x, hit.z));
                        corners[i] = new Vector2(Mathf.Clamp(v.x, r.x, r.xMax), Mathf.Clamp(v.y, r.y, r.yMax));
                    }
                }
                for (int i = 0; i < 4; i++) Line(corners[i], corners[(i + 1) % 4], CrispWhite);
            }
            if (!f.IsOver && rig && Event.current.type == EventType.MouseDown && Event.current.button == 0 && r.Contains(Event.current.mousePosition))
            {
                rig.Focus(MapWorld(r, Event.current.mousePosition));
                Event.current.Use();
                Debug.Log("VISUAL_ACTION kind=map");
            }
        }

        void DrawInfo(DataManager data)
        {
            var r = layout.Info;
            float x = r.x + 12, y = r.y;
            Color team = f.PlayerId == 0 ? AlliedBlue : SovietRed;
            SteelPanel(r, team);

            int selCount = BattleView.SelectedIds.Count;
            if (selCount > 1)
            {
                _squadCounts.Clear();
                float totalHp = 0f, totalMax = 0f;
                for (int i = 0; i < f.Units.Count; i++)
                {
                    var u = f.Units[i];
                    if (!BattleView.SelectedIds.Contains(u.Id)) continue;
                    totalHp += u.Hp;
                    totalMax += u.MaxHp;
                    var uName = data.Unit(u.DefId).DisplayName;
                    _squadCounts[uName] = _squadCounts.TryGetValue(uName, out var c) ? c + 1 : 1;
                }
                var mix = new System.Text.StringBuilder();
                foreach (var kv in _squadCounts)
                {
                    if (mix.Length > 0) mix.Append("  ");
                    mix.Append(kv.Key).Append("×").Append(kv.Value);
                }
                Text(x, y + 6, r.width - 24, Loc.Get("info.squad_title", selCount), CrispWhite, 14, true);
                Text(x, y + 28, r.width - 24, mix.ToString(), BrightGold, 12, true);
                Text(x, y + 48, r.width - 24, Loc.Get("info.squad_hint", $"{totalHp:0}", $"{totalMax:0}"), CyanGlow, 11, true);
                return;
            }

            string modeTag = Loc.Get(BattleView.IsPaused ? "info.mode.paused" : BattleView.AiAssist ? "info.mode.ai" : "info.mode.manual");
            string title = Loc.Get(f.PlayerId == 0 ? "info.hq_blue" : "info.hq_red", modeTag);
            string hint = Loc.Get("info.default_hint");
            for (int i = 0; i < f.Units.Count; i++)
            {
                var u = f.Units[i];
                if (u.Id != BattleView.SelectedId) continue;
                var def = data.Unit(u.DefId);
                string stateText = u.DefId == "miner"
                    ? Loc.Get(u.State == UnitState.Mining ? "info.unit_state.mining" : u.State == UnitState.ReturnToRefinery ? "info.unit_state.returning" : "info.unit_state.to_ore")
                    : Loc.Get(u.TargetUnitId >= 0 ? "info.unit_state.engaging" : u.Velocity.sqrMagnitude > 0.1f ? "info.unit_state.moving" : "info.unit_state.idle");
                title = $"{def.DisplayName} #{u.Id} [{stateText}]";
                hint = Loc.Get("info.unit_stats", $"{u.Hp:0}", $"{u.MaxHp:0}", $"{def.damage:0}", $"{def.range:0}");
                break;
            }
            Text(x, y + 6, r.width - 24, title, CrispWhite, 14, true);
            Text(x, y + 29, r.width - 24, hint, DimSteel, 11, true);
            Text(x, y + 49, r.width - 24, Loc.Get("info.hotkey_bar"), team, 10, true);
        }

        void DrawOrders(DataManager data)
        {
            var r = layout.Orders;
            BevelRect(r, DarkWell, BevelLo, BevelHi, 1f);

            // 经典红警 2 顶部 4 蓝光分类页签条（清晰标识：生产 / 防御 / 战术 / 情报）
            float tabW = (r.width - 6f) / 4f;
            for (int i = 0; i < ra2TabKeys.Length; i++)
            {
                bool activeTab = (i == 0 && string.IsNullOrEmpty(BattleView.PendingBuildId))
                              || (i == 1 && BattleView.PendingBuildId == "bunker");
                var tb = new Rect(r.x + 2f + i * (tabW + 0.6f), r.y + 2f, tabW - 1f, 17f);
                BevelRect(tb, activeTab ? BlueTabActive : BlueTab, BlueGlow, NavyRecess, 1f);
                Text(tb.x, tb.y - 1f, tb.width, Loc.Get(ra2TabKeys[i]), CrispWhite, 9, true, true);
            }

            bool hasCap = f.UnitCap <= 0 || Model.AliveUnits < f.UnitCap;
            float gap = 4f;
            float cw = TrainRect.width;
            float ch = TrainRect.height;

            // 前 3 格：步枪兵、主战坦克、狙击手（第 0 格严格对齐 TrainRect）
            for (int i = 0; i < 3; i++)
            {
                int col = i % 2;
                int row = i / 2;
                var b = new Rect(TrainRect.x + col * (cw + gap), TrainRect.y + row * (ch + gap), cw, ch);
                var d = data.Unit(types[i]);
                int unitPrice = GameWorld.GetFactionUnitCost(f.LocalFactionId, d);
                bool enabled = !f.IsOver && hasCap && f.Resources >= unitPrice;
                if (DrawBuildCard(b, types[i], trainHotkeys[i], d.DisplayName, $"${unitPrice}", enabled, false, BrightGold))
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    var p = MapBuilder.PlayerSpawn(f.PlayerId);
                    BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Train, PlayerId = f.PlayerId, StrA = types[i], X = p.x, Y = p.y });
                }
            }

            // 第 4 格：武装矿车
            var minerDef = data.Unit("miner");
            bool canMiner = !f.IsOver && hasCap && f.Resources >= minerDef.cost;
            var bMiner = new Rect(TrainRect.x + (cw + gap), TrainRect.y + (ch + gap), cw, ch);
            if (DrawBuildCard(bMiner, "miner", "R", minerDef.DisplayName, $"${minerDef.cost}", canMiner, false, AlliedBlue))
            {
                BattleView.NotifyHumanInput?.Invoke();
                var p = MapBuilder.PlayerSpawn(f.PlayerId);
                BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Train, PlayerId = f.PlayerId, StrA = "miner", X = p.x, Y = p.y });
            }

            // 第 5 格：防御地堡建造
            var bunkerDef = data.Unit("bunker");
            bool canBunker = !f.IsOver && f.Resources >= bunkerDef.cost;
            bool buildArmed = BattleView.PendingBuildId == "bunker";
            var bBunker = new Rect(TrainRect.x, TrainRect.y + 2 * (ch + gap), cw, ch);
            if (DrawBuildCard(bBunker, "bunker", "B", bunkerDef.DisplayName, $"${bunkerDef.cost}", canBunker || buildArmed, buildArmed, CyanGlow) && canBunker)
            {
                BattleView.NotifyHumanInput?.Invoke();
                BattleView.PendingCardId = null;
                BattleView.PendingBuildId = buildArmed ? null : "bunker";
            }

            // 第 6 格：定位主基地
            var bView = new Rect(TrainRect.x + (cw + gap), TrainRect.y + 2 * (ch + gap), cw, ch);
            if (DrawBuildCard(bView, "hq", "H", Loc.Get("hud.card.locate_hq"), "HOME", true, false, BlueGlow) && rig)
                rig.Home();
        }

        bool DrawBuildCard(Rect b, string iconKey, string hotkey, string title, string price, bool enabled, bool armed, Color accent)
        {
            bool hover = enabled && b.Contains(Event.current.mousePosition);
            BevelRect(b, NavyRecess, armed ? CyanGlow : (hover ? BlueGlow : BevelHi), BevelLo, 1f);

            var inner = new Rect(b.x + 1f, b.y + 1f, b.width - 2f, b.height - 2f);
            var cameo = _icons?.GetCameo(f.PlayerId, iconKey);
            if (cameo != null)
            {
                GUI.color = !enabled
                    ? new Color(0.42f, 0.46f, 0.52f, 1f)
                    : (armed || hover ? new Color(1.06f, 1.08f, 1.12f, 1f) : Color.white);
                GUI.DrawTexture(inner, cameo, ScaleMode.StretchToFill);
                GUI.color = Color.white;
            }

            // 悬停/武装时点亮电光蓝内框与微光高亮
            if (armed || hover)
            {
                Color glow = armed ? CyanGlow : BlueGlow;
                Box(inner, new Color(glow.r, glow.g, glow.b, armed ? 0.16f : 0.10f));
                Box(new Rect(inner.x, inner.y, inner.width, 1.5f), glow);
                Box(new Rect(inner.x, inner.yMax - 1.5f, inner.width, 1.5f), glow);
                Box(new Rect(inner.x, inner.y, 1.5f, inner.height), glow);
                Box(new Rect(inner.xMax - 1.5f, inner.y, 1.5f, inner.height), glow);
            }

            // 左上角紧凑快捷键徽标 (1-6)
            bool fullCard = b.height >= 40f && b.width >= 72f;
            float badgeW = fullCard ? 14f : 12f;
            float badgeH = fullCard ? 13f : 11f;
            var hkRect = new Rect(inner.x + 1f, inner.y + 1f, badgeW, badgeH);
            Box(hkRect, new Color(0.03f, 0.09f, 0.20f, 0.84f));
            Box(new Rect(hkRect.x, hkRect.yMax - 1f, hkRect.width, 1f), armed ? CyanGlow : BlueRim);
            TextAlign(hkRect, hotkey, armed ? BrightGold : (enabled ? CrispWhite : DimSteel), fullCard ? 9 : 8, true, TextAnchor.MiddleCenter);

            // 经典红警 2 半透明深海蓝底部铭牌带：高对比中文名 + 造价
            if (fullCard)
            {
                float ribH = 17f;
                var rib = new Rect(inner.x, inner.yMax - ribH, inner.width, ribH);
                Box(rib, new Color(0.03f, 0.08f, 0.18f, 0.86f));
                Box(new Rect(rib.x, rib.y, rib.width, 1f), armed ? CyanGlow : (hover ? BlueGlow : new Color(0.24f, 0.60f, 0.98f, 0.82f)));
                Box(new Rect(rib.x, rib.yMax - 1.5f, rib.width, 1.5f), armed ? CyanGlow : (enabled ? accent : BevelLo));

                float split = rib.width * 0.58f;
                var nameRect = new Rect(rib.x + 2f, rib.y + 1f, split - 2f, ribH - 2f);
                var priceRect = new Rect(rib.x + split, rib.y + 1f, rib.width - split - 2f, ribH - 2f);
                TextAlign(nameRect, title, enabled ? CrispWhite : DimSteel, 10, true, TextAnchor.MiddleLeft);
                TextAlign(priceRect, price, enabled ? accent : DimSteel, 9, true, TextAnchor.MiddleRight);
            }
            else
            {
                var prRect = new Rect(inner.xMax - 30f, inner.y + 1f, 29f, badgeH);
                Box(prRect, new Color(0.03f, 0.09f, 0.20f, 0.84f));
                TextAlign(prRect, price, enabled ? accent : DimSteel, 8, true, TextAnchor.MiddleCenter);

                float ribH = 13f;
                var rib = new Rect(inner.x, inner.yMax - ribH, inner.width, ribH);
                Box(rib, new Color(0.03f, 0.08f, 0.18f, 0.86f));
                Box(new Rect(rib.x, rib.y, rib.width, 1f), armed ? CyanGlow : (enabled ? BlueRim : BevelLo));
                TextAlign(rib, title, enabled ? CrispWhite : DimSteel, 9, true, TextAnchor.MiddleCenter);
            }

            return enabled && GUI.Button(b, GUIContent.none, GUIStyle.none);
        }

        void DrawTacticalStrip(DataManager data)
        {
            var r = layout.Tactical;
            BevelRect(r, DarkWell, BevelLo, BevelHi, 1f);
            BevelRect(new Rect(r.x + 1, r.y + 1, r.width - 2, 16), BlueTab, BlueGlow, NavyRecess, 1f);
            Text(r.x + 6, r.y, r.width - 12, Loc.Get("hud.panel.tactical"), CrispWhite, 10, true);

            float pad = 3f;
            float cw = (r.width - pad * 3f) * 0.5f;
            float ch = Mathf.Max(14f, (r.height - 19f - pad * 2f) * 0.5f);
            for (int i = 0; i < cardIds.Length; i++)
            {
                string cid = cardIds[i];
                if (!data.Cards.TryGetValue(cid, out var card)) continue;
                bool canCast = !f.IsOver && f.TacticalPoints >= card.cost;
                bool armed = BattleView.PendingCardId == cid;
                int col = i % 2, row = i / 2;
                var bx = new Rect(r.x + pad + col * (cw + pad), r.y + 18f + row * (ch + pad), cw, ch);
                if (Pill(bx, $"{Loc.Get(cardLabelKeys[i])} {card.cost}", armed || canCast, armed ? SovietRed : BrightGold) && canCast)
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    BattleView.PendingBuildId = null;
                    if (cid == "tea_time")
                    {
                        var anchor = FindFriendlyCenter(f);
                        BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Card, PlayerId = f.PlayerId, StrA = cid, X = anchor.x, Y = anchor.y });
                        BattleView.PushNotice(Loc.Get("notice.card_cast", card.DisplayName));
                        BattleView.PendingCardId = null;
                    }
                    else
                    {
                        BattleView.PendingCardId = armed ? null : cid;
                    }
                }
            }
        }

        void DrawBlackMarketBar(DataManager data)
        {
            var r = layout.BlackMarket;
            BevelRect(r, DarkWell, BevelLo, BevelHi, 1f);
            BevelRect(new Rect(r.x + 1, r.y + 1, r.width - 2, 16), BlueTab, BlueGlow, NavyRecess, 1f);
            Text(r.x + 6, r.y, r.width - 12, Loc.Get("hud.panel.intel"), CyanGlow, 10, true);

            float pad = 3f;
            float cw = (r.width - pad * 3f) * 0.5f;
            float ch = Mathf.Max(14f, (r.height - 19f - pad * 2f) * 0.5f);
            for (int i = 0; i < intelIds.Length; i++)
            {
                string cid = intelIds[i];
                if (!data.Cards.TryGetValue(cid, out var card)) continue;
                bool canAfford = !f.IsOver && f.TacticalPoints >= card.cost;
                bool armed = BattleView.PendingCardId == cid;
                bool activeIntel = f.ActiveIntelCardId == cid && f.ActiveIntelExpiresAt > f.Time;
                int col = i % 2, row = i / 2;
                var bx = new Rect(r.x + pad + col * (cw + pad), r.y + 18f + row * (ch + pad), cw, ch);
                if (Pill(bx, $"{Loc.Get(intelLabelKeys[i])} {card.cost}", armed || activeIntel || canAfford, activeIntel ? CyanGlow : BrightGold) && canAfford)
                {
                    BattleView.NotifyHumanInput?.Invoke();
                    BattleView.PendingBuildId = null;
                    if (cid == "emergency_repair")
                    {
                        BattleView.PendingCardId = armed ? null : cid;
                    }
                    else
                    {
                        BattleView.PendingCardId = null;
                        BattleView.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Card, PlayerId = f.PlayerId, StrA = cid, X = 0f, Y = 0f });
                    }
                }
            }
        }

        static Vector2 FindFriendlyCenter(PresentationFrame frame)
        {
            Vector2 sum = Vector2.zero;
            int count = 0;
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                if (u.OwnerId != frame.PlayerId || u.IsBuilding) continue;
                sum += u.Position;
                count++;
            }
            return count > 0 ? sum / count : MapBuilder.PlayerSpawn(frame.PlayerId);
        }

        public static string Result(int winner, int local) => winner < 0 ? Loc.Get("result.draw") : winner == local ? Loc.Get("result.victory") : Loc.Get("result.defeat");

        void DrawResult()
        {
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, 0.42f));
            bool canAct = BattleView.CanControlMatch;
            float h = canAct ? 268f : 222f;
            var r = new Rect(Screen.width / 2 - 220, Screen.height / 2 - h / 2, 440, h);
            SteelPanel(r, BlueRim, true);
            Text(r.x, r.y + 17, r.width, Loc.Get("result.header"), BrightGold, 14, true, true);
            Text(r.x, r.y + 49, r.width, Result(f.WinnerId, f.PlayerId), CrispWhite, 40, true, true);
            string reason = f.EndReason switch
            {
                "beacon_score" => Loc.Get("result.reason.beacon_score"),
                "beacon_draw" => Loc.Get("result.reason.beacon_draw"),
                "time_limit" => Loc.Get(f.WinnerId < 0 ? "result.reason.time_limit_draw" : "result.reason.time_limit"),
                "hq_destroyed" => Loc.Get("result.reason.hq_destroyed"),
                "hq_draw" => Loc.Get("result.reason.hq_draw"),
                _ => Loc.Get("result.reason.default")
            };
            Text(r.x, r.y + 111, r.width, reason + "   ·   " + Model.TimeText, DimSteel, 15, true, true);
            Box(new Rect(r.x + 44, r.y + 151, r.width - 88, 1), BevelHi);
            Text(r.x, r.y + 166, r.width, Loc.Get("result.score_line", $"{f.Score:0}", $"{f.EnemyScore:0}"), CrispWhite, 20, true, true);

            if (canAct)
            {
                var restartRect = new Rect(r.x + 28, r.y + 210, 124, 38);
                var lobbyRect = new Rect(r.x + 160, r.y + 210, 120, 38);
                var inspectRect = new Rect(r.xMax - 152, r.y + 210, 124, 38);
                if (Pill(restartRect, Loc.Get("result.btn.play_again"), true, BrightGold))
                    BattleView.RestartMatch?.Invoke();
                if (Pill(lobbyRect, Loc.Get("result.btn.lobby"), false, CrispWhite))
                    BattleView.ShowLobby = true;
                if (Pill(inspectRect, Loc.Get("result.btn.inspect"), false, CyanGlow))
                    _inspectField = true;
            }
        }

        void DrawLobbyModal(DataManager data)
        {
            Box(new Rect(0, 0, Screen.width, Screen.height), new Color(0, 0, 0, 0.52f));
            var r = new Rect(Screen.width / 2 - 260, Screen.height / 2 - 216, 520, 432);
            SteelPanel(r, BlueRim, true);
            Text(r.x + 20, r.y + 16, r.width - 40, Loc.Get("lobby.header"), BrightGold, 16, true);
            Text(r.x + 20, r.y + 44, r.width - 40,
                string.IsNullOrEmpty(BattleView.LobbyStatusText) ? Loc.Get("lobby.subtitle") : BattleView.LobbyStatusText,
                DimSteel, 12, true);

            float y = r.y + 76;
            Text(r.x + 20, y, 100, Loc.Get("lobby.mode"), CrispWhite, 13, true);
            string[] modes = { Loc.Get("lobby.mode.solo"), Loc.Get("lobby.mode.host"), Loc.Get("lobby.mode.client") };
            for (int i = 0; i < 3; i++)
            {
                if (Pill(new Rect(r.x + 120 + i * 124, y - 2, 118, 26), modes[i], _lobbyModeChoice == i, BrightGold))
                    _lobbyModeChoice = i;
            }

            y += 40;
            Text(r.x + 20, y, 100, Loc.Get("lobby.room"), CrispWhite, 13, true);
            _lobbyRoomDraft = GUI.TextField(new Rect(r.x + 120, y - 2, 220, 24), _lobbyRoomDraft ?? "GlobalFireMatch", 32);

            y += 40;
            Text(r.x + 20, y, 100, Loc.Get("lobby.map"), CrispWhite, 13, true);
            var maps = MapWeatherCatalog.Maps;
            for (int i = 0; i < maps.Length; i++)
            {
                var mp = maps[i];
                bool selected = BattleView.ActiveMapId == mp.MapId;
                var dw = MapWeatherCatalog.GetWeather(mp.DefaultWeatherId);
                var wShort = Loc.GetOr($"weather.{dw.Id}.short", dw.ShortLabel);
                var mapShort = Loc.GetOr($"map.{mp.MapId}.short", mp.ShortLabel);
                if (Pill(new Rect(r.x + 120 + i * 94, y - 2, 90, 26), $"{mapShort}·{wShort}", selected, CyanGlow))
                {
                    BattleView.ActiveMapId = mp.MapId;
                    BattleView.ActiveWeatherId = mp.DefaultWeatherId;
                }
            }
            var curMap = MapWeatherCatalog.GetMap(BattleView.ActiveMapId);
            string curMapName = Loc.GetOr($"map.{curMap.MapId}.name", curMap.DisplayName);
            Text(r.x + 120, y + 27, 370, Loc.Get("lobby.current_scene", curMapName), DimSteel, 11, true);

            y += 52;
            Text(r.x + 20, y, 100, Loc.Get("lobby.faction"), CrispWhite, 13, true);
            string[] fIds = { "china", "italy" };
            for (int i = 0; i < fIds.Length; i++)
            {
                var fd = data.Faction(fIds[i]);
                if (Pill(new Rect(r.x + 120 + i * 184, y - 2, 176, 26), $"{fd.DisplayName} ({fd.archetype})", _lobbyFactionDraft == fIds[i], CyanGlow))
                    _lobbyFactionDraft = fIds[i];
            }
            var chosen = data.Faction(_lobbyFactionDraft);
            Text(r.x + 120, y + 28, 370, Loc.Get("lobby.passive", chosen.DisplayPassive), DimSteel, 11, true);

            y += 56;
            Text(r.x + 20, y, 100, Loc.Get("lobby.control_cadence"), CrispWhite, 13, true);
            if (Pill(new Rect(r.x + 120, y - 2, 240, 26),
                Loc.Get(_lobbyHuman10HzDraft ? "lobby.cadence.human10hz" : "lobby.cadence.ai_assist"),
                _lobbyHuman10HzDraft, CyanGlow))
                _lobbyHuman10HzDraft = !_lobbyHuman10HzDraft;

            y += 50;
            if (Pill(new Rect(r.x + 70, y, 180, 38), Loc.Get(_lobbyModeChoice == 0 ? "lobby.btn.start_solo" : "lobby.btn.connect_ready"), true, BrightGold))
            {
                BattleView.ShowLobby = false;
                BattleView.ApplyLobbyConfig?.Invoke(_lobbyModeChoice, _lobbyRoomDraft, _lobbyFactionDraft, _lobbyHuman10HzDraft);
            }
            if (Pill(new Rect(r.x + 270, y, 180, 38), Loc.Get("lobby.btn.back_battle"), false, CrispWhite))
                BattleView.ShowLobby = false;
        }

        void DrawInspectReturnBar()
        {
            var r = new Rect(Screen.width / 2 - 140, layout.Top.yMax + 8, 280, 32);
            SteelPanel(r, BlueRim);
            if (Pill(new Rect(r.x + 6, r.y + 4, 130, 24), Loc.Get("inspect.btn.back_report"), true, BrightGold))
                _inspectField = false;
            if (Pill(new Rect(r.x + 144, r.y + 4, 130, 24), Loc.Get("result.btn.play_again"), false, CyanGlow))
                BattleView.RestartMatch?.Invoke();
        }
    }
}
