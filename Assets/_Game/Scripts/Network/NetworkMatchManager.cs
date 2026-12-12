using System;
using System.Collections.Generic;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Central Host-authoritative 1v1 multiplayer match controller.
    /// Governs Lobby->Countdown->Playing->Finished/Rematch lifecycle, coordinates single authoritative parcel
    /// pickup/delivery across the 8 validated City.unity locations, updates both clients' WaypointArrow & VFX,
    /// and broadcasts prominent multiplayer event banners.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkMatchManager : NetworkBehaviour
    {
        public static NetworkMatchManager Instance { get; private set; }

        [Header("Subsystems & Prefabs")]
        [SerializeField] private NetworkScoreManager scoreManager;
        [SerializeField] private NetworkMatchTimer matchTimer;
        [SerializeField] private NetworkStealManager stealManager;
        [SerializeField] private NetworkPickupZone pickupZone;
        [SerializeField] private NetworkDeliveryZone deliveryZone;
        [SerializeField] private NetworkObject networkParcelPrefab;

        [Networked] public NetworkMatchPhase Phase { get; set; } = NetworkMatchPhase.Lobby;
        [Networked] public int CurrentContractId { get; set; }
        [Networked] public int ActivePickupPointIndex { get; set; } = -1;
        [Networked] public int ActiveDestinationPointIndex { get; set; } = -1;
        [Networked] public Vector3 CurrentObjectiveWorldPos { get; set; }
        [Networked] public NetworkString<_32> CurrentObjectiveLocationName { get; set; }
        [Networked] private NetworkBool RematchVoteSlot0 { get; set; }
        [Networked] private NetworkBool RematchVoteSlot1 { get; set; }

        public event Action<string, Color, float> OnMultiplayerBanner;
        public event Action OnMatchStateUpdated;

        private readonly List<DeliveryPoint> _cityDeliveryPoints = new List<DeliveryPoint>(12);
        private NetworkParcel _spawnedParcel;
        private WaypointArrow _localWaypointArrow;
        private DeliveryEffects _localEffects;
        private int _lastPickupIdx = -1;
        private int _lastDestIdx = -1;

        public IReadOnlyList<DeliveryPoint> CityDeliveryPoints => _cityDeliveryPoints;
        public NetworkScoreManager Scores => scoreManager;
        public NetworkMatchTimer Timer => matchTimer;
        public NetworkStealManager Steals => stealManager;
        public NetworkPickupZone Pickup => pickupZone;
        public NetworkDeliveryZone Delivery => deliveryZone;

        private void Awake()
        {
            if (scoreManager == null) scoreManager = GetComponent<NetworkScoreManager>();
            if (matchTimer == null) matchTimer = GetComponent<NetworkMatchTimer>();
            if (stealManager == null) stealManager = GetComponent<NetworkStealManager>();
            if (pickupZone == null) pickupZone = GetComponent<NetworkPickupZone>();
            if (deliveryZone == null) deliveryZone = GetComponent<NetworkDeliveryZone>();
        }

        public override void Spawned()
        {
            Instance = this;
            DontDestroyOnLoad(gameObject);
            DiscoverCityReferencesIfPresent();
            OnMatchStateUpdated?.Invoke();
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (Instance == this)
                Instance = null;
        }

        // =====================================================================
        // HOST LOBBY START & REMATCH CONTROLS
        // =====================================================================

        public bool CanHostStartMatch(bool allowSinglePlayerTest = false)
        {
            if (Runner == null || !Runner.IsServer || Phase != NetworkMatchPhase.Lobby || scoreManager == null)
                return false;

            if (allowSinglePlayerTest && Runner.GameMode == GameMode.Single)
                return true;

            return scoreManager.AreBothPlayersConnectedAndReady();
        }

        public bool HostRequestStartMatchFromLobby(bool allowSinglePlayerTest = false)
        {
            if (!CanHostStartMatch(allowSinglePlayerTest))
                return false;

            if (SceneManager.GetActiveScene().name == "City")
            {
                if (NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.Spawner != null)
                    NetworkSessionManager.Instance.Spawner.SpawnMatchVehiclesForAllPlayers(Runner);

                HostOnCitySceneReady();
                return true;
            }

            return NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.HostLoadCityMatchScene();
        }

        public void HostOnCitySceneReady()
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            DiscoverCityReferencesIfPresent();

            if (_spawnedParcel == null && networkParcelPrefab != null)
            {
                NetworkObject pObj = Runner.Spawn(networkParcelPrefab, Vector3.zero, Quaternion.identity, PlayerRef.None);
                _spawnedParcel = pObj.GetComponent<NetworkParcel>();
            }

            HostBeginCountdownForNewMatch();
        }

        private void HostBeginCountdownForNewMatch()
        {
            RematchVoteSlot0 = false;
            RematchVoteSlot1 = false;
            CurrentContractId = 0;
            _lastPickupIdx = -1;
            _lastDestIdx = -1;

            if (scoreManager != null)
                scoreManager.HostResetScoresForNewMatch();
            if (stealManager != null)
                stealManager.HostResetTimers();
            if (pickupZone != null)
                pickupZone.HostDisarm();
            if (deliveryZone != null)
            {
                deliveryZone.HostDisarmDestination();
                deliveryZone.ResetContractLockForRematch();
            }
            if (_spawnedParcel != null)
                _spawnedParcel.HostClearParcel();

            if (NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.Spawner != null)
                NetworkSessionManager.Instance.Spawner.ResetAllVehiclesToStartingGrid();

            Phase = NetworkMatchPhase.PreStartCountdown;
            if (matchTimer != null)
                matchTimer.HostStartPreMatchCountdown(NetworkMatchTimer.DefaultPreStartCountdownSeconds);

            RPC_BroadcastSceneReady();
        }

        public void RequestRematch()
        {
            if (Runner == null)
                return;

            RPC_RequestRematch(Runner.LocalPlayer);
        }

        [Rpc(RpcSources.All, RpcTargets.StateAuthority)]
        public void RPC_RequestRematch(PlayerRef requester)
        {
            if (Phase != NetworkMatchPhase.Finished)
                return;

            if (scoreManager != null && scoreManager.TryGetPlayerSlot(requester, out NetworkPlayerData slot))
            {
                if (slot.SlotIndex == 0) RematchVoteSlot0 = true;
                if (slot.SlotIndex == 1) RematchVoteSlot1 = true;
            }

            bool singleMode = Runner != null && Runner.GameMode == GameMode.Single;
            if (singleMode || (RematchVoteSlot0 && RematchVoteSlot1) || (Runner != null && requester == Runner.LocalPlayer && scoreManager != null && !scoreManager.GetSlot(1).IsConnected))
            {
                HostBeginCountdownForNewMatch();
            }
            else
            {
                RPC_BroadcastGeneralBanner("REMATCH REQUESTED! WAITING FOR OPPONENT...", new Color(0.32f, 0.88f, 1f, 1f), 1.6f);
            }
        }

        // =====================================================================
        // HOST AUTHORITATIVE SIMULATION LOOP
        // =====================================================================

        public override void FixedUpdateNetwork()
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            if (Phase == NetworkMatchPhase.PreStartCountdown)
            {
                if (matchTimer != null && matchTimer.HostHasPreStartExpired())
                {
                    Phase = NetworkMatchPhase.Playing;
                    matchTimer.HostStartMatchClock(NetworkMatchTimer.DefaultMatchDurationSeconds);
                    HostSpawnNextPickupContract();
                    RPC_BroadcastGeneralBanner("MATCH START!", new Color(0.22f, 0.96f, 0.56f, 1f), 1.6f);
                }
                return;
            }

            if (Phase != NetworkMatchPhase.Playing)
                return;

            // 1. Check 180-second authoritative match timeout
            if (matchTimer != null && matchTimer.HostHasMatchTimeExpired())
            {
                HostFinishMatchByTimeout();
                return;
            }

            if (_spawnedParcel == null)
                _spawnedParcel = NetworkParcel.Instance;

            // 2. Authoritative Pickup Validation
            if (pickupZone != null && _spawnedParcel != null && !_spawnedParcel.IsCarried)
            {
                if (pickupZone.HostTryValidatePickup(_spawnedParcel, out PlayerRef collector))
                {
                    if (_spawnedParcel.HostTryAssignCarrier(collector))
                    {
                        if (scoreManager != null)
                            scoreManager.HostAwardPickup(collector);
                        if (stealManager != null)
                            stealManager.HostApplyPostPickupProtection();

                        HostSelectAndArmDestinationForPickup();
                        RPC_BroadcastParcelCollected(collector, pickupZone.ZoneWorldPosition);
                    }
                }
            }

            // 3. Authoritative Delivery Validation
            if (deliveryZone != null && _spawnedParcel != null && _spawnedParcel.IsCarried)
            {
                if (deliveryZone.HostTryValidateDelivery(_spawnedParcel, out PlayerRef carrier))
                {
                    HostCompleteDeliveryForCarrier(carrier, deliveryZone.DestinationWorldPosition);
                }
            }
        }

        public override void Render()
        {
            UpdateLocalNavigationArrow();
        }

        private void HostSpawnNextPickupContract()
        {
            DiscoverCityReferencesIfPresent();
            if (_cityDeliveryPoints.Count == 0 || _spawnedParcel == null || pickupZone == null)
                return;

            int pickIdx = ChooseRandomPointExcluding(_lastDestIdx, _lastPickupIdx);
            _lastPickupIdx = pickIdx;

            DeliveryPoint pt = _cityDeliveryPoints[pickIdx];
            CurrentContractId++;
            ActivePickupPointIndex = pickIdx;
            ActiveDestinationPointIndex = -1;
            CurrentObjectiveWorldPos = pt.InteractionPosition;
            CurrentObjectiveLocationName = pt.DisplayName;

            if (deliveryZone != null)
                deliveryZone.HostDisarmDestination();

            pickupZone.HostArmAt(pickIdx, pt.InteractionPosition);
            _spawnedParcel.HostPlaceAtPickup(pt.InteractionPosition);
        }

        private void HostSelectAndArmDestinationForPickup()
        {
            DiscoverCityReferencesIfPresent();
            if (_cityDeliveryPoints.Count == 0 || deliveryZone == null)
                return;

            // Destination MUST differ from current pickup location and avoid consecutive repeat where possible
            int destIdx = ChooseRandomPointExcluding(ActivePickupPointIndex, _lastDestIdx);
            _lastDestIdx = destIdx;

            DeliveryPoint destPt = _cityDeliveryPoints[destIdx];
            ActiveDestinationPointIndex = destIdx;
            CurrentObjectiveWorldPos = destPt.InteractionPosition;
            CurrentObjectiveLocationName = destPt.DisplayName;

            deliveryZone.HostArmDestination(CurrentContractId, destIdx, destPt.InteractionPosition);
        }

        public void HostHandleParcelDroppedLoose(Vector3 dropPos)
        {
            if (!Object.HasStateAuthority || pickupZone == null)
                return;

            if (deliveryZone != null)
                deliveryZone.HostDisarmDestination();

            ActiveDestinationPointIndex = -1;
            CurrentObjectiveWorldPos = dropPos;
            CurrentObjectiveLocationName = "Dropped Parcel";
            pickupZone.HostArmAt(-1, dropPos);
        }

        private void HostCompleteDeliveryForCarrier(PlayerRef carrier, Vector3 deliveryWorldPos)
        {
            if (_spawnedParcel != null)
                _spawnedParcel.HostClearParcel();

            bool reachedFive = false;
            int newCount = 0;
            if (scoreManager != null)
            {
                reachedFive = scoreManager.HostAwardDeliveryAndCheckInstantWin(CurrentContractId, carrier, out newCount);
            }

            RPC_BroadcastDeliveryCompleted(carrier, newCount, deliveryWorldPos, reachedFive);

            if (reachedFive)
            {
                if (matchTimer != null)
                    matchTimer.HostStopAndFreezeElapsed();
                if (pickupZone != null)
                    pickupZone.HostDisarm();
                if (deliveryZone != null)
                    deliveryZone.HostDisarmDestination();

                Phase = NetworkMatchPhase.Finished;
                OnMatchStateUpdated?.Invoke();
                return;
            }

            // Spawn the next authoritative parcel immediately for continuous 1v1 action!
            HostSpawnNextPickupContract();
        }

        private void HostFinishMatchByTimeout()
        {
            if (matchTimer != null)
                matchTimer.HostStopAndFreezeElapsed();
            if (scoreManager != null)
                scoreManager.HostEvaluateTimeoutWinner();
            if (pickupZone != null)
                pickupZone.HostDisarm();
            if (deliveryZone != null)
                deliveryZone.HostDisarmDestination();
            if (_spawnedParcel != null)
                _spawnedParcel.HostClearParcel();

            Phase = NetworkMatchPhase.Finished;
            bool isDraw = scoreManager != null && scoreManager.Outcome == NetworkMatchOutcome.Draw;
            if (isDraw)
                RPC_BroadcastGeneralBanner("MATCH DRAW!", DriftUITheme.WarningYellow, 2.2f);
            else
                RPC_BroadcastGeneralBanner("MATCH FINISHED!", DriftUITheme.WarningYellow, 2.2f);
        }

        public void HostHandleOpponentDisconnected(PlayerRef departedPlayer)
        {
            if (!Object.HasStateAuthority)
                return;

            if (Phase == NetworkMatchPhase.Playing || Phase == NetworkMatchPhase.PreStartCountdown)
            {
                if (matchTimer != null)
                    matchTimer.HostStopAndFreezeElapsed();
                if (scoreManager != null)
                    scoreManager.HostResolveForfeitWin(departedPlayer);
                if (pickupZone != null)
                    pickupZone.HostDisarm();
                if (deliveryZone != null)
                    deliveryZone.HostDisarmDestination();
                if (_spawnedParcel != null)
                    _spawnedParcel.HostClearParcel();

                Phase = NetworkMatchPhase.OpponentDisconnected;
                RPC_BroadcastGeneralBanner("OPPONENT DISCONNECTED!", DriftUITheme.WarningYellow, 2.5f);
            }
        }

        // =====================================================================
        // SYNCHRONIZED CLIENT FEEDBACK RPCs
        // =====================================================================

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        private void RPC_BroadcastSceneReady()
        {
            DiscoverCityReferencesIfPresent();
            if (NetworkCarController.LocalVehicle != null)
                NetworkCarController.LocalVehicle.BindLocalCameraAndNavigation();
            OnMatchStateUpdated?.Invoke();
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        private void RPC_BroadcastGeneralBanner(NetworkString<_64> message, Color color, float duration)
        {
            OnMultiplayerBanner?.Invoke(message.ToString(), color, duration);
            OnMatchStateUpdated?.Invoke();
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        private void RPC_BroadcastParcelCollected(PlayerRef collector, Vector3 worldPos)
        {
            DiscoverCityReferencesIfPresent();
            if (_localEffects != null)
                _localEffects.PlayPickupFeedback(worldPos);

            bool localCollected = Runner != null && collector == Runner.LocalPlayer;
            if (localCollected)
            {
                OnMultiplayerBanner?.Invoke("PARCEL COLLECTED!", new Color(1.00f, 0.80f, 0.20f, 1f), 1.35f);
            }
            else
            {
                OnMultiplayerBanner?.Invoke("OPPONENT HAS THE PARCEL!", new Color(1.00f, 0.42f, 0.28f, 1f), 1.55f);
            }
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        private void RPC_BroadcastDeliveryCompleted(PlayerRef carrier, int carrierTotalDeliveries, Vector3 worldPos, NetworkBool reachedFive)
        {
            DiscoverCityReferencesIfPresent();
            if (_localEffects != null)
                _localEffects.PlayDeliveryCompleteFeedback(worldPos, reachedFive);

            if (reachedFive)
            {
                OnMultiplayerBanner?.Invoke("FIRST TO FIVE!", DriftUITheme.WarningYellow, 1.5f);
                OnMultiplayerBanner?.Invoke("MATCH FINISHED!", DriftUITheme.EmeraldSuccess, 2.0f);
            }
            else
            {
                OnMultiplayerBanner?.Invoke("DELIVERY COMPLETE!", DriftUITheme.EmeraldSuccess, 1.45f);
            }

            OnMatchStateUpdated?.Invoke();
        }

        public void ClientPlayStealEffects(PlayerRef thief, PlayerRef victim, Vector3 contactPos)
        {
            DiscoverCityReferencesIfPresent();
            if (_localEffects != null)
                _localEffects.PlayStealImpactFeedback(contactPos);
            else if (GameAudioManager.EnsureInstance() != null)
                GameAudioManager.Instance.PlayParcelSteal();

            bool localStole = Runner != null && thief == Runner.LocalPlayer;
            bool localInvolved = Runner != null && (thief == Runner.LocalPlayer || victim == Runner.LocalPlayer);

            if (localInvolved && Camera.main != null)
            {
                DriftFollowCamera followCam = Camera.main.GetComponent<DriftFollowCamera>();
                if (followCam != null)
                {
                    Vector3 pushDir = NetworkCarController.LocalVehicle != null
                        ? (NetworkCarController.LocalVehicle.transform.position - contactPos).normalized
                        : Vector3.back;
                    followCam.TriggerImpactImpulse(pushDir, 0.95f);
                }
            }

            NetworkHUD netHud = FindAnyObjectByType<NetworkHUD>();
            if (netHud != null)
                netHud.TriggerStealScreenFlash(localStole);

            Color col = localStole ? DriftUITheme.EmeraldSuccess : DriftUITheme.FailureRed;
            OnMultiplayerBanner?.Invoke(localStole ? "PARCEL STOLEN! (+250)" : "PARCEL STOLEN!", col, 1.65f);
        }

        // =====================================================================
        // CLIENT NAVIGATION & CITY POINT DISCOVERY
        // =====================================================================

        private void UpdateLocalNavigationArrow()
        {
            if (_localWaypointArrow == null)
                DiscoverCityReferencesIfPresent();
            if (_localWaypointArrow == null)
                return;

            if (Phase != NetworkMatchPhase.Playing)
            {
                if (_localWaypointArrow.gameObject.activeSelf)
                    _localWaypointArrow.ClearTarget();
                return;
            }

            if (NetworkCarController.LocalVehicle != null)
            {
                _localWaypointArrow.SetTrackedVehicle(NetworkCarController.LocalVehicle.Car, false);
            }

            NetworkParcel parcel = NetworkParcel.Instance;
            bool isCarried = parcel != null && parcel.IsCarried;
            bool localIsCarrier = isCarried && Runner != null && parcel.CurrentCarrier == Runner.LocalPlayer;

            Vector3 navTargetPos = CurrentObjectiveWorldPos;
            string navLabel = CurrentObjectiveLocationName.ToString();

            // If opponent carries the parcel, guide the chaser toward intercepting the opponent OR cutting off the destination!
            // Per Section 8 ("Both players see the same objective. Both players see the same navigation destination."):
            // always point WaypointArrow toward the shared active objective (Pickup when uncollected, Delivery Destination when carried)!
            if (ActiveDestinationPointIndex >= 0 && ActiveDestinationPointIndex < _cityDeliveryPoints.Count && _cityDeliveryPoints[ActiveDestinationPointIndex] != null)
            {
                DeliveryPoint dp = _cityDeliveryPoints[ActiveDestinationPointIndex];
                _localWaypointArrow.SetDirectTarget(dp.InteractionPosition, dp.DisplayName, ObjectiveStage.DeliverParcel);
            }
            else if (ActivePickupPointIndex >= 0 && ActivePickupPointIndex < _cityDeliveryPoints.Count && _cityDeliveryPoints[ActivePickupPointIndex] != null)
            {
                DeliveryPoint pp = _cityDeliveryPoints[ActivePickupPointIndex];
                _localWaypointArrow.SetDirectTarget(pp.InteractionPosition, pp.DisplayName, ObjectiveStage.GoToPickup);
            }
            else if (parcel != null && parcel.IsSpawnedInMatch)
            {
                _localWaypointArrow.SetDirectTarget(CurrentObjectiveWorldPos, CurrentObjectiveLocationName.ToString(), ObjectiveStage.GoToPickup);
            }
        }

        public void DiscoverCityReferencesIfPresent()
        {
            if (SceneManager.GetActiveScene().name != "City")
                return;

            _cityDeliveryPoints.RemoveAll(p => p == null);
            if (_cityDeliveryPoints.Count == 0)
            {
                DeliveryPoint[] pts = FindObjectsByType<DeliveryPoint>(FindObjectsInactive.Include);
                Array.Sort(pts, (a, b) => string.CompareOrdinal(a != null ? a.name : "", b != null ? b.name : ""));
                for (int i = 0; i < pts.Length; i++)
                {
                    if (pts[i] != null)
                        _cityDeliveryPoints.Add(pts[i]);
                }
            }

            if (_localWaypointArrow == null)
                _localWaypointArrow = FindAnyObjectByType<WaypointArrow>(FindObjectsInactive.Include);

            if (_localEffects == null)
                _localEffects = FindAnyObjectByType<DeliveryEffects>(FindObjectsInactive.Include);
        }

        private int ChooseRandomPointExcluding(int excludeA, int excludeB)
        {
            int count = _cityDeliveryPoints.Count;
            if (count <= 1)
                return 0;

            var candidates = new List<int>(count);
            for (int i = 0; i < count; i++)
            {
                if (i == excludeA)
                    continue;
                if (count > 2 && i == excludeB)
                    continue;
                candidates.Add(i);
            }

            if (candidates.Count == 0)
            {
                for (int i = 0; i < count; i++)
                {
                    if (i != excludeA)
                        candidates.Add(i);
                }
            }

            return candidates[UnityEngine.Random.Range(0, candidates.Count)];
        }
    }
}
