using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace DriftDelivery
{
    /// <summary>
    /// Production-style arcade racing & parcel delivery HUD built with TextMeshPro.
    /// Dynamically binds to DeliveryGameManager and whichever vehicle variant (Sedan or Hatchback) is active.
    /// Uses a fixed circular notification queue and pooled score popups for zero WebGL GC churn.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryHUD : MonoBehaviour
    {
        private struct BannerEntry
        {
            public string message;
            public Color color;
            public float duration;
        }

        [Header("Core References")]
        [SerializeField] private DeliveryGameManager gameManager;
        [SerializeField] private DriftDebugHUD optionalDeveloperHud;
        [SerializeField] private Camera worldCamera;
        [SerializeField] private GameObject gameplayHudRoot;

        [Header("Top Bar — Score, Deliveries & Countdown Timer")]
        [SerializeField] private TMP_Text totalScoreText;
        [SerializeField] private TMP_Text scoreSubBreakdownText;
        [SerializeField] private TMP_Text deliveryCountText;
        [SerializeField] private TMP_Text timerLabelText;
        [SerializeField] private TMP_Text timerValueText;
        [SerializeField] private Image timerFillBar;
        [SerializeField] private Button topPauseButton;

        [Header("Objective Card — Instruction, Destination & Distance")]
        [SerializeField] private TMP_Text objectiveInstructionText;
        [SerializeField] private TMP_Text destinationNameText;
        [SerializeField] private TMP_Text destinationDistrictText;
        [SerializeField] private TMP_Text distanceValueText;
        [SerializeField] private Image objectiveAccentStrip;

        [Header("Lower Cluster — Circular Dial Speedometer, Drift Score & Combo")]
        [SerializeField] private TMP_Text speedValueText;
        [SerializeField] private TMP_Text speedUnitAndGearText;
        [SerializeField] private Image speedoRadialArcFill;
        [SerializeField] private TMP_Text activeVehicleLabelText;
        [SerializeField] private GameObject driftCalloutRoot;
        [SerializeField] private TMP_Text liveDriftScoreText;
        [SerializeField] private TMP_Text comboMultiplierText;

        [Header("Notifications, Breakdown & Pooled Score Popups")]
        [SerializeField] private Image notificationBannerBg;
        [SerializeField] private TMP_Text notificationBannerText;
        [SerializeField] private CanvasGroup notificationCanvasGroup;
        [SerializeField] private GameObject gradeSummaryPanel;
        [SerializeField] private TMP_Text gradeBadgeText;
        [SerializeField] private TMP_Text gradeSummaryDetailsText;
        [SerializeField] private RectTransform[] pooledPopupRoots;
        [SerializeField] private TMP_Text[] pooledPopupTexts;

        [Header("Pause & In-Scene Solo Menu Overlays")]
        [SerializeField] private GameObject pausePanelRoot;
        [SerializeField] private TMP_Text pauseCareerStatsText;
        [SerializeField] private Button resumeButton;
        [SerializeField] private Button switchCarButton;
        [SerializeField] private Button restartButton;
        [SerializeField] private Button mainMenuButton;

        [SerializeField] private GameObject inSceneMenuPanelRoot;
        [SerializeField] private TMP_Text inSceneMenuStatsText;
        [SerializeField] private Button selectSedanButton;
        [SerializeField] private Button selectHatchbackButton;
        [SerializeField] private Button startSoloFromOverlayButton;

        [Header("Refresh Tuning")]
        [SerializeField] [Range(0.02f, 0.12f)] private float telemetryRefreshInterval = 0.033f;

        private static Color PickupAccentColor => DriftUITheme.WarningYellow;
        private static Color DeliveryAccentColor => DriftUITheme.EmeraldSuccess;
        private static Color TimerSafeColor => DriftUITheme.TextPrimary;
        private static Color TimerUrgentColor => DriftUITheme.FailureRed;
        private static Color DriftActiveColor => DriftUITheme.ArcadeOrange;
        private static Color ComboActiveColor => DriftUITheme.NeonCyan;
        private static Color NeutralDimColor => DriftUITheme.TextSecondary;

        private readonly BannerEntry[] _bannerQueue = new BannerEntry[8];
        private int _bannerHead;
        private int _bannerCount;
        private float _activeBannerTimer;
        private float _activeBannerDuration = 1f;

        private readonly float[] _popupTimers = new float[6];
        private readonly Vector2[] _popupBaseAnchoredPos = new Vector2[6];
        private int _nextPopupCursor;

        private CarController _boundCar;
        private DriftScorer _boundDriftScorer;
        private InputAction _toggleDebugHudAction;
        private RectTransform _canvasRect;
        private float _refreshTimer;
        private float _comboPunchTimer;
        private float _gradeCardTimer;
        private int _lastSoloWarningSecond = -1;

        public string CurrentBannerMessage { get; private set; } = string.Empty;
        public string LastQueuedBannerMessage { get; private set; } = string.Empty;
        public int NotificationsDisplayedCount { get; private set; }
        public int ScorePopupsShownCount { get; private set; }
        public CarController BoundVehicle => _boundCar;

        private void Awake()
        {
            Canvas rootCanvas = GetComponentInParent<Canvas>();
            if (rootCanvas != null)
                _canvasRect = rootCanvas.GetComponent<RectTransform>();

            _toggleDebugHudAction = new InputAction("ToggleDeveloperHUD", InputActionType.Button, "<Keyboard>/f3");
            _toggleDebugHudAction.performed += HandleToggleDeveloperHud;

            WireUiButtons();
        }

        private void OnEnable()
        {
            _toggleDebugHudAction?.Enable();
        }

        private void OnDisable()
        {
            _toggleDebugHudAction?.Disable();
        }

        private void Start()
        {
            if (gameManager == null)
                gameManager = FindAnyObjectByType<DeliveryGameManager>();
            if (worldCamera == null)
                worldCamera = Camera.main;
            if (optionalDeveloperHud == null)
                optionalDeveloperHud = FindAnyObjectByType<DriftDebugHUD>();

            // Hide developer debug overlay by default during production city gameplay (F3 toggles it cleanly)
            if (optionalDeveloperHud != null)
                optionalDeveloperHud.gameObject.SetActive(false);

            HideInitialTransientWidgets();
            BindGameManager(gameManager);
            RefreshAllImmediate();
        }

        private void OnDestroy()
        {
            if (_toggleDebugHudAction != null)
            {
                _toggleDebugHudAction.performed -= HandleToggleDeveloperHud;
                _toggleDebugHudAction.Dispose();
                _toggleDebugHudAction = null;
            }

            UnbindGameManager(gameManager);
            UnbindDriftScorer(_boundDriftScorer);
        }

        public void BindGameManager(DeliveryGameManager manager)
        {
            if (gameManager != null)
                UnbindGameManager(gameManager);

            gameManager = manager;
            if (gameManager == null)
                return;

            gameManager.OnGameStateChanged += HandleGameStateChanged;
            gameManager.OnActiveVehicleChanged += HandleActiveVehicleChanged;
            gameManager.OnObjectiveChanged += HandleObjectiveChanged;
            gameManager.OnDeliveryCompleted += HandleDeliveryCompleted;
            gameManager.OnNotificationBanner += EnqueueNotification;
            gameManager.OnScorePopup += ShowScorePopup;
            gameManager.OnCareerSaveUpdated += HandleCareerSaveUpdated;

            if (gameManager.ActiveVehicle != null)
                HandleActiveVehicleChanged(gameManager.ActiveVehicle);

            HandleGameStateChanged(gameManager.GameState);
            if (gameManager.CurrentObjective != null)
                HandleObjectiveChanged(gameManager.CurrentObjective);
        }

        private void UnbindGameManager(DeliveryGameManager manager)
        {
            if (manager == null)
                return;

            manager.OnGameStateChanged -= HandleGameStateChanged;
            manager.OnActiveVehicleChanged -= HandleActiveVehicleChanged;
            manager.OnObjectiveChanged -= HandleObjectiveChanged;
            manager.OnDeliveryCompleted -= HandleDeliveryCompleted;
            manager.OnNotificationBanner -= EnqueueNotification;
            manager.OnScorePopup -= ShowScorePopup;
            manager.OnCareerSaveUpdated -= HandleCareerSaveUpdated;
        }

        private void HandleActiveVehicleChanged(CarController newCar)
        {
            UnbindDriftScorer(_boundDriftScorer);
            _boundCar = newCar;
            _boundDriftScorer = newCar != null ? newCar.GetComponent<DriftScorer>() : null;
            BindDriftScorer(_boundDriftScorer);

            if (activeVehicleLabelText != null && _boundCar != null)
            {
                bool isHatch = _boundCar.name.IndexOf("Hatch", System.StringComparison.OrdinalIgnoreCase) >= 0;
                activeVehicleLabelText.text = isHatch ? "CAR: HATCHBACK [V]" : "CAR: SPORTS SEDAN [V]";
            }

            RefreshTelemetry();
        }

        private void BindDriftScorer(DriftScorer scorer)
        {
            if (scorer == null)
                return;

            scorer.OnDriftComboIncreased -= HandleComboIncreased;
            scorer.OnDriftComboIncreased += HandleComboIncreased;
        }

        private void UnbindDriftScorer(DriftScorer scorer)
        {
            if (scorer == null)
                return;

            scorer.OnDriftComboIncreased -= HandleComboIncreased;
        }

        private void HandleComboIncreased(float newCombo, bool isChain)
        {
            _comboPunchTimer = 0.28f;
        }

        private void HandleGameStateChanged(SoloGameState state)
        {
            bool showGameplay = state == SoloGameState.Playing || state == SoloGameState.Paused;
            if (gameplayHudRoot != null)
                gameplayHudRoot.SetActive(showGameplay);

            if (pausePanelRoot != null)
                pausePanelRoot.SetActive(state == SoloGameState.Paused);

            if (inSceneMenuPanelRoot != null)
                inSceneMenuPanelRoot.SetActive(state == SoloGameState.MainMenuOverlay);

            if (state == SoloGameState.Paused || state == SoloGameState.MainMenuOverlay)
                RefreshCareerStatsText();
        }

        private void HandleObjectiveChanged(DeliveryObjective objective)
        {
            RefreshObjectivePanel(objective);
        }

        private void HandleDeliveryCompleted(DeliveryScoreBreakdown breakdown)
        {
            if (gradeSummaryPanel == null)
                return;

            _gradeCardTimer = 3.5f;
            gradeSummaryPanel.SetActive(true);
            gradeSummaryPanel.transform.localScale = Vector3.one * 0.88f;
            if (isActiveAndEnabled)
            {
                StartCoroutine(DriftUITheme.TweenUnscaled(0.24f, t =>
                {
                    if (gradeSummaryPanel != null)
                        gradeSummaryPanel.transform.localScale = Vector3.LerpUnclamped(Vector3.one * 0.88f, Vector3.one, t);
                }, DriftUITheme.OutBack));
            }

            if (gradeBadgeText != null)
            {
                gradeBadgeText.text = breakdown.isPerfectDelivery
                    ? "GOLD+ PERFECT"
                    : breakdown.grade.ToString().ToUpperInvariant();

                switch (breakdown.grade)
                {
                    case DeliveryGrade.Gold:
                        gradeBadgeText.color = new Color(1.00f, 0.84f, 0.22f, 1f);
                        break;
                    case DeliveryGrade.Silver:
                        gradeBadgeText.color = new Color(0.84f, 0.90f, 0.98f, 1f);
                        break;
                    default:
                        gradeBadgeText.color = new Color(0.90f, 0.58f, 0.34f, 1f);
                        break;
                }
            }

            if (gradeSummaryDetailsText != null)
            {
                int driftAndCombo = breakdown.routeDriftBonusPoints + breakdown.comboBonusPoints;
                gradeSummaryDetailsText.text = string.Format(
                    "Base +{0}  |  Speed +{1}  |  Drift Style +{2}  |  Clean +{3}  ({4:0.0}s)",
                    breakdown.baseDeliveryPoints,
                    breakdown.speedBonusPoints,
                    driftAndCombo,
                    breakdown.cleanDrivingBonusPoints,
                    breakdown.completionTimeSeconds
                );
            }
        }

        private void HandleCareerSaveUpdated(DeliverySaveData saveData)
        {
            RefreshCareerStatsText();
        }

        public void EnqueueNotification(string message, Color color, float duration = 1.25f)
        {
            if (string.IsNullOrEmpty(message))
                return;

            LastQueuedBannerMessage = message;

            // If no banner is currently playing, display immediately
            if (_activeBannerTimer <= 0.02f && _bannerCount == 0)
            {
                DisplayBannerImmediate(message, color, duration);
                return;
            }

            if (_bannerCount >= _bannerQueue.Length)
                return;

            int tail = (_bannerHead + _bannerCount) % _bannerQueue.Length;
            _bannerQueue[tail] = new BannerEntry
            {
                message = message,
                color = color,
                duration = Mathf.Max(0.35f, duration)
            };
            _bannerCount++;
        }

        private void DisplayBannerImmediate(string message, Color color, float duration)
        {
            CurrentBannerMessage = message;
            NotificationsDisplayedCount++;
            _activeBannerDuration = Mathf.Max(0.35f, duration);
            _activeBannerTimer = _activeBannerDuration;

            if (notificationBannerBg != null)
            {
                Color bgTint = color;
                bgTint.a = 0.95f;
                notificationBannerBg.color = bgTint;
            }

            if (notificationBannerText != null)
            {
                notificationBannerText.text = message;
                notificationBannerText.color = notificationBannerBg != null ? Color.white : color;
                notificationBannerText.rectTransform.localScale = Vector3.one * 1.18f;
            }

            if (notificationCanvasGroup != null)
                notificationCanvasGroup.alpha = 1f;
        }

        public void ShowScorePopup(int points, Vector3 worldPos, string label)
        {
            if (pooledPopupRoots == null || pooledPopupTexts == null || pooledPopupRoots.Length == 0)
                return;

            int count = Mathf.Min(pooledPopupRoots.Length, Mathf.Min(pooledPopupTexts.Length, _popupTimers.Length));
            if (count == 0)
                return;

            int slot = _nextPopupCursor % count;
            _nextPopupCursor++;
            ScorePopupsShownCount++;

            RectTransform rt = pooledPopupRoots[slot];
            TMP_Text txt = pooledPopupTexts[slot];
            if (rt == null || txt == null)
                return;

            Vector2 anchoredPos = new Vector2(0f, 110f);
            if (worldCamera == null)
                worldCamera = Camera.main;

            if (worldCamera != null && _canvasRect != null)
            {
                Vector3 screenPt = worldCamera.WorldToScreenPoint(worldPos);
                if (screenPt.z > 0.5f)
                {
                    Vector2 localPt;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_canvasRect, screenPt, null, out localPt))
                    {
                        Vector2 half = _canvasRect.rect.size * 0.36f;
                        anchoredPos.x = Mathf.Clamp(localPt.x, -half.x, half.x);
                        anchoredPos.y = Mathf.Clamp(localPt.y, -half.y * 0.5f, half.y);
                    }
                }
            }

            _popupBaseAnchoredPos[slot] = anchoredPos;
            _popupTimers[slot] = 1.25f;

            rt.anchoredPosition = anchoredPos;
            rt.localScale = Vector3.one * 1.15f;
            rt.gameObject.SetActive(true);

            txt.text = string.IsNullOrEmpty(label)
                ? string.Format("+{0}", points)
                : string.Format("+{0} {1}", points, label);
            txt.color = new Color(1.00f, 0.88f, 0.25f, 1f);
        }

        private void Update()
        {
            float unscaledDt = Time.unscaledDeltaTime;
            AnimateNotificationsAndPopups(unscaledDt);

            _refreshTimer += unscaledDt;
            if (_refreshTimer < telemetryRefreshInterval)
                return;

            _refreshTimer = 0f;
            RefreshTelemetry();
        }

        private void AnimateNotificationsAndPopups(float dt)
        {
            if (_comboPunchTimer > 0f)
            {
                _comboPunchTimer = Mathf.Max(0f, _comboPunchTimer - dt);
                if (comboMultiplierText != null)
                {
                    float s = 1f + Mathf.Sin((_comboPunchTimer / 0.28f) * Mathf.PI) * 0.25f;
                    comboMultiplierText.rectTransform.localScale = new Vector3(s, s, 1f);
                }
            }
            else if (comboMultiplierText != null)
            {
                comboMultiplierText.rectTransform.localScale = Vector3.one;
            }

            if (_activeBannerTimer > 0f)
            {
                _activeBannerTimer = Mathf.Max(0f, _activeBannerTimer - dt);
                if (notificationBannerText != null)
                {
                    notificationBannerText.rectTransform.localScale = Vector3.Lerp(
                        notificationBannerText.rectTransform.localScale,
                        Vector3.one,
                        dt * 14f
                    );
                }
                if (notificationCanvasGroup != null)
                {
                    float fade = Mathf.Clamp01((_activeBannerTimer / _activeBannerDuration) * 2.8f);
                    notificationCanvasGroup.alpha = fade;
                }

                if (_activeBannerTimer <= 0f && _bannerCount > 0)
                {
                    BannerEntry next = _bannerQueue[_bannerHead];
                    _bannerHead = (_bannerHead + 1) % _bannerQueue.Length;
                    _bannerCount--;
                    DisplayBannerImmediate(next.message, next.color, next.duration);
                }
            }

            if (_gradeCardTimer > 0f)
            {
                _gradeCardTimer = Mathf.Max(0f, _gradeCardTimer - dt);
                if (_gradeCardTimer <= 0f && gradeSummaryPanel != null)
                    gradeSummaryPanel.SetActive(false);
            }

            if (pooledPopupRoots != null && pooledPopupTexts != null)
            {
                int count = Mathf.Min(pooledPopupRoots.Length, Mathf.Min(pooledPopupTexts.Length, _popupTimers.Length));
                for (int i = 0; i < count; i++)
                {
                    if (_popupTimers[i] <= 0f)
                        continue;

                    _popupTimers[i] = Mathf.Max(0f, _popupTimers[i] - dt);
                    RectTransform rt = pooledPopupRoots[i];
                    TMP_Text txt = pooledPopupTexts[i];
                    if (rt == null || txt == null)
                        continue;

                    float progress = 1f - (_popupTimers[i] / 1.25f);
                    rt.anchoredPosition = _popupBaseAnchoredPos[i] + new Vector2(0f, progress * 58f);
                    rt.localScale = Vector3.Lerp(rt.localScale, Vector3.one, dt * 10f);

                    Color c = txt.color;
                    c.a = Mathf.Clamp01((1f - progress) * 2.0f);
                    txt.color = c;

                    if (_popupTimers[i] <= 0f)
                        rt.gameObject.SetActive(false);
                }
            }
        }

        public void RefreshAllImmediate()
        {
            if (gameManager != null && gameManager.ActiveVehicle != null && _boundCar != gameManager.ActiveVehicle)
                HandleActiveVehicleChanged(gameManager.ActiveVehicle);

            if (gameManager != null)
                RefreshObjectivePanel(gameManager.CurrentObjective);

            RefreshTelemetry();
            RefreshCareerStatsText();
        }

        private void RefreshObjectivePanel(DeliveryObjective obj)
        {
            if (obj == null || obj.ActiveTargetPoint == null)
            {
                if (objectiveInstructionText != null)
                    objectiveInstructionText.text = "AWAITING DISPATCH";
                if (destinationNameText != null)
                    destinationNameText.text = "Scanning City...";
                if (destinationDistrictText != null)
                    destinationDistrictText.text = string.Empty;
                return;
            }

            bool isDelivery = obj.Stage == ObjectiveStage.DeliverParcel;
            Color accent = isDelivery ? DeliveryAccentColor : PickupAccentColor;

            if (objectiveInstructionText != null)
            {
                objectiveInstructionText.text = obj.ObjectiveTypeLabel;
                objectiveInstructionText.color = accent;
            }

            if (objectiveAccentStrip != null)
                objectiveAccentStrip.color = accent;

            if (destinationNameText != null)
                destinationNameText.text = obj.ActiveTargetName;

            if (destinationDistrictText != null)
                destinationDistrictText.text = string.IsNullOrEmpty(obj.ActiveTargetDistrict)
                    ? string.Empty
                    : (obj.ActiveTargetDistrict.ToUpperInvariant() + " DISTRICT");
        }

        private void RefreshTelemetry()
        {
            // 1. Top bar: Score, Delivery Count, Countdown Timer
            if (gameManager != null && gameManager.Scoring != null)
            {
                DeliveryScoring sc = gameManager.Scoring;
                if (totalScoreText != null)
                    totalScoreText.SetText("{0:0}", sc.CombinedScore);

                if (scoreSubBreakdownText != null)
                    scoreSubBreakdownText.SetText("DELIVERY {0:0}  |  DRIFT {1:0}", sc.TotalDeliveryScore, sc.TotalDriftScore);

                if (deliveryCountText != null)
                    deliveryCountText.SetText("{0:0}", sc.CompletedDeliveriesCount);
            }

            if (gameManager != null && gameManager.Timer != null)
            {
                DeliveryTimer tm = gameManager.Timer;
                if (tm.IsRunning)
                {
                    if (timerLabelText != null)
                        timerLabelText.text = "TIME LEFT";
                    if (timerValueText != null)
                    {
                        timerValueText.SetText("{0:00.0}s", tm.RemainingSeconds);
                        int wholeSec = Mathf.CeilToInt(tm.RemainingSeconds);
                        if (wholeSec >= 1 && wholeSec <= 5 && wholeSec != _lastSoloWarningSecond)
                        {
                            _lastSoloWarningSecond = wholeSec;
                            if (GameAudioManager.Instance != null)
                                GameAudioManager.Instance.PlayCountdownWarning(wholeSec);
                        }
                        else if (wholeSec > 5)
                        {
                            _lastSoloWarningSecond = -1;
                        }

                        if (tm.IsLowTime)
                        {
                            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 10f);
                            timerValueText.color = Color.Lerp(PickupAccentColor, TimerUrgentColor, pulse);
                        }
                        else
                        {
                            timerValueText.color = TimerSafeColor;
                        }
                    }
                    if (timerFillBar != null)
                    {
                        timerFillBar.fillAmount = tm.RemainingNormalized;
                        timerFillBar.color = tm.IsLowTime ? TimerUrgentColor : DeliveryAccentColor;
                    }
                }
                else
                {
                    _lastSoloWarningSecond = -1;
                    if (timerLabelText != null)
                        timerLabelText.text = "PICKUP MODE";
                    if (timerValueText != null)
                    {
                        timerValueText.text = "--.-s";
                        timerValueText.color = PickupAccentColor;
                    }
                    if (timerFillBar != null)
                    {
                        timerFillBar.fillAmount = 1f;
                        timerFillBar.color = PickupAccentColor;
                    }
                }
            }

            // 2. Objective distance
            if (distanceValueText != null && gameManager != null)
            {
                float dist = 0f;
                if (gameManager.Arrow != null && gameManager.Arrow.HasActiveTarget)
                    dist = gameManager.Arrow.RemainingDistanceMeters;
                else if (gameManager.RouteManager != null)
                    dist = gameManager.RouteManager.CurrentStraightLineDistance;

                distanceValueText.SetText("{0:0} m", Mathf.Round(dist));
            }

            // 3. Lower cluster: Circular Dial Speedometer, Drift Score, Combo
            if (_boundCar != null)
            {
                float dispSpeed = GameSettingsManager.ConvertDisplaySpeed(_boundCar.CurrentSpeedKmh);
                if (speedValueText != null)
                    speedValueText.SetText("{0:0}", Mathf.Round(dispSpeed));

                if (speedUnitAndGearText != null)
                {
                    string unit = GameSettingsManager.SpeedUnitLabel;
                    speedUnitAndGearText.text = _boundCar.IsReversing ? (unit + " [R]") : unit;
                }

                if (speedoRadialArcFill != null)
                {
                    float speedNorm = Mathf.Clamp01(_boundCar.CurrentSpeedKmh / 120f);
                    speedoRadialArcFill.fillAmount = 0.75f * speedNorm;
                    speedoRadialArcFill.color = speedNorm > 0.80f
                        ? DriftUITheme.RacingOrange
                        : DriftUITheme.ElectricCyan;
                }
            }

            if (_boundDriftScorer != null)
            {
                float activeSlide = Mathf.Round(_boundDriftScorer.CurrentDriftScore);
                bool hasSlide = activeSlide >= 1f || _boundDriftScorer.ComboMultiplier > 1.01f;

                if (liveDriftScoreText != null)
                {
                    liveDriftScoreText.SetText("+{0:0}", activeSlide);
                    liveDriftScoreText.color = hasSlide ? DriftUITheme.TextPrimary : NeutralDimColor;
                }

                if (comboMultiplierText != null)
                {
                    comboMultiplierText.SetText("x{0:0.0}", _boundDriftScorer.ComboMultiplier);
                    comboMultiplierText.color = _boundDriftScorer.ComboMultiplier > 1.01f ? DriftUITheme.BrightYellow : NeutralDimColor;
                }
            }
        }

        private void RefreshCareerStatsText()
        {
            if (gameManager == null)
                return;

            DeliverySaveData save = gameManager.CareerSave ?? DeliverySaveSystem.Load();
            string bestTimeStr = save.bestDeliveryTimeSeconds > 0.01f
                ? string.Format("{0:0.00}s", save.bestDeliveryTimeSeconds)
                : "--";

            string formatted = string.Format(
                "CAREER TOTAL SCORE: {0}   |   DELIVERIES: {1}\nBEST DELIVERY SCORE: {2}   |   BEST TIME: {3}",
                save.totalScore,
                save.totalDeliveries,
                save.bestDeliveryScore,
                bestTimeStr
            );

            if (pauseCareerStatsText != null)
                pauseCareerStatsText.text = formatted;
            if (inSceneMenuStatsText != null)
                inSceneMenuStatsText.text = formatted;
        }

        private void HideInitialTransientWidgets()
        {
            if (notificationCanvasGroup != null)
                notificationCanvasGroup.alpha = 0f;
            if (gradeSummaryPanel != null)
                gradeSummaryPanel.SetActive(false);

            if (pooledPopupRoots != null)
            {
                for (int i = 0; i < pooledPopupRoots.Length; i++)
                {
                    if (pooledPopupRoots[i] != null)
                        pooledPopupRoots[i].gameObject.SetActive(false);
                }
            }
        }

        private static void AttachButtonPolish(Button btn, bool isBack = false)
        {
            if (btn == null)
                return;

            ArcadeButtonFeedback fb = btn.GetComponent<ArcadeButtonFeedback>();
            if (fb == null)
                fb = btn.gameObject.AddComponent<ArcadeButtonFeedback>();
            fb.Configure(isBack);
        }

        private void WireUiButtons()
        {
            AttachButtonPolish(topPauseButton);
            AttachButtonPolish(resumeButton);
            AttachButtonPolish(switchCarButton);
            AttachButtonPolish(restartButton);
            AttachButtonPolish(mainMenuButton, isBack: true);
            AttachButtonPolish(selectSedanButton);
            AttachButtonPolish(selectHatchbackButton);
            AttachButtonPolish(startSoloFromOverlayButton);

            if (topPauseButton != null)
                topPauseButton.onClick.AddListener(() => { if (gameManager != null) gameManager.TogglePause(); });
            if (resumeButton != null)
                resumeButton.onClick.AddListener(() => { if (gameManager != null) gameManager.ResumeGame(); });
            if (switchCarButton != null)
                switchCarButton.onClick.AddListener(() =>
                {
                    if (gameManager == null) return;
                    int next = (SoloSessionConfig.SelectedVehicleVariantIndex + 1) % 2;
                    gameManager.SelectVehicleVariant(next);
                });
            if (restartButton != null)
                restartButton.onClick.AddListener(() => { if (gameManager != null) gameManager.RestartSoloSession(); });
            if (mainMenuButton != null)
                mainMenuButton.onClick.AddListener(() => { if (gameManager != null) gameManager.ReturnToMainMenu(); });

            if (selectSedanButton != null)
                selectSedanButton.onClick.AddListener(() => { if (gameManager != null) gameManager.SelectVehicleVariant(0); });
            if (selectHatchbackButton != null)
                selectHatchbackButton.onClick.AddListener(() => { if (gameManager != null) gameManager.SelectVehicleVariant(1); });
            if (startSoloFromOverlayButton != null)
                startSoloFromOverlayButton.onClick.AddListener(() => { if (gameManager != null) gameManager.StartSoloSession(true); });
        }

        private void HandleToggleDeveloperHud(InputAction.CallbackContext ctx)
        {
            if (optionalDeveloperHud != null)
                optionalDeveloperHud.gameObject.SetActive(!optionalDeveloperHud.gameObject.activeSelf);
        }
    }
}
