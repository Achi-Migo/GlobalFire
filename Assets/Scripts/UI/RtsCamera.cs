using GlobalFire.Presentation;
using UnityEngine;

namespace GlobalFire.UI
{
    /// <summary>正交战术桌；平移、缩放和小地图复用一个地面焦点。投影角度来自 <see cref="CameraProjection.Active"/>
    /// （classic_ra2 = 红警2式 2:1 斜视角 pitch 30°/yaw 45°；原创模式 = 旧 56° 近俯视），与 Blender 烘焙相机一致。</summary>
    [RequireComponent(typeof(Camera))]
    public class RtsCamera : MonoBehaviour
    {
        public float MoveSpeed = 310f;
        public float MinHeight = 56f, MaxHeight = 1250f, ZoomStep = 1.16f;
        public Vector2 Bounds = new(MapBuilder.Half, MapBuilder.Half);
        const float SlicePitch = 38f;
        const float MinPerspHalfView = 24f, MaxPerspHalfView = 480f;
        static CameraProjectionPreset Projection => CameraProjection.Active;
        static float Tilt => Projection.GroundTilt;
        static Quaternion Rotation => Projection.Rotation;
        static readonly Plane Ground = new(Vector3.up, Vector3.zero);
        Camera _cam;
        Vector2 _center, _dragOrigin;
        float _perspHalfView;
        bool _dragging, _focused, _overview;
        InputBindingConfig _inputConfig;
        Camera Cam => _cam ? _cam : (_cam = GetComponent<Camera>());

        public InputBindingConfig InputConfig
        {
            get => _inputConfig ?? InputBindingConfig.Active;
            set => _inputConfig = value;
        }

        public bool EdgeScrollEnabled
        {
            get => InputConfig.EdgeScrollEnabled;
            set => InputConfig.EdgeScrollEnabled = value;
        }

        public float PanSensitivity
        {
            get => InputConfig.CameraPanSensitivity;
            set => InputConfig.CameraPanSensitivity = Mathf.Clamp(value, 0.2f, 4f);
        }

        public Vector2 CurrentFocus => _center + Projection.GroundUp * HudLift;

        void Awake()
        {
            Arm(Cam);
        }

        static int Style => GlobalFire.Runtime.GameBootstrap.CaptureStyle;
        static float BaseSize => Style == 1 ? Projection.OrthoSizeHd : Projection.OrthoSize;
        static float DefaultPerspHalfView => Style == 4 ? 72f : Style == 3 ? 78f : 104f;
        static float ActivePerspPitch => Style == 4 ? SlicePitch : Style == 3 ? 42f : 52f;

        void Arm(Camera cam)
        {
            // Style >=2 switches to a perspective 2.5D table; 0/1 stay classic orthographic.
            if (Style >= 2)
            {
                cam.orthographic = false;
                cam.fieldOfView = Style >= 3 ? 30f : 34f;
                cam.nearClipPlane = 0.5f;
                cam.farClipPlane = 4200f;
                if (_perspHalfView <= 0.01f) _perspHalfView = DefaultPerspHalfView;
                return;
            }
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 3500f;
            if (cam.orthographicSize < 8f) cam.orthographicSize = BaseSize;
        }

        void Start()
        {
            if (!_focused) Home();
        }

        // Reserve room for the command bar below and the status strip above.
        float HudLift => Style == 4
            ? Mathf.Min(0.13f, 42f / Mathf.Max(1, Cam.pixelHeight)) * 2f * ActivePerspHalfView / Mathf.Sin(SlicePitch * Mathf.Deg2Rad)
            : Mathf.Min(0.13f, 42f / Mathf.Max(1, Cam.pixelHeight)) * 2f * Cam.orthographicSize / Tilt;

        float ActivePerspHalfView => _perspHalfView > 0.01f ? _perspHalfView : DefaultPerspHalfView;

        public void Home()
        {
            _overview = false;
            Arm(Cam);
            int player = BattleView.Frame?.PlayerId ?? 0;
            // Fit the 420 m deployment line on narrow displays as well as the HQ depth.
            if (Cam.orthographic)
                Cam.orthographicSize = Mathf.Max(BaseSize, (252f / Cam.aspect) * (BaseSize / 155f));
            else
                _perspHalfView = DefaultPerspHalfView;
            var hq = MapBuilder.PlayerHq(player);
            Focus(hq + new Vector2(44f, 86f) * (player == 0 ? 1f : -1f));
        }

        public void Focus(Vector2 point)
        {
            Arm(Cam);
            if (!Finite(point.x) || !Finite(point.y)) return;
            if (_overview)
            {
                if (Cam.orthographic) Cam.orthographicSize = Mathf.Max(155f, 252f / Cam.aspect);
                else _perspHalfView = DefaultPerspHalfView;
            }
            _focused = true;
            _dragging = _overview = false;
            _center = point - Projection.GroundUp * HudLift;
            Apply();
        }

        /// <summary>缩放视窗（正交与透视模式统一支持）。</summary>
        public void ZoomStepBy(float scrollDelta)
        {
            if (Mathf.Abs(scrollDelta) < 0.001f) return;
            Arm(Cam);
            _overview = false;
            float sens = InputConfig != null ? InputConfig.CameraZoomSensitivity : 1f;
            float factor = Mathf.Pow(ZoomStep, -scrollDelta * sens);
            if (Cam.orthographic)
                Cam.orthographicSize = Mathf.Clamp(Cam.orthographicSize * factor, MinHeight, MaxHeight);
            else
                _perspHalfView = Mathf.Clamp(ActivePerspHalfView * factor, MinPerspHalfView, MaxPerspHalfView);
            Apply();
        }

        /// <summary>计算鼠标边缘滚屏方向向量（不含灵敏度；供 Update 与 EditMode 单测共用）。</summary>
        public Vector2 ComputeEdgeScrollAxis(Vector2 cursor, Rect pixelRect, bool overHud)
        {
            var cfg = InputConfig;
            if (cfg == null || !cfg.EdgeScrollEnabled || overHud) return Vector2.zero;
            if (!pixelRect.Contains(cursor)) return Vector2.zero;
            // Xvfb / 无头初始鼠标在 (0,0) 时不触发边缘漂移
            if (cursor.sqrMagnitude < 0.25f) return Vector2.zero;

            float margin = Mathf.Max(2f, cfg.EdgeScrollMarginPx);
            Vector2 axis = Vector2.zero;
            if (cursor.x <= pixelRect.xMin + margin) axis.x -= 1f;
            else if (cursor.x >= pixelRect.xMax - margin) axis.x += 1f;
            if (cursor.y <= pixelRect.yMin + margin) axis.y -= 1f;
            else if (cursor.y >= pixelRect.yMax - margin) axis.y += 1f;
            return axis;
        }

        /// <summary>按输入方向轴平移相机（受灵敏度与视野尺度调节）。</summary>
        public void PanByAxis(Vector2 axis, float deltaTime, bool boost = false, bool useEdgeSpeed = false)
        {
            if (axis.sqrMagnitude < 0.0001f || deltaTime <= 0f) return;
            Arm(Cam);
            _overview = false;
            var cfg = InputConfig;
            float baseSpeed = useEdgeSpeed && cfg != null ? cfg.EdgeScrollSpeed : MoveSpeed;
            float sens = cfg != null ? cfg.CameraPanSensitivity : 1f;
            float viewExtent = Cam.orthographic ? Cam.orthographicSize : ActivePerspHalfView;
            float speed = baseSpeed * sens * (viewExtent / 155f);
            if (boost) speed *= 1.8f;
            // 屏幕方向 -> 地面方向（斜视角 yaw 45° 时“上”= 东北）
            _center += Projection.ScreenToGround(axis.normalized) * (speed * Mathf.Min(0.08f, deltaTime));
            Apply();
        }

        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        public static bool ShouldBlockInput() => BattleView.ShowLobby || BattleView.State.IsRebindingKey;

        void Update()
        {
            if (ShouldBlockInput())
            {
                _dragging = false;
                return;
            }

            var cfg = InputConfig;
            KeyCode homeKey = cfg.GetKey(InputActionId.CameraHome);
            if (homeKey != KeyCode.None && Input.GetKeyDown(homeKey)) { Home(); return; }
            KeyCode overviewKey = cfg.GetKey(InputActionId.CameraOverview);
            if (overviewKey != KeyCode.None && Input.GetKeyDown(overviewKey))
            {
                if (_overview) Home();
                else
                {
                    _overview = true;
                    _dragging = false;
                    if (Cam.orthographic)
                        Cam.orthographicSize = Mathf.Min(MaxHeight, Mathf.Max(Bounds.x * Projection.FootprintSpan / Cam.aspect, Bounds.y * Projection.FootprintSpan * Tilt) * 1.12f);
                    else
                        _perspHalfView = Mathf.Min(MaxPerspHalfView, Mathf.Max(Bounds.x * Projection.FootprintSpan / Cam.aspect, Bounds.y * Projection.FootprintSpan * Mathf.Sin(ActivePerspPitch * Mathf.Deg2Rad)) * 1.12f);
                    _center = Vector2.zero;
                    Apply();
                }
                return;
            }

            Vector2 cursor = Input.mousePosition;
            bool overHud = BattleView.OverHud?.Invoke(cursor) == true;
            bool free = Cam.pixelRect.Contains(cursor) && !overHud;
            if (!free || !Input.GetMouseButton(2)) _dragging = false;
            if (free && Input.GetMouseButtonDown(2)) _dragging = TryGround(cursor, out _dragOrigin);
            if (_dragging && TryGround(cursor, out var dragPoint))
            {
                _center += _dragOrigin - dragPoint;
                Apply();
                return;
            }

            Vector2 axis = Vector2.zero;
            KeyCode panUp = cfg.GetKey(InputActionId.PanUp);
            KeyCode panDown = cfg.GetKey(InputActionId.PanDown);
            KeyCode panLeft = cfg.GetKey(InputActionId.PanLeft);
            KeyCode panRight = cfg.GetKey(InputActionId.PanRight);
            if (panUp != KeyCode.None && Input.GetKey(panUp)) axis.y++;
            if (panDown != KeyCode.None && Input.GetKey(panDown)) axis.y--;
            if (panLeft != KeyCode.None && Input.GetKey(panLeft)) axis.x--;
            if (panRight != KeyCode.None && Input.GetKey(panRight)) axis.x++;

            if (axis == Vector2.zero && cfg.GamepadEnabled)
                axis = ReadGamepadAxisSafe(cfg, cfg.GamepadDeadzone);

            KeyCode boostKey = cfg.GetKey(InputActionId.PanBoost);
            bool boost = boostKey != KeyCode.None && Input.GetKey(boostKey);
            if (axis != Vector2.zero)
            {
                PanByAxis(axis, Time.unscaledDeltaTime, boost, useEdgeSpeed: false);
            }
            else if (Application.isFocused)
            {
                Vector2 edgeAxis = ComputeEdgeScrollAxis(cursor, Cam.pixelRect, overHud);
                if (edgeAxis != Vector2.zero)
                    PanByAxis(edgeAxis, Time.unscaledDeltaTime, boost, useEdgeSpeed: true);
            }

            float scroll = free ? Input.mouseScrollDelta.y : 0f;
            if (Mathf.Abs(scroll) < 0.001f || !TryGround(cursor, out var anchor)) return;
            ZoomStepBy(scroll);
            if (TryGround(cursor, out var after))
            {
                _center += anchor - after;
                Apply();
            }
        }

        public static bool HasPhysicalGamepad()
        {
            var names = Input.GetJoystickNames();
            if (names == null) return false;
            for (int i = 0; i < names.Length; i++)
                if (!string.IsNullOrEmpty(names[i])) return true;
            return false;
        }

        public static Vector2 FilterGamepadAxis(bool hasGamepad, float gx, float gy, float deadzone)
        {
            if (!hasGamepad) return Vector2.zero;
            var v = new Vector2(gx, gy);
            return v.magnitude >= deadzone ? v : Vector2.zero;
        }

        static Vector2 ReadGamepadAxisSafe(InputBindingConfig cfg, float deadzone)
        {
            try
            {
                if (!HasPhysicalGamepad()) return Vector2.zero;
                // 只读取不与当前键盘平移键冲突的手柄摇杆，防止重复叠加
                float gx = Input.GetAxisRaw("Horizontal");
                float gy = Input.GetAxisRaw("Vertical");
                KeyCode pl = cfg.GetKey(InputActionId.PanLeft);
                KeyCode pr = cfg.GetKey(InputActionId.PanRight);
                KeyCode pu = cfg.GetKey(InputActionId.PanUp);
                KeyCode pd = cfg.GetKey(InputActionId.PanDown);
                if ((pl != KeyCode.None && Input.GetKey(pl)) || (pr != KeyCode.None && Input.GetKey(pr))
                    || Input.GetKey(KeyCode.LeftArrow) || Input.GetKey(KeyCode.RightArrow))
                    gx = 0f;
                if ((pu != KeyCode.None && Input.GetKey(pu)) || (pd != KeyCode.None && Input.GetKey(pd))
                    || Input.GetKey(KeyCode.UpArrow) || Input.GetKey(KeyCode.DownArrow))
                    gy = 0f;
                return FilterGamepadAxis(true, gx, gy, deadzone);
            }
            catch
            {
                return Vector2.zero;
            }
        }

        bool TryGround(Vector2 pixel, out Vector2 point)
        {
            var ray = Cam.ScreenPointToRay(pixel);
            bool hit = Ground.Raycast(ray, out float distance);
            var p = ray.GetPoint(distance);
            point = new Vector2(p.x, p.z);
            return hit;
        }

        void Apply()
        {
            if (!Cam.orthographic)
            {
                // Perspective: frame a tighter ground patch so units read as 3D volumes.
                float halfView = ActivePerspHalfView;
                float pitch = ActivePerspPitch;
                float distScale = Style == 4 ? 1.0f : Style == 3 ? 1.15f : 1.35f;
                var rot = Quaternion.Euler(pitch, Projection.Yaw, 0f);
                float pdist = halfView / Mathf.Tan(Cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * distScale;
                if (Style == 4 && !Projection.IsRotated)
                {
                    float tilt = Mathf.Sin(pitch * Mathf.Deg2Rad);
                    float xBound = Mathf.Max(0f, Bounds.x - halfView * Cam.aspect);
                    float zBound = Mathf.Max(0f, Bounds.y - halfView / tilt);
                    _center = new Vector2(Mathf.Clamp(_center.x, -xBound, xBound), Mathf.Clamp(_center.y, -zBound, zBound));
                }
                var g = new Vector3(_center.x, 0f, _center.y);
                transform.SetPositionAndRotation(g - rot * Vector3.forward * pdist, rot);
                return;
            }
            if (Projection.IsRotated)
            {
                // 斜视角（菱形地图）：焦点限制在地图方块内即可，画面四角露出的地图外区域与红警2一样留黑。
                _center = new Vector2(Mathf.Clamp(_center.x, -Bounds.x, Bounds.x), Mathf.Clamp(_center.y, -Bounds.y, Bounds.y));
            }
            else
            {
                float x = Mathf.Max(0f, Bounds.x - Cam.orthographicSize * Cam.aspect);
                float z = Mathf.Max(0f, Bounds.y - Cam.orthographicSize / Tilt);
                _center = new Vector2(Mathf.Clamp(_center.x, -x, x), Mathf.Clamp(_center.y, -z, z));
            }
            var ground = new Vector3(_center.x, 0f, _center.y);
            // 低俯角时画面底边的地面离相机更近：距离按 cot(pitch) 拉开，保证底边地面在近裁剪面之外、顶边在阴影距离内。
            float distance = Projection.IsRotated
                ? 30f + Cam.orthographicSize / Mathf.Tan(Projection.Pitch * Mathf.Deg2Rad)
                : 90f + Cam.orthographicSize * 0.95f;
            if (Projection.IsRotated)
                Cam.farClipPlane = Mathf.Max(3500f, distance + Cam.orthographicSize * 2.2f / Mathf.Tan(Projection.Pitch * Mathf.Deg2Rad) + 200f);
            transform.SetPositionAndRotation(ground - Rotation * Vector3.forward * distance, Rotation);
        }
    }
}
