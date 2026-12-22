using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using GlobalFire.Core;
using GlobalFire.Economy;
using GlobalFire.Net;
using GlobalFire.Presentation;
using GlobalFire.Presentation.Audio;
using GlobalFire.Units;

namespace GlobalFire.UI
{
    public enum HudTab
    {
        Production = 0,
        Defense = 1,
        Tactical = 2,
        Intel = 3
    }

    public enum AiDifficulty
    {
        Easy = 0,
        Normal = 1,
        Hard = 2
    }

    /// <summary>
    /// 5 层动静分区 UGUI 指挥界面的视图装配与脏驱动更新器：
    /// 1) StaticFrameCanvas    — 拉丝银灰钢甲外框、倒角与深海蓝底（零 Raycast）
    /// 2) SemiStaticTabsCanvas — 4 蓝光分类页签、经典快捷按钮、顶栏控制与中英/色盲切换
    /// 3) DynamicReadoutCanvas — 资金/电力20段/兵力/倒计时/雷达小地图/色盲形状标记（先比后写脏驱动）
    /// 4) BuildGridCanvas      — 2 列建造格、buildTime 队列进度与点击取消退款
    /// 5) OverlayModalCanvas   — 8 阵营动态大厅、难度/地图/音频/键位配置、结算浮层、框选框与手柄轮盘
    /// </summary>
    public sealed class UguiHudView : MonoBehaviour
    {
        public const float RefWidth = 1920f;
        public const float RefHeight = 1080f;
        public const float SidebarWidthRef = 324f; // 324 / 1920 = 0.16875 in [0.15, 0.18]
        const int RadarRes = 128;

        // 经典红警 2 高清保形配色
        static readonly Color SteelOuter = new Color32(126, 138, 152, 255);
        static readonly Color SteelBody = new Color32(62, 72, 84, 250);
        static readonly Color SteelPlate = new Color32(84, 96, 112, 255);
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
        static readonly Color OutlineNavy = new Color32(6, 14, 28, 225);
        static readonly Color TextShadowCol = new Color(0f, 0f, 0f, 0.72f);

        static readonly string[] ProductionSlotKeys = { "rifle", "tank", "sniper", "miner", "bunker", "hq" };
        static readonly string[] DefenseSlotKeys = { "bunker", "hq", "emergency_repair", "rifle", "tank", "miner" };
        static readonly string[] TacticalCardIds = { "french_salute", "pasta_slip", "tea_time", "mis_fire" };
        static readonly string[] IntelCardIds = { "heat_scan", "spy_satellite", "god_view", "emergency_repair" };
        static readonly string[] TabLocKeys = { "hud.tab.production", "hud.tab.defense", "hud.tab.tactical", "hud.tab.intel" };

        sealed class BuildSlotUi
        {
            public RectTransform Root;
            public Button MainBtn;
            public RawImage Cameo;
            public Image Border;
            public Image GlowOverlay;
            public Image ProgressFill;
            public Text Hotkey;
            public Text Title;
            public Text Price;
            public Text BuildTime;
            public Text QueueBadge;
            public Button CancelBtn;
            public string LastItemKey = "";
            public string LastTitle = "";
            public string LastPrice = "";
            public string LastTime = "";
            public string LastHotkey = "";
            public string LastQueue = "";
            public float LastProgress = -1f;
            public bool LastEnabled = true;
            public bool LastArmed;
            public bool LastCancelVisible;
            public int LastOwner = -1;
        }

        sealed class MiniStripBtn
        {
            public Button Btn;
            public Image Bg;
            public Text Label;
            public string LastText = "";
            public Color LastColor;
        }

        sealed class FactionBtnUi
        {
            public string FactionId;
            public Button Btn;
            public Image Bg;
            public Text Label;
        }

        readonly List<Canvas> _canvases = new(5);
        readonly BuildSlotUi[] _buildSlots = new BuildSlotUi[6];
        readonly MiniStripBtn[] _tacStrip = new MiniStripBtn[4];
        readonly MiniStripBtn[] _intelStrip = new MiniStripBtn[4];
        readonly Button[] _tabBtns = new Button[4];
        readonly Image[] _tabBgs = new Image[4];
        readonly Text[] _tabTexts = new Text[4];
        readonly Image[] _powerSegs = new Image[20];
        readonly List<FactionBtnUi> _factionBtns = new(8);
        readonly Button[] _modeBtns = new Button[3];
        readonly Image[] _modeBgs = new Image[3];
        readonly Button[] _mapBtns = new Button[4];
        readonly Image[] _mapBgs = new Image[4];
        readonly Button[] _diffBtns = new Button[3];
        readonly Image[] _diffBgs = new Image[3];
        readonly Text[] _noticeLines = new Text[HudUiState.MaxNotices];
        readonly Text[] _radialLabels = new Text[8];
        readonly Image[] _radialBgs = new Image[8];

        // 5 层 Canvas
        public Canvas StaticFrameCanvas { get; private set; }
        public Canvas SemiStaticTabsCanvas { get; private set; }
        public Canvas DynamicReadoutCanvas { get; private set; }
        public Canvas BuildGridCanvas { get; private set; }
        public Canvas OverlayModalCanvas { get; private set; }

        public int CanvasCount => _canvases.Count;
        public float SidebarWidthRatio => SidebarWidthRef / RefWidth;
        public bool HasBuilt { get; private set; }
        public HudTab ActiveTab { get; private set; } = HudTab.Production;
        public AiDifficulty SelectedDifficulty { get; private set; } = AiDifficulty.Normal;
        public int DirtyWriteCount { get; private set; }
        public int FactionButtonCount => _factionBtns.Count;
        public bool HasFactionButton(string factionId)
        {
            for (int i = 0; i < _factionBtns.Count; i++)
                if (string.Equals(_factionBtns[i].FactionId, factionId, StringComparison.Ordinal)) return true;
            return false;
        }
        public string DisplayedCreditText => _creditText != null ? _creditText.text : string.Empty;
        public string DisplayedTitleText => _topTitle != null ? _topTitle.text : string.Empty;
        public bool ColorblindMode
        {
            get => InputBindingConfig.Active.ColorblindMode;
            set
            {
                if (InputBindingConfig.Active.ColorblindMode == value) return;
                InputBindingConfig.Active.ColorblindMode = value;
                _model?.TouchRevision();
            }
        }

        // 暴露 RectTransform 供 HudRenderer 做 ScreenSpace 映射
        public RectTransform SidebarRectTransform { get; private set; }
        public RectTransform TrainSlot0RectTransform { get; private set; }
        public RectTransform RadarRectTransform { get; private set; }
        public RectTransform TopBarRectTransform { get; private set; }
        public RectTransform InfoRectTransform { get; private set; }
        public RectTransform ControlsRectTransform { get; private set; }

        // 依赖引用
        HudModel _model;
        HudUiState _uiState;
        HudIconAtlas _atlas;
        Font _font;
        Func<RtsCamera> _cameraProvider;
        Action _onInspectToggle;
        bool _inspectField;

        // 雷达像素缓存（零每帧 GC）
        Texture2D _radarTex;
        Color32[] _radarPixels;
        int _lastRadarTick = -1;
        int _lastRadarSelectedCount = -1;
        float _lastRadarCamX = float.NaN;
        float _lastRadarCamZ = float.NaN;
        bool _lastRadarColorblind;

        // 动态文本 & 控件引用
        Text _topTitle, _topForces, _topBeacons, _topScore, _topTime, _topShapeLegend;
        Image _topScoreFill, _topAccentBar;
        Text _creditText, _tpText;
        Text _infoTitle, _infoBody, _infoHotkeys;
        Image _infoAccent;
        RectTransform _noticeRoot;
        RectTransform _bannerRoot;
        Image _bannerBg;
        Text _bannerText;
        RectTransform _radarSweepLine;

        // 半静态控制条按钮
        Button _btnBunker, _btnLobby;
        Text _btnHomeTxt, _btnBunkerTxt, _btnLobbyTxt;
        GameObject _controlsRootGo;
        Button _ctrlPauseBtn, _ctrlAiBtn, _ctrlSoundBtn, _ctrlWeatherBtn, _ctrlLangBtn, _ctrlCbBtn, _ctrlRestartBtn;
        Text _ctrlPauseTxt, _ctrlAiTxt, _ctrlSoundTxt, _ctrlWeatherTxt, _ctrlLangTxt, _ctrlCbTxt, _ctrlRestartTxt;
        readonly Image[] _ctrlSpeedBgs = new Image[3];

        // 弹窗层引用
        GameObject _lobbyModalGo, _resultModalGo, _inspectBarGo, _marqueeGo, _radialGo, _keybindModalGo;
        RectTransform _marqueeRect, _lobbyPanelRt;
        float _lobbyFactionsY;
        InputField _roomInput;
        Text _lobbyHeaderTxt, _lobbySubtitleTxt, _lobbyMapNameTxt, _lobbyPassiveTxt, _lobbyCadenceTxt, _lobbyStartTxt;
        Text _lobbyEdgeTxt, _lobbySfxVolTxt, _lobbyLangTxt, _lobbyCbTxt, _lobbyPresetTxt, _lobbyKeybindBtnTxt;
        Text _keybindHeaderTxt, _keybindHintTxt, _keybindPresetTxt, _keybindResetTxt, _keybindCloseTxt;
        InputActionId? _rebindingAction;
        static readonly InputActionId[] CustomizableActions =
        {
            InputActionId.TabProduction, InputActionId.TabDefense, InputActionId.TabTactical, InputActionId.TabIntel,
            InputActionId.TrainRifle, InputActionId.TrainTank, InputActionId.TrainSniper, InputActionId.TrainMiner,
            InputActionId.BuildBunker, InputActionId.AttackMove, InputActionId.CameraHome, InputActionId.SelectSameType,
            InputActionId.Pause, InputActionId.CameraOverview
        };
        readonly Text[] _keybindLabels = new Text[14];
        readonly Text[] _keybindKeyTexts = new Text[14];
        readonly Image[] _keybindBtnBgs = new Image[14];
        Text _resultHeaderTxt, _resultOutcomeTxt, _resultReasonTxt, _resultScoreTxt;
        GameObject _resultBtnsGo;

        bool _audioEventsBound;
        Action<UnitDied> _onUnitDiedSfx;
        Action<StructureCaptured> _onCapturedSfx;
        Action<CardActivated> _onCardSfx;

        // 脏驱动缓存（先比后写）
        int _lastAppliedRevision = -1;
        int _lastControlHash = int.MinValue;
        int _lastPowerLit = -1;
        string _lastLang = "";
        HudTab _lastSyncedTab = (HudTab)(-1);
        string _cTopTitle, _cTopForces, _cTopBeacons, _cTopScore, _cTopTime, _cTopLegend;
        string _cCredit, _cTp, _cInfoTitle, _cInfoBody, _cInfoHotkeys, _cBanner;
        float _cScoreRatio = -1f;
        readonly string[] _cNotices = new string[HudUiState.MaxNotices];
        readonly StringBuilder _sb = new(64);

        public void Initialize(HudModel model, HudUiState uiState, Func<RtsCamera> cameraProvider, Action onInspectToggle = null)
        {
            _model = model;
            _uiState = uiState;
            _cameraProvider = cameraProvider;
            _onInspectToggle = onInspectToggle;
            if (_uiState != null)
                _uiState.SelectTab = idx => SelectTab((HudTab)Mathf.Clamp(idx, 0, 3));
            EnsureBuilt();
        }

        public void EnsureBuilt()
        {
            if (HasBuilt) return;
            HasBuilt = true;

            _atlas ??= new HudIconAtlas();
            _font = LoadUiFont();
            EnsureEventSystem();
            EnsureRadarTexture();

            StaticFrameCanvas = CreateLayerCanvas("StaticFrameCanvas", 10, withRaycaster: false);
            SemiStaticTabsCanvas = CreateLayerCanvas("SemiStaticTabsCanvas", 11, withRaycaster: true);
            DynamicReadoutCanvas = CreateLayerCanvas("DynamicReadoutCanvas", 12, withRaycaster: true);
            BuildGridCanvas = CreateLayerCanvas("BuildGridCanvas", 13, withRaycaster: true);
            OverlayModalCanvas = CreateLayerCanvas("OverlayModalCanvas", 20, withRaycaster: true);

            BuildStaticLayer();
            BuildSemiStaticLayer();
            BuildDynamicLayer();
            BuildGridLayer();
            BuildOverlayLayer();

            RefreshTabButtonVisuals();
            BindAudioEvents();
        }

        void BindAudioEvents()
        {
            if (_audioEventsBound || !Application.isPlaying) return;
            _audioEventsBound = true;
            if (AudioService.Instance == null)
                AudioService.GetOrCreate(loadPrefs: true);

            _onUnitDiedSfx ??= e => EventBus.EnqueueMainThread(() =>
            {
                if (this == null) return;
                AudioService.Instance?.PlaySfx("sfx_explosion", FindUnitWorldPos(e.UnitId), 0.75f);
            });
            _onCapturedSfx ??= e => EventBus.EnqueueMainThread(() =>
            {
                if (this == null) return;
                AudioService.Instance?.PlaySfx("sfx_alert", Vector2.zero, 0.7f);
            });
            _onCardSfx ??= e => EventBus.EnqueueMainThread(() =>
            {
                if (this == null) return;
                AudioService.Instance?.PlayUi("sfx_build_complete", 0.6f);
            });

            EventBus.Subscribe(_onUnitDiedSfx);
            EventBus.Subscribe(_onCapturedSfx);
            EventBus.Subscribe(_onCardSfx);
        }

        Vector2 FindUnitWorldPos(int unitId)
        {
            var f = _uiState?.Frame;
            if (f != null)
            {
                for (int i = 0; i < f.Units.Count; i++)
                    if (f.Units[i].Id == unitId) return f.Units[i].Position;
            }
            return AudioService.Instance != null ? AudioService.Instance.ListenerFocus : Vector2.zero;
        }

        public void SetInspectField(bool inspect)
        {
            if (_inspectField == inspect) return;
            _inspectField = inspect;
            _model?.TouchRevision();
        }

        public void SelectTab(HudTab tab)
        {
            if (ActiveTab == tab) return;
            ActiveTab = tab;
            AudioService.Instance?.PlayUi("sfx_ui_click");
            RefreshTabButtonVisuals();
            _model?.TouchRevision();
        }

        public void CycleTab(int delta)
        {
            int next = ((int)ActiveTab + delta) % 4;
            if (next < 0) next += 4;
            SelectTab((HudTab)next);
        }

        public void ToggleLanguage()
        {
            string next = string.Equals(Loc.CurrentLanguage, "zh-CN", StringComparison.OrdinalIgnoreCase)
                ? "en-US"
                : "zh-CN";
            Loc.SetLanguage(next);
            InputBindingConfig.Active.Language = next;
            InputBindingConfig.Active.SaveToPrefs();
            AudioService.Instance?.PlayUi("sfx_ui_click");
            _model?.TouchRevision();
        }

        public bool TryCancelSlot(int slotIndex, out int refundedCredits)
        {
            refundedCredits = 0;
            if (slotIndex < 0 || slotIndex >= _buildSlots.Length || _model == null) return false;
            string itemKey = _buildSlots[slotIndex].LastItemKey;
            if (string.IsNullOrEmpty(itemKey)) return false;

            if (_uiState != null && _uiState.PendingBuildId == itemKey)
            {
                _uiState.PendingBuildId = null;
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _model.TouchRevision();
                return true;
            }

            if (_model.CancelLastForDef(itemKey, out refundedCredits))
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _uiState?.PushNotice(Loc.Get("notice.build_canceled_refund", itemKey, refundedCredits));
                return true;
            }
            return false;
        }

        public void SyncView(PresentationFrame frame, DataManager data, float deltaTime)
        {
            if (!HasBuilt) EnsureBuilt();
            var model = _model;
            if (model == null) return;

            if (deltaTime > 0f)
            {
                model.StepBuildQueue(deltaTime, ready =>
                {
                    if (_uiState?.Submit != null && frame != null && !frame.IsOver)
                    {
                        var p = MapBuilder.PlayerSpawn(frame.PlayerId);
                        _uiState.Submit(new PlayerCommand
                        {
                            Kind = CommandKind.Train,
                            PlayerId = frame.PlayerId,
                            StrA = ready.DefId,
                            X = p.x,
                            Y = p.y
                        });
                        AudioService.Instance?.PlayUi("sfx_build_complete");
                    }
                });
            }

            UpdateMarqueeAndRadial();
            UpdateRadarSweepVisual();
            PollKeybindCapture();
            if (AudioService.Instance != null && Camera.main != null)
                AudioService.Instance.SyncListenerFocusFromCamera(Camera.main);

            int ctrlHash = ComputeUiStateHash(frame);
            bool langChanged = !string.Equals(_lastLang, Loc.CurrentLanguage, StringComparison.Ordinal);
            bool revChanged = _lastAppliedRevision != model.Revision || _lastControlHash != ctrlHash || langChanged;

            if (!revChanged)
                return;

            _lastAppliedRevision = model.Revision;
            _lastControlHash = ctrlHash;
            _lastLang = Loc.CurrentLanguage;

            SyncDynamicReadouts(frame, data, model);
            SyncSemiStaticControls(frame);
            SyncBuildGrid(frame, data, model);
            SyncOverlayModals(frame, data, model);
        }

        // --------------------- Layer Builders ---------------------

        Canvas CreateLayerCanvas(string canvasName, int order, bool withRaycaster)
        {
            var go = new GameObject(canvasName);
            go.transform.SetParent(transform, false);

            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = order;
            canvas.pixelPerfect = false;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(RefWidth, RefHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            if (withRaycaster)
                go.AddComponent<GraphicRaycaster>();

            _canvases.Add(canvas);
            return canvas;
        }

        void BuildStaticLayer()
        {
            var root = StaticFrameCanvas.transform;

            // 右侧边栏外框（1920x1080 参考坐标系，宽度 324 -> 16.875%，贴右边缘 8px）
            var sideRt = CreateRect("SidebarFrame", root, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                new Vector2(-8f, 0f), new Vector2(SidebarWidthRef, -16f));
            SidebarRectTransform = sideRt;
            AddBevelPanel(sideRt, SteelOuter, BevelHi, BevelLo, 2f, raycast: false, withBrushedSteel: true);

            var sideInner = CreateStretchRect("InnerPlate", sideRt, 4f, 4f, 4f, 4f);
            AddBevelPanel(sideInner, SteelBody, BevelLo, BevelHi, 1f, raycast: false, withBrushedSteel: true);

            // 底部经典电光蓝灯条
            AddSolidImage("BottomBlueStrip", sideRt, new Vector2(0.12f, 0f), new Vector2(0.88f, 0f),
                new Vector2(0f, 8f), new Vector2(0f, 4f), BlueRim, raycast: false);

            // 顶部资金深海蓝内嵌框
            var creditBox = CreateTopAnchoredRect("CreditBoxFrame", sideRt, 10f, 10f, 10f, 44f);
            AddBevelPanel(creditBox, NavyRecess, BlueRim, BlueRim, 2f, raycast: false, withBrushedSteel: false);

            // 雷达方形外框
            float radarSize = SidebarWidthRef - 28f; // 296x296
            var radarFrame = CreateTopAnchoredRect("RadarFrame", sideRt, 14f, 62f, 14f, radarSize);
            AddBevelPanel(radarFrame, NavyRecess, BlueRim, BlueRim, 2f, raycast: false, withBrushedSteel: false);

            // 左侧 20 段电力槽背景
            float railTop = 62f + radarSize + 48f;
            float railBottom = 20f;
            var powerWell = CreateVerticalBand("PowerWell", sideRt, 10f, 18f, railTop, railBottom);
            AddBevelPanel(powerWell, DarkWell, BevelLo, BevelHi, 1f, raycast: false, withBrushedSteel: false);

            // 建造网格区背景
            var ordersWell = CreateVerticalBand("OrdersWell", sideRt, 34f, SidebarWidthRef - 44f, railTop, 326f);
            AddBevelPanel(ordersWell, DarkWell, BevelLo, BevelHi, 1f, raycast: false, withBrushedSteel: false);

            // 战术条 & 黑市条静态底框
            var tacWell = CreateBottomBand("TacticalWell", sideRt, 34f, SidebarWidthRef - 44f, 172f, 142f);
            AddBevelPanel(tacWell, DarkWell, BevelLo, BevelHi, 1f, raycast: false, withBrushedSteel: false);

            var intelWell = CreateBottomBand("IntelWell", sideRt, 34f, SidebarWidthRef - 44f, 20f, 142f);
            AddBevelPanel(intelWell, DarkWell, BevelLo, BevelHi, 1f, raycast: false, withBrushedSteel: false);

            // 顶栏背景
            float mainW = RefWidth - SidebarWidthRef - 36f;
            var topRt = CreateRect("TopBarFrame", root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(16f, -14f), new Vector2(mainW, 56f));
            TopBarRectTransform = topRt;
            AddBevelPanel(topRt, SteelBody, BevelHi, BevelLo, 2f, raycast: false, withBrushedSteel: true);

            // 左下信息栏背景
            var infoRt = CreateRect("InfoPanelFrame", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(16f, 14f), new Vector2(560f, 108f));
            InfoRectTransform = infoRt;
            AddBevelPanel(infoRt, SteelBody, BevelHi, BevelLo, 2f, raycast: false, withBrushedSteel: true);
        }

        void BuildSemiStaticLayer()
        {
            var root = SemiStaticTabsCanvas.transform;
            var sideProxy = CreateRect("SidebarTabsProxy", root, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                new Vector2(-8f, 0f), new Vector2(SidebarWidthRef, -16f));

            float radarSize = SidebarWidthRef - 28f;
            float utilTop = 62f + radarSize + 8f;
            float utilW = (SidebarWidthRef - 28f) / 3f;

            // 3 个经典快捷金属按键：回基地 / 地堡 / 大厅
            var homeBtn = CreateMetalButton("BtnHome", sideProxy, 10f, utilTop, utilW, 32f, BlueGlow, out _btnHomeTxt);
            homeBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _cameraProvider?.Invoke()?.Home();
            });

            _btnBunker = CreateMetalButton("BtnBunker", sideProxy, 14f + utilW, utilTop, utilW, 32f, CyanGlow, out _btnBunkerTxt);
            _btnBunker.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                var data = DataManager.Instance;
                var frame = _uiState?.Frame;
                if (data == null || frame == null || frame.IsOver) return;
                var bDef = data.Unit("bunker");
                if (frame.Resources >= bDef.cost)
                {
                    _uiState.NotifyHumanInput?.Invoke();
                    _uiState.PendingCardId = null;
                    _uiState.PendingBuildId = _uiState.PendingBuildId == "bunker" ? null : "bunker";
                    _model?.TouchRevision();
                }
            });

            _btnLobby = CreateMetalButton("BtnLobby", sideProxy, 18f + utilW * 2f, utilTop, utilW, 32f, BrightGold, out _btnLobbyTxt);
            _btnLobby.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                if (_uiState != null)
                {
                    _uiState.ShowLobby = !_uiState.ShowLobby;
                    _model?.TouchRevision();
                }
            });

            // 4 个真正可点击切换的蓝光分类页签：生产 / 防御 / 战术 / 情报
            float tabTop = 62f + radarSize + 52f;
            float tabsAreaW = SidebarWidthRef - 48f;
            float tabW = (tabsAreaW - 6f) / 4f;
            for (int i = 0; i < 4; i++)
            {
                int tabIndex = i;
                var tabRt = CreateRect($"Tab_{i}", sideProxy, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                    new Vector2(36f + i * (tabW + 2f), -tabTop), new Vector2(tabW, 28f));
                var bg = tabRt.gameObject.AddComponent<Image>();
                bg.color = BlueTab;
                var btn = tabRt.gameObject.AddComponent<Button>();
                btn.targetGraphic = bg;
                btn.onClick.AddListener(() => SelectTab((HudTab)tabIndex));
                var txt = CreateText("Label", tabRt, 14, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);
                _tabBtns[i] = btn;
                _tabBgs[i] = bg;
                _tabTexts[i] = txt;
            }

            // 顶部对局控制条
            float mainW = RefWidth - SidebarWidthRef - 36f;
            var ctrlRt = CreateRect("ControlsBar", root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(16f + mainW, -76f), new Vector2(Mathf.Min(820f, mainW), 38f));
            ControlsRectTransform = ctrlRt;
            _controlsRootGo = ctrlRt.gameObject;
            AddBevelPanel(ctrlRt, SteelBody, BevelHi, BevelLo, 1.5f, raycast: false, withBrushedSteel: true);

            float cx = 8f;
            _ctrlPauseBtn = CreateInlineCtrlBtn(ctrlRt, "Pause", cx, 82f, out _ctrlPauseTxt, () =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _uiState?.TogglePause?.Invoke();
            });
            cx += 86f;

            float[] speeds = { 1f, 2f, 4f };
            for (int i = 0; i < 3; i++)
            {
                float sp = speeds[i];
                var b = CreateInlineCtrlBtn(ctrlRt, $"Speed_{sp}", cx, 46f, out var st, () =>
                {
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    _uiState?.NotifyHumanInput?.Invoke();
                    _uiState?.SetSpeed?.Invoke(sp);
                });
                st.text = $"{sp:0}x";
                _ctrlSpeedBgs[i] = b.GetComponent<Image>();
                cx += 50f;
            }

            _ctrlAiBtn = CreateInlineCtrlBtn(ctrlRt, "AiAssist", cx, 102f, out _ctrlAiTxt, () =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _uiState?.ToggleAiAssist?.Invoke();
            });
            cx += 106f;

            _ctrlSoundBtn = CreateInlineCtrlBtn(ctrlRt, "Sound", cx, 82f, out _ctrlSoundTxt, () =>
            {
                _uiState?.ToggleSound?.Invoke();
                if (AudioService.Instance != null && _uiState != null)
                {
                    AudioService.Instance.SetMuted(AudioBus.Master, !_uiState.SoundEnabled, save: true);
                    if (_uiState.SoundEnabled) AudioService.Instance.PlayUi("sfx_ui_click");
                }
                _model?.TouchRevision();
            });
            cx += 86f;

            _ctrlWeatherBtn = CreateInlineCtrlBtn(ctrlRt, "Weather", cx, 112f, out _ctrlWeatherTxt, () =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                if (_uiState == null) return;
                string nextW = MapWeatherCatalog.NextWeatherId(_uiState.ActiveWeatherId);
                _uiState.ActiveWeatherId = nextW;
                var nw = MapWeatherCatalog.GetWeather(nextW);
                string nwName = Loc.GetOr($"weather.{nw.Id}.name", nw.DisplayName);
                _uiState.PushNotice(Loc.Get("notice.weather_switched", nwName));
                _model?.TouchRevision();
            });
            cx += 116f;

            _ctrlCbBtn = CreateInlineCtrlBtn(ctrlRt, "Colorblind", cx, 78f, out _ctrlCbTxt, () =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                ColorblindMode = !ColorblindMode;
                InputBindingConfig.Active.SaveToPrefs();
            });
            cx += 82f;

            _ctrlLangBtn = CreateInlineCtrlBtn(ctrlRt, "Lang", cx, 64f, out _ctrlLangTxt, ToggleLanguage);
            cx += 68f;

            _ctrlRestartBtn = CreateInlineCtrlBtn(ctrlRt, "Restart", cx, 76f, out _ctrlRestartTxt, () =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _uiState?.RestartMatch?.Invoke();
            });
        }

        void BuildDynamicLayer()
        {
            var root = DynamicReadoutCanvas.transform;

            // 顶栏动态文本
            float mainW = RefWidth - SidebarWidthRef - 36f;
            var topProxy = CreateRect("TopDynamicProxy", root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(16f, -14f), new Vector2(mainW, 56f));
            _topAccentBar = AddSolidImage("TopAccent", topProxy, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, -2f), new Vector2(-4f, 3f), BlueRim, raycast: false);

            _topTitle = CreateTextAt("Title", topProxy, 18f, 6f, 150f, 44f, 22, FontStyle.Bold, BrightGold, TextAnchor.MiddleLeft);
            _topForces = CreateTextAt("Forces", topProxy, 185f, 8f, 210f, 40f, 18, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
            _topBeacons = CreateTextAt("Beacons", topProxy, 405f, 8f, 210f, 40f, 18, FontStyle.Bold, DimSteel, TextAnchor.MiddleLeft);
            _topShapeLegend = CreateTextAt("ShapeLegend", topProxy, 620f, 8f, 210f, 40f, 15, FontStyle.Bold, CyanGlow, TextAnchor.MiddleLeft);

            _topScore = CreateTextAt("Score", topProxy, mainW - 490f, 4f, 330f, 28f, 16, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
            var scoreBg = AddSolidImage("ScoreBg", topProxy, new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(mainW - 490f + 165f, -38f), new Vector2(330f, 8f), NavyRecess, raycast: false);
            scoreBg.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            _topScoreFill = AddSolidImage("ScoreFill", scoreBg.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f),
                new Vector2(0f, 0f), new Vector2(0f, 0f), BrightGold, raycast: false);
            _topScoreFill.rectTransform.pivot = new Vector2(0f, 0.5f);
            _topScoreFill.rectTransform.anchorMin = new Vector2(0f, 0f);
            _topScoreFill.rectTransform.anchorMax = new Vector2(0f, 1f);
            _topScoreFill.rectTransform.offsetMin = Vector2.zero;
            _topScoreFill.rectTransform.offsetMax = Vector2.zero;

            _topTime = CreateTextAt("Time", topProxy, mainW - 135f, 6f, 120f, 44f, 22, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);

            // 右侧边栏动态区
            var sideProxy = CreateRect("SidebarDynamicProxy", root, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                new Vector2(-8f, 0f), new Vector2(SidebarWidthRef, -16f));

            _creditText = CreateTextAt("Credits", sideProxy, 20f, 12f, 165f, 40f, 22, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
            _tpText = CreateTextAt("TacticalPoints", sideProxy, 185f, 12f, 125f, 40f, 16, FontStyle.Bold, CyanGlow, TextAnchor.MiddleRight);

            // 可点击战术雷达小地图
            float radarSize = SidebarWidthRef - 28f;
            var radarRt = CreateTopAnchoredRect("RadarMap", sideProxy, 14f, 62f, 14f, radarSize);
            RadarRectTransform = radarRt;
            var radarImg = radarRt.gameObject.AddComponent<RawImage>();
            radarImg.texture = _radarTex;
            radarImg.raycastTarget = true;
            var clickBridge = radarRt.gameObject.AddComponent<RadarClickBridge>();
            clickBridge.OnPointerDownAction = screenPos =>
            {
                var frame = _uiState?.Frame;
                var rig = _cameraProvider?.Invoke();
                if (frame == null || frame.IsOver || rig == null) return;
                if (HudRenderer.TryGetImGuiScreenRect(RadarRectTransform, out var mapRect))
                {
                    var imguiPos = new Vector2(screenPos.x, Screen.height - screenPos.y);
                    rig.Focus(HudRenderer.MapWorld(mapRect, imguiPos));
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    Debug.Log("VISUAL_ACTION kind=map");
                }
            };

            // 雷达扫描线
            var sweepImg = AddSolidImage("RadarSweep", radarRt, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, -2f), new Vector2(0f, 2f), new Color(0.45f, 0.94f, 1f, 0.58f), raycast: false);
            _radarSweepLine = sweepImg.rectTransform;

            // 左侧 20 段电力条
            float railTop = 62f + radarSize + 50f;
            var powerRt = CreateVerticalBand("PowerSegments", sideProxy, 12f, 14f, railTop, 22f);
            for (int i = 0; i < 20; i++)
            {
                float normMin = i / 20f;
                float normMax = (i + 0.82f) / 20f;
                var segGo = new GameObject($"PowerSeg_{i}");
                segGo.transform.SetParent(powerRt, false);
                var segRt = segGo.AddComponent<RectTransform>();
                segRt.anchorMin = new Vector2(0f, normMin);
                segRt.anchorMax = new Vector2(1f, normMax);
                segRt.offsetMin = Vector2.zero;
                segRt.offsetMax = Vector2.zero;
                var segImg = segGo.AddComponent<Image>();
                segImg.raycastTarget = false;
                segImg.color = i < 6 ? PowerRed : i < 12 ? PowerYellow : PowerGreen;
                _powerSegs[i] = segImg;
            }

            // 左下信息栏文本
            var infoProxy = CreateRect("InfoDynamicProxy", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(16f, 14f), new Vector2(560f, 108f));
            _infoAccent = AddSolidImage("InfoAccent", infoProxy, new Vector2(0f, 1f), new Vector2(1f, 1f),
                new Vector2(0f, -2f), new Vector2(-4f, 3f), AlliedBlue, raycast: false);
            _infoTitle = CreateTextAt("InfoTitle", infoProxy, 16f, 8f, 528f, 30f, 19, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
            _infoBody = CreateTextAt("InfoBody", infoProxy, 16f, 42f, 528f, 28f, 15, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
            _infoHotkeys = CreateTextAt("InfoHotkeys", infoProxy, 16f, 74f, 528f, 24f, 13, FontStyle.Bold, CyanGlow, TextAnchor.MiddleLeft);

            // 指令提示横幅（位于信息栏上方）
            _bannerRoot = CreateRect("TargetingBanner", root, new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(16f, 128f), new Vector2(560f, 34f));
            _bannerBg = AddBevelPanel(_bannerRoot, SteelBody, CyanGlow, BevelLo, 1.5f, raycast: false, withBrushedSteel: false);
            _bannerText = CreateText("BannerText", _bannerRoot, 15, FontStyle.Bold, CyanGlow, TextAnchor.MiddleLeft, 12f);
            _bannerRoot.gameObject.SetActive(false);

            // 战局滚动公告
            _noticeRoot = CreateRect("NoticesBox", root, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(16f, -82f), new Vector2(390f, 146f));
            AddBevelPanel(_noticeRoot, new Color(0.08f, 0.11f, 0.15f, 0.88f), BlueGlow, BevelLo, 1f, raycast: false, withBrushedSteel: false);
            for (int i = 0; i < HudUiState.MaxNotices; i++)
                _noticeLines[i] = CreateTextAt($"Notice_{i}", _noticeRoot, 10f, 6f + i * 26f, 370f, 24f, 14, FontStyle.Normal, CrispWhite, TextAnchor.MiddleLeft);
            _noticeRoot.gameObject.SetActive(false);
        }

        void BuildGridLayer()
        {
            var root = BuildGridCanvas.transform;
            var sideProxy = CreateRect("SidebarBuildProxy", root, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(1f, 0.5f),
                new Vector2(-8f, 0f), new Vector2(SidebarWidthRef, -16f));

            float radarSize = SidebarWidthRef - 28f;
            float gridTop = 62f + radarSize + 84f;
            float areaW = SidebarWidthRef - 48f;
            float gap = 5f;
            float cardW = (areaW - gap) * 0.5f;
            float cardH = 92f;

            for (int i = 0; i < 6; i++)
            {
                int col = i % 2;
                int row = i / 2;
                float x = 36f + col * (cardW + gap);
                float y = gridTop + row * (cardH + gap);
                var slot = CreateBuildSlot(i, sideProxy, x, y, cardW, cardH);
                _buildSlots[i] = slot;
                if (i == 0) TrainSlot0RectTransform = slot.Root;
            }

            // 战术卡牌 2×2 快捷区
            var tacRoot = CreateBottomBand("TacticalStrip", sideProxy, 36f, areaW, 174f, 138f);
            AddSolidImage("TacHdr", tacRoot, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -1f), new Vector2(0f, 20f), BlueTab, raycast: false);
            CreateTextAt("TacHdrTxt", tacRoot, 6f, 1f, areaW - 12f, 20f, 12, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft).text = Loc.Get("hud.panel.tactical");
            float miniW = (areaW - 6f) * 0.5f;
            float miniH = 52f;
            for (int i = 0; i < 4; i++)
            {
                int col = i % 2;
                int row = i / 2;
                string cid = TacticalCardIds[i];
                _tacStrip[i] = CreateMiniStripButton($"Tac_{cid}", tacRoot, 2f + col * (miniW + 2f), 24f + row * (miniH + 4f), miniW, miniH, () => OnMiniCardClick(cid));
            }

            // 黑市情报 2×2 快捷区
            var intelRoot = CreateBottomBand("IntelStrip", sideProxy, 36f, areaW, 22f, 138f);
            AddSolidImage("IntelHdr", intelRoot, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -1f), new Vector2(0f, 20f), BlueTab, raycast: false);
            CreateTextAt("IntelHdrTxt", intelRoot, 6f, 1f, areaW - 12f, 20f, 12, FontStyle.Bold, CyanGlow, TextAnchor.MiddleLeft).text = Loc.Get("hud.panel.intel");
            for (int i = 0; i < 4; i++)
            {
                int col = i % 2;
                int row = i / 2;
                string cid = IntelCardIds[i];
                _intelStrip[i] = CreateMiniStripButton($"Intel_{cid}", intelRoot, 2f + col * (miniW + 2f), 24f + row * (miniH + 4f), miniW, miniH, () => OnMiniIntelClick(cid));
            }
        }

        BuildSlotUi CreateBuildSlot(int index, Transform parent, float x, float y, float w, float h)
        {
            var rt = CreateRect($"BuildSlot_{index}", parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x, -y), new Vector2(w, h));
            var border = rt.gameObject.AddComponent<Image>();
            border.color = NavyRecess;

            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = border;
            int idx = index;
            btn.onClick.AddListener(() => OnBuildSlotClicked(idx));

            var clickProxy = rt.gameObject.AddComponent<RightClickBridge>();
            clickProxy.OnRightClick = () => TryCancelSlot(idx, out _);

            var cameoGo = new GameObject("Cameo");
            cameoGo.transform.SetParent(rt, false);
            var cameoRt = cameoGo.AddComponent<RectTransform>();
            cameoRt.anchorMin = Vector2.zero;
            cameoRt.anchorMax = Vector2.one;
            cameoRt.offsetMin = new Vector2(2f, 2f);
            cameoRt.offsetMax = new Vector2(-2f, -2f);
            var cameo = cameoGo.AddComponent<RawImage>();
            cameo.raycastTarget = false;

            var glow = AddSolidImage("Glow", rt, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0f, 0f, 0f, 0f), raycast: false);
            glow.rectTransform.offsetMin = new Vector2(2f, 2f);
            glow.rectTransform.offsetMax = new Vector2(-2f, -2f);

            // 建造时间进度条（贴底，纯色无 sprite 用 anchorMax 伸缩避免 Image.Type.Filled 失效）
            var progBg = AddSolidImage("ProgressFill", rt, new Vector2(0f, 0f), new Vector2(0f, 0f),
                new Vector2(0f, 26f), new Vector2(0f, 6f), new Color(0.28f, 0.85f, 1f, 0.92f), raycast: false);
            progBg.rectTransform.pivot = new Vector2(0f, 0.5f);
            progBg.rectTransform.offsetMin = new Vector2(2f, 23f);
            progBg.rectTransform.offsetMax = new Vector2(-2f, 29f);

            // 铭牌底带
            AddSolidImage("Nameplate", rt, new Vector2(0f, 0f), new Vector2(1f, 0f),
                new Vector2(0f, 13f), new Vector2(-4f, 24f), new Color(0.03f, 0.08f, 0.18f, 0.88f), raycast: false);

            var hk = CreateTextAt("Hotkey", rt, 4f, 4f, 36f, 20f, 12, FontStyle.Bold, CrispWhite, TextAnchor.UpperLeft);
            var bt = CreateTextAt("BuildTime", rt, w - 48f, 4f, 44f, 20f, 12, FontStyle.Bold, DimSteel, TextAnchor.UpperRight);
            var title = CreateTextAt("Title", rt, 5f, h - 24f, w * 0.62f, 22f, 13, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
            var price = CreateTextAt("Price", rt, w * 0.58f, h - 24f, w * 0.38f, 22f, 12, FontStyle.Bold, BrightGold, TextAnchor.MiddleRight);
            var qBadge = CreateTextAt("QueueBadge", rt, 6f, 28f, 52f, 22f, 14, FontStyle.Bold, BrightGold, TextAnchor.MiddleLeft);

            // 右上角取消退款按钮
            var cancelRt = CreateRect("CancelBtn", rt, new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-4f, -24f), new Vector2(24f, 22f));
            var cBg = cancelRt.gameObject.AddComponent<Image>();
            cBg.color = new Color(0.68f, 0.16f, 0.16f, 0.92f);
            var cBtn = cancelRt.gameObject.AddComponent<Button>();
            cBtn.targetGraphic = cBg;
            cBtn.onClick.AddListener(() => TryCancelSlot(idx, out _));
            var cTxt = CreateText("X", cancelRt, 13, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);
            cTxt.text = "×";
            cancelRt.gameObject.SetActive(false);

            return new BuildSlotUi
            {
                Root = rt,
                MainBtn = btn,
                Cameo = cameo,
                Border = border,
                GlowOverlay = glow,
                ProgressFill = progBg,
                Hotkey = hk,
                Title = title,
                Price = price,
                BuildTime = bt,
                QueueBadge = qBadge,
                CancelBtn = cBtn
            };
        }

        void BuildOverlayLayer()
        {
            var root = OverlayModalCanvas.transform;

            // 1. 框选框（替代 PlayerController.OnGUI）
            var mqRt = CreateRect("MarqueeBox", root, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            var mqImg = mqRt.gameObject.AddComponent<Image>();
            mqImg.color = new Color(0.28f, 0.95f, 0.88f, 0.16f);
            mqImg.raycastTarget = false;
            var mqOutline = mqRt.gameObject.AddComponent<Outline>();
            mqOutline.effectColor = new Color(0.28f, 0.95f, 0.88f, 0.92f);
            mqOutline.effectDistance = new Vector2(2f, -2f);
            _marqueeGo = mqRt.gameObject;
            _marqueeRect = mqRt;
            _marqueeGo.SetActive(false);

            // 2. 手柄 8 扇区轮盘
            BuildRadialWheel(root);

            // 3. 大厅模态窗口（动态读取 8 阵营 + 地图/天气 + 难度 + 音频 + 中英切换）
            BuildLobbyModal(root);

            // 4. 战局结算模态窗口
            BuildResultModal(root);

            // 5. 复盘返回条
            BuildInspectBar(root);

            // 6. 自定义键位模态窗口（支持双预设一键切换 + 单键重绑）
            BuildKeybindModal(root);
        }

        void BuildRadialWheel(Transform root)
        {
            var rt = CreateRect("GamepadRadialWheel", root, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(360f, 360f));
            AddBevelPanel(rt, new Color(0.05f, 0.10f, 0.18f, 0.86f), BlueRim, BevelLo, 2f, raycast: false, withBrushedSteel: false);
            for (int i = 0; i < 8; i++)
            {
                float rad = i * 45f * Mathf.Deg2Rad;
                Vector2 p = new Vector2(Mathf.Sin(rad), Mathf.Cos(rad)) * 124f;
                var segRt = CreateRect($"Sector_{i}", rt, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                    p, new Vector2(92f, 38f));
                var bg = segRt.gameObject.AddComponent<Image>();
                bg.color = BlueTab;
                bg.raycastTarget = false;
                var txt = CreateText("Txt", segRt, 13, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);
                txt.text = PlayerController.RadialActionIds[i];
                _radialBgs[i] = bg;
                _radialLabels[i] = txt;
            }
            _radialGo = rt.gameObject;
            _radialGo.SetActive(false);
        }

        void BuildLobbyModal(Transform root)
        {
            var backdrop = CreateStretchRect("LobbyBackdrop", root, 0f, 0f, 0f, 0f);
            var bdImg = backdrop.gameObject.AddComponent<Image>();
            bdImg.color = new Color(0f, 0f, 0f, 0.55f);
            _lobbyModalGo = backdrop.gameObject;

            var panel = CreateRect("LobbyPanel", backdrop, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(940f, 700f));
            AddBevelPanel(panel, SteelBody, BevelHi, BevelLo, 2f, raycast: true, withBrushedSteel: true);

            _lobbyHeaderTxt = CreateTextAt("Header", panel, 28f, 18f, 680f, 32f, 24, FontStyle.Bold, BrightGold, TextAnchor.MiddleLeft);
            _lobbySubtitleTxt = CreateTextAt("Subtitle", panel, 28f, 54f, 880f, 26f, 15, FontStyle.Normal, DimSteel, TextAnchor.MiddleLeft);

            // 顶部右侧：语言切换 + 色盲切换
            var langBtn = CreateMetalButton("LobbyLangBtn", panel, 720f, 18f, 92f, 32f, CyanGlow, out _lobbyLangTxt);
            langBtn.onClick.AddListener(ToggleLanguage);
            var cbBtn = CreateMetalButton("LobbyCbBtn", panel, 820f, 18f, 96f, 32f, BrightGold, out _lobbyCbTxt);
            cbBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                ColorblindMode = !ColorblindMode;
                InputBindingConfig.Active.SaveToPrefs();
            });

            // 1. 模式选择
            float y = 96f;
            CreateTextAt("LblMode", panel, 28f, y, 130f, 32f, 16, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft).text = Loc.Get("lobby.mode");
            string[] modeKeys = { "lobby.mode.solo", "lobby.mode.host", "lobby.mode.client" };
            for (int i = 0; i < 3; i++)
            {
                int idx = i;
                var b = CreateMetalButton($"Mode_{i}", panel, 165f + i * 210f, y, 198f, 34f, BrightGold, out var mt);
                mt.text = Loc.Get(modeKeys[i]);
                b.onClick.AddListener(() =>
                {
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    _lobbyModeChoice = idx;
                    _model?.TouchRevision();
                });
                _modeBtns[i] = b;
                _modeBgs[i] = b.GetComponent<Image>();
            }

            // 2. 房间代号 + 难度
            y += 48f;
            CreateTextAt("LblRoom", panel, 28f, y, 130f, 32f, 16, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft).text = Loc.Get("lobby.room_or_diff");
            _roomInput = CreateInputField(panel, "RoomInput", 165f, y, 260f, 34f, "GlobalFireMatch");
            string[] diffNames = { Loc.Get("lobby.diff.easy"), Loc.Get("lobby.diff.normal"), Loc.Get("lobby.diff.hard") };
            for (int i = 0; i < 3; i++)
            {
                int d = i;
                var b = CreateMetalButton($"Diff_{i}", panel, 445f + i * 155f, y, 145f, 34f, CyanGlow, out var dt);
                dt.text = diffNames[i];
                b.onClick.AddListener(() =>
                {
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    SelectedDifficulty = (AiDifficulty)d;
                    if (_uiState != null) _uiState.AiDifficultyLevel = d;
                    _model?.TouchRevision();
                });
                _diffBtns[i] = b;
                _diffBgs[i] = b.GetComponent<Image>();
            }

            // 3. 地图与天气
            y += 50f;
            CreateTextAt("LblMap", panel, 28f, y, 130f, 32f, 16, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft).text = Loc.Get("lobby.map");
            var maps = MapWeatherCatalog.Maps;
            for (int i = 0; i < 4 && i < maps.Length; i++)
            {
                string mapId = maps[i].MapId;
                string weatherId = maps[i].DefaultWeatherId;
                var b = CreateMetalButton($"Map_{mapId}", panel, 165f + i * 188f, y, 178f, 36f, CyanGlow, out _);
                b.onClick.AddListener(() =>
                {
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    if (_uiState != null)
                    {
                        _uiState.ActiveMapId = mapId;
                        _uiState.ActiveWeatherId = weatherId;
                        _model?.TouchRevision();
                    }
                });
                _mapBtns[i] = b;
                _mapBgs[i] = b.GetComponent<Image>();
            }
            _lobbyMapNameTxt = CreateTextAt("CurScene", panel, 165f, y + 40f, 720f, 24f, 14, FontStyle.Normal, DimSteel, TextAnchor.MiddleLeft);

            // 4. 动态读取 DataManager.Factions 全 8 阵营（4 列 × 2 行）
            y += 74f;
            _lobbyPanelRt = panel;
            _lobbyFactionsY = y;
            CreateTextAt("LblFaction", panel, 28f, y, 130f, 32f, 16, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft).text = Loc.Get("lobby.faction");
            RebuildLobbyFactions(panel, y, DataManager.Instance ?? DataManager.LatestValid);
            _lobbyPassiveTxt = CreateTextAt("Passive", panel, 165f, y + 96f, 740f, 26f, 14, FontStyle.Normal, DimSteel, TextAnchor.MiddleLeft);

            // 5. 操控节拍 + 边缘滚屏 + 4 轨音量
            y += 134f;
            CreateTextAt("LblCadence", panel, 28f, y, 130f, 32f, 16, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft).text = Loc.Get("lobby.controls");
            var cadBtn = CreateMetalButton("CadenceBtn", panel, 165f, y, 340f, 34f, CyanGlow, out _lobbyCadenceTxt);
            cadBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _lobbyHuman10HzDraft = !_lobbyHuman10HzDraft;
                _model?.TouchRevision();
            });

            var edgeBtn = CreateMetalButton("EdgeScrollBtn", panel, 515f, y, 190f, 34f, BlueGlow, out _lobbyEdgeTxt);
            edgeBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                InputBindingConfig.Active.EdgeScrollEnabled = !InputBindingConfig.Active.EdgeScrollEnabled;
                InputBindingConfig.Active.SaveToPrefs();
                _model?.TouchRevision();
            });

            var sfxVolBtn = CreateMetalButton("SfxVolBtn", panel, 715f, y, 195f, 34f, BrightGold, out _lobbySfxVolTxt);
            sfxVolBtn.onClick.AddListener(() =>
            {
                var svc = AudioService.Instance;
                if (svc != null)
                {
                    float nextV = svc.GetVolume(AudioBus.Master) > 0.7f ? 0.5f : svc.GetVolume(AudioBus.Master) > 0.3f ? 0.25f : 0.85f;
                    svc.SetVolume(AudioBus.Master, nextV, save: true);
                    svc.PlayUi("sfx_ui_click");
                }
                _model?.TouchRevision();
            });

            // 6. 键位预设切换 + 自定义键位入口
            y += 46f;
            var presetBtn = CreateMetalButton("KeyPresetBtn", panel, 165f, y, 250f, 34f, BrightGold, out _lobbyPresetTxt);
            presetBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                InputBindingConfig.Active.TogglePreset();
                InputBindingConfig.Active.SaveToPrefs();
                _model?.TouchRevision();
            });

            var keybindBtn = CreateMetalButton("KeybindOpenBtn", panel, 428f, y, 200f, 34f, CyanGlow, out _lobbyKeybindBtnTxt);
            keybindBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                SetKeybindModalVisible(true);
            });

            // 7. 开战 / 返回按钮
            y += 58f;
            var startBtn = CreateMetalButton("StartBtn", panel, 240f, y, 210f, 48f, BrightGold, out _lobbyStartTxt);
            startBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                if (_uiState != null)
                {
                    _uiState.ShowLobby = false;
                    string room = _roomInput != null && !string.IsNullOrWhiteSpace(_roomInput.text)
                        ? _roomInput.text.Trim()
                        : "GlobalFireMatch";
                    _uiState.LobbySessionName = room;
                    _uiState.LobbyFactionId = _lobbyFactionDraft;
                    _uiState.LobbyHuman10Hz = _lobbyHuman10HzDraft;
                    _uiState.ApplyLobbyConfig?.Invoke(_lobbyModeChoice, room, _lobbyFactionDraft, _lobbyHuman10HzDraft);
                    _model?.TouchRevision();
                }
            });

            var backBtn = CreateMetalButton("BackBtn", panel, 490f, y, 210f, 48f, CrispWhite, out var backTxt);
            backTxt.text = Loc.Get("lobby.btn.back_battle");
            backBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                if (_uiState != null)
                {
                    _uiState.ShowLobby = false;
                    _model?.TouchRevision();
                }
            });

            _lobbyModalGo.SetActive(false);
        }

        void BuildKeybindModal(Transform root)
        {
            var backdrop = CreateStretchRect("KeybindBackdrop", root, 0f, 0f, 0f, 0f);
            backdrop.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.62f);
            _keybindModalGo = backdrop.gameObject;

            var panel = CreateRect("KeybindPanel", backdrop, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(740f, 560f));
            AddBevelPanel(panel, SteelBody, CyanGlow, BevelLo, 2f, raycast: true, withBrushedSteel: true);

            _keybindHeaderTxt = CreateTextAt("KbHeader", panel, 24f, 16f, 420f, 32f, 22, FontStyle.Bold, BrightGold, TextAnchor.MiddleLeft);
            _keybindHintTxt = CreateTextAt("KbHint", panel, 24f, 50f, 690f, 24f, 14, FontStyle.Normal, CrispWhite, TextAnchor.MiddleLeft);

            var presetBtn = CreateMetalButton("KbPresetBtn", panel, 24f, 84f, 240f, 34f, BrightGold, out _keybindPresetTxt);
            presetBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                CancelKeybindCapture();
                InputBindingConfig.Active.TogglePreset();
                InputBindingConfig.Active.SaveToPrefs();
                _model?.TouchRevision();
            });

            var resetBtn = CreateMetalButton("KbResetBtn", panel, 276f, 84f, 190f, 34f, CyanGlow, out _keybindResetTxt);
            resetBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                CancelKeybindCapture();
                InputBindingConfig.Active.ApplyPreset(InputBindingConfig.Active.Preset);
                InputBindingConfig.Active.SaveToPrefs();
                _model?.TouchRevision();
            });

            var closeBtn = CreateMetalButton("KbCloseBtn", panel, 596f, 84f, 120f, 34f, CrispWhite, out _keybindCloseTxt);
            closeBtn.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                SetKeybindModalVisible(false);
            });

            for (int i = 0; i < CustomizableActions.Length; i++)
            {
                int idx = i;
                int col = i / 7;
                int row = i % 7;
                float x = 24f + col * 356f;
                float y = 136f + row * 54f;
                _keybindLabels[i] = CreateTextAt($"KbLbl_{i}", panel, x, y, 165f, 36f, 15, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft);
                var b = CreateMetalButton($"KbBtn_{i}", panel, x + 170f, y, 156f, 36f, BlueGlow, out _keybindKeyTexts[i]);
                _keybindBtnBgs[i] = b.GetComponent<Image>();
                b.onClick.AddListener(() =>
                {
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    _rebindingAction = CustomizableActions[idx];
                    if (_uiState != null) _uiState.IsRebindingKey = true;
                    _model?.TouchRevision();
                });
            }

            _keybindModalGo.SetActive(false);
        }

        void SetKeybindModalVisible(bool visible)
        {
            if (_keybindModalGo == null) return;
            if (!visible) CancelKeybindCapture();
            _keybindModalGo.SetActive(visible);
            _model?.TouchRevision();
        }

        void CancelKeybindCapture()
        {
            _rebindingAction = null;
            if (_uiState != null) _uiState.IsRebindingKey = false;
        }

        void PollKeybindCapture()
        {
            if (!_rebindingAction.HasValue) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                CancelKeybindCapture();
                _model?.TouchRevision();
                return;
            }
            if (!Input.anyKeyDown) return;

            for (int k = (int)KeyCode.Backspace; k <= (int)KeyCode.RightArrow; k++)
            {
                var kc = (KeyCode)k;
                if (kc == KeyCode.Escape || kc == KeyCode.LeftControl || kc == KeyCode.RightControl
                    || kc == KeyCode.LeftShift || kc == KeyCode.RightShift || kc == KeyCode.LeftAlt || kc == KeyCode.RightAlt)
                    continue;
                if (Input.GetKeyDown(kc))
                {
                    InputBindingConfig.Active.TryRebind(_rebindingAction.Value, kc, allowSwap: true);
                    InputBindingConfig.Active.SaveToPrefs();
                    CancelKeybindCapture();
                    _model?.TouchRevision();
                    return;
                }
            }
        }

        void RebuildLobbyFactions(Transform panel, float startY, DataManager data)
        {
            if (panel == null || data == null || data.Factions.Count == 0 || _factionBtns.Count > 0) return;

            int idx = 0;
            foreach (var kv in data.Factions)
            {
                string fid = kv.Key;
                int col = idx % 4;
                int row = idx / 4;
                var b = CreateMetalButton($"Faction_{fid}", panel, 165f + col * 188f, startY + row * 44f, 178f, 38f, CyanGlow, out var ft);
                ft.text = $"{kv.Value.DisplayName} ({kv.Value.archetype})";
                b.onClick.AddListener(() =>
                {
                    AudioService.Instance?.PlayUi("sfx_ui_click");
                    _lobbyFactionDraft = fid;
                    _model?.TouchRevision();
                });
                _factionBtns.Add(new FactionBtnUi
                {
                    FactionId = fid,
                    Btn = b,
                    Bg = b.GetComponent<Image>(),
                    Label = ft
                });
                idx++;
            }
        }

        void BuildResultModal(Transform root)
        {
            var backdrop = CreateStretchRect("ResultBackdrop", root, 0f, 0f, 0f, 0f);
            backdrop.gameObject.AddComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);
            _resultModalGo = backdrop.gameObject;

            var panel = CreateRect("ResultPanel", backdrop, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                Vector2.zero, new Vector2(620f, 360f));
            AddBevelPanel(panel, SteelBody, BlueRim, BevelLo, 2f, raycast: true, withBrushedSteel: true);

            _resultHeaderTxt = CreateTextAt("ResHeader", panel, 20f, 22f, 580f, 28f, 18, FontStyle.Bold, BrightGold, TextAnchor.MiddleCenter);
            _resultOutcomeTxt = CreateTextAt("ResOutcome", panel, 20f, 56f, 580f, 88f, 48, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);
            _resultOutcomeTxt.verticalOverflow = VerticalWrapMode.Overflow;
            _resultReasonTxt = CreateTextAt("ResReason", panel, 20f, 144f, 580f, 30f, 19, FontStyle.Bold, DimSteel, TextAnchor.MiddleCenter);
            _resultScoreTxt = CreateTextAt("ResScore", panel, 20f, 202f, 580f, 36f, 24, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);

            var btnsGo = new GameObject("ResultBtns");
            btnsGo.transform.SetParent(panel, false);
            var btnsRt = btnsGo.AddComponent<RectTransform>();
            btnsRt.anchorMin = Vector2.zero;
            btnsRt.anchorMax = Vector2.one;
            btnsRt.offsetMin = Vector2.zero;
            btnsRt.offsetMax = Vector2.zero;
            _resultBtnsGo = btnsGo;

            var replay = CreateMetalButton("ReplayBtn", btnsRt, 42f, 276f, 165f, 48f, BrightGold, out var rtTxt);
            rtTxt.text = Loc.Get("result.btn.play_again");
            replay.onClick.AddListener(() => { AudioService.Instance?.PlayUi("sfx_ui_click"); _uiState?.RestartMatch?.Invoke(); });

            var lobby = CreateMetalButton("LobbyBtn", btnsRt, 227f, 276f, 165f, 48f, CrispWhite, out var lbTxt);
            lbTxt.text = Loc.Get("result.btn.lobby");
            lobby.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                if (_uiState != null) { _uiState.ShowLobby = true; _model?.TouchRevision(); }
            });

            var inspect = CreateMetalButton("InspectBtn", btnsRt, 412f, 276f, 165f, 48f, CyanGlow, out var inTxt);
            inTxt.text = Loc.Get("result.btn.inspect");
            inspect.onClick.AddListener(() =>
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                SetInspectField(true);
                _onInspectToggle?.Invoke();
            });

            _resultModalGo.SetActive(false);
        }

        void BuildInspectBar(Transform root)
        {
            var rt = CreateRect("InspectBar", root, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
                new Vector2(0f, -84f), new Vector2(360f, 46f));
            AddBevelPanel(rt, SteelBody, BlueRim, BevelLo, 1.5f, raycast: true, withBrushedSteel: true);

            var backBtn = CreateMetalButton("InspectBack", rt, 10f, 8f, 165f, 30f, BrightGold, out var bTxt);
            bTxt.text = Loc.Get("inspect.btn.back_report");
            backBtn.onClick.AddListener(() => { AudioService.Instance?.PlayUi("sfx_ui_click"); SetInspectField(false); });

            var replayBtn = CreateMetalButton("InspectReplay", rt, 185f, 8f, 165f, 30f, CyanGlow, out var rTxt);
            rTxt.text = Loc.Get("result.btn.play_again");
            replayBtn.onClick.AddListener(() => { AudioService.Instance?.PlayUi("sfx_ui_click"); _uiState?.RestartMatch?.Invoke(); });

            _inspectBarGo = rt.gameObject;
            _inspectBarGo.SetActive(false);
        }

        // --------------------- Sync (Dirty-Driven Compare-Before-Write) ---------------------

        int _lobbyModeChoice;
        string _lobbyFactionDraft = "china";
        bool _lobbyHuman10HzDraft = true;

        int ComputeUiStateHash(PresentationFrame f)
        {
            unchecked
            {
                int h = 17;
                h = h * 31 + (int)ActiveTab;
                h = h * 31 + (int)InputBindingConfig.Active.Preset;
                h = h * 31 + (_rebindingAction.HasValue ? (int)_rebindingAction.Value + 1 : 0);
                h = h * 31 + (_keybindModalGo != null && _keybindModalGo.activeSelf ? 1 : 0);
                h = h * 31 + (int)SelectedDifficulty;
                h = h * 31 + (_inspectField ? 1 : 0);
                h = h * 31 + (ColorblindMode ? 1 : 0);
                h = h * 31 + _lobbyModeChoice;
                h = h * 31 + (_lobbyFactionDraft?.GetHashCode() ?? 0);
                h = h * 31 + (_lobbyHuman10HzDraft ? 1 : 0);
                if (_uiState != null)
                {
                    h = h * 31 + (_uiState.ShowLobby ? 1 : 0);
                    h = h * 31 + (_uiState.CanControlMatch ? 1 : 0);
                    h = h * 31 + (_uiState.IsPaused ? 1 : 0);
                    h = h * 31 + Mathf.RoundToInt(_uiState.SimSpeed * 10f);
                    h = h * 31 + (_uiState.AiAssist ? 1 : 0);
                    h = h * 31 + (_uiState.SoundEnabled ? 1 : 0);
                    h = h * 31 + (_uiState.PendingBuildId?.GetHashCode() ?? 0);
                    h = h * 31 + (_uiState.PendingCardId?.GetHashCode() ?? 0);
                    h = h * 31 + (_uiState.PendingAttackMove ? 1 : 0);
                    h = h * 31 + (_uiState.ActiveMapId?.GetHashCode() ?? 0);
                    h = h * 31 + (_uiState.ActiveWeatherId?.GetHashCode() ?? 0);
                    h = h * 31 + _uiState.SelectedId;
                    h = h * 31 + _uiState.SelectedIds.Count;
                    h = h * 31 + _uiState.Notices.Count;
                }
                if (f != null) h = h * 31 + f.Tick;
                return h;
            }
        }

        void SyncDynamicReadouts(PresentationFrame frame, DataManager data, HudModel model)
        {
            SetTextIfChanged(_topTitle, ref _cTopTitle, Loc.Get("hud.title"));
            string capStr = model.UnitCap > 0 ? $"{model.AliveUnits}/{model.UnitCap}" : $"{model.AliveUnits}";
            SetTextIfChanged(_topForces, ref _cTopForces, Loc.Get("hud.forces", capStr));
            SetTextIfChanged(_topBeacons, ref _cTopBeacons, Loc.Get("hud.beacons", model.BeaconsOwned, model.BeaconsTotal));
            SetTextIfChanged(_topScore, ref _cTopScore, Loc.Get("hud.score", model.Score, $"{model.WinScore:0}"));
            SetTextIfChanged(_topTime, ref _cTopTime, model.TimeText);

            string legend = ColorblindMode
                ? Loc.Get("hud.legend.colorblind")
                : string.Empty;
            SetTextIfChanged(_topShapeLegend, ref _cTopLegend, legend);

            float scoreRatio = Mathf.Clamp01(model.Score / Mathf.Max(1f, model.WinScore));
            if (Mathf.Abs(_cScoreRatio - scoreRatio) > 0.002f)
            {
                _cScoreRatio = scoreRatio;
                _topScoreFill.rectTransform.anchorMax = new Vector2(scoreRatio, 1f);
                _topScoreFill.rectTransform.offsetMin = Vector2.zero;
                _topScoreFill.rectTransform.offsetMax = Vector2.zero;
                DirtyWriteCount++;
            }

            Color accent = (_uiState != null && _uiState.IsPaused) ? SovietRed : BlueRim;
            if (_topAccentBar.color != accent)
            {
                _topAccentBar.color = accent;
                DirtyWriteCount++;
            }

            SetTextIfChanged(_creditText, ref _cCredit, $"${model.EffectiveDisplayCredits}");
            SetTextIfChanged(_tpText, ref _cTp, Loc.Get("hud.tactical_points", model.TacticalPoints));

            // 20 段电力条：档位未变时不触碰 Image
            int lit = model.PowerLitSegments(20);
            if (lit != _lastPowerLit)
            {
                _lastPowerLit = lit;
                for (int i = 0; i < 20; i++)
                {
                    bool on = i < lit;
                    Color baseCol = i < 6 ? PowerRed : i < 12 ? PowerYellow : PowerGreen;
                    Color targetCol = on ? baseCol : new Color(baseCol.r * 0.16f, baseCol.g * 0.16f, baseCol.b * 0.16f, 1f);
                    if (_powerSegs[i].color != targetCol)
                    {
                        _powerSegs[i].color = targetCol;
                        DirtyWriteCount++;
                    }
                }
            }

            SyncInfoPanel(frame, data, model);
            SyncTargetingBanner(data);
            SyncNotices();
            SyncRadarTexture(frame);
        }

        void SyncInfoPanel(PresentationFrame frame, DataManager data, HudModel model)
        {
            Color team = model.PlayerId == 0 ? AlliedBlue : SovietRed;
            if (_infoAccent.color != team) { _infoAccent.color = team; DirtyWriteCount++; }

            string title;
            string body;
            int selCount = _uiState != null ? _uiState.SelectedIds.Count : 0;
            if (selCount > 1 && frame != null && data != null)
            {
                float totalHp = 0f, totalMax = 0f;
                var counts = new Dictionary<string, int>();
                for (int i = 0; i < frame.Units.Count; i++)
                {
                    var u = frame.Units[i];
                    if (!_uiState.SelectedIds.Contains(u.Id)) continue;
                    totalHp += u.Hp;
                    totalMax += u.MaxHp;
                    string uname = data.Unit(u.DefId).DisplayName;
                    counts[uname] = counts.TryGetValue(uname, out var c) ? c + 1 : 1;
                }
                _sb.Clear();
                foreach (var kv in counts)
                {
                    if (_sb.Length > 0) _sb.Append("  ");
                    _sb.Append(kv.Key).Append("×").Append(kv.Value);
                }
                title = Loc.Get("info.squad_title", selCount);
                body = $"{_sb} · {Loc.Get("info.squad_hint", $"{totalHp:0}", $"{totalMax:0}")}";
            }
            else
            {
                bool paused = _uiState != null && _uiState.IsPaused;
                bool aiAssist = _uiState != null && _uiState.AiAssist;
                string modeTag = Loc.Get(paused ? "info.mode.paused" : aiAssist ? "info.mode.ai" : "info.mode.manual");
                title = Loc.Get(model.PlayerId == 0 ? "info.hq_blue" : "info.hq_red", modeTag);
                body = Loc.Get("info.default_hint");
                if (frame != null && data != null && _uiState != null && _uiState.SelectedId >= 0)
                {
                    for (int i = 0; i < frame.Units.Count; i++)
                    {
                        var u = frame.Units[i];
                        if (u.Id != _uiState.SelectedId) continue;
                        var def = data.Unit(u.DefId);
                        string st = u.DefId == "miner"
                            ? Loc.Get(u.State == UnitState.Mining ? "info.unit_state.mining" : u.State == UnitState.ReturnToRefinery ? "info.unit_state.returning" : "info.unit_state.to_ore")
                            : Loc.Get(u.TargetUnitId >= 0 ? "info.unit_state.engaging" : u.Velocity.sqrMagnitude > 0.1f ? "info.unit_state.moving" : "info.unit_state.idle");
                        title = $"{def.DisplayName} #{u.Id} [{st}]";
                        body = Loc.Get("info.unit_stats", $"{u.Hp:0}", $"{u.MaxHp:0}", $"{def.damage:0}", $"{def.range:0}");
                        break;
                    }
                }
            }

            SetTextIfChanged(_infoTitle, ref _cInfoTitle, title);
            SetTextIfChanged(_infoBody, ref _cInfoBody, body);
            string hkKey = InputBindingConfig.Active.Preset == KeyPreset.ClassicRa2
                ? "info.hotkey_bar.ra2"
                : "info.hotkey_bar.modern";
            SetTextIfChanged(_infoHotkeys, ref _cInfoHotkeys, Loc.Get(hkKey));
        }

        void SyncTargetingBanner(DataManager data)
        {
            string msg = string.Empty;
            Color col = CyanGlow;
            if (_uiState != null && data != null)
            {
                if (!string.IsNullOrEmpty(_uiState.PendingBuildId) && data.Units.TryGetValue(_uiState.PendingBuildId, out var pb))
                {
                    msg = Loc.Get("banner.build_place", pb.DisplayName);
                    col = CyanGlow;
                }
                else if (!string.IsNullOrEmpty(_uiState.PendingCardId) && data.Cards.TryGetValue(_uiState.PendingCardId, out var pc))
                {
                    msg = Loc.Get("banner.card_target", pc.DisplayName);
                    col = BrightGold;
                }
                else if (_uiState.PendingAttackMove)
                {
                    msg = Loc.Get("banner.attack_move");
                    col = SovietRed;
                }
            }

            bool show = !string.IsNullOrEmpty(msg);
            if (_bannerRoot.gameObject.activeSelf != show)
            {
                _bannerRoot.gameObject.SetActive(show);
                DirtyWriteCount++;
            }
            if (show)
            {
                SetTextIfChanged(_bannerText, ref _cBanner, msg);
                if (_bannerText.color != col) { _bannerText.color = col; DirtyWriteCount++; }
            }
        }

        void SyncNotices()
        {
            int count = _uiState != null ? _uiState.Notices.Count : 0;
            bool show = count > 0;
            if (_noticeRoot.gameObject.activeSelf != show)
            {
                _noticeRoot.gameObject.SetActive(show);
                DirtyWriteCount++;
            }
            if (!show) return;
            for (int i = 0; i < HudUiState.MaxNotices; i++)
            {
                string line = i < count ? _uiState.Notices[i] : string.Empty;
                SetTextIfChanged(_noticeLines[i], ref _cNotices[i], line);
            }
        }

        void SyncSemiStaticControls(PresentationFrame frame)
        {
            _btnHomeTxt.text = Loc.Get("hud.btn.home");
            _btnBunkerTxt.text = Loc.Get("hud.btn.bunker");
            _btnLobbyTxt.text = Loc.Get("hud.btn.lobby");
            for (int i = 0; i < 4; i++)
                _tabTexts[i].text = Loc.Get(TabLocKeys[i]);

            bool showCtrl = _uiState != null && _uiState.CanControlMatch && Screen.width >= 760;
            if (_controlsRootGo.activeSelf != showCtrl)
                _controlsRootGo.SetActive(showCtrl);
            if (!showCtrl) return;

            _ctrlPauseTxt.text = Loc.Get(_uiState.IsPaused ? "hud.ctrl.resume" : "hud.ctrl.pause");
            _ctrlAiTxt.text = Loc.Get(_uiState.AiAssist ? "hud.ctrl.ai_assist" : "hud.ctrl.manual");
            _ctrlSoundTxt.text = Loc.Get(_uiState.SoundEnabled ? "hud.ctrl.sound_on" : "hud.ctrl.muted");
            var cw = MapWeatherCatalog.GetWeather(_uiState.ActiveWeatherId);
            string cwShort = Loc.GetOr($"weather.{cw.Id}.short", cw.ShortLabel);
            _ctrlWeatherTxt.text = Loc.Get("hud.ctrl.weather", cwShort);
            _ctrlCbTxt.text = Loc.Get(ColorblindMode ? "hud.ctrl.symbols_on" : "hud.ctrl.symbols_off");
            _ctrlLangTxt.text = Loc.Get("hud.lang.switch");
            _ctrlRestartTxt.text = Loc.Get("hud.ctrl.restart");

            float[] speeds = { 1f, 2f, 4f };
            for (int i = 0; i < 3; i++)
            {
                bool active = Mathf.Abs(_uiState.SimSpeed - speeds[i]) < 0.25f;
                _ctrlSpeedBgs[i].color = active ? BlueTabActive : SteelPlate;
            }
            _ctrlPauseBtn.GetComponent<Image>().color = _uiState.IsPaused ? SovietRed : SteelPlate;
            _ctrlAiBtn.GetComponent<Image>().color = _uiState.AiAssist ? BlueTabActive : SteelPlate;
            _ctrlSoundBtn.GetComponent<Image>().color = _uiState.SoundEnabled ? BlueTabActive : SteelPlate;
        }

        void RefreshTabButtonVisuals()
        {
            for (int i = 0; i < 4; i++)
            {
                bool active = (int)ActiveTab == i;
                if (_tabBgs[i] != null) _tabBgs[i].color = active ? BlueTabActive : BlueTab;
            }
        }

        void SyncBuildGrid(PresentationFrame frame, DataManager data, HudModel model)
        {
            if (data == null || !data.IsLoaded) return;

            bool tabChanged = _lastSyncedTab != ActiveTab;
            _lastSyncedTab = ActiveTab;

            string[] keys = ActiveTab switch
            {
                HudTab.Defense => DefenseSlotKeys,
                HudTab.Tactical => new[] { TacticalCardIds[0], TacticalCardIds[1], TacticalCardIds[2], TacticalCardIds[3], "bunker", "hq" },
                HudTab.Intel => new[] { IntelCardIds[0], IntelCardIds[1], IntelCardIds[2], IntelCardIds[3], "bunker", "hq" },
                _ => ProductionSlotKeys
            };

            bool hasCap = frame == null || frame.UnitCap <= 0 || model.AliveUnits < frame.UnitCap;
            int credits = model.EffectiveDisplayCredits;
            int tp = model.TacticalPoints;
            int owner = frame != null ? frame.PlayerId : 0;

            for (int i = 0; i < 6; i++)
            {
                var slot = _buildSlots[i];
                string itemKey = keys[i];
                bool isCard = data.Cards.ContainsKey(itemKey);
                bool isUnit = data.Units.ContainsKey(itemKey);

                string hotkey = GetSlotHotkey(itemKey);
                string title = itemKey;
                string price = "";
                string timeLabel = "";
                bool enabled = true;
                bool armed = false;
                string iconKey = isUnit ? itemKey : "hq";

                if (isUnit)
                {
                    var u = data.Unit(itemKey);
                    title = itemKey == "hq" ? Loc.Get("hud.card.locate_hq") : u.DisplayName;
                    if (itemKey == "hq")
                    {
                        price = "HOME";
                        timeLabel = "";
                        enabled = true;
                    }
                    else
                    {
                        int unitPrice = itemKey == "bunker" ? u.cost : GameWorld.GetFactionUnitCost(model.LocalFactionId, u, data);
                        price = $"${unitPrice}";
                        timeLabel = u.buildTime > 0f ? $"{u.buildTime:0}s" : "";
                        bool isBuilding = itemKey == "bunker";
                        armed = isBuilding && _uiState != null && _uiState.PendingBuildId == itemKey;
                        enabled = (frame == null || !frame.IsOver) && (isBuilding ? (credits >= unitPrice || armed) : (hasCap && credits >= unitPrice));
                    }
                }
                else if (isCard)
                {
                    var c = data.Card(itemKey);
                    title = c.DisplayName;
                    price = $"TP {c.cost}";
                    timeLabel = c.effectDuration > 0f ? $"{c.effectDuration:0}s" : "";
                    armed = _uiState != null && _uiState.PendingCardId == itemKey;
                    enabled = (frame == null || !frame.IsOver) && tp >= c.cost;
                }

                if (tabChanged || !string.Equals(slot.LastItemKey, itemKey, StringComparison.Ordinal) || slot.LastOwner != owner)
                {
                    slot.LastItemKey = itemKey;
                    slot.LastOwner = owner;
                    slot.Cameo.texture = _atlas.GetCameo(owner, iconKey);
                    DirtyWriteCount++;
                }

                SetTextIfChanged(slot.Hotkey, ref slot.LastHotkey, hotkey);
                SetTextIfChanged(slot.Title, ref slot.LastTitle, title);
                SetTextIfChanged(slot.Price, ref slot.LastPrice, price);
                SetTextIfChanged(slot.BuildTime, ref slot.LastTime, timeLabel);

                int qCount = isUnit ? model.GetQueueCount(itemKey) : 0;
                float prog = isUnit ? model.GetHeadProgress01(itemKey) : 0f;
                string qStr = qCount > 0 ? $"×{qCount}" : "";
                SetTextIfChanged(slot.QueueBadge, ref slot.LastQueue, qStr);

                if (Mathf.Abs(slot.LastProgress - prog) > 0.01f)
                {
                    slot.LastProgress = prog;
                    slot.ProgressFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(prog), 0f);
                    slot.ProgressFill.rectTransform.offsetMin = new Vector2(2f, 23f);
                    slot.ProgressFill.rectTransform.offsetMax = new Vector2(-2f, 29f);
                    DirtyWriteCount++;
                }

                bool showCancel = qCount > 0 || armed;
                if (slot.LastCancelVisible != showCancel)
                {
                    slot.LastCancelVisible = showCancel;
                    slot.CancelBtn.gameObject.SetActive(showCancel);
                    DirtyWriteCount++;
                }

                if (slot.LastEnabled != enabled || slot.LastArmed != armed)
                {
                    slot.LastEnabled = enabled;
                    slot.LastArmed = armed;
                    slot.Cameo.color = !enabled ? new Color(0.42f, 0.46f, 0.52f, 1f) : Color.white;
                    slot.Border.color = armed ? CyanGlow : (enabled ? BevelHi : NavyRecess);
                    slot.GlowOverlay.color = armed ? new Color(0.32f, 0.94f, 0.91f, 0.16f) : new Color(0f, 0f, 0f, 0f);
                    DirtyWriteCount++;
                }
            }

            // 同步底部 2×2 战术与黑市条
            for (int i = 0; i < 4; i++)
            {
                SyncMiniCard(_tacStrip[i], data, TacticalCardIds[i], frame, tp);
                SyncMiniCard(_intelStrip[i], data, IntelCardIds[i], frame, tp);
            }
        }

        void SyncMiniCard(MiniStripBtn strip, DataManager data, string cardId, PresentationFrame frame, int tp)
        {
            if (strip == null || !data.Cards.TryGetValue(cardId, out var c)) return;
            string shortText = $"{Loc.GetOr($"card.{cardId}.short", c.DisplayName)} {c.cost}";
            bool canCast = (frame == null || !frame.IsOver) && tp >= c.cost;
            bool armed = _uiState != null && _uiState.PendingCardId == cardId;
            bool activeIntel = frame != null && frame.ActiveIntelCardId == cardId && frame.ActiveIntelExpiresAt > frame.Time;
            Color bg = armed ? SovietRed : activeIntel ? BlueTabActive : canCast ? BlueTab : SteelPlate;

            SetTextIfChanged(strip.Label, ref strip.LastText, shortText);
            if (strip.LastColor != bg)
            {
                strip.LastColor = bg;
                strip.Bg.color = bg;
                DirtyWriteCount++;
            }
        }

        void SyncOverlayModals(PresentationFrame frame, DataManager data, HudModel model)
        {
            bool showLobby = _uiState != null && _uiState.ShowLobby;
            if (_lobbyModalGo.activeSelf != showLobby) _lobbyModalGo.SetActive(showLobby);

            if (showLobby)
            {
                if (_factionBtns.Count == 0 && data != null && data.Factions.Count > 0)
                    RebuildLobbyFactions(_lobbyPanelRt, _lobbyFactionsY, data);
                _lobbyHeaderTxt.text = Loc.Get("lobby.header");
                _lobbySubtitleTxt.text = string.IsNullOrEmpty(_uiState.LobbyStatusText) ? Loc.Get("lobby.subtitle") : _uiState.LobbyStatusText;
                _lobbyLangTxt.text = Loc.Get("hud.lang.switch");
                _lobbyCbTxt.text = Loc.Get(ColorblindMode ? "lobby.cb_on" : "lobby.cb_off");

                for (int i = 0; i < 3; i++)
                {
                    _modeBgs[i].color = _lobbyModeChoice == i ? BlueTabActive : SteelPlate;
                    _diffBgs[i].color = (int)SelectedDifficulty == i ? BlueTabActive : SteelPlate;
                }

                var maps = MapWeatherCatalog.Maps;
                for (int i = 0; i < _mapBtns.Length && i < maps.Length; i++)
                {
                    var mp = maps[i];
                    var dw = MapWeatherCatalog.GetWeather(mp.DefaultWeatherId);
                    var txt = _mapBtns[i].GetComponentInChildren<Text>();
                    if (txt != null)
                        txt.text = $"{Loc.GetOr($"map.{mp.MapId}.short", mp.ShortLabel)}·{Loc.GetOr($"weather.{dw.Id}.short", dw.ShortLabel)}";
                    _mapBgs[i].color = _uiState.ActiveMapId == mp.MapId ? BlueTabActive : SteelPlate;
                }
                var curMap = MapWeatherCatalog.GetMap(_uiState.ActiveMapId);
                _lobbyMapNameTxt.text = Loc.Get("lobby.current_scene", Loc.GetOr($"map.{curMap.MapId}.name", curMap.DisplayName));

                for (int i = 0; i < _factionBtns.Count; i++)
                {
                    var fb = _factionBtns[i];
                    if (data != null && data.Factions.TryGetValue(fb.FactionId, out var fd))
                        fb.Label.text = $"{fd.DisplayName} ({fd.archetype})";
                    fb.Bg.color = _lobbyFactionDraft == fb.FactionId ? BlueTabActive : SteelPlate;
                }
                if (data != null && data.Factions.TryGetValue(_lobbyFactionDraft, out var chosen))
                    _lobbyPassiveTxt.text = Loc.Get("lobby.passive", chosen.DisplayPassive);

                _lobbyCadenceTxt.text = Loc.Get(_lobbyHuman10HzDraft ? "lobby.cadence.human10hz" : "lobby.cadence.ai_assist");
                _lobbyEdgeTxt.text = Loc.Get(InputBindingConfig.Active.EdgeScrollEnabled ? "lobby.edge_on" : "lobby.edge_off");
                float mVol = AudioService.Instance != null ? AudioService.Instance.GetVolume(AudioBus.Master) : 0.85f;
                _lobbySfxVolTxt.text = Loc.Get("lobby.master_volume", Mathf.RoundToInt(mVol * 100f));
                _lobbyPresetTxt.text = Loc.Get(InputBindingConfig.Active.Preset == KeyPreset.ClassicRa2
                    ? "keybind.preset.ra2"
                    : "keybind.preset.modern");
                _lobbyKeybindBtnTxt.text = Loc.Get("keybind.btn.open");
                _lobbyStartTxt.text = Loc.Get(_lobbyModeChoice == 0 ? "lobby.btn.start_solo" : "lobby.btn.connect_ready");
            }

            if (_keybindModalGo != null && _keybindModalGo.activeSelf)
            {
                var cfg = InputBindingConfig.Active;
                _keybindHeaderTxt.text = Loc.Get("keybind.header");
                _keybindHintTxt.text = Loc.Get("keybind.hint");
                _keybindPresetTxt.text = Loc.Get(cfg.Preset == KeyPreset.ClassicRa2
                    ? "keybind.preset.ra2"
                    : "keybind.preset.modern");
                _keybindResetTxt.text = Loc.Get("keybind.btn.reset");
                _keybindCloseTxt.text = Loc.Get("keybind.btn.close");

                for (int i = 0; i < CustomizableActions.Length; i++)
                {
                    var act = CustomizableActions[i];
                    _keybindLabels[i].text = Loc.Get($"keybind.act.{act}");
                    bool waiting = _rebindingAction.HasValue && _rebindingAction.Value == act;
                    string keyStr = waiting
                        ? Loc.Get("keybind.wait")
                        : InputBindingConfig.FormatKey(cfg.GetKey(act));
                    _keybindKeyTexts[i].text = string.IsNullOrEmpty(keyStr) ? Loc.Get("keybind.unset") : keyStr;
                    _keybindBtnBgs[i].color = waiting ? BrightGold : SteelPlate;
                }
            }

            bool isOver = !showLobby && frame != null && frame.IsOver;
            bool showResult = isOver && !_inspectField;
            bool showInspect = isOver && _inspectField;
            if (_resultModalGo.activeSelf != showResult) _resultModalGo.SetActive(showResult);
            if (_inspectBarGo.activeSelf != showInspect) _inspectBarGo.SetActive(showInspect);

            if (showResult)
            {
                _resultHeaderTxt.text = Loc.Get("result.header");
                _resultOutcomeTxt.text = HudRenderer.Result(frame.WinnerId, frame.PlayerId);
                string reasonKey = frame.EndReason switch
                {
                    "beacon_score" => "result.reason.beacon_score",
                    "beacon_draw" => "result.reason.beacon_draw",
                    "time_limit" => frame.WinnerId < 0 ? "result.reason.time_limit_draw" : "result.reason.time_limit",
                    "hq_destroyed" => "result.reason.hq_destroyed",
                    "hq_draw" => "result.reason.hq_draw",
                    _ => "result.reason.default"
                };
                _resultReasonTxt.text = $"{Loc.Get(reasonKey)}   ·   {model.TimeText}";
                _resultScoreTxt.text = Loc.Get("result.score_line", $"{frame.Score:0}", $"{frame.EnemyScore:0}");
                _resultBtnsGo.SetActive(_uiState != null && _uiState.CanControlMatch);
            }
        }

        // --------------------- Radar Texture Renderer ---------------------

        void EnsureRadarTexture()
        {
            if (_radarTex != null) return;
            _radarTex = new Texture2D(RadarRes, RadarRes, TextureFormat.RGBA32, false)
            {
                name = "GF_UguiRadar",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point,
                hideFlags = HideFlags.HideAndDontSave
            };
            _radarPixels = new Color32[RadarRes * RadarRes];
            FillRadarBackground();
            _radarTex.SetPixels32(_radarPixels);
            _radarTex.Apply(false, false);
        }

        void UpdateRadarSweepVisual()
        {
            if (_radarSweepLine == null || RadarRectTransform == null) return;
            float phase = Mathf.Repeat(Time.unscaledTime * 0.36f, 1f);
            float h = RadarRectTransform.rect.height;
            _radarSweepLine.anchoredPosition = new Vector2(0f, -phase * h);
        }

        void SyncRadarTexture(PresentationFrame frame)
        {
            if (frame == null || _radarTex == null) return;
            var cam = Camera.main;
            float camX = cam ? cam.transform.position.x : 0f;
            float camZ = cam ? cam.transform.position.z : 0f;
            int selCount = _uiState != null ? _uiState.SelectedIds.Count : 0;

            if (_lastRadarTick == frame.Tick
                && _lastRadarSelectedCount == selCount
                && _lastRadarColorblind == ColorblindMode
                && Mathf.Abs(_lastRadarCamX - camX) < 1f
                && Mathf.Abs(_lastRadarCamZ - camZ) < 1f)
            {
                return;
            }

            _lastRadarTick = frame.Tick;
            _lastRadarSelectedCount = selCount;
            _lastRadarColorblind = ColorblindMode;
            _lastRadarCamX = camX;
            _lastRadarCamZ = camZ;

            FillRadarBackground();

            // 1. 地形障碍
            Color32 obsCol = new Color32(42, 88, 118, 255);
            for (int i = 0; i < MapBuilder.Obstacles.Length; i++)
            {
                var (cPos, sz) = MapBuilder.Obstacles[i];
                Vector2Int tl = WorldToRadarPx(new Vector2(cPos.x - sz.x * 0.5f, cPos.y + sz.y * 0.5f));
                Vector2Int br = WorldToRadarPx(new Vector2(cPos.x + sz.x * 0.5f, cPos.y - sz.y * 0.5f));
                DrawRadarRect(Mathf.Min(tl.x, br.x), Mathf.Min(tl.y, br.y), Mathf.Max(2, Mathf.Abs(br.x - tl.x)), Mathf.Max(2, Mathf.Abs(br.y - tl.y)), obsCol);
            }

            // 2. 据点与油井（含色盲友好形状：菱形信标 / 三角油井）
            for (int i = 0; i < frame.Points.Count; i++)
            {
                var p = frame.Points[i];
                Vector2Int px = WorldToRadarPx(p.Position);
                Color32 c = p.ContestedBy >= 0 ? (Color32)BrightGold
                          : p.OwnerId == frame.PlayerId ? (Color32)AlliedBlue
                          : p.OwnerId >= 0 ? (Color32)SovietRed
                          : (Color32)BrightGold;
                if (p.Kind == StructureKind.Beacon)
                    DrawRadarDiamond(px.x, px.y, 3, c);
                else if (p.Kind == StructureKind.OilRig)
                    DrawRadarTriangle(px.x, px.y, 3, c);
                else
                    DrawRadarRect(px.x - 1, px.y - 1, 3, 3, c);
            }

            // 3. 单位与建筑（色盲模式下：己方=实心方/圆，敌方=菱形/三角，清晰形状区分）
            for (int i = 0; i < frame.Units.Count; i++)
            {
                var u = frame.Units[i];
                Vector2Int px = WorldToRadarPx(u.Position);
                bool isAlly = u.OwnerId == frame.PlayerId;
                Color32 teamCol = isAlly ? (Color32)AlliedBlue : (Color32)SovietRed;
                if (u.DefId == "hq")
                {
                    DrawRadarRect(px.x - 3, px.y - 3, 7, 7, teamCol);
                    DrawRadarRect(px.x - 1, px.y - 1, 3, 3, BrightGold);
                }
                else if (isAlly)
                {
                    bool sel = _uiState != null && _uiState.SelectedIds.Contains(u.Id);
                    if (sel) DrawRadarRect(px.x - 2, px.y - 2, 5, 5, CrispWhite);
                    DrawRadarRect(px.x - 1, px.y - 1, 3, 3, teamCol);
                }
                else
                {
                    if (ColorblindMode) DrawRadarDiamond(px.x, px.y, 2, teamCol);
                    else DrawRadarRect(px.x - 1, px.y - 1, 3, 3, teamCol);
                }
            }

            // 4. 情报探测闪点
            if (frame.IntelBlips != null)
            {
                Color32 blipCol = frame.ActiveIntelIsFake ? new Color32(255, 92, 64, 255) : new Color32(255, 224, 64, 255);
                for (int i = 0; i < frame.IntelBlips.Count; i++)
                {
                    Vector2Int bp = WorldToRadarPx(frame.IntelBlips[i].Position);
                    DrawRadarTriangle(bp.x, bp.y, 2, blipCol);
                }
            }

            // 5. 当前相机白色视口矩形框
            if (cam != null)
            {
                var ground = new Plane(Vector3.up, Vector3.zero);
                var corners = new Vector2Int[4];
                int hits = 0;
                for (int i = 0; i < 4; i++)
                {
                    var ray = cam.ViewportPointToRay(new Vector3(i == 1 || i == 2 ? 1f : 0f, i >= 2 ? 1f : 0f));
                    if (ground.Raycast(ray, out float distance))
                    {
                        var hit = ray.GetPoint(distance);
                        corners[i] = WorldToRadarPx(new Vector2(hit.x, hit.z));
                        hits++;
                    }
                }
                if (hits == 4)
                {
                    Color32 camCol = CrispWhite;
                    for (int i = 0; i < 4; i++)
                    {
                        var a = corners[i];
                        var b = corners[(i + 1) % 4];
                        DrawRadarLine(a.x, a.y, b.x, b.y, camCol);
                    }
                }
            }

            _radarTex.SetPixels32(_radarPixels);
            _radarTex.Apply(false, false);
        }

        void DrawRadarLine(int x0, int y0, int x1, int y1, Color32 col)
        {
            int dx = Mathf.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Mathf.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                if (x0 >= 0 && x0 < RadarRes && y0 >= 0 && y0 < RadarRes)
                    _radarPixels[y0 * RadarRes + x0] = col;
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        void FillRadarBackground()
        {
            Color32 bg = new Color32(10, 26, 46, 255);
            Color32 grid = new Color32(28, 62, 94, 255);
            for (int y = 0; y < RadarRes; y++)
            {
                bool gy = (y % 21 == 0) && y > 0 && y < RadarRes - 1;
                for (int x = 0; x < RadarRes; x++)
                {
                    bool gx = (x % 21 == 0) && x > 0 && x < RadarRes - 1;
                    _radarPixels[y * RadarRes + x] = (gx || gy) ? grid : bg;
                }
            }
        }

        static Vector2Int WorldToRadarPx(Vector2 worldPos)
        {
            float nx = Mathf.Clamp01((worldPos.x + MapBuilder.Half) / (2f * MapBuilder.Half));
            float ny = Mathf.Clamp01((worldPos.y + MapBuilder.Half) / (2f * MapBuilder.Half));
            return new Vector2Int(
                Mathf.Clamp(Mathf.RoundToInt(nx * (RadarRes - 1)), 0, RadarRes - 1),
                Mathf.Clamp(Mathf.RoundToInt(ny * (RadarRes - 1)), 0, RadarRes - 1));
        }

        void DrawRadarRect(int x0, int y0, int w, int h, Color32 col)
        {
            for (int y = y0; y < y0 + h; y++)
            {
                if (y < 0 || y >= RadarRes) continue;
                for (int x = x0; x < x0 + w; x++)
                {
                    if (x < 0 || x >= RadarRes) continue;
                    _radarPixels[y * RadarRes + x] = col;
                }
            }
        }

        void DrawRadarDiamond(int cx, int cy, int r, Color32 col)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= RadarRes) continue;
                int span = r - Mathf.Abs(dy);
                for (int dx = -span; dx <= span; dx++)
                {
                    int x = cx + dx;
                    if (x >= 0 && x < RadarRes) _radarPixels[y * RadarRes + x] = col;
                }
            }
        }

        void DrawRadarTriangle(int cx, int cy, int r, Color32 col)
        {
            for (int dy = -r; dy <= r; dy++)
            {
                int y = cy + dy;
                if (y < 0 || y >= RadarRes) continue;
                int span = Mathf.Max(0, (r - dy) / 2);
                for (int dx = -span; dx <= span; dx++)
                {
                    int x = cx + dx;
                    if (x >= 0 && x < RadarRes) _radarPixels[y * RadarRes + x] = col;
                }
            }
        }

        // --------------------- Interaction Handlers ---------------------

        void OnBuildSlotClicked(int index)
        {
            if (index < 0 || index >= _buildSlots.Length) return;
            string itemKey = _buildSlots[index].LastItemKey;
            var frame = _uiState?.Frame;
            var data = DataManager.Instance;
            if (string.IsNullOrEmpty(itemKey) || data == null) return;

            if (itemKey == "hq")
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                _cameraProvider?.Invoke()?.Home();
                return;
            }

            if (data.Cards.ContainsKey(itemKey))
            {
                if (IntelCardIdsListContains(itemKey)) OnMiniIntelClick(itemKey);
                else OnMiniCardClick(itemKey);
                return;
            }

            if (frame == null || frame.IsOver || _model == null) return;
            var def = data.Unit(itemKey);
            if (itemKey == "bunker")
            {
                AudioService.Instance?.PlayUi("sfx_ui_click");
                if (_uiState.EffectiveCredits(frame) >= def.cost || _uiState.PendingBuildId == "bunker")
                {
                    _uiState.NotifyHumanInput?.Invoke();
                    _uiState.PendingCardId = null;
                    _uiState.PendingBuildId = _uiState.PendingBuildId == "bunker" ? null : "bunker";
                    _model.TouchRevision();
                }
                return;
            }

            int unitPrice = GameWorld.GetFactionUnitCost(_model.LocalFactionId, def, data);
            if (_model.EffectiveDisplayCredits < unitPrice) return;
            if (frame.UnitCap > 0 && _model.AliveUnits + _model.BuildQueue.Count >= frame.UnitCap) return;

            AudioService.Instance?.PlayUi("sfx_ui_click");
            _uiState.NotifyHumanInput?.Invoke();

            bool alreadyQueued = _model.GetQueueCount(itemKey) > 0;
            if (!alreadyQueued)
            {
                // 首个点击即时派发 Train，确保输入延迟探针与 capture.py 零中断
                var p = MapBuilder.PlayerSpawn(frame.PlayerId);
                _uiState.Submit?.Invoke(new PlayerCommand
                {
                    Kind = CommandKind.Train,
                    PlayerId = frame.PlayerId,
                    StrA = itemKey,
                    X = p.x,
                    Y = p.y
                });
                _model.EnqueueBuildOrder(itemKey, unitPrice, def.buildTime, alreadyDispatched: true);
            }
            else
            {
                _model.EnqueueBuildOrder(itemKey, unitPrice, def.buildTime, alreadyDispatched: false);
            }
        }

        static bool IntelCardIdsListContains(string cid)
        {
            for (int i = 0; i < IntelCardIds.Length; i++)
                if (IntelCardIds[i] == cid) return true;
            return false;
        }

        void OnMiniCardClick(string cid)
        {
            var data = DataManager.Instance;
            var frame = _uiState?.Frame;
            if (data == null || frame == null || frame.IsOver) return;
            if (!data.Cards.TryGetValue(cid, out var card)) return;
            if (frame.TacticalPoints < card.cost) return;

            AudioService.Instance?.PlayUi("sfx_ui_click");
            _uiState.NotifyHumanInput?.Invoke();
            _uiState.PendingBuildId = null;
            if (cid == "tea_time")
            {
                var anchor = FindFriendlyCenter(frame);
                _uiState.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Card, PlayerId = frame.PlayerId, StrA = cid, X = anchor.x, Y = anchor.y });
                _uiState.PushNotice(Loc.Get("notice.card_cast", card.DisplayName));
                _uiState.PendingCardId = null;
            }
            else
            {
                _uiState.PendingCardId = _uiState.PendingCardId == cid ? null : cid;
            }
            _model?.TouchRevision();
        }

        void OnMiniIntelClick(string cid)
        {
            var data = DataManager.Instance;
            var frame = _uiState?.Frame;
            if (data == null || frame == null || frame.IsOver) return;
            if (!data.Cards.TryGetValue(cid, out var card)) return;
            if (frame.TacticalPoints < card.cost) return;

            AudioService.Instance?.PlayUi("sfx_ui_click");
            _uiState.NotifyHumanInput?.Invoke();
            _uiState.PendingBuildId = null;
            if (cid == "emergency_repair")
            {
                _uiState.PendingCardId = _uiState.PendingCardId == cid ? null : cid;
            }
            else
            {
                _uiState.PendingCardId = null;
                _uiState.Submit?.Invoke(new PlayerCommand { Kind = CommandKind.Card, PlayerId = frame.PlayerId, StrA = cid, X = 0f, Y = 0f });
            }
            _model?.TouchRevision();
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

        void UpdateMarqueeAndRadial()
        {
            if (_marqueeGo != null && _marqueeRect != null)
            {
                bool active = PlayerController.MarqueeActive && Screen.width > 0 && Screen.height > 0;
                if (_marqueeGo.activeSelf != active) _marqueeGo.SetActive(active);
                if (active)
                {
                    Rect r = PlayerController.MarqueeScreenRect;
                    float sx = RefWidth / Screen.width;
                    float sy = RefHeight / Screen.height;
                    _marqueeRect.anchoredPosition = new Vector2(r.x * sx, r.y * sy);
                    _marqueeRect.sizeDelta = new Vector2(r.width * sx, r.height * sy);
                }
            }

            if (_radialGo != null)
            {
                var pc = FindObjectOfType<PlayerController>();
                bool showRad = pc != null && pc.GamepadRadialOpen;
                if (_radialGo.activeSelf != showRad) _radialGo.SetActive(showRad);
                if (showRad)
                {
                    for (int i = 0; i < 8; i++)
                        _radialBgs[i].color = pc.GamepadRadialIndex == i ? BlueTabActive : BlueTab;
                }
            }
        }

        // --------------------- Helpers ---------------------

        string GetSlotHotkey(string itemKey)
        {
            var cfg = InputBindingConfig.Active;
            return itemKey switch
            {
                "rifle" => InputBindingConfig.FormatKey(cfg.GetKey(InputActionId.TrainRifle)),
                "tank" => InputBindingConfig.FormatKey(cfg.GetKey(InputActionId.TrainTank)),
                "sniper" => InputBindingConfig.FormatKey(cfg.GetKey(InputActionId.TrainSniper)),
                "miner" => InputBindingConfig.FormatKey(cfg.GetKey(InputActionId.TrainMiner)),
                "bunker" => InputBindingConfig.FormatKey(cfg.GetKey(InputActionId.BuildBunker)),
                "hq" => InputBindingConfig.FormatKey(cfg.GetKey(InputActionId.CameraHome)),
                _ => ""
            };
        }

        void SetTextIfChanged(Text label, ref string cache, string value)
        {
            string clean = value ?? string.Empty;
            if (string.Equals(cache, clean, StringComparison.Ordinal)) return;
            cache = clean;
            label.text = clean;
            DirtyWriteCount++;
        }

        Font LoadUiFont()
        {
            var f = Resources.Load<Font>("NotoSansSC-Regular");
            if (f != null) return f;
            try { f = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); } catch { }
            if (f == null) try { f = Resources.GetBuiltinResource<Font>("Arial.ttf"); } catch { }
            return f;
        }

        void EnsureEventSystem()
        {
            if (!Application.isPlaying) return;
            if (EventSystem.current != null || FindObjectOfType<EventSystem>() != null) return;
            var esGo = new GameObject("EventSystem");
            esGo.transform.SetParent(transform, false);
            esGo.AddComponent<EventSystem>();
            esGo.AddComponent<StandaloneInputModule>();
        }

        static RectTransform CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        static RectTransform CreateStretchRect(string name, Transform parent, float l, float t, float r, float b)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(l, b);
            rt.offsetMax = new Vector2(-r, -t);
            return rt;
        }

        static RectTransform CreateTopAnchoredRect(string name, Transform parent, float left, float top, float right, float height)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(left, -(top + height));
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        static RectTransform CreateVerticalBand(string name, Transform parent, float left, float width, float top, float bottom)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 0.5f);
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(left + width, -top);
            return rt;
        }

        static RectTransform CreateBottomBand(string name, Transform parent, float left, float width, float bottom, float height)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = new Vector2(left, bottom);
            rt.sizeDelta = new Vector2(width, height);
            return rt;
        }

        Image AddSolidImage(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 pos, Vector2 size, Color col, bool raycast)
        {
            var rt = CreateRect(name, parent, aMin, aMax, new Vector2(0.5f, 1f), pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = raycast;
            return img;
        }

        Image AddBevelPanel(RectTransform rt, Color fill, Color topLeft, Color bottomRight, float border, bool raycast, bool withBrushedSteel)
        {
            var bg = rt.gameObject.AddComponent<Image>();
            bg.color = fill;
            bg.raycastTarget = raycast;

            if (withBrushedSteel && _atlas != null)
            {
                var texGo = new GameObject("BrushedOverlay");
                texGo.transform.SetParent(rt, false);
                var texRt = texGo.AddComponent<RectTransform>();
                texRt.anchorMin = Vector2.zero;
                texRt.anchorMax = Vector2.one;
                texRt.offsetMin = new Vector2(border, border);
                texRt.offsetMax = new Vector2(-border, -border);
                var raw = texGo.AddComponent<RawImage>();
                raw.texture = _atlas.GetBrushedSteel();
                raw.color = new Color(0.88f, 0.94f, 1f, 0.22f);
                raw.raycastTarget = false;
            }

            CreateEdge("TopEdge", rt, new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, -border), topLeft, true);
            CreateEdge("LeftEdge", rt, new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(border, 0f), topLeft, false);
            CreateEdge("BottomEdge", rt, new Vector2(0f, 0f), new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, border), bottomRight, false);
            CreateEdge("RightEdge", rt, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-border, 0f), Vector2.zero, bottomRight, true);
            return bg;
        }

        static void CreateEdge(string name, Transform parent, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color col, bool anchorTopRight)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            if (anchorTopRight)
            {
                rt.offsetMin = oMax.y < 0 ? new Vector2(0f, oMax.y) : oMin;
                rt.offsetMax = oMax.y < 0 ? Vector2.zero : oMax;
            }
            else
            {
                rt.offsetMin = oMin;
                rt.offsetMax = oMax;
            }
            var img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
        }

        Text CreateText(string name, Transform parent, int size, FontStyle style, Color col, TextAnchor align, float padX = 2f)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(padX, 0f);
            rt.offsetMax = new Vector2(-padX, 0f);
            return ConfigureText(go.AddComponent<Text>(), size, style, col, align);
        }

        Text CreateTextAt(string name, Transform parent, float x, float y, float w, float h, int size, FontStyle style, Color col, TextAnchor align)
        {
            var rt = CreateRect(name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x, -y), new Vector2(w, h));
            return ConfigureText(rt.gameObject.AddComponent<Text>(), size, style, col, align);
        }

        Text ConfigureText(Text txt, int size, FontStyle style, Color col, TextAnchor align)
        {
            if (_font != null) txt.font = _font;
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.color = col;
            txt.alignment = align;
            txt.horizontalOverflow = HorizontalWrapMode.Overflow;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            txt.supportRichText = false;
            txt.raycastTarget = false;

            var outline = txt.gameObject.AddComponent<Outline>();
            outline.effectColor = OutlineNavy;
            outline.effectDistance = new Vector2(1f, -1f);

            var shadow = txt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = TextShadowCol;
            shadow.effectDistance = new Vector2(1f, -1f);
            return txt;
        }

        Button CreateMetalButton(string name, Transform parent, float x, float y, float w, float h, Color accent, out Text label)
        {
            var rt = CreateRect(name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x, -y), new Vector2(w, h));
            var bg = AddBevelPanel(rt, SteelPlate, accent, BevelLo, 1.5f, raycast: true, withBrushedSteel: false);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            label = CreateText("Text", rt, 14, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);
            return btn;
        }

        Button CreateInlineCtrlBtn(Transform parent, string name, float x, float w, out Text label, Action onClick)
        {
            var btn = CreateMetalButton($"Ctrl_{name}", parent, x, 5f, w, 28f, BlueGlow, out label);
            btn.onClick.AddListener(() => onClick?.Invoke());
            return btn;
        }

        MiniStripBtn CreateMiniStripButton(string name, Transform parent, float x, float y, float w, float h, Action onClick)
        {
            var rt = CreateRect(name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x, -y), new Vector2(w, h));
            var bg = AddBevelPanel(rt, SteelPlate, BrightGold, BevelLo, 1f, raycast: true, withBrushedSteel: false);
            var btn = rt.gameObject.AddComponent<Button>();
            btn.targetGraphic = bg;
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText("Label", rt, 13, FontStyle.Bold, CrispWhite, TextAnchor.MiddleCenter);
            return new MiniStripBtn { Btn = btn, Bg = bg, Label = txt };
        }

        InputField CreateInputField(Transform parent, string name, float x, float y, float w, float h, string initial)
        {
            var rt = CreateRect(name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f),
                new Vector2(x, -y), new Vector2(w, h));
            var bg = AddBevelPanel(rt, NavyRecess, BlueRim, BlueRim, 1.5f, raycast: true, withBrushedSteel: false);
            var textComp = CreateText("InputText", rt, 15, FontStyle.Bold, CrispWhite, TextAnchor.MiddleLeft, 8f);
            textComp.supportRichText = false;
            var input = rt.gameObject.AddComponent<InputField>();
            input.targetGraphic = bg;
            input.textComponent = textComp;
            input.characterLimit = 32;
            input.text = initial;
            return input;
        }

        void OnDestroy()
        {
            if (_audioEventsBound)
            {
                _audioEventsBound = false;
                EventBus.Unsubscribe(_onUnitDiedSfx);
                EventBus.Unsubscribe(_onCapturedSfx);
                EventBus.Unsubscribe(_onCardSfx);
            }
            _atlas?.Dispose();
            _atlas = null;
            if (_radarTex != null)
            {
                if (Application.isPlaying) Destroy(_radarTex);
                else DestroyImmediate(_radarTex);
                _radarTex = null;
            }
        }

        sealed class RadarClickBridge : MonoBehaviour, IPointerDownHandler
        {
            public Action<Vector2> OnPointerDownAction;
            public void OnPointerDown(PointerEventData eventData) => OnPointerDownAction?.Invoke(eventData.position);
        }

        sealed class RightClickBridge : MonoBehaviour, IPointerClickHandler
        {
            public Action OnRightClick;
            public void OnPointerClick(PointerEventData eventData)
            {
                if (eventData.button == PointerEventData.InputButton.Right)
                    OnRightClick?.Invoke();
            }
        }
    }

    internal static class HudUiStateExtensions
    {
        public static int EffectiveCredits(this HudUiState state, PresentationFrame frame) =>
            frame != null ? frame.Resources : 0;
    }
}
