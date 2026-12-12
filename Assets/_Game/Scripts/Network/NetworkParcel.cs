using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Single Host-authoritative networked parcel.
    /// Synchronizes spawn position, carrier ownership, and smooth attachment animation onto
    /// the current carrier vehicle's VisualRoot/ParcelAttachment across both Host and Client.
    /// </summary>
    [RequireComponent(typeof(NetworkObject))]
    [DisallowMultipleComponent]
    public class NetworkParcel : NetworkBehaviour
    {
        public static NetworkParcel Instance { get; private set; }

        [Header("Visual Presentation")]
        [SerializeField] private GameObject visualModelRoot;
        [SerializeField] private float floatHeight = 0.85f;
        [SerializeField] private float floatAmplitude = 0.16f;
        [SerializeField] private float floatFrequency = 2.4f;
        [SerializeField] private float spinDegPerSec = 68f;
        [SerializeField] private Vector3 worldFloatingScale = new Vector3(0.95f, 0.95f, 0.95f);
        [SerializeField] private Vector3 vehicleAttachedScale = new Vector3(0.62f, 0.46f, 0.68f);
        [SerializeField] private float attachTransitionDuration = 0.26f;
        [SerializeField] private float attachArcHeight = 0.70f;
        [SerializeField] private float stealTransitionDuration = 0.34f;
        [SerializeField] private float stealArcHeight = 1.45f;

        [Networked] public NetworkBool IsSpawnedInMatch { get; set; }
        [Networked] public NetworkBool IsCarried { get; set; }
        [Networked] public PlayerRef CurrentCarrier { get; set; }
        [Networked] public Vector3 PickupWorldOrigin { get; set; }
        [Networked] public int StateSequence { get; set; }

        private int _lastRenderedSequence = -1;
        private PlayerRef _lastRenderedCarrier = PlayerRef.None;
        private Transform _attachedParent;
        private Vector3 _transitionStartWorldPos;
        private Quaternion _transitionStartWorldRot;
        private float _transitionTimer;
        private float _activeTransitionDuration = 0.26f;
        private float _activeTransitionArcHeight = 0.70f;
        private bool _isStealTransferArc;
        private bool _isAnimatingTransition;
        private float _bobTime;

        public override void Spawned()
        {
            Instance = this;
            _lastRenderedSequence = -1;
            SyncVisualStateImmediate();
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (Instance == this)
                Instance = null;
        }

        // =====================================================================
        // HOST-ONLY AUTHORITATIVE MUTATORS
        // =====================================================================

        public void HostPlaceAtPickup(Vector3 pickupWorldOrigin)
        {
            if (!Object.HasStateAuthority)
                return;

            IsSpawnedInMatch = true;
            IsCarried = false;
            CurrentCarrier = PlayerRef.None;
            PickupWorldOrigin = pickupWorldOrigin;
            StateSequence++;
        }

        public bool HostTryAssignCarrier(PlayerRef newCarrier)
        {
            if (!Object.HasStateAuthority || !IsSpawnedInMatch || newCarrier == PlayerRef.None)
                return false;

            // Reject duplicate ownership assignment to the exact same carrier
            if (IsCarried && CurrentCarrier == newCarrier)
                return false;

            IsCarried = true;
            CurrentCarrier = newCarrier;
            StateSequence++;
            return true;
        }

        public void HostDropParcelAt(Vector3 dropWorldPos)
        {
            if (!Object.HasStateAuthority || !IsSpawnedInMatch)
                return;

            IsCarried = false;
            CurrentCarrier = PlayerRef.None;
            PickupWorldOrigin = dropWorldPos;
            StateSequence++;
        }

        public void HostClearParcel()
        {
            if (!Object.HasStateAuthority)
                return;

            IsSpawnedInMatch = false;
            IsCarried = false;
            CurrentCarrier = PlayerRef.None;
            StateSequence++;
        }

        // =====================================================================
        // CLIENT & HOST RENDER SYNCHRONIZATION
        // =====================================================================

        public override void Render()
        {
            if (StateSequence != _lastRenderedSequence || CurrentCarrier != _lastRenderedCarrier)
            {
                OnReplicatedStateChanged();
            }

            if (visualModelRoot != null && visualModelRoot.activeSelf != (bool)IsSpawnedInMatch)
                visualModelRoot.SetActive(IsSpawnedInMatch);

            if (!IsSpawnedInMatch)
                return;

            float dt = Time.deltaTime;
            if (!IsCarried)
            {
                _bobTime += dt;
                float y = floatHeight + Mathf.Sin(_bobTime * floatFrequency) * floatAmplitude;
                transform.position = PickupWorldOrigin + new Vector3(0f, y, 0f);
                transform.Rotate(Vector3.up, spinDegPerSec * dt, Space.World);
                transform.localScale = worldFloatingScale;
            }
            else
            {
                // Re-resolve attachment if the carrier car spawned a tick after state arrival
                if (_attachedParent == null && NetworkCarController.TryGetVehicle(CurrentCarrier, out NetworkCarController carrierCar))
                {
                    _attachedParent = carrierCar.ParcelAttachment;
                }

                if (_attachedParent == null)
                    return;

                if (_isAnimatingTransition)
                {
                    _transitionTimer += dt;
                    float t = Mathf.Clamp01(_transitionTimer / Mathf.Max(0.05f, _activeTransitionDuration));
                    float smooth = t * t * (3f - 2f * t);

                    Vector3 targetWorldPos = _attachedParent.position;
                    Quaternion targetWorldRot = _attachedParent.rotation;

                    Vector3 pos = Vector3.Lerp(_transitionStartWorldPos, targetWorldPos, smooth);
                    pos.y += Mathf.Sin(t * Mathf.PI) * _activeTransitionArcHeight;

                    Quaternion rot = Quaternion.Slerp(_transitionStartWorldRot, targetWorldRot, smooth);
                    if (_isStealTransferArc)
                        rot *= Quaternion.Euler(0f, t * 360f, Mathf.Sin(t * Mathf.PI) * 18f);

                    transform.SetPositionAndRotation(pos, rot);
                    Vector3 startScale = _isStealTransferArc ? (vehicleAttachedScale * 1.18f) : worldFloatingScale;
                    transform.localScale = Vector3.Lerp(startScale, vehicleAttachedScale, smooth);

                    if (t >= 1f)
                        _isAnimatingTransition = false;
                }
                else
                {
                    transform.SetPositionAndRotation(_attachedParent.position, _attachedParent.rotation);
                    transform.localScale = vehicleAttachedScale;
                }
            }
        }

        private void OnReplicatedStateChanged()
        {
            Vector3 prevPos = _lastRenderedSequence < 0 ? (PickupWorldOrigin + Vector3.up * floatHeight) : transform.position;
            Quaternion prevRot = transform.rotation;
            PlayerRef prevCarrier = _lastRenderedCarrier;

            _lastRenderedSequence = StateSequence;
            _lastRenderedCarrier = CurrentCarrier;

            if (!IsSpawnedInMatch)
            {
                _attachedParent = null;
                _isAnimatingTransition = false;
                if (visualModelRoot != null)
                    visualModelRoot.SetActive(false);
                return;
            }

            if (visualModelRoot != null)
                visualModelRoot.SetActive(true);

            if (IsCarried && NetworkCarController.TryGetVehicle(CurrentCarrier, out NetworkCarController car))
            {
                bool isCarrierToCarrierSteal = prevCarrier != PlayerRef.None && prevCarrier != CurrentCarrier;
                _attachedParent = car.ParcelAttachment;
                _transitionStartWorldPos = prevPos;
                _transitionStartWorldRot = prevRot;
                _transitionTimer = 0f;
                _isStealTransferArc = isCarrierToCarrierSteal;
                _activeTransitionDuration = isCarrierToCarrierSteal ? stealTransitionDuration : attachTransitionDuration;
                _activeTransitionArcHeight = isCarrierToCarrierSteal ? stealArcHeight : attachArcHeight;
                _isAnimatingTransition = true;
            }
            else
            {
                _attachedParent = null;
                _isAnimatingTransition = false;
                _bobTime = 0f;
                transform.position = PickupWorldOrigin + Vector3.up * floatHeight;
                transform.localScale = worldFloatingScale;
            }
        }

        private void SyncVisualStateImmediate()
        {
            if (visualModelRoot == null && transform.childCount > 0)
                visualModelRoot = transform.GetChild(0).gameObject;

            OnReplicatedStateChanged();
        }
    }
}
