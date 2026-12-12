using UnityEngine;

namespace DriftDelivery
{
    public enum SurfaceKind
    {
        Asphalt = 0,
        WetAsphalt = 1,
        Dirt = 2
    }

    /// <summary>
    /// Reusable ScriptableObject defining tire grip multipliers, rolling drag,
    /// smoke intensity/tint, skid mark appearance, and tire screech response for a driving surface.
    /// </summary>
    [CreateAssetMenu(fileName = "Surface_Asphalt", menuName = "DriftDelivery/Surface Data", order = 2)]
    public class SurfaceData : ScriptableObject
    {
        [Header("Identity")]
        public string displayName = "Asphalt";
        public SurfaceKind surfaceKind = SurfaceKind.Asphalt;

        [Header("Physics Grip Multipliers")]
        [Tooltip("Multiplier applied to WheelCollider forward friction stiffness (1.0 = baseline dry asphalt).")]
        [Range(0.2f, 2.0f)]
        public float forwardFrictionMultiplier = 1.0f;

        [Tooltip("Multiplier applied to WheelCollider normal sideways friction stiffness (1.0 = baseline dry asphalt).")]
        [Range(0.2f, 2.0f)]
        public float sidewaysFrictionMultiplier = 1.0f;

        [Tooltip("Multiplier applied to rear lateral drift stiffness during drifting/handbrake.")]
        [Range(0.2f, 2.0f)]
        public float driftGripMultiplier = 1.0f;

        [Tooltip("Extra rolling drag multiplier (1.0 = normal pavement, >1.0 = loose dirt/gravel resistance).")]
        [Range(0.5f, 3.0f)]
        public float rollingResistanceMultiplier = 1.0f;

        [Header("Visual & Audio Feedback")]
        [Tooltip("Multiplier applied to rear tire smoke / spray / dust emission rate.")]
        [Range(0f, 2.5f)]
        public float tireSmokeIntensity = 1.0f;

        [Tooltip("Particle tint color for smoke (white-gray), wet spray (cool blue-white), or dirt dust (tan).")]
        public Color smokeColor = new Color(0.92f, 0.93f, 0.96f, 0.56f);

        [Tooltip("Skid mark / tire track tint color on this surface.")]
        public Color skidMarkColor = new Color(0.07f, 0.07f, 0.09f, 0.92f);

        [Tooltip("Multiplier applied to tire screech volume (high on dry asphalt, moderate on wet, low on dirt).")]
        [Range(0f, 2.0f)]
        public float tireScreechIntensity = 1.0f;

        [Tooltip("Pitch multiplier applied to tire audio on this surface.")]
        [Range(0.5f, 1.5f)]
        public float tireScreechPitchMultiplier = 1.0f;
    }
}
