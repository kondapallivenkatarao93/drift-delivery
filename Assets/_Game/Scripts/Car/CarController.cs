using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Arcade rear-wheel-drive drift physics controller powered strictly by Rigidbody and four WheelColliders.
    /// Phase 2 refinements: progressive handbrake pressure, accelerated counter-steering response,
    /// smooth grip-to-drift & corner-exit recovery, per-wheel SurfaceData friction multipliers,
    /// anti-roll bars, aerodynamic downforce, and symmetric left/right stability.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(CarInput))]
    [DisallowMultipleComponent]
    public class CarController : MonoBehaviour
    {
        [Header("Tuning & Default Surface")]
        [SerializeField] private CarStats stats;
        [SerializeField] private SurfaceData defaultSurface;

        [Header("Wheel Colliders")]
        [SerializeField] private WheelCollider frontLeftCollider;
        [SerializeField] private WheelCollider frontRightCollider;
        [SerializeField] private WheelCollider rearLeftCollider;
        [SerializeField] private WheelCollider rearRightCollider;

        private Rigidbody _rb;
        private CarInput _input;
        private CarStats _runtimeFallbackStats;
        private SurfaceData _runtimeFallbackSurface;

        private float _smoothedSteerInput;
        private float _currentSteerAngle;
        private float _currentRearLateralGrip;
        private float _handbrakeEngageTimer;
        private float _handbrakeAmount;
        private float _previousForwardSpeedMs;

        // Per-wheel smoothed surface multipliers (FL=0, FR=1, RL=2, RR=3) for seamless surface transitions
        private readonly float[] _wheelFwdSurfMult = { 1f, 1f, 1f, 1f };
        private readonly float[] _wheelSideSurfMult = { 1f, 1f, 1f, 1f };
        private readonly float[] _wheelDriftSurfMult = { 1f, 1f, 1f, 1f };
        private SurfaceData _dominantSurface;

        public CarStats Stats => stats != null ? stats : _runtimeFallbackStats;
        public SurfaceData DefaultSurface => defaultSurface != null ? defaultSurface : _runtimeFallbackSurface;
        public SurfaceData DominantSurface => _dominantSurface != null ? _dominantSurface : DefaultSurface;
        public string DominantSurfaceName => DominantSurface != null ? DominantSurface.displayName : "Asphalt";

        public Rigidbody Rb => _rb;
        public CarInput Input => _input;

        public WheelCollider FrontLeftCollider => frontLeftCollider;
        public WheelCollider FrontRightCollider => frontRightCollider;
        public WheelCollider RearLeftCollider => rearLeftCollider;
        public WheelCollider RearRightCollider => rearRightCollider;

        public float CurrentSpeedMs { get; private set; }
        public float CurrentSpeedKmh => CurrentSpeedMs * 3.6f;
        public float ForwardSpeedMs { get; private set; }
        public float LongitudinalAccelMs2 { get; private set; }
        public float NormalizedSpeed => Mathf.Clamp01(CurrentSpeedKmh / Mathf.Max(1f, Stats.maxSpeed));

        /// <summary>Signed horizontal slip angle in degrees (+ sliding left / nose left of vel, - sliding right / nose right of vel).</summary>
        public float SlipAngleDegrees { get; private set; }
        public float AbsSlipAngleDegrees => Mathf.Abs(SlipAngleDegrees);

        public float CurrentSteerAngle => _currentSteerAngle;
        public float CurrentRearLateralGrip => _currentRearLateralGrip;
        public float EffectiveRearLateralStiffness { get; private set; }
        public float HandbrakePressure => _handbrakeAmount;
        public float RearLateralSlip { get; private set; }
        public float RearForwardSlip { get; private set; }
        public float EstimatedEngineNormalizedRpm { get; private set; }

        public int GroundedWheelCount { get; private set; }
        public bool IsGrounded => GroundedWheelCount >= 2;
        public bool AreRearWheelsGrounded { get; private set; }
        public bool IsHandbrakeActive { get; private set; }
        public bool IsBraking { get; private set; }
        public bool IsReversing { get; private set; }
        public bool IsDrifting { get; private set; }

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _input = GetComponent<CarInput>();

            if (stats == null)
                _runtimeFallbackStats = ScriptableObject.CreateInstance<CarStats>();
            if (defaultSurface == null)
                _runtimeFallbackSurface = ScriptableObject.CreateInstance<SurfaceData>();

            _dominantSurface = DefaultSurface;
            ApplyChassisSettings();
            InitializeWheelFriction();
        }

        private void OnValidate()
        {
            if (_rb != null && stats != null)
            {
                _rb.mass = stats.vehicleMass;
                _rb.centerOfMass = stats.centerOfMassOffset;
            }
        }

        public void SetStats(CarStats newStats)
        {
            if (newStats == null)
                return;

            stats = newStats;
            if (_rb != null)
            {
                ApplyChassisSettings();
                InitializeWheelFriction();
            }
        }

        public void ApplyChassisSettings()
        {
            CarStats s = Stats;
            _rb.mass = s.vehicleMass;
            _rb.centerOfMass = s.centerOfMassOffset;
            _rb.linearDamping = 0.04f;
            _rb.angularDamping = 0.65f;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        }

        private void InitializeWheelFriction()
        {
            CarStats s = Stats;
            _currentRearLateralGrip = s.rearWheelGrip;
            EffectiveRearLateralStiffness = s.rearWheelGrip;

            for (int i = 0; i < 4; i++)
            {
                _wheelFwdSurfMult[i] = 1f;
                _wheelSideSurfMult[i] = 1f;
                _wheelDriftSurfMult[i] = 1f;
            }

            ConfigureWheelFriction(frontLeftCollider, s.frontWheelGrip, s.frontWheelGrip);
            ConfigureWheelFriction(frontRightCollider, s.frontWheelGrip, s.frontWheelGrip);
            ConfigureWheelFriction(rearLeftCollider, s.rearWheelGrip, _currentRearLateralGrip);
            ConfigureWheelFriction(rearRightCollider, s.rearWheelGrip, _currentRearLateralGrip);

            ConfigureSubsteps(frontLeftCollider);
            ConfigureSubsteps(frontRightCollider);
            ConfigureSubsteps(rearLeftCollider);
            ConfigureSubsteps(rearRightCollider);
        }

        private static void ConfigureSubsteps(WheelCollider wc)
        {
            if (wc != null)
                wc.ConfigureVehicleSubsteps(5f, 14, 16);
        }

        private static void ConfigureWheelFriction(WheelCollider wc, float forwardStiffness, float sidewaysStiffness)
        {
            if (wc == null)
                return;

            WheelFrictionCurve fwd = wc.forwardFriction;
            fwd.extremumSlip = 0.4f;
            fwd.extremumValue = 1.0f;
            fwd.asymptoteSlip = 0.8f;
            fwd.asymptoteValue = 0.78f;
            fwd.stiffness = forwardStiffness;
            wc.forwardFriction = fwd;

            WheelFrictionCurve side = wc.sidewaysFriction;
            side.extremumSlip = 0.28f;
            side.extremumValue = 1.0f;
            side.asymptoteSlip = 0.65f;
            side.asymptoteValue = 0.75f;
            side.stiffness = sidewaysStiffness;
            wc.sidewaysFriction = side;
        }

        private static void SetWheelStiffness(WheelCollider wc, float forwardStiffness, float sidewaysStiffness)
        {
            if (wc == null)
                return;

            WheelFrictionCurve fwd = wc.forwardFriction;
            if (Mathf.Abs(fwd.stiffness - forwardStiffness) > 0.002f)
            {
                fwd.stiffness = forwardStiffness;
                wc.forwardFriction = fwd;
            }

            WheelFrictionCurve side = wc.sidewaysFriction;
            if (Mathf.Abs(side.stiffness - sidewaysStiffness) > 0.002f)
            {
                side.stiffness = sidewaysStiffness;
                wc.sidewaysFriction = side;
            }
        }

        private void FixedUpdate()
        {
            if (frontLeftCollider == null || frontRightCollider == null ||
                rearLeftCollider == null || rearRightCollider == null)
                return;

            CarStats s = Stats;
            _rb.mass = s.vehicleMass;
            _rb.centerOfMass = s.centerOfMassOffset;

            UpdateKinematicsAndSurfaces(s);
            UpdateSteering(s);
            UpdateDriftAndSurfaceGrip(s);
            UpdateDrivetrainAndBrakes(s);
            UpdateStabilityAndDownforce(s);
            UpdateSimulatedEngineRpm();
        }

        private void UpdateKinematicsAndSurfaces(CarStats s)
        {
            float dt = Time.fixedDeltaTime;
            Vector3 vel = _rb.linearVelocity;
            CurrentSpeedMs = vel.magnitude;

            float newForwardSpeed = Vector3.Dot(vel, transform.forward);
            if (dt > 0.0001f)
            {
                float rawAccel = (newForwardSpeed - _previousForwardSpeedMs) / dt;
                LongitudinalAccelMs2 = Mathf.Lerp(LongitudinalAccelMs2, Mathf.Clamp(rawAccel, -25f, 20f), dt * 10f);
            }
            _previousForwardSpeedMs = newForwardSpeed;
            ForwardSpeedMs = newForwardSpeed;

            Vector3 flatVel = new Vector3(vel.x, 0f, vel.z);
            Vector3 flatFwd = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;
            float flatSpeed = flatVel.magnitude;

            if (flatSpeed > 1.25f && ForwardSpeedMs > -0.5f)
            {
                SlipAngleDegrees = Vector3.SignedAngle(flatFwd, flatVel.normalized, Vector3.up);
            }
            else
            {
                SlipAngleDegrees = 0f;
            }

            int grounded = 0;
            int rearGrounded = 0;
            float latSlipSum = 0f;
            float fwdSlipSum = 0f;

            SurfaceData fallbackSurf = DefaultSurface;
            SurfaceData rlSurf = null;
            SurfaceData rrSurf = null;

            if (SampleWheelSurface(0, frontLeftCollider, fallbackSurf, out WheelHit _))
                grounded++;
            if (SampleWheelSurface(1, frontRightCollider, fallbackSurf, out WheelHit _))
                grounded++;

            if (SampleWheelSurface(2, rearLeftCollider, fallbackSurf, out WheelHit hitRL, out rlSurf))
            {
                grounded++;
                rearGrounded++;
                latSlipSum += Mathf.Abs(hitRL.sidewaysSlip);
                fwdSlipSum += Mathf.Abs(hitRL.forwardSlip);
            }
            if (SampleWheelSurface(3, rearRightCollider, fallbackSurf, out WheelHit hitRR, out rrSurf))
            {
                grounded++;
                rearGrounded++;
                latSlipSum += Mathf.Abs(hitRR.sidewaysSlip);
                fwdSlipSum += Mathf.Abs(hitRR.forwardSlip);
            }

            // Dominant surface tracks rear driving wheels so VFX, audio, and HUD reflect rear traction immediately
            if (rlSurf != null && rrSurf != null)
            {
                // Prefer the lower-grip surface if straddling a boundary so the player feels/sees the slick patch
                _dominantSurface = (rlSurf.sidewaysFrictionMultiplier <= rrSurf.sidewaysFrictionMultiplier) ? rlSurf : rrSurf;
            }
            else if (rlSurf != null)
            {
                _dominantSurface = rlSurf;
            }
            else if (rrSurf != null)
            {
                _dominantSurface = rrSurf;
            }
            else if (_dominantSurface == null)
            {
                _dominantSurface = fallbackSurf;
            }

            GroundedWheelCount = grounded;
            AreRearWheelsGrounded = rearGrounded > 0;
            RearLateralSlip = rearGrounded > 0 ? (latSlipSum / rearGrounded) : 0f;
            RearForwardSlip = rearGrounded > 0 ? (fwdSlipSum / rearGrounded) : 0f;

            // Progressive handbrake pressure for smooth tap vs full drift hold
            float targetHb = _input.HandbrakeHeld ? 1f : 0f;
            float hbRate = _input.HandbrakeHeld ? 9.5f : 11.0f;
            _handbrakeAmount = Mathf.MoveTowards(_handbrakeAmount, targetHb, dt * hbRate);

            IsHandbrakeActive = _input.HandbrakeHeld || _handbrakeAmount > 0.15f;
            IsDrifting = AreRearWheelsGrounded &&
                         CurrentSpeedKmh >= s.minimumDriftSpeed * 0.75f &&
                         ForwardSpeedMs > 1.0f &&
                         (AbsSlipAngleDegrees >= s.driftAngleThreshold || (IsHandbrakeActive && AbsSlipAngleDegrees > 6f));
        }

        private bool SampleWheelSurface(int index, WheelCollider wc, SurfaceData fallback, out WheelHit hit)
        {
            return SampleWheelSurface(index, wc, fallback, out hit, out _);
        }

        private bool SampleWheelSurface(int index, WheelCollider wc, SurfaceData fallback, out WheelHit hit, out SurfaceData detectedSurface)
        {
            hit = default;
            detectedSurface = null;
            if (wc == null || !wc.GetGroundHit(out hit))
                return false;

            if (!DriveSurface.TryGetSurface(hit.collider, out detectedSurface) || detectedSurface == null)
                detectedSurface = fallback;

            float blend = Time.fixedDeltaTime * 14f;
            _wheelFwdSurfMult[index] = Mathf.Lerp(_wheelFwdSurfMult[index], detectedSurface.forwardFrictionMultiplier, blend);
            _wheelSideSurfMult[index] = Mathf.Lerp(_wheelSideSurfMult[index], detectedSurface.sidewaysFrictionMultiplier, blend);
            _wheelDriftSurfMult[index] = Mathf.Lerp(_wheelDriftSurfMult[index], detectedSurface.driftGripMultiplier, blend);
            return true;
        }

        private void UpdateSteering(CarStats s)
        {
            float rawSteer = _input.Steer;
            float dt = Time.fixedDeltaTime;

            bool isSliding = AbsSlipAngleDegrees > 8f && CurrentSpeedMs > 3f && ForwardSpeedMs > 0f;
            // Strictly symmetric counter-steer vs deeper-into-slide test:
            // SlipAngleDegrees < 0 (right turn, tail swung left) -> counter-steer is rawSteer < 0; deeper is rawSteer > 0
            // SlipAngleDegrees > 0 (left turn, tail swung right) -> counter-steer is rawSteer > 0; deeper is rawSteer < 0
            float slipTimesSteer = SlipAngleDegrees * rawSteer;
            bool isCounterSteering = isSliding && slipTimesSteer > 0.4f;
            bool isSteeringDeeperIntoSlide = isSliding && slipTimesSteer < -0.4f && AbsSlipAngleDegrees > 18f;

            // Smooth analog input filter: fast when counter-steering across center, smooth on initial turn-in
            float inputFilterRate = s.steeringSensitivity * 0.85f;
            if (isCounterSteering)
                inputFilterRate = s.steeringSensitivity * 1.55f;
            else if (Mathf.Abs(rawSteer) < 0.05f)
                inputFilterRate = s.steeringSensitivity * 1.30f;

            _smoothedSteerInput = Mathf.MoveTowards(_smoothedSteerInput, rawSteer, dt * (inputFilterRate * 0.48f));
            _smoothedSteerInput = Mathf.Lerp(_smoothedSteerInput, rawSteer, dt * inputFilterRate);

            // Speed-sensitive base steering limit so high-speed straights remain rock-solid
            float maxAngle = Mathf.Lerp(s.maxSteeringAngle, s.maxSteeringAngle * s.highSpeedSteeringFactor, NormalizedSpeed);

            if (isCounterSteering)
            {
                float slideBlend = Mathf.Clamp01((AbsSlipAngleDegrees - 8f) / 26f);
                maxAngle = Mathf.Max(maxAngle, s.maxSteeringAngle + s.counterSteerAngleBonus * slideBlend);
            }
            else if (isSteeringDeeperIntoSlide)
            {
                float saturationTaper = Mathf.Lerp(1.0f, 0.18f, Mathf.InverseLerp(22f, 46f, AbsSlipAngleDegrees));
                maxAngle *= saturationTaper;
            }

            float targetAngle = _smoothedSteerInput * maxAngle;
            float angleLerpRate = isCounterSteering ? s.steeringSensitivity * 1.45f : s.steeringSensitivity * 1.15f;
            _currentSteerAngle = Mathf.Lerp(_currentSteerAngle, targetAngle, dt * angleLerpRate);

            // Strictly symmetric Ackermann steering geometry
            if (_currentSteerAngle > 0.005f)
            {
                frontLeftCollider.steerAngle = _currentSteerAngle * 0.94f;
                frontRightCollider.steerAngle = _currentSteerAngle * 1.06f;
            }
            else if (_currentSteerAngle < -0.005f)
            {
                frontLeftCollider.steerAngle = _currentSteerAngle * 1.06f;
                frontRightCollider.steerAngle = _currentSteerAngle * 0.94f;
            }
            else
            {
                frontLeftCollider.steerAngle = 0f;
                frontRightCollider.steerAngle = 0f;
            }
        }

        private void UpdateDriftAndSurfaceGrip(CarStats s)
        {
            float dt = Time.fixedDeltaTime;

            // Front wheel per-surface stiffness
            SetWheelStiffness(
                frontLeftCollider,
                s.frontWheelGrip * _wheelFwdSurfMult[0],
                s.frontWheelGrip * _wheelSideSurfMult[0]
            );
            SetWheelStiffness(
                frontRightCollider,
                s.frontWheelGrip * _wheelFwdSurfMult[1],
                s.frontWheelGrip * _wheelSideSurfMult[1]
            );

            // Progressive handbrake drift grip blend & natural corner-exit grip restoration
            if (_handbrakeAmount > 0.05f && CurrentSpeedMs > 2.0f)
            {
                _handbrakeEngageTimer += dt;
                float targetRearGrip = Mathf.Lerp(s.rearWheelGrip, s.rearWheelDriftGrip, _handbrakeAmount);
                _currentRearLateralGrip = Mathf.Lerp(_currentRearLateralGrip, targetRearGrip, dt * 15f);
            }
            else
            {
                _handbrakeEngageTimer = 0f;
                // Smooth grip recovery: gentle while still sliding wide (prevents snap-oversteer),
                // crisper as slip angle drops under 14 deg so corner exits lock in cleanly!
                float angleEase = Mathf.Lerp(1.25f, 0.80f, Mathf.InverseLerp(8f, 38f, AbsSlipAngleDegrees));
                _currentRearLateralGrip = Mathf.MoveTowards(
                    _currentRearLateralGrip,
                    s.rearWheelGrip,
                    s.gripRecoverySpeed * angleEase * dt
                );
            }

            float driftBlend = Mathf.InverseLerp(s.rearWheelGrip, s.rearWheelDriftGrip, _currentRearLateralGrip);

            // Slight forward bite boost during throttle-on drifting & corner exit
            float baseRearFwd = (driftBlend > 0.12f && _input.Throttle > 0.1f)
                ? s.rearWheelGrip * 1.15f
                : s.rearWheelGrip;

            float rlSideMult = Mathf.Lerp(_wheelSideSurfMult[2], _wheelSideSurfMult[2] * _wheelDriftSurfMult[2], driftBlend * 0.65f);
            float rrSideMult = Mathf.Lerp(_wheelSideSurfMult[3], _wheelSideSurfMult[3] * _wheelDriftSurfMult[3], driftBlend * 0.65f);

            float rlSideStiff = _currentRearLateralGrip * rlSideMult;
            float rrSideStiff = _currentRearLateralGrip * rrSideMult;
            EffectiveRearLateralStiffness = (rlSideStiff + rrSideStiff) * 0.5f;

            SetWheelStiffness(rearLeftCollider, baseRearFwd * _wheelFwdSurfMult[2], rlSideStiff);
            SetWheelStiffness(rearRightCollider, baseRearFwd * _wheelFwdSurfMult[3], rrSideStiff);
        }

        private void UpdateDrivetrainAndBrakes(CarStats s)
        {
            float throttle = _input.Throttle;
            float brakeInput = _input.Brake;
            bool handbrake = _handbrakeAmount > 0.08f;

            float motorPerRearWheel = 0f;
            float frontBrake = 0f;
            float rearBrake = 0f;

            IsBraking = false;
            IsReversing = false;

            if (brakeInput > 0.01f)
            {
                if (ForwardSpeedMs > s.reverseEngageThresholdSpeed)
                {
                    IsBraking = true;
                    frontBrake = brakeInput * s.brakeTorque * 1.10f;
                    rearBrake = brakeInput * s.brakeTorque * 0.85f;
                }
                else if (throttle < 0.05f)
                {
                    IsReversing = true;
                    float revSpeedKmh = Mathf.Max(0f, -ForwardSpeedMs * 3.6f);
                    if (revSpeedKmh < s.maxReverseSpeed)
                    {
                        float revFade = 1f - Mathf.Clamp01(revSpeedKmh / Mathf.Max(1f, s.maxReverseSpeed));
                        motorPerRearWheel = -(s.reverseTorque * 0.5f) * brakeInput * Mathf.Sqrt(revFade);
                    }
                }
            }

            if (throttle > 0.01f && !IsBraking)
            {
                if (ForwardSpeedMs < -s.reverseEngageThresholdSpeed)
                {
                    IsBraking = true;
                    frontBrake = throttle * s.brakeTorque;
                    rearBrake = throttle * s.brakeTorque;
                }
                else
                {
                    IsReversing = false;
                    if (CurrentSpeedKmh < s.maxSpeed)
                    {
                        float speedNorm = Mathf.Clamp01(CurrentSpeedKmh / Mathf.Max(1f, s.maxSpeed));
                        float torqueMult = Mathf.Max(0f, s.accelerationCurve.Evaluate(speedNorm));
                        motorPerRearWheel = (s.accelerationTorque * 0.5f) * throttle * torqueMult;
                    }
                }
            }

            if (throttle <= 0.01f && brakeInput <= 0.01f && !handbrake)
            {
                frontBrake = s.coastBrakeTorque * 0.4f;
                rearBrake = s.coastBrakeTorque * 0.6f;
            }

            // Progressive handbrake response:
            // - On-throttle power-drift: brief proportional initial rear tug to initiate rotation, then unrestricted rear drive
            // - Off-throttle handbrake: progressive rear brake force scaled by _handbrakeAmount
            if (handbrake)
            {
                if (throttle > 0.15f && CurrentSpeedMs > 3.0f && ForwardSpeedMs > -0.5f)
                {
                    bool needInitialKick = _handbrakeEngageTimer < 0.10f && AbsSlipAngleDegrees < s.driftAngleThreshold;
                    if (needInitialKick)
                    {
                        rearBrake = Mathf.Max(rearBrake, s.handbrakeStrength * 0.55f * _handbrakeAmount);
                        motorPerRearWheel *= (1f - _handbrakeAmount * 0.7f);
                    }
                }
                else
                {
                    rearBrake = Mathf.Max(rearBrake, s.handbrakeStrength * _handbrakeAmount);
                    if (motorPerRearWheel > 0f)
                        motorPerRearWheel = 0f;
                }
            }

            frontLeftCollider.motorTorque = 0f;
            frontRightCollider.motorTorque = 0f;
            rearLeftCollider.motorTorque = motorPerRearWheel;
            rearRightCollider.motorTorque = motorPerRearWheel;

            frontLeftCollider.brakeTorque = frontBrake;
            frontRightCollider.brakeTorque = frontBrake;
            rearLeftCollider.brakeTorque = rearBrake;
            rearRightCollider.brakeTorque = rearBrake;
        }

        private void UpdateStabilityAndDownforce(CarStats s)
        {
            ApplyAntiRollBar(frontLeftCollider, frontRightCollider, s.antiRollStiffness);
            ApplyAntiRollBar(rearLeftCollider, rearRightCollider, s.antiRollStiffness);

            if (GroundedWheelCount == 0)
                return;

            // 1. Speed-proportional aerodynamic downforce keeps handling planted up to max speed
            if (CurrentSpeedMs > 1f && s.downforce > 0f)
            {
                _rb.AddForce(-transform.up * (s.downforce * CurrentSpeedMs), ForceMode.Force);
            }

            // 2. Surface rolling resistance (e.g. loose dirt/gravel adds natural drag; dry asphalt = 1.0 -> 0 extra drag)
            SurfaceData surf = DominantSurface;
            if (surf != null && surf.rollingResistanceMultiplier > 1.01f && CurrentSpeedMs > 0.5f)
            {
                float extraDrag = (surf.rollingResistanceMultiplier - 1f) * 340f * CurrentSpeedMs;
                _rb.AddForce(-_rb.linearVelocity.normalized * extraDrag, ForceMode.Force);
            }

            // 3. Forward momentum assist during throttle-on controlled drifts & smooth corner-exit acceleration
            if (AreRearWheelsGrounded && _input.Throttle > 0.1f &&
                AbsSlipAngleDegrees > s.driftAngleThreshold * 0.65f &&
                AbsSlipAngleDegrees < s.maxControlledDriftAngle &&
                CurrentSpeedKmh < s.maxSpeed * 0.90f &&
                CurrentSpeedMs > 3.0f && ForwardSpeedMs > 0.5f)
            {
                Vector3 flatVelDir = new Vector3(_rb.linearVelocity.x, 0f, _rb.linearVelocity.z).normalized;
                Vector3 flatFwdDir = new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;

                // Blend more toward car nose as handbrake releases so corner-exit acceleration pulls cleanly onto the straight
                float noseExitBlend = Mathf.Lerp(0.32f, 0.52f, _handbrakeAmount);
                Vector3 driveDir = Vector3.Slerp(flatFwdDir, flatVelDir, noseExitBlend).normalized;

                float slipFactor = Mathf.Clamp01((AbsSlipAngleDegrees - s.driftAngleThreshold * 0.5f) / 32f);
                float speedRoom = 1f - Mathf.Clamp01(CurrentSpeedKmh / (s.maxSpeed * 0.90f));
                float surfTraction = surf != null ? Mathf.Lerp(0.75f, 1.0f, Mathf.Clamp01(surf.forwardFrictionMultiplier)) : 1.0f;

                _rb.AddForce(driveDir * (s.driftMomentumAssist * _input.Throttle * slipFactor * speedRoom * surfTraction), ForceMode.Force);
            }

            // 4. Symmetric anti-spinout yaw stability & controlled recovery from excessive drift angles
            if (s.yawStabilityDamping > 0f && CurrentSpeedMs > 2.5f && ForwardSpeedMs > 0f)
            {
                float yawRate = Vector3.Dot(_rb.angularVelocity, transform.up);

                float highAngleFactor = Mathf.InverseLerp(28f, s.maxControlledDriftAngle, AbsSlipAngleDegrees);
                float neutralSteerFactor = 1f - Mathf.Clamp01(Mathf.Abs(_input.Steer) * 1.4f);
                // Extra corner-exit yaw stabilization when off-handbrake so the car doesn't fishtail on exit
                float exitFactor = (_handbrakeAmount < 0.1f) ? Mathf.Max(neutralSteerFactor * 0.58f, 0.16f) : 0f;
                float recoveryBlend = Mathf.Max(highAngleFactor, exitFactor);

                if (recoveryBlend > 0.01f)
                {
                    float dampingTorque = -yawRate * s.yawStabilityDamping * _rb.mass * 0.55f * recoveryBlend;
                    _rb.AddTorque(transform.up * dampingTorque, ForceMode.Force);
                }

                // Controlled self-aligning recovery torque for excessive drift angles (> 42 deg up to 85 deg)
                if (AbsSlipAngleDegrees > 42f)
                {
                    float alignStrength = Mathf.InverseLerp(42f, s.maxControlledDriftAngle, AbsSlipAngleDegrees);
                    // Boost recovery torque slightly when player actively counter-steers or releases handbrake
                    bool releasingOrCountering = (_handbrakeAmount < 0.2f) || (SlipAngleDegrees * _input.Steer > 0.15f);
                    float recoveryBoost = releasingOrCountering ? 1.25f : 1.0f;
                    float alignSign = Mathf.Sign(SlipAngleDegrees);

                    _rb.AddTorque(transform.up * (alignSign * alignStrength * recoveryBoost * s.yawStabilityDamping * _rb.mass * 0.75f), ForceMode.Force);
                }
            }

            // 5. Soft overspeed drag cap
            if (CurrentSpeedKmh > s.maxSpeed)
            {
                float excessMs = (CurrentSpeedKmh - s.maxSpeed) / 3.6f;
                _rb.AddForce(-_rb.linearVelocity.normalized * (excessMs * _rb.mass * 4f), ForceMode.Force);
            }
        }

        private void ApplyAntiRollBar(WheelCollider leftWheel, WheelCollider rightWheel, float stiffness)
        {
            if (stiffness <= 0f)
                return;

            float travelL = 1.0f;
            float travelR = 1.0f;

            bool groundedL = leftWheel.GetGroundHit(out WheelHit hitL);
            if (groundedL && leftWheel.suspensionDistance > 0.001f)
            {
                travelL = (-leftWheel.transform.InverseTransformPoint(hitL.point).y - leftWheel.radius) / leftWheel.suspensionDistance;
                travelL = Mathf.Clamp01(travelL);
            }

            bool groundedR = rightWheel.GetGroundHit(out WheelHit hitR);
            if (groundedR && rightWheel.suspensionDistance > 0.001f)
            {
                travelR = (-rightWheel.transform.InverseTransformPoint(hitR.point).y - rightWheel.radius) / rightWheel.suspensionDistance;
                travelR = Mathf.Clamp01(travelR);
            }

            float antiRollForce = (travelL - travelR) * stiffness;

            if (groundedL)
                _rb.AddForceAtPosition(leftWheel.transform.up * -antiRollForce, leftWheel.transform.position, ForceMode.Force);
            if (groundedR)
                _rb.AddForceAtPosition(rightWheel.transform.up * antiRollForce, rightWheel.transform.position, ForceMode.Force);
        }

        private void UpdateSimulatedEngineRpm()
        {
            float normSpeed = NormalizedSpeed;
            float gearProgress = (normSpeed * 3.8f) % 1.0f;
            if (normSpeed >= 0.98f)
                gearProgress = 0.98f;

            float baseRpm = Mathf.Lerp(0.12f, 0.92f, normSpeed < 0.25f ? normSpeed * 3.6f : (0.32f + gearProgress * 0.68f));
            float throttleSlipBoost = _input.Throttle * Mathf.Clamp01(RearForwardSlip * 0.5f + (IsDrifting ? 0.22f : 0f)) * 0.25f;
            float targetRpm = Mathf.Clamp01(Mathf.Max(baseRpm, _input.Throttle * 0.30f) + throttleSlipBoost);

            EstimatedEngineNormalizedRpm = Mathf.Lerp(EstimatedEngineNormalizedRpm, targetRpm, Time.fixedDeltaTime * 8f);
        }

        public void ResetMotion(Vector3 worldPosition, Quaternion worldRotation)
        {
            _smoothedSteerInput = 0f;
            _currentSteerAngle = 0f;
            _handbrakeEngageTimer = 0f;
            _handbrakeAmount = 0f;
            _previousForwardSpeedMs = 0f;
            LongitudinalAccelMs2 = 0f;
            _currentRearLateralGrip = Stats.rearWheelGrip;
            EffectiveRearLateralStiffness = Stats.rearWheelGrip;
            _dominantSurface = DefaultSurface;

            for (int i = 0; i < 4; i++)
            {
                _wheelFwdSurfMult[i] = 1f;
                _wheelSideSurfMult[i] = 1f;
                _wheelDriftSurfMult[i] = 1f;
            }

            ResetSingleWheel(frontLeftCollider, Stats.frontWheelGrip);
            ResetSingleWheel(frontRightCollider, Stats.frontWheelGrip);
            ResetSingleWheel(rearLeftCollider, Stats.rearWheelGrip);
            ResetSingleWheel(rearRightCollider, Stats.rearWheelGrip);

            _rb.linearVelocity = Vector3.zero;
            _rb.angularVelocity = Vector3.zero;
            _rb.position = worldPosition;
            _rb.rotation = worldRotation;
            transform.SetPositionAndRotation(worldPosition, worldRotation);
            _rb.Sleep();
            _rb.WakeUp();

            CurrentSpeedMs = 0f;
            ForwardSpeedMs = 0f;
            SlipAngleDegrees = 0f;
            RearLateralSlip = 0f;
            RearForwardSlip = 0f;
            IsDrifting = false;
            IsBraking = false;
            IsReversing = false;
            IsHandbrakeActive = false;
        }

        private static void ResetSingleWheel(WheelCollider wc, float grip)
        {
            if (wc == null)
                return;

            wc.motorTorque = 0f;
            wc.brakeTorque = 0f;
            wc.steerAngle = 0f;
            SetWheelStiffness(wc, grip, grip);
        }

        /// <summary>
        /// Updates read-only kinematic telemetry on remote/interpolated Fusion proxies (when physics simulation runs on Host)
        /// so CarEffects, DriftFollowCamera, and HUD render smooth smoke, brake lights, audio, and framing without re-simulating WheelColliders.
        /// </summary>
        public void ApplyNetworkTelemetrySnapshot(
            float speedMs,
            float forwardSpeedMs,
            float slipAngleDeg,
            float steerAngleDeg,
            float engineNormalizedRpm,
            bool isBraking,
            bool isHandbrake,
            bool isDrifting)
        {
            if (enabled)
                return;

            CurrentSpeedMs = Mathf.Max(0f, speedMs);
            ForwardSpeedMs = forwardSpeedMs;
            SlipAngleDegrees = slipAngleDeg;
            _currentSteerAngle = steerAngleDeg;
            EstimatedEngineNormalizedRpm = Mathf.Clamp01(engineNormalizedRpm);
            RearLateralSlip = isDrifting ? Mathf.InverseLerp(8f, 45f, Mathf.Abs(slipAngleDeg)) : 0f;
            IsBraking = isBraking;
            IsHandbrakeActive = isHandbrake;
            IsDrifting = isDrifting;
            IsReversing = forwardSpeedMs < -0.5f;
            GroundedWheelCount = 4;
            AreRearWheelsGrounded = true;
        }
    }
}
