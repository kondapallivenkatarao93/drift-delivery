using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Arcade third-person racing chase camera.
    /// Phase 2 polish: critically damped speed distance & FOV transitions, subtle drift Dutch-roll lean,
    /// longitudinal acceleration surge/braking tuck, and sharp drift-angle visibility framing without shake.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    [DisallowMultipleComponent]
    public class DriftFollowCamera : MonoBehaviour
    {
        [Header("Targets")]
        [SerializeField] private CarController targetCar;
        [SerializeField] private Transform lookAtTarget;

        [Header("Follow Framing")]
        [SerializeField] [Range(3f, 15f)] private float followDistance = 6.1f;
        [SerializeField] [Range(1f, 8f)] private float followHeight = 2.60f;
        [SerializeField] [Range(0f, 3f)] private float lookAheadOffset = 0.72f;

        [Header("Speed & Acceleration Response")]
        [SerializeField] [Range(0f, 4f)] private float highSpeedExtraDistance = 1.50f;
        [SerializeField] [Range(45f, 80f)] private float baseFieldOfView = 60f;
        [SerializeField] [Range(0f, 15f)] private float highSpeedExtraFov = 7.0f;
        [Tooltip("Extra distance lag during hard acceleration (+m) and forward tuck under braking (-m).")]
        [SerializeField] [Range(0f, 1.2f)] private float accelerationSurgeDistance = 0.42f;
        [Tooltip("Subtle upward pitch tilt (degrees) under hard forward acceleration.")]
        [SerializeField] [Range(0f, 3f)] private float accelerationPitchResponse = 0.85f;

        [Header("Drift Framing & Lean")]
        [Tooltip("Blends orbit heading toward the velocity vector so sharp drift angles stay centered on screen.")]
        [SerializeField] [Range(0f, 0.90f)] private float driftVelocityFollowBlend = 0.68f;
        [Tooltip("Subtle lateral look offset into the drift direction to keep the sliding car & rear smoke framed.")]
        [SerializeField] [Range(0f, 2f)] private float driftLateralFramingOffset = 0.72f;
        [Tooltip("Slight arcade camera lean (Dutch roll in degrees) during active drifting.")]
        [SerializeField] [Range(0f, 6f)] private float maxDriftLeanDegrees = 2.4f;

        [Header("Smoothing Times")]
        [SerializeField] [Range(2f, 20f)] private float positionDamping = 10.5f;
        [SerializeField] [Range(2f, 20f)] private float rotationYawDamping = 7.2f;
        [SerializeField] [Range(2f, 20f)] private float lookRotationDamping = 13.0f;
        [SerializeField] [Range(0.05f, 1.0f)] private float distanceSmoothTime = 0.22f;
        [SerializeField] [Range(0.05f, 1.0f)] private float fovSmoothTime = 0.24f;
        [SerializeField] [Range(0.05f, 1.0f)] private float leanSmoothTime = 0.20f;

        private Camera _camera;
        private Vector3 _smoothedOrbitForward = Vector3.forward;
        private float _smoothedLateralOffset;
        private float _smoothedExtraDistance;
        private float _extraDistVel;
        private float _smoothedFov;
        private float _fovVel;
        private float _smoothedLeanDeg;
        private float _leanVel;
        private float _smoothedAccelPitch;
        private Vector3 _impactPositionOffset;
        private float _impactRollDeg;
        private bool _initialized;

        public CarController TargetCar => targetCar;
        public float CurrentLeanDegrees => _smoothedLeanDeg;
        public float CurrentExtraDistance => _smoothedExtraDistance;
        public float CurrentFieldOfView => _camera != null ? _camera.fieldOfView : baseFieldOfView;

        /// <summary>
        /// Subtle, critically-damped collision / Bump-to-Steal camera response (max ~0.22m / 1.4 deg).
        /// Never shakes excessively or interferes with steering/driving control.
        /// </summary>
        public void TriggerImpactImpulse(Vector3 worldImpulseDir, float intensity01)
        {
            if (!GameSettingsManager.CameraImpactFeedback)
                return;

            float clamped = Mathf.Clamp01(intensity01);
            if (clamped <= 0.02f)
                return;

            Vector3 dir = worldImpulseDir.sqrMagnitude > 0.001f ? worldImpulseDir.normalized : Vector3.back;
            _impactPositionOffset = Vector3.ClampMagnitude(_impactPositionOffset + dir * (0.20f * clamped), 0.24f);
            float sideSign = Vector3.Dot(transform.right, dir) >= 0f ? 1f : -1f;
            _impactRollDeg = Mathf.Clamp(_impactRollDeg + sideSign * 1.35f * clamped, -1.6f, 1.6f);
        }

        private void Awake()
        {
            _camera = GetComponent<Camera>();
            _smoothedFov = baseFieldOfView;
        }

        private void Start()
        {
            AutoResolveTargets();
            SnapToTarget();
        }

        public void SetTarget(CarController car, Transform cameraTargetTransform = null)
        {
            targetCar = car;
            lookAtTarget = cameraTargetTransform;
            AutoResolveTargets();
            SnapToTarget();
        }

        private void AutoResolveTargets()
        {
            if (targetCar == null)
                targetCar = FindAnyObjectByType<CarController>();

            if (targetCar != null && lookAtTarget == null)
            {
                Transform child = targetCar.transform.Find("CameraTarget");
                lookAtTarget = child != null ? child : targetCar.transform;
            }
        }

        public void SnapToTarget()
        {
            if (targetCar == null)
                return;

            Vector3 flatFwd = targetCar.transform.forward;
            flatFwd.y = 0f;
            if (flatFwd.sqrMagnitude < 0.001f)
                flatFwd = Vector3.forward;

            _smoothedOrbitForward = flatFwd.normalized;
            _smoothedLateralOffset = 0f;
            _smoothedExtraDistance = 0f;
            _extraDistVel = 0f;
            _smoothedFov = baseFieldOfView;
            _fovVel = 0f;
            _smoothedLeanDeg = 0f;
            _leanVel = 0f;
            _smoothedAccelPitch = 0f;

            Vector3 pivot = GetPivotPosition();
            transform.position = pivot - _smoothedOrbitForward * followDistance + Vector3.up * followHeight;
            transform.LookAt(pivot + _smoothedOrbitForward * lookAheadOffset);

            if (_camera != null)
                _camera.fieldOfView = baseFieldOfView;

            _initialized = true;
        }

        private Vector3 GetPivotPosition()
        {
            if (lookAtTarget != null)
                return lookAtTarget.position;
            return targetCar.transform.position + Vector3.up * 0.85f;
        }

        private void LateUpdate()
        {
            if (targetCar == null)
                return;

            if (!_initialized)
                SnapToTarget();

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            Vector3 pivot = GetPivotPosition();
            if (Vector3.Distance(transform.position, pivot) > (followDistance + highSpeedExtraDistance) * 4f)
            {
                SnapToTarget();
                return;
            }

            Vector3 carFwd = targetCar.transform.forward;
            carFwd.y = 0f;
            if (carFwd.sqrMagnitude < 0.001f)
                carFwd = _smoothedOrbitForward;
            carFwd.Normalize();

            Vector3 desiredOrbitFwd = carFwd;

            // Keep vehicle clearly visible even during sharp 50-75 deg drift angles by tracking velocity trajectory
            if (targetCar.ForwardSpeedMs > 1.5f && targetCar.Rb != null)
            {
                Vector3 flatVel = targetCar.Rb.linearVelocity;
                flatVel.y = 0f;
                if (flatVel.sqrMagnitude > 3.5f)
                {
                    Vector3 velDir = flatVel.normalized;
                    float sharpAngleBoost = Mathf.InverseLerp(40f, 75f, targetCar.AbsSlipAngleDegrees) * 0.16f;
                    float blendCap = Mathf.Clamp01(driftVelocityFollowBlend + sharpAngleBoost);
                    float driftBlend = Mathf.InverseLerp(5f, 36f, targetCar.AbsSlipAngleDegrees) * blendCap;
                    desiredOrbitFwd = Vector3.Slerp(carFwd, velDir, driftBlend).normalized;
                }
            }

            float yawAlpha = 1f - Mathf.Exp(-rotationYawDamping * dt);
            _smoothedOrbitForward = Vector3.Slerp(_smoothedOrbitForward, desiredOrbitFwd, yawAlpha).normalized;

            // Smooth speed-based distance + longitudinal acceleration surge / braking tuck
            float accelNorm = Mathf.Clamp(targetCar.LongitudinalAccelMs2 / 9.81f, -0.85f, 1.0f);
            float accelOffset = accelNorm * accelerationSurgeDistance;
            // Pull back slightly extra at very sharp drift angles (>42 deg) so wide vehicle profile stays comfortably framed
            float sharpDriftPullback = Mathf.InverseLerp(38f, 72f, targetCar.AbsSlipAngleDegrees) * 0.55f;
            float targetExtraDist = targetCar.NormalizedSpeed * highSpeedExtraDistance + accelOffset + sharpDriftPullback;

            _smoothedExtraDistance = Mathf.SmoothDamp(_smoothedExtraDistance, targetExtraDist, ref _extraDistVel, distanceSmoothTime, Mathf.Infinity, dt);
            float activeDistance = Mathf.Max(followDistance * 0.78f, followDistance + _smoothedExtraDistance);

            // Lateral framing & slight arcade drift lean (Dutch roll)
            float signedDriftNorm = Mathf.Clamp(targetCar.SlipAngleDegrees / 42f, -1f, 1f);
            float targetLateral = (targetCar.AbsSlipAngleDegrees > 8f && targetCar.ForwardSpeedMs > 2f)
                ? signedDriftNorm * driftLateralFramingOffset
                : 0f;
            _smoothedLateralOffset = Mathf.Lerp(_smoothedLateralOffset, targetLateral, 1f - Mathf.Exp(-5.5f * dt));

            float targetLean = (targetCar.AbsSlipAngleDegrees > 10f && targetCar.ForwardSpeedMs > 2.5f)
                ? signedDriftNorm * maxDriftLeanDegrees * Mathf.Clamp01(targetCar.CurrentSpeedKmh / 35f)
                : 0f;
            _smoothedLeanDeg = Mathf.SmoothDamp(_smoothedLeanDeg, targetLean, ref _leanVel, leanSmoothTime, Mathf.Infinity, dt);

            float targetAccelPitch = -accelNorm * accelerationPitchResponse;
            _smoothedAccelPitch = Mathf.Lerp(_smoothedAccelPitch, targetAccelPitch, 1f - Mathf.Exp(-6f * dt));

            Vector3 orbitRight = Vector3.Cross(Vector3.up, _smoothedOrbitForward).normalized;
            Vector3 desiredCamPos = pivot
                                    - _smoothedOrbitForward * activeDistance
                                    + Vector3.up * followHeight
                                    + orbitRight * (_smoothedLateralOffset * 0.45f);

            if (desiredCamPos.y < 0.65f)
                desiredCamPos.y = 0.65f;

            float posAlpha = 1f - Mathf.Exp(-positionDamping * dt);
            _impactPositionOffset = Vector3.Lerp(_impactPositionOffset, Vector3.zero, 1f - Mathf.Exp(-14f * dt));
            _impactRollDeg = Mathf.Lerp(_impactRollDeg, 0f, 1f - Mathf.Exp(-14f * dt));
            transform.position = Vector3.Lerp(transform.position, desiredCamPos, posAlpha) + _impactPositionOffset;

            Vector3 lookPoint = pivot
                                + _smoothedOrbitForward * lookAheadOffset
                                + orbitRight * (_smoothedLateralOffset * 0.65f)
                                + Vector3.up * (_smoothedAccelPitch * 0.08f);

            Vector3 toLook = lookPoint - transform.position;
            if (toLook.sqrMagnitude > 0.001f)
            {
                Quaternion baseLookRot = Quaternion.LookRotation(toLook.normalized, Vector3.up);
                Quaternion leanedRot = baseLookRot * Quaternion.Euler(0f, 0f, _smoothedLeanDeg + _impactRollDeg);
                float rotAlpha = 1f - Mathf.Exp(-lookRotationDamping * dt);
                transform.rotation = Quaternion.Slerp(transform.rotation, leanedRot, rotAlpha);
            }

            if (_camera != null)
            {
                float speedFovAdd = GameSettingsManager.DynamicSpeedFov
                    ? (targetCar.NormalizedSpeed * highSpeedExtraFov + Mathf.Max(0f, accelNorm) * 1.2f)
                    : 0f;
                float targetFov = baseFieldOfView + speedFovAdd;
                _smoothedFov = Mathf.SmoothDamp(_smoothedFov, targetFov, ref _fovVel, fovSmoothTime, Mathf.Infinity, dt);
                _camera.fieldOfView = _smoothedFov;
            }
        }
    }
}
