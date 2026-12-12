using System;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Trigger zone inside a DeliveryPoint that completes an active parcel delivery
    /// strictly when the active player vehicle enters while carrying a parcel.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    [DisallowMultipleComponent]
    public class DeliveryZone : MonoBehaviour
    {
        public event Action<DeliveryZone, CarController> OnDeliveryTriggered;

        private Collider _triggerCollider;
        private Func<CarController, bool> _canCompleteDeliveryPredicate;

        public bool IsArmed { get; private set; }
        public DeliveryPoint OwnerPoint { get; private set; }

        private void Awake()
        {
            _triggerCollider = GetComponent<Collider>();
            _triggerCollider.isTrigger = true;
            _triggerCollider.enabled = false;
        }

        public void BindOwner(DeliveryPoint owner, Func<CarController, bool> canDeliverPredicate)
        {
            OwnerPoint = owner;
            _canCompleteDeliveryPredicate = canDeliverPredicate;
        }

        public void SetArmed(bool armed)
        {
            IsArmed = armed;
            if (_triggerCollider == null)
                _triggerCollider = GetComponent<Collider>();
            if (_triggerCollider != null)
                _triggerCollider.enabled = armed;
        }

        private void OnTriggerEnter(Collider other)
        {
            TryCompleteFromCollider(other);
        }

        private void OnTriggerStay(Collider other)
        {
            TryCompleteFromCollider(other);
        }

        private void TryCompleteFromCollider(Collider other)
        {
            if (!IsArmed || other == null)
                return;

            Rigidbody rb = other.attachedRigidbody;
            if (rb == null)
                return;

            CarController car = rb.GetComponent<CarController>();
            if (car == null)
                return;

            if (_canCompleteDeliveryPredicate != null)
            {
                if (!_canCompleteDeliveryPredicate(car))
                    return;
            }
            else if (car.Input == null || !car.Input.enabled)
            {
                return;
            }

            // Disarm immediately BEFORE firing callback to prevent duplicate completion
            IsArmed = false;
            if (_triggerCollider != null)
                _triggerCollider.enabled = false;

            OnDeliveryTriggered?.Invoke(this, car);
        }
    }
}
