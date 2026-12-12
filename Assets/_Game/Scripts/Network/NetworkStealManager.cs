using System;
using Fusion;
using UnityEngine;

namespace DriftDelivery.Network
{
    /// <summary>
    /// Host-authoritative Bump-to-Steal manager.
    /// Remote clients CANNOT request steals via RPC; the Host validates real vehicle-to-vehicle collisions,
    /// relative velocity, proximity, carrier status, post-pickup protection, post-steal protection, and steal cooldown.
    /// </summary>
    [DisallowMultipleComponent]
    public class NetworkStealManager : NetworkBehaviour
    {
        public static NetworkStealManager Instance { get; private set; }

        [SerializeField] private StealSettings stealSettings;

        [Networked] public TickTimer PickupProtectionTimer { get; set; }
        [Networked] public TickTimer StealProtectionTimer { get; set; }
        [Networked] public TickTimer StealCooldownTimer { get; set; }
        [Networked] public int TotalStealsInMatch { get; set; }

        public event Action<PlayerRef, PlayerRef, Vector3> OnStealExecutedClientEvent; // (thief, victim, worldPos)

        public StealSettings Settings => stealSettings;

        private void Awake()
        {
            if (stealSettings == null)
                stealSettings = ScriptableObject.CreateInstance<StealSettings>();
        }

        public override void Spawned()
        {
            Instance = this;
        }

        public override void Despawned(NetworkRunner runner, bool hasState)
        {
            if (Instance == this)
                Instance = null;
        }

        public bool IsCarrierProtected()
        {
            if (Runner == null)
                return false;

            return !PickupProtectionTimer.ExpiredOrNotRunning(Runner) ||
                   !StealProtectionTimer.ExpiredOrNotRunning(Runner);
        }

        public bool IsStealOnCooldown()
        {
            if (Runner == null)
                return false;

            return !StealCooldownTimer.ExpiredOrNotRunning(Runner);
        }

        public float RemainingProtectionSeconds()
        {
            if (Runner == null)
                return 0f;

            float p1 = PickupProtectionTimer.RemainingTime(Runner) ?? 0f;
            float p2 = StealProtectionTimer.RemainingTime(Runner) ?? 0f;
            return Mathf.Max(p1, p2);
        }

        public float RemainingCooldownSeconds()
        {
            if (Runner == null)
                return 0f;

            return StealCooldownTimer.RemainingTime(Runner) ?? 0f;
        }

        public void HostApplyPostPickupProtection()
        {
            if (!Object.HasStateAuthority || Runner == null)
                return;

            if (stealSettings.protectionAfterPickupSeconds > 0.01f)
            {
                PickupProtectionTimer = TickTimer.CreateFromSeconds(Runner, stealSettings.protectionAfterPickupSeconds);
            }
        }

        public void HostResetTimers()
        {
            if (!Object.HasStateAuthority)
                return;

            PickupProtectionTimer = TickTimer.None;
            StealProtectionTimer = TickTimer.None;
            StealCooldownTimer = TickTimer.None;
            TotalStealsInMatch = 0;
        }

        /// <summary>
        /// Validates a genuine Host-side physics collision between two networked vehicles and executes
        /// authoritative parcel transfer if all speed, distance, carrier, protection, and cooldown rules pass.
        /// </summary>
        public bool HostEvaluateVehicleCollision(
            NetworkCarController carA,
            NetworkCarController carB,
            float collisionImpactSpeedMs,
            Vector3 contactPoint)
        {
            if (!Object.HasStateAuthority || Runner == null || !Runner.IsServer)
                return false;

            if (carA == null || carB == null || carA == carB)
                return false;

            if (NetworkMatchManager.Instance == null || NetworkMatchManager.Instance.Phase != NetworkMatchPhase.Playing)
                return false;

            NetworkParcel parcel = NetworkParcel.Instance;
            if (parcel == null || !parcel.IsSpawnedInMatch || !parcel.IsCarried)
                return false;

            PlayerRef currentCarrier = parcel.CurrentCarrier;
            if (currentCarrier == PlayerRef.None)
                return false;

            // Identify victim (must carry parcel) and attacker (must NOT carry parcel)
            NetworkCarController victimCar = null;
            NetworkCarController thiefCar = null;

            if (carA.OwnerPlayer == currentCarrier && carB.OwnerPlayer != currentCarrier)
            {
                victimCar = carA;
                thiefCar = carB;
            }
            else if (carB.OwnerPlayer == currentCarrier && carA.OwnerPlayer != currentCarrier)
            {
                victimCar = carB;
                thiefCar = carA;
            }
            else
            {
                return false;
            }

            if (thiefCar.OwnerPlayer == PlayerRef.None)
                return false;

            // 1. Respect cooldown & post-pickup / post-steal protection periods
            if (IsStealOnCooldown() || IsCarrierProtected())
                return false;

            // 2. Verify genuine vehicle proximity
            float centerDistance = Vector3.Distance(victimCar.transform.position, thiefCar.transform.position);
            if (centerDistance > stealSettings.maxStealDistanceMeters)
                return false;

            // 3. Verify collision impact speed & relative velocity thresholds
            float rbRelSpeed = (thiefCar.NetLinearVelocity - victimCar.NetLinearVelocity).magnitude;
            float effectiveImpact = Mathf.Max(collisionImpactSpeedMs, rbRelSpeed);

            if (collisionImpactSpeedMs < stealSettings.minCollisionImpactSpeedMs &&
                rbRelSpeed < stealSettings.minRelativeVelocityMs)
            {
                return false;
            }

            if (effectiveImpact < stealSettings.minCollisionImpactSpeedMs)
                return false;

            // Lock cooldown & protection timers FIRST so dual OnCollisionEnter callbacks on carA & carB cannot double-steal!
            if (stealSettings.stealCooldownSeconds > 0.01f)
                StealCooldownTimer = TickTimer.CreateFromSeconds(Runner, stealSettings.stealCooldownSeconds);

            if (stealSettings.protectionAfterStealSeconds > 0.01f)
                StealProtectionTimer = TickTimer.CreateFromSeconds(Runner, stealSettings.protectionAfterStealSeconds);

            PlayerRef thief = thiefCar.OwnerPlayer;
            PlayerRef victim = victimCar.OwnerPlayer;

            if (stealSettings.dropParcelInsteadOfDirectTransfer)
            {
                Vector3 dropPos = contactPoint;
                dropPos.y = 0.02f;
                parcel.HostDropParcelAt(dropPos);
                if (NetworkMatchManager.Instance != null)
                    NetworkMatchManager.Instance.HostHandleParcelDroppedLoose(dropPos);
            }
            else
            {
                if (!parcel.HostTryAssignCarrier(thief))
                    return false;
            }

            TotalStealsInMatch++;
            if (NetworkScoreManager.Instance != null)
            {
                NetworkScoreManager.Instance.HostRecordSteal(thief, stealSettings.stealScoreBonus);
            }

            RPC_BroadcastParcelStolen(thief, victim, contactPoint);
            return true;
        }

        [Rpc(RpcSources.StateAuthority, RpcTargets.All)]
        public void RPC_BroadcastParcelStolen(PlayerRef thiefPlayer, PlayerRef victimPlayer, Vector3 contactWorldPos)
        {
            OnStealExecutedClientEvent?.Invoke(thiefPlayer, victimPlayer, contactWorldPos);

            if (NetworkMatchManager.Instance != null)
                NetworkMatchManager.Instance.ClientPlayStealEffects(thiefPlayer, victimPlayer, contactWorldPos);
        }
    }
}
