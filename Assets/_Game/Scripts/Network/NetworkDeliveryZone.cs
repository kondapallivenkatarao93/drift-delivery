using System.Collections.Generic;
using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative delivery completion validator & client-synchronized destination beacon controller.
    /// Reuses the 8 validated DeliveryPoint instances in City.unity and ensures only the current parcel carrier
    /// can complete a delivery, banking each contract ID strictly once.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkDeliveryZone : NetworkBehaviour
    {
        [SerializeField] private float deliveryValidationRadius = 4.15f;

        [Networked] public NetworkBool IsDestinationArmed { get; set; }
        [Networked] public int ActiveDestinationIndex { get; set; } = -1;
        [Networked] public int ActiveContractId { get; set; }
        [Networked] public Vector3 DestinationWorldPosition { get; set; }

        private int _lastCompletedContractId = -1;
        private int _lastVisualPointIndex = -1;
        private bool _lastVisualArmed;

        public void HostArmDestination(int contractId, int destinationPointIndex, Vector3 worldPosition)
        {
            if (!Object.HasStateAuthority)
                return;

            ActiveContractId = contractId;
            ActiveDestinationIndex = destinationPointIndex;
            DestinationWorldPosition = worldPosition;
            IsDestinationArmed = true;
        }

        public void HostDisarmDestination()
        {
            if (!Object.HasStateAuthority)
                return;

            IsDestinationArmed = false;
            ActiveDestinationIndex = -1;
        }

        /// <summary>
        /// Evaluated strictly on Host during FixedUpdateNetwork.
        /// Rejects duplicate or non-carrier delivery attempts.
        /// </summary>
        public bool HostTryValidateDelivery(NetworkParcel parcel, out PlayerRef deliveringCarrier)
        {
            deliveringCarrier = PlayerRef.None;
            if (!Object.HasStateAuthority || !IsDestinationArmed || parcel == null || !parcel.IsSpawnedInMatch || !parcel.IsCarried)
                return false;

            // Idempotency guard: prevent the same contract from ever completing twice
            if (ActiveContractId <= 0 || _lastCompletedContractId == ActiveContractId)
                return false;

            PlayerRef carrier = parcel.CurrentCarrier;
            if (carrier == PlayerRef.None || !NetworkCarController.TryGetVehicle(carrier, out NetworkCarController carrierVehicle))
                return false;

            Vector3 flatDelta = carrierVehicle.transform.position - DestinationWorldPosition;
            flatDelta.y = 0f;
            if (flatDelta.sqrMagnitude > deliveryValidationRadius * deliveryValidationRadius)
                return false;

            // Lock contract completion BEFORE returning true
            _lastCompletedContractId = ActiveContractId;
            IsDestinationArmed = false;
            deliveringCarrier = carrier;
            return true;
        }

        public override void Render()
        {
            if (NetworkMatchManager.Instance == null)
                return;

            IReadOnlyList<DeliveryPoint> cityPoints = NetworkMatchManager.Instance.CityDeliveryPoints;
            if (cityPoints == null || cityPoints.Count == 0)
                return;

            bool armed = IsDestinationArmed;
            int idx = ActiveDestinationIndex;

            if (armed == _lastVisualArmed && idx == _lastVisualPointIndex)
                return;

            _lastVisualArmed = armed;
            _lastVisualPointIndex = idx;

            for (int i = 0; i < cityPoints.Count; i++)
            {
                DeliveryPoint pt = cityPoints[i];
                if (pt == null)
                    continue;

                bool showThis = armed && (i == idx);
                // Activate visual emerald/gold beacon only; pass false predicate so local solo trigger never fires
                pt.SetDestinationActive(showThis, _ => false);
            }
        }

        public void ResetContractLockForRematch()
        {
            _lastCompletedContractId = -1;
            _lastVisualArmed = false;
            _lastVisualPointIndex = -1;
        }
    }
}
