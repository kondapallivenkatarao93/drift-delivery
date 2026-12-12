using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative match timer using Fusion TickTimers (3s pre-start countdown + 180s match duration).
    /// Never relies on client clocks to evaluate expiration or winner determination.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkMatchTimer : NetworkBehaviour
    {
        public const float DefaultMatchDurationSeconds = 180f;
        public const float DefaultPreStartCountdownSeconds = 3f;

        [Networked] public TickTimer PreStartTimer { get; set; }
        [Networked] public TickTimer MatchTimer { get; set; }
        [Networked] public float ConfiguredMatchDuration { get; set; } = DefaultMatchDurationSeconds;
        [Networked] public float MatchElapsedAtFinish { get; set; }

        public float RemainingPreStartSeconds
        {
            get
            {
                if (Runner == null || !PreStartTimer.IsRunning)
                    return 0f;
                return Mathf.Max(0f, PreStartTimer.RemainingTime(Runner) ?? 0f);
            }
        }

        public float RemainingMatchSeconds
        {
            get
            {
                if (Runner == null)
                    return ConfiguredMatchDuration;
                if (!MatchTimer.IsRunning)
                    return 0f;
                return Mathf.Max(0f, MatchTimer.RemainingTime(Runner) ?? 0f);
            }
        }

        public float ElapsedMatchSeconds
        {
            get
            {
                if (MatchElapsedAtFinish > 0.01f)
                    return MatchElapsedAtFinish;
                if (Runner == null || !MatchTimer.IsRunning)
                    return 0f;
                return Mathf.Clamp(ConfiguredMatchDuration - RemainingMatchSeconds, 0f, ConfiguredMatchDuration);
            }
        }

        public void HostStartPreMatchCountdown(float preStartSeconds = DefaultPreStartCountdownSeconds)
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            MatchElapsedAtFinish = 0f;
            MatchTimer = TickTimer.None;
            PreStartTimer = TickTimer.CreateFromSeconds(Runner, Mathf.Max(0.5f, preStartSeconds));
        }

        public void HostStartMatchClock(float durationSeconds = DefaultMatchDurationSeconds)
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            ConfiguredMatchDuration = Mathf.Max(5f, durationSeconds);
            MatchElapsedAtFinish = 0f;
            PreStartTimer = TickTimer.None;
            MatchTimer = TickTimer.CreateFromSeconds(Runner, ConfiguredMatchDuration);
        }

        /// <summary>
        /// Test/debug helper strictly guarded by Host StateAuthority.
        /// </summary>
        public void HostOverrideRemainingMatchSeconds(float secondsRemaining)
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            float clamped = Mathf.Clamp(secondsRemaining, 0.02f, ConfiguredMatchDuration);
            MatchTimer = TickTimer.CreateFromSeconds(Runner, clamped);
        }

        public void HostStopAndFreezeElapsed()
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            if (MatchTimer.IsRunning)
            {
                float rem = MatchTimer.RemainingTime(Runner) ?? 0f;
                MatchElapsedAtFinish = Mathf.Clamp(ConfiguredMatchDuration - rem, 0.1f, ConfiguredMatchDuration);
            }
            else if (MatchElapsedAtFinish <= 0.01f)
            {
                MatchElapsedAtFinish = ConfiguredMatchDuration;
            }

            PreStartTimer = TickTimer.None;
            MatchTimer = TickTimer.None;
        }

        public bool HostHasPreStartExpired()
        {
            return Object.HasStateAuthority && Runner != null && PreStartTimer.Expired(Runner);
        }

        public bool HostHasMatchTimeExpired()
        {
            return Object.HasStateAuthority && Runner != null && MatchTimer.Expired(Runner);
        }
    }
}
