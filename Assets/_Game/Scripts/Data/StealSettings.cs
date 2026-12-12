using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Configurable ScriptableObject controlling server-authoritative Bump-to-Steal physics thresholds,
    /// distance validation, protection timers, and steal cooldowns.
    /// </summary>
    [CreateAssetMenu(fileName = "DefaultStealSettings", menuName = "Drift Delivery/Steal Settings")]
    public class StealSettings : ScriptableObject
    {
        [Header("Collision & Distance Validation")]
        [Tooltip("Minimum collision relative impact speed (m/s) required to trigger a parcel steal.")]
        [Min(1f)] public float minCollisionImpactSpeedMs = 5.0f;

        [Tooltip("Minimum relative velocity magnitude (m/s) between the two vehicles at contact.")]
        [Min(1f)] public float minRelativeVelocityMs = 5.0f;

        [Tooltip("Maximum center-to-center vehicle distance (meters) allowed for a genuine steal contact.")]
        [Range(2f, 8f)] public float maxStealDistanceMeters = 4.6f;

        [Header("Cooldown & Protection Timers")]
        [Tooltip("Global cooldown (seconds) between consecutive steals.")]
        [Min(0.2f)] public float stealCooldownSeconds = 2.0f;

        [Tooltip("Immunity window (seconds) protecting a player right after picking up a fresh parcel.")]
        [Min(0f)] public float protectionAfterPickupSeconds = 1.5f;

        [Tooltip("Immunity window (seconds) protecting the new carrier right after stealing a parcel.")]
        [Min(0f)] public float protectionAfterStealSeconds = 2.0f;

        [Header("Transfer Mode & Rewards")]
        [Tooltip("If false (default), parcel transfers directly onto the attacker's vehicle. If true, drops parcel onto the road nearby.")]
        public bool dropParcelInsteadOfDirectTransfer = false;

        [Tooltip("Score bonus awarded to a player for executing a successful steal.")]
        [Min(0)] public int stealScoreBonus = 250;
    }
}
