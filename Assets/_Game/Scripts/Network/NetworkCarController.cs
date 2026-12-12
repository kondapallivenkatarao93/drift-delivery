using System.Collections.Generic;
using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative networked vehicle adapter wrapping the validated Phase 1/2 CarController & WheelColliders.
    /// - Host (StateAuthority) simulates Rigidbody + 4 WheelColliders from Fusion NetworkCarInputData.
    /// - NetworkTransform interpolates chassis pose smoothly on remote peers.
    /// - Replicated kinematic snapshot drives smooth visual wheel steering/rotation, drift smoke, brake lights,
    ///   camera framing, and 3D spatialized opponent audio on clients without double-simulating WheelColliders.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    [RequireComponent(typeof(NetworkTransform))]
    [RequireComponent(typeof(CarController))]
    [DisallowMultipleComponent]
    public class NetworkCarController : NetworkBehaviour
    {
        private static readonly Dictionary<PlayerRef, NetworkCarController> ActiveVehiclesByPlayer = new Dictionary<PlayerRef, NetworkCarController>(4);

        [Networked] public PlayerRef OwnerPlayer { get; set; }
        [Networked] public int SlotIndex { get; set; }
        [Networked] public int CarVariantIndex { get; set; }
        [Networked] public Vector3 AssignedSpawnPos { get; set; }
        [Networked] public Quaternion AssignedSpawnRot { get; set; }

        // Compact replicated vehicle telemetry for remote visuals, VFX, audio & HUD
        [Networked] public Vector3 NetLinearVelocity { get; set; }
        [Networked] public float NetSpeedMs { get; set; }
        [Networked] public float NetForwardSpeedMs { get; set; }
        [Networked] public float NetSteerAngleDeg { get; set; }
        [Networked] public float NetSlipAngleDeg { get; set; }
        [Networked] public float NetEngineRpm { get; set; }
        [Networked] public NetworkBool NetIsBraking { get; set; }
        [Networked] public NetworkBool NetIsHandbrake { get; set; }
        [Networked] public NetworkBool NetIsDrifting { get; set; }

        [Networked] public int NetLiveDriftPoints { get; set; }
        [Networked] public float NetComboMultiplier { get; set; }
        [Networked] public int NetTotalBankedDriftScore { get; set; }
        [Networked] private TickTimer ResetCooldownTimer { get; set; }

        private NetworkTransform _networkTransform;
        private CarController _car;
        private CarInput _carInput;
        private DriftScorer _driftScorer;
        private CarEffects _carEffects;
        private WheelVisuals _wheelVisuals;
        private VehicleReset _vehicleReset;
        private Rigidbody _rb;

        private Transform _flWheelVis;
        private Transform _frWheelVis;
        private Transform _rlWheelVis;
        private Transform _rrWheelVis;
        private Transform _parcelAttachment;

        private float _remoteWheelRollDeg;
        private float _smoothedRemoteSteerDeg;
        private int _lastReportedBankedDrift;
        private NetworkCarInputData _lastValidInput;
        private int _missingInputTicks;
        private const int MaxHeldInputTicksOnPacketGap = 18;

        public static NetworkCarController LocalVehicle { get; private set; }
        public static IReadOnlyDictionary<PlayerRef, NetworkCarController> ActiveVehicles => ActiveVehiclesByPlayer;

        public CarController Car => _car;
        public Transform ParcelAttachment => _parcelAttachment;
        public float DisplaySpeedKmh => NetSpeedMs * 3.6f;

        private void Awake()
        {
            _networkTransform = GetComponent<NetworkTransform>();
            _car = GetComponent<CarController>();
            _carInput = GetComponent<CarInput>();
            _driftScorer = GetComponent<DriftScorer>();
            _carEffects = GetComponent<CarEffects>();
            _wheelVisuals = GetComponent<WheelVisuals>();
            _vehicleReset = GetComponent<VehicleReset>();
            _rb = GetComponent<Rigidbody>();

            CacheVisualTransforms();
        }

        public override void Spawned()
        {
            CacheVisualTransforms();
            ActiveVehiclesByPlayer[OwnerPlayer] = this;

            // Disable standalone solo reset listener so resets only execute through Host-validated NetworkCarInputData
            if (_vehicleReset != null)
                _vehicleReset.enabled = false;

            // Disable direct local device polling inside CarInput; Fusion OnInput -> FixedUpdateNetwork feeds inputs cleanly
            if (_carInput != null)
                _carInput.SetExternalInput(0f, 0f, 0f, false);

            if (Object.HasStateAuthority)
            {
                ConfigureAsHostAuthoritativePhysics();
                NetComboMultiplier = 1.0f;
            }
            else
            {
                ConfigureAsInterpolatedRemoteProxy();
            }

            ConfigureSpatialAudioForAuthority();

            if (Object.HasInputAuthority)
            {
                LocalVehicle = this;
                BindLocalCameraAndNavigation();
            }
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (ActiveVehiclesByPlayer.TryGetValue(OwnerPlayer, out NetworkCarController existing) && existing == this)
                ActiveVehiclesByPlayer.Remove(OwnerPlayer);

            if (LocalVehicle == this)
                LocalVehicle = null;
        }

        public static bool TryGetVehicle(PlayerRef player, out NetworkCarController vehicle)
        {
            return ActiveVehiclesByPlayer.TryGetValue(player, out vehicle) && vehicle != null;
        }

        public override void FixedUpdateNetwork()
        {
            if (!Object.HasStateAuthority || _car == null || _carInput == null)
                return;

            NetworkMatchPhase phase = NetworkMatchManager.Instance != null
                ? NetworkMatchManager.Instance.Phase
                : NetworkMatchPhase.Playing;

            // Hold cars stationary on the grid during countdown or after match completion
            if (phase != NetworkMatchPhase.Playing)
            {
                _lastValidInput = default;
                _missingInputTicks = 0;
                _carInput.SetExternalInput(0f, 0f, 1f, true);
                CaptureHostTelemetryToNetwork();
                return;
            }

            if (GetInput(out NetworkCarInputData inputData))
            {
                _lastValidInput = inputData;
                _missingInputTicks = 0;

                float steer = Mathf.Clamp(inputData.Steer, -1f, 1f);
                float throttle = Mathf.Clamp01(inputData.Throttle);
                float brake = Mathf.Clamp01(inputData.Brake);
                bool handbrake = inputData.Buttons.IsSet(NetworkCarButtons.Handbrake);

                _carInput.SetExternalInput(steer, throttle, brake, handbrake);

                if (inputData.Buttons.IsSet(NetworkCarButtons.ResetVehicle) && ResetCooldownTimer.ExpiredOrNotRunning(Runner))
                {
                    ResetCooldownTimer = TickTimer.CreateFromSeconds(Runner, 2.5f);
                    HostResetToNearestSafePose();
                }
            }
            else if (_missingInputTicks < MaxHeldInputTicksOnPacketGap)
            {
                // Hold last received client input across intermediate simulation ticks between network packets
                _missingInputTicks++;
                float steer = Mathf.Clamp(_lastValidInput.Steer, -1f, 1f);
                float throttle = Mathf.Clamp01(_lastValidInput.Throttle);
                float brake = Mathf.Clamp01(_lastValidInput.Brake);
                bool handbrake = _lastValidInput.Buttons.IsSet(NetworkCarButtons.Handbrake);
                _carInput.SetExternalInput(steer, throttle, brake, handbrake);
            }
            else
            {
                // Safe coast/idle after sustained packet loss (>300ms)
                _carInput.SetExternalInput(0f, 0f, 0f, false);
            }

            // Automatic fall-out-of-world or upside-down recovery on Host
            if (transform.position.y < -6f ||
                (Vector3.Dot(transform.up, Vector3.up) < 0.25f && _car.CurrentSpeedMs < 1.0f && ResetCooldownTimer.ExpiredOrNotRunning(Runner)))
            {
                ResetCooldownTimer = TickTimer.CreateFromSeconds(Runner, 2.5f);
                HostResetToNearestSafePose();
            }

            CaptureHostTelemetryToNetwork();
        }

        public override void Render()
        {
            if (!Object.HasStateAuthority)
            {
                // Feed replicated snapshot into CarController so CarEffects & DriftFollowCamera behave identically on Guest!
                if (_car != null)
                {
                    _car.ApplyNetworkTelemetrySnapshot(
                        NetSpeedMs,
                        NetForwardSpeedMs,
                        NetSlipAngleDeg,
                        NetSteerAngleDeg,
                        NetEngineRpm,
                        NetIsBraking,
                        NetIsHandbrake,
                        NetIsDrifting
                    );
                }

                AnimateInterpolatedRemoteWheels(Time.deltaTime);
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            // Bump-to-Steal collision verification runs strictly on Host StateAuthority!
            if (Object == null || !Object.HasStateAuthority || Runner == null || !Runner.IsServer)
                return;

            if (collision == null || collision.rigidbody == null)
                return;

            NetworkCarController otherCar = collision.rigidbody.GetComponent<NetworkCarController>();
            if (otherCar == null || otherCar == this)
                return;

            if (NetworkStealManager.Instance != null)
            {
                Vector3 contactPt = collision.contactCount > 0
                    ? collision.GetContact(0).point
                    : (transform.position + otherCar.transform.position) * 0.5f;

                NetworkStealManager.Instance.HostEvaluateVehicleCollision(
                    this,
                    otherCar,
                    collision.relativeVelocity.magnitude,
                    contactPt
                );
            }
        }

        public void HostTeleportAndReset(Vector3 position, Quaternion rotation, bool resetDriftScores = true)
        {
            if (!Object.HasStateAuthority)
                return;

            AssignedSpawnPos = position;
            AssignedSpawnRot = rotation;

            if (_car != null)
                _car.ResetMotion(position, rotation);

            if (_driftScorer != null)
            {
                if (resetDriftScores)
                {
                    _driftScorer.ResetAllScores();
                    _lastReportedBankedDrift = 0;
                    NetTotalBankedDriftScore = 0;
                }
                else
                {
                    _driftScorer.FailActiveDrift();
                }
            }

            if (_carEffects != null)
                _carEffects.OnVehicleReset();

            if (_wheelVisuals != null)
                _wheelVisuals.SyncAllImmediate();

            if (_networkTransform != null)
                _networkTransform.Teleport(position, rotation);

            CaptureHostTelemetryToNetwork();
        }

        private void HostResetToNearestSafePose()
        {
            Vector3 safePos = AssignedSpawnPos + Vector3.up * 0.05f;
            Quaternion safeRot = AssignedSpawnRot;
            HostTeleportAndReset(safePos, safeRot, resetDriftScores: false);
        }

        private void CaptureHostTelemetryToNetwork()
        {
            if (_rb != null)
                NetLinearVelocity = _rb.linearVelocity;

            NetSpeedMs = _car.CurrentSpeedMs;
            NetForwardSpeedMs = _car.ForwardSpeedMs;
            NetSteerAngleDeg = _car.CurrentSteerAngle;
            NetSlipAngleDeg = _car.SlipAngleDegrees;
            NetEngineRpm = _car.EstimatedEngineNormalizedRpm;
            NetIsBraking = _car.IsBraking;
            NetIsHandbrake = _car.IsHandbrakeActive;
            NetIsDrifting = _car.IsDrifting;

            if (_driftScorer != null)
            {
                NetLiveDriftPoints = Mathf.RoundToInt(_driftScorer.CurrentDriftScore);
                NetComboMultiplier = _driftScorer.ComboMultiplier;
                int totalDrift = Mathf.RoundToInt(_driftScorer.TotalDriftScore);
                NetTotalBankedDriftScore = totalDrift;

                if (totalDrift > _lastReportedBankedDrift && NetworkScoreManager.Instance != null)
                {
                    int delta = totalDrift - _lastReportedBankedDrift;
                    _lastReportedBankedDrift = totalDrift;
                    NetworkScoreManager.Instance.HostRecordPlayerDriftPoints(OwnerPlayer, delta, totalDrift);
                }
            }
        }

        private void ConfigureAsHostAuthoritativePhysics()
        {
            if (_rb != null)
                _rb.isKinematic = false;
            if (_car != null)
                _car.enabled = true;
            if (_wheelVisuals != null)
                _wheelVisuals.enabled = true;
            if (_driftScorer != null)
                _driftScorer.enabled = true;

            SetWheelCollidersEnabled(true);
        }

        private void ConfigureAsInterpolatedRemoteProxy()
        {
            if (Object != null)
                Object.ForceRemoteRenderTimeframe = true;

            if (_car != null)
                _car.enabled = false;
            if (_wheelVisuals != null)
                _wheelVisuals.enabled = false;
            if (_driftScorer != null)
                _driftScorer.enabled = false;

            SetWheelCollidersEnabled(false);

            if (_rb != null)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
                _rb.isKinematic = true;
            }
        }

        private void SetWheelCollidersEnabled(bool enabledState)
        {
            if (_car == null)
                return;

            if (_car.FrontLeftCollider != null) _car.FrontLeftCollider.enabled = enabledState;
            if (_car.FrontRightCollider != null) _car.FrontRightCollider.enabled = enabledState;
            if (_car.RearLeftCollider != null) _car.RearLeftCollider.enabled = enabledState;
            if (_car.RearRightCollider != null) _car.RearRightCollider.enabled = enabledState;
        }

        private void AnimateInterpolatedRemoteWheels(float dt)
        {
            if (dt <= 0f)
                return;

            const float wheelRadius = 0.30f;
            float angularDegPerSec = (NetForwardSpeedMs / wheelRadius) * Mathf.Rad2Deg;
            _remoteWheelRollDeg = (_remoteWheelRollDeg + angularDegPerSec * dt) % 360f;
            _smoothedRemoteSteerDeg = Mathf.Lerp(_smoothedRemoteSteerDeg, NetSteerAngleDeg, dt * 18f);

            Quaternion frontRot = Quaternion.Euler(_remoteWheelRollDeg, _smoothedRemoteSteerDeg, 0f);
            Quaternion rearRot = Quaternion.Euler(_remoteWheelRollDeg, 0f, 0f);

            if (_flWheelVis != null) _flWheelVis.localRotation = frontRot;
            if (_frWheelVis != null) _frWheelVis.localRotation = frontRot;
            if (_rlWheelVis != null) _rlWheelVis.localRotation = rearRot;
            if (_rrWheelVis != null) _rrWheelVis.localRotation = rearRot;
        }

        private void ConfigureSpatialAudioForAuthority()
        {
            bool isLocalCar = Object != null && Object.HasInputAuthority;
            AudioSource[] sources = GetComponentsInChildren<AudioSource>(true);
            for (int i = 0; i < sources.Length; i++)
            {
                AudioSource src = sources[i];
                if (src == null)
                    continue;

                src.mute = false;
                if (isLocalCar)
                {
                    src.spatialBlend = 0f;
                }
                else
                {
                    src.spatialBlend = 1f;
                    src.minDistance = 4f;
                    src.maxDistance = 42f;
                    src.rolloffMode = AudioRolloffMode.Linear;
                }
            }
        }

        public void BindLocalCameraAndNavigation()
        {
            if (!Object.HasInputAuthority || _car == null)
                return;

            Camera mainCam = Camera.main;
            if (mainCam != null)
            {
                DriftFollowCamera followCam = mainCam.GetComponent<DriftFollowCamera>();
                if (followCam != null)
                    followCam.SetTarget(_car, transform.Find("CameraTarget"));
            }

            WaypointArrow arrow = FindAnyObjectByType<WaypointArrow>(FindObjectsInactive.Include);
            if (arrow != null)
                arrow.SetTrackedVehicle(_car, true);
        }

        private void CacheVisualTransforms()
        {
            Transform wheelsRoot = transform.Find("VisualRoot/Wheels");
            if (wheelsRoot != null)
            {
                _flWheelVis = wheelsRoot.Find("FrontLeft");
                _frWheelVis = wheelsRoot.Find("FrontRight");
                _rlWheelVis = wheelsRoot.Find("RearLeft");
                _rrWheelVis = wheelsRoot.Find("RearRight");
            }

            _parcelAttachment = ParcelSpawner.ResolveOrCreateAttachmentTransform(_car);
        }
    }
}
