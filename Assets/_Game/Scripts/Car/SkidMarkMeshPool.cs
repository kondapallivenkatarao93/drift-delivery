using UnityEngine;
using UnityEngine.Rendering;

namespace DriftDelivery
{
    /// <summary>
    /// WebGL-friendly pooled single-mesh skid mark system using a fixed ring buffer of quad segments.
    /// Phase 2 upgrade: high-visibility tire width (0.32m), stronger opacity, and per-surface Color tinting
    /// (dark rubber on Asphalt, glossy dark track on Wet Asphalt, brown earth ruts on Dirt).
    /// </summary>
    [DisallowMultipleComponent]
    public class SkidMarkMeshPool : MonoBehaviour
    {
        [SerializeField] private Material skidMaterial;
        [SerializeField] [Range(64, 2048)] private int maxSegments = 768;
        [SerializeField] private float markWidth = 0.32f;
        [SerializeField] private float groundOffset = 0.018f;
        [SerializeField] private float minSegmentDistance = 0.20f;

        private struct WheelTrackPoint
        {
            public Vector3 LeftEdge;
            public Vector3 RightEdge;
            public Color BaseColor;
            public float Intensity;
            public float VCoord;
            public bool Valid;
        }

        private Mesh _mesh;
        private MeshFilter _meshFilter;
        private MeshRenderer _meshRenderer;

        private Vector3[] _vertices;
        private Color32[] _colors;
        private Vector2[] _uvs;
        private int[] _triangles;

        private int _nextSegmentIndex;
        private int _totalSegmentsWritten;
        private bool _meshDirty;

        private readonly WheelTrackPoint[] _lastPoints = new WheelTrackPoint[2];
        private static readonly Color DefaultRubberColor = new Color(0.06f, 0.06f, 0.08f, 0.94f);

        public int TotalSegmentsEmitted => _totalSegmentsWritten;
        public int ActiveSegmentCount => Mathf.Min(_totalSegmentsWritten, maxSegments);

        private void Awake()
        {
            InitializePoolMesh();
        }

        public void SetMaterial(Material mat)
        {
            skidMaterial = mat;
            if (_meshRenderer != null && skidMaterial != null)
                _meshRenderer.sharedMaterial = skidMaterial;
        }

        private void InitializePoolMesh()
        {
            if (_mesh != null)
                return;

            GameObject host = new GameObject("SkidMarksRuntimeMesh_" + gameObject.name);
            host.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            _meshFilter = host.AddComponent<MeshFilter>();
            _meshRenderer = host.AddComponent<MeshRenderer>();
            _meshRenderer.shadowCastingMode = ShadowCastingMode.Off;
            _meshRenderer.receiveShadows = false;
            _meshRenderer.lightProbeUsage = LightProbeUsage.Off;
            _meshRenderer.reflectionProbeUsage = ReflectionProbeUsage.Off;

            if (skidMaterial != null)
                _meshRenderer.sharedMaterial = skidMaterial;

            int vertCount = maxSegments * 4;
            _vertices = new Vector3[vertCount];
            _colors = new Color32[vertCount];
            _uvs = new Vector2[vertCount];
            _triangles = new int[maxSegments * 6];

            _mesh = new Mesh { name = "PooledSkidMarkMesh" };
            _mesh.MarkDynamic();
            _mesh.vertices = _vertices;
            _mesh.colors32 = _colors;
            _mesh.uv = _uvs;
            _mesh.triangles = _triangles;
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(2000f, 200f, 2000f));

            _meshFilter.sharedMesh = _mesh;
        }

        private void OnDestroy()
        {
            if (_meshFilter != null && _meshFilter.gameObject != null)
                Destroy(_meshFilter.gameObject);
            if (_mesh != null)
                Destroy(_mesh);
        }

        public void RecordWheelSample(int wheelIndex, Vector3 contactPoint, Vector3 normal, Vector3 travelDir, float intensity)
        {
            RecordWheelSample(wheelIndex, contactPoint, normal, travelDir, intensity, DefaultRubberColor);
        }

        public void RecordWheelSample(int wheelIndex, Vector3 contactPoint, Vector3 normal, Vector3 travelDir, float intensity, Color surfaceTint)
        {
            if (wheelIndex < 0 || wheelIndex >= _lastPoints.Length)
                return;

            intensity = Mathf.Clamp01(intensity);
            if (intensity <= 0.05f || travelDir.sqrMagnitude < 0.001f)
            {
                EndTrack(wheelIndex);
                return;
            }

            if (_mesh == null)
                InitializePoolMesh();

            Vector3 liftedPos = contactPoint + normal * groundOffset;
            Vector3 right = Vector3.Cross(normal, travelDir.normalized).normalized * (markWidth * 0.5f);

            ref WheelTrackPoint prev = ref _lastPoints[wheelIndex];
            if (!prev.Valid)
            {
                prev.LeftEdge = liftedPos - right;
                prev.RightEdge = liftedPos + right;
                prev.BaseColor = surfaceTint;
                prev.Intensity = intensity;
                prev.VCoord = 0f;
                prev.Valid = true;
                return;
            }

            Vector3 prevCenter = (prev.LeftEdge + prev.RightEdge) * 0.5f;
            float dist = Vector3.Distance(prevCenter, liftedPos);
            if (dist < minSegmentDistance)
                return;

            if (dist > 3.5f)
            {
                prev.LeftEdge = liftedPos - right;
                prev.RightEdge = liftedPos + right;
                prev.BaseColor = surfaceTint;
                prev.Intensity = intensity;
                prev.VCoord = 0f;
                return;
            }

            float nextV = prev.VCoord + dist / Mathf.Max(0.1f, markWidth);
            Vector3 curLeft = liftedPos - right;
            Vector3 curRight = liftedPos + right;

            WriteQuadSegment(
                prev.LeftEdge, prev.RightEdge,
                curLeft, curRight,
                prev.BaseColor, surfaceTint,
                prev.Intensity, intensity,
                prev.VCoord, nextV
            );

            prev.LeftEdge = curLeft;
            prev.RightEdge = curRight;
            prev.BaseColor = surfaceTint;
            prev.Intensity = intensity;
            prev.VCoord = nextV;
        }

        public void EndTrack(int wheelIndex)
        {
            if (wheelIndex >= 0 && wheelIndex < _lastPoints.Length)
                _lastPoints[wheelIndex].Valid = false;
        }

        public void BreakAllTracks()
        {
            for (int i = 0; i < _lastPoints.Length; i++)
                _lastPoints[i].Valid = false;
        }

        private void WriteQuadSegment(
            Vector3 pLeft, Vector3 pRight,
            Vector3 cLeft, Vector3 cRight,
            Color prevCol, Color curCol,
            float prevAlpha, float curAlpha,
            float prevV, float curV)
        {
            int seg = _nextSegmentIndex;
            _nextSegmentIndex = (_nextSegmentIndex + 1) % maxSegments;
            _totalSegmentsWritten++;

            int v0 = seg * 4;
            _vertices[v0 + 0] = pLeft;
            _vertices[v0 + 1] = pRight;
            _vertices[v0 + 2] = cLeft;
            _vertices[v0 + 3] = cRight;

            Color c0 = prevCol;
            c0.a = Mathf.Clamp01(prevCol.a * prevAlpha * 1.05f);
            Color c1 = curCol;
            c1.a = Mathf.Clamp01(curCol.a * curAlpha * 1.05f);

            Color32 col0 = c0;
            Color32 col1 = c1;

            _colors[v0 + 0] = col0;
            _colors[v0 + 1] = col0;
            _colors[v0 + 2] = col1;
            _colors[v0 + 3] = col1;

            _uvs[v0 + 0] = new Vector2(0f, prevV);
            _uvs[v0 + 1] = new Vector2(1f, prevV);
            _uvs[v0 + 2] = new Vector2(0f, curV);
            _uvs[v0 + 3] = new Vector2(1f, curV);

            int t0 = seg * 6;
            _triangles[t0 + 0] = v0 + 0;
            _triangles[t0 + 1] = v0 + 2;
            _triangles[t0 + 2] = v0 + 1;
            _triangles[t0 + 3] = v0 + 1;
            _triangles[t0 + 4] = v0 + 2;
            _triangles[t0 + 5] = v0 + 3;

            _meshDirty = true;
        }

        private void LateUpdate()
        {
            if (!_meshDirty || _mesh == null)
                return;

            _mesh.vertices = _vertices;
            _mesh.colors32 = _colors;
            _mesh.uv = _uvs;
            _mesh.triangles = _triangles;
            _meshDirty = false;
        }
    }
}
