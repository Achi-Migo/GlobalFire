using System;
using System.Collections.Generic;
using UnityEngine;

namespace GlobalFire.Presentation.Audio
{
    public enum AudioBus
    {
        Master = 0,
        BGM = 1,
        SFX = 2,
        UI = 3
    }

    /// <summary>
    /// 4 轨限流音频服务（Master / BGM / SFX / UI）：
    /// - 全局总并发 <= 24、同类 SFX <= 3 并发限流；
    /// - 支持地面焦点虚拟距离衰减与 PlayerPrefs/JSON 持久化；
    /// - 默认非静音，且支持无头/EditMode 安全降级。
    /// </summary>
    public sealed class AudioService : MonoBehaviour
    {
        public const int MaxTotalVoices = 24;
        public const int MaxPerCategoryVoices = 3;
        public const string DefaultPrefsKey = "GlobalFire.AudioSettings.v1";

        static readonly Plane GroundPlane = new(Vector3.up, Vector3.zero);
        static AudioService _instance;

        public static AudioService Instance => _instance;

        [Serializable]
        public sealed class SettingsData
        {
            public float masterVolume = 0.85f;
            public float bgmVolume = 0.45f;
            public float sfxVolume = 0.85f;
            public float uiVolume = 0.90f;
            public bool masterMuted;
            public bool bgmMuted;
            public bool sfxMuted;
            public bool uiMuted;
        }

        struct ActiveVoice
        {
            public string Category;
            public AudioBus Bus;
            public float EndTime;
        }

        readonly float[] _volumes = { 0.85f, 0.45f, 0.85f, 0.90f };
        readonly bool[] _mutes = { false, false, false, false };
        readonly List<ActiveVoice> _activeVoices = new(MaxTotalVoices);
        readonly Dictionary<string, AudioClip> _clipCache = new(StringComparer.Ordinal);
        readonly List<AudioSource> _sfxPool = new(8);

        AudioSource _bgmSource;
        int _poolCursor;
        Func<float> _clock;

        public Vector2 ListenerFocus { get; set; }
        public float MinAttenuationDistance { get; set; } = 60f;
        public float MaxAttenuationDistance { get; set; } = 520f;
        public bool HeadlessMode { get; set; }

        public int ActiveVoiceCount
        {
            get
            {
                PruneExpired(Now());
                return _activeVoices.Count;
            }
        }

        public static AudioService GetOrCreate(bool loadPrefs = true)
        {
            if (_instance != null) return _instance;
            var go = new GameObject("GlobalFire_AudioService");
            if (Application.isPlaying)
                DontDestroyOnLoad(go);
            var svc = go.AddComponent<AudioService>();
            if (loadPrefs) svc.LoadSettings();
            return svc;
        }

        public void SetClockForTest(Func<float> clock)
        {
            _clock = clock;
        }

        float Now() => _clock != null ? _clock() : Time.unscaledTime;

        void Awake()
        {
            if (_instance != null && _instance != this)
            {
                if (Application.isPlaying) Destroy(gameObject);
                else DestroyImmediate(gameObject);
                return;
            }
            _instance = this;
            HeadlessMode = Application.isBatchMode || AudioSettings.outputSampleRate <= 0;
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
            _activeVoices.Clear();
            _clipCache.Clear();
            _sfxPool.Clear();
        }

        public float GetVolume(AudioBus bus) => _volumes[(int)bus];

        public void SetVolume(AudioBus bus, float volume, bool save = false)
        {
            _volumes[(int)bus] = Mathf.Clamp01(volume);
            ApplyBgmVolume();
            if (save) SaveSettings();
        }

        public bool IsMuted(AudioBus bus) => _mutes[(int)bus];

        public void SetMuted(AudioBus bus, bool muted, bool save = false)
        {
            _mutes[(int)bus] = muted;
            ApplyBgmVolume();
            if (save) SaveSettings();
        }

        public float EffectiveVolume(AudioBus bus)
        {
            if (_mutes[(int)AudioBus.Master] || _mutes[(int)bus])
                return 0f;
            float master = _volumes[(int)AudioBus.Master];
            if (bus == AudioBus.Master) return master;
            return master * _volumes[(int)bus];
        }

        public SettingsData ExportSettings() => new SettingsData
        {
            masterVolume = _volumes[(int)AudioBus.Master],
            bgmVolume = _volumes[(int)AudioBus.BGM],
            sfxVolume = _volumes[(int)AudioBus.SFX],
            uiVolume = _volumes[(int)AudioBus.UI],
            masterMuted = _mutes[(int)AudioBus.Master],
            bgmMuted = _mutes[(int)AudioBus.BGM],
            sfxMuted = _mutes[(int)AudioBus.SFX],
            uiMuted = _mutes[(int)AudioBus.UI]
        };

        public void ImportSettings(SettingsData data)
        {
            if (data == null) return;
            _volumes[(int)AudioBus.Master] = Mathf.Clamp01(data.masterVolume);
            _volumes[(int)AudioBus.BGM] = Mathf.Clamp01(data.bgmVolume);
            _volumes[(int)AudioBus.SFX] = Mathf.Clamp01(data.sfxVolume);
            _volumes[(int)AudioBus.UI] = Mathf.Clamp01(data.uiVolume);
            _mutes[(int)AudioBus.Master] = data.masterMuted;
            _mutes[(int)AudioBus.BGM] = data.bgmMuted;
            _mutes[(int)AudioBus.SFX] = data.sfxMuted;
            _mutes[(int)AudioBus.UI] = data.uiMuted;
            ApplyBgmVolume();
        }

        public string ToJson() => JsonUtility.ToJson(ExportSettings());

        public bool FromJson(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return false;
            try
            {
                var parsed = JsonUtility.FromJson<SettingsData>(json);
                if (parsed == null) return false;
                ImportSettings(parsed);
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void SaveSettings(string prefsKey = DefaultPrefsKey)
        {
            try
            {
                PlayerPrefs.SetString(prefsKey, ToJson());
                PlayerPrefs.Save();
            }
            catch
            {
                // 无头环境安全忽略 PlayerPrefs 不可用异常
            }
        }

        public bool LoadSettings(string prefsKey = DefaultPrefsKey)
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

        public void SyncListenerFocusFromCamera(Camera cam)
        {
            if (cam == null) return;
            var ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (GroundPlane.Raycast(ray, out float distance))
            {
                var p = ray.GetPoint(distance);
                ListenerFocus = new Vector2(p.x, p.z);
            }
        }

        public float ComputeSpatialAttenuation(Vector2 worldPos) =>
            ComputeSpatialAttenuation(worldPos, ListenerFocus, MinAttenuationDistance, MaxAttenuationDistance);

        public static float ComputeSpatialAttenuation(Vector2 worldPos, Vector2 focus, float minDist, float maxDist)
        {
            float dist = Vector2.Distance(worldPos, focus);
            float minD = Mathf.Max(0f, minDist);
            float maxD = Mathf.Max(minD + 1f, maxDist);
            if (dist <= minD) return 1f;
            if (dist >= maxD * 1.25f) return 0f;
            if (dist >= maxD)
            {
                float tailT = Mathf.Clamp01((dist - maxD) / (maxD * 0.25f));
                return Mathf.Lerp(0.08f, 0f, tailT);
            }
            float t = (dist - minD) / (maxD - minD);
            return Mathf.Lerp(1f, 0.08f, t * t * (3f - 2f * t));
        }

        public int GetCategoryActiveCount(string category)
        {
            if (string.IsNullOrEmpty(category)) return 0;
            PruneExpired(Now());
            int count = 0;
            for (int i = 0; i < _activeVoices.Count; i++)
            {
                if (string.Equals(_activeVoices[i].Category, category, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }

        public bool PlaySfx(string clipName, Vector2 worldPos, float volumeScale = 1f, float durationOverride = -1f)
        {
            float atten = ComputeSpatialAttenuation(worldPos);
            if (atten <= 0.001f) return false;
            return PlayInternal(AudioBus.SFX, clipName, clipName, volumeScale * atten, durationOverride);
        }

        public bool PlaySfxCategorized(string category, string clipName, Vector2 worldPos, float volumeScale = 1f, float durationOverride = -1f)
        {
            float atten = ComputeSpatialAttenuation(worldPos);
            if (atten <= 0.001f) return false;
            return PlayInternal(AudioBus.SFX, category, clipName, volumeScale * atten, durationOverride);
        }

        public bool PlayUi(string clipName, float volumeScale = 1f, float durationOverride = -1f)
        {
            return PlayInternal(AudioBus.UI, clipName, clipName, volumeScale, durationOverride);
        }

        public bool PlayBgm(string clipName = "bgm_battle_loop", float volumeScale = 1f)
        {
            float vol = EffectiveVolume(AudioBus.BGM) * Mathf.Clamp01(volumeScale);
            if (HeadlessMode || !Application.isPlaying)
                return vol > 0f;

            var clip = LoadClip(clipName);
            if (clip == null) return false;
            EnsureBgmSource();
            if (_bgmSource == null) return false;
            if (_bgmSource.clip != clip) _bgmSource.clip = clip;
            _bgmSource.loop = true;
            _bgmSource.volume = vol;
            if (!_bgmSource.isPlaying && vol > 0f) _bgmSource.Play();
            return true;
        }

        public void StopBgm()
        {
            if (_bgmSource != null && _bgmSource.isPlaying)
                _bgmSource.Stop();
        }

        public void ClearActiveVoices() => _activeVoices.Clear();

        // ---- 经典模式 EVA 提示（GF-P1-15）：只消费 EvaAlertDetector 从帧数据得出的提示 ----
        public const string EvaCategory = "eva";

        /// <summary>EVA 提示 → 原创程序化音效（tools/audio/gen_sfx.py 生成）。</summary>
        public static string EvaClipFor(EvaAlertKind kind) => kind switch
        {
            EvaAlertKind.ConstructionComplete => "eva_construction_complete",
            EvaAlertKind.UnitReady => "eva_unit_ready",
            EvaAlertKind.LowPower => "eva_low_power",
            EvaAlertKind.HarvesterUnderAttack => "eva_harvester_under_attack",
            EvaAlertKind.BaseUnderAttack => "eva_base_under_attack",
            EvaAlertKind.BuildingLost => "eva_building_lost",
            _ => null
        };

        /// <summary>播放一条 EVA 提示（UI 总线，非空间化；EVA 同一时刻只播一条）。</summary>
        public bool PlayEva(EvaAlertKind kind, float volumeScale = 1f, float durationOverride = -1f)
        {
            var clip = EvaClipFor(kind);
            if (clip == null) return false;
            PruneExpired(Now());
            if (GetCategoryCountRaw(EvaCategory) >= 1) return false;
            return PlayInternal(AudioBus.UI, EvaCategory, clip, volumeScale, durationOverride);
        }

        /// <summary>按顺序消费本帧 EVA 提示，返回实际播放数量（被限流的提示丢弃）。</summary>
        public int ConsumeEvaAlerts(IReadOnlyList<EvaAlert> alerts, float volumeScale = 1f)
        {
            if (alerts == null) return 0;
            int played = 0;
            for (int i = 0; i < alerts.Count; i++)
                if (PlayEva(alerts[i].Kind, volumeScale)) played++;
            return played;
        }

        bool PlayInternal(AudioBus bus, string category, string clipName, float volumeScale, float durationOverride)
        {
            if (string.IsNullOrEmpty(category)) return false;
            float busVol = EffectiveVolume(bus);
            float finalVol = busVol * Mathf.Clamp01(volumeScale);
            if (finalVol <= 0.001f) return false;

            float now = Now();
            PruneExpired(now);

            if (_activeVoices.Count >= MaxTotalVoices)
                return false;
            if (GetCategoryCountRaw(category) >= MaxPerCategoryVoices)
                return false;

            AudioClip clip = LoadClip(clipName);
            float dur = durationOverride > 0f
                ? durationOverride
                : (clip != null ? Mathf.Max(0.05f, clip.length) : 0.25f);

            _activeVoices.Add(new ActiveVoice
            {
                Category = category,
                Bus = bus,
                EndTime = now + dur
            });

            if (!HeadlessMode && Application.isPlaying && clip != null)
            {
                var src = AcquireSfxSource();
                if (src != null) src.PlayOneShot(clip, finalVol);
            }

            return true;
        }

        int GetCategoryCountRaw(string category)
        {
            int count = 0;
            for (int i = 0; i < _activeVoices.Count; i++)
            {
                if (string.Equals(_activeVoices[i].Category, category, StringComparison.Ordinal))
                    count++;
            }
            return count;
        }

        void PruneExpired(float now)
        {
            for (int i = _activeVoices.Count - 1; i >= 0; i--)
            {
                if (_activeVoices[i].EndTime <= now)
                    _activeVoices.RemoveAt(i);
            }
        }

        AudioClip LoadClip(string clipName)
        {
            if (string.IsNullOrEmpty(clipName)) return null;
            if (_clipCache.TryGetValue(clipName, out var cached)) return cached;

            AudioClip clip = null;
            try
            {
                clip = Resources.Load<AudioClip>(clipName);
            }
            catch
            {
                clip = null;
            }
            _clipCache[clipName] = clip;
            return clip;
        }

        AudioSource AcquireSfxSource()
        {
            if (_sfxPool.Count < 8)
            {
                var src = gameObject.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.spatialBlend = 0f;
                _sfxPool.Add(src);
                return src;
            }
            _poolCursor = (_poolCursor + 1) % _sfxPool.Count;
            return _sfxPool[_poolCursor];
        }

        void EnsureBgmSource()
        {
            if (_bgmSource != null) return;
            _bgmSource = gameObject.AddComponent<AudioSource>();
            _bgmSource.playOnAwake = false;
            _bgmSource.loop = true;
            _bgmSource.spatialBlend = 0f;
        }

        void ApplyBgmVolume()
        {
            if (_bgmSource == null) return;
            float vol = EffectiveVolume(AudioBus.BGM);
            _bgmSource.volume = vol;
            if (vol <= 0.001f && _bgmSource.isPlaying)
                _bgmSource.Pause();
            else if (vol > 0.001f && _bgmSource.clip != null && !_bgmSource.isPlaying && !HeadlessMode && Application.isPlaying)
                _bgmSource.UnPause();
        }
    }
}
