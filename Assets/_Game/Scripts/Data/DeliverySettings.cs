using UnityEngine;

namespace DriftDelivery
{
    public enum DeliveryGrade
    {
        None = 0,
        Bronze = 1,
        Silver = 2,
        Gold = 3
    }

    /// <summary>
    /// Configurable ScriptableObject defining parcel pickup/delivery rewards, timer scaling,
    /// drift/combo route bonuses, collision penalties, and Bronze/Silver/Gold grade thresholds.
    /// </summary>
    [CreateAssetMenu(fileName = "DefaultDeliverySettings", menuName = "Drift Delivery/Delivery Settings")]
    public class DeliverySettings : ScriptableObject
    {
        [Header("Timer Configuration")]
        [Tooltip("Base time (seconds) granted for every parcel delivery.")]
        [Min(5f)] public float baseDeliveryTimeSeconds = 16f;
        [Tooltip("Additional time (seconds) granted per meter of straight-line distance.")]
        [Min(0.05f)] public float secondsPerMeter = 0.24f;
        [Tooltip("Minimum clamped timer duration (seconds).")]
        [Min(8f)] public float minTimerSeconds = 24f;
        [Tooltip("Maximum clamped timer duration (seconds).")]
        [Min(15f)] public float maxTimerSeconds = 75f;
        [Tooltip("Remaining seconds threshold where urgent timer warning feedback triggers.")]
        [Min(2f)] public float lowTimeWarningThreshold = 8f;

        [Header("Base & Speed Rewards")]
        [Min(0)] public int parcelPickupPoints = 100;
        [Min(50)] public int baseDeliveryPoints = 500;
        [Tooltip("Maximum extra bonus points awarded for fast delivery (scaled by remaining time fraction).")]
        [Min(0)] public int maxSpeedBonusPoints = 450;

        [Header("Drift & Combo Route Integration (No Double-Counting)")]
        [Tooltip("Delivery style bonus multiplier applied to controlled drift points earned during the route (kept separate from DriftScorer's raw drift total).")]
        [Range(0f, 2f)] public float routeDriftStyleBonusFactor = 0.50f;
        [Tooltip("Maximum route drift style bonus awarded on a single delivery.")]
        [Min(0)] public int maxRouteDriftStyleBonus = 600;
        [Tooltip("Bonus points per +0.5x peak combo step achieved above 1.0x during the route.")]
        [Min(0)] public int peakComboStepBonusPoints = 75;

        [Header("Clean Driving & Penalties")]
        [Tooltip("Bonus awarded when a parcel is delivered with zero hard wall/obstacle collisions.")]
        [Min(0)] public int cleanDrivingBonusPoints = 250;
        [Tooltip("Minimum relative impact speed (m/s) counted as a hard wall/obstacle collision.")]
        [Min(1f)] public float hardCollisionSpeedThresholdMs = 6.5f;
        [Tooltip("Delivery score penalty per hard wall collision during an active delivery (clamped so delivery reward never goes negative).")]
        [Min(0)] public int collisionPenaltyPerHit = 75;
        [Tooltip("Score penalty applied when the delivery countdown timer expires.")]
        [Min(0)] public int timeExpiredScorePenalty = 150;

        [Header("Delivery Grade Thresholds (Single-Delivery Score)")]
        [Tooltip("Minimum single-delivery score required for Silver grade (below this is Bronze).")]
        [Min(100)] public int silverScoreThreshold = 850;
        [Tooltip("Minimum single-delivery score required for Gold grade.")]
        [Min(200)] public int goldScoreThreshold = 1150;
        [Tooltip("Minimum single-delivery score + clean driving required for a PERFECT DELIVERY! callout.")]
        [Min(250)] public int perfectDeliveryThreshold = 1300;

        [Header("Navigation")]
        [Tooltip("Enable optional lightweight city road-grid path calculation alongside direct waypoint guidance.")]
        public bool enableOptionalRoadPathCalculation = true;
        [Tooltip("Delay (seconds) after completing or failing a delivery before spawning the next pickup.")]
        [Range(0f, 3f)] public float nextObjectiveDelaySeconds = 0.35f;

        public float CalculateTimeLimit(float straightLineDistanceMeters)
        {
            float raw = baseDeliveryTimeSeconds + Mathf.Max(0f, straightLineDistanceMeters) * secondsPerMeter;
            return Mathf.Clamp(Mathf.Round(raw), minTimerSeconds, maxTimerSeconds);
        }

        public DeliveryGrade EvaluateGrade(int singleDeliveryScore)
        {
            if (singleDeliveryScore >= goldScoreThreshold)
                return DeliveryGrade.Gold;
            if (singleDeliveryScore >= silverScoreThreshold)
                return DeliveryGrade.Silver;
            return DeliveryGrade.Bronze;
        }
    }
}
