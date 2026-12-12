using System;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Configurable countdown timer for active parcel deliveries.
    /// Independent of UI; runs only while carrying a parcel in active gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryTimer : MonoBehaviour
    {
        public event Action<float, float> OnTimerUpdated; // (remainingSeconds, totalDurationSeconds)
        public event Action<int> OnLowTimeSecondTick;     // integer remaining second when <= warning threshold
        public event Action OnTimerExpired;

        private float _lowTimeWarningThreshold = 8f;
        private int _lastWarnedWholeSecond = -1;

        public bool IsRunning { get; private set; }
        public bool IsPaused { get; private set; }
        public float TotalDurationSeconds { get; private set; }
        public float RemainingSeconds { get; private set; }
        public float ElapsedSeconds => Mathf.Max(0f, TotalDurationSeconds - RemainingSeconds);
        public float RemainingNormalized => TotalDurationSeconds > 0.001f ? Mathf.Clamp01(RemainingSeconds / TotalDurationSeconds) : 0f;
        public bool IsLowTime => IsRunning && RemainingSeconds <= _lowTimeWarningThreshold;

        public void StartTimer(float durationSeconds, float lowTimeThresholdSeconds = 8f)
        {
            TotalDurationSeconds = Mathf.Max(1f, durationSeconds);
            RemainingSeconds = TotalDurationSeconds;
            _lowTimeWarningThreshold = Mathf.Max(1f, lowTimeThresholdSeconds);
            _lastWarnedWholeSecond = -1;
            IsPaused = false;
            IsRunning = true;
            OnTimerUpdated?.Invoke(RemainingSeconds, TotalDurationSeconds);
        }

        public void StopTimer()
        {
            IsRunning = false;
            IsPaused = false;
            _lastWarnedWholeSecond = -1;
        }

        public void SetPaused(bool paused)
        {
            IsPaused = paused;
        }

        /// <summary>
        /// Test/debug helper to advance or set remaining time deterministically.
        /// </summary>
        public void ForceSetRemainingTime(float remainingSeconds)
        {
            if (!IsRunning)
                return;

            RemainingSeconds = Mathf.Clamp(remainingSeconds, 0f, TotalDurationSeconds);
            OnTimerUpdated?.Invoke(RemainingSeconds, TotalDurationSeconds);

            if (RemainingSeconds <= 0f)
            {
                IsRunning = false;
                OnTimerExpired?.Invoke();
            }
        }

        private void Update()
        {
            if (!IsRunning || IsPaused)
                return;

            float dt = Time.deltaTime;
            if (dt <= 0f)
                return;

            RemainingSeconds = Mathf.Max(0f, RemainingSeconds - dt);
            OnTimerUpdated?.Invoke(RemainingSeconds, TotalDurationSeconds);

            if (RemainingSeconds > 0f && RemainingSeconds <= _lowTimeWarningThreshold)
            {
                int wholeSec = Mathf.CeilToInt(RemainingSeconds);
                if (wholeSec != _lastWarnedWholeSecond)
                {
                    _lastWarnedWholeSecond = wholeSec;
                    OnLowTimeSecondTick?.Invoke(wholeSec);
                }
            }

            if (RemainingSeconds <= 0f)
            {
                IsRunning = false;
                OnTimerExpired?.Invoke();
            }
        }
    }
}
