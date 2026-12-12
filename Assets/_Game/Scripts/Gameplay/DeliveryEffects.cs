using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Pooled WebGL-friendly VFX & SFX controller for parcel pickups, delivery zone activations,
    /// delivery completions, time-expired failures, and countdown warning ticks.
    /// Zero runtime Instantiate/Destroy churn during gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryEffects : MonoBehaviour
    {
        [Header("Pooled Particle Systems")]
        [SerializeField] private ParticleSystem pickupBurstParticles;
        [SerializeField] private ParticleSystem zoneActivationParticles;
        [SerializeField] private ParticleSystem deliveryCompleteParticles;

        [Header("Audio Source & Clips")]
        [SerializeField] private AudioSource sfxAudioSource;
        [SerializeField] private AudioClip pickupClip;
        [SerializeField] private AudioClip deliverySuccessClip;
        [SerializeField] private AudioClip deliveryFailClip;
        [SerializeField] private AudioClip timerWarningClip;

        [Header("Volumes")]
        [SerializeField] [Range(0f, 1f)] private float pickupVolume = 0.72f;
        [SerializeField] [Range(0f, 1f)] private float successVolume = 0.82f;
        [SerializeField] [Range(0f, 1f)] private float failVolume = 0.70f;
        [SerializeField] [Range(0f, 1f)] private float warningVolume = 0.42f;

        public int PickupEffectsPlayedCount { get; private set; }
        public int DeliveryEffectsPlayedCount { get; private set; }
        public int FailureEffectsPlayedCount { get; private set; }

        private void Awake()
        {
            if (sfxAudioSource == null)
                sfxAudioSource = GetComponent<AudioSource>();
        }

        public void PlayPickupFeedback(Vector3 worldPos)
        {
            PickupEffectsPlayedCount++;
            TriggerPooledBurst(pickupBurstParticles, worldPos + Vector3.up * 0.75f);
            PlayOneShotSafe(pickupClip, pickupVolume, 1.0f);
        }

        public void PlayZoneActivatedFeedback(Vector3 worldPos)
        {
            TriggerPooledBurst(zoneActivationParticles, worldPos + Vector3.up * 0.25f);
        }

        public void PlayDeliveryCompleteFeedback(Vector3 worldPos, bool isGoldOrPerfect)
        {
            DeliveryEffectsPlayedCount++;
            TriggerPooledBurst(deliveryCompleteParticles, worldPos + Vector3.up * 0.9f);
            PlayOneShotSafe(deliverySuccessClip, successVolume, isGoldOrPerfect ? 1.06f : 1.0f);
        }

        public void PlayDeliveryFailedFeedback()
        {
            FailureEffectsPlayedCount++;
            PlayOneShotSafe(deliveryFailClip, failVolume, 1.0f);
        }

        public void PlayTimerWarningTick(int remainingSeconds)
        {
            float pitch = Mathf.Lerp(1.18f, 0.95f, Mathf.Clamp01((remainingSeconds - 1f) / 7f));
            PlayOneShotSafe(timerWarningClip, warningVolume, pitch);
        }

        public void PlayStealImpactFeedback(Vector3 worldPos)
        {
            // Reuse pooled burst systems for a bright impact spark without allocating new GameObjects
            TriggerPooledBurst(pickupBurstParticles != null ? pickupBurstParticles : deliveryCompleteParticles, worldPos + Vector3.up * 0.65f);
            if (GameAudioManager.EnsureInstance() != null)
                GameAudioManager.Instance.PlayParcelSteal();
        }

        private static void TriggerPooledBurst(ParticleSystem ps, Vector3 worldPos)
        {
            if (ps == null)
                return;

            ps.transform.position = worldPos;
            ps.gameObject.SetActive(true);
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            ps.Play(true);
        }

        private void PlayOneShotSafe(AudioClip clip, float volume, float pitch)
        {
            if (sfxAudioSource == null || clip == null)
                return;

            sfxAudioSource.pitch = pitch;
            sfxAudioSource.PlayOneShot(clip, volume * GameAudioManager.EffectiveSfxScale);
        }
    }
}
