using System;
using UnityEngine;

namespace DriftDelivery
{
    [Serializable]
    public struct DeliveryScoreBreakdown
    {
        public int contractNumber;
        public string destinationName;
        public int pickupPoints;
        public int baseDeliveryPoints;
        public int speedBonusPoints;
        public int routeDriftBonusPoints;
        public int comboBonusPoints;
        public int cleanDrivingBonusPoints;
        public int collisionPenaltyPoints;
        public int totalDeliveryAward;
        public float routeDriftPointsEarned;
        public float peakComboMultiplier;
        public int hardCollisionsOnRoute;
        public float completionTimeSeconds;
        public float remainingTimeSeconds;
        public DeliveryGrade grade;
        public bool isPerfectDelivery;
    }

    /// <summary>
    /// Configurable delivery scoring system integrating DriftScorer without double-counting:
    /// - TotalDriftScore tracks unique banked drift points across vehicle switches.
    /// - TotalDeliveryScore tracks pickup + completed delivery rewards & penalties separately.
    /// - CombinedScore exposes TotalDeliveryScore + TotalDriftScore.
    /// - Route rewards are calculated and banked strictly once upon delivery completion.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryScoring : MonoBehaviour
    {
        public event Action<int> OnScoreChanged; // CombinedScore
        public event Action<DeliveryScoreBreakdown> OnDeliveryScored;

        private DeliverySettings _settings;
        private DriftScorer _boundScorer;

        // Route-scoped telemetry (reset on every parcel pickup)
        private bool _trackingActiveRoute;
        private float _routeBankedDriftAccumulator;
        private float _routePeakCombo = 1.0f;
        private int _routeHardCollisionCount;
        private int _pendingPickupPointsForCurrentRoute;

        public int TotalDeliveryScore { get; private set; }
        public int TotalDriftScore { get; private set; }
        public int CombinedScore => TotalDeliveryScore + TotalDriftScore;

        public int CompletedDeliveriesCount { get; private set; }
        public int FailedDeliveriesCount { get; private set; }
        public int BestSingleDeliveryScore { get; private set; }
        public float BestDeliveryTimeSeconds { get; private set; }

        public float ActiveRouteDriftPoints => _routeBankedDriftAccumulator +
            (_trackingActiveRoute && _boundScorer != null ? _boundScorer.CurrentDriftScore : 0f);
        public float ActiveRoutePeakCombo => _routePeakCombo;
        public int ActiveRouteCollisions => _routeHardCollisionCount;
        public DeliveryScoreBreakdown LastBreakdown { get; private set; }

        public void Initialize(DeliverySettings settings)
        {
            _settings = settings != null ? settings : ScriptableObject.CreateInstance<DeliverySettings>();
        }

        public void BindDriftScorer(DriftScorer scorer)
        {
            if (_boundScorer == scorer)
                return;

            if (_boundScorer != null)
            {
                _boundScorer.OnDriftExited -= HandleDriftExited;
                _boundScorer.OnDriftComboIncreased -= HandleDriftComboIncreased;
            }

            _boundScorer = scorer;

            if (_boundScorer != null)
            {
                _boundScorer.OnDriftExited += HandleDriftExited;
                _boundScorer.OnDriftComboIncreased += HandleDriftComboIncreased;
            }
        }

        private void OnDestroy()
        {
            if (_boundScorer != null)
            {
                _boundScorer.OnDriftExited -= HandleDriftExited;
                _boundScorer.OnDriftComboIncreased -= HandleDriftComboIncreased;
            }
        }

        private void Update()
        {
            if (_trackingActiveRoute && _boundScorer != null && _boundScorer.ComboMultiplier > _routePeakCombo)
            {
                _routePeakCombo = _boundScorer.ComboMultiplier;
            }
        }

        private void HandleDriftComboIncreased(float newCombo, bool isTransitionChain)
        {
            if (_trackingActiveRoute && newCombo > _routePeakCombo)
                _routePeakCombo = newCombo;
        }

        private void HandleDriftExited(float scoreAmount, bool wasBankedCleanly)
        {
            if (!wasBankedCleanly || scoreAmount <= 0f)
                return;

            int roundedDrift = Mathf.RoundToInt(scoreAmount);
            TotalDriftScore += roundedDrift;

            if (_trackingActiveRoute)
            {
                _routeBankedDriftAccumulator += roundedDrift;
            }

            OnScoreChanged?.Invoke(CombinedScore);
        }

        public int AwardParcelPickup()
        {
            EnsureSettings();
            int pts = Mathf.Max(0, _settings.parcelPickupPoints);
            TotalDeliveryScore += pts;

            // Start fresh route tracking so previous drifts are never re-counted
            _trackingActiveRoute = true;
            _routeBankedDriftAccumulator = 0f;
            _routePeakCombo = _boundScorer != null ? Mathf.Max(1.0f, _boundScorer.ComboMultiplier) : 1.0f;
            _routeHardCollisionCount = 0;
            _pendingPickupPointsForCurrentRoute = pts;

            OnScoreChanged?.Invoke(CombinedScore);
            return pts;
        }

        public void RegisterHardWallCollision(float impactSpeedMs)
        {
            EnsureSettings();
            if (!_trackingActiveRoute || impactSpeedMs < _settings.hardCollisionSpeedThresholdMs)
                return;

            _routeHardCollisionCount++;
        }

        public DeliveryScoreBreakdown CompleteDeliveryAndBankOnce(
            DeliveryObjective objective,
            float remainingSeconds,
            float elapsedSeconds)
        {
            EnsureSettings();

            // Guard: bank route rewards strictly ONCE per completed objective
            if (objective == null || !objective.TryMarkCompletedAndLockReward())
                return default;

            // If the player slid across the finish line mid-drift, bank that active drift cleanly once first
            if (_boundScorer != null && _boundScorer.CurrentDriftScore >= 1f)
            {
                if (_boundScorer.ComboMultiplier > _routePeakCombo)
                    _routePeakCombo = _boundScorer.ComboMultiplier;
                _boundScorer.BankActiveDrift();
            }

            _trackingActiveRoute = false;

            float pointMultiplier = (objective.DestinationPoint != null && objective.DestinationPoint.Data != null)
                ? objective.DestinationPoint.Data.rewardMultiplier
                : 1.0f;

            int basePts = Mathf.RoundToInt(_settings.baseDeliveryPoints * pointMultiplier);
            float timeRatio = objective.AllocatedTimeSeconds > 0.01f
                ? Mathf.Clamp01(remainingSeconds / objective.AllocatedTimeSeconds)
                : 0f;
            int speedBonus = Mathf.RoundToInt(_settings.maxSpeedBonusPoints * timeRatio);

            // Route drift style bonus & combo maintenance bonus (delivery bonus category; raw drift score stays in TotalDriftScore)
            int routeDriftBonus = Mathf.Clamp(
                Mathf.RoundToInt(_routeBankedDriftAccumulator * _settings.routeDriftStyleBonusFactor),
                0,
                _settings.maxRouteDriftStyleBonus
            );

            int comboStepsAboveOne = Mathf.Max(0, Mathf.RoundToInt((_routePeakCombo - 1.0f) / 0.5f));
            int comboBonus = comboStepsAboveOne * _settings.peakComboStepBonusPoints;

            int cleanBonus = _routeHardCollisionCount == 0 ? _settings.cleanDrivingBonusPoints : 0;
            int collisionPenalty = _routeHardCollisionCount * _settings.collisionPenaltyPerHit;

            int netCompletionAward = Mathf.Max(
                50,
                basePts + speedBonus + routeDriftBonus + comboBonus + cleanBonus - collisionPenalty
            );

            TotalDeliveryScore += netCompletionAward;
            CompletedDeliveriesCount++;

            int fullContractDeliveryValue = _pendingPickupPointsForCurrentRoute + netCompletionAward;
            if (fullContractDeliveryValue > BestSingleDeliveryScore)
                BestSingleDeliveryScore = fullContractDeliveryValue;

            if (elapsedSeconds > 0.05f && (BestDeliveryTimeSeconds <= 0.001f || elapsedSeconds < BestDeliveryTimeSeconds))
                BestDeliveryTimeSeconds = elapsedSeconds;

            DeliveryGrade grade = _settings.EvaluateGrade(fullContractDeliveryValue);
            bool isPerfect = grade == DeliveryGrade.Gold &&
                             _routeHardCollisionCount == 0 &&
                             fullContractDeliveryValue >= _settings.perfectDeliveryThreshold;

            var breakdown = new DeliveryScoreBreakdown
            {
                contractNumber = objective.ContractNumber,
                destinationName = objective.DestinationPoint != null ? objective.DestinationPoint.DisplayName : "Destination",
                pickupPoints = _pendingPickupPointsForCurrentRoute,
                baseDeliveryPoints = basePts,
                speedBonusPoints = speedBonus,
                routeDriftBonusPoints = routeDriftBonus,
                comboBonusPoints = comboBonus,
                cleanDrivingBonusPoints = cleanBonus,
                collisionPenaltyPoints = collisionPenalty,
                totalDeliveryAward = fullContractDeliveryValue,
                routeDriftPointsEarned = _routeBankedDriftAccumulator,
                peakComboMultiplier = _routePeakCombo,
                hardCollisionsOnRoute = _routeHardCollisionCount,
                completionTimeSeconds = elapsedSeconds,
                remainingTimeSeconds = remainingSeconds,
                grade = grade,
                isPerfectDelivery = isPerfect
            };

            _pendingPickupPointsForCurrentRoute = 0;
            LastBreakdown = breakdown;

            OnScoreChanged?.Invoke(CombinedScore);
            OnDeliveryScored?.Invoke(breakdown);
            return breakdown;
        }

        public int ApplyTimeExpiredFailure(DeliveryObjective objective)
        {
            EnsureSettings();
            if (objective == null || !objective.TryMarkFailed())
                return 0;

            _trackingActiveRoute = false;
            _pendingPickupPointsForCurrentRoute = 0;

            if (_boundScorer != null && _boundScorer.CurrentDriftScore > 0f)
                _boundScorer.FailActiveDrift();

            int appliedPenalty = Mathf.Min(TotalDeliveryScore, _settings.timeExpiredScorePenalty);
            TotalDeliveryScore = Mathf.Max(0, TotalDeliveryScore - appliedPenalty);
            FailedDeliveriesCount++;

            OnScoreChanged?.Invoke(CombinedScore);
            return appliedPenalty;
        }

        public void ResetSessionScores()
        {
            TotalDeliveryScore = 0;
            TotalDriftScore = 0;
            CompletedDeliveriesCount = 0;
            FailedDeliveriesCount = 0;
            BestSingleDeliveryScore = 0;
            BestDeliveryTimeSeconds = 0f;
            _trackingActiveRoute = false;
            _routeBankedDriftAccumulator = 0f;
            _routePeakCombo = 1.0f;
            _routeHardCollisionCount = 0;
            _pendingPickupPointsForCurrentRoute = 0;
            LastBreakdown = default;

            if (_boundScorer != null)
                _boundScorer.ResetAllScores();

            OnScoreChanged?.Invoke(CombinedScore);
        }

        private void EnsureSettings()
        {
            if (_settings == null)
                _settings = ScriptableObject.CreateInstance<DeliverySettings>();
        }
    }
}
