using UnityEngine;

namespace DriftDelivery
{
    public enum ParcelVisualState
    {
        Hidden = 0,
        FloatingInPickupZone = 1,
        AnimatingToVehicle = 2,
        AttachedToVehicle = 3
    }

    /// <summary>
    /// Stylized 3D parcel visual with floating pickup bob/spin and smooth parabolic latch animation
    /// onto the active vehicle's ParcelAttachment transform. Zero physics components so vehicle handling is untouched.
    /// </summary>
    [DisallowMultipleComponent]
    public class Parcel : MonoBehaviour
    {
        [Header("Floating Pickup Animation")]
        [SerializeField] private float floatBaseHeight = 0.85f;
        [SerializeField] private float floatAmplitude = 0.16f;
        [SerializeField] private float floatFrequency = 2.4f;
        [SerializeField] private float spinDegreesPerSecond = 68f;
        [SerializeField] private Vector3 pickupWorldScale = new Vector3(0.95f, 0.95f, 0.95f);

        [Header("Vehicle Attachment Animation")]
        [SerializeField] private float attachDuration = 0.28f;
        [SerializeField] private float attachArcHeight = 0.65f;
        [SerializeField] private Vector3 attachedLocalScale = new Vector3(0.62f, 0.46f, 0.68f);

        private Vector3 _pickupAnchorWorldPos;
        private Transform _attachmentTarget;
        private Vector3 _attachStartLocalPos;
        private Quaternion _attachStartLocalRot;
        private float _animTimer;
        private float _bobPhase;

        public ParcelVisualState State { get; private set; } = ParcelVisualState.Hidden;
        public Transform CurrentAttachmentTarget => _attachmentTarget;
        public bool IsAttachedOrAttaching =>
            State == ParcelVisualState.AnimatingToVehicle || State == ParcelVisualState.AttachedToVehicle;

        public void PresentAtPickup(Vector3 zoneWorldOrigin)
        {
            _attachmentTarget = null;
            transform.SetParent(null, false);
            _pickupAnchorWorldPos = zoneWorldOrigin;
            _bobPhase = 0f;
            _animTimer = 0f;

            transform.position = zoneWorldOrigin + Vector3.up * floatBaseHeight;
            transform.rotation = Quaternion.Euler(8f, 25f, -6f);
            transform.localScale = Vector3.zero;

            State = ParcelVisualState.FloatingInPickupZone;
            gameObject.SetActive(true);
        }

        public void AttachToVehicle(Transform parcelAttachment, bool immediate = false)
        {
            if (parcelAttachment == null)
                return;

            Vector3 currentWorldPos = transform.position;
            Quaternion currentWorldRot = transform.rotation;

            _attachmentTarget = parcelAttachment;
            transform.SetParent(parcelAttachment, false);
            gameObject.SetActive(true);

            if (immediate || attachDuration <= 0.001f)
            {
                transform.localPosition = Vector3.zero;
                transform.localRotation = Quaternion.identity;
                transform.localScale = attachedLocalScale;
                State = ParcelVisualState.AttachedToVehicle;
                return;
            }

            _attachStartLocalPos = parcelAttachment.InverseTransformPoint(currentWorldPos);
            _attachStartLocalRot = Quaternion.Inverse(parcelAttachment.rotation) * currentWorldRot;
            _animTimer = 0f;
            State = ParcelVisualState.AnimatingToVehicle;
        }

        public void HideAndReset()
        {
            _attachmentTarget = null;
            transform.SetParent(null, false);
            State = ParcelVisualState.Hidden;
            gameObject.SetActive(false);
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            if (State == ParcelVisualState.FloatingInPickupZone)
            {
                _bobPhase += dt;
                // Crisp pop-in scale over first 0.22s
                float popT = Mathf.Clamp01(_bobPhase / 0.22f);
                float popOvershoot = popT < 1f ? Mathf.Sin(popT * Mathf.PI * 0.72f) * 1.12f : 1f;
                transform.localScale = Vector3.Lerp(transform.localScale, pickupWorldScale * popOvershoot, dt * 18f);
                if (popT >= 1f)
                    transform.localScale = pickupWorldScale;

                float yOffset = floatBaseHeight + Mathf.Sin(_bobPhase * floatFrequency) * floatAmplitude;
                transform.position = _pickupAnchorWorldPos + new Vector3(0f, yOffset, 0f);
                transform.Rotate(Vector3.up, spinDegreesPerSecond * dt, Space.World);
            }
            else if (State == ParcelVisualState.AnimatingToVehicle)
            {
                if (_attachmentTarget == null)
                {
                    HideAndReset();
                    return;
                }

                _animTimer += dt;
                float t = Mathf.Clamp01(_animTimer / Mathf.Max(0.05f, attachDuration));
                float smoothT = t * t * (3f - 2f * t);

                Vector3 linearPos = Vector3.Lerp(_attachStartLocalPos, Vector3.zero, smoothT);
                float arc = Mathf.Sin(t * Mathf.PI) * attachArcHeight;
                transform.localPosition = linearPos + new Vector3(0f, arc, 0f);
                transform.localRotation = Quaternion.Slerp(_attachStartLocalRot, Quaternion.identity, smoothT);

                // Subtle squash-and-settle pulse at landing
                float squash = 1f + Mathf.Sin(t * Mathf.PI) * 0.14f;
                transform.localScale = Vector3.Lerp(pickupWorldScale, attachedLocalScale, smoothT) * squash;

                if (t >= 1f)
                {
                    transform.localPosition = Vector3.zero;
                    transform.localRotation = Quaternion.identity;
                    transform.localScale = attachedLocalScale;
                    State = ParcelVisualState.AttachedToVehicle;
                }
            }
        }
    }
}
