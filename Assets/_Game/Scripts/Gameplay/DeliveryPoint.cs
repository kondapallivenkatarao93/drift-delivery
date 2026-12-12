using System;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Named city location capable of serving as a parcel pickup anchor or active delivery destination.
    /// Owns its destination visual beacon/ring, DeliveryZone trigger, and confirmation pulse state.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryPoint : MonoBehaviour
    {
        [Header("Location Metadata")]
        [SerializeField] private DeliveryPointData pointData;
        [SerializeField] private string fallbackName = "City Drop-Off";
        [SerializeField] private string fallbackDistrict = "Downtown";

        [Header("Zone & Visuals")]
        [SerializeField] private DeliveryZone deliveryZone;
        [SerializeField] private GameObject activeVisualRoot;
        [SerializeField] private Transform rotatingMarkerTransform;
        [SerializeField] private Transform pulsingRingTransform;
        [SerializeField] private ParticleSystem localConfirmationParticles;

        public event Action<DeliveryPoint, CarController> OnVehicleEnteredDestination;

        private float _animPhase;
        private float _activationPopTimer;
        private Vector3 _baseRingScale = Vector3.one;

        public DeliveryPointData Data => pointData;
        public DeliveryZone Zone => deliveryZone;
        public bool IsActiveDestination { get; private set; }
        public Vector3 InteractionPosition => transform.position;
        public string PointId => pointData != null && !string.IsNullOrEmpty(pointData.pointId) ? pointData.pointId : gameObject.name;
        public string DisplayName => pointData != null && !string.IsNullOrEmpty(pointData.displayName) ? pointData.displayName : fallbackName;
        public string DistrictName => pointData != null && !string.IsNullOrEmpty(pointData.districtName) ? pointData.districtName : fallbackDistrict;

        private void Awake()
        {
            if (deliveryZone == null)
                deliveryZone = GetComponentInChildren<DeliveryZone>(true);

            if (pulsingRingTransform != null)
                _baseRingScale = pulsingRingTransform.localScale;

            if (deliveryZone != null)
            {
                deliveryZone.OnDeliveryTriggered -= HandleZoneTriggered;
                deliveryZone.OnDeliveryTriggered += HandleZoneTriggered;
            }

            SetDestinationActive(false, null);
        }

        private void OnDestroy()
        {
            if (deliveryZone != null)
                deliveryZone.OnDeliveryTriggered -= HandleZoneTriggered;
        }

        public void SetPointData(DeliveryPointData data)
        {
            pointData = data;
        }

        public void SetDestinationActive(bool active, Func<CarController, bool> canDeliverPredicate)
        {
            IsActiveDestination = active;
            _animPhase = 0f;
            _activationPopTimer = active ? 0.35f : 0f;

            if (deliveryZone != null)
            {
                deliveryZone.BindOwner(this, canDeliverPredicate);
                deliveryZone.SetArmed(active);
            }

            if (activeVisualRoot != null)
                activeVisualRoot.SetActive(active);

            if (active && pulsingRingTransform != null)
                pulsingRingTransform.localScale = _baseRingScale * 0.25f;
        }

        public void PlayConfirmationBurst()
        {
            if (localConfirmationParticles != null)
            {
                localConfirmationParticles.Clear();
                localConfirmationParticles.Play();
            }
        }

        private void HandleZoneTriggered(DeliveryZone zone, CarController car)
        {
            if (!IsActiveDestination)
                return;

            SetDestinationActive(false, null);
            PlayConfirmationBurst();
            OnVehicleEnteredDestination?.Invoke(this, car);
        }

        private void Update()
        {
            if (!IsActiveDestination)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            _animPhase += dt;

            if (rotatingMarkerTransform != null)
            {
                rotatingMarkerTransform.Rotate(Vector3.up, 75f * dt, Space.World);
                Vector3 lp = rotatingMarkerTransform.localPosition;
                lp.y = 2.35f + Mathf.Sin(_animPhase * 2.8f) * 0.22f;
                rotatingMarkerTransform.localPosition = lp;
            }

            if (pulsingRingTransform != null)
            {
                if (_activationPopTimer > 0f)
                {
                    _activationPopTimer = Mathf.Max(0f, _activationPopTimer - dt);
                    float pop = 1f - (_activationPopTimer / 0.35f);
                    float ease = Mathf.Sin(pop * Mathf.PI * 0.65f) * 1.12f;
                    pulsingRingTransform.localScale = new Vector3(_baseRingScale.x * ease, _baseRingScale.y, _baseRingScale.z * ease);
                }
                else
                {
                    float pulse = 1f + Mathf.Sin(_animPhase * 3.4f) * 0.07f;
                    pulsingRingTransform.localScale = new Vector3(_baseRingScale.x * pulse, _baseRingScale.y, _baseRingScale.z * pulse);
                }
            }
        }
    }
}
