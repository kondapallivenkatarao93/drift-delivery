using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Handles resetting the vehicle to its spawn position & orientation via keyboard/gamepad Reset input
    /// or automatic recovery if the car falls off the test arena or becomes stranded upside-down.
    /// </summary>
    [RequireComponent(typeof(CarController))]
    [RequireComponent(typeof(CarInput))]
    [DisallowMultipleComponent]
    public class VehicleReset : MonoBehaviour
    {
        [Header("Spawn Reference")]
        [Tooltip("Optional explicit spawn transform; if unassigned, captures initial scene pose on Start.")]
        [SerializeField] private Transform explicitSpawnPoint;
        [SerializeField] private float spawnLiftOffset = 0.04f;

        [Header("Auto Recovery")]
        [SerializeField] private float fallOutMinY = -6f;
        [SerializeField] private bool autoRecoverWhenFlipped = true;
        [SerializeField] private float flippedRecoveryDelay = 2.5f;

        private CarController _car;
        private CarInput _input;
        private DriftScorer _driftScorer;
        private CarEffects _carEffects;
        private WheelVisuals _wheelVisuals;

        private Vector3 _initialPosition;
        private Quaternion _initialRotation;
        private float _flippedTimer;

        public Vector3 SpawnPosition => explicitSpawnPoint != null ? explicitSpawnPoint.position : _initialPosition;
        public Quaternion SpawnRotation => explicitSpawnPoint != null ? explicitSpawnPoint.rotation : _initialRotation;

        private void Awake()
        {
            _car = GetComponent<CarController>();
            _input = GetComponent<CarInput>();
            _driftScorer = GetComponent<DriftScorer>();
            _carEffects = GetComponent<CarEffects>();
            _wheelVisuals = GetComponent<WheelVisuals>();

            _initialPosition = transform.position;
            _initialRotation = transform.rotation;
        }

        private void OnEnable()
        {
            if (_input != null)
                _input.OnResetRequested += ResetVehicle;
        }

        private void OnDisable()
        {
            if (_input != null)
                _input.OnResetRequested -= ResetVehicle;
        }

        public void SetSpawnPoint(Transform spawnTransform)
        {
            explicitSpawnPoint = spawnTransform;
        }

        private void Update()
        {
            if (transform.position.y < fallOutMinY)
            {
                ResetVehicle();
                return;
            }

            if (autoRecoverWhenFlipped)
            {
                bool upsideDownAndStopped = Vector3.Dot(transform.up, Vector3.up) < 0.25f && _car.CurrentSpeedMs < 1.0f;
                if (upsideDownAndStopped)
                {
                    _flippedTimer += Time.deltaTime;
                    if (_flippedTimer >= flippedRecoveryDelay)
                    {
                        ResetVehicle();
                    }
                }
                else
                {
                    _flippedTimer = 0f;
                }
            }
        }

        public void ResetVehicle()
        {
            _flippedTimer = 0f;
            Vector3 targetPos = SpawnPosition + Vector3.up * spawnLiftOffset;
            Quaternion targetRot = SpawnRotation;

            _car.ResetMotion(targetPos, targetRot);
            _driftScorer?.FailActiveDrift();
            _carEffects?.OnVehicleReset();
            _wheelVisuals?.SyncAllImmediate();
        }
    }
}
