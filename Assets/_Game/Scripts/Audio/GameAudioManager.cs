using UnityEngine;
using UnityEngine.SceneManagement;

namespace DriftDelivery
{
    /// <summary>
    /// Central WebGL-safe audio director managing background music transitions (MainMenu vs City/CarTest),
    /// UI interaction feedback, competitive match stings (steal, collision, victory, defeat, countdown),
    /// and Master / Music / SFX volume scaling with bounded simultaneous voices.
    /// </summary>
    [DisallowMultipleComponent]
    public class GameAudioManager : MonoBehaviour
    {
        public static GameAudioManager Instance { get; private set; }

        [Header("Audio Sources (2D Global)")]
        [SerializeField] private AudioSource musicSource;
        [SerializeField] private AudioSource uiSfxSource;
        [SerializeField] private AudioSource eventStingSource;

        [Header("Background Music Loops")]
        [SerializeField] private AudioClip mainMenuMusicClip;
        [SerializeField] private AudioClip gameplayMusicClip;
        [SerializeField] [Range(0f, 1f)] private float menuMusicBaseVolume = 0.48f;
        [SerializeField] [Range(0f, 1f)] private float gameplayMusicBaseVolume = 0.36f;

        [Header("UI & Match Event SFX Clips")]
        [SerializeField] private AudioClip uiHoverClip;
        [SerializeField] private AudioClip uiClickClip;
        [SerializeField] private AudioClip uiBackClip;
        [SerializeField] private AudioClip parcelStealClip;
        [SerializeField] private AudioClip carCollisionClip;
        [SerializeField] private AudioClip matchVictoryClip;
        [SerializeField] private AudioClip matchDefeatClip;
        [SerializeField] private AudioClip timerWarningClip;

        private float _lastHoverTime = -10f;
        private float _lastCollisionTime = -10f;
        private float _musicDuckMultiplier = 1f;
        private float _musicDuckTimer;

        public static float EffectiveSfxScale => GameSettingsManager.EffectiveSfxVolume;
        public AudioSource MusicAudioSource => musicSource;
        public bool IsMusicPlaying => musicSource != null && musicSource.isPlaying;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AutoBootstrap()
        {
            EnsureInstance();
        }

        public static GameAudioManager EnsureInstance()
        {
            if (Instance != null)
                return Instance;

            GameAudioManager existing = FindAnyObjectByType<GameAudioManager>();
            if (existing != null)
            {
                Instance = existing;
                return Instance;
            }

            GameObject prefab = Resources.Load<GameObject>("GameAudioRig");
            if (prefab != null)
            {
                GameObject spawned = Instantiate(prefab);
                spawned.name = "GameAudioRig";
                Instance = spawned.GetComponent<GameAudioManager>();
                return Instance;
            }

            GameObject fallback = new GameObject("GameAudioRig_Fallback");
            Instance = fallback.AddComponent<GameAudioManager>();
            return Instance;
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);
            EnsureAudioSourcesConfigured();

            GameSettingsManager.Load();
            GameSettingsManager.OnSettingsChanged += HandleSettingsChanged;
            SceneManager.activeSceneChanged += HandleActiveSceneChanged;
        }

        private void Start()
        {
            ApplyVolumesImmediate();
            SyncMusicForScene(SceneManager.GetActiveScene().name);
        }

        private void OnDestroy()
        {
            GameSettingsManager.OnSettingsChanged -= HandleSettingsChanged;
            SceneManager.activeSceneChanged -= HandleActiveSceneChanged;
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            if (_musicDuckTimer > 0f)
            {
                _musicDuckTimer = Mathf.Max(0f, _musicDuckTimer - Time.unscaledDeltaTime);
                float targetDuck = _musicDuckTimer > 0f ? 0.42f : 1f;
                _musicDuckMultiplier = Mathf.MoveTowards(_musicDuckMultiplier, targetDuck, Time.unscaledDeltaTime * 3.5f);
                UpdateMusicSourceVolume();
            }
            else if (_musicDuckMultiplier < 0.999f)
            {
                _musicDuckMultiplier = Mathf.MoveTowards(_musicDuckMultiplier, 1f, Time.unscaledDeltaTime * 2.2f);
                UpdateMusicSourceVolume();
            }
        }

        private void EnsureAudioSourcesConfigured()
        {
            if (musicSource == null)
            {
                GameObject mGo = new GameObject("MusicSource");
                mGo.transform.SetParent(transform, false);
                musicSource = mGo.AddComponent<AudioSource>();
            }
            musicSource.playOnAwake = false;
            musicSource.loop = true;
            musicSource.spatialBlend = 0f;
            musicSource.priority = 64;

            if (uiSfxSource == null)
            {
                GameObject uGo = new GameObject("UISfxSource");
                uGo.transform.SetParent(transform, false);
                uiSfxSource = uGo.AddComponent<AudioSource>();
            }
            uiSfxSource.playOnAwake = false;
            uiSfxSource.loop = false;
            uiSfxSource.spatialBlend = 0f;
            uiSfxSource.priority = 96;

            if (eventStingSource == null)
            {
                GameObject eGo = new GameObject("EventStingSource");
                eGo.transform.SetParent(transform, false);
                eventStingSource = eGo.AddComponent<AudioSource>();
            }
            eventStingSource.playOnAwake = false;
            eventStingSource.loop = false;
            eventStingSource.spatialBlend = 0f;
            eventStingSource.priority = 80;
        }

        private void HandleSettingsChanged()
        {
            ApplyVolumesImmediate();
        }

        private void HandleActiveSceneChanged(Scene prev, Scene next)
        {
            SyncMusicForScene(next.name);
        }

        public void ApplyVolumesImmediate()
        {
            AudioListener.volume = Mathf.Clamp01(GameSettingsManager.MasterVolume);
            UpdateMusicSourceVolume();
        }

        private void UpdateMusicSourceVolume()
        {
            if (musicSource == null)
                return;

            bool isMenu = musicSource.clip == mainMenuMusicClip && mainMenuMusicClip != null;
            float baseVol = isMenu ? menuMusicBaseVolume : gameplayMusicBaseVolume;
            bool paused = Time.timeScale < 0.05f && !isMenu;
            float pauseDuck = paused ? 0.52f : 1.0f;
            musicSource.mute = GameSettingsManager.MuteMusic;
            musicSource.volume = baseVol * GameSettingsManager.EffectiveMusicVolume * _musicDuckMultiplier * pauseDuck;
        }

        public void SyncMusicForScene(string sceneName)
        {
            if (musicSource == null)
                return;

            bool isMenuScene = string.Equals(sceneName, "MainMenu", System.StringComparison.OrdinalIgnoreCase);
            AudioClip desiredClip = isMenuScene ? mainMenuMusicClip : gameplayMusicClip;
            if (desiredClip == null)
                return;

            if (musicSource.clip != desiredClip)
            {
                musicSource.Stop();
                musicSource.clip = desiredClip;
            }

            UpdateMusicSourceVolume();
            if (!musicSource.isPlaying)
                musicSource.Play();
        }

        public void PlayUiHover()
        {
            float now = Time.unscaledTime;
            if (now - _lastHoverTime < 0.045f || uiHoverClip == null || uiSfxSource == null)
                return;

            _lastHoverTime = now;
            uiSfxSource.pitch = Random.Range(0.97f, 1.04f);
            uiSfxSource.PlayOneShot(uiHoverClip, 0.42f * EffectiveSfxScale);
        }

        public void PlayUiClick()
        {
            if (uiClickClip == null || uiSfxSource == null)
                return;

            uiSfxSource.pitch = Random.Range(0.98f, 1.03f);
            uiSfxSource.PlayOneShot(uiClickClip, 0.68f * EffectiveSfxScale);
        }

        public void PlayUiBack()
        {
            if (uiBackClip == null || uiSfxSource == null)
                return;

            uiSfxSource.pitch = 1.0f;
            uiSfxSource.PlayOneShot(uiBackClip, 0.60f * EffectiveSfxScale);
        }

        public void PlayParcelSteal()
        {
            if (parcelStealClip == null || eventStingSource == null)
                return;

            _musicDuckTimer = Mathf.Max(_musicDuckTimer, 0.55f);
            eventStingSource.pitch = Random.Range(0.98f, 1.04f);
            eventStingSource.PlayOneShot(parcelStealClip, 0.88f * EffectiveSfxScale);
        }

        public void PlayCarCollision(float impactSpeedMs)
        {
            float now = Time.unscaledTime;
            if (now - _lastCollisionTime < 0.16f || carCollisionClip == null || eventStingSource == null)
                return;

            float norm = Mathf.InverseLerp(2.4f, 16f, impactSpeedMs);
            if (norm <= 0.02f)
                return;

            _lastCollisionTime = now;
            eventStingSource.pitch = Mathf.Lerp(0.88f, 1.12f, norm);
            eventStingSource.PlayOneShot(carCollisionClip, Mathf.Lerp(0.22f, 0.78f, norm) * EffectiveSfxScale);
        }

        public void PlayMatchVictory()
        {
            if (matchVictoryClip == null || eventStingSource == null)
                return;

            _musicDuckTimer = Mathf.Max(_musicDuckTimer, 1.25f);
            eventStingSource.pitch = 1.0f;
            eventStingSource.PlayOneShot(matchVictoryClip, 0.86f * EffectiveSfxScale);
        }

        public void PlayMatchDefeat()
        {
            if (matchDefeatClip == null || eventStingSource == null)
                return;

            _musicDuckTimer = Mathf.Max(_musicDuckTimer, 0.95f);
            eventStingSource.pitch = 1.0f;
            eventStingSource.PlayOneShot(matchDefeatClip, 0.80f * EffectiveSfxScale);
        }

        public void PlayCountdownWarning(int remainingSeconds)
        {
            if (timerWarningClip == null || eventStingSource == null)
                return;

            eventStingSource.pitch = Mathf.Lerp(1.20f, 0.95f, Mathf.Clamp01((remainingSeconds - 1f) / 7f));
            eventStingSource.PlayOneShot(timerWarningClip, 0.52f * EffectiveSfxScale);
        }
    }
}
