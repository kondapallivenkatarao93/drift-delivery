using System;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Trigger zone for collecting a parcel.
    /// Prevents simultaneous/duplicate pickups and strictly filters for the active player vehicle.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    [DisallowMultipleComponent]
    public class PickupZone : MonoBehaviour
    {
        [Header("Visual Feedback")]
        [SerializeField] private Transform pulsingRingTransform;
        [SerializeField] private Transform beaconColumnTransform;
        [SerializeField] private float baseRingScale = 1.0f;
        [SerializeField] private float pulseScaleAmplitude = 0.08f;
        [SerializeField] private float pulseSpeed = 3.2f;

        public event Action<PickupZone, CarController> OnParcelPickedUp;

        private Collider _triggerCollider;
        private Func<CarController, bool> _activeVehiclePredicate;
        private float _pulseTime;

        public bool IsArmed { get; private set; }
        public DeliveryPoint HostedAtPoint { get; private set; }

        private void Awake()
        {
            _triggerCollider = GetComponent<Collider>();
            _triggerCollider.isTrigger = true;
        }

        public void ConfigureVehicleFilter(Func<CarController, bool> isActivePlayerVehicle)
        {
            _activeVehiclePredicate = isActivePlayerVehicle;
        }

        public void ArmAtPoint(DeliveryPoint point)
        {
            if (point == null)
                return;

            HostedAtPoint = point;
            transform.SetPositionAndRotation(point.InteractionPosition, point.transform.rotation);
            _pulseTime = 0f;
            IsArmed = true;
            gameObject.SetActive(true);

            if (_triggerCollider != null)
                _triggerCollider.enabled = true;
        }

        public void DisarmAndHide()
        {
            IsArmed = false;
            HostedAtPoint = null;
            if (_triggerCollider != null)
                _triggerCollider.enabled = false;
            gameObject.SetActive(false);
        }

        private void Update()
        {
            if (!IsArmed)
                return;

            _pulseTime += Time.deltaTime * pulseSpeed;
            if (pulsingRingTransform != null)
            {
                float s = baseRingScale + Mathf.Sin(_pulseTime) * pulseScaleAmplitude;
                pulsingRingTransform.localScale = new Vector3(s, pulsingRingTransform.localScale.y, s);
                pulsingRingTransform.Rotate(Vector3.up, 28f * Time.deltaTime, Space.Self);
            }

            if (beaconColumnTransform != null)
            {
                float sY = 1f + Mathf.Sin(_pulseTime * 1.2f) * 0.06f;
                Vector3 ls = beaconColumnTransform.localScale;
                beaconColumnTransform.localScale = new Vector3(ls.x, sY * ls.y / Mathf.Max(0.01f, ls.y) * ls.y, ls.z);
            }
        }

        private void OnTriggerEnter(Collider other)
        {
            TryCollectFromCollider(other);
        }

        private void OnTriggerStay(Collider other)
        {
            TryCollectFromCollider(other);
        }

        private void TryCollectFromCollider(Collider other)
        {
            if (!IsArmed || other == null)
                return;

            Rigidbody rb = other.attachedRigidbody;
            if (rb == null)
                return;

            CarController car = rb.GetComponent<CarController>();
            if (car == null)
                return;

            if (!IsValidActivePlayerCar(car))
                return;

            // Disarm immediately BEFORE firing event so multi-collider cars can never double-trigger
            IsArmed = false;
            if (_triggerCollider != null)
                _triggerCollider.enabled = false;

            OnParcelPickedUp?.Invoke(this, car);
        }

        private bool IsValidActivePlayerCar(CarController car)
        {
            if (_activeVehiclePredicate != null)
                return _activeVehiclePredicate(car);

            return car.Input != null && car.Input.enabled;
        }
    }
}
