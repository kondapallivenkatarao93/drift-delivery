using Fusion;

namespace DriftDelivery.Network
{
    public enum NetworkMatchPhase : byte
    {
        Lobby = 0,
        PreStartCountdown = 1,
        Playing = 2,
        Finished = 3,
        OpponentDisconnected = 4
    }

    public enum NetworkMatchOutcome : byte
    {
        None = 0,
        Slot0HostWins = 1,
        Slot1GuestWins = 2,
        Draw = 3,
        Slot0WinsByForfeit = 4,
        Slot1WinsByForfeit = 5
    }

    public enum NetworkCarButtons
    {
        Handbrake = 0,
        ResetVehicle = 1
    }

    /// <summary>
    /// Compact Fusion network input struct polled from local InputAuthority and consumed by Host StateAuthority.
    /// </summary>
    public struct NetworkCarInputData : INetworkInput
    {
        public float Steer;
        public float Throttle;
        public float Brake;
        public NetworkButtons Buttons;
    }
}
