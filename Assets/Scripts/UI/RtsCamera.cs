using GlobalFire.Presentation;
using UnityEngine;

namespace GlobalFire.UI
{
    /// <summary>正交战术桌；平移、缩放和小地图复用一个地面焦点。</summary>
    [RequireComponent(typeof(Camera))]
    public class RtsCamera : MonoBehaviour
    {
        public float MoveSpeed = 310f;
        public float MinHeight = 56f, MaxHeight = 1250f, ZoomStep = 1.16f;
        public Vector2 Bounds = new(MapBuilder.Half, MapBuilder.Half);
        const float Pitch = 56f;
        static readonly float Tilt = Mathf.Sin(Pitch * Mathf.Deg2Rad);
        static readonly Quaternion Rotation = Quaternion.Euler(Pitch, 0, 0);
        static readonly Plane Ground = new(Vector3.up, Vector3.zero);
        Camera _cam;
        Vector2 _center, _dragOrigin;
        bool _dragging, _focused, _overview;
        Camera Cam => _cam ? _cam : (_cam = GetComponent<Camera>());

        void Awake()
        {
            Arm(Cam);
        }

        static void Arm(Camera cam)
        {
            cam.orthographic = true;
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 3500f;
            if (cam.orthographicSize < 8f) cam.orthographicSize = 155f;
        }

        void Start()
        {
            if (!_focused) Home();
        }

        // Reserve room for the command bar below and the status strip above.
        float HudLift => Mathf.Min(0.13f, 42f / Mathf.Max(1, Cam.pixelHeight)) * 2f * Cam.orthographicSize / Tilt;

        public void Home()
        {
            _overview = false;
            int player = BattleView.Frame?.PlayerId ?? 0;
            // Fit the 420 m deployment line on narrow displays as well as the HQ depth.
            Cam.orthographicSize = Mathf.Max(155f, 252f / Cam.aspect);
            var hq = MapBuilder.PlayerHq(player);
            Focus(hq + new Vector2(44f, 86f) * (player == 0 ? 1f : -1f));
        }

        public void Focus(Vector2 point)
        {
            Arm(Cam);
            if (!Finite(point.x) || !Finite(point.y)) return;
            if (_overview) Cam.orthographicSize = Mathf.Max(155f, 252f / Cam.aspect);
            _focused = true;
            _dragging = _overview = false;
            _center = point - Vector2.up * HudLift;
            Apply();
        }

        static bool Finite(float x) => !float.IsNaN(x) && !float.IsInfinity(x);

        void Update()
        {
            if (Input.GetKeyDown(KeyCode.Home)) { Home(); return; }
            if (Input.GetKeyDown(KeyCode.Space))
            {
                if (_overview) Home();
                else
                {
                    _overview = true;
                    _dragging = false;
                    Cam.orthographicSize = Mathf.Min(MaxHeight, Mathf.Max(Bounds.x / Cam.aspect, Bounds.y * Tilt) * 1.12f);
                    _center = Vector2.zero;
                    Apply();
                }
                return;
            }

            Vector2 cursor = Input.mousePosition;
            bool free = Cam.pixelRect.Contains(cursor) && BattleView.OverHud?.Invoke(cursor) != true;
            if (!free || !Input.GetMouseButton(2)) _dragging = false;
            if (free && Input.GetMouseButtonDown(2)) _dragging = TryGround(cursor, out _dragOrigin);
            if (_dragging && TryGround(cursor, out var dragPoint))
            {
                _center += _dragOrigin - dragPoint;
                Apply();
                return;
            }

            Vector2 axis = Vector2.zero;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) axis.y++;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) axis.y--;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) axis.x--;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) axis.x++;
            if (axis != Vector2.zero)
            {
                float speed = MoveSpeed * (Cam.orthographicSize / 155f);
                if (Input.GetKey(KeyCode.LeftShift)) speed *= 1.8f;
                _center += axis.normalized * (speed * Mathf.Min(0.08f, Time.unscaledDeltaTime));
                Apply();
            }

            float scroll = free ? Input.mouseScrollDelta.y : 0f;
            if (Mathf.Abs(scroll) < 0.001f || !TryGround(cursor, out var anchor)) return;
            _overview = false;
            Cam.orthographicSize = Mathf.Clamp(Cam.orthographicSize * Mathf.Pow(ZoomStep, -scroll), MinHeight, MaxHeight);
            if (TryGround(cursor, out var after)) _center += anchor - after;
            Apply();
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
            float x = Mathf.Max(0f, Bounds.x - Cam.orthographicSize * Cam.aspect);
            float z = Mathf.Max(0f, Bounds.y - Cam.orthographicSize / Tilt);
            _center = new Vector2(Mathf.Clamp(_center.x, -x, x), Mathf.Clamp(_center.y, -z, z));
            var ground = new Vector3(_center.x, 0f, _center.y);
            float distance = 90f + Cam.orthographicSize * 0.95f;
            transform.SetPositionAndRotation(ground - Rotation * Vector3.forward * distance, Rotation);
        }
    }
}
