using Fusion;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Phase 6 Dedicated 1v1 Competitive Multiplayer HUD and Match Results UI.
    /// Features distinctive Electric Blue vs. Arcade Orange player cards, visual 5-pip First-to-Five progress,
    /// 3-minute countdown with final-seconds audio ticks, live parcel carrier & shield status,
    /// Bump-to-Steal screen-edge flash feedback, Host active-window reliability reminder, and Results/Rematch overlay.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkHUD : MonoBehaviour
    {
        private struct QueuedBanner
        {
            public string text;
            public Color color;
            public float duration;
        }

        [Header("Top 1v1 Scoreboard & First-to-Five Progress")]
        [SerializeField] private TMP_Text localPlayerTitleText;
        [SerializeField] private TMP_Text localDeliveriesText;
        [SerializeField] private TMP_Text localFivePipsText;
        [SerializeField] private TMP_Text localScoreText;

        [SerializeField] private TMP_Text opponentTitleText;
        [SerializeField] private TMP_Text opponentDeliveriesText;
        [SerializeField] private TMP_Text opponentFivePipsText;
        [SerializeField] private TMP_Text opponentScoreText;

        [SerializeField] private TMP_Text matchClockLabelText;
        [SerializeField] private TMP_Text matchClockValueText;
        [SerializeField] private TMP_Text parcelCarrierStatusText;
        [SerializeField] private Image parcelCarrierStatusBg;
        [SerializeField] private Button leaveMatchButton;

        [Header("WebGL Host Active-Window Reliability Badge")]
        [SerializeField] private GameObject hostWindowReminderBadge;
        [SerializeField] private TMP_Text hostWindowReminderText;

        [Header("Shared Objective & Distance")]
        [SerializeField] private TMP_Text objectiveTypeText;
        [SerializeField] private TMP_Text objectiveDestinationText;
        [SerializeField] private TMP_Text objectiveDistanceText;
        [SerializeField] private Image objectiveAccentStrip;

        [Header("Local Vehicle Speed & Drift Cluster")]
        [SerializeField] private TMP_Text speedValueText;
        [SerializeField] private TMP_Text speedUnitText;
        [SerializeField] private Image speedoRadialArcFill;
        [SerializeField] private TMP_Text driftLiveText;
        [SerializeField] private TMP_Text driftComboText;

        [Header("Prominent Notification Banner & Steal Flash")]
        [SerializeField] private CanvasGroup bannerCanvasGroup;
        [SerializeField] private Image bannerBackgroundImage;
        [SerializeField] private TMP_Text bannerMessageText;
        [SerializeField] private CanvasGroup stealFlashCanvasGroup;
        [SerializeField] private Image stealFlashImage;

        [Header("Match Results & Rematch Screen (Victory / Defeat / Draw)")]
        [SerializeField] private GameObject resultsPanelRoot;
        [SerializeField] private Image resultsOutcomeBannerBg;
        [SerializeField] private Image resultsTrophyIcon;
        [SerializeField] private TMP_Text resultsWinnerHeadlineText;
        [SerializeField] private TMP_Text resultsMatchDurationText;
        [SerializeField] private TMP_Text resultsLocalNameText;
        [SerializeField] private TMP_Text resultsLocalDeliveriesText;
        [SerializeField] private TMP_Text resultsLocalScoreText;
        [SerializeField] private TMP_Text resultsLocalExtraStatsText;
        [SerializeField] private TMP_Text resultsRivalNameText;
        [SerializeField] private TMP_Text resultsRivalDeliveriesText;
        [SerializeField] private TMP_Text resultsRivalScoreText;
        [SerializeField] private TMP_Text resultsRivalExtraStatsText;
        [SerializeField] private TMP_Text resultsStatsTableText;
        [SerializeField] private Button rematchButton;
        [SerializeField] private Button returnToMenuButton;

        [Header("Refresh Rate")]
        [SerializeField] [Range(0.02f, 0.10f)] private float refreshInterval = 0.033f;

        private static readonly string[] FivePipStrings =
        {
            "○ ○ ○ ○ ○",
            "● ○ ○ ○ ○",
            "● ● ○ ○ ○",
            "● ● ● ○ ○",
            "● ● ● ● ○",
            "● ● ● ● ●"
        };

        private readonly QueuedBanner[] _bannerRing = new QueuedBanner[8];
        private int _bannerHead;
        private int _bannerCount;
        private float _activeBannerRemaining;
        private float _activeBannerDuration = 1f;
        private float _stealFlashTimer;
        private float _refreshTimer;
        private int _lastCountdownAudioSecond = -1;
        private bool _resultsStingPlayed;

        private NetworkMatchManager _boundMatchManager;
        private WaypointArrow _cachedArrow;

        public string CurrentBannerText { get; private set; } = string.Empty;
        public string LastEnqueuedBannerText { get; private set; } = string.Empty;
        public int BannersShownCount { get; private set; }

        private void Awake()
        {
            if (leaveMatchButton != null)
            {
                leaveMatchButton.onClick.AddListener(() =>
                {
                    if (NetworkSessionManager.Instance != null)
                        _ = NetworkSessionManager.Instance.LeaveRoomAsync(true);
                });
            }

            if (rematchButton != null)
            {
                rematchButton.onClick.AddListener(() =>
                {
                    if (NetworkMatchManager.Instance != null)
                        NetworkMatchManager.Instance.RequestRematch();
                });
            }

            if (returnToMenuButton != null)
            {
                returnToMenuButton.onClick.AddListener(() =>
                {
                    if (NetworkSessionManager.Instance != null)
                        _ = NetworkSessionManager.Instance.LeaveRoomAsync(true);
                });
            }

            if (bannerCanvasGroup != null)
                bannerCanvasGroup.alpha = 0f;
            if (stealFlashCanvasGroup != null)
                stealFlashCanvasGroup.alpha = 0f;
            if (resultsPanelRoot != null)
                resultsPanelRoot.SetActive(false);
        }

        private void OnDestroy()
        {
            UnbindMatchManager();
        }

        private void Update()
        {
            if (_boundMatchManager != NetworkMatchManager.Instance)
                BindMatchManager(NetworkMatchManager.Instance);

            float dt = Time.unscaledDeltaTime;
            AnimateBannerAndStealFlash(dt);

            _refreshTimer += dt;
            if (_refreshTimer < refreshInterval)
                return;

            _refreshTimer = 0f;
            RefreshHUD();
        }

        private void BindMatchManager(NetworkMatchManager mm)
        {
            UnbindMatchManager();
            _boundMatchManager = mm;
            if (_boundMatchManager != null)
            {
                _boundMatchManager.OnMultiplayerBanner += EnqueueBanner;
                _boundMatchManager.OnMatchStateUpdated += RefreshHUD;
            }
        }

        private void UnbindMatchManager()
        {
            if (_boundMatchManager != null)
            {
                _boundMatchManager.OnMultiplayerBanner -= EnqueueBanner;
                _boundMatchManager.OnMatchStateUpdated -= RefreshHUD;
                _boundMatchManager = null;
            }
        }

        public void TriggerStealScreenFlash(bool localStole)
        {
            _stealFlashTimer = 0.28f;
            if (stealFlashImage != null)
            {
                Color c = localStole ? DriftUITheme.EmeraldSuccess : DriftUITheme.FailureRed;
                c.a = 0.26f;
                stealFlashImage.color = c;
            }
            if (stealFlashCanvasGroup != null)
                stealFlashCanvasGroup.alpha = 1f;
        }

        public void EnqueueBanner(string text, Color color, float duration = 1.4f)
        {
            if (string.IsNullOrEmpty(text))
                return;

            LastEnqueuedBannerText = text;
            if (_activeBannerRemaining <= 0.02f && _bannerCount == 0)
            {
                DisplayBannerImmediate(text, color, duration);
                return;
            }

            if (_bannerCount >= _bannerRing.Length)
                return;

            int tail = (_bannerHead + _bannerCount) % _bannerRing.Length;
            _bannerRing[tail] = new QueuedBanner
            {
                text = text,
                color = color,
                duration = Mathf.Max(0.35f, duration)
            };
            _bannerCount++;
        }

        private void DisplayBannerImmediate(string text, Color color, float duration)
        {
            CurrentBannerText = text;
            BannersShownCount++;
            _activeBannerDuration = Mathf.Max(0.35f, duration);
            _activeBannerRemaining = _activeBannerDuration;

            if (bannerBackgroundImage != null)
            {
                Color bgTint = color;
                bgTint.a = 0.96f;
                bannerBackgroundImage.color = bgTint;
            }

            if (bannerMessageText != null)
            {
                bannerMessageText.text = text;
                bannerMessageText.color = bannerBackgroundImage != null ? Color.white : color;
                bannerMessageText.rectTransform.localScale = Vector3.one * 1.22f;
            }

            if (bannerCanvasGroup != null)
                bannerCanvasGroup.alpha = 1f;
        }

        private void AnimateBannerAndStealFlash(float dt)
        {
            if (_stealFlashTimer > 0f)
            {
                _stealFlashTimer = Mathf.Max(0f, _stealFlashTimer - dt);
                if (stealFlashCanvasGroup != null)
                    stealFlashCanvasGroup.alpha = Mathf.Clamp01(_stealFlashTimer / 0.28f);
            }

            if (_activeBannerRemaining <= 0f)
                return;

            _activeBannerRemaining = Mathf.Max(0f, _activeBannerRemaining - dt);
            if (bannerMessageText != null)
            {
                bannerMessageText.rectTransform.localScale = Vector3.Lerp(
                    bannerMessageText.rectTransform.localScale,
                    Vector3.one,
                    dt * 14f
                );
            }

            if (bannerCanvasGroup != null)
                bannerCanvasGroup.alpha = Mathf.Clamp01((_activeBannerRemaining / _activeBannerDuration) * 2.6f);

            if (_activeBannerRemaining <= 0f && _bannerCount > 0)
            {
                QueuedBanner next = _bannerRing[_bannerHead];
                _bannerHead = (_bannerHead + 1) % _bannerRing.Length;
                _bannerCount--;
                DisplayBannerImmediate(next.text, next.color, next.duration);
            }
        }

        public void RefreshHUD()
        {
            if (_boundMatchManager == null || _boundMatchManager.Runner == null || !_boundMatchManager.Runner.IsRunning)
                return;

            NetworkRunner runner = _boundMatchManager.Runner;
            PlayerRef localPlayer = runner.LocalPlayer;
            NetworkScoreManager scores = _boundMatchManager.Scores;
            NetworkMatchTimer timer = _boundMatchManager.Timer;
            NetworkParcel parcel = NetworkParcel.Instance;

            // 1. Host Active-Window Reliability Badge (visible to Host player)
            if (hostWindowReminderBadge != null)
            {
                bool showHostReminder = runner.IsServer && _boundMatchManager.Phase == NetworkMatchPhase.Playing;
                hostWindowReminderBadge.SetActive(showHostReminder);
                if (showHostReminder && hostWindowReminderText != null)
                {
                    bool focused = Application.isFocused;
                    hostWindowReminderText.text = focused
                        ? "HOST ACTIVE: Keep window visible during match"
                        : "HOST TAB UNFOCUSED — Return focus to avoid browser throttling!";
                    hostWindowReminderText.color = focused ? DriftUITheme.TextSecondary : DriftUITheme.WarningYellow;
                }
            }

            // 2. Scoreboard & First-to-Five Pip Progress (Electric Blue Local vs Arcade Orange Opponent)
            NetworkPlayerData localData = default;
            NetworkPlayerData oppData = default;
            bool hasLocal = scores != null && scores.TryGetPlayerSlot(localPlayer, out localData);
            bool hasOpp = scores != null && scores.TryGetOpponentSlot(localPlayer, out oppData);

            int localDelivs = hasLocal ? Mathf.Clamp(localData.Deliveries, 0, 5) : 0;
            int oppDelivs = hasOpp ? Mathf.Clamp(oppData.Deliveries, 0, 5) : 0;

            if (localPlayerTitleText != null)
            {
                string lName = (hasLocal && !string.IsNullOrWhiteSpace(localData.DisplayName.ToString()))
                    ? localData.DisplayName.ToString()
                    : "YOU";
                localPlayerTitleText.text = hasLocal
                    ? (lName + " (" + (localData.SelectedCarVariant == 1 ? "HATCH" : "SEDAN") + ")")
                    : "YOU";
            }
            if (localDeliveriesText != null)
                localDeliveriesText.SetText("{0} / {1}", localDelivs, NetworkScoreManager.TargetDeliveriesToWin);
            if (localFivePipsText != null)
                localFivePipsText.text = FivePipStrings[localDelivs];
            if (localScoreText != null)
                localScoreText.SetText("{0:0} PTS", hasLocal ? localData.Score : 0);

            if (opponentTitleText != null)
            {
                string oName = (hasOpp && !string.IsNullOrWhiteSpace(oppData.DisplayName.ToString()))
                    ? oppData.DisplayName.ToString()
                    : "OPPONENT";
                opponentTitleText.text = hasOpp
                    ? (oName + " (" + (oppData.SelectedCarVariant == 1 ? "HATCH" : "SEDAN") + ")")
                    : "OPPONENT (OFFLINE)";
            }
            if (opponentDeliveriesText != null)
                opponentDeliveriesText.SetText("{0} / {1}", oppDelivs, NetworkScoreManager.TargetDeliveriesToWin);
            if (opponentFivePipsText != null)
                opponentFivePipsText.text = FivePipStrings[oppDelivs];
            if (opponentScoreText != null)
                opponentScoreText.SetText("{0:0} PTS", hasOpp ? oppData.Score : 0);

            // 3. Match Countdown Clock + Final-Seconds Audio Ticks
            NetworkMatchPhase phase = _boundMatchManager.Phase;
            if (phase == NetworkMatchPhase.PreStartCountdown && timer != null)
            {
                _resultsStingPlayed = false;
                if (matchClockLabelText != null)
                    matchClockLabelText.text = "GET READY";
                if (matchClockValueText != null)
                {
                    int sec = Mathf.Max(1, Mathf.CeilToInt(timer.RemainingPreStartSeconds));
                    matchClockValueText.SetText("START IN {0}", sec);
                    matchClockValueText.color = DriftUITheme.WarningYellow;
                    if (sec != _lastCountdownAudioSecond && sec <= 3)
                    {
                        _lastCountdownAudioSecond = sec;
                        GameAudioManager.Instance?.PlayCountdownWarning(sec);
                    }
                }
            }
            else if (timer != null)
            {
                if (matchClockLabelText != null)
                    matchClockLabelText.text = "MATCH TIME • FIRST TO 5";

                float rem = phase == NetworkMatchPhase.Playing ? timer.RemainingMatchSeconds : 0f;
                int mins = Mathf.FloorToInt(rem / 60f);
                int secs = Mathf.FloorToInt(rem % 60f);
                if (matchClockValueText != null)
                {
                    matchClockValueText.SetText("{0:00}:{1:00}", mins, secs);
                    bool urgent = phase == NetworkMatchPhase.Playing && rem <= 15f;
                    matchClockValueText.color = urgent ? DriftUITheme.FailureRed : DriftUITheme.TextPrimary;
                }

                int wholeRem = Mathf.CeilToInt(rem);
                if (phase == NetworkMatchPhase.Playing && wholeRem >= 1 && wholeRem <= 5 && wholeRem != _lastCountdownAudioSecond)
                {
                    _lastCountdownAudioSecond = wholeRem;
                    GameAudioManager.Instance?.PlayCountdownWarning(wholeRem);
                }
                else if (wholeRem > 6)
                {
                    _lastCountdownAudioSecond = -1;
                }
            }

            // 4. Current Parcel Carrier Status & Protection Indicator
            if (parcelCarrierStatusText != null)
            {
                parcelCarrierStatusText.color = DriftUITheme.TextDarkOnBright;
                bool prot = _boundMatchManager.Steals != null && _boundMatchManager.Steals.IsCarrierProtected();
                if (parcel == null || !parcel.IsSpawnedInMatch || !parcel.IsCarried)
                {
                    parcelCarrierStatusText.text = "PARCEL AVAILABLE — RACE TO PICKUP!";
                    if (parcelCarrierStatusBg != null) parcelCarrierStatusBg.color = DriftUITheme.WarningYellow;
                }
                else if (parcel.CurrentCarrier == localPlayer)
                {
                    parcelCarrierStatusText.text = prot
                        ? "CARRIER: YOU [SHIELDED]"
                        : "CARRIER: YOU — DELIVER NOW!";
                    if (parcelCarrierStatusBg != null) parcelCarrierStatusBg.color = DriftUITheme.NeonCyan;
                }
                else
                {
                    parcelCarrierStatusText.text = prot
                        ? "CARRIER: OPPONENT [SHIELDED]"
                        : "CARRIER: OPPONENT — BUMP TO STEAL!";
                    if (parcelCarrierStatusBg != null) parcelCarrierStatusBg.color = DriftUITheme.ArcadeOrange;
                }
            }

            // 5. Shared Objective & Straight-Line Distance
            bool isDeliverPhase = parcel != null && parcel.IsCarried && _boundMatchManager.ActiveDestinationPointIndex >= 0;
            if (objectiveTypeText != null)
            {
                if (!isDeliverPhase)
                {
                    objectiveTypeText.text = "PICK UP PARCEL";
                    objectiveTypeText.color = DriftUITheme.WarningYellow;
                    if (objectiveAccentStrip != null) objectiveAccentStrip.color = DriftUITheme.WarningYellow;
                }
                else if (parcel.CurrentCarrier == localPlayer)
                {
                    objectiveTypeText.text = "DELIVER TO DESTINATION";
                    objectiveTypeText.color = DriftUITheme.EmeraldSuccess;
                    if (objectiveAccentStrip != null) objectiveAccentStrip.color = DriftUITheme.EmeraldSuccess;
                }
                else
                {
                    objectiveTypeText.text = "INTERCEPT AT DESTINATION";
                    objectiveTypeText.color = DriftUITheme.ArcadeOrange;
                    if (objectiveAccentStrip != null) objectiveAccentStrip.color = DriftUITheme.ArcadeOrange;
                }
            }

            if (objectiveDestinationText != null)
                objectiveDestinationText.text = _boundMatchManager.CurrentObjectiveLocationName.ToString();

            if (objectiveDistanceText != null)
            {
                if (_cachedArrow == null)
                    _cachedArrow = FindAnyObjectByType<WaypointArrow>(FindObjectsInactive.Include);

                float dist = 0f;
                if (_cachedArrow != null && _cachedArrow.HasActiveTarget)
                {
                    dist = _cachedArrow.RemainingDistanceMeters;
                }
                else if (NetworkCarController.LocalVehicle != null)
                {
                    Vector3 d = _boundMatchManager.CurrentObjectiveWorldPos - NetworkCarController.LocalVehicle.transform.position;
                    d.y = 0f;
                    dist = d.magnitude;
                }
                objectiveDistanceText.SetText("{0:0} m", Mathf.Round(dist));
            }

            // 6. Local Vehicle Circular Speedometer & Drift Score
            NetworkCarController localCar = NetworkCarController.LocalVehicle;
            if (localCar != null)
            {
                float dispSpeed = GameSettingsManager.ConvertDisplaySpeed(localCar.DisplaySpeedKmh);
                if (speedValueText != null)
                    speedValueText.SetText("{0:0}", Mathf.Round(dispSpeed));
                if (speedUnitText != null)
                    speedUnitText.text = GameSettingsManager.SpeedUnitLabel;
                if (speedoRadialArcFill != null)
                {
                    float norm = Mathf.Clamp01(localCar.DisplaySpeedKmh / 120f);
                    speedoRadialArcFill.fillAmount = 0.75f * norm;
                    speedoRadialArcFill.color = norm > 0.80f ? DriftUITheme.RacingOrange : DriftUITheme.ElectricCyan;
                }
                if (driftLiveText != null)
                    driftLiveText.SetText("+{0:0}", localCar.NetLiveDriftPoints);
                if (driftComboText != null)
                    driftComboText.SetText("x{0:0.0}", Mathf.Max(1f, localCar.NetComboMultiplier));
            }

            // 7. Match Results Overlay & Victory / Defeat Audio Fanfare
            bool showResults = phase == NetworkMatchPhase.Finished || phase == NetworkMatchPhase.OpponentDisconnected;
            if (resultsPanelRoot != null && resultsPanelRoot.activeSelf != showResults)
                resultsPanelRoot.SetActive(showResults);

            if (showResults)
            {
                if (!_resultsStingPlayed)
                {
                    _resultsStingPlayed = true;
                    NetworkMatchOutcome outc = scores != null ? scores.Outcome : NetworkMatchOutcome.None;
                    if (scores != null && scores.WinningPlayer == localPlayer)
                        GameAudioManager.Instance?.PlayMatchVictory();
                    else if (outc != NetworkMatchOutcome.None)
                        GameAudioManager.Instance?.PlayMatchDefeat();
                }

                RefreshResultsPanel(localPlayer, hasLocal ? localData : default, hasOpp ? oppData : default, scores, timer, phase);
            }
            else
            {
                _resultsStingPlayed = false;
            }
        }

        private void RefreshResultsPanel(
            PlayerRef localPlayer,
            NetworkPlayerData localData,
            NetworkPlayerData oppData,
            NetworkScoreManager scores,
            NetworkMatchTimer timer,
            NetworkMatchPhase phase)
        {
            NetworkMatchOutcome outcome = scores != null ? scores.Outcome : NetworkMatchOutcome.None;
            bool isDraw = outcome == NetworkMatchOutcome.Draw;
            bool localWon = !isDraw && scores != null && scores.WinningPlayer == localPlayer && localPlayer != PlayerRef.None;

            if (resultsWinnerHeadlineText != null)
            {
                if (isDraw)
                {
                    resultsWinnerHeadlineText.text = "MATCH DRAW!";
                    resultsWinnerHeadlineText.color = DriftUITheme.BrightYellow;
                }
                else if (localWon)
                {
                    resultsWinnerHeadlineText.text = (phase == NetworkMatchPhase.OpponentDisconnected)
                        ? "VICTORY! (RIVAL LEFT)"
                        : "VICTORY!";
                    resultsWinnerHeadlineText.color = DriftUITheme.BrightYellow;
                }
                else
                {
                    resultsWinnerHeadlineText.text = "DEFEAT!";
                    resultsWinnerHeadlineText.color = Color.white;
                }
            }

            if (resultsOutcomeBannerBg != null)
            {
                if (isDraw)
                    resultsOutcomeBannerBg.color = new Color(0.18f, 0.42f, 0.75f, 0.96f);
                else if (localWon)
                    resultsOutcomeBannerBg.color = new Color(0.06f, 0.48f, 0.78f, 0.96f);
                else
                    resultsOutcomeBannerBg.color = new Color(0.72f, 0.14f, 0.18f, 0.96f);
            }

            if (resultsTrophyIcon != null)
            {
                resultsTrophyIcon.color = isDraw
                    ? new Color(0.82f, 0.90f, 1.0f, 1f)
                    : (localWon ? DriftUITheme.BrightYellow : new Color(0.55f, 0.62f, 0.74f, 0.85f));
            }

            float elapsed = timer != null ? timer.ElapsedMatchSeconds : 0f;
            int em = Mathf.FloorToInt(elapsed / 60f);
            int es = Mathf.FloorToInt(elapsed % 60f);

            if (resultsMatchDurationText != null)
                resultsMatchDurationText.text = string.Format("MATCH TIME  {0:00}:{1:00}", em, es);

            string lName = !string.IsNullOrWhiteSpace(localData.DisplayName.ToString()) ? localData.DisplayName.ToString() : "YOU";
            string rName = !string.IsNullOrWhiteSpace(oppData.DisplayName.ToString()) ? oppData.DisplayName.ToString() : "RIVAL";

            if (resultsLocalNameText != null) resultsLocalNameText.text = "YOU (" + lName + ")";
            if (resultsLocalDeliveriesText != null) resultsLocalDeliveriesText.text = localData.Deliveries + " / 5";
            if (resultsLocalScoreText != null) resultsLocalScoreText.text = string.Format("{0:N0} pts", localData.Score);
            if (resultsLocalExtraStatsText != null)
                resultsLocalExtraStatsText.text = string.Format("Steals: {0}  •  Drift: {1:N0}", localData.Steals, localData.TotalDriftScore);

            if (resultsRivalNameText != null) resultsRivalNameText.text = "RIVAL (" + rName + ")";
            if (resultsRivalDeliveriesText != null) resultsRivalDeliveriesText.text = oppData.Deliveries + " / 5";
            if (resultsRivalScoreText != null) resultsRivalScoreText.text = string.Format("{0:N0} pts", oppData.Score);
            if (resultsRivalExtraStatsText != null)
                resultsRivalExtraStatsText.text = string.Format("Steals: {0}  •  Drift: {1:N0}", oppData.Steals, oppData.TotalDriftScore);

            if (resultsStatsTableText != null)
            {
                resultsStatsTableText.text = string.Format(
                    "MATCH TIME: {0:00}:{1:00}   |   STEALS: YOU {2} - RIVAL {3}   |   DRIFT: YOU {4:N0} - RIVAL {5:N0}",
                    em, es,
                    localData.Steals, oppData.Steals,
                    localData.TotalDriftScore, oppData.TotalDriftScore
                );
            }

            if (rematchButton != null)
            {
                rematchButton.interactable = (phase == NetworkMatchPhase.Finished);
            }
        }
    }
}
