using TMPro;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Lightweight WebGL-optimized TextMeshPro HUD displaying speed, drift angle, active surface,
    /// drift state, live & banked drift score, combo multiplier, and animated drift entry/combo/exit callouts.
    /// </summary>
    [DisallowMultipleComponent]
    public class DriftDebugHUD : MonoBehaviour
    {
        [Header("Target References")]
        [SerializeField] private CarController targetCar;
        [SerializeField] private DriftScorer targetScorer;

        [Header("TextMeshPro UI Elements")]
        [SerializeField] private TMP_Text speedText;
        [SerializeField] private TMP_Text driftAngleText;
        [SerializeField] private TMP_Text surfaceText;
        [SerializeField] private TMP_Text driftStateText;
        [SerializeField] private TMP_Text driftScoreText;
        [SerializeField] private TMP_Text comboText;
        [SerializeField] private TMP_Text totalScoreText;
        [SerializeField] private TMP_Text feedbackBannerText;

        [Header("Refresh Rate")]
        [SerializeField] [Range(0.02f, 0.2f)] private float refreshInterval = 0.04f;

        private static readonly Color IdleColor = new Color(0.78f, 0.84f, 0.90f, 1f);
        private static readonly Color DriftingColor = new Color(1.00f, 0.78f, 0.18f, 1f);
        private static readonly Color GraceColor = new Color(0.28f, 0.92f, 0.58f, 1f);
        private static readonly Color SpinoutColor = new Color(0.96f, 0.30f, 0.28f, 1f);
        private static readonly Color WetSurfaceColor = new Color(0.45f, 0.80f, 1.00f, 1f);
        private static readonly Color DirtSurfaceColor = new Color(0.92f, 0.70f, 0.42f, 1f);

        private float _refreshTimer;
        private float _bannerTimer;
        private float _bannerDuration = 1.2f;
        private float _comboPunchTimer;
        private Color _bannerBaseColor = Color.white;

        public string LastFeedbackBannerMessage { get; private set; } = string.Empty;

        private void Start()
        {
            if (targetCar == null)
                targetCar = FindAnyObjectByType<CarController>();
            if (targetScorer == null && targetCar != null)
                targetScorer = targetCar.GetComponent<DriftScorer>();

            SubscribeScorerEvents(targetScorer);

            if (feedbackBannerText != null)
                feedbackBannerText.alpha = 0f;

            RefreshUI();
        }

        private void OnDestroy()
        {
            UnsubscribeScorerEvents(targetScorer);
        }

        public void BindVehicle(CarController car, DriftScorer scorer)
        {
            UnsubscribeScorerEvents(targetScorer);
            targetCar = car;
            targetScorer = scorer != null ? scorer : (car != null ? car.GetComponent<DriftScorer>() : null);
            SubscribeScorerEvents(targetScorer);
            RefreshUI();
        }

        private void SubscribeScorerEvents(DriftScorer scorer)
        {
            if (scorer == null)
                return;

            scorer.OnDriftEntered -= HandleDriftEntered;
            scorer.OnDriftComboIncreased -= HandleComboIncreased;
            scorer.OnDriftExited -= HandleDriftExited;

            scorer.OnDriftEntered += HandleDriftEntered;
            scorer.OnDriftComboIncreased += HandleComboIncreased;
            scorer.OnDriftExited += HandleDriftExited;
        }

        private void UnsubscribeScorerEvents(DriftScorer scorer)
        {
            if (scorer == null)
                return;

            scorer.OnDriftEntered -= HandleDriftEntered;
            scorer.OnDriftComboIncreased -= HandleComboIncreased;
            scorer.OnDriftExited -= HandleDriftExited;
        }

        private void HandleDriftEntered()
        {
            ShowBanner("DRIFT ENTRY!", DriftingColor, 0.75f);
        }

        private void HandleComboIncreased(float newCombo, bool isTransitionChain)
        {
            _comboPunchTimer = 0.28f;
            string msg = isTransitionChain
                ? string.Format("S-CHAIN COMBO x{0:0.0}!", newCombo)
                : string.Format("COMBO UP x{0:0.0}!", newCombo);
            ShowBanner(msg, GraceColor, 1.05f);
        }

        private void HandleDriftExited(float scoreAmount, bool bankedCleanly)
        {
            if (bankedCleanly)
            {
                ShowBanner(string.Format("+{0:0} PTS BANKED!", scoreAmount), GraceColor, 1.35f);
            }
            else
            {
                ShowBanner("DRIFT LOST!", SpinoutColor, 1.10f);
            }
        }

        public void ShowBanner(string message, Color color, float duration = 1.1f)
        {
            LastFeedbackBannerMessage = message;
            _bannerBaseColor = color;
            _bannerDuration = Mathf.Max(0.2f, duration);
            _bannerTimer = _bannerDuration;

            if (feedbackBannerText != null)
            {
                feedbackBannerText.text = message;
                feedbackBannerText.color = color;
                feedbackBannerText.rectTransform.localScale = Vector3.one * 1.22f;
            }
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            AnimateFeedbackWidgets(dt);

            _refreshTimer += dt;
            if (_refreshTimer < refreshInterval)
                return;

            _refreshTimer = 0f;
            RefreshUI();
        }

        private void AnimateFeedbackWidgets(float dt)
        {
            if (_comboPunchTimer > 0f)
            {
                _comboPunchTimer = Mathf.Max(0f, _comboPunchTimer - dt);
                if (comboText != null)
                {
                    float t = _comboPunchTimer / 0.28f;
                    float scale = 1f + Mathf.Sin(t * Mathf.PI) * 0.26f;
                    comboText.rectTransform.localScale = new Vector3(scale, scale, 1f);
                }
            }
            else if (comboText != null)
            {
                comboText.rectTransform.localScale = Vector3.one;
            }

            if (_bannerTimer > 0f && feedbackBannerText != null)
            {
                _bannerTimer = Mathf.Max(0f, _bannerTimer - dt);
                float norm = _bannerTimer / _bannerDuration;
                feedbackBannerText.rectTransform.localScale = Vector3.Lerp(
                    feedbackBannerText.rectTransform.localScale,
                    Vector3.one,
                    dt * 12f
                );
                Color c = _bannerBaseColor;
                c.a = Mathf.Clamp01(norm * 2.2f);
                feedbackBannerText.color = c;
            }
        }

        public void RefreshUI()
        {
            if (targetCar == null)
                return;

            if (speedText != null)
            {
                float speedKmh = Mathf.Round(targetCar.CurrentSpeedKmh);
                speedText.SetText(targetCar.IsReversing ? "SPEED: {0:0} km/h [R]" : "SPEED: {0:0} km/h", speedKmh);
            }

            if (driftAngleText != null)
            {
                driftAngleText.SetText("DRIFT ANGLE: {0:0.0} deg", targetCar.AbsSlipAngleDegrees);
            }

            if (surfaceText != null)
            {
                SurfaceData surf = targetCar.DominantSurface;
                SurfaceKind kind = surf != null ? surf.surfaceKind : SurfaceKind.Asphalt;
                switch (kind)
                {
                    case SurfaceKind.WetAsphalt:
                        surfaceText.text = "SURFACE: WET ASPHALT";
                        surfaceText.color = WetSurfaceColor;
                        break;
                    case SurfaceKind.Dirt:
                        surfaceText.text = "SURFACE: DIRT / GRAVEL";
                        surfaceText.color = DirtSurfaceColor;
                        break;
                    default:
                        surfaceText.text = "SURFACE: DRY ASPHALT";
                        surfaceText.color = IdleColor;
                        break;
                }
            }

            if (targetScorer == null)
                return;

            if (driftStateText != null)
            {
                switch (targetScorer.State)
                {
                    case DriftState.Drifting:
                        driftStateText.text = "STATE: DRIFTING!";
                        driftStateText.color = DriftingColor;
                        break;
                    case DriftState.ComboGrace:
                        driftStateText.text = "STATE: CHAINING...";
                        driftStateText.color = GraceColor;
                        break;
                    case DriftState.Spinout:
                        driftStateText.text = "STATE: SPINOUT!";
                        driftStateText.color = SpinoutColor;
                        break;
                    default:
                        driftStateText.text = "STATE: GRIP / IDLE";
                        driftStateText.color = IdleColor;
                        break;
                }
            }

            if (driftScoreText != null)
            {
                float activePts = Mathf.Round(targetScorer.CurrentDriftScore);
                driftScoreText.SetText("DRIFT SCORE: {0:0}", activePts);
                driftScoreText.color = activePts > 0.5f ? DriftingColor : Color.white;
            }

            if (comboText != null)
            {
                comboText.SetText("COMBO: x{0:0.0}", targetScorer.ComboMultiplier);
                comboText.color = targetScorer.ComboMultiplier > 1.01f ? GraceColor : IdleColor;
            }

            if (totalScoreText != null)
            {
                float totalPts = Mathf.Round(targetScorer.TotalDriftScore);
                float bestPts = Mathf.Round(targetScorer.BestDriftScore);
                totalScoreText.SetText("BANKED: {0:0}   (BEST: {1:0})", totalPts, bestPts);
            }
        }
    }
}
