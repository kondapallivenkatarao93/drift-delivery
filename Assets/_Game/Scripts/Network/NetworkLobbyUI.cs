using System.Runtime.InteropServices;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Phase 7 Multiplayer matchmaking & 1v1 VS Lobby UI controller in MainMenu.unity.
    /// Preserves 100% of Photon Fusion 2 Host Mode networking logic while supporting:
    /// Room Code + WebGL/Desktop Copy-to-Clipboard, Host vs Guest VS Player Cards with 3D vehicle previews,
    /// Vehicle Selection, Ready Status badges, Start Match button, Leave Room, and Host Active-Window Warning.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkLobbyUI : MonoBehaviour
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void DriftCopyToClipboard(string text);
#endif

        [Header("Mode Panels")]
        [SerializeField] private GameObject soloMenuPanel;
        [SerializeField] private GameObject multiplayerRootPanel;
        [SerializeField] private GameObject matchmakingConnectSubPanel;
        [SerializeField] private GameObject activeRoomLobbySubPanel;

        [Header("Navigation Buttons")]
        [SerializeField] private Button openMultiplayerButton;
        [SerializeField] private Button backToSoloMenuButton;

        [Header("Secret-Safe Local App ID Setup")]
        [SerializeField] private GameObject appIdSetupGroup;
        [SerializeField] private TMP_InputField appIdInputField;
        [SerializeField] private Button saveAppIdButton;
        [SerializeField] private TMP_Text appIdStatusText;

        [Header("Player Identity & Host Window Reminder")]
        [SerializeField] private TMP_InputField playerNameInputField;
        [SerializeField] private GameObject hostActiveWindowReminderBar;
        [SerializeField] private TMP_Text hostActiveWindowReminderText;

        [Header("Matchmaking Controls")]
        [SerializeField] private TMP_InputField roomCodeInputField;
        [SerializeField] private Button createRoomButton;
        [SerializeField] private Button quickMatchButton;
        [SerializeField] private Button joinByCodeButton;
        [SerializeField] private TMP_Text connectionStatusText;

        [Header("Room Code & Copy Pill")]
        [SerializeField] private TMP_Text roomCodeHeaderText;
        [SerializeField] private TMP_Text roomCodeValueOnlyText;
        [SerializeField] private Button copyRoomCodeButton;
        [SerializeField] private TMP_Text copyRoomCodeFeedbackText;
        [SerializeField] private TMP_Text playerCountText;

        [Header("Structured Host & Guest VS Player Cards")]
        [SerializeField] private Sprite sedanPreviewSprite;
        [SerializeField] private Sprite hatchbackPreviewSprite;

        [SerializeField] private TMP_Text hostDriverNameText;
        [SerializeField] private Image hostReadyBadgeBg;
        [SerializeField] private TMP_Text hostReadyBadgeText;
        [SerializeField] private Image hostCarPreviewImage;
        [SerializeField] private TMP_Text hostCarNameText;

        [SerializeField] private TMP_Text guestDriverNameText;
        [SerializeField] private Image guestReadyBadgeBg;
        [SerializeField] private TMP_Text guestReadyBadgeText;
        [SerializeField] private Image guestCarPreviewImage;
        [SerializeField] private TMP_Text guestCarNameText;

        [Header("Legacy Text Hooks & Bottom Lobby Actions")]
        [SerializeField] private TMP_Text hostSlotCardText;
        [SerializeField] private TMP_Text guestSlotCardText;

        [SerializeField] private Button lobbySelectSedanButton;
        [SerializeField] private Button lobbySelectHatchbackButton;
        [SerializeField] private Button toggleReadyButton;
        [SerializeField] private TMP_Text toggleReadyButtonLabel;
        [SerializeField] private Button hostStartMatchButton;
        [SerializeField] private TMP_Text hostStartMatchButtonLabel;
        [SerializeField] private Button leaveRoomButton;

        private float _uiRefreshTimer;
        private float _connectingWatchdogTimer;
        private float _copyFeedbackTimer;
        private bool _hasExplicitVisibility;

        public bool IsMultiplayerPanelOpen => multiplayerRootPanel != null && multiplayerRootPanel.activeSelf;
        public string LastCopiedRoomCode { get; private set; } = string.Empty;

        private void Awake()
        {
            WireButtons();
        }

        private void Start()
        {
            if (NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.OnConnectionStatusChanged += HandleStatusChanged;
                NetworkSessionManager.Instance.OnRoomRosterChanged += RefreshLobbyUI;
                NetworkSessionManager.Instance.OnSessionError += HandleSessionError;
            }

            if (playerNameInputField != null)
                playerNameInputField.text = GameSettingsManager.PlayerDisplayName;

            if (!string.IsNullOrEmpty(NetworkDisconnectHandler.PendingMenuNoticeMessage))
            {
                ShowMultiplayerPanel(true);
                if (connectionStatusText != null)
                {
                    connectionStatusText.text = NetworkDisconnectHandler.PendingMenuNoticeMessage;
                    connectionStatusText.color = DriftUITheme.BrightYellow;
                }
                NetworkDisconnectHandler.PendingMenuNoticeMessage = string.Empty;
            }
            else if (NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.HasActiveRunner)
            {
                ShowMultiplayerPanel(true);
            }
            else if (!_hasExplicitVisibility)
            {
                ShowMultiplayerPanel(false);
            }

            RefreshAppIdStatus();
            RefreshLobbyUI();
        }

        private void OnDestroy()
        {
            if (NetworkSessionManager.Instance != null)
            {
                NetworkSessionManager.Instance.OnConnectionStatusChanged -= HandleStatusChanged;
                NetworkSessionManager.Instance.OnRoomRosterChanged -= RefreshLobbyUI;
                NetworkSessionManager.Instance.OnSessionError -= HandleSessionError;
            }
        }

        private void Update()
        {
            if (multiplayerRootPanel == null || !multiplayerRootPanel.activeSelf)
                return;

            if (_copyFeedbackTimer > 0f)
            {
                _copyFeedbackTimer = Mathf.Max(0f, _copyFeedbackTimer - Time.unscaledDeltaTime);
                if (_copyFeedbackTimer <= 0f && copyRoomCodeFeedbackText != null)
                    copyRoomCodeFeedbackText.gameObject.SetActive(false);
            }

            // Anti-indefinite-loading watchdog
            NetworkSessionManager sm = NetworkSessionManager.Instance;
            if (sm != null && sm.ConnectionState == SessionConnectionState.Connecting)
            {
                _connectingWatchdogTimer += Time.unscaledDeltaTime;
                if (_connectingWatchdogTimer > 16f)
                {
                    _connectingWatchdogTimer = 0f;
                    _ = sm.LeaveRoomAsync(false);
                    if (connectionStatusText != null)
                    {
                        connectionStatusText.text = "ERROR: Connection timed out. Please check your network and try again.";
                        connectionStatusText.color = DriftUITheme.FailureRed;
                    }
                }
            }
            else
            {
                _connectingWatchdogTimer = 0f;
            }

            _uiRefreshTimer += Time.unscaledDeltaTime;
            if (_uiRefreshTimer >= 0.12f)
            {
                _uiRefreshTimer = 0f;
                RefreshLobbyUI();
            }
        }

        public void CopyActiveRoomCodeToClipboard()
        {
            NetworkSessionManager sm = NetworkSessionManager.Instance;
            string code = (sm != null && !string.IsNullOrEmpty(sm.ActiveRoomCode))
                ? sm.ActiveRoomCode
                : string.Empty;

            if (string.IsNullOrEmpty(code))
                return;

            GUIUtility.systemCopyBuffer = code;
            LastCopiedRoomCode = code;
#if UNITY_WEBGL && !UNITY_EDITOR
            DriftCopyToClipboard(code);
#endif
            if (copyRoomCodeFeedbackText != null)
            {
                copyRoomCodeFeedbackText.text = "COPIED!";
                copyRoomCodeFeedbackText.gameObject.SetActive(true);
                _copyFeedbackTimer = 1.8f;
            }
            else if (connectionStatusText != null)
            {
                connectionStatusText.text = "COPIED ROOM CODE: " + code;
                connectionStatusText.color = DriftUITheme.EmeraldSuccess;
            }
        }

        public void ShowMultiplayerPanel(bool showMultiplayer)
        {
            _hasExplicitVisibility = true;
            if (soloMenuPanel != null)
                soloMenuPanel.SetActive(!showMultiplayer);
            if (multiplayerRootPanel != null)
                multiplayerRootPanel.SetActive(showMultiplayer);

            if (showMultiplayer)
            {
                if (playerNameInputField != null)
                    playerNameInputField.text = GameSettingsManager.PlayerDisplayName;
                RefreshAppIdStatus();
                RefreshLobbyUI();
            }
        }

        private void HandleStatusChanged(SessionConnectionState state, string msg)
        {
            if (connectionStatusText != null)
            {
                connectionStatusText.text = "STATUS: " + msg;
                connectionStatusText.color = state == SessionConnectionState.Connecting
                    ? DriftUITheme.BrightYellow
                    : DriftUITheme.ElectricCyan;
            }
            RefreshLobbyUI();
        }

        private void HandleSessionError(string err)
        {
            if (connectionStatusText != null)
            {
                connectionStatusText.text = "ALERT: " + err;
                connectionStatusText.color = DriftUITheme.FailureRed;
            }
            RefreshLobbyUI();
        }

        private void RefreshAppIdStatus()
        {
            bool valid = NetworkBootstrap.HasValidAppId();
            if (appIdStatusText != null)
            {
                appIdStatusText.text = valid
                    ? "Photon Fusion 2 Cloud: READY (WSS Secure)"
                    : "Photon App ID Missing — Paste Fusion App ID below";
                appIdStatusText.color = valid ? DriftUITheme.EmeraldSuccess : DriftUITheme.BrightYellow;
            }
            if (appIdSetupGroup != null)
                appIdSetupGroup.SetActive(!valid);
        }

        public void RefreshLobbyUI()
        {
            NetworkSessionManager sm = NetworkSessionManager.Instance;
            bool inActiveSession = sm != null && sm.HasActiveRunner;
            bool isConnecting = sm != null && sm.ConnectionState == SessionConnectionState.Connecting;

            if (matchmakingConnectSubPanel != null)
                matchmakingConnectSubPanel.SetActive(!inActiveSession);
            if (activeRoomLobbySubPanel != null)
                activeRoomLobbySubPanel.SetActive(inActiveSession);

            // WebGL Host Mode active-window warning pill
            if (hostActiveWindowReminderBar != null)
            {
                hostActiveWindowReminderBar.SetActive(true);
                if (hostActiveWindowReminderText != null)
                {
                    if (!inActiveSession)
                    {
                        hostActiveWindowReminderText.text =
                            "Host must keep the game window active during the match (Host Mode — no host migration).";
                    }
                    else if (sm != null && sm.IsHost)
                    {
                        hostActiveWindowReminderText.text =
                            "Host must keep the game window active during the match so browser tab throttling never pauses physics.";
                    }
                    else
                    {
                        hostActiveWindowReminderText.text =
                            "Host must keep the game window active during the match (Player 1 hosts authoritative physics).";
                    }
                }
            }

            if (!inActiveSession)
            {
                if (roomCodeValueOnlyText != null)
                    roomCodeValueOnlyText.text = "------";
                if (copyRoomCodeButton != null)
                    copyRoomCodeButton.interactable = false;

                bool allowBtns = !isConnecting;
                if (createRoomButton != null) createRoomButton.interactable = allowBtns;
                if (quickMatchButton != null) quickMatchButton.interactable = allowBtns;
                if (joinByCodeButton != null) joinByCodeButton.interactable = allowBtns;
                return;
            }

            string code = string.IsNullOrEmpty(sm.ActiveRoomCode) ? "------" : sm.ActiveRoomCode;
            if (roomCodeHeaderText != null)
                roomCodeHeaderText.text = "ROOM CODE: " + code;
            if (roomCodeValueOnlyText != null)
                roomCodeValueOnlyText.text = code;
            if (copyRoomCodeButton != null)
                copyRoomCodeButton.interactable = !string.IsNullOrEmpty(sm.ActiveRoomCode);

            int pCount = sm.ConnectedPlayerCount;
            if (playerCountText != null)
            {
                playerCountText.SetText("{0} / {1} PLAYERS", pCount, NetworkSessionManager.MaxPlayersPerMatch);
                playerCountText.color = pCount >= 2 ? DriftUITheme.EmeraldSuccess : DriftUITheme.BrightYellow;
            }

            NetworkScoreManager scores = NetworkScoreManager.Instance;
            if (scores != null && scores.Object != null && scores.Object.IsValid)
            {
                NetworkPlayerData s0 = scores.GetSlot(0);
                NetworkPlayerData s1 = scores.GetSlot(1);

                PopulateStructuredPlayerCard(
                    s0, isHostCard: true,
                    hostDriverNameText, hostReadyBadgeBg, hostReadyBadgeText, hostCarPreviewImage, hostCarNameText);
                PopulateStructuredPlayerCard(
                    s1, isHostCard: false,
                    guestDriverNameText, guestReadyBadgeBg, guestReadyBadgeText, guestCarPreviewImage, guestCarNameText);

                if (hostSlotCardText != null)
                    hostSlotCardText.text = FormatLobbySlotText("HOST (PLAYER 1)", s0, isHostCard: true);
                if (guestSlotCardText != null)
                    guestSlotCardText.text = FormatLobbySlotText("GUEST (PLAYER 2)", s1, isHostCard: false);
            }
            else
            {
                PopulateDisconnectedCard(true, "Synchronizing...", hostDriverNameText, hostReadyBadgeBg, hostReadyBadgeText, hostCarPreviewImage, hostCarNameText);
                PopulateDisconnectedCard(false, "Waiting for Rival...", guestDriverNameText, guestReadyBadgeBg, guestReadyBadgeText, guestCarPreviewImage, guestCarNameText);

                if (hostSlotCardText != null) hostSlotCardText.text = "HOST (PLAYER 1)\nSynchronizing room state...";
                if (guestSlotCardText != null) guestSlotCardText.text = "GUEST (PLAYER 2)\nWaiting for opponent to join...";
            }

            NetworkPlayer localPlayer = NetworkPlayer.Local;
            if (localPlayer != null)
            {
                bool localHatch = localPlayer.SelectedCarVariant == 1;
                if (lobbySelectSedanButton != null)
                {
                    Image img = lobbySelectSedanButton.GetComponent<Image>();
                    if (img != null) img.color = !localHatch ? DriftUITheme.ElectricCyan : DriftUITheme.ButtonNeutral;
                    TMP_Text lbl = lobbySelectSedanButton.GetComponentInChildren<TMP_Text>();
                    if (lbl != null) lbl.color = !localHatch ? DriftUITheme.TextDarkOnBright : DriftUITheme.TextPrimary;
                }
                if (lobbySelectHatchbackButton != null)
                {
                    Image img = lobbySelectHatchbackButton.GetComponent<Image>();
                    if (img != null) img.color = localHatch ? DriftUITheme.ElectricCyan : DriftUITheme.ButtonNeutral;
                    TMP_Text lbl = lobbySelectHatchbackButton.GetComponentInChildren<TMP_Text>();
                    if (lbl != null) lbl.color = localHatch ? DriftUITheme.TextDarkOnBright : DriftUITheme.TextPrimary;
                }

                if (toggleReadyButtonLabel != null)
                {
                    toggleReadyButtonLabel.text = localPlayer.IsReady ? "READY ✓" : "READY UP";
                    toggleReadyButtonLabel.color = localPlayer.IsReady ? DriftUITheme.TextDarkOnBright : DriftUITheme.TextPrimary;
                }
                if (toggleReadyButton != null)
                {
                    Image rImg = toggleReadyButton.GetComponent<Image>();
                    if (rImg != null) rImg.color = localPlayer.IsReady ? DriftUITheme.EmeraldSuccess : new Color(0.26f, 0.34f, 0.48f, 0.96f);
                }
            }

            if (hostStartMatchButton != null)
            {
                bool isHost = sm.IsHost;
                hostStartMatchButton.gameObject.SetActive(isHost);
                if (isHost)
                {
                    bool canStart = NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.CanHostStartMatch(false);
                    hostStartMatchButton.interactable = canStart;
                    if (hostStartMatchButtonLabel != null)
                    {
                        hostStartMatchButtonLabel.text = canStart
                            ? "START MATCH"
                            : (pCount < 2 ? "WAITING (1/2)" : "AWAITING READY");
                    }
                }
            }
        }

        private void PopulateStructuredPlayerCard(
            NetworkPlayerData slot,
            bool isHostCard,
            TMP_Text nameText,
            Image readyBg,
            TMP_Text readyText,
            Image carImage,
            TMP_Text carNameText)
        {
            if (!slot.IsConnected)
            {
                PopulateDisconnectedCard(
                    isHostCard,
                    isHostCard ? "Connecting..." : "Waiting for Rival...",
                    nameText, readyBg, readyText, carImage, carNameText);
                return;
            }

            string driverName = string.IsNullOrWhiteSpace(slot.DisplayName.ToString())
                ? (isHostCard ? "DriverA" : "DriverB")
                : slot.DisplayName.ToString();

            if (nameText != null)
            {
                nameText.text = driverName;
                nameText.color = DriftUITheme.TextPrimary;
            }

            if (readyBg != null)
                readyBg.color = slot.IsReady ? DriftUITheme.EmeraldSuccess : new Color(0.22f, 0.30f, 0.44f, 0.95f);
            if (readyText != null)
            {
                readyText.text = slot.IsReady ? "READY ✓" : "NOT READY";
                readyText.color = slot.IsReady ? DriftUITheme.TextDarkOnBright : DriftUITheme.TextSecondary;
            }

            bool isHatch = slot.SelectedCarVariant == 1;
            if (carImage != null)
            {
                Sprite sp = isHatch ? hatchbackPreviewSprite : sedanPreviewSprite;
                if (sp != null) carImage.sprite = sp;
                carImage.color = Color.white;
            }
            if (carNameText != null)
            {
                carNameText.text = isHatch ? "SPORTS HATCHBACK" : "SPORTS SEDAN";
                carNameText.color = DriftUITheme.TextPrimary;
            }
        }

        private void PopulateDisconnectedCard(
            bool isHostCard,
            string placeholder,
            TMP_Text nameText,
            Image readyBg,
            TMP_Text readyText,
            Image carImage,
            TMP_Text carNameText)
        {
            if (nameText != null)
            {
                nameText.text = placeholder;
                nameText.color = DriftUITheme.TextMuted;
            }
            if (readyBg != null)
                readyBg.color = new Color(0.14f, 0.20f, 0.32f, 0.85f);
            if (readyText != null)
            {
                readyText.text = "WAITING";
                readyText.color = DriftUITheme.TextMuted;
            }
            if (carImage != null)
            {
                if (sedanPreviewSprite != null) carImage.sprite = sedanPreviewSprite;
                carImage.color = new Color(1f, 1f, 1f, 0.20f);
            }
            if (carNameText != null)
            {
                carNameText.text = isHostCard ? "SELECTING..." : "OPEN SLOT";
                carNameText.color = DriftUITheme.TextMuted;
            }
        }

        private static string FormatLobbySlotText(string roleTitle, NetworkPlayerData slot, bool isHostCard)
        {
            if (!slot.IsConnected)
                return roleTitle + "\nDriver: --\nStatus: WAITING FOR PLAYER...\nVehicle: --\nReady: --";

            string driverName = string.IsNullOrWhiteSpace(slot.DisplayName.ToString())
                ? (isHostCard ? "HOST DRIVER" : "GUEST DRIVER")
                : slot.DisplayName.ToString();
            string carName = slot.SelectedCarVariant == 1 ? "Sports Hatchback" : "Sports Sedan";
            string readyStr = slot.IsReady ? "<color=#20F088>READY</color>" : "<color=#FFE438>NOT READY</color>";

            return string.Format(
                "{0}\nDriver: <color=#19ECFF>{1}</color>\nStatus: CONNECTED\nVehicle: {2}\nReady: {3}",
                roleTitle, driverName, carName, readyStr);
        }

        private void ApplyEnteredPlayerName()
        {
            if (playerNameInputField == null)
                return;

            GameSettingsManager.SetPlayerDisplayName(playerNameInputField.text, persistNow: true);
            playerNameInputField.text = GameSettingsManager.PlayerDisplayName;

            if (NetworkPlayer.Local != null)
                NetworkPlayer.Local.RequestSetPlayerName(GameSettingsManager.PlayerDisplayName);
        }

        private void WireButtons()
        {
            if (openMultiplayerButton != null)
                openMultiplayerButton.onClick.AddListener(() => ShowMultiplayerPanel(true));

            if (backToSoloMenuButton != null)
            {
                backToSoloMenuButton.onClick.AddListener(async () =>
                {
                    if (NetworkSessionManager.Instance != null && NetworkSessionManager.Instance.HasActiveRunner)
                        await NetworkSessionManager.Instance.LeaveRoomAsync(false);
                    ShowMultiplayerPanel(false);
                });
            }

            if (copyRoomCodeButton != null)
                copyRoomCodeButton.onClick.AddListener(CopyActiveRoomCodeToClipboard);

            if (playerNameInputField != null)
                playerNameInputField.onEndEdit.AddListener(_ => ApplyEnteredPlayerName());

            if (saveAppIdButton != null)
            {
                saveAppIdButton.onClick.AddListener(() =>
                {
                    string entered = appIdInputField != null ? appIdInputField.text : string.Empty;
                    if (NetworkBootstrap.SaveLocalAppId(entered))
                    {
                        if (appIdInputField != null) appIdInputField.text = string.Empty;
                        RefreshAppIdStatus();
                        if (connectionStatusText != null)
                        {
                            connectionStatusText.text = "STATUS: Saved local Fusion App ID. Ready to connect!";
                            connectionStatusText.color = DriftUITheme.EmeraldSuccess;
                        }
                    }
                    else if (connectionStatusText != null)
                    {
                        connectionStatusText.text = "ALERT: App ID must be a valid GUID from Photon Dashboard.";
                        connectionStatusText.color = DriftUITheme.FailureRed;
                    }
                });
            }

            if (createRoomButton != null)
            {
                createRoomButton.onClick.AddListener(() =>
                {
                    if (NetworkSessionManager.Instance == null) return;
                    ApplyEnteredPlayerName();
                    string customCode = roomCodeInputField != null ? roomCodeInputField.text : string.Empty;
                    _ = NetworkSessionManager.Instance.CreateRoomAsync(customCode, true);
                });
            }

            if (quickMatchButton != null)
            {
                quickMatchButton.onClick.AddListener(() =>
                {
                    if (NetworkSessionManager.Instance == null) return;
                    ApplyEnteredPlayerName();
                    _ = NetworkSessionManager.Instance.QuickMatchAsync();
                });
            }

            if (joinByCodeButton != null)
            {
                joinByCodeButton.onClick.AddListener(() =>
                {
                    if (NetworkSessionManager.Instance == null) return;
                    ApplyEnteredPlayerName();
                    string code = roomCodeInputField != null ? roomCodeInputField.text : string.Empty;
                    _ = NetworkSessionManager.Instance.JoinRoomByCodeAsync(code);
                });
            }

            if (lobbySelectSedanButton != null)
            {
                lobbySelectSedanButton.onClick.AddListener(() =>
                {
                    SoloSessionConfig.SelectedVehicleVariantIndex = 0;
                    SoloSessionConfig.HasExplicitSelection = true;
                    if (NetworkPlayer.Local != null)
                        NetworkPlayer.Local.RequestSelectCarVariant(0);
                });
            }

            if (lobbySelectHatchbackButton != null)
            {
                lobbySelectHatchbackButton.onClick.AddListener(() =>
                {
                    SoloSessionConfig.SelectedVehicleVariantIndex = 1;
                    SoloSessionConfig.HasExplicitSelection = true;
                    if (NetworkPlayer.Local != null)
                        NetworkPlayer.Local.RequestSelectCarVariant(1);
                });
            }

            if (toggleReadyButton != null)
            {
                toggleReadyButton.onClick.AddListener(() =>
                {
                    if (NetworkPlayer.Local != null)
                        NetworkPlayer.Local.RequestSetReady(!NetworkPlayer.Local.IsReady);
                });
            }

            if (hostStartMatchButton != null)
            {
                hostStartMatchButton.onClick.AddListener(() =>
                {
                    if (NetworkMatchManager.Instance != null)
                        NetworkMatchManager.Instance.HostRequestStartMatchFromLobby(false);
                });
            }

            if (leaveRoomButton != null)
            {
                leaveRoomButton.onClick.AddListener(() =>
                {
                    if (NetworkSessionManager.Instance != null)
                        _ = NetworkSessionManager.Instance.LeaveRoomAsync(false);
                });
            }
        }
    }
}
