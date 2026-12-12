using System;
using DriftDelivery.Network;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DriftDelivery
{
    public enum SettingsCategoryTab
    {
        Audio = 0,
        Controls = 1,
        Graphics = 2,
        Gameplay = 3
    }

    /// <summary>
    /// Phase 7 4-Tab Functional Settings screen (Audio, Controls, Graphics, Gameplay).
    /// Zero decorative controls: every slider, toggle, cycle button, and input field drives live
    /// AudioListener/GameAudioManager, CarInput/NetworkSessionManager, URP QualitySettings/RenderPipelineAsset,
    /// DriftFollowCamera, Speedometer units, and PlayerPrefs persistence.
    /// </summary>
    [DisallowMultipleComponent]
    public class SettingsUI : MonoBehaviour
    {
        [Header("Category Tabs (Left Rail)")]
        [SerializeField] private Button audioTabButton;
        [SerializeField] private Button controlsTabButton;
        [SerializeField] private Button graphicsTabButton;
        [SerializeField] private Button gameplayTabButton;

        [SerializeField] private GameObject audioTabPanel;
        [SerializeField] private GameObject controlsTabPanel;
        [SerializeField] private GameObject graphicsTabPanel;
        [SerializeField] private GameObject gameplayTabPanel;

        [SerializeField] private Sprite activeTabSprite;
        [SerializeField] private Sprite inactiveTabSprite;

        [Header("1. Audio Controls")]
        [SerializeField] private Slider masterVolumeSlider;
        [SerializeField] private TMP_Text masterVolumeValueText;
        [SerializeField] private Slider musicVolumeSlider;
        [SerializeField] private TMP_Text musicVolumeValueText;
        [SerializeField] private Slider sfxVolumeSlider;
        [SerializeField] private TMP_Text sfxVolumeValueText;
        [SerializeField] private Button muteMusicToggleButton;
        [SerializeField] private TMP_Text muteMusicToggleLabel;
        [SerializeField] private Button muteSfxToggleButton;
        [SerializeField] private TMP_Text muteSfxToggleLabel;
        [SerializeField] private Button testSfxButton;

        [Header("2. Controls Tab")]
        [SerializeField] private Slider steeringSensitivitySlider;
        [SerializeField] private TMP_Text steeringSensitivityValueText;
        [SerializeField] private Button invertReverseSteerToggleButton;
        [SerializeField] private TMP_Text invertReverseSteerToggleLabel;
        [SerializeField] private TMP_Text activeControllerStatusText;

        [Header("3. Graphics Tab (Live URP & QualitySettings)")]
        [SerializeField] private Button qualityPresetButton;
        [SerializeField] private TMP_Text qualityPresetValueText;
        [SerializeField] private Slider renderScaleSlider;
        [SerializeField] private TMP_Text renderScaleValueText;
        [SerializeField] private Button msaaCycleButton;
        [SerializeField] private TMP_Text msaaValueText;
        [SerializeField] private Button shadowsToggleButton;
        [SerializeField] private TMP_Text shadowsValueText;
        [SerializeField] private Button frameRateCapButton;
        [SerializeField] private TMP_Text frameRateCapValueText;

        [Header("4. Gameplay & Driver Identity Tab")]
        [SerializeField] private TMP_InputField playerNameInputField;
        [SerializeField] private Button speedUnitsToggleButton;
        [SerializeField] private TMP_Text speedUnitsToggleLabel;
        [SerializeField] private Button cameraImpactToggleButton;
        [SerializeField] private TMP_Text cameraImpactToggleLabel;
        [SerializeField] private Button dynamicFovToggleButton;
        [SerializeField] private TMP_Text dynamicFovToggleLabel;

        [Header("Navigation & Persistence Buttons")]
        [SerializeField] private Button backHeaderButton;
        [SerializeField] private Button resetDefaultsButton;
        [SerializeField] private Button saveAndCloseButton;

        public event Action OnSettingsClosed;

        private bool _suppressCallbacks;
        public SettingsCategoryTab ActiveTab { get; private set; } = SettingsCategoryTab.Audio;

        private void Awake()
        {
            if (audioTabButton != null)
                audioTabButton.onClick.AddListener(() => SwitchTab(SettingsCategoryTab.Audio));
            if (controlsTabButton != null)
                controlsTabButton.onClick.AddListener(() => SwitchTab(SettingsCategoryTab.Controls));
            if (graphicsTabButton != null)
                graphicsTabButton.onClick.AddListener(() => SwitchTab(SettingsCategoryTab.Graphics));
            if (gameplayTabButton != null)
                gameplayTabButton.onClick.AddListener(() => SwitchTab(SettingsCategoryTab.Gameplay));

            // Audio
            if (masterVolumeSlider != null)
                masterVolumeSlider.onValueChanged.AddListener(HandleMasterChanged);
            if (musicVolumeSlider != null)
                musicVolumeSlider.onValueChanged.AddListener(HandleMusicChanged);
            if (sfxVolumeSlider != null)
                sfxVolumeSlider.onValueChanged.AddListener(HandleSfxChanged);
            if (muteMusicToggleButton != null)
                muteMusicToggleButton.onClick.AddListener(ToggleMuteMusic);
            if (muteSfxToggleButton != null)
                muteSfxToggleButton.onClick.AddListener(ToggleMuteSfx);
            if (testSfxButton != null)
                testSfxButton.onClick.AddListener(() => { GameAudioManager.EnsureInstance()?.PlayMatchVictory(); });

            // Controls
            if (steeringSensitivitySlider != null)
                steeringSensitivitySlider.onValueChanged.AddListener(HandleSteeringSensitivityChanged);
            if (invertReverseSteerToggleButton != null)
                invertReverseSteerToggleButton.onClick.AddListener(ToggleInvertReverseSteer);

            // Graphics
            if (qualityPresetButton != null)
                qualityPresetButton.onClick.AddListener(CycleQualityPreset);
            if (renderScaleSlider != null)
                renderScaleSlider.onValueChanged.AddListener(HandleRenderScaleChanged);
            if (msaaCycleButton != null)
                msaaCycleButton.onClick.AddListener(CycleMsaa);
            if (shadowsToggleButton != null)
                shadowsToggleButton.onClick.AddListener(ToggleRealtimeShadows);
            if (frameRateCapButton != null)
                frameRateCapButton.onClick.AddListener(ToggleFrameRateCap);

            // Gameplay
            if (playerNameInputField != null)
                playerNameInputField.onEndEdit.AddListener(HandleNameEdited);
            if (speedUnitsToggleButton != null)
                speedUnitsToggleButton.onClick.AddListener(ToggleSpeedUnits);
            if (cameraImpactToggleButton != null)
                cameraImpactToggleButton.onClick.AddListener(ToggleCameraImpact);
            if (dynamicFovToggleButton != null)
                dynamicFovToggleButton.onClick.AddListener(ToggleDynamicFov);

            // Header / Footer
            if (backHeaderButton != null)
                backHeaderButton.onClick.AddListener(SaveAndClose);
            if (resetDefaultsButton != null)
                resetDefaultsButton.onClick.AddListener(ResetToDefaults);
            if (saveAndCloseButton != null)
                saveAndCloseButton.onClick.AddListener(SaveAndClose);
        }

        public void OpenSettings()
        {
            GameSettingsManager.Load();
            gameObject.SetActive(true);
            SwitchTab(SettingsCategoryTab.Audio);
            SyncUiFromSettings();
        }

        public void SwitchTab(SettingsCategoryTab tab)
        {
            ActiveTab = tab;
            if (audioTabPanel != null) audioTabPanel.SetActive(tab == SettingsCategoryTab.Audio);
            if (controlsTabPanel != null) controlsTabPanel.SetActive(tab == SettingsCategoryTab.Controls);
            if (graphicsTabPanel != null) graphicsTabPanel.SetActive(tab == SettingsCategoryTab.Graphics);
            if (gameplayTabPanel != null) gameplayTabPanel.SetActive(tab == SettingsCategoryTab.Gameplay);

            StyleCategoryTabButton(audioTabButton, tab == SettingsCategoryTab.Audio);
            StyleCategoryTabButton(controlsTabButton, tab == SettingsCategoryTab.Controls);
            StyleCategoryTabButton(graphicsTabButton, tab == SettingsCategoryTab.Graphics);
            StyleCategoryTabButton(gameplayTabButton, tab == SettingsCategoryTab.Gameplay);
            RefreshLabels();
        }

        private void StyleCategoryTabButton(Button btn, bool active)
        {
            if (btn == null)
                return;

            Image img = btn.GetComponent<Image>();
            if (img != null)
            {
                if (active && activeTabSprite != null)
                {
                    img.sprite = activeTabSprite;
                    img.color = Color.white;
                }
                else if (!active && inactiveTabSprite != null)
                {
                    img.sprite = inactiveTabSprite;
                    img.color = Color.white;
                }
                else
                {
                    img.color = active ? DriftUITheme.BrightYellow : DriftUITheme.ButtonNeutral;
                }
            }

            TMP_Text[] labels = btn.GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < labels.Length; i++)
                labels[i].color = active ? DriftUITheme.TextDarkOnBright : DriftUITheme.TextPrimary;

            Image[] icons = btn.GetComponentsInChildren<Image>(true);
            for (int i = 0; i < icons.Length; i++)
            {
                if (icons[i].gameObject != btn.gameObject)
                    icons[i].color = active ? DriftUITheme.TextDarkOnBright : DriftUITheme.ElectricCyan;
            }
        }

        public void SyncUiFromSettings()
        {
            _suppressCallbacks = true;
            GameSettingsData d = GameSettingsManager.Current;

            if (masterVolumeSlider != null) masterVolumeSlider.value = d.masterVolume;
            if (musicVolumeSlider != null) musicVolumeSlider.value = d.musicVolume;
            if (sfxVolumeSlider != null) sfxVolumeSlider.value = d.sfxVolume;
            if (steeringSensitivitySlider != null) steeringSensitivitySlider.value = d.steeringSensitivity;
            if (renderScaleSlider != null) renderScaleSlider.value = d.renderScale;
            if (playerNameInputField != null) playerNameInputField.text = d.playerDisplayName;

            RefreshLabels();
            _suppressCallbacks = false;
        }

        private void HandleMasterChanged(float val)
        {
            if (_suppressCallbacks) return;
            GameSettingsManager.SetMasterVolume(val, persistNow: false);
            RefreshLabels();
        }

        private void HandleMusicChanged(float val)
        {
            if (_suppressCallbacks) return;
            GameSettingsManager.SetMusicVolume(val, persistNow: false);
            RefreshLabels();
        }

        private void HandleSfxChanged(float val)
        {
            if (_suppressCallbacks) return;
            GameSettingsManager.SetSfxVolume(val, persistNow: false);
            RefreshLabels();
        }

        private void ToggleMuteMusic()
        {
            GameSettingsManager.SetMuteMusic(!GameSettingsManager.MuteMusic, persistNow: true);
            RefreshLabels();
        }

        private void ToggleMuteSfx()
        {
            GameSettingsManager.SetMuteSfx(!GameSettingsManager.MuteSfx, persistNow: true);
            RefreshLabels();
        }

        private void HandleSteeringSensitivityChanged(float val)
        {
            if (_suppressCallbacks) return;
            GameSettingsManager.SetSteeringSensitivity(val, persistNow: false);
            RefreshLabels();
        }

        private void ToggleInvertReverseSteer()
        {
            GameSettingsManager.SetInvertReverseSteer(!GameSettingsManager.InvertReverseSteer, persistNow: true);
            RefreshLabels();
        }

        private void CycleQualityPreset()
        {
            int count = Mathf.Max(1, QualitySettings.names.Length);
            int next = (GameSettingsManager.QualityLevelIndex + 1) % count;
            GameSettingsManager.SetQualityLevelIndex(next, persistNow: true);
            RefreshLabels();
        }

        private void HandleRenderScaleChanged(float val)
        {
            if (_suppressCallbacks) return;
            GameSettingsManager.SetRenderScale(val, persistNow: false);
            RefreshLabels();
        }

        private void CycleMsaa()
        {
            int cur = GameSettingsManager.MsaaSamples;
            int next = cur == 1 ? 2 : (cur == 2 ? 4 : 1);
            GameSettingsManager.SetMsaaSamples(next, persistNow: true);
            RefreshLabels();
        }

        private void ToggleRealtimeShadows()
        {
            GameSettingsManager.SetRealtimeShadows(!GameSettingsManager.RealtimeShadows, persistNow: true);
            RefreshLabels();
        }

        private void ToggleFrameRateCap()
        {
            int next = GameSettingsManager.FrameRateCap >= 30 ? -1 : 60;
            GameSettingsManager.SetFrameRateCap(next, persistNow: true);
            RefreshLabels();
        }

        private void ToggleSpeedUnits()
        {
            GameSettingsManager.SetUseMphSpeedUnits(!GameSettingsManager.UseMphSpeedUnits, persistNow: true);
            RefreshLabels();
        }

        private void ToggleCameraImpact()
        {
            GameSettingsManager.SetCameraImpactFeedback(!GameSettingsManager.CameraImpactFeedback, persistNow: true);
            RefreshLabels();
        }

        private void ToggleDynamicFov()
        {
            GameSettingsManager.SetDynamicSpeedFov(!GameSettingsManager.DynamicSpeedFov, persistNow: true);
            RefreshLabels();
        }

        private void HandleNameEdited(string raw)
        {
            if (_suppressCallbacks) return;
            GameSettingsManager.SetPlayerDisplayName(raw, persistNow: true);
            if (playerNameInputField != null)
                playerNameInputField.text = GameSettingsManager.PlayerDisplayName;

            if (NetworkPlayer.Local != null)
                NetworkPlayer.Local.RequestSetPlayerName(GameSettingsManager.PlayerDisplayName);
        }

        public void ResetToDefaults()
        {
            GameSettingsManager.ResetToDefaults(persistNow: true);
            SyncUiFromSettings();
        }

        public void SaveAndClose()
        {
            if (playerNameInputField != null && !string.IsNullOrWhiteSpace(playerNameInputField.text))
                GameSettingsManager.SetPlayerDisplayName(playerNameInputField.text, persistNow: false);

            GameSettingsManager.Save();

            if (NetworkPlayer.Local != null)
                NetworkPlayer.Local.RequestSetPlayerName(GameSettingsManager.PlayerDisplayName);

            gameObject.SetActive(false);
            OnSettingsClosed?.Invoke();
        }

        private static void StyleToggleButton(Button btn, TMP_Text label, bool isOn, string onText = "ON", string offText = "OFF")
        {
            if (label != null)
            {
                label.text = isOn ? onText : offText;
                label.color = isOn ? DriftUITheme.TextDarkOnBright : DriftUITheme.TextPrimary;
            }
            if (btn != null)
            {
                Image img = btn.GetComponent<Image>();
                if (img != null)
                    img.color = isOn ? DriftUITheme.ElectricCyan : DriftUITheme.ButtonNeutral;
            }
        }

        private void RefreshLabels()
        {
            GameSettingsData d = GameSettingsManager.Current;

            // Audio
            if (masterVolumeValueText != null)
                masterVolumeValueText.SetText("{0:0}%", Mathf.Round(d.masterVolume * 100f));
            if (musicVolumeValueText != null)
                musicVolumeValueText.SetText("{0:0}%", Mathf.Round(d.musicVolume * 100f));
            if (sfxVolumeValueText != null)
                sfxVolumeValueText.SetText("{0:0}%", Mathf.Round(d.sfxVolume * 100f));

            StyleToggleButton(muteMusicToggleButton, muteMusicToggleLabel, d.muteMusic, "MUTED", "OFF");
            StyleToggleButton(muteSfxToggleButton, muteSfxToggleLabel, d.muteSfx, "MUTED", "OFF");

            // Controls
            if (steeringSensitivityValueText != null)
                steeringSensitivityValueText.SetText("{0:0}%", Mathf.Round(d.steeringSensitivity * 100f));
            StyleToggleButton(invertReverseSteerToggleButton, invertReverseSteerToggleLabel, d.invertReverseSteer, "ON", "OFF");

            if (activeControllerStatusText != null)
            {
                string gpName = Gamepad.current != null ? Gamepad.current.displayName : "None Connected";
                activeControllerStatusText.text = "ACTIVE INPUT: Keyboard (WASD / Arrows / Space / R)  •  Gamepad: " + gpName;
            }

            // Graphics
            if (qualityPresetValueText != null)
            {
                string qName = (QualitySettings.names != null && d.qualityLevelIndex >= 0 && d.qualityLevelIndex < QualitySettings.names.Length)
                    ? QualitySettings.names[d.qualityLevelIndex].ToUpperInvariant()
                    : "HIGH";
                qualityPresetValueText.text = d.qualityLevelIndex == 0 ? ("FAST (" + qName + ")") : ("HIGH (" + qName + ")");
            }
            if (renderScaleValueText != null)
                renderScaleValueText.SetText("{0:0}%", Mathf.Round(d.renderScale * 100f));
            if (msaaValueText != null)
                msaaValueText.text = d.msaaSamples <= 1 ? "OFF (1x)" : (d.msaaSamples + "x MSAA");

            StyleToggleButton(shadowsToggleButton, shadowsValueText, d.realtimeShadows, "SOFT SHADOWS", "OFF");
            if (frameRateCapValueText != null)
                frameRateCapValueText.text = d.frameRateCap >= 30 ? (d.frameRateCap + " FPS CAP") : "VSYNC / UNLIMITED";

            // Gameplay
            StyleToggleButton(speedUnitsToggleButton, speedUnitsToggleLabel, d.useMphSpeedUnits, "MPH", "KM/H");
            StyleToggleButton(cameraImpactToggleButton, cameraImpactToggleLabel, d.cameraImpactFeedback, "ON", "OFF");
            StyleToggleButton(dynamicFovToggleButton, dynamicFovToggleLabel, d.dynamicSpeedFov, "ON", "OFF");
        }
    }
}
