using DriftDelivery.Network;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DriftDelivery
{
    public enum MainMenuScreen
    {
        OpeningHub = 0,
        Garage = 1,
        CareerStats = 2,
        Settings = 3,
        Multiplayer = 4
    }

    /// <summary>
    /// Phase 7 MainMenu.unity master shell controller.
    /// Coordinates the 3D hero vehicle showcase, Play Solo, Online 1v1 Multiplayer, 3D Vehicle Garage,
    /// Career Statistics, 4-Tab Functional Settings, Driver Profile & Career Overview cards, and Exit button.
    /// </summary>
    [DisallowMultipleComponent]
    public class SoloMainMenuUI : MonoBehaviour
    {
        [Header("Scene & Panel Roots")]
        [SerializeField] private string citySceneName = "City";
        [SerializeField] private GameObject openingHubPanel;
        [SerializeField] private GarageUI garageUI;
        [SerializeField] private CareerStatsUI careerStatsUI;
        [SerializeField] private SettingsUI settingsUI;
        [SerializeField] private NetworkLobbyUI multiplayerLobbyUI;
        [SerializeField] private MenuShowroomController showroom;
        [SerializeField] private CanvasGroup transitionFadeGroup;

        [Header("Opening Hub Status Readouts (Legacy + Structured Cards)")]
        [SerializeField] private TMP_Text selectedVehicleText;
        [SerializeField] private TMP_Text careerStatsText;
        [SerializeField] private TMP_Text playerProfileBadgeText;

        [Header("Top-Right Driver Profile Card")]
        [SerializeField] private TMP_Text driverNameText;
        [SerializeField] private TMP_Text driverLevelText;
        [SerializeField] private TMP_Text driverXpText;
        [SerializeField] private RectTransform driverXpFillRect;

        [Header("Bottom-Left Career Overview Card")]
        [SerializeField] private TMP_Text overviewTotalDeliveriesText;
        [SerializeField] private TMP_Text overviewTotalScoreText;
        [SerializeField] private TMP_Text overviewBestTimeText;

        [Header("Primary Navigation Buttons")]
        [SerializeField] private Button startSoloButton;
        [SerializeField] private Button openMultiplayerButton;
        [SerializeField] private Button openGarageButton;
        [SerializeField] private Button openCareerStatsButton;
        [SerializeField] private Button openSettingsButton;
        [SerializeField] private Button exitGameButton;

        [Header("Legacy Quick-Select Compatibility Hooks")]
        [SerializeField] private Button selectSedanButton;
        [SerializeField] private Button selectHatchbackButton;
        [SerializeField] private Button resetSaveButton;

        public MainMenuScreen CurrentScreen { get; private set; } = MainMenuScreen.OpeningHub;

        private void Awake()
        {
            Time.timeScale = 1f;
            GameSettingsManager.Load();
            GameAudioManager.EnsureInstance();

            if (startSoloButton != null)
                startSoloButton.onClick.AddListener(StartSoloGame);
            if (openMultiplayerButton != null)
                openMultiplayerButton.onClick.AddListener(OpenMultiplayer);
            if (openGarageButton != null)
                openGarageButton.onClick.AddListener(OpenGarage);
            if (openCareerStatsButton != null)
                openCareerStatsButton.onClick.AddListener(OpenCareerStats);
            if (openSettingsButton != null)
                openSettingsButton.onClick.AddListener(OpenSettings);
            if (exitGameButton != null)
            {
#if UNITY_WEBGL && !UNITY_EDITOR
                exitGameButton.gameObject.SetActive(false);
#else
                exitGameButton.onClick.AddListener(ExitApplication);
#endif
            }

            if (selectSedanButton != null)
                selectSedanButton.onClick.AddListener(() => ChooseVehicle(0));
            if (selectHatchbackButton != null)
                selectHatchbackButton.onClick.AddListener(() => ChooseVehicle(1));
            if (resetSaveButton != null)
                resetSaveButton.onClick.AddListener(ResetCareerProgress);

            if (garageUI != null)
            {
                garageUI.OnVehicleConfirmed += _ => RefreshDisplay();
                garageUI.OnGarageClosed += ReturnToOpeningHubFromSubScreen;
            }

            if (careerStatsUI != null)
            {
                careerStatsUI.OnCareerReset += RefreshDisplay;
                careerStatsUI.OnCareerStatsClosed += ReturnToOpeningHubFromSubScreen;
            }

            if (settingsUI != null)
            {
                settingsUI.OnSettingsClosed += ReturnToOpeningHubFromSubScreen;
            }
        }

        private void Start()
        {
            GameSettingsManager.OnSettingsChanged += RefreshDisplay;
            RefreshDisplay();

            if (multiplayerLobbyUI != null && multiplayerLobbyUI.IsMultiplayerPanelOpen)
            {
                CurrentScreen = MainMenuScreen.Multiplayer;
                if (openingHubPanel != null) openingHubPanel.SetActive(false);
            }
            else
            {
                OpenMainHub(playFade: true);
            }
        }

        private void OnDestroy()
        {
            GameSettingsManager.OnSettingsChanged -= RefreshDisplay;
        }

        public void OpenMainHub(bool playFade = true)
        {
            CurrentScreen = MainMenuScreen.OpeningHub;
            if (garageUI != null) garageUI.gameObject.SetActive(false);
            if (careerStatsUI != null) careerStatsUI.gameObject.SetActive(false);
            if (settingsUI != null) settingsUI.gameObject.SetActive(false);
            if (multiplayerLobbyUI != null && multiplayerLobbyUI.IsMultiplayerPanelOpen)
                multiplayerLobbyUI.ShowMultiplayerPanel(false);

            if (openingHubPanel != null)
                openingHubPanel.SetActive(true);

            if (showroom != null)
            {
                showroom.SetGarageInspectionMode(false);
                showroom.SetPreviewVehicle(SoloSessionConfig.SelectedVehicleVariantIndex, playPop: false);
            }

            RefreshDisplay();
            if (playFade)
                TriggerQuickScreenFade();
        }

        public void OpenGarage()
        {
            CurrentScreen = MainMenuScreen.Garage;
            if (multiplayerLobbyUI != null && multiplayerLobbyUI.IsMultiplayerPanelOpen)
                multiplayerLobbyUI.ShowMultiplayerPanel(false);
            if (openingHubPanel != null) openingHubPanel.SetActive(false);
            if (careerStatsUI != null) careerStatsUI.gameObject.SetActive(false);
            if (settingsUI != null) settingsUI.gameObject.SetActive(false);

            if (garageUI != null)
                garageUI.OpenGarage();

            TriggerQuickScreenFade();
        }

        public void OpenCareerStats()
        {
            CurrentScreen = MainMenuScreen.CareerStats;
            if (multiplayerLobbyUI != null && multiplayerLobbyUI.IsMultiplayerPanelOpen)
                multiplayerLobbyUI.ShowMultiplayerPanel(false);
            if (openingHubPanel != null) openingHubPanel.SetActive(false);
            if (garageUI != null) garageUI.gameObject.SetActive(false);
            if (settingsUI != null) settingsUI.gameObject.SetActive(false);

            if (careerStatsUI != null)
                careerStatsUI.OpenCareerStats();

            TriggerQuickScreenFade();
        }

        public void OpenSettings()
        {
            CurrentScreen = MainMenuScreen.Settings;
            if (multiplayerLobbyUI != null && multiplayerLobbyUI.IsMultiplayerPanelOpen)
                multiplayerLobbyUI.ShowMultiplayerPanel(false);
            if (openingHubPanel != null) openingHubPanel.SetActive(false);
            if (garageUI != null) garageUI.gameObject.SetActive(false);
            if (careerStatsUI != null) careerStatsUI.gameObject.SetActive(false);

            if (settingsUI != null)
                settingsUI.OpenSettings();

            TriggerQuickScreenFade();
        }

        public void OpenMultiplayer()
        {
            CurrentScreen = MainMenuScreen.Multiplayer;
            if (garageUI != null) garageUI.gameObject.SetActive(false);
            if (careerStatsUI != null) careerStatsUI.gameObject.SetActive(false);
            if (settingsUI != null) settingsUI.gameObject.SetActive(false);

            if (multiplayerLobbyUI != null)
                multiplayerLobbyUI.ShowMultiplayerPanel(true);

            TriggerQuickScreenFade();
        }

        private void ReturnToOpeningHubFromSubScreen()
        {
            OpenMainHub(playFade: true);
        }

        public void ChooseVehicle(int index)
        {
            SoloSessionConfig.SelectedVehicleVariantIndex = Mathf.Clamp(index, 0, 1);
            SoloSessionConfig.HasExplicitSelection = true;
            if (showroom != null)
                showroom.SetPreviewVehicle(SoloSessionConfig.SelectedVehicleVariantIndex, playPop: true);
            RefreshDisplay();
        }

        public void StartSoloGame()
        {
            SoloSessionConfig.HasExplicitSelection = true;
            SceneManager.LoadScene(citySceneName);
        }

        public void ResetCareerProgress()
        {
            DeliverySaveSystem.DeleteSave();
            RefreshDisplay();
            if (careerStatsUI != null && careerStatsUI.gameObject.activeSelf)
                careerStatsUI.RefreshStats();
        }

        public void ExitApplication()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#elif !UNITY_WEBGL
            Application.Quit();
#endif
        }

        public void RefreshDisplay()
        {
            bool isHatch = SoloSessionConfig.SelectedVehicleVariantIndex == 1;
            if (selectedVehicleText != null)
            {
                selectedVehicleText.text = isHatch
                    ? "ACTIVE: SPORTS HATCHBACK"
                    : "ACTIVE: SPORTS SEDAN";
            }

            string driverName = GameSettingsManager.PlayerDisplayName;
            if (playerProfileBadgeText != null)
                playerProfileBadgeText.text = "DRIVER: " + driverName;
            if (driverNameText != null)
                driverNameText.text = driverName;

            DeliverySaveData save = DeliverySaveSystem.Load();

            // Driver Profile Rank & XP derived directly from career score & deliveries
            int totalXp = Mathf.Max(0, save.totalScore + save.totalDeliveries * 250);
            const int xpPerLevel = 2500;
            int level = 1 + (totalXp / xpPerLevel);
            int levelXp = totalXp % xpPerLevel;

            if (driverLevelText != null)
                driverLevelText.text = "Lv. " + level;
            if (driverXpText != null)
                driverXpText.text = string.Format("{0:N0} / {1:N0}", levelXp, xpPerLevel);
            if (driverXpFillRect != null)
            {
                Vector2 max = driverXpFillRect.anchorMax;
                max.x = Mathf.Clamp(Mathf.Max(0.08f, (float)levelXp / xpPerLevel), 0f, 1f);
                driverXpFillRect.anchorMax = max;
            }

            // Structured 3-column Career Overview Card
            if (overviewTotalDeliveriesText != null)
                overviewTotalDeliveriesText.text = string.Format("{0:N0}", save.totalDeliveries);
            if (overviewTotalScoreText != null)
                overviewTotalScoreText.text = string.Format("{0:N0}", save.totalScore);
            if (overviewBestTimeText != null)
            {
                if (save.bestDeliveryTimeSeconds > 0.01f)
                {
                    int mins = Mathf.FloorToInt(save.bestDeliveryTimeSeconds / 60f);
                    float secs = save.bestDeliveryTimeSeconds % 60f;
                    overviewBestTimeText.text = string.Format("{0:00}:{1:00.00}", mins, secs);
                }
                else
                {
                    overviewBestTimeText.text = "--:--.--";
                }
            }

            if (careerStatsText != null)
            {
                string bestTime = save.bestDeliveryTimeSeconds > 0.01f
                    ? string.Format("{0:0.00}s", save.bestDeliveryTimeSeconds)
                    : "--";

                careerStatsText.text = string.Format(
                    "CAREER: {0:N0} PTS  |  {1} DELIVERIES  |  BEST: {2:N0} PTS ({3})",
                    save.totalScore,
                    save.totalDeliveries,
                    save.bestDeliveryScore,
                    bestTime
                );
            }
        }

        private void TriggerQuickScreenFade()
        {
            if (transitionFadeGroup == null || !isActiveAndEnabled)
                return;

            StopAllCoroutines();
            StartCoroutine(DriftUITheme.TweenUnscaled(0.20f, t =>
            {
                if (transitionFadeGroup != null)
                    transitionFadeGroup.alpha = Mathf.Lerp(0.34f, 0f, t);
            }));
        }
    }
}
