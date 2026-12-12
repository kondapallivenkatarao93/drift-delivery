using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// 3D floating arcade navigation arrow positioned above the active player vehicle.
    /// Smoothly points toward the active pickup or delivery objective without rotating the camera,
    /// and exposes live straight-line distance, destination name, and objective type.
    /// </summary>
    [DisallowMultipleComponent]
    public class WaypointArrow : MonoBehaviour
    {
        [Header("Follow & Rotation")]
        [SerializeField] private Vector3 worldOffsetAboveVehicle = new Vector3(0f, 2.25f, 0.35f);
        [SerializeField] private float positionFollowSpeed = 24f;
        [SerializeField] private float rotationSlerpSpeed = 14f;
        [SerializeField] private float bobAmplitude = 0.08f;
        [SerializeField] private float bobFrequency = 3.2f;

        [Header("Visual Tinting")]
        [SerializeField] private Renderer[] arrowRenderers;
        [SerializeField] private Color pickupArrowColor = new Color(1.00f, 0.72f, 0.14f, 1f);
        [SerializeField] private Color deliveryArrowColor = new Color(0.18f, 0.94f, 0.54f, 1f);

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private Transform _vehicleTransform;
        private MaterialPropertyBlock _propBlock;
        private ObjectiveStage _currentStage = ObjectiveStage.None;
        private Vector3 _targetWorldPosition;
        private float _bobTimer;
        private bool _hasTarget;
        private bool _snappedOnce;

        public bool HasActiveTarget => _hasTarget;
        public Vector3 TargetWorldPosition => _targetWorldPosition;
        public float RemainingDistanceMeters { get; private set; }
        public string ActiveDestinationName { get; private set; } = string.Empty;
        public string ActiveObjectiveTypeLabel { get; private set; } = string.Empty;

        /// <summary>
        /// Horizontal angular difference (degrees) between arrow forward and the flat direction to target.
        /// </summary>
        public float FlatPointingErrorDegrees
        {
            get
            {
                if (!_hasTarget)
                    return 0f;

                Vector3 toTarget = _targetWorldPosition - transform.position;
                toTarget.y = 0f;
                Vector3 flatFwd = transform.forward;
                flatFwd.y = 0f;
                if (toTarget.sqrMagnitude < 0.01f || flatFwd.sqrMagnitude < 0.001f)
                    return 0f;

                return Vector3.Angle(flatFwd.normalized, toTarget.normalized);
            }
        }

        private void Awake()
        {
            _propBlock = new MaterialPropertyBlock();
            if (arrowRenderers == null || arrowRenderers.Length == 0)
                arrowRenderers = GetComponentsInChildren<Renderer>(true);
        }

        public void SetTrackedVehicle(CarController car, bool snapImmediately = true)
        {
            _vehicleTransform = car != null ? car.transform : null;
            if (snapImmediately && _vehicleTransform != null)
            {
                SnapToVehicleAndTarget();
            }
        }

        public void SetObjective(DeliveryObjective objective, bool snapRotation = false)
        {
            if (objective == null || objective.ActiveTargetPoint == null)
            {
                ClearTarget();
                return;
            }

            _hasTarget = true;
            _currentStage = objective.Stage;
            _targetWorldPosition = objective.ActiveTargetPosition;
            ActiveDestinationName = objective.ActiveTargetName;
            ActiveObjectiveTypeLabel = objective.ObjectiveTypeLabel;

            Color tint = _currentStage == ObjectiveStage.DeliverParcel ? deliveryArrowColor : pickupArrowColor;
            ApplyArrowColor(tint);

            gameObject.SetActive(true);
            UpdateDistanceNow();

            if (snapRotation || !_snappedOnce)
            {
                SnapToVehicleAndTarget();
            }
        }

        public void SetDirectTarget(Vector3 worldPos, string destinationName, ObjectiveStage stage, bool snapRotation = false)
        {
            _hasTarget = true;
            _targetWorldPosition = worldPos;
            ActiveDestinationName = destinationName ?? string.Empty;
            ActiveObjectiveTypeLabel = stage == ObjectiveStage.DeliverParcel ? "DELIVER PARCEL" : "PICK UP PARCEL";

            if (_currentStage != stage)
            {
                _currentStage = stage;
                ApplyArrowColor(_currentStage == ObjectiveStage.DeliverParcel ? deliveryArrowColor : pickupArrowColor);
            }

            if (!gameObject.activeSelf)
                gameObject.SetActive(true);

            UpdateDistanceNow();
            if (snapRotation || !_snappedOnce)
                SnapToVehicleAndTarget();
        }

        public void ClearTarget()
        {
            _hasTarget = false;
            _currentStage = ObjectiveStage.None;
            RemainingDistanceMeters = 0f;
            ActiveDestinationName = string.Empty;
            ActiveObjectiveTypeLabel = string.Empty;
            gameObject.SetActive(false);
        }

        public void SnapToVehicleAndTarget()
        {
            if (_vehicleTransform != null)
            {
                transform.position = _vehicleTransform.position + worldOffsetAboveVehicle;
            }

            if (_hasTarget)
            {
                Vector3 toTarget = _targetWorldPosition - transform.position;
                toTarget.y = 0f;
                if (toTarget.sqrMagnitude > 0.01f)
                {
                    transform.rotation = Quaternion.LookRotation(toTarget.normalized, Vector3.up);
                }
                UpdateDistanceNow();
                _snappedOnce = true;
            }
        }

        private void LateUpdate()
        {
            if (!_hasTarget || _vehicleTransform == null)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            _bobTimer += dt;
            float bobY = Mathf.Sin(_bobTimer * bobFrequency) * bobAmplitude;
            Vector3 desiredPos = _vehicleTransform.position + worldOffsetAboveVehicle + new Vector3(0f, bobY, 0f);

            float posT = 1f - Mathf.Exp(-positionFollowSpeed * dt);
            transform.position = Vector3.Lerp(transform.position, desiredPos, posT);

            UpdateDistanceNow();

            Vector3 flatToTarget = _targetWorldPosition - _vehicleTransform.position;
            flatToTarget.y = 0f;
            if (flatToTarget.sqrMagnitude > 0.04f)
            {
                // Slight downward pitch when close to objective so the arrow points right into the zone
                float closePitch = Mathf.Lerp(18f, 0f, Mathf.InverseLerp(4f, 22f, RemainingDistanceMeters));
                Quaternion targetYaw = Quaternion.LookRotation(flatToTarget.normalized, Vector3.up) * Quaternion.Euler(closePitch, 0f, 0f);
                float rotT = 1f - Mathf.Exp(-rotationSlerpSpeed * dt);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetYaw, rotT);
            }

            // Subtle scale pulse as player closes within 18m of pickup/delivery zone
            float nearPulse = RemainingDistanceMeters < 18f
                ? 1f + Mathf.Sin(_bobTimer * 8f) * 0.10f
                : 1f;
            transform.localScale = new Vector3(nearPulse, nearPulse, nearPulse);
        }

        private void UpdateDistanceNow()
        {
            Vector3 origin = _vehicleTransform != null ? _vehicleTransform.position : transform.position;
            Vector3 flat = _targetWorldPosition - origin;
            flat.y = 0f;
            RemainingDistanceMeters = flat.magnitude;
        }

        private void ApplyArrowColor(Color color)
        {
            if (arrowRenderers == null)
                return;

            if (_propBlock == null)
                _propBlock = new MaterialPropertyBlock();

            Color emission = color * 0.65f;
            for (int i = 0; i < arrowRenderers.Length; i++)
            {
                Renderer r = arrowRenderers[i];
                if (r == null)
                    continue;

                r.GetPropertyBlock(_propBlock);
                _propBlock.SetColor(BaseColorId, color);
                _propBlock.SetColor(EmissionColorId, emission);
                r.SetPropertyBlock(_propBlock);
            }
        }
    }
}
