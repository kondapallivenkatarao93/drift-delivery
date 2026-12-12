using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace DriftDelivery
{
    [Serializable]
    public class GameSettingsData
    {
        public const int CurrentVersion = 2;

        public int version = CurrentVersion;

        // Audio
        public float masterVolume = 0.85f;
        public float musicVolume = 0.70f;
        public float sfxVolume = 0.85f;
        public bool muteMusic = false;
        public bool muteSfx = false;

        // Controls
        public float steeringSensitivity = 1.00f;
        public bool invertReverseSteer = false;

        // Graphics (defaults match validated WebGL URP PC_RPAsset baseline)
        public int qualityLevelIndex = 1;
        public float renderScale = 1.00f;
        public int msaaSamples = 1;
        public bool realtimeShadows = true;
        public int frameRateCap = -1;

        // Gameplay & Identity
        public bool cameraImpactFeedback = true;
        public bool dynamicSpeedFov = true;
        public bool useMphSpeedUnits = false;
        public string playerDisplayName = "DRIVER";

        public static GameSettingsData CreateDefault()
        {
            return new GameSettingsData();
        }
    }

    /// <summary>
    /// Persistent WebGL-safe settings manager covering Audio, Controls, Graphics (URP), and Gameplay.
    /// Stores versioned JSON in PlayerPrefs (IndexedDB on WebGL) with seamless v1 -> v2 migration.
    /// Every field drives a real engine or gameplay subsystem.
    /// </summary>
    public static class GameSettingsManager
    {
        public const string SettingsSaveKey = "DriftDelivery.Settings.v1";
        public const float KmhToMph = 0.621371f;

        public static event Action OnSettingsChanged;

        private static GameSettingsData _cached;
        private static bool _loaded;
        private static bool _sceneHookRegistered;

        public static GameSettingsData Current
        {
            get
            {
                if (!_loaded || _cached == null)
                    Load();
                return _cached;
            }
        }

        // Audio getters
        public static float MasterVolume => Current.masterVolume;
        public static float MusicVolume => Current.musicVolume;
        public static float SfxVolume => Current.sfxVolume;
        public static bool MuteMusic => Current.muteMusic;
        public static bool MuteSfx => Current.muteSfx;
        public static float EffectiveMusicVolume => Current.muteMusic ? 0f : Current.musicVolume;
        public static float EffectiveSfxVolume => Current.muteSfx ? 0f : Current.sfxVolume;

        // Controls getters
        public static float SteeringSensitivity => Current.steeringSensitivity;
        public static bool InvertReverseSteer => Current.invertReverseSteer;

        // Graphics getters
        public static int QualityLevelIndex => Current.qualityLevelIndex;
        public static float RenderScale => Current.renderScale;
        public static int MsaaSamples => Current.msaaSamples;
        public static bool RealtimeShadows => Current.realtimeShadows;
        public static int FrameRateCap => Current.frameRateCap;

        // Gameplay getters
        public static bool CameraImpactFeedback => Current.cameraImpactFeedback;
        public static bool DynamicSpeedFov => Current.dynamicSpeedFov;
        public static bool UseMphSpeedUnits => Current.useMphSpeedUnits;
        public static string PlayerDisplayName => Current.playerDisplayName;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void InitializeRuntimeHooks()
        {
            EnsureSceneHook();
            Load();
            ApplyGraphicsSettings();
        }

        private static void EnsureSceneHook()
        {
            if (_sceneHookRegistered)
                return;

            _sceneHookRegistered = true;
            SceneManager.sceneLoaded += HandleSceneLoaded;
        }

        private static void HandleSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (_loaded && _cached != null)
                ApplySceneLightShadowPreference(_cached.realtimeShadows);
        }

        public static GameSettingsData Load()
        {
            EnsureSceneHook();
            _loaded = true;
            if (!PlayerPrefs.HasKey(SettingsSaveKey))
            {
                _cached = GameSettingsData.CreateDefault();
                ApplyAudioListenerMaster();
                ApplyGraphicsSettings();
                return _cached;
            }

            string raw = PlayerPrefs.GetString(SettingsSaveKey, string.Empty);
            if (string.IsNullOrWhiteSpace(raw))
            {
                _cached = GameSettingsData.CreateDefault();
                ApplyAudioListenerMaster();
                ApplyGraphicsSettings();
                return _cached;
            }

            try
            {
                // Pre-populate defaults before Overwrite so v1 JSON missing v2 fields keeps clean v2 defaults
                GameSettingsData target = GameSettingsData.CreateDefault();
                JsonUtility.FromJsonOverwrite(raw, target);
                _cached = Sanitize(target);
            }
            catch (Exception)
            {
                _cached = GameSettingsData.CreateDefault();
            }

            ApplyAudioListenerMaster();
            ApplyGraphicsSettings();
            return _cached;
        }

        public static float ApplySteeringPreferences(float rawSteer, bool isReversing)
        {
            GameSettingsData d = Current;
            float adjusted = Mathf.Clamp(rawSteer * d.steeringSensitivity, -1f, 1f);
            if (isReversing && d.invertReverseSteer)
                adjusted = -adjusted;
            return adjusted;
        }

        public static float ConvertDisplaySpeed(float speedKmh)
        {
            return Current.useMphSpeedUnits ? (speedKmh * KmhToMph) : speedKmh;
        }

        public static string SpeedUnitLabel => Current.useMphSpeedUnits ? "mph" : "km/h";
        public static string SpeedUnitLabelUpper => Current.useMphSpeedUnits ? "MPH" : "KM/H";

        public static void SetVolumes(float master, float music, float sfx, bool persistNow = false)
        {
            GameSettingsData d = Current;
            d.masterVolume = ClampSafe(master, 0f, 1f, 0.85f);
            d.musicVolume = ClampSafe(music, 0f, 1f, 0.70f);
            d.sfxVolume = ClampSafe(sfx, 0f, 1f, 0.85f);
            ApplyAudioListenerMaster();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetMasterVolume(float value, bool persistNow = false)
        {
            Current.masterVolume = ClampSafe(value, 0f, 1f, 0.85f);
            ApplyAudioListenerMaster();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetMusicVolume(float value, bool persistNow = false)
        {
            Current.musicVolume = ClampSafe(value, 0f, 1f, 0.70f);
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetSfxVolume(float value, bool persistNow = false)
        {
            Current.sfxVolume = ClampSafe(value, 0f, 1f, 0.85f);
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetMuteMusic(bool muted, bool persistNow = true)
        {
            Current.muteMusic = muted;
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetMuteSfx(bool muted, bool persistNow = true)
        {
            Current.muteSfx = muted;
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetSteeringSensitivity(float value, bool persistNow = false)
        {
            Current.steeringSensitivity = ClampSafe(value, 0.60f, 1.40f, 1.00f);
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetInvertReverseSteer(bool invert, bool persistNow = true)
        {
            Current.invertReverseSteer = invert;
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetQualityLevelIndex(int index, bool persistNow = true)
        {
            int maxIdx = Mathf.Max(0, QualitySettings.names.Length - 1);
            Current.qualityLevelIndex = Mathf.Clamp(index, 0, maxIdx);
            ApplyGraphicsSettings();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetRenderScale(float scale, bool persistNow = false)
        {
            Current.renderScale = ClampSafe(scale, 0.70f, 1.00f, 1.00f);
            ApplyGraphicsSettings();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetMsaaSamples(int samples, bool persistNow = true)
        {
            Current.msaaSamples = SanitizeMsaa(samples);
            ApplyGraphicsSettings();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetRealtimeShadows(bool enabled, bool persistNow = true)
        {
            Current.realtimeShadows = enabled;
            ApplyGraphicsSettings();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetFrameRateCap(int fpsCap, bool persistNow = true)
        {
            Current.frameRateCap = fpsCap >= 30 ? fpsCap : -1;
            ApplyGraphicsSettings();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetCameraImpactFeedback(bool enabled, bool persistNow = true)
        {
            Current.cameraImpactFeedback = enabled;
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetDynamicSpeedFov(bool enabled, bool persistNow = true)
        {
            Current.dynamicSpeedFov = enabled;
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetUseMphSpeedUnits(bool useMph, bool persistNow = true)
        {
            Current.useMphSpeedUnits = useMph;
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void SetPlayerDisplayName(string rawName, bool persistNow = true)
        {
            Current.playerDisplayName = SanitizeDisplayName(rawName);
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void ApplyGraphicsSettings()
        {
            if (_cached == null)
                return;

            int count = QualitySettings.names.Length;
            if (count > 0)
            {
                int targetQuality = Mathf.Clamp(_cached.qualityLevelIndex, 0, count - 1);
                if (QualitySettings.GetQualityLevel() != targetQuality)
                    QualitySettings.SetQualityLevel(targetQuality, false);
            }

            UniversalRenderPipelineAsset urp = QualitySettings.renderPipeline as UniversalRenderPipelineAsset;
            if (urp == null)
                urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

            if (urp != null)
            {
                urp.renderScale = Mathf.Clamp(_cached.renderScale, 0.70f, 1.00f);
                urp.msaaSampleCount = SanitizeMsaa(_cached.msaaSamples);
            }

            Application.targetFrameRate = _cached.frameRateCap >= 30 ? _cached.frameRateCap : -1;
            ApplySceneLightShadowPreference(_cached.realtimeShadows);
        }

        private static void ApplySceneLightShadowPreference(bool shadowsEnabled)
        {
            Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            for (int i = 0; i < lights.Length; i++)
            {
                Light l = lights[i];
                if (l != null && l.type == LightType.Directional)
                    l.shadows = shadowsEnabled ? LightShadows.Soft : LightShadows.None;
            }
        }

        public static void ResetToDefaults(bool persistNow = true)
        {
            _cached = GameSettingsData.CreateDefault();
            _loaded = true;
            ApplyAudioListenerMaster();
            ApplyGraphicsSettings();
            if (persistNow) Save();
            OnSettingsChanged?.Invoke();
        }

        public static void Save()
        {
            GameSettingsData d = Sanitize(Current);
            string json = JsonUtility.ToJson(d, false);
            PlayerPrefs.SetString(SettingsSaveKey, json);
            PlayerPrefs.Save();
        }

        public static string SanitizeDisplayName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return "DRIVER";

            string trimmed = raw.Trim();
            char[] buf = new char[Mathf.Min(14, trimmed.Length)];
            int len = 0;
            for (int i = 0; i < trimmed.Length && len < 14; i++)
            {
                char c = trimmed[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-' || c == ' ')
                    buf[len++] = char.ToUpperInvariant(c);
            }

            string clean = new string(buf, 0, len).Trim();
            return clean.Length >= 2 ? clean : "DRIVER";
        }

        private static void ApplyAudioListenerMaster()
        {
            if (_cached != null)
                AudioListener.volume = Mathf.Clamp01(_cached.masterVolume);
        }

        private static int SanitizeMsaa(int samples)
        {
            if (samples >= 4) return 4;
            if (samples >= 2) return 2;
            return 1;
        }

        private static GameSettingsData Sanitize(GameSettingsData input)
        {
            if (input == null)
                return GameSettingsData.CreateDefault();

            input.version = GameSettingsData.CurrentVersion;
            input.masterVolume = ClampSafe(input.masterVolume, 0f, 1f, 0.85f);
            input.musicVolume = ClampSafe(input.musicVolume, 0f, 1f, 0.70f);
            input.sfxVolume = ClampSafe(input.sfxVolume, 0f, 1f, 0.85f);
            input.steeringSensitivity = ClampSafe(input.steeringSensitivity, 0.60f, 1.40f, 1.00f);

            int maxQuality = Mathf.Max(1, QualitySettings.names != null ? QualitySettings.names.Length - 1 : 1);
            input.qualityLevelIndex = Mathf.Clamp(input.qualityLevelIndex, 0, maxQuality);
            input.renderScale = ClampSafe(input.renderScale, 0.70f, 1.00f, 1.00f);
            input.msaaSamples = SanitizeMsaa(input.msaaSamples);
            input.frameRateCap = input.frameRateCap >= 30 ? input.frameRateCap : -1;
            input.playerDisplayName = SanitizeDisplayName(input.playerDisplayName);
            return input;
        }

        private static float ClampSafe(float val, float min, float max, float fallback)
        {
            if (float.IsNaN(val) || float.IsInfinity(val))
                return fallback;
            return Mathf.Clamp(val, min, max);
        }
    }
}
