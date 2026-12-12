using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace DriftDelivery
{
    /// <summary>
    /// Clean input abstraction built on Unity's Input System (Keyboard + Gamepad),
    /// with an external override API ready for mobile touch controls or automated testing.
    /// </summary>
    [DisallowMultipleComponent]
    public class CarInput : MonoBehaviour
    {
        public float Throttle { get; private set; }
        public float Brake { get; private set; }
        public float Steer { get; private set; }
        public bool HandbrakeHeld { get; private set; }
        public bool ResetTriggeredThisFrame { get; private set; }
        public bool PauseTriggeredThisFrame { get; private set; }

        public event Action OnResetRequested;
        public event Action OnPauseRequested;

        private InputActionMap _drivingMap;
        private InputAction _accelerateAction;
        private InputAction _brakeAction;
        private InputAction _steerAction;
        private InputAction _handbrakeAction;
        private InputAction _resetAction;
        private InputAction _pauseAction;

        // Optional external override (for future mobile touch controls or Play Mode tests)
        private bool _useExternalOverride;
        private float _extSteer;
        private float _extThrottle;
        private float _extBrake;
        private bool _extHandbrake;

        private CarController _cachedCar;

        private void Awake()
        {
            _cachedCar = GetComponent<CarController>();
            BuildInputActions();
        }

        private void OnEnable()
        {
            if (_drivingMap == null)
                BuildInputActions();

            _drivingMap.Enable();
        }

        private void OnDisable()
        {
            _drivingMap?.Disable();
            Throttle = 0f;
            Brake = 0f;
            Steer = 0f;
            HandbrakeHeld = false;
            ResetTriggeredThisFrame = false;
            PauseTriggeredThisFrame = false;
        }

        private void OnDestroy()
        {
            if (_resetAction != null)
                _resetAction.performed -= HandleResetPerformed;
            if (_pauseAction != null)
                _pauseAction.performed -= HandlePausePerformed;

            _drivingMap?.Dispose();
            _drivingMap = null;
        }

        private void BuildInputActions()
        {
            if (_drivingMap != null)
                return;

            _drivingMap = new InputActionMap("Driving");

            // Accelerate: W, Up Arrow, Gamepad Right Trigger
            _accelerateAction = _drivingMap.AddAction("Accelerate", InputActionType.Value);
            _accelerateAction.AddBinding("<Keyboard>/w");
            _accelerateAction.AddBinding("<Keyboard>/upArrow");
            _accelerateAction.AddBinding("<Gamepad>/rightTrigger");

            // Brake / Reverse: S, Down Arrow, Gamepad Left Trigger
            _brakeAction = _drivingMap.AddAction("Brake", InputActionType.Value);
            _brakeAction.AddBinding("<Keyboard>/s");
            _brakeAction.AddBinding("<Keyboard>/downArrow");
            _brakeAction.AddBinding("<Gamepad>/leftTrigger");

            // Steering: A/D, Left/Right Arrows, Gamepad Left Stick X
            _steerAction = _drivingMap.AddAction("Steer", InputActionType.Value);
            _steerAction.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/a")
                .With("Positive", "<Keyboard>/d");
            _steerAction.AddCompositeBinding("1DAxis")
                .With("Negative", "<Keyboard>/leftArrow")
                .With("Positive", "<Keyboard>/rightArrow");
            _steerAction.AddBinding("<Gamepad>/leftStick/x");

            // Handbrake / Drift: Space, Gamepad South Button (A / Cross)
            _handbrakeAction = _drivingMap.AddAction("Handbrake", InputActionType.Button);
            _handbrakeAction.AddBinding("<Keyboard>/space");
            _handbrakeAction.AddBinding("<Gamepad>/buttonSouth");

            // Reset Vehicle: R, Gamepad Select / North Button
            _resetAction = _drivingMap.AddAction("Reset", InputActionType.Button);
            _resetAction.AddBinding("<Keyboard>/r");
            _resetAction.AddBinding("<Gamepad>/select");
            _resetAction.performed += HandleResetPerformed;

            // Pause: Escape, Gamepad Start
            _pauseAction = _drivingMap.AddAction("Pause", InputActionType.Button);
            _pauseAction.AddBinding("<Keyboard>/escape");
            _pauseAction.AddBinding("<Gamepad>/start");
            _pauseAction.performed += HandlePausePerformed;
        }

        private void HandleResetPerformed(InputAction.CallbackContext ctx)
        {
            TriggerReset();
        }

        private void HandlePausePerformed(InputAction.CallbackContext ctx)
        {
            PauseTriggeredThisFrame = true;
            OnPauseRequested?.Invoke();
        }

        private void Update()
        {
            if (_useExternalOverride)
            {
                Steer = Mathf.Clamp(_extSteer, -1f, 1f);
                Throttle = Mathf.Clamp01(_extThrottle);
                Brake = Mathf.Clamp01(_extBrake);
                HandbrakeHeld = _extHandbrake;
            }
            else if (_drivingMap != null && _drivingMap.enabled)
            {
                Throttle = Mathf.Clamp01(_accelerateAction.ReadValue<float>());
                Brake = Mathf.Clamp01(_brakeAction.ReadValue<float>());
                float rawSteer = Mathf.Clamp(_steerAction.ReadValue<float>(), -1f, 1f);
                bool reversing = _cachedCar != null && _cachedCar.IsReversing;
                Steer = GameSettingsManager.ApplySteeringPreferences(rawSteer, reversing);
                HandbrakeHeld = _handbrakeAction.IsPressed();
            }
        }

        private void LateUpdate()
        {
            ResetTriggeredThisFrame = false;
            PauseTriggeredThisFrame = false;
        }

        /// <summary>
        /// Allows touch UI controls (or automated Play Mode tests) to feed driving inputs cleanly.
        /// </summary>
        public void SetExternalInput(float steer, float throttle, float brake, bool handbrake)
        {
            _useExternalOverride = true;
            _extSteer = Mathf.Clamp(steer, -1f, 1f);
            _extThrottle = Mathf.Clamp01(throttle);
            _extBrake = Mathf.Clamp01(brake);
            _extHandbrake = handbrake;

            Steer = _extSteer;
            Throttle = _extThrottle;
            Brake = _extBrake;
            HandbrakeHeld = _extHandbrake;
        }

        public void ClearExternalInput()
        {
            _useExternalOverride = false;
            _extSteer = 0f;
            _extThrottle = 0f;
            _extBrake = 0f;
            _extHandbrake = false;
        }

        public void TriggerReset()
        {
            ResetTriggeredThisFrame = true;
            OnResetRequested?.Invoke();
        }
    }
}
