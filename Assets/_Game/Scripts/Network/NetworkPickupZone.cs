using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative pickup validator & client-synchronized amber pickup zone visual.
    /// Never trusts client trigger claims; the Host checks vehicle proximity in FixedUpdateNetwork
    /// and resolves simultaneous 2-car arrivals deterministically by closest center distance.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkPickupZone : NetworkBehaviour
    {
        [SerializeField] private float pickupValidationRadius = 3.75f;
        [SerializeField] private PickupZone localVisualPrefab;

        [Networked] public NetworkBool IsZoneActive { get; set; }
        [Networked] public int ActivePointIndex { get; set; } = -1;
        [Networked] public Vector3 ZoneWorldPosition { get; set; }

        private PickupZone _visualInstance;
        private bool _lastVisualActive;
        private Vector3 _lastVisualPos;

        public float ValidationRadius => pickupValidationRadius;

        public override void Spawned()
        {
            EnsureVisualInstance();
            UpdateClientVisuals();
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (_visualInstance != null)
                Destroy(_visualInstance.gameObject);
        }

        public void HostArmAt(int pointIndex, Vector3 worldPos)
        {
            if (!Object.HasStateAuthority)
                return;

            ActivePointIndex = pointIndex;
            ZoneWorldPosition = worldPos;
            IsZoneActive = true;
        }

        public void HostDisarm()
        {
            if (!Object.HasStateAuthority)
                return;

            IsZoneActive = false;
            ActivePointIndex = -1;
        }

        /// <summary>
        /// Evaluated strictly on Host during FixedUpdateNetwork. Returns the winning PlayerRef if collected this tick.
        /// </summary>
        public bool HostTryValidatePickup(NetworkParcel parcel, out PlayerRef collectingPlayer)
        {
            collectingPlayer = PlayerRef.None;
            if (!Object.HasStateAuthority || !IsZoneActive || parcel == null || !parcel.IsSpawnedInMatch || parcel.IsCarried)
                return false;

            float radiusSq = pickupValidationRadius * pickupValidationRadius;
            float bestDistSq = float.MaxValue;
            PlayerRef bestPlayer = PlayerRef.None;

            foreach (var kv in NetworkCarController.ActiveVehicles)
            {
                NetworkCarController car = kv.Value;
                if (car == null || car.OwnerPlayer == PlayerRef.None)
                    continue;

                Vector3 delta = car.transform.position - ZoneWorldPosition;
                delta.y = 0f;
                float distSq = delta.sqrMagnitude;
                if (distSq <= radiusSq && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    bestPlayer = car.OwnerPlayer;
                }
            }

            if (bestPlayer == PlayerRef.None)
                return false;

            // Lock disarm immediately so no second player can claim this pickup
            IsZoneActive = false;
            collectingPlayer = bestPlayer;
            return true;
        }

        public override void Render()
        {
            UpdateClientVisuals();
        }

        private void EnsureVisualInstance()
        {
            if (_visualInstance != null || localVisualPrefab == null)
                return;

            _visualInstance = Instantiate(localVisualPrefab);
            _visualInstance.name = "NetPickupZone_Visual";
            // Disable local client trigger collider — Host validates authoritatively by distance!
            Collider col = _visualInstance.GetComponent<Collider>();
            if (col != null)
                col.enabled = false;
            _visualInstance.gameObject.SetActive(false);
        }

        private void UpdateClientVisuals()
        {
            EnsureVisualInstance();
            if (_visualInstance == null)
                return;

            bool active = IsZoneActive;
            if (active != _lastVisualActive || (_lastVisualPos - ZoneWorldPosition).sqrMagnitude > 0.01f)
            {
                _lastVisualActive = active;
                _lastVisualPos = ZoneWorldPosition;
                _visualInstance.transform.position = ZoneWorldPosition;
                _visualInstance.gameObject.SetActive(active);
            }
        }
    }
}
