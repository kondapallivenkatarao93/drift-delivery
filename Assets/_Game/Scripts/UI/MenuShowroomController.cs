using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;

namespace DriftDelivery
{
    /// <summary>
    /// Controls the 3D Hero Vehicle Showcase and interactive Garage turntable inside MainMenu.unity.
    /// Smoothly blends between the Main Menu wide hero angle and the zoomed-in 3D Garage inspection angle,
    /// supporting mouse/pointer drag rotation, UI rotation buttons, inertia, and automatic idle spin.
    /// </summary>
    [DisallowMultipleComponent]
    public class MenuShowroomController : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private Camera showroomCamera;
        [SerializeField] private Transform turntableRoot;
        [SerializeField] private GameObject sedanVisualModel;
        [SerializeField] private GameObject hatchbackVisualModel;

        [Header("Camera Presets (Hero Menu vs Garage Inspection)")]
        [SerializeField] private Vector3 heroCamPosition = new Vector3(-2.35f, 1.82f, -4.65f);
        [SerializeField] private Vector3 heroCamLookAt = new Vector3(-0.75f, 0.72f, 0.0f);
        [SerializeField] private float heroCamFov = 42f;

        [SerializeField] private Vector3 garageCamPosition = new Vector3(-1.35f, 1.55f, -3.95f);
        [SerializeField] private Vector3 garageCamLookAt = new Vector3(-0.62f, 0.62f, 0.0f);
        [SerializeField] private float garageCamFov = 38f;

        [Header("Rotation & Motion")]
        [SerializeField] private float autoRotateDegPerSec = 18f;
        [SerializeField] private float dragSensitivity = 0.42f;
        [SerializeField] private float cameraTransitionSpeed = 7.5f;

        private bool _isGarageMode;
        private int _previewVariantIndex = -1;
        private float _currentYawDeg = 205f;
        private float _manualSpinVelocity;
        private float _idleResumeTimer;
        private float _popAnimTimer;
        private float _orbitSwayTime;
        private bool _isDraggingPreview;
        private float _lastPointerX;
        private float _buttonSpinDir;

        public int ActivePreviewVariantIndex => _previewVariantIndex < 0 ? 0 : _previewVariantIndex;
        public float CurrentTurntableYaw => _currentYawDeg;

        private void Awake()
        {
            if (showroomCamera == null)
                showroomCamera = Camera.main;
        }

        private void Start()
        {
            SetPreviewVehicle(SoloSessionConfig.SelectedVehicleVariantIndex, playPop: false);
            SnapCameraImmediate();
        }

        public void SetGarageInspectionMode(bool garageActive)
        {
            _isGarageMode = garageActive;
            _isDraggingPreview = false;
            _buttonSpinDir = 0f;
            if (!garageActive)
                _idleResumeTimer = 0f;
        }

        public void SetPreviewVehicle(int variantIndex, bool playPop = true)
        {
            int clamped = Mathf.Clamp(variantIndex, 0, 1);
            bool changed = clamped != _previewVariantIndex;
            _previewVariantIndex = clamped;

            if (sedanVisualModel != null)
                sedanVisualModel.SetActive(clamped == 0);
            if (hatchbackVisualModel != null)
                hatchbackVisualModel.SetActive(clamped == 1);

            if (playPop && changed)
                _popAnimTimer = 0.24f;
        }

        public void NudgeRotation(float deltaDegrees)
        {
            _currentYawDeg = Mathf.Repeat(_currentYawDeg + deltaDegrees, 360f);
            _manualSpinVelocity = Mathf.Clamp(deltaDegrees * 4f, -240f, 240f);
            _idleResumeTimer = 2.2f;
        }

        public void SetContinuousButtonSpin(float direction)
        {
            _buttonSpinDir = Mathf.Clamp(direction, -1f, 1f);
            if (Mathf.Abs(_buttonSpinDir) > 0.01f)
                _idleResumeTimer = 2.0f;
        }

        public void SnapCameraImmediate()
        {
            if (showroomCamera == null)
                return;

            Vector3 targetPos = _isGarageMode ? garageCamPosition : heroCamPosition;
            Vector3 lookTarget = _isGarageMode ? garageCamLookAt : heroCamLookAt;
            showroomCamera.transform.position = targetPos;
            showroomCamera.transform.LookAt(lookTarget, Vector3.up);
            showroomCamera.fieldOfView = _isGarageMode ? garageCamFov : heroCamFov;
        }

        private void Update()
        {
            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f)
                return;

            HandleGaragePointerDrag(dt);
            UpdateTurntableRotation(dt);
            UpdateVehiclePopScale(dt);
            UpdateShowroomCamera(dt);
        }

        private void HandleGaragePointerDrag(float dt)
        {
            if (!_isGarageMode || Mouse.current == null)
            {
                _isDraggingPreview = false;
                return;
            }

            if (Mouse.current.leftButton.wasPressedThisFrame)
            {
                // Allow dragging anywhere in the center 3D turntable viewport between left vehicle cards and right stats card
                Vector2 mp = Mouse.current.position.ReadValue();
                bool overTurntableViewport = Screen.width <= 0 ||
                    (mp.x > Screen.width * 0.19f && mp.x < Screen.width * 0.67f &&
                     mp.y > Screen.height * 0.16f && mp.y < Screen.height * 0.86f);
                bool overButton = EventSystem.current != null &&
                                  EventSystem.current.currentSelectedGameObject != null &&
                                  !overTurntableViewport;

                if (overTurntableViewport && !overButton)
                {
                    _isDraggingPreview = true;
                    _lastPointerX = mp.x;
                }
            }

            if (_isDraggingPreview && Mouse.current.leftButton.isPressed)
            {
                float curX = Mouse.current.position.ReadValue().x;
                float dx = curX - _lastPointerX;
                _lastPointerX = curX;

                if (Mathf.Abs(dx) > 0.01f)
                {
                    float deltaYaw = -dx * dragSensitivity;
                    _currentYawDeg = Mathf.Repeat(_currentYawDeg + deltaYaw, 360f);
                    _manualSpinVelocity = Mathf.Clamp(deltaYaw / Mathf.Max(0.004f, dt), -320f, 320f);
                    _idleResumeTimer = 2.4f;
                }
            }

            if (Mouse.current.leftButton.wasReleasedThisFrame)
                _isDraggingPreview = false;
        }

        private void UpdateTurntableRotation(float dt)
        {
            if (Mathf.Abs(_buttonSpinDir) > 0.01f)
            {
                _manualSpinVelocity = _buttonSpinDir * 125f;
                _idleResumeTimer = 2.0f;
            }

            if (!_isDraggingPreview)
            {
                if (_idleResumeTimer > 0f)
                {
                    _idleResumeTimer = Mathf.Max(0f, _idleResumeTimer - dt);
                    _currentYawDeg = Mathf.Repeat(_currentYawDeg + _manualSpinVelocity * dt, 360f);
                    _manualSpinVelocity = Mathf.Lerp(_manualSpinVelocity, 0f, 1f - Mathf.Exp(-5.5f * dt));
                }
                else
                {
                    _currentYawDeg = Mathf.Repeat(_currentYawDeg + autoRotateDegPerSec * dt, 360f);
                }
            }

            if (turntableRoot != null)
                turntableRoot.localRotation = Quaternion.Euler(0f, _currentYawDeg, 0f);
        }

        private void UpdateVehiclePopScale(float dt)
        {
            if (turntableRoot == null)
                return;

            if (_popAnimTimer > 0f)
            {
                _popAnimTimer = Mathf.Max(0f, _popAnimTimer - dt);
                float t = 1f - (_popAnimTimer / 0.24f);
                float s = Mathf.Lerp(0.90f, 1.0f, DriftUITheme.OutBack(t));
                turntableRoot.localScale = new Vector3(s, s, s);
            }
            else
            {
                turntableRoot.localScale = Vector3.one;
            }
        }

        private void UpdateShowroomCamera(float dt)
        {
            if (showroomCamera == null)
                return;

            _orbitSwayTime += dt;
            Vector3 sway = _isGarageMode
                ? new Vector3(Mathf.Sin(_orbitSwayTime * 0.65f) * 0.05f, Mathf.Sin(_orbitSwayTime * 0.9f) * 0.03f, 0f)
                : new Vector3(Mathf.Sin(_orbitSwayTime * 0.55f) * 0.18f, Mathf.Sin(_orbitSwayTime * 0.8f) * 0.06f, 0f);

            Vector3 desiredPos = (_isGarageMode ? garageCamPosition : heroCamPosition) + sway;
            Vector3 desiredLook = _isGarageMode ? garageCamLookAt : heroCamLookAt;
            float desiredFov = _isGarageMode ? garageCamFov : heroCamFov;

            float alpha = 1f - Mathf.Exp(-cameraTransitionSpeed * dt);
            showroomCamera.transform.position = Vector3.Lerp(showroomCamera.transform.position, desiredPos, alpha);

            Vector3 dir = desiredLook - showroomCamera.transform.position;
            if (dir.sqrMagnitude > 0.001f)
            {
                Quaternion targetRot = Quaternion.LookRotation(dir.normalized, Vector3.up);
                showroomCamera.transform.rotation = Quaternion.Slerp(showroomCamera.transform.rotation, targetRot, alpha);
            }

            showroomCamera.fieldOfView = Mathf.Lerp(showroomCamera.fieldOfView, desiredFov, alpha);
        }
    }
}
