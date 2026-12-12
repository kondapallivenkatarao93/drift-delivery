using UnityEngine;

namespace DriftDelivery
{
    [CreateAssetMenu(fileName = "DefaultCarStats", menuName = "DriftDelivery/Car Stats", order = 1)]
    public class CarStats : ScriptableObject
    {
        [Header("Speed & Drivetrain")]
        [Tooltip("Maximum forward speed in km/h.")]
        [Min(10f)]
        public float maxSpeed = 105f;

        [Tooltip("Maximum reverse speed in km/h.")]
        [Min(5f)]
        public float maxReverseSpeed = 32f;

        [Tooltip("Peak motor torque applied across the driven rear wheels (Nm).")]
        [Min(100f)]
        public float accelerationTorque = 3300f;

        [Tooltip("Brake torque applied per wheel during normal braking (Nm).")]
        [Min(100f)]
        public float brakeTorque = 2600f;

        [Tooltip("Motor torque applied across the driven rear wheels when reversing (Nm).")]
        [Min(100f)]
        public float reverseTorque = 1800f;

        [Tooltip("Maximum forward speed (m/s) below which holding reverse switches from braking to reversing.")]
        [Range(0.5f, 5f)]
        public float reverseEngageThresholdSpeed = 1.8f;

        [Tooltip("Gentle coasting drag torque per wheel when neither throttle nor brake is pressed.")]
        [Min(0f)]
        public float coastBrakeTorque = 90f;

        [Tooltip("Normalized speed (0..1) to torque multiplier curve for responsive launch and smooth top-end taper.")]
        public AnimationCurve accelerationCurve = new AnimationCurve(
            new Keyframe(0f, 1.0f),
            new Keyframe(0.45f, 0.96f),
            new Keyframe(0.82f, 0.72f),
            new Keyframe(1.0f, 0.0f)
        );

        [Header("Steering")]
        [Tooltip("Maximum front wheel steering angle in degrees at low speed.")]
        [Range(15f, 50f)]
        public float maxSteeringAngle = 35f;

        [Tooltip("Multiplier applied to maxSteeringAngle at full top speed to prevent high-speed twitchiness.")]
        [Range(0.25f, 1f)]
        public float highSpeedSteeringFactor = 0.54f;

        [Tooltip("Extra steering angle (degrees) unlocked when counter-steering during an active drift.")]
        [Range(0f, 18f)]
        public float counterSteerAngleBonus = 8f;

        [Tooltip("Interpolation rate for steering input response.")]
        [Range(2f, 25f)]
        public float steeringSensitivity = 11f;

        [Header("Grip & Drift Mechanics")]
        [Tooltip("Front wheel lateral & longitudinal friction stiffness.")]
        [Range(0.5f, 4f)]
        public float frontWheelGrip = 2.15f;

        [Tooltip("Rear wheel normal lateral & longitudinal friction stiffness.")]
        [Range(0.5f, 4f)]
        public float rearWheelGrip = 2.15f;

        [Tooltip("Reduced rear wheel lateral friction stiffness while drifting / holding handbrake.")]
        [Range(0.2f, 2f)]
        public float rearWheelDriftGrip = 1.06f;

        [Tooltip("Rear brake torque applied by handbrake (reduced automatically while on throttle to sustain power drifts).")]
        [Min(100f)]
        public float handbrakeStrength = 1900f;

        [Tooltip("How fast rear lateral grip recovers after releasing handbrake (stiffness units/sec).")]
        [Range(0.5f, 12f)]
        public float gripRecoverySpeed = 3.8f;

        [Tooltip("Forward drive force assist applied during throttle-on drifts to preserve forward momentum.")]
        [Min(0f)]
        public float driftMomentumAssist = 6200f;

        [Tooltip("Yaw damping factor that prevents uncontrolled spinouts and helps natural drift recovery.")]
        [Range(0f, 8f)]
        public float yawStabilityDamping = 3.2f;

        [Header("Chassis, Suspension & Stability")]
        [Tooltip("Rigidbody vehicle mass in kg.")]
        [Min(300f)]
        public float vehicleMass = 1200f;

        [Tooltip("Rigidbody center of mass in vehicle local space (low Y prevents rollover).")]
        public Vector3 centerOfMassOffset = new Vector3(0f, 0.16f, 0.02f);

        [Tooltip("Aerodynamic downforce coefficient (Newtons per m/s of speed).")]
        [Min(0f)]
        public float downforce = 45f;

        [Tooltip("Anti-roll bar stiffness per axle to prevent excessive body roll and bouncing.")]
        [Min(0f)]
        public float antiRollStiffness = 9500f;

        [Header("Drift Scoring")]
        [Tooltip("Minimum slip angle (degrees) between car forward and velocity vector to count as drifting.")]
        [Range(5f, 45f)]
        public float driftAngleThreshold = 14f;

        [Tooltip("Maximum controlled slip angle (degrees); beyond this is considered spinning out.")]
        [Range(55f, 110f)]
        public float maxControlledDriftAngle = 84f;

        [Tooltip("Minimum vehicle speed (km/h) required to earn drift points (ignores stationary wheelspin & slow turns).")]
        [Min(5f)]
        public float minimumDriftSpeed = 16f;

        [Tooltip("Base drift points awarded per second before angle, speed, and combo scaling.")]
        [Min(1f)]
        public float driftScoreMultiplier = 40f;

        [Tooltip("Seconds of continuous controlled drifting required to advance each +0.5x combo step.")]
        [Range(0.5f, 5f)]
        public float comboStepDuration = 1.4f;

        [Tooltip("Maximum combo multiplier cap.")]
        [Range(1f, 10f)]
        public float maxComboMultiplier = 5f;

        [Tooltip("Grace window (seconds) after straightening out to chain another drift before combo resets.")]
        [Range(0.2f, 3f)]
        public float comboGraceDuration = 1.25f;
    }
}
