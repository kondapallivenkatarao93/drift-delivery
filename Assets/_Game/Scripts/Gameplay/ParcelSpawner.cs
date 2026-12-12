using System;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Manages the reusable pooled PickupZone and 3D Parcel instance, handles arming pickup locations,
    /// and attaches/transfers the collected parcel onto the active vehicle's ParcelAttachment transform.
    /// </summary>
    [DisallowMultipleComponent]
    public class ParcelSpawner : MonoBehaviour
    {
        public const string AttachmentChildName = "ParcelAttachment";

        [Header("Prefabs / Scene References")]
        [SerializeField] private PickupZone pickupZonePrefab;
        [SerializeField] private Parcel parcelPrefab;
        [SerializeField] private PickupZone pooledPickupZone;
        [SerializeField] private Parcel pooledParcel;

        public event Action<DeliveryPoint, CarController, Parcel> OnParcelCollected;

        private Func<CarController, bool> _activeCarFilter;

        public PickupZone ActivePickupZone => pooledPickupZone;
        public Parcel ActiveParcel => pooledParcel;
        public bool IsPickupActive => pooledPickupZone != null && pooledPickupZone.IsArmed;
        public bool IsParcelAttachedToVehicle => pooledParcel != null && pooledParcel.IsAttachedOrAttaching;

        public void Initialize(Func<CarController, bool> isActivePlayerVehicle)
        {
            _activeCarFilter = isActivePlayerVehicle;
            EnsurePooledInstances();

            if (pooledPickupZone != null)
            {
                pooledPickupZone.ConfigureVehicleFilter(_activeCarFilter);
                pooledPickupZone.OnParcelPickedUp -= HandlePickupZoneTriggered;
                pooledPickupZone.OnParcelPickedUp += HandlePickupZoneTriggered;
                pooledPickupZone.DisarmAndHide();
            }

            if (pooledParcel != null)
            {
                pooledParcel.HideAndReset();
            }
        }

        private void OnDestroy()
        {
            if (pooledPickupZone != null)
                pooledPickupZone.OnParcelPickedUp -= HandlePickupZoneTriggered;
        }

        public void SpawnParcelAtPoint(DeliveryPoint pickupPoint)
        {
            if (pickupPoint == null)
                return;

            EnsurePooledInstances();
            if (pooledPickupZone == null || pooledParcel == null)
                return;

            pooledPickupZone.ConfigureVehicleFilter(_activeCarFilter);
            pooledPickupZone.ArmAtPoint(pickupPoint);
            pooledParcel.PresentAtPickup(pickupPoint.InteractionPosition);
        }

        public void TransferAttachedParcelToVehicle(CarController newVehicle)
        {
            if (newVehicle == null || pooledParcel == null || !pooledParcel.IsAttachedOrAttaching)
                return;

            Transform target = ResolveOrCreateAttachmentTransform(newVehicle);
            pooledParcel.AttachToVehicle(target, true);
        }

        public void ClearActiveParcelAndPickup()
        {
            if (pooledPickupZone != null)
                pooledPickupZone.DisarmAndHide();

            if (pooledParcel != null)
                pooledParcel.HideAndReset();
        }

        public static Transform ResolveOrCreateAttachmentTransform(CarController car)
        {
            if (car == null)
                return null;

            Transform visualRoot = car.transform.Find("VisualRoot");
            if (visualRoot != null)
            {
                Transform existingOnVisual = visualRoot.Find(AttachmentChildName);
                if (existingOnVisual != null)
                    return existingOnVisual;
            }

            Transform existingDirect = car.transform.Find(AttachmentChildName);
            if (existingDirect != null)
                return existingDirect;

            // Safe non-physics fallback under VisualRoot if a custom car lacks ParcelAttachment
            Transform host = visualRoot != null ? visualRoot : car.transform;
            GameObject created = new GameObject(AttachmentChildName);
            created.transform.SetParent(host, false);
            created.transform.localPosition = new Vector3(0f, 1.12f, -0.18f);
            created.transform.localRotation = Quaternion.identity;
            return created.transform;
        }

        private void HandlePickupZoneTriggered(PickupZone zone, CarController collectingCar)
        {
            DeliveryPoint collectedAt = zone != null ? zone.HostedAtPoint : null;
            if (zone != null)
                zone.DisarmAndHide();

            if (pooledParcel != null && collectingCar != null)
            {
                Transform attachPoint = ResolveOrCreateAttachmentTransform(collectingCar);
                pooledParcel.AttachToVehicle(attachPoint, false);
            }

            OnParcelCollected?.Invoke(collectedAt, collectingCar, pooledParcel);
        }

        private void EnsurePooledInstances()
        {
            if (pooledPickupZone == null && pickupZonePrefab != null)
            {
                pooledPickupZone = Instantiate(pickupZonePrefab, transform);
                pooledPickupZone.name = "Pooled_PickupZone";
            }

            if (pooledParcel == null && parcelPrefab != null)
            {
                pooledParcel = Instantiate(parcelPrefab, transform);
                pooledParcel.name = "Pooled_Parcel";
            }
        }
    }
}
