using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace GlobalFire.UI
{
    public enum InputActionId
    {
        TrainRifle,
        TrainTank,
        TrainSniper,
        TrainMiner,
        BuildBunker,
        AttackMove,
        Pause,
        Cancel,
        CameraHome,
        CameraOverview,
        PanUp,
        PanDown,
        PanLeft,
        PanRight,
        PanBoost,
        Group1,
        Group2,
        Group3,
        Group4,
        Group5,
        Group6,
        Group7,
        Group8,
        Group9,
        Group0
    }

    /// <summary>
    /// 键位自定义、手柄交互参数、边缘滚屏与无障碍设置配置（支持 JSON / PlayerPrefs 持久化）。
    /// </summary>
    public sealed class InputBindingConfig
    {
        public const string DefaultPrefsKey = "GlobalFire.InputBindings.v1";

        [Serializable]
        public struct BindingEntry
        {
            public string action;
            public int keyCode;
        }

        [Serializable]
        public sealed class SerializedProfile
        {
            public List<BindingEntry> bindings = new();
            public bool edgeScrollEnabled = true;
            public float edgeScrollSpeed = 280f;
            public float edgeScrollMarginPx = 14f;
            public float cameraPanSensitivity = 1f;
            public float cameraZoomSensitivity = 1f;
            public bool gamepadEnabled = true;
            public float gamepadDeadzone = 0.22f;
            public float gamepadCursorSpeed = 760f;
            public int gamepadConfirm = (int)KeyCode.JoystickButton0;
            public int gamepadCancel = (int)KeyCode.JoystickButton1;
            public int gamepadRadialToggle = (int)KeyCode.JoystickButton2;
            public int gamepadAttackMove = (int)KeyCode.JoystickButton3;
            public int gamepadPrevTab = (int)KeyCode.JoystickButton4;
            public int gamepadNextTab = (int)KeyCode.JoystickButton5;
            public bool colorblindMode;
            public string language = "zh-CN";
        }

        static InputBindingConfig _active;
        public static InputBindingConfig Active => _active ??= LoadOrDefault();

        public static void SetActive(InputBindingConfig config)
        {
            _active = config ?? CreateDefault();
        }

        readonly Dictionary<InputActionId, KeyCode> _keys = new();

        public bool EdgeScrollEnabled { get; set; } = true;
        public float EdgeScrollSpeed { get; set; } = 280f;
        public float EdgeScrollMarginPx { get; set; } = 14f;
        public float CameraPanSensitivity { get; set; } = 1f;
        public float CameraZoomSensitivity { get; set; } = 1f;

        public bool GamepadEnabled { get; set; } = true;
        public float GamepadDeadzone { get; set; } = 0.22f;
        public float GamepadCursorSpeed { get; set; } = 760f;
        public KeyCode GamepadConfirm { get; set; } = KeyCode.JoystickButton0;
        public KeyCode GamepadCancel { get; set; } = KeyCode.JoystickButton1;
        public KeyCode GamepadRadialToggle { get; set; } = KeyCode.JoystickButton2;
        public KeyCode GamepadAttackMove { get; set; } = KeyCode.JoystickButton3;
        public KeyCode GamepadPrevTab { get; set; } = KeyCode.JoystickButton4;
        public KeyCode GamepadNextTab { get; set; } = KeyCode.JoystickButton5;

        public bool ColorblindMode { get; set; }
        public string Language { get; set; } = "zh-CN";

        public InputBindingConfig()
        {
            ResetToDefaults();
        }

        public static InputBindingConfig CreateDefault() => new InputBindingConfig();

        public static InputBindingConfig LoadOrDefault(string prefsKey = DefaultPrefsKey)
        {
            var cfg = new InputBindingConfig();
            cfg.LoadFromPrefs(prefsKey);
            return cfg;
        }

        public void ResetToDefaults()
        {
            _keys.Clear();
            _keys[InputActionId.TrainRifle] = KeyCode.Q;
            _keys[InputActionId.TrainTank] = KeyCode.W;
            _keys[InputActionId.TrainSniper] = KeyCode.E;
            _keys[InputActionId.TrainMiner] = KeyCode.R;
            _keys[InputActionId.BuildBunker] = KeyCode.B;
            _keys[InputActionId.AttackMove] = KeyCode.A;
            _keys[InputActionId.Pause] = KeyCode.P;
            _keys[InputActionId.Cancel] = KeyCode.Escape;
            _keys[InputActionId.CameraHome] = KeyCode.Home;
            _keys[InputActionId.CameraOverview] = KeyCode.Space;
            _keys[InputActionId.PanUp] = KeyCode.W;
            _keys[InputActionId.PanDown] = KeyCode.S;
            _keys[InputActionId.PanLeft] = KeyCode.A;
            _keys[InputActionId.PanRight] = KeyCode.D;
            _keys[InputActionId.PanBoost] = KeyCode.LeftShift;
            _keys[InputActionId.Group1] = KeyCode.Alpha1;
            _keys[InputActionId.Group2] = KeyCode.Alpha2;
            _keys[InputActionId.Group3] = KeyCode.Alpha3;
            _keys[InputActionId.Group4] = KeyCode.Alpha4;
            _keys[InputActionId.Group5] = KeyCode.Alpha5;
            _keys[InputActionId.Group6] = KeyCode.Alpha6;
            _keys[InputActionId.Group7] = KeyCode.Alpha7;
            _keys[InputActionId.Group8] = KeyCode.Alpha8;
            _keys[InputActionId.Group9] = KeyCode.Alpha9;
            _keys[InputActionId.Group0] = KeyCode.Alpha0;

            EdgeScrollEnabled = true;
            EdgeScrollSpeed = 280f;
            EdgeScrollMarginPx = 14f;
            CameraPanSensitivity = 1f;
            CameraZoomSensitivity = 1f;
            GamepadEnabled = true;
            GamepadDeadzone = 0.22f;
            GamepadCursorSpeed = 760f;
            GamepadConfirm = KeyCode.JoystickButton0;
            GamepadCancel = KeyCode.JoystickButton1;
            GamepadRadialToggle = KeyCode.JoystickButton2;
            GamepadAttackMove = KeyCode.JoystickButton3;
            GamepadPrevTab = KeyCode.JoystickButton4;
            GamepadNextTab = KeyCode.JoystickButton5;
            ColorblindMode = false;
            Language = "zh-CN";
        }

        public KeyCode GetKey(InputActionId action) =>
            _keys.TryGetValue(action, out var k) ? k : KeyCode.None;

        public KeyCode GetGroupKey(int groupIndex)
        {
            if (groupIndex < 0 || groupIndex > 9) return KeyCode.None;
            return GetKey((InputActionId)((int)InputActionId.Group1 + groupIndex));
        }

        public bool TryRebind(InputActionId action, KeyCode newKey, bool allowSwap = true)
        {
            if (newKey == KeyCode.None) return false;
            KeyCode prevKey = GetKey(action);
            if (prevKey == newKey) return true;

            bool isCameraPan = IsCameraPanAction(action);
            InputActionId? conflict = null;
            foreach (var kv in _keys)
            {
                if (kv.Key == action) continue;
                if (IsCameraPanAction(kv.Key) != isCameraPan) continue;
                if (kv.Value == newKey)
                {
                    conflict = kv.Key;
                    break;
                }
            }

            if (conflict.HasValue)
            {
                if (!allowSwap) return false;
                _keys[conflict.Value] = prevKey;
            }

            _keys[action] = newKey;
            return true;
        }

        static bool IsCameraPanAction(InputActionId action) => action is
            InputActionId.PanUp or InputActionId.PanDown or InputActionId.PanLeft or InputActionId.PanRight or InputActionId.PanBoost;

        public int DetectGroupKeyDown(Func<KeyCode, bool> isKeyDown, out bool pressed)
        {
            pressed = false;
            if (isKeyDown == null) return -1;
            for (int i = 0; i < 10; i++)
            {
                KeyCode k = GetGroupKey(i);
                if (k != KeyCode.None && isKeyDown(k))
                {
                    pressed = true;
                    return i;
                }
            }
            return -1;
        }

        public string ResolveTrainDef(Func<KeyCode, bool> isKeyDown)
        {
            if (isKeyDown == null) return null;
            if (isKeyDown(GetKey(InputActionId.TrainRifle))) return "rifle";
            if (isKeyDown(GetKey(InputActionId.TrainTank))) return "tank";
            if (isKeyDown(GetKey(InputActionId.TrainSniper))) return "sniper";
            if (isKeyDown(GetKey(InputActionId.TrainMiner))) return "miner";
            return null;
        }

        public SerializedProfile Export()
        {
            var profile = new SerializedProfile
            {
                edgeScrollEnabled = EdgeScrollEnabled,
                edgeScrollSpeed = EdgeScrollSpeed,
                edgeScrollMarginPx = EdgeScrollMarginPx,
                cameraPanSensitivity = CameraPanSensitivity,
                cameraZoomSensitivity = CameraZoomSensitivity,
                gamepadEnabled = GamepadEnabled,
                gamepadDeadzone = GamepadDeadzone,
                gamepadCursorSpeed = GamepadCursorSpeed,
                gamepadConfirm = (int)GamepadConfirm,
                gamepadCancel = (int)GamepadCancel,
                gamepadRadialToggle = (int)GamepadRadialToggle,
                gamepadAttackMove = (int)GamepadAttackMove,
                gamepadPrevTab = (int)GamepadPrevTab,
                gamepadNextTab = (int)GamepadNextTab,
                colorblindMode = ColorblindMode,
                language = Language
            };
            foreach (var kv in _keys)
                profile.bindings.Add(new BindingEntry { action = kv.Key.ToString(), keyCode = (int)kv.Value });
            return profile;
        }

        public void Import(SerializedProfile profile)
        {
            if (profile == null) return;
            ResetToDefaults();
            if (profile.bindings != null)
            {
                for (int i = 0; i < profile.bindings.Count; i++)
                {
                    var b = profile.bindings[i];
                    if (Enum.TryParse<InputActionId>(b.action, out var act) && b.keyCode > 0)
                        _keys[act] = (KeyCode)b.keyCode;
                }
            }
            EdgeScrollEnabled = profile.edgeScrollEnabled;
            EdgeScrollSpeed = Mathf.Clamp(profile.edgeScrollSpeed, 60f, 900f);
            EdgeScrollMarginPx = Mathf.Clamp(profile.edgeScrollMarginPx, 2f, 64f);
            CameraPanSensitivity = Mathf.Clamp(profile.cameraPanSensitivity, 0.2f, 4f);
            CameraZoomSensitivity = Mathf.Clamp(profile.cameraZoomSensitivity, 0.2f, 4f);
            GamepadEnabled = profile.gamepadEnabled;
            GamepadDeadzone = Mathf.Clamp(profile.gamepadDeadzone, 0.05f, 0.6f);
            GamepadCursorSpeed = Mathf.Clamp(profile.gamepadCursorSpeed, 120f, 2000f);
            GamepadConfirm = (KeyCode)profile.gamepadConfirm;
            GamepadCancel = (KeyCode)profile.gamepadCancel;
            GamepadRadialToggle = (KeyCode)profile.gamepadRadialToggle;
            GamepadAttackMove = (KeyCode)profile.gamepadAttackMove;
            GamepadPrevTab = (KeyCode)profile.gamepadPrevTab;
            GamepadNextTab = (KeyCode)profile.gamepadNextTab;
            ColorblindMode = profile.colorblindMode;
            if (!string.IsNullOrEmpty(profile.language))
                Language = profile.language;
        }

        public string ToJson() => JsonUtility.ToJson(Export());

        public bool FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var parsed = JsonUtility.FromJson<SerializedProfile>(json);
                if (parsed == null) return false;
                Import(parsed);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void SaveToPrefs(string prefsKey = DefaultPrefsKey)
        {
            try
            {
                PlayerPrefs.SetString(prefsKey, ToJson());
                PlayerPrefs.Save();
            }
            catch
            {
                // 无头测试环境安全忽略
            }
        }

        public bool LoadFromPrefs(string prefsKey = DefaultPrefsKey)
        {
            try
            {
                if (!PlayerPrefs.HasKey(prefsKey)) return false;
                return FromJson(PlayerPrefs.GetString(prefsKey, string.Empty));
            }
            catch
            {
                return false;
            }
        }

        public void SaveToFile(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, ToJson());
        }

        public bool LoadFromFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            return FromJson(File.ReadAllText(path));
        }
    }
}
