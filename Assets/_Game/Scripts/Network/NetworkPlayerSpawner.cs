using System.Collections.Generic;
using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative spawner for NetworkPlayer lobby entities, the singleton NetworkMatchManager rig,
    /// and each player's chosen vehicle variant (Sports Sedan vs. Sports Hatchback) inside City.unity.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkPlayerSpawner : MonoBehaviour
    {
        [Header("Registered Fusion NetworkObject Prefabs")]
        [SerializeField] private NetworkObject networkMatchManagerPrefab;
        [SerializeField] private NetworkObject networkPlayerPrefab;
        [SerializeField] private NetworkObject sedanCarPrefab;
        [SerializeField] private NetworkObject hatchbackCarPrefab;

        [Header("City 1v1 Starting Grid (Central South Avenue Facing +Z)")]
        [SerializeField] private Vector3 slot0SpawnPos = new Vector3(2.4f, 0.05f, -36.0f);
        [SerializeField] private Vector3 slot1SpawnPos = new Vector3(-2.4f, 0.05f, -36.0f);
        [SerializeField] private Vector3 spawnEulerAngles = Vector3.zero;

        private readonly Dictionary<PlayerRef, NetworkPlayer> _hostPlayers = new Dictionary<PlayerRef, NetworkPlayer>(4);
        private readonly Dictionary<PlayerRef, NetworkCarController> _spawnedCars = new Dictionary<PlayerRef, NetworkCarController>(4);

        public IReadOnlyDictionary<PlayerRef, NetworkCarController> SpawnedCars => _spawnedCars;

        public void OnHostPlayerJoined(NetworkRunner runner, PlayerRef player)
        {
            if (runner == null || !runner.IsServer)
                return;

            // Ensure singleton NetworkMatchManager rig exists as soon as the Host starts the session
            if (NetworkMatchManager.Instance == null && networkMatchManagerPrefab != null)
            {
                NetworkObject matchObj = runner.Spawn(networkMatchManagerPrefab, Vector3.zero, Quaternion.identity, PlayerRef.None);
                DontDestroyOnLoad(matchObj.gameObject);
            }

            if (_hostPlayers.ContainsKey(player) || networkPlayerPrefab == null)
                return;

            int assignedSlot = AssignFreeSlot(runner, player);
            if (assignedSlot < 0)
                return;

            bool isHostSlot = (player == runner.LocalPlayer);
            PlayerRef auth = IsConnectedPlayer(runner, player) ? player : PlayerRef.None;
            NetworkObject playerObj = runner.Spawn(
                networkPlayerPrefab,
                Vector3.zero,
                Quaternion.identity,
                auth,
                (r, obj) =>
                {
                    NetworkPlayer np = obj.GetComponent<NetworkPlayer>();
                    if (np != null)
                    {
                        np.OwnerPlayer = player;
                        np.SlotIndex = assignedSlot;
                        np.IsHostPlayer = isHostSlot;
                        np.SelectedCarVariant = assignedSlot == 0 ? 0 : 1; // Distinct default cars in lobby
                        np.IsReady = false;
                        np.PlayerName = isHostSlot ? "HOST" : "GUEST";
                    }
                }
            );

            NetworkPlayer spawnedPlayer = playerObj.GetComponent<NetworkPlayer>();
            _hostPlayers[player] = spawnedPlayer;

            if (NetworkScoreManager.Instance != null && spawnedPlayer != null)
                NetworkScoreManager.Instance.HostRegisterPlayerJoin(spawnedPlayer);
        }

        public void OnHostPlayerLeft(NetworkRunner runner, PlayerRef player)
        {
            if (runner == null || !runner.IsServer)
                return;

            if (_spawnedCars.TryGetValue(player, out NetworkCarController car) && car != null && car.Object != null)
            {
                runner.Despawn(car.Object);
            }
            _spawnedCars.Remove(player);

            if (_hostPlayers.TryGetValue(player, out NetworkPlayer np))
            {
                int slot = np != null ? np.SlotIndex : -1;
                if (np != null && np.Object != null)
                    runner.Despawn(np.Object);
                _hostPlayers.Remove(player);

                if (NetworkScoreManager.Instance != null && slot >= 0)
                    NetworkScoreManager.Instance.HostHandleSlotDisconnected(slot);
            }
        }

        public void SpawnMatchVehiclesForAllPlayers(NetworkRunner runner)
        {
            if (runner == null || !runner.IsServer)
                return;

            DespawnAllVehicles(runner);

            Quaternion rot = Quaternion.Euler(spawnEulerAngles);
            foreach (var kv in _hostPlayers)
            {
                PlayerRef pRef = kv.Key;
                NetworkPlayer np = kv.Value;
                if (np == null)
                    continue;

                Vector3 pos = GetSlotSpawnPosition(np.SlotIndex);
                NetworkObject prefabToSpawn = (np.SelectedCarVariant == 1 && hatchbackCarPrefab != null)
                    ? hatchbackCarPrefab
                    : sedanCarPrefab;

                if (prefabToSpawn == null)
                    continue;

                PlayerRef auth = IsConnectedPlayer(runner, pRef) ? pRef : PlayerRef.None;
                NetworkObject carObj = runner.Spawn(
                    prefabToSpawn,
                    pos,
                    rot,
                    auth,
                    (r, obj) =>
                    {
                        NetworkCarController ncc = obj.GetComponent<NetworkCarController>();
                        if (ncc != null)
                        {
                            ncc.OwnerPlayer = pRef;
                            ncc.SlotIndex = np.SlotIndex;
                            ncc.CarVariantIndex = np.SelectedCarVariant;
                            ncc.AssignedSpawnPos = pos;
                            ncc.AssignedSpawnRot = rot;
                        }
                    }
                );

                if (auth != PlayerRef.None)
                    runner.SetPlayerObject(pRef, carObj);
                np.ActiveVehicleObject = carObj;

                NetworkCarController controller = carObj.GetComponent<NetworkCarController>();
                if (controller != null)
                    _spawnedCars[pRef] = controller;
            }
        }

        public void ResetAllVehiclesToStartingGrid()
        {
            Quaternion rot = Quaternion.Euler(spawnEulerAngles);
            foreach (var kv in _spawnedCars)
            {
                NetworkCarController car = kv.Value;
                if (car == null)
                    continue;

                Vector3 pos = GetSlotSpawnPosition(car.SlotIndex);
                car.HostTeleportAndReset(pos, rot);
            }
        }

        public void DespawnAllVehicles(NetworkRunner runner)
        {
            if (runner == null || !runner.IsServer)
                return;

            foreach (var kv in _spawnedCars)
            {
                if (kv.Value != null && kv.Value.Object != null)
                    runner.Despawn(kv.Value.Object);
            }
            _spawnedCars.Clear();
        }

        public Vector3 GetSlotSpawnPosition(int slotIndex)
        {
            return slotIndex == 1 ? slot1SpawnPos : slot0SpawnPos;
        }

        private int AssignFreeSlot(NetworkRunner runner, PlayerRef joiningPlayer)
        {
            if (joiningPlayer == runner.LocalPlayer)
                return 0;

            bool slot0Used = false;
            bool slot1Used = false;
            foreach (var kv in _hostPlayers)
            {
                if (kv.Value == null) continue;
                if (kv.Value.SlotIndex == 0) slot0Used = true;
                if (kv.Value.SlotIndex == 1) slot1Used = true;
            }

            if (!slot0Used) return 0;
            if (!slot1Used) return 1;
            return -1;
        }

        private static bool IsConnectedPlayer(NetworkRunner runner, PlayerRef candidate)
        {
            if (runner == null || candidate == PlayerRef.None)
                return false;

            foreach (PlayerRef active in runner.ActivePlayers)
            {
                if (active == candidate)
                    return true;
            }
            return false;
        }
    }
}
