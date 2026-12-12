using System;
using System.Runtime.InteropServices;
using DriftDelivery.Network;
using Fusion;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DriftDelivery
{
    [Serializable]
    internal struct WebGLTelemetrySnapshot
    {
        public string scene;
        public string menuScreen;
        // Solo telemetry (read-only)
        public string soloState;
        public int soloDeliveries;
        public int soloScore;
        public string soloStage;
        public string soloTargetName;
        public float soloTargetX;
        public float soloTargetZ;
        public float soloCarX;
        public float soloCarZ;
        public float soloCarYaw;
        public float soloSpeedKmh;
        public string soloBanner;
        // Network telemetry (read-only)
        public string connState;
        public string statusMsg;
        public bool hasRunner;
        public bool isHost;
        public string roomCode;
        public int playerCount;
        public string matchPhase;
        public float remSec;
        public string outcome;
        public bool localWon;
        public bool localReady;
        public bool oppReady;
        public int localCarVariant;
        public int oppCarVariant;
        public int localDeliv;
        public int oppDeliv;
        public int localScore;
        public int oppScore;
        public int localSteals;
        public int oppSteals;
        public bool parcelSpawned;
        public bool parcelCarried;
        public bool carrierIsLocal;
        public bool shieldActive;
        public string objName;
        public float objX;
        public float objZ;
        public float localX;
        public float localZ;
        public float localYaw;
        public float localSpeedKmh;
        public bool hasRemoteCar;
        public float remoteX;
        public float remoteZ;
        public string netBanner;
    }

    /// <summary>
    /// Lightweight, strictly read-only WebGL browser telemetry observer.
    /// Publishes non-sensitive HUD/session/vehicle coordinates to window.__driftTelemetry at 10 Hz
    /// in WebGL builds for browser diagnostics and automated multi-browser verification without modifying gameplay.
    /// </summary>
    [DisallowMultipleComponent]
    public class WebGLStatusBridge : MonoBehaviour
    {
        private static WebGLStatusBridge _instance;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void DriftPublishTelemetryJson(string json);
#endif

        private float _timer;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Bootstrap()
        {
            if (_instance != null)
                return;

            var go = new GameObject("WebGLStatusBridge");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<WebGLStatusBridge>();
        }

        private void Awake()
        {
            if (_instance != null && _instance != this)
            {
                Destroy(gameObject);
                return;
            }
            _instance = this;
            DontDestroyOnLoad(gameObject);
        }

        private void Update()
        {
            _timer += Time.unscaledDeltaTime;
            if (_timer < 0.10f)
                return;

            _timer = 0f;
#if UNITY_WEBGL && !UNITY_EDITOR
            PublishSnapshot();
#endif
        }

        private static void PublishSnapshot()
        {
            var snap = new WebGLTelemetrySnapshot
            {
                scene = SceneManager.GetActiveScene().name,
                menuScreen = string.Empty,
                soloState = string.Empty,
                soloStage = string.Empty,
                soloTargetName = string.Empty,
                soloBanner = string.Empty,
                connState = "Offline",
                statusMsg = string.Empty,
                roomCode = string.Empty,
                matchPhase = "None",
                outcome = "None",
                objName = string.Empty,
                netBanner = string.Empty
            };

            SoloMainMenuUI menu = FindAnyObjectByType<SoloMainMenuUI>();
            if (menu != null)
                snap.menuScreen = menu.CurrentScreen.ToString();

            // Solo read-only state
            DeliveryGameManager gm = FindAnyObjectByType<DeliveryGameManager>();
            if (gm != null && gm.isActiveAndEnabled)
            {
                snap.soloState = gm.GameState.ToString();
                if (gm.Scoring != null)
                {
                    snap.soloDeliveries = gm.Scoring.CompletedDeliveriesCount;
                    snap.soloScore = Mathf.RoundToInt(gm.Scoring.CombinedScore);
                }
                if (gm.CurrentObjective != null)
                {
                    snap.soloStage = gm.CurrentObjective.Stage.ToString();
                    snap.soloTargetName = gm.CurrentObjective.ActiveTargetName ?? string.Empty;
                    if (gm.CurrentObjective.ActiveTargetPoint != null)
                    {
                        Vector3 tp = gm.CurrentObjective.ActiveTargetPoint.transform.position;
                        snap.soloTargetX = tp.x;
                        snap.soloTargetZ = tp.z;
                    }
                }
                if (gm.ActiveVehicle != null)
                {
                    Transform ct = gm.ActiveVehicle.transform;
                    snap.soloCarX = ct.position.x;
                    snap.soloCarZ = ct.position.z;
                    snap.soloCarYaw = ct.eulerAngles.y;
                    snap.soloSpeedKmh = gm.ActiveVehicle.CurrentSpeedKmh;
                }
                DeliveryHUD shud = FindAnyObjectByType<DeliveryHUD>();
                if (shud != null)
                    snap.soloBanner = shud.LastQueuedBannerMessage ?? string.Empty;
            }

            // Network read-only state
            NetworkSessionManager sm = NetworkSessionManager.Instance;
            if (sm != null)
            {
                snap.connState = sm.ConnectionState.ToString();
                snap.statusMsg = sm.StatusMessage ?? string.Empty;
                snap.hasRunner = sm.HasActiveRunner;
                snap.isHost = sm.IsHost;
                snap.roomCode = sm.ActiveRoomCode ?? string.Empty;
                snap.playerCount = sm.ConnectedPlayerCount;
            }

            NetworkMatchManager mm = NetworkMatchManager.Instance;
            if (mm != null && mm.Object != null && mm.Object.IsValid && mm.Runner != null && mm.Runner.IsRunning)
            {
                PlayerRef localRef = mm.Runner.LocalPlayer;
                snap.matchPhase = mm.Phase.ToString();
                snap.objName = mm.CurrentObjectiveLocationName.ToString();
                Vector3 op = mm.CurrentObjectiveWorldPos;
                snap.objX = op.x;
                snap.objZ = op.z;

                if (mm.Timer != null)
                    snap.remSec = mm.Timer.RemainingMatchSeconds;

                if (mm.Scores != null)
                {
                    snap.outcome = mm.Scores.Outcome.ToString();
                    snap.localWon = mm.Scores.WinningPlayer == localRef && localRef != PlayerRef.None;

                    if (mm.Scores.TryGetPlayerSlot(localRef, out NetworkPlayerData ld))
                    {
                        snap.localReady = ld.IsReady;
                        snap.localCarVariant = ld.SelectedCarVariant;
                        snap.localDeliv = ld.Deliveries;
                        snap.localScore = ld.Score;
                        snap.localSteals = ld.Steals;
                    }
                    if (mm.Scores.TryGetOpponentSlot(localRef, out NetworkPlayerData od))
                    {
                        snap.oppReady = od.IsReady;
                        snap.oppCarVariant = od.SelectedCarVariant;
                        snap.oppDeliv = od.Deliveries;
                        snap.oppScore = od.Score;
                        snap.oppSteals = od.Steals;
                    }
                }

                if (mm.Steals != null)
                    snap.shieldActive = mm.Steals.IsCarrierProtected();

                NetworkParcel parcel = NetworkParcel.Instance;
                if (parcel != null && parcel.Object != null && parcel.Object.IsValid)
                {
                    snap.parcelSpawned = parcel.IsSpawnedInMatch;
                    snap.parcelCarried = parcel.IsCarried;
                    snap.carrierIsLocal = parcel.IsCarried && parcel.CurrentCarrier == localRef;
                }
            }

            NetworkCarController localCar = NetworkCarController.LocalVehicle;
            if (localCar != null)
            {
                Transform lt = localCar.transform;
                snap.localX = lt.position.x;
                snap.localZ = lt.position.z;
                snap.localYaw = lt.eulerAngles.y;
                snap.localSpeedKmh = localCar.DisplaySpeedKmh;
            }

            NetworkCarController[] allNetCars = FindObjectsByType<NetworkCarController>();
            for (int i = 0; i < allNetCars.Length; i++)
            {
                NetworkCarController nc = allNetCars[i];
                if (nc != null && nc != localCar)
                {
                    snap.hasRemoteCar = true;
                    snap.remoteX = nc.transform.position.x;
                    snap.remoteZ = nc.transform.position.z;
                    break;
                }
            }

            NetworkHUD nhud = FindAnyObjectByType<NetworkHUD>();
            if (nhud != null)
                snap.netBanner = nhud.LastEnqueuedBannerText ?? string.Empty;

#if UNITY_WEBGL && !UNITY_EDITOR
            DriftPublishTelemetryJson(JsonUtility.ToJson(snap));
#endif
        }
    }
}
