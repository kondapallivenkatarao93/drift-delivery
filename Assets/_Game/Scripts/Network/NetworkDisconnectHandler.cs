using System;
using Fusion;
using Fusion.Sockets;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Handles lobby disconnects, mid-match opponent forfeits, host departure/shutdown,
    /// connection timeouts, and failed room joins cleanly without stranding players on loading screens.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkDisconnectHandler : MonoBehaviour
    {
        public static string PendingMenuNoticeMessage { get; set; } = string.Empty;

        public event Action<string> OnDisconnectAlert;

        public void HandlePlayerLeft(NetworkRunner runner, PlayerRef departedPlayer)
        {
            if (runner == null)
                return;

            bool inCityMatch = SceneManager.GetActiveScene().name ==
                (NetworkSessionManager.Instance != null ? NetworkSessionManager.Instance.CitySceneName : "City");

            if (runner.IsServer)
            {
                if (inCityMatch && NetworkMatchManager.Instance != null)
                {
                    NetworkMatchManager.Instance.HostHandleOpponentDisconnected(departedPlayer);
                    OnDisconnectAlert?.Invoke("Opponent disconnected from the match.");
                }
                else
                {
                    OnDisconnectAlert?.Invoke("Guest left the lobby. Waiting for opponent...");
                }
            }
        }

        public void HandleDisconnectedFromServer(NetworkRunner runner, NetDisconnectReason reason)
        {
            string msg = "Host disconnected (" + reason + ") — match ended (host migration is not supported in Host Mode).";
            PendingMenuNoticeMessage = msg;
            OnDisconnectAlert?.Invoke(msg);

            if (NetworkSessionManager.Instance != null)
            {
                _ = NetworkSessionManager.Instance.LeaveRoomAsync(loadMainMenuIfInCity: true);
            }
        }

        public void HandleConnectFailed(NetConnectFailedReason reason)
        {
            string msg = "Unable to connect to host (" + reason + ").";
            PendingMenuNoticeMessage = msg;
            OnDisconnectAlert?.Invoke(msg);
        }

        public void HandleUnexpectedShutdown(ShutdownReason reason, string formattedOverride = null)
        {
            string readable = !string.IsNullOrWhiteSpace(formattedOverride)
                ? formattedOverride
                : NetworkSessionManager.FormatUnexpectedSessionEnd(reason);
            PendingMenuNoticeMessage = readable;
            OnDisconnectAlert?.Invoke(readable);

            string menuScene = NetworkSessionManager.Instance != null
                ? NetworkSessionManager.Instance.MainMenuSceneName
                : "MainMenu";

            if (SceneManager.GetActiveScene().name != menuScene && Application.CanStreamedLevelBeLoaded(menuScene))
            {
                Time.timeScale = 1f;
                SceneManager.LoadScene(menuScene);
            }
        }
    }
}
