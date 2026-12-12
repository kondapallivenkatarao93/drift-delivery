using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative scoreboard, delivery counter, drift score aggregator, and winner/draw evaluator.
    /// Enforces exact Phase 5 rules:
    /// - First player to 5 deliveries wins immediately.
    /// - At 0:00 timeout, higher delivery count wins; equal delivery counts result in a Draw.
    /// - Duplicate or simultaneous delivery requests for the same contract ID are rejected.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkScoreManager : NetworkBehaviour
    {
        public const int TargetDeliveriesToWin = 5;
        public const int PickupRewardPoints = 100;
        public const int DeliveryRewardPoints = 500;

        public static NetworkScoreManager Instance { get; private set; }

        [Networked, Capacity(2)] public NetworkArray<NetworkPlayerData> PlayerSlots => default;
        [Networked] public NetworkMatchOutcome Outcome { get; set; } = NetworkMatchOutcome.None;
        [Networked] public PlayerRef WinningPlayer { get; set; } = PlayerRef.None;

        private int _lastAwardedContractId = -1;

        public override void Spawned()
        {
            Instance = this;
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (Instance == this)
                Instance = null;
        }

        public NetworkPlayerData GetSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= 2)
                return default;
            return PlayerSlots.Get(slotIndex);
        }

        public bool TryGetPlayerSlot(PlayerRef player, out NetworkPlayerData data)
        {
            for (int i = 0; i < 2; i++)
            {
                NetworkPlayerData slot = PlayerSlots.Get(i);
                if (slot.IsConnected && slot.Player == player)
                {
                    data = slot;
                    return true;
                }
            }

            data = default;
            return false;
        }

        public bool TryGetOpponentSlot(PlayerRef localPlayer, out NetworkPlayerData opponentData)
        {
            for (int i = 0; i < 2; i++)
            {
                NetworkPlayerData slot = PlayerSlots.Get(i);
                if (slot.IsConnected && slot.Player != localPlayer)
                {
                    opponentData = slot;
                    return true;
                }
            }

            opponentData = default;
            return false;
        }

        public bool AreBothPlayersConnectedAndReady()
        {
            NetworkPlayerData s0 = PlayerSlots.Get(0);
            NetworkPlayerData s1 = PlayerSlots.Get(1);
            return s0.IsConnected && s1.IsConnected && s0.IsReady && s1.IsReady;
        }

        // =====================================================================
        // HOST-ONLY AUTHORITATIVE SCORE & WINNER MUTATORS
        // =====================================================================

        public void HostRegisterPlayerJoin(NetworkPlayer np)
        {
            if (!Object.HasStateAuthority || np == null || np.SlotIndex < 0 || np.SlotIndex >= 2)
                return;

            var data = new NetworkPlayerData
            {
                Player = np.OwnerPlayer,
                SlotIndex = np.SlotIndex,
                IsConnected = true,
                IsHost = np.IsHostPlayer,
                IsReady = np.IsReady,
                SelectedCarVariant = np.SelectedCarVariant,
                Deliveries = 0,
                Score = 0,
                Steals = 0,
                TotalDriftScore = 0,
                DisplayName = np.PlayerName
            };
            PlayerSlots.Set(np.SlotIndex, data);
        }

        public void HostSyncLobbySlot(NetworkPlayer np)
        {
            if (!Object.HasStateAuthority || np == null || np.SlotIndex < 0 || np.SlotIndex >= 2)
                return;

            NetworkPlayerData cur = PlayerSlots.Get(np.SlotIndex);
            cur.Player = np.OwnerPlayer;
            cur.SlotIndex = np.SlotIndex;
            cur.IsConnected = true;
            cur.IsHost = np.IsHostPlayer;
            cur.IsReady = np.IsReady;
            cur.SelectedCarVariant = np.SelectedCarVariant;
            cur.DisplayName = np.PlayerName;
            PlayerSlots.Set(np.SlotIndex, cur);
        }

        public void HostHandleSlotDisconnected(int slotIndex)
        {
            if (!Object.HasStateAuthority || slotIndex < 0 || slotIndex >= 2)
                return;

            NetworkPlayerData cur = PlayerSlots.Get(slotIndex);
            cur.IsConnected = false;
            cur.IsReady = false;
            PlayerSlots.Set(slotIndex, cur);
        }

        public void HostResetScoresForNewMatch()
        {
            if (!Object.HasStateAuthority)
                return;

            _lastAwardedContractId = -1;
            Outcome = NetworkMatchOutcome.None;
            WinningPlayer = PlayerRef.None;

            for (int i = 0; i < 2; i++)
            {
                NetworkPlayerData slot = PlayerSlots.Get(i);
                slot.Deliveries = 0;
                slot.Score = 0;
                slot.Steals = 0;
                slot.TotalDriftScore = 0;
                PlayerSlots.Set(i, slot);
            }
        }

        public void HostAwardPickup(PlayerRef player)
        {
            if (!Object.HasStateAuthority)
                return;

            int idx = FindSlotIndex(player);
            if (idx < 0)
                return;

            NetworkPlayerData slot = PlayerSlots.Get(idx);
            slot.Score += PickupRewardPoints;
            PlayerSlots.Set(idx, slot);
        }

        /// <summary>
        /// Awards delivery +1 and points strictly once per contractId. Returns true if player reached 5 deliveries!
        /// </summary>
        public bool HostAwardDeliveryAndCheckInstantWin(int contractId, PlayerRef carrier, out int newDeliveryCount)
        {
            newDeliveryCount = 0;
            if (!Object.HasStateAuthority || contractId <= 0 || _lastAwardedContractId == contractId)
                return false;

            int idx = FindSlotIndex(carrier);
            if (idx < 0)
                return false;

            _lastAwardedContractId = contractId;

            NetworkPlayerData slot = PlayerSlots.Get(idx);
            slot.Deliveries += 1;
            slot.Score += DeliveryRewardPoints;
            newDeliveryCount = slot.Deliveries;
            PlayerSlots.Set(idx, slot);

            if (slot.Deliveries >= TargetDeliveriesToWin)
            {
                WinningPlayer = carrier;
                Outcome = idx == 0 ? NetworkMatchOutcome.Slot0HostWins : NetworkMatchOutcome.Slot1GuestWins;
                return true;
            }

            return false;
        }

        public void HostRecordSteal(PlayerRef thief, int bonusPoints)
        {
            if (!Object.HasStateAuthority)
                return;

            int idx = FindSlotIndex(thief);
            if (idx < 0)
                return;

            NetworkPlayerData slot = PlayerSlots.Get(idx);
            slot.Steals += 1;
            slot.Score += Mathf.Max(0, bonusPoints);
            PlayerSlots.Set(idx, slot);
        }

        public void HostRecordPlayerDriftPoints(PlayerRef player, int deltaDriftPoints, int totalBankedDrift)
        {
            if (!Object.HasStateAuthority || deltaDriftPoints <= 0)
                return;

            int idx = FindSlotIndex(player);
            if (idx < 0)
                return;

            NetworkPlayerData slot = PlayerSlots.Get(idx);
            slot.TotalDriftScore = Mathf.Max(slot.TotalDriftScore, totalBankedDrift);
            slot.Score += deltaDriftPoints; // Banked drift contributes once to total player score
            PlayerSlots.Set(idx, slot);
        }

        public NetworkMatchOutcome HostEvaluateTimeoutWinner()
        {
            if (!Object.HasStateAuthority)
                return Outcome;

            NetworkPlayerData s0 = PlayerSlots.Get(0);
            NetworkPlayerData s1 = PlayerSlots.Get(1);

            if (s0.Deliveries > s1.Deliveries)
            {
                Outcome = NetworkMatchOutcome.Slot0HostWins;
                WinningPlayer = s0.Player;
            }
            else if (s1.Deliveries > s0.Deliveries)
            {
                Outcome = NetworkMatchOutcome.Slot1GuestWins;
                WinningPlayer = s1.Player;
            }
            else
            {
                Outcome = NetworkMatchOutcome.Draw;
                WinningPlayer = PlayerRef.None;
            }

            return Outcome;
        }

        public void HostResolveForfeitWin(PlayerRef departedPlayer)
        {
            if (!Object.HasStateAuthority)
                return;

            NetworkPlayerData s0 = PlayerSlots.Get(0);
            NetworkPlayerData s1 = PlayerSlots.Get(1);

            if (s1.Player == departedPlayer || !s1.IsConnected)
            {
                Outcome = NetworkMatchOutcome.Slot0WinsByForfeit;
                WinningPlayer = s0.Player;
            }
            else
            {
                Outcome = NetworkMatchOutcome.Slot1WinsByForfeit;
                WinningPlayer = s1.Player;
            }
        }

        private int FindSlotIndex(PlayerRef player)
        {
            for (int i = 0; i < 2; i++)
            {
                NetworkPlayerData s = PlayerSlots.Get(i);
                if (s.IsConnected && s.Player == player)
                    return i;
            }
            return -1;
        }
    }
}
