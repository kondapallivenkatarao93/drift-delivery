using System;
using UnityEngine;

namespace DriftDelivery
{
    public enum DriftState
    {
        Idle,
        Drifting,
        ComboGrace,
        Spinout
    }

    /// <summary>
    /// Calculates arcade drift scores and combo multipliers from vehicle speed, controlled drift angle,
    /// and sustained drift duration, while firing clean events for drift entry, combo steps, and drift exit/banking.
    /// </summary>
    [RequireComponent(typeof(CarController))]
    [DisallowMultipleComponent]
    public class DriftScorer : MonoBehaviour
    {
        [Header("Optional Threshold Overrides (Uses CarStats by Default)")]
        [SerializeField] private bool overrideCarStatsThresholds;
        [SerializeField] private float customMinSpeedKmh = 16f;
        [SerializeField] private float customMinDriftAngle = 14f;

        [Header("Collision Penalty")]
        [Tooltip("Minimum collision relative speed (m/s) that breaks an active unbanked drift combo.")]
        [SerializeField] private float crashCancelImpactSpeed = 7.5f;

        public event Action OnDriftEntered;
        public event Action<float, bool> OnDriftComboIncreased; // (newCombo, isTransitionChain)
        public event Action<float, bool> OnDriftExited;         // (scoreAmount, wasBankedCleanly)

        private CarController _car;
        private float _comboStepProgressTimer;
        private float _graceTimer;
        private float _spinoutTimer;
        private int _lastDriftDirectionSign;

        public DriftState State { get; private set; } = DriftState.Idle;
        public float CurrentDriftScore { get; private set; }
        public float TotalDriftScore { get; private set; }
        public float BestDriftScore { get; private set; }
        public float LastBankedScore { get; private set; }
        public float ComboMultiplier { get; private set; } = 1.0f;
        public float ActiveDriftDuration { get; private set; }
        public int DriftEntryCount { get; private set; }
        public int ComboIncreaseCount { get; private set; }

        public float EffectiveMinSpeedKmh => overrideCarStatsThresholds ? customMinSpeedKmh : _car.Stats.minimumDriftSpeed;
        public float EffectiveMinDriftAngle => overrideCarStatsThresholds ? customMinDriftAngle : _car.Stats.driftAngleThreshold;

        private void Awake()
        {
            _car = GetComponent<CarController>();
        }

        private void Update()
        {
            if (_car == null)
                return;

            CarStats s = _car.Stats;
            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            float speedKmh = _car.CurrentSpeedKmh;
            float absAngle = _car.AbsSlipAngleDegrees;
            float minSpeed = EffectiveMinSpeedKmh;
            float minAngle = EffectiveMinDriftAngle;

            bool movingForwardFastEnough = _car.AreRearWheelsGrounded &&
                                           speedKmh >= minSpeed &&
                                           _car.ForwardSpeedMs > 1.5f;

            bool isSpinningOut = _car.AreRearWheelsGrounded &&
                                 speedKmh >= minSpeed * 0.7f &&
                                 absAngle > s.maxControlledDriftAngle;

            bool isControlledDrift = movingForwardFastEnough &&
                                     absAngle >= minAngle &&
                                     absAngle <= s.maxControlledDriftAngle;

            if (isSpinningOut)
            {
                _spinoutTimer += dt;
                if (_spinoutTimer > 0.35f)
                {
                    FailActiveDrift();
                    State = DriftState.Spinout;
                }
                return;
            }

            _spinoutTimer = 0f;

            if (isControlledDrift)
            {
                int currentSign = _car.SlipAngleDegrees >= 0f ? 1 : -1;
                DriftState prevState = State;

                if (prevState == DriftState.Idle || prevState == DriftState.Spinout)
                {
                    DriftEntryCount++;
                    OnDriftEntered?.Invoke();
                }
                else if (prevState == DriftState.ComboGrace && _lastDriftDirectionSign != 0 && currentSign != _lastDriftDirectionSign)
                {
                    // Opposite-direction S-drift transition bonus!
                    float prevCombo = ComboMultiplier;
                    ComboMultiplier = Mathf.Min(s.maxComboMultiplier, ComboMultiplier + 0.5f);
                    _comboStepProgressTimer = 0f;
                    if (ComboMultiplier > prevCombo + 0.01f)
                    {
                        ComboIncreaseCount++;
                        OnDriftComboIncreased?.Invoke(ComboMultiplier, true);
                    }
                }

                _lastDriftDirectionSign = currentSign;
                State = DriftState.Drifting;
                _graceTimer = s.comboGraceDuration;
                ActiveDriftDuration += dt;
                _comboStepProgressTimer += dt;

                if (_comboStepProgressTimer >= s.comboStepDuration)
                {
                    _comboStepProgressTimer -= s.comboStepDuration;
                    float prevCombo = ComboMultiplier;
                    ComboMultiplier = Mathf.Min(s.maxComboMultiplier, ComboMultiplier + 0.5f);
                    if (ComboMultiplier > prevCombo + 0.01f)
                    {
                        ComboIncreaseCount++;
                        OnDriftComboIncreased?.Invoke(ComboMultiplier, false);
                    }
                }

                float angleFactor = Mathf.Lerp(0.45f, 1.65f, Mathf.InverseLerp(minAngle, 58f, absAngle));
                float speedFactor = Mathf.Clamp(speedKmh / 55f, 0.55f, 1.80f);
                float durationFactor = 1.0f + Mathf.Min(ActiveDriftDuration * 0.14f, 1.0f);

                float pointsEarned = s.driftScoreMultiplier * angleFactor * speedFactor * durationFactor * ComboMultiplier * dt;
                CurrentDriftScore += pointsEarned;
            }
            else if (State == DriftState.Drifting || State == DriftState.ComboGrace)
            {
                State = DriftState.ComboGrace;
                _graceTimer -= dt;

                if (_graceTimer <= 0f)
                {
                    BankActiveDrift();
                }
            }
            else
            {
                State = DriftState.Idle;
            }
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (CurrentDriftScore <= 0f)
                return;

            if (collision.contactCount > 0 && collision.GetContact(0).normal.y > 0.65f)
                return;

            if (collision.relativeVelocity.magnitude >= crashCancelImpactSpeed)
            {
                FailActiveDrift();
            }
        }

        public void BankActiveDrift()
        {
            float banked = 0f;
            if (CurrentDriftScore > 0f)
            {
                banked = Mathf.Round(CurrentDriftScore);
                TotalDriftScore += banked;
                LastBankedScore = banked;
                if (banked > BestDriftScore)
                    BestDriftScore = banked;
            }

            ResetActiveChain();
            if (banked > 0f)
                OnDriftExited?.Invoke(banked, true);
        }

        public void FailActiveDrift()
        {
            float lostScore = Mathf.Round(CurrentDriftScore);
            ResetActiveChain();
            if (lostScore >= 5f)
                OnDriftExited?.Invoke(lostScore, false);
        }

        public void ResetAllScores()
        {
            TotalDriftScore = 0f;
            BestDriftScore = 0f;
            LastBankedScore = 0f;
            DriftEntryCount = 0;
            ComboIncreaseCount = 0;
            ResetActiveChain();
        }

        private void ResetActiveChain()
        {
            CurrentDriftScore = 0f;
            ComboMultiplier = 1.0f;
            ActiveDriftDuration = 0f;
            _comboStepProgressTimer = 0f;
            _graceTimer = 0f;
            _spinoutTimer = 0f;
            _lastDriftDirectionSign = 0;
            State = DriftState.Idle;
        }
    }
}
