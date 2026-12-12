using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Synchronizes visual Kenney wheel pivots (position, rolling rotation, steering, and suspension travel)
    /// directly with their corresponding WheelColliders.
    /// </summary>
    [DisallowMultipleComponent]
    public class WheelVisuals : MonoBehaviour
    {
        [Header("Wheel Colliders")]
        [SerializeField] private WheelCollider frontLeftCollider;
        [SerializeField] private WheelCollider frontRightCollider;
        [SerializeField] private WheelCollider rearLeftCollider;
        [SerializeField] private WheelCollider rearRightCollider;

        [Header("Visual Wheel Pivots (Centered at Wheel Axle)")]
        [SerializeField] private Transform frontLeftVisual;
        [SerializeField] private Transform frontRightVisual;
        [SerializeField] private Transform rearLeftVisual;
        [SerializeField] private Transform rearRightVisual;

        private void LateUpdate()
        {
            SyncWheel(frontLeftCollider, frontLeftVisual);
            SyncWheel(frontRightCollider, frontRightVisual);
            SyncWheel(rearLeftCollider, rearLeftVisual);
            SyncWheel(rearRightCollider, rearRightVisual);
        }

        public void SyncAllImmediate()
        {
            SyncWheel(frontLeftCollider, frontLeftVisual);
            SyncWheel(frontRightCollider, frontRightVisual);
            SyncWheel(rearLeftCollider, rearLeftVisual);
            SyncWheel(rearRightCollider, rearRightVisual);
        }

        private static void SyncWheel(WheelCollider collider, Transform visualPivot)
        {
            if (collider == null || visualPivot == null)
                return;

            collider.GetWorldPose(out Vector3 worldPos, out Quaternion worldRot);
            visualPivot.SetPositionAndRotation(worldPos, worldRot);
        }
    }
}
