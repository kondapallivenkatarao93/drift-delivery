using System;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DriftDelivery
{
    public enum SoloGameState
    {
        Uninitialized = 0,
        Playing = 1,
        Paused = 2,
        MainMenuOverlay = 3
    }

    /// <summary>
    /// Lightweight collision relay dynamically attached to vehicle roots so hard wall impacts
    /// can be reported to DeliveryScoring without modifying or coupling CarController.cs.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class VehicleWallImpactRelay : MonoBehaviour
    {
        public event Action<CarController, float> OnWallImpact;

        private CarController _car;

        private void Awake()
        {
            _car = GetComponent<CarController>();
        }

        private void OnCollisionEnter(Collision collision)
        {
            if (collision == null || collision.contactCount == 0)
                return;

            // Ignore ground / curb surface contacts with upward normals
            if (collision.GetContact(0).normal.y > 0.65f)
                return;

            float speed = collision.relativeVelocity.magnitude;
            if (speed >= 2.5f)
            {
                OnWallImpact?.Invoke(_car, speed);
            }
        }
    }

    /// <summary>
    /// Cross-scene solo launch options allowing MainMenu.unity (or in-scene menu) to select a vehicle variant.
    /// </summary>
    public static class SoloSessionConfig
    {
        public static int SelectedVehicleVariantIndex = 0;
        public static bool HasExplicitSelection = false;
    }

    /// <summary>
    /// Central orchestrator for Phase 4 solo parcel delivery gameplay.
    /// Completely independent of UI; communicates with HUD, menus, and feedback via clean C# events.
    /// Supports unlimited consecutive deliveries, vehicle variant switching, pause/resume/restart/main-menu,
    /// and persistent career saving.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryGameManager : MonoBehaviour
    {
        [Header("Configuration & Subsystems")]
        [SerializeField] private DeliverySettings settings;
        [SerializeField] private ParcelSpawner parcelSpawner;
        [SerializeField] private DeliveryRouteManager routeManager;
        [SerializeField] private DeliveryScoring scoring;
        [SerializeField] private DeliveryTimer timer;
        [SerializeField] private WaypointArrow waypointArrow;
        [SerializeField] private DeliveryEffects effects;

        [Header("Vehicle References")]
        [SerializeField] private VehicleVariantSwitcher variantSwitcher;
        [SerializeField] private CarController defaultVehicle;

        [Header("Solo Mode Flow")]
        [SerializeField] private bool autoStartOnAwake = true;
        [SerializeField] private string mainMenuSceneName = "MainMenu";
        [SerializeField] private string saveKey = DeliverySaveSystem.DefaultSaveKey;

        public event Action<SoloGameState> OnGameStateChanged;
        public event Action<CarController> OnActiveVehicleChanged;
        public event Action<DeliveryObjective> OnObjectiveChanged;
        public event Action<DeliveryObjective, int> OnParcelCollected; // (objective, pickupPoints)
        public event Action<DeliveryScoreBreakdown> OnDeliveryCompleted;
        public event Action<DeliveryObjective, int> OnDeliveryFailed;  // (objective, penaltyPoints)
        public event Action<string, Color, float> OnNotificationBanner;
        public event Action<int, Vector3, string> OnScorePopup;        // (points, worldPos, label)
        public event Action<DeliverySaveData> OnCareerSaveUpdated;

        private static readonly Color GoldBannerColor = new Color(1.00f, 0.82f, 0.20f, 1f);
        private static readonly Color CyanBannerColor = new Color(0.30f, 0.90f, 1.00f, 1f);
        private static readonly Color EmeraldBannerColor = new Color(0.22f, 0.95f, 0.56f, 1f);
        private static readonly Color RedBannerColor = new Color(0.98f, 0.32f, 0.30f, 1f);

        private CarController _activeVehicle;
        private DriftScorer _activeDriftScorer;
        private DeliveryPoint _lastCompletedOrFailedPoint;
        private int _contractSequence;
        private float _nextObjectiveCountdown = -1f;
        private bool _subsystemsWired;

        public SoloGameState GameState { get; private set; } = SoloGameState.Uninitialized;
        public DeliverySettings Settings => settings;
        public ParcelSpawner Spawner => parcelSpawner;
        public DeliveryRouteManager RouteManager => routeManager;
        public DeliveryScoring Scoring => scoring;
        public DeliveryTimer Timer => timer;
        public WaypointArrow Arrow => waypointArrow;
        public DeliveryEffects Effects => effects;

        public CarController ActiveVehicle => _activeVehicle;
        public DriftScorer ActiveDriftScorer => _activeDriftScorer;
        public DeliveryObjective CurrentObjective { get; private set; }
        public DeliverySaveData CareerSave { get; private set; }
        public bool IsPaused => GameState == SoloGameState.Paused;
        public bool IsCarryingParcel => CurrentObjective != null && CurrentObjective.Stage == ObjectiveStage.DeliverParcel;

        private void Awake()
        {
            Time.timeScale = 1f;
            if (settings == null)
                settings = ScriptableObject.CreateInstance<DeliverySettings>();

            AutoResolveSubsystems();
            CareerSave = DeliverySaveSystem.Load(saveKey);
        }

        private void Start()
        {
            WireSubsystems();

            if (SoloSessionConfig.HasExplicitSelection && variantSwitcher != null)
            {
                variantSwitcher.SwitchToVariant(SoloSessionConfig.SelectedVehicleVariantIndex, false);
            }

            BindActiveVehicle(ResolveCurrentActiveCar(), true);

            if (autoStartOnAwake)
            {
                StartSoloSession(false);
            }
        }

        private void OnDestroy()
        {
            if (Time.timeScale == 0f)
                Time.timeScale = 1f;

            UnwireSubsystems();
            UnbindActiveVehicleEvents(_activeVehicle);
        }

        private void Update()
        {
            // Seamless detection if user swaps cars via V key (VehicleVariantSwitcher)
            if (variantSwitcher != null && variantSwitcher.ActiveCar != null && variantSwitcher.ActiveCar != _activeVehicle)
            {
                BindActiveVehicle(variantSwitcher.ActiveCar, false);
            }

            if (GameState != SoloGameState.Playing)
                return;

            if (CurrentObjective != null && CurrentObjective.ActiveTargetPoint != null && _activeVehicle != null && routeManager != null)
            {
                routeManager.UpdateRouteTelemetry(_activeVehicle.transform.position, CurrentObjective.ActiveTargetPosition, false);
            }
            else if ((CurrentObjective == null || CurrentObjective.Stage == ObjectiveStage.Completed || CurrentObjective.Stage == ObjectiveStage.Failed) && _nextObjectiveCountdown < 0f)
            {
                ScheduleNextPickupContract();
            }

            if (_nextObjectiveCountdown >= 0f)
            {
                _nextObjectiveCountdown -= Time.deltaTime;
                if (_nextObjectiveCountdown < 0f)
                {
                    BeginNextPickupContract(true);
                }
            }
        }

        public void StartSoloSession(bool resetVehiclePose = true)
        {
            Time.timeScale = 1f;
            AudioListener.pause = false;
            _nextObjectiveCountdown = -1f;
            _contractSequence = 0;
            _lastCompletedOrFailedPoint = null;
            CurrentObjective = null;

            DisarmAllDeliveryPoints();
            if (parcelSpawner != null)
                parcelSpawner.ClearActiveParcelAndPickup();
            if (timer != null)
                timer.StopTimer();
            if (routeManager != null)
            {
                routeManager.EnableRoadGridPath = settings.enableOptionalRoadPathCalculation;
                routeManager.ResetHistory();
            }
            if (scoring != null)
                scoring.ResetSessionScores();

            CarController car = ResolveCurrentActiveCar();
            BindActiveVehicle(car, true);

            if (resetVehiclePose && _activeVehicle != null)
            {
                VehicleReset vr = _activeVehicle.GetComponent<VehicleReset>();
                if (vr != null)
                    vr.ResetVehicle();
            }

            if (_activeVehicle != null && _activeVehicle.Input != null)
                _activeVehicle.Input.enabled = true;

            SetState(SoloGameState.Playing);
            BeginNextPickupContract(false);
        }

        public void PauseGame()
        {
            if (GameState != SoloGameState.Playing)
                return;

            if (timer != null)
                timer.SetPaused(true);

            Time.timeScale = 0f;
            SetState(SoloGameState.Paused);
        }

        public void ResumeGame()
        {
            if (GameState != SoloGameState.Paused)
                return;

            Time.timeScale = 1f;
            if (timer != null)
                timer.SetPaused(false);

            if (_activeVehicle != null && _activeVehicle.Input != null)
                _activeVehicle.Input.enabled = true;

            SetState(SoloGameState.Playing);
        }

        public void TogglePause()
        {
            if (GameState == SoloGameState.Paused)
                ResumeGame();
            else if (GameState == SoloGameState.Playing)
                PauseGame();
        }

        public void RestartSoloSession()
        {
            Time.timeScale = 1f;
            StartSoloSession(true);
        }

        public void ReturnToMainMenu()
        {
            Time.timeScale = 1f;
            if (timer != null)
                timer.StopTimer();

            if (!string.IsNullOrEmpty(mainMenuSceneName) && Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
            {
                SceneManager.LoadScene(mainMenuSceneName);
                return;
            }

            // Graceful in-scene Main Menu fallback if MainMenu.unity is not loaded in build settings
            DisarmAllDeliveryPoints();
            if (parcelSpawner != null)
                parcelSpawner.ClearActiveParcelAndPickup();
            if (waypointArrow != null)
                waypointArrow.ClearTarget();
            if (_activeVehicle != null && _activeVehicle.Input != null)
                _activeVehicle.Input.enabled = false;

            SetState(SoloGameState.MainMenuOverlay);
        }

        public void SelectVehicleVariant(int variantIndex)
        {
            SoloSessionConfig.SelectedVehicleVariantIndex = Mathf.Max(0, variantIndex);
            SoloSessionConfig.HasExplicitSelection = true;

            if (variantSwitcher != null)
            {
                variantSwitcher.SwitchToVariant(SoloSessionConfig.SelectedVehicleVariantIndex, GameState == SoloGameState.Playing);
                if (variantSwitcher.ActiveCar != null)
                    BindActiveVehicle(variantSwitcher.ActiveCar, false);
            }
        }

        public void ReloadCareerSave(string customSaveKey = null)
        {
            if (!string.IsNullOrEmpty(customSaveKey))
                saveKey = customSaveKey;

            CareerSave = DeliverySaveSystem.Load(saveKey);
            OnCareerSaveUpdated?.Invoke(CareerSave);
        }

        private void BeginNextPickupContract(bool announceNewParcelBanner)
        {
            if (routeManager == null || parcelSpawner == null)
                return;

            DisarmAllDeliveryPoints();

            Vector3 carPos = _activeVehicle != null ? _activeVehicle.transform.position : Vector3.zero;
            DeliveryPoint pickupPt = routeManager.SelectNextPickupPoint(carPos, _lastCompletedOrFailedPoint);
            if (pickupPt == null)
                return;

            _contractSequence++;
            CurrentObjective = new DeliveryObjective(_contractSequence, pickupPt);
            parcelSpawner.SpawnParcelAtPoint(pickupPt);

            routeManager.UpdateRouteTelemetry(carPos, pickupPt.InteractionPosition, true);
            if (waypointArrow != null)
                waypointArrow.SetObjective(CurrentObjective, _contractSequence == 1);

            OnObjectiveChanged?.Invoke(CurrentObjective);

            if (announceNewParcelBanner)
            {
                OnNotificationBanner?.Invoke("NEW PARCEL AVAILABLE!", CyanBannerColor, 1.45f);
            }
        }

        private void HandleParcelCollectedFromSpawner(DeliveryPoint pickupPoint, CarController collectingCar, Parcel parcel)
        {
            if (GameState != SoloGameState.Playing || CurrentObjective == null || CurrentObjective.Stage != ObjectiveStage.GoToPickup)
                return;

            DeliveryPoint destination = routeManager.SelectDestinationPoint(pickupPoint);
            if (destination == null)
                return;

            Vector3 originPos = collectingCar != null ? collectingCar.transform.position : pickupPoint.InteractionPosition;
            float routeDistance = routeManager.UpdateRouteTelemetry(originPos, destination.InteractionPosition, true);
            float timeLimit = settings.CalculateTimeLimit(routeDistance);

            if (!CurrentObjective.TryBeginDelivery(destination, timeLimit, routeDistance, Time.time))
                return;

            int pickupAward = scoring != null ? scoring.AwardParcelPickup() : settings.parcelPickupPoints;

            destination.SetDestinationActive(true, CanVehicleCompleteDelivery);

            if (timer != null)
                timer.StartTimer(timeLimit, settings.lowTimeWarningThreshold);

            if (waypointArrow != null)
                waypointArrow.SetObjective(CurrentObjective, false);

            if (effects != null)
            {
                effects.PlayPickupFeedback(pickupPoint.InteractionPosition);
                effects.PlayZoneActivatedFeedback(destination.InteractionPosition);
            }

            OnParcelCollected?.Invoke(CurrentObjective, pickupAward);
            OnObjectiveChanged?.Invoke(CurrentObjective);
            OnScorePopup?.Invoke(pickupAward, pickupPoint.InteractionPosition + Vector3.up * 1.4f, "PICKUP");
            OnNotificationBanner?.Invoke("PARCEL COLLECTED!", GoldBannerColor, 0.90f);
            OnNotificationBanner?.Invoke("DELIVERY STARTED!", CyanBannerColor, 1.15f);
        }

        private void HandleVehicleEnteredDestination(DeliveryPoint point, CarController car)
        {
            if (GameState != SoloGameState.Playing || CurrentObjective == null || CurrentObjective.Stage != ObjectiveStage.DeliverParcel)
                return;
            if (point != CurrentObjective.DestinationPoint)
                return;

            float remainingSec = timer != null ? timer.RemainingSeconds : 0f;
            float elapsedSec = timer != null ? timer.ElapsedSeconds : Mathf.Max(0.1f, Time.time - CurrentObjective.PickupTimestamp);

            if (timer != null)
                timer.StopTimer();

            int combinedBefore = scoring != null ? scoring.CombinedScore : 0;
            DeliveryScoreBreakdown breakdown = scoring.CompleteDeliveryAndBankOnce(CurrentObjective, remainingSec, elapsedSec);
            if (breakdown.contractNumber == 0)
                return;

            int combinedAfter = scoring.CombinedScore;
            int netCareerDelta = Mathf.Max(breakdown.totalDeliveryAward, combinedAfter - combinedBefore);

            if (parcelSpawner != null)
                parcelSpawner.ClearActiveParcelAndPickup();

            if (waypointArrow != null)
                waypointArrow.ClearTarget();

            _lastCompletedOrFailedPoint = point;

            if (effects != null)
                effects.PlayDeliveryCompleteFeedback(point.InteractionPosition, breakdown.grade == DeliveryGrade.Gold);

            CareerSave = DeliverySaveSystem.RecordDelivery(
                breakdown.totalDeliveryAward,
                netCareerDelta,
                breakdown.completionTimeSeconds,
                saveKey
            );
            OnCareerSaveUpdated?.Invoke(CareerSave);

            OnDeliveryCompleted?.Invoke(breakdown);
            OnScorePopup?.Invoke(
                breakdown.totalDeliveryAward,
                point.InteractionPosition + Vector3.up * 1.6f,
                breakdown.grade.ToString().ToUpperInvariant() + " DELIVERY"
            );

            if (breakdown.isPerfectDelivery)
            {
                OnNotificationBanner?.Invoke("PERFECT DELIVERY!  +" + breakdown.totalDeliveryAward, GoldBannerColor, 2.1f);
            }
            else
            {
                OnNotificationBanner?.Invoke(
                    "DELIVERY COMPLETE! (" + breakdown.grade.ToString().ToUpperInvariant() + ")  +" + breakdown.totalDeliveryAward,
                    EmeraldBannerColor,
                    1.9f
                );
            }

            ScheduleNextPickupContract();
        }

        private void HandleTimerExpired()
        {
            if (GameState != SoloGameState.Playing || CurrentObjective == null || CurrentObjective.Stage != ObjectiveStage.DeliverParcel)
                return;

            DeliveryPoint failedDestination = CurrentObjective.DestinationPoint;
            int penalty = scoring != null ? scoring.ApplyTimeExpiredFailure(CurrentObjective) : 0;

            DisarmAllDeliveryPoints();
            if (parcelSpawner != null)
                parcelSpawner.ClearActiveParcelAndPickup();
            if (waypointArrow != null)
                waypointArrow.ClearTarget();

            _lastCompletedOrFailedPoint = failedDestination;

            if (effects != null)
                effects.PlayDeliveryFailedFeedback();

            OnDeliveryFailed?.Invoke(CurrentObjective, penalty);
            string penaltyMsg = penalty > 0 ? ("TIME UP!  -" + penalty + " PTS") : "TIME UP!  DELIVERY FAILED";
            OnNotificationBanner?.Invoke(penaltyMsg, RedBannerColor, 1.85f);

            // Never freeze the game after a failed delivery — automatically queue the next pickup!
            ScheduleNextPickupContract();
        }

        private void ScheduleNextPickupContract()
        {
            if (settings.nextObjectiveDelaySeconds <= 0.01f)
            {
                BeginNextPickupContract(true);
            }
            else
            {
                _nextObjectiveCountdown = settings.nextObjectiveDelaySeconds;
            }
        }

        private bool IsActivePlayerVehicle(CarController candidate)
        {
            if (candidate == null || GameState != SoloGameState.Playing)
                return false;

            return candidate == _activeVehicle;
        }

        private bool CanVehicleCompleteDelivery(CarController candidate)
        {
            return IsActivePlayerVehicle(candidate) &&
                   CurrentObjective != null &&
                   CurrentObjective.Stage == ObjectiveStage.DeliverParcel &&
                   parcelSpawner != null &&
                   parcelSpawner.IsParcelAttachedToVehicle;
        }

        private CarController ResolveCurrentActiveCar()
        {
            if (variantSwitcher != null && variantSwitcher.ActiveCar != null)
                return variantSwitcher.ActiveCar;
            if (defaultVehicle != null)
                return defaultVehicle;
            return FindAnyObjectByType<CarController>();
        }

        private void BindActiveVehicle(CarController newCar, bool snapWaypointArrow)
        {
            if (newCar == null)
                return;

            if (_activeVehicle != null && _activeVehicle != newCar)
            {
                UnbindActiveVehicleEvents(_activeVehicle);
            }

            _activeVehicle = newCar;
            _activeDriftScorer = newCar.GetComponent<DriftScorer>();

            if (_activeVehicle.Input != null)
            {
                _activeVehicle.Input.OnPauseRequested -= TogglePause;
                _activeVehicle.Input.OnPauseRequested += TogglePause;
            }

            VehicleWallImpactRelay relay = _activeVehicle.GetComponent<VehicleWallImpactRelay>();
            if (relay == null)
                relay = _activeVehicle.gameObject.AddComponent<VehicleWallImpactRelay>();
            relay.OnWallImpact -= HandleVehicleWallImpact;
            relay.OnWallImpact += HandleVehicleWallImpact;

            if (scoring != null)
                scoring.BindDriftScorer(_activeDriftScorer);

            if (waypointArrow != null)
                waypointArrow.SetTrackedVehicle(_activeVehicle, snapWaypointArrow);

            if (parcelSpawner != null && parcelSpawner.IsParcelAttachedToVehicle)
                parcelSpawner.TransferAttachedParcelToVehicle(_activeVehicle);

            OnActiveVehicleChanged?.Invoke(_activeVehicle);
        }

        private void UnbindActiveVehicleEvents(CarController car)
        {
            if (car == null)
                return;

            if (car.Input != null)
                car.Input.OnPauseRequested -= TogglePause;

            VehicleWallImpactRelay relay = car.GetComponent<VehicleWallImpactRelay>();
            if (relay != null)
                relay.OnWallImpact -= HandleVehicleWallImpact;
        }

        private void HandleVehicleWallImpact(CarController car, float impactSpeedMs)
        {
            if (car != _activeVehicle || GameState != SoloGameState.Playing)
                return;

            if (scoring != null)
                scoring.RegisterHardWallCollision(impactSpeedMs);
        }

        private void DisarmAllDeliveryPoints()
        {
            if (routeManager == null)
                return;

            var pts = routeManager.DeliveryPoints;
            for (int i = 0; i < pts.Count; i++)
            {
                if (pts[i] != null)
                    pts[i].SetDestinationActive(false, null);
            }
        }

        private void AutoResolveSubsystems()
        {
            if (parcelSpawner == null)
                parcelSpawner = GetComponentInChildren<ParcelSpawner>(true);
            if (routeManager == null)
                routeManager = GetComponentInChildren<DeliveryRouteManager>(true);
            if (scoring == null)
                scoring = GetComponentInChildren<DeliveryScoring>(true);
            if (timer == null)
                timer = GetComponentInChildren<DeliveryTimer>(true);
            if (effects == null)
                effects = GetComponentInChildren<DeliveryEffects>(true);
            if (waypointArrow == null)
                waypointArrow = FindAnyObjectByType<WaypointArrow>();
            if (variantSwitcher == null)
                variantSwitcher = FindAnyObjectByType<VehicleVariantSwitcher>();
        }

        private void WireSubsystems()
        {
            if (_subsystemsWired)
                return;

            AutoResolveSubsystems();

            if (scoring != null)
                scoring.Initialize(settings);

            if (parcelSpawner != null)
            {
                parcelSpawner.Initialize(IsActivePlayerVehicle);
                parcelSpawner.OnParcelCollected += HandleParcelCollectedFromSpawner;
            }

            if (routeManager != null)
            {
                routeManager.AutoDiscoverPointsIfEmpty();
                var pts = routeManager.DeliveryPoints;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (pts[i] != null)
                    {
                        pts[i].OnVehicleEnteredDestination -= HandleVehicleEnteredDestination;
                        pts[i].OnVehicleEnteredDestination += HandleVehicleEnteredDestination;
                    }
                }
            }

            if (timer != null)
            {
                timer.OnTimerExpired += HandleTimerExpired;
                timer.OnLowTimeSecondTick += HandleLowTimeTick;
            }

            _subsystemsWired = true;
        }

        private void UnwireSubsystems()
        {
            if (!_subsystemsWired)
                return;

            if (parcelSpawner != null)
                parcelSpawner.OnParcelCollected -= HandleParcelCollectedFromSpawner;

            if (routeManager != null)
            {
                var pts = routeManager.DeliveryPoints;
                for (int i = 0; i < pts.Count; i++)
                {
                    if (pts[i] != null)
                        pts[i].OnVehicleEnteredDestination -= HandleVehicleEnteredDestination;
                }
            }

            if (timer != null)
            {
                timer.OnTimerExpired -= HandleTimerExpired;
                timer.OnLowTimeSecondTick -= HandleLowTimeTick;
            }

            _subsystemsWired = false;
        }

        private void HandleLowTimeTick(int wholeSecondRemaining)
        {
            if (GameState == SoloGameState.Playing && effects != null)
                effects.PlayTimerWarningTick(wholeSecondRemaining);
        }

        private void SetState(SoloGameState newState)
        {
            if (GameState == newState)
                return;

            GameState = newState;
            OnGameStateChanged?.Invoke(newState);
        }
    }
}
