using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Manages drift tire smoke (scaled by slip angle, vehicle speed, and active surface),
    /// surface-tinted pooled skid marks, emissive headlights & brake lights, drift entry/exit bursts,
    /// and dynamic engine RPM + lateral-slip tire screech audio feedback.
    /// </summary>
    [RequireComponent(typeof(CarController))]
    [DisallowMultipleComponent]
    public class CarEffects : MonoBehaviour
    {
        [Header("Tire Smoke Particle Systems")]
        [SerializeField] private ParticleSystem rearLeftSmoke;
        [SerializeField] private ParticleSystem rearRightSmoke;
        [SerializeField] private float maxSmokeRate = 56f;
        [SerializeField] [Range(0.05f, 0.8f)] private float smokeSlipThreshold = 0.18f;

        [Header("Skid Marks")]
        [SerializeField] private SkidMarkMeshPool skidMarkPool;
        [SerializeField] [Range(0.05f, 0.8f)] private float skidSlipThreshold = 0.20f;

        [Header("Vehicle Lighting")]
        [SerializeField] private Renderer[] headlightRenderers;
        [SerializeField] private Renderer[] taillightRenderers;
        [SerializeField] private Color taillightIdleEmission = new Color(0.55f, 0.03f, 0.03f, 1f);
        [SerializeField] private Color taillightBrakeEmission = new Color(3.8f, 0.15f, 0.10f, 1f);

        [Header("Audio Sources & Tuning")]
        [SerializeField] private AudioSource engineAudioSource;
        [SerializeField] private AudioSource tireScreechAudioSource;
        [SerializeField] private float engineMinPitch = 0.72f;
        [SerializeField] private float engineMaxPitch = 2.05f;
        [SerializeField] private float engineIdleVolume = 0.28f;
        [SerializeField] private float engineFullThrottleVolume = 0.66f;
        [SerializeField] private float maxScreechVolume = 0.56f;

        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private CarController _car;
        private DriftScorer _scorer;
        private MaterialPropertyBlock _taillightPropBlock;
        private bool _lastBrakeLitState;
        private bool _lightsInitialized;
        private float _driftEntryChirpTimer;
        private Color _currentSmokeTint = new Color(0.92f, 0.93f, 0.96f, 0.56f);

        public float CurrentSmokeIntensity { get; private set; }
        public float CurrentSkidIntensity { get; private set; }
        public float CurrentScreechVolume => tireScreechAudioSource != null ? tireScreechAudioSource.volume : 0f;
        public bool AreBrakeLightsIlluminated => _lastBrakeLitState;
        public SkidMarkMeshPool SkidPool => skidMarkPool;

        private void Awake()
        {
            _car = GetComponent<CarController>();
            _scorer = GetComponent<DriftScorer>();
            _taillightPropBlock = new MaterialPropertyBlock();

            if (skidMarkPool == null)
                skidMarkPool = GetComponent<SkidMarkMeshPool>();

            SetSmokeEmission(rearLeftSmoke, 0f, _currentSmokeTint, 1f);
            SetSmokeEmission(rearRightSmoke, 0f, _currentSmokeTint, 1f);
            InitializeAudioSources();
            UpdateBrakeLights(false, true);
        }

        private void OnEnable()
        {
            if (_scorer == null)
                _scorer = GetComponent<DriftScorer>();

            if (_scorer != null)
            {
                _scorer.OnDriftEntered += HandleDriftEntered;
            }

            InitializeAudioSources();
        }

        private void OnDisable()
        {
            if (_scorer != null)
            {
                _scorer.OnDriftEntered -= HandleDriftEntered;
            }
        }

        private void HandleDriftEntered()
        {
            // Subtle drift-entry tire chirp & compact 4-puff traction-break cue (bounded for WebGL)
            _driftEntryChirpTimer = 0.18f;
            SurfaceData surf = _car != null ? _car.DominantSurface : null;
            if (surf == null || surf.tireSmokeIntensity > 0.2f)
            {
                if (rearLeftSmoke != null && _car.RearLeftCollider != null && _car.RearLeftCollider.isGrounded)
                    rearLeftSmoke.Emit(4);
                if (rearRightSmoke != null && _car.RearRightCollider != null && _car.RearRightCollider.isGrounded)
                    rearRightSmoke.Emit(4);
            }
        }

        private void InitializeAudioSources()
        {
            if (engineAudioSource != null)
            {
                engineAudioSource.loop = true;
                engineAudioSource.volume = engineIdleVolume;
                engineAudioSource.pitch = engineMinPitch;
                if (engineAudioSource.clip != null && !engineAudioSource.isPlaying)
                    engineAudioSource.Play();
            }

            if (tireScreechAudioSource != null)
            {
                tireScreechAudioSource.loop = true;
                tireScreechAudioSource.volume = 0f;
                tireScreechAudioSource.pitch = 0.95f;
                if (tireScreechAudioSource.clip != null && !tireScreechAudioSource.isPlaying)
                    tireScreechAudioSource.Play();
            }
        }

        private void Update()
        {
            if (_car == null)
                return;

            if (_driftEntryChirpTimer > 0f)
                _driftEntryChirpTimer = Mathf.Max(0f, _driftEntryChirpTimer - Time.deltaTime);

            SurfaceData surf = _car.DominantSurface;
            float slideIntensity = ComputeRearSlideIntensity();

            UpdateTireSmoke(slideIntensity, surf);
            UpdateSkidMarks(slideIntensity, surf);
            UpdateBrakeLights(_car.IsBraking || _car.IsHandbrakeActive, !_lightsInitialized);
            UpdateAudio(slideIntensity, surf);
        }

        private float ComputeRearSlideIntensity()
        {
            if (!_car.AreRearWheelsGrounded || _car.CurrentSpeedMs < 1.5f)
                return 0f;

            // Phase 2: explicitly combines slip angle AND vehicle speed so high-speed wide drifts billow visibly more than slow slides
            float speedFactor = Mathf.Lerp(0.45f, 1.15f, Mathf.InverseLerp(12f, 75f, _car.CurrentSpeedKmh));
            float angleSlip = Mathf.InverseLerp(_car.Stats.driftAngleThreshold * 0.60f, 46f, _car.AbsSlipAngleDegrees) * speedFactor;
            float wheelLatSlip = Mathf.InverseLerp(0.18f, 0.75f, _car.RearLateralSlip) * speedFactor;

            float hardBrakeSlip = (_car.IsBraking && _car.CurrentSpeedKmh > 26f)
                ? Mathf.InverseLerp(26f, 75f, _car.CurrentSpeedKmh) * 0.78f
                : 0f;
            float handbrakeSlip = (_car.IsHandbrakeActive && _car.CurrentSpeedKmh > 10f)
                ? Mathf.InverseLerp(10f, 48f, _car.CurrentSpeedKmh) * 0.88f
                : 0f;

            // Loose dirt surfaces also kick up dust under brisk throttle/cornering
            SurfaceData surf = _car.DominantSurface;
            float looseSurfaceDust = (surf != null && surf.surfaceKind == SurfaceKind.Dirt && _car.CurrentSpeedKmh > 18f)
                ? Mathf.InverseLerp(18f, 65f, _car.CurrentSpeedKmh) * (0.32f + 0.35f * _car.Input.Throttle)
                : 0f;

            float peak = Mathf.Max(Mathf.Max(angleSlip, wheelLatSlip), Mathf.Max(hardBrakeSlip, Mathf.Max(handbrakeSlip, looseSurfaceDust)));
            return Mathf.Clamp01(peak);
        }

        private void UpdateTireSmoke(float slideIntensity, SurfaceData surf)
        {
            float surfMult = surf != null ? surf.tireSmokeIntensity : 1.0f;
            Color targetTint = surf != null ? surf.smokeColor : new Color(0.92f, 0.93f, 0.96f, 0.56f);
            _currentSmokeTint = Color.Lerp(_currentSmokeTint, targetTint, Time.deltaTime * 10f);

            if (slideIntensity < smokeSlipThreshold || surfMult <= 0.01f)
            {
                CurrentSmokeIntensity = Mathf.MoveTowards(CurrentSmokeIntensity, 0f, Time.deltaTime * 4.5f);
            }
            else
            {
                float normalized = Mathf.InverseLerp(smokeSlipThreshold, 1f, slideIntensity);
                float desired = Mathf.Clamp(Mathf.Max(0.20f, normalized) * surfMult, 0f, 1.45f);
                CurrentSmokeIntensity = Mathf.Lerp(CurrentSmokeIntensity, desired, Time.deltaTime * 10f);
            }

            // Scale puff size gently with speed & angle without increasing maxParticles cap
            float sizeScale = Mathf.Lerp(0.85f, 1.25f, _car.NormalizedSpeed * Mathf.Clamp01(CurrentSmokeIntensity));

            float leftRate = (_car.RearLeftCollider != null && _car.RearLeftCollider.isGrounded)
                ? CurrentSmokeIntensity * maxSmokeRate
                : 0f;
            float rightRate = (_car.RearRightCollider != null && _car.RearRightCollider.isGrounded)
                ? CurrentSmokeIntensity * maxSmokeRate
                : 0f;

            SetSmokeEmission(rearLeftSmoke, leftRate, _currentSmokeTint, sizeScale);
            SetSmokeEmission(rearRightSmoke, rightRate, _currentSmokeTint, sizeScale);
        }

        private static void SetSmokeEmission(ParticleSystem ps, float rate, Color tint, float sizeMultiplier)
        {
            if (ps == null)
                return;

            var main = ps.main;
            main.startColor = tint;
            main.startSize = new ParticleSystem.MinMaxCurve(0.30f * sizeMultiplier, 0.56f * sizeMultiplier);

            var emission = ps.emission;
            emission.rateOverTime = rate;

            if (rate > 0.5f && !ps.isPlaying)
                ps.Play();
        }

        private void UpdateSkidMarks(float slideIntensity, SurfaceData surf)
        {
            if (skidMarkPool == null)
                return;

            if (slideIntensity < skidSlipThreshold || _car.CurrentSpeedMs < 1.8f)
            {
                CurrentSkidIntensity = 0f;
                skidMarkPool.EndTrack(0);
                skidMarkPool.EndTrack(1);
                return;
            }

            CurrentSkidIntensity = Mathf.Lerp(0.48f, 1.0f, Mathf.InverseLerp(skidSlipThreshold, 0.92f, slideIntensity));
            Color markColor = surf != null ? surf.skidMarkColor : new Color(0.07f, 0.07f, 0.09f, 0.94f);

            Vector3 velocityDir = _car.Rb.linearVelocity;
            velocityDir.y = 0f;
            if (velocityDir.sqrMagnitude < 0.05f)
                velocityDir = transform.forward;

            SampleWheelSkid(0, _car.RearLeftCollider, velocityDir, CurrentSkidIntensity, markColor);
            SampleWheelSkid(1, _car.RearRightCollider, velocityDir, CurrentSkidIntensity, markColor);
        }

        private void SampleWheelSkid(int trackIndex, WheelCollider wc, Vector3 travelDir, float intensity, Color fallbackColor)
        {
            if (wc != null && wc.GetGroundHit(out WheelHit hit))
            {
                Color tint = fallbackColor;
                if (DriveSurface.TryGetSurface(hit.collider, out SurfaceData wheelSurf) && wheelSurf != null)
                    tint = wheelSurf.skidMarkColor;

                skidMarkPool.RecordWheelSample(trackIndex, hit.point, hit.normal, travelDir, intensity, tint);
            }
            else
            {
                skidMarkPool.EndTrack(trackIndex);
            }
        }

        private void UpdateBrakeLights(bool brakingActive, bool forceApply)
        {
            if (!forceApply && brakingActive == _lastBrakeLitState)
                return;

            _lastBrakeLitState = brakingActive;
            _lightsInitialized = true;

            if (taillightRenderers == null)
                return;

            Color emission = brakingActive ? taillightBrakeEmission : taillightIdleEmission;
            Color baseCol = brakingActive
                ? new Color(1.0f, 0.18f, 0.14f, 1f)
                : new Color(0.55f, 0.06f, 0.06f, 1f);

            for (int i = 0; i < taillightRenderers.Length; i++)
            {
                Renderer r = taillightRenderers[i];
                if (r == null)
                    continue;

                r.GetPropertyBlock(_taillightPropBlock);
                _taillightPropBlock.SetColor(EmissionColorId, emission);
                _taillightPropBlock.SetColor(BaseColorId, baseCol);
                r.SetPropertyBlock(_taillightPropBlock);
            }
        }

        private void UpdateAudio(float slideIntensity, SurfaceData surf)
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            float sfxGain = GameAudioManager.EffectiveSfxScale;

            if (engineAudioSource != null)
            {
                float rpm = _car.EstimatedEngineNormalizedRpm;
                float targetPitch = Mathf.Lerp(engineMinPitch, engineMaxPitch, rpm);
                float load = Mathf.Max(_car.Input.Throttle, _car.NormalizedSpeed * 0.65f);
                float targetVol = Mathf.Lerp(engineIdleVolume, engineFullThrottleVolume, load) * sfxGain;

                engineAudioSource.pitch = Mathf.Lerp(engineAudioSource.pitch, targetPitch, dt * 10f);
                engineAudioSource.volume = Mathf.Lerp(engineAudioSource.volume, targetVol, dt * 8f);
            }

            if (tireScreechAudioSource != null)
            {
                float surfScreechMult = surf != null ? surf.tireScreechIntensity : 1.0f;
                float surfPitchMult = surf != null ? surf.tireScreechPitchMultiplier : 1.0f;

                // Lateral scrub velocity (m/s) modulates pitch naturally so high-speed deep slides sing higher than slow slides
                float lateralScrubMs = _car.CurrentSpeedMs * Mathf.Sin(_car.AbsSlipAngleDegrees * Mathf.Deg2Rad);
                float scrubNorm = Mathf.Clamp01(lateralScrubMs / 14f);

                float chirpBoost = (_driftEntryChirpTimer > 0f) ? 0.14f : 0f;
                float baseScreech = slideIntensity >= skidSlipThreshold
                    ? Mathf.InverseLerp(skidSlipThreshold, 0.88f, slideIntensity) * maxScreechVolume
                    : 0f;

                float targetScreechVol = Mathf.Clamp01((baseScreech + chirpBoost * maxScreechVolume) * surfScreechMult) * sfxGain;
                float targetScreechPitch = (Mathf.Lerp(0.84f, 1.24f, Mathf.Max(slideIntensity * 0.65f, scrubNorm)) + chirpBoost * 0.5f) * surfPitchMult;

                float rampRate = targetScreechVol > tireScreechAudioSource.volume ? 3.4f : 2.6f;
                tireScreechAudioSource.volume = Mathf.MoveTowards(tireScreechAudioSource.volume, targetScreechVol, dt * rampRate);
                tireScreechAudioSource.pitch = Mathf.Lerp(tireScreechAudioSource.pitch, targetScreechPitch, dt * 10f);
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision == null || _car == null || !_car.enabled)
                return;

            // Ignore benign wheel/ground touches where normal points mostly upward
            if (collision.contactCount > 0 && collision.GetContact(0).normal.y > 0.65f)
                return;

            float impactMs = collision.relativeVelocity.magnitude;
            if (impactMs < 2.6f)
                return;

            if (GameAudioManager.Instance != null)
                GameAudioManager.Instance.PlayCarCollision(impactMs);

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                DriftFollowCamera followCam = mainCam.GetComponent<DriftFollowCamera>();
                if (followCam != null && followCam.TargetCar == _car)
                {
                    Vector3 n = collision.contactCount > 0 ? collision.GetContact(0).normal : -transform.forward;
                    followCam.TriggerImpactImpulse(n, Mathf.InverseLerp(2.6f, 15f, impactMs) * 0.75f);
                }
            }
        }

        public void OnVehicleReset()
        {
            CurrentSmokeIntensity = 0f;
            CurrentSkidIntensity = 0f;
            _driftEntryChirpTimer = 0f;
            SetSmokeEmission(rearLeftSmoke, 0f, _currentSmokeTint, 1f);
            SetSmokeEmission(rearRightSmoke, 0f, _currentSmokeTint, 1f);

            if (rearLeftSmoke != null) rearLeftSmoke.Clear();
            if (rearRightSmoke != null) rearRightSmoke.Clear();
            if (skidMarkPool != null) skidMarkPool.BreakAllTracks();
            if (tireScreechAudioSource != null) tireScreechAudioSource.volume = 0f;

            UpdateBrakeLights(false, true);
        }
    }
}
