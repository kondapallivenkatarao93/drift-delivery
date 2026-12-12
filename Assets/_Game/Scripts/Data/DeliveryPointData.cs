using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Configurable metadata asset for a named pickup/delivery location in the city.
    /// </summary>
    [CreateAssetMenu(fileName = "DeliveryPointData", menuName = "Drift Delivery/Delivery Point Data")]
    public class DeliveryPointData : ScriptableObject
    {
        [Tooltip("Unique stable identifier for this location (e.g. 'dt_office_tower').")]
        public string pointId = "dt_office";

        [Tooltip("Player-facing destination name shown on the HUD and navigation indicator.")]
        public string displayName = "Downtown Office";

        [Tooltip("City district label (Downtown, Commercial, Residential, Industrial, Eco-Park).")]
        public string districtName = "Downtown";

        [Tooltip("Optional route reward multiplier for challenging drop-offs.")]
        [Range(0.8f, 1.5f)] public float rewardMultiplier = 1.0f;

        [Tooltip("Accent color used for location badges.")]
        public Color districtAccentColor = new Color(0.28f, 0.85f, 1.0f, 1f);
    }
}
