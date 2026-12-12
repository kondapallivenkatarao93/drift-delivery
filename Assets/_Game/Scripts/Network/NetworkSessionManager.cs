using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Fusion;
using Fusion.Photon.Realtime;
using Fusion.Sockets;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace DriftDelivery.Network
{
    public enum SessionConnectionState
    {
        Offline = 0,
        Connecting = 1,
        InLobby = 2,
        LoadingMatchScene = 3,
        InMatch = 4,
        Disconnecting = 5
    }

    /// <summary>
    /// Manages Photon Fusion 2 Host Mode sessions, matchmaking (Create Room, Join Room, Quick Match,
    /// Join by Room Code, Leave Room), 2-player maximum enforcement, local input polling, and runner lifecycle.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkSessionManager : MonoBehaviour, INetworkRunnerCallbacks
    {
        public const int MaxPlayersPerMatch = 2;
        private const string RoomCodeAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

        public static NetworkSessionManager Instance { get; private set; }

        [Header("Prefabs & Scene Names")]
        [SerializeField] private NetworkPlayerSpawner playerSpawner;
        [SerializeField] private NetworkDisconnectHandler disconnectHandler;
        [SerializeField] private string mainMenuSceneName = "MainMenu";
        [SerializeField] private string citySceneName = "City";

        public event Action<SessionConnectionState, string> OnConnectionStatusChanged;
        public event Action OnRoomRosterChanged;
        public event Action<string> OnSessionError;

        private NetworkRunner _runner;
        private NetworkSceneManagerDefault _sceneManager;
        private NetworkObjectProviderDefault _objectProvider;
        private bool _isStartOrStopInProgress;

        // Local InputSystem polling actions for the local player's vehicle
        private InputActionMap _netInputMap;
        private InputAction _accelAction;
        private InputAction _brakeAction;
        private InputAction _steerAction;
        private InputAction _handbrakeAction;
        private InputAction _resetAction;
        private bool _latchedResetPress;

        // Optional external input override for automated two-peer testing or future touch controls
        private bool _useTestInputOverride;
        private NetworkCarInputData _testInputData;

        public NetworkRunner Runner => _runner;
        public NetworkPlayerSpawner Spawner => playerSpawner;
        public NetworkDisconnectHandler DisconnectHandler => disconnectHandler;
        public bool HasActiveRunner => _runner != null && _runner.IsRunning;
        public bool IsHost => HasActiveRunner && _runner.IsServer;
        public SessionConnectionState ConnectionState { get; private set; } = SessionConnectionState.Offline;
        public string StatusMessage { get; private set; } = "Offline";
        public string ActiveRoomCode { get; private set; } = string.Empty;
        public int ConnectedPlayerCount => HasActiveRunner ? _runner.ActivePlayers.Count() : 0;
        public string MainMenuSceneName => mainMenuSceneName;
        public string CitySceneName => citySceneName;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(gameObject);
                return;
            }

            Instance = this;
            DontDestroyOnLoad(gameObject);

            if (playerSpawner == null)
                playerSpawner = GetComponent<NetworkPlayerSpawner>();
            if (disconnectHandler == null)
                disconnectHandler = GetComponent<NetworkDisconnectHandler>();

            BuildLocalInputActions();
        }

        private void OnEnable()
        {
            if (_netInputMap == null)
                BuildLocalInputActions();
            _netInputMap.Enable();
        }

        private void OnDisable()
        {
            _netInputMap?.Disable();
        }

        private void OnDestroy()
        {
            if (_resetAction != null)
                _resetAction.performed -= HandleLocalResetPressed;

            _netInputMap?.Dispose();
            _netInputMap = null;

            if (Instance == this)
                Instance = null;
        }

        public static string GenerateRoomCode(int length = 6)
        {
            char[] chars = new char[Mathf.Clamp(length, 4, 10)];
            for (int i = 0; i < chars.Length; i++)
            {
                chars[i] = RoomCodeAlphabet[UnityEngine.Random.Range(0, RoomCodeAlphabet.Length)];
            }
            return new string(chars);
        }

        public static string NormalizeRoomCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return string.Empty;

            return raw.Trim().ToUpperInvariant();
        }

        public Task<bool> CreateRoomAsync(string customRoomCode = null, bool isPubliclyVisible = true)
        {
            string code = NormalizeRoomCode(customRoomCode);
            if (string.IsNullOrEmpty(code))
                code = GenerateRoomCode(6);

            return StartSessionInternalAsync(
                GameMode.Host,
                code,
                isPubliclyVisible,
                enableClientSessionCreation: false,
                statusConnecting: "Creating room " + code + "..."
            );
        }

        public Task<bool> JoinRoomByCodeAsync(string roomCode)
        {
            string code = NormalizeRoomCode(roomCode);
            if (string.IsNullOrEmpty(code))
            {
                ReportError("Please enter a valid room code.");
                return Task.FromResult(false);
            }

            return StartSessionInternalAsync(
                GameMode.Client,
                code,
                isVisible: true,
                enableClientSessionCreation: false,
                statusConnecting: "Joining room " + code + "..."
            );
        }

        public Task<bool> JoinRoomAsync(string sessionName)
        {
            return JoinRoomByCodeAsync(sessionName);
        }

        public Task<bool> QuickMatchAsync()
        {
            return StartSessionInternalAsync(
                GameMode.AutoHostOrClient,
                sessionName: null,
                isVisible: true,
                enableClientSessionCreation: true,
                statusConnecting: "Searching for 1v1 Quick Match..."
            );
        }

        /// <summary>
        /// Local single-process Fusion verification mode (GameMode.Single) allowing deterministic Host-authority
        /// state & tick validation inside Unity Editor even when Photon Cloud credentials are not supplied.
        /// </summary>
        public Task<bool> StartLocalHostSimulationTestAsync(string roomLabel = "LOCALTEST")
        {
            return StartSessionInternalAsync(
                GameMode.Single,
                sessionName: roomLabel,
                isVisible: false,
                enableClientSessionCreation: true,
                statusConnecting: "Starting local Fusion Host simulation...",
                requireCloudAppId: false
            );
        }

        public async Task LeaveRoomAsync(bool loadMainMenuIfInCity = true)
        {
            if (_isStartOrStopInProgress && _runner == null)
                return;

            _isStartOrStopInProgress = true;
            SetConnectionStatus(SessionConnectionState.Disconnecting, "Leaving session...");

            try
            {
                if (_runner != null)
                {
                    NetworkRunner r = _runner;
                    _runner = null;
                    r.RemoveCallbacks(this);
                    if (r.IsRunning)
                        await r.Shutdown(destroyGameObject: true);
                    else if (r != null)
                        Destroy(r.gameObject);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning("[NetworkSessionManager] Shutdown exception: " + ex.Message);
            }
            finally
            {
                ActiveRoomCode = string.Empty;
                _isStartOrStopInProgress = false;
                SetConnectionStatus(SessionConnectionState.Offline, "Offline");
                OnRoomRosterChanged?.Invoke();

                if (loadMainMenuIfInCity &&
                    SceneManager.GetActiveScene().name != mainMenuSceneName &&
                    Application.CanStreamedLevelBeLoaded(mainMenuSceneName))
                {
                    SceneManager.LoadScene(mainMenuSceneName);
                }
            }
        }

        private async Task<bool> StartSessionInternalAsync(
            GameMode mode,
            string sessionName,
            bool isVisible,
            bool enableClientSessionCreation,
            string statusConnecting,
            bool requireCloudAppId = true)
        {
            // Prevent duplicate session creation from rapid double-clicks
            if (_isStartOrStopInProgress || HasActiveRunner)
            {
                ReportError("A network session is already starting or active.");
                return false;
            }

            if (requireCloudAppId && !NetworkBootstrap.HasValidAppId())
            {
                ReportError("Photon Fusion App ID not configured. Enter your Fusion 2 App ID in the setup box.");
                return false;
            }

            _isStartOrStopInProgress = true;
            SetConnectionStatus(SessionConnectionState.Connecting, statusConnecting);

            GameObject runnerGo = new GameObject("FusionNetworkRunner");
            DontDestroyOnLoad(runnerGo);

            _runner = runnerGo.AddComponent<NetworkRunner>();
            _runner.ProvideInput = true;
            _sceneManager = runnerGo.AddComponent<NetworkSceneManagerDefault>();
            _objectProvider = runnerGo.AddComponent<NetworkObjectProviderDefault>();
            _runner.AddCallbacks(this);

            FusionAppSettings appSettings = NetworkBootstrap.BuildRuntimeAppSettings();

            var args = new StartGameArgs
            {
                GameMode = mode,
                SessionName = sessionName,
                PlayerCount = MaxPlayersPerMatch,
                IsOpen = true,
                IsVisible = isVisible,
                EnableClientSessionCreation = enableClientSessionCreation,
                SceneManager = _sceneManager,
                ObjectProvider = _objectProvider,
                CustomPhotonAppSettings = appSettings
            };

            StartGameResult result = null;
            try
            {
                result = await _runner.StartGame(args);
            }
            catch (Exception ex)
            {
                result = null;
                ReportError("Connection failed: " + ex.Message);
            }
            finally
            {
                _isStartOrStopInProgress = false;
            }

            if (result == null || !result.Ok)
            {
                string reason = result != null ? FormatShutdownReason(result.ShutdownReason, result.ErrorMessage) : "Failed to start session.";
                if (_runner != null)
                {
                    Destroy(_runner.gameObject);
                    _runner = null;
                }
                ActiveRoomCode = string.Empty;
                SetConnectionStatus(SessionConnectionState.Offline, reason);
                ReportError(reason);
                return false;
            }

            ActiveRoomCode = (_runner != null && _runner.SessionInfo.IsValid && !string.IsNullOrEmpty(_runner.SessionInfo.Name))
                ? _runner.SessionInfo.Name
                : (sessionName ?? "QUICK");

            bool alreadyInCity = SceneManager.GetActiveScene().name == citySceneName;
            SetConnectionStatus(
                alreadyInCity ? SessionConnectionState.InMatch : SessionConnectionState.InLobby,
                (_runner.IsServer ? "Hosting Room " : "Joined Room ") + ActiveRoomCode
            );

            OnRoomRosterChanged?.Invoke();
            return true;
        }

        public bool HostLoadCityMatchScene()
        {
            if (!IsHost)
                return false;

            int buildIndex = SceneUtility.GetBuildIndexByScenePath("Assets/_Game/Scenes/" + citySceneName + ".unity");
            if (buildIndex < 0)
            {
                for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
                {
                    string p = SceneUtility.GetScenePathByBuildIndex(i);
                    if (p.EndsWith("/" + citySceneName + ".unity", StringComparison.OrdinalIgnoreCase))
                    {
                        buildIndex = i;
                        break;
                    }
                }
            }

            if (buildIndex < 0)
            {
                ReportError("City scene not registered in Build Settings.");
                return false;
            }

            // Close session to outside joiners once match starts
            if (_runner.SessionInfo.IsValid)
                _runner.SessionInfo.IsOpen = false;

            SetConnectionStatus(SessionConnectionState.LoadingMatchScene, "Loading City Arena...");
            _runner.LoadScene(SceneRef.FromIndex(buildIndex), LoadSceneMode.Single);
            return true;
        }

        public void SetExternalLocalInput(float steer, float throttle, float brake, bool handbrake, bool resetPulse = false)
        {
            _useTestInputOverride = true;
            var btns = new NetworkButtons();
            btns.Set(NetworkCarButtons.Handbrake, handbrake);
            btns.Set(NetworkCarButtons.ResetVehicle, resetPulse);

            _testInputData = new NetworkCarInputData
            {
                Steer = Mathf.Clamp(steer, -1f, 1f),
                Throttle = Mathf.Clamp01(throttle),
                Brake = Mathf.Clamp01(brake),
                Buttons = btns
            };
        }

        public void ClearExternalLocalInput()
        {
            _useTestInputOverride = false;
            _testInputData = default;
        }

        // =====================================================================
        // INetworkRunnerCallbacks
        // =====================================================================

        public void OnPlayerJoined(NetworkRunner runner, PlayerRef player)
        {
            if (runner.IsServer && playerSpawner != null)
            {
                playerSpawner.OnHostPlayerJoined(runner, player);
            }

            OnRoomRosterChanged?.Invoke();
        }

        public void OnPlayerLeft(NetworkRunner runner, PlayerRef player)
        {
            if (runner.IsServer && playerSpawner != null)
            {
                playerSpawner.OnHostPlayerLeft(runner, player);
            }

            if (disconnectHandler != null)
            {
                disconnectHandler.HandlePlayerLeft(runner, player);
            }

            OnRoomRosterChanged?.Invoke();
        }

        public void OnInput(NetworkRunner runner, NetworkInput input)
        {
            if (_useTestInputOverride)
            {
                input.Set(_testInputData);
                // Auto-clear one-shot reset bit after sending
                _testInputData.Buttons.Set(NetworkCarButtons.ResetVehicle, false);
                return;
            }

            var data = new NetworkCarInputData();
            if (_netInputMap != null && _netInputMap.enabled)
            {
                data.Throttle = Mathf.Clamp01(_accelAction.ReadValue<float>());
                data.Brake = Mathf.Clamp01(_brakeAction.ReadValue<float>());
                float rawSteer = Mathf.Clamp(_steerAction.ReadValue<float>(), -1f, 1f);
                bool reversing = NetworkCarController.LocalVehicle != null &&
                                 NetworkCarController.LocalVehicle.Car != null &&
                                 NetworkCarController.LocalVehicle.Car.IsReversing;
                data.Steer = GameSettingsManager.ApplySteeringPreferences(rawSteer, reversing);
                data.Buttons.Set(NetworkCarButtons.Handbrake, _handbrakeAction.IsPressed());
                data.Buttons.Set(NetworkCarButtons.ResetVehicle, _latchedResetPress);
            }
            _latchedResetPress = false;
            input.Set(data);
        }

        public void OnConnectRequest(NetworkRunner runner, NetworkRunnerCallbackArgs.ConnectRequest request, byte[] token)
        {
            // Strict server-side enforcement: maximum 2 players & only joinable while in Lobby
            if (runner.IsServer)
            {
                if (runner.ActivePlayers.Count() >= MaxPlayersPerMatch)
                {
                    request.Refuse();
                    return;
                }

                if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.Phase != NetworkMatchPhase.Lobby)
                {
                    request.Refuse();
                    return;
                }
            }

            request.Accept();
        }

        public void OnConnectFailed(NetworkRunner runner, NetAddress remoteAddress, NetConnectFailedReason reason)
        {
            string msg = "Connect failed: " + reason;
            ReportError(msg);
            if (disconnectHandler != null)
                disconnectHandler.HandleConnectFailed(reason);
        }

        public void OnDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
        {
            if (disconnectHandler != null)
                disconnectHandler.HandleDisconnectedFromServer(runner, reason);
        }

        public void OnShutdown(NetworkRunner runner, ShutdownReason shutdownReason)
        {
            bool wasActiveSession = ConnectionState == SessionConnectionState.InLobby ||
                                    ConnectionState == SessionConnectionState.LoadingMatchScene ||
                                    ConnectionState == SessionConnectionState.InMatch;
            bool wasExpected = ConnectionState == SessionConnectionState.Disconnecting ||
                               (!wasActiveSession && shutdownReason == ShutdownReason.Ok);
            _runner = null;
            ActiveRoomCode = string.Empty;
            string reasonMsg = wasExpected
                ? "Offline"
                : FormatUnexpectedSessionEnd(shutdownReason);
            SetConnectionStatus(SessionConnectionState.Offline, reasonMsg);
            OnRoomRosterChanged?.Invoke();

            if (!wasExpected && disconnectHandler != null)
            {
                disconnectHandler.HandleUnexpectedShutdown(shutdownReason, reasonMsg);
            }
        }

        public void OnSceneLoadStart(NetworkRunner runner)
        {
            SetConnectionStatus(SessionConnectionState.LoadingMatchScene, "Synchronizing City Scene...");
        }

        public void OnSceneLoadDone(NetworkRunner runner)
        {
            string activeSceneName = SceneManager.GetActiveScene().name;
            if (activeSceneName == citySceneName)
            {
                SetConnectionStatus(SessionConnectionState.InMatch, "Connected — Room " + ActiveRoomCode);

                NetworkBootstrap bootstrap = FindAnyObjectByType<NetworkBootstrap>();
                if (bootstrap != null)
                    bootstrap.ApplyModeCoordination();

                if (runner.IsServer)
                {
                    if (playerSpawner != null)
                        playerSpawner.SpawnMatchVehiclesForAllPlayers(runner);

                    if (NetworkMatchManager.Instance != null)
                        NetworkMatchManager.Instance.HostOnCitySceneReady();
                }
            }
            else
            {
                SetConnectionStatus(SessionConnectionState.InLobby, "In Lobby — Room " + ActiveRoomCode);
            }
        }

        public void OnConnectedToServer(NetworkRunner runner)
        {
            OnRoomRosterChanged?.Invoke();
        }

        public void OnInputMissing(NetworkRunner runner, PlayerRef player, NetworkInput input) { }
        public void OnUserSimulationMessage(NetworkRunner runner, SimulationMessagePtr message) { }
        public void OnSessionListUpdated(NetworkRunner runner, List<SessionInfo> sessionList) { }
        public void OnCustomAuthenticationResponse(NetworkRunner runner, Dictionary<string, object> data) { }
        public void OnHostMigration(NetworkRunner runner, HostMigrationToken hostMigrationToken) { }
        public void OnReliableDataReceived(NetworkRunner runner, PlayerRef player, ReliableKey key, ArraySegment<byte> data) { }
        public void OnReliableDataProgress(NetworkRunner runner, PlayerRef player, ReliableKey key, float progress) { }
        public void OnObjectExitAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }
        public void OnObjectEnterAOI(NetworkRunner runner, NetworkObject obj, PlayerRef player) { }

        public static string FormatUnexpectedSessionEnd(ShutdownReason reason)
        {
            if (reason == ShutdownReason.Ok ||
                reason == ShutdownReason.DisconnectedByPluginLogic ||
                reason == ShutdownReason.HostMigration)
            {
                return "Host disconnected — match ended (host migration is not supported in Host Mode).";
            }
            return FormatShutdownReason(reason, null);
        }

        public static string FormatShutdownReason(ShutdownReason reason, string rawDetail)
        {
            switch (reason)
            {
                case ShutdownReason.GameNotFound:
                    return "Room code not found. Check the code and try again.";
                case ShutdownReason.GameIsFull:
                    return "That 1v1 match is already full (2/2 players).";
                case ShutdownReason.GameClosed:
                    return "That match has already started or closed.";
                case ShutdownReason.InvalidAuthentication:
                case ShutdownReason.PhotonCloudTimeout:
                    return "Photon Cloud authentication/timeout error. Verify your Fusion 2 App ID.";
                case ShutdownReason.DisconnectedByPluginLogic:
                case ShutdownReason.ConnectionTimeout:
                    return "Connection timed out.";
                case ShutdownReason.ServerInRoom:
                    return "A host is already running with that room code.";
                default:
                    return string.IsNullOrWhiteSpace(rawDetail)
                        ? ("Session ended (" + reason + ").")
                        : ("Session ended: " + rawDetail);
            }
        }

        private void SetConnectionStatus(SessionConnectionState newState, string message)
        {
            ConnectionState = newState;
            StatusMessage = message;
            OnConnectionStatusChanged?.Invoke(newState, message);
        }

        private void ReportError(string errorMsg)
        {
            StatusMessage = errorMsg;
            OnSessionError?.Invoke(errorMsg);
        }

        private void BuildLocalInputActions()
        {
            if (_netInputMap != null)
                return;

            _netInputMap = new InputActionMap("NetworkDriving");

            _accelAction = _netInputMap.AddAction("Accelerate", InputActionType.Value);
            _accelAction.AddBinding("<Keyboard>/w");
            _accelAction.AddBinding("<Keyboard>/upArrow");
            _accelAction.AddBinding("<Gamepad>/rightTrigger");

            _brakeAction = _netInputMap.AddAction("Brake", InputActionType.Value);
            _brakeAction.AddBinding("<Keyboard>/s");
            _brakeAction.AddBinding("<Keyboard>/downArrow");
            _brakeAction.AddBinding("<Gamepad>/leftTrigger");

            _steerAction = _netInputMap.AddAction("Steer", InputActionType.Value);
            _steerAction.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/a").With("Positive", "<Keyboard>/d");
            _steerAction.AddCompositeBinding("1DAxis").With("Negative", "<Keyboard>/leftArrow").With("Positive", "<Keyboard>/rightArrow");
            _steerAction.AddBinding("<Gamepad>/leftStick/x");

            _handbrakeAction = _netInputMap.AddAction("Handbrake", InputActionType.Button);
            _handbrakeAction.AddBinding("<Keyboard>/space");
            _handbrakeAction.AddBinding("<Gamepad>/buttonSouth");

            _resetAction = _netInputMap.AddAction("Reset", InputActionType.Button);
            _resetAction.AddBinding("<Keyboard>/r");
            _resetAction.AddBinding("<Gamepad>/select");
            _resetAction.performed += HandleLocalResetPressed;
        }

        private void HandleLocalResetPressed(InputAction.CallbackContext ctx)
        {
            _latchedResetPress = true;
        }
    }
}
