using System.Collections.Generic;
using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Replicated per-player session participant object (Host = Slot 0, Guest = Slot 1).
    /// Clients request car selection and ready toggles via InputAuthority->StateAuthority RPCs;
    /// the Host validates all changes and updates NetworkScoreManager's authoritative slot table.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkPlayer : NetworkBehaviour
    {
        private static readonly Dictionary<PlayerRef, NetworkPlayer> ActivePlayersByRef = new Dictionary<PlayerRef, NetworkPlayer>(4);

        [Networked] public PlayerRef OwnerPlayer { get; set; }
        [Networked] public int SlotIndex { get; set; }
        [Networked] public NetworkBool IsHostPlayer { get; set; }
        [Networked] public int SelectedCarVariant { get; set; }
        [Networked] public NetworkBool IsReady { get; set; }
        [Networked] public NetworkString<_16> PlayerName { get; set; }
        [Networked] public NetworkObject ActiveVehicleObject { get; set; }

        public static IReadOnlyDictionary<PlayerRef, NetworkPlayer> ActivePlayers => ActivePlayersByRef;
        public static NetworkPlayer Local { get; private set; }

        public override void Spawned()
        {
            DontDestroyOnLoad(gameObject);
            ActivePlayersByRef[OwnerPlayer] = this;

            if (Object.HasInputAuthority)
            {
                Local = this;
                string custom = GameSettingsManager.PlayerDisplayName;
                string defaultName = (!string.IsNullOrEmpty(custom) && custom != "DRIVER")
                    ? custom
                    : (IsHostPlayer ? "HOST DRIVER" : "GUEST DRIVER");
                RPC_SetPlayerName(defaultName);

                if (SoloSessionConfig.HasExplicitSelection)
                    RPC_SelectCarVariant(SoloSessionConfig.SelectedVehicleVariantIndex);
            }
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (ActivePlayersByRef.TryGetValue(OwnerPlayer, out NetworkPlayer existing) && existing == this)
                ActivePlayersByRef.Remove(OwnerPlayer);

            if (Local == this)
                Local = null;
        }

        public static bool TryGet(PlayerRef playerRef, out NetworkPlayer player)
        {
            return ActivePlayersByRef.TryGetValue(playerRef, out player) && player != null;
        }

        public static void ClearStaticRegistry()
        {
            ActivePlayersByRef.Clear();
            Local = null;
        }

        public void RequestSelectCarVariant(int variantIndex)
        {
            if (Object != null && Object.HasInputAuthority)
            {
                RPC_SelectCarVariant(Mathf.Clamp(variantIndex, 0, 1));
            }
        }

        public void RequestSetReady(bool ready)
        {
            if (Object != null && Object.HasInputAuthority)
            {
                RPC_SetReady(ready);
            }
        }

        public void RequestSetPlayerName(string rawName)
        {
            if (Object != null && Object.HasInputAuthority)
            {
                string clean = GameSettingsManager.SanitizeDisplayName(rawName);
                RPC_SetPlayerName(clean);
            }
        }

        [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
        public void RPC_SelectCarVariant(int variantIndex)
        {
            // Host rejects vehicle changes once match has left the Lobby
            if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.Phase != NetworkMatchPhase.Lobby)
                return;

            SelectedCarVariant = Mathf.Clamp(variantIndex, 0, 1);
            if (NetworkScoreManager.Instance != null)
                NetworkScoreManager.Instance.HostSyncLobbySlot(this);
        }

        [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
        public void RPC_SetReady(NetworkBool ready)
        {
            if (NetworkMatchManager.Instance != null && NetworkMatchManager.Instance.Phase != NetworkMatchPhase.Lobby)
                return;

            IsReady = ready;
            if (NetworkScoreManager.Instance != null)
                NetworkScoreManager.Instance.HostSyncLobbySlot(this);
        }

        [Rpc(RpcSources.InputAuthority, RpcTargets.StateAuthority)]
        public void RPC_SetPlayerName(NetworkString<_16> name)
        {
            if (string.IsNullOrWhiteSpace(name.ToString()))
                return;

            PlayerName = name;
            if (NetworkScoreManager.Instance != null)
                NetworkScoreManager.Instance.HostSyncLobbySlot(this);
        }
    }
}
