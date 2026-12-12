using UnityEngine;

namespace DriftDelivery
{
    public enum ObjectiveStage
    {
        None = 0,
        GoToPickup = 1,
        DeliverParcel = 2,
        Completed = 3,
        Failed = 4
    }

    /// <summary>
    /// Pure gameplay state object representing a single pickup-to-delivery contract.
    /// Guarantees single-time reward banking via IsRewardBanked.
    /// </summary>
    public sealed class DeliveryObjective
    {
        public int ContractNumber { get; private set; }
        public ObjectiveStage Stage { get; private set; }
        public DeliveryPoint PickupPoint { get; private set; }
        public DeliveryPoint DestinationPoint { get; private set; }
        public float AllocatedTimeSeconds { get; private set; }
        public float RouteStraightLineDistance { get; private set; }
        public float PickupTimestamp { get; private set; }
        public bool IsRewardBanked { get; private set; }

        public DeliveryPoint ActiveTargetPoint
        {
            get
            {
                if (Stage == ObjectiveStage.GoToPickup)
                    return PickupPoint;
                if (Stage == ObjectiveStage.DeliverParcel)
                    return DestinationPoint;
                return null;
            }
        }

        public Vector3 ActiveTargetPosition
        {
            get
            {
                DeliveryPoint pt = ActiveTargetPoint;
                return pt != null ? pt.InteractionPosition : Vector3.zero;
            }
        }

        public string ActiveTargetName
        {
            get
            {
                DeliveryPoint pt = ActiveTargetPoint;
                return pt != null ? pt.DisplayName : "None";
            }
        }

        public string ActiveTargetDistrict
        {
            get
            {
                DeliveryPoint pt = ActiveTargetPoint;
                return pt != null ? pt.DistrictName : string.Empty;
            }
        }

        public string ObjectiveTypeLabel
        {
            get
            {
                switch (Stage)
                {
                    case ObjectiveStage.GoToPickup:
                        return "PICK UP PARCEL";
                    case ObjectiveStage.DeliverParcel:
                        return "DELIVER PARCEL";
                    case ObjectiveStage.Completed:
                        return "DELIVERY COMPLETE";
                    case ObjectiveStage.Failed:
                        return "TIME EXPIRED";
                    default:
                        return "STANDBY";
                }
            }
        }

        public DeliveryObjective(int contractNumber, DeliveryPoint pickupPoint)
        {
            ContractNumber = contractNumber;
            PickupPoint = pickupPoint;
            Stage = ObjectiveStage.GoToPickup;
        }

        public bool TryBeginDelivery(DeliveryPoint destination, float timeLimitSeconds, float routeDistanceMeters, float nowTime)
        {
            if (Stage != ObjectiveStage.GoToPickup || destination == null)
                return false;

            DestinationPoint = destination;
            AllocatedTimeSeconds = Mathf.Max(1f, timeLimitSeconds);
            RouteStraightLineDistance = Mathf.Max(0f, routeDistanceMeters);
            PickupTimestamp = nowTime;
            Stage = ObjectiveStage.DeliverParcel;
            return true;
        }

        public bool TryMarkCompletedAndLockReward()
        {
            if (Stage != ObjectiveStage.DeliverParcel || IsRewardBanked)
                return false;

            IsRewardBanked = true;
            Stage = ObjectiveStage.Completed;
            return true;
        }

        public bool TryMarkFailed()
        {
            if (Stage != ObjectiveStage.DeliverParcel || IsRewardBanked)
                return false;

            IsRewardBanked = true;
            Stage = ObjectiveStage.Failed;
            return true;
        }
    }
}
