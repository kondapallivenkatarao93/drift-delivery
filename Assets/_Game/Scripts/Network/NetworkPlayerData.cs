using Fusion;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Replicated per-slot scoreboard and lobby state struct owned strictly by Host StateAuthority.
    /// </summary>
    public struct NetworkPlayerData : INetworkStruct
    {
        public PlayerRef Player;
        public int SlotIndex;
        public NetworkBool IsConnected;
        public NetworkBool IsHost;
        public NetworkBool IsReady;
        public int SelectedCarVariant; // 0 = Sports Sedan, 1 = Sports Hatchback
        public int Deliveries;
        public int Score;
        public int Steals;
        public int TotalDriftScore;
        public NetworkString<_16> DisplayName;
    }
}
