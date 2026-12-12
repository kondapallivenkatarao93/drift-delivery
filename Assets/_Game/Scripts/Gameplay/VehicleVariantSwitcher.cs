using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftDelivery
{
    /// <summary>
    /// Simple one-key test-scene switcher (V key / Gamepad North button) to swap control,
    /// camera tracking, and HUD telemetry between Vehicle Variant 1 (Sports Sedan) and
    /// Vehicle Variant 2 (Sports Hatchback) without adding a complex selection menu.
    /// </summary>
    [DisallowMultipleComponent]
    public class VehicleVariantSwitcher : MonoBehaviour
    {
        [SerializeField] private CarController[] variants;
        [SerializeField] private DriftFollowCamera followCamera;
        [SerializeField] private DriftDebugHUD debugHud;
        [SerializeField] private int activeIndex;

        private InputAction _switchAction;

        public int ActiveIndex => activeIndex;
        public CarController ActiveCar => (variants != null && activeIndex >= 0 && activeIndex < variants.Length) ? variants[activeIndex] : null;

        private void Awake()
        {
            _switchAction = new InputAction("SwitchVehicle", InputActionType.Button);
            _switchAction.AddBinding("<Keyboard>/v");
            _switchAction.AddBinding("<Gamepad>/buttonNorth");
            _switchAction.performed += OnSwitchPerformed;
        }

        private void Start()
        {
            ApplyActiveVariant(activeIndex, false);
        }

        private void OnEnable()
        {
            _switchAction?.Enable();
        }

        private void OnDisable()
        {
            _switchAction?.Disable();
        }

        private void OnDestroy()
        {
            if (_switchAction != null)
            {
                _switchAction.performed -= OnSwitchPerformed;
                _switchAction.Dispose();
                _switchAction = null;
            }
        }

        private void OnSwitchPerformed(InputAction.CallbackContext ctx)
        {
            if (variants == null || variants.Length < 2)
                return;

            int next = (activeIndex + 1) % variants.Length;
            SwitchToVariant(next, true);
        }

        public void SwitchToVariant(int newIndex, bool swapPoseWithPrevious = false)
        {
            if (variants == null || newIndex < 0 || newIndex >= variants.Length || variants[newIndex] == null)
                return;

            CarController prev = ActiveCar;
            if (swapPoseWithPrevious && prev != null && prev != variants[newIndex])
            {
                Vector3 prevPos = prev.transform.position;
                Quaternion prevRot = prev.transform.rotation;
                Vector3 nextParkedPos = variants[newIndex].transform.position;
                Quaternion nextParkedRot = variants[newIndex].transform.rotation;

                prev.ResetMotion(nextParkedPos, nextParkedRot);
                variants[newIndex].ResetMotion(prevPos, prevRot);
            }

            ApplyActiveVariant(newIndex, true);
        }

        private void ApplyActiveVariant(int index, bool showHudBanner)
        {
            if (variants == null || variants.Length == 0)
                return;

            activeIndex = Mathf.Clamp(index, 0, variants.Length - 1);

            for (int i = 0; i < variants.Length; i++)
            {
                CarController car = variants[i];
                if (car == null)
                    continue;

                bool isActive = (i == activeIndex);
                if (car.Input != null)
                    car.Input.enabled = isActive;

                // Mute idle engine audio on parked inactive variant so only the driven car is heard
                AudioSource[] sources = car.GetComponentsInChildren<AudioSource>(true);
                for (int s = 0; s < sources.Length; s++)
                    sources[s].mute = !isActive;
            }

            CarController current = variants[activeIndex];
            if (current == null)
                return;

            if (followCamera != null)
                followCamera.SetTarget(current, current.transform.Find("CameraTarget"));

            if (debugHud != null)
            {
                debugHud.BindVehicle(current, current.GetComponent<DriftScorer>());
                if (showHudBanner)
                    debugHud.ShowBanner("VEHICLE: " + current.gameObject.name.ToUpperInvariant(), new Color(0.38f, 0.86f, 1.0f, 1f), 1.25f);
            }
        }
    }
}
