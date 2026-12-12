using System.Collections.Generic;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Attaches a SurfaceData configuration to a ground or surface-zone Collider.
    /// Uses a static Collider lookup table so per-wheel FixedUpdate queries allocate zero garbage
    /// and never call GetComponent at runtime.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    [DisallowMultipleComponent]
    public class DriveSurface : MonoBehaviour
    {
        private static readonly Dictionary<Collider, SurfaceData> SurfaceByCollider = new Dictionary<Collider, SurfaceData>(32);

        [SerializeField] private SurfaceData surfaceData;

        private Collider _collider;

        public SurfaceData Data => surfaceData;

        private void Awake()
        {
            _collider = GetComponent<Collider>();
            Register();
        }

        private void OnEnable()
        {
            if (_collider == null)
                _collider = GetComponent<Collider>();
            Register();
        }

        private void OnDisable()
        {
            if (_collider != null)
                SurfaceByCollider.Remove(_collider);
        }

        private void Register()
        {
            if (_collider != null && surfaceData != null)
                SurfaceByCollider[_collider] = surfaceData;
        }

        public static bool TryGetSurface(Collider col, out SurfaceData data)
        {
            if (col != null && SurfaceByCollider.TryGetValue(col, out data) && data != null)
                return true;

            data = null;
            return false;
        }
    }
}
