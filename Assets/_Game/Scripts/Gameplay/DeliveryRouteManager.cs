using System.Collections.Generic;
using UnityEngine;

namespace DriftDelivery
{
    /// <summary>
    /// Selects non-repeating pickup and delivery points across the city, tracks live straight-line distance,
    /// and optionally computes a zero-package road-grid path across City.unity's avenue intersections.
    /// Remains 100% functional even with zero road nodes or road-path calculation disabled.
    /// </summary>
    [DisallowMultipleComponent]
    public class DeliveryRouteManager : MonoBehaviour
    {
        [Header("Registered City Delivery Points")]
        [SerializeField] private List<DeliveryPoint> deliveryPoints = new List<DeliveryPoint>();

        [Header("Optional City Road-Grid Routing")]
        [SerializeField] private bool enableRoadGridPath = true;

        private readonly List<DeliveryPoint> _candidateBuffer = new List<DeliveryPoint>(16);
        private readonly List<Vector3> _activeRoadPath = new List<Vector3>(16);

        private DeliveryPoint _lastPickupPoint;
        private DeliveryPoint _lastDestinationPoint;
        private DeliveryPoint _secondLastDestinationPoint;
        private int _selectionSeedCounter;

        // Compact 21-node intersection graph matching City.unity's 4-lane avenues (0, +/-60) & 2-lane outer ring (+/-90)
        private Vector2[] _roadNodes;
        private List<int>[] _roadAdjacency;
        private float[] _dijkstraDist;
        private int[] _dijkstraPrev;
        private bool[] _dijkstraVisited;

        public IReadOnlyList<DeliveryPoint> DeliveryPoints => deliveryPoints;
        public IReadOnlyList<Vector3> ActiveRoadPath => _activeRoadPath;
        public float CurrentStraightLineDistance { get; private set; }
        public float CurrentRoadPathDistance { get; private set; }
        public bool EnableRoadGridPath
        {
            get => enableRoadGridPath;
            set => enableRoadGridPath = value;
        }

        private void Awake()
        {
            BuildDefaultCityRoadGraph();
            AutoDiscoverPointsIfEmpty();
        }

        public void AutoDiscoverPointsIfEmpty()
        {
            deliveryPoints.RemoveAll(p => p == null);
            if (deliveryPoints.Count > 0)
                return;

            DeliveryPoint[] found = FindObjectsByType<DeliveryPoint>();
            ArraySortByName(found);
            for (int i = 0; i < found.Length; i++)
            {
                if (found[i] != null)
                    deliveryPoints.Add(found[i]);
            }
        }

        public void SetDeliveryPoints(List<DeliveryPoint> points)
        {
            deliveryPoints.Clear();
            if (points == null)
                return;

            for (int i = 0; i < points.Count; i++)
            {
                if (points[i] != null && !deliveryPoints.Contains(points[i]))
                    deliveryPoints.Add(points[i]);
            }
        }

        public DeliveryPoint SelectNextPickupPoint(Vector3 currentVehiclePos, DeliveryPoint avoidImmediateLocation)
        {
            AutoDiscoverPointsIfEmpty();
            if (deliveryPoints.Count == 0)
                return null;
            if (deliveryPoints.Count == 1)
                return deliveryPoints[0];

            _candidateBuffer.Clear();
            for (int i = 0; i < deliveryPoints.Count; i++)
            {
                DeliveryPoint pt = deliveryPoints[i];
                if (pt == null || pt == avoidImmediateLocation)
                    continue;

                // Also ensure we don't spawn a pickup directly on top of the car (< 8m) if alternatives exist
                float distSq = (pt.InteractionPosition - currentVehiclePos).sqrMagnitude;
                if (distSq < 64f)
                    continue;

                if (deliveryPoints.Count > 3 && pt == _lastPickupPoint)
                    continue;

                _candidateBuffer.Add(pt);
            }

            if (_candidateBuffer.Count == 0)
            {
                for (int i = 0; i < deliveryPoints.Count; i++)
                {
                    DeliveryPoint pt = deliveryPoints[i];
                    if (pt != null && pt != avoidImmediateLocation)
                        _candidateBuffer.Add(pt);
                }
            }

            DeliveryPoint chosen = PickVariedCandidate(_candidateBuffer);
            _lastPickupPoint = chosen;
            return chosen;
        }

        public DeliveryPoint SelectDestinationPoint(DeliveryPoint currentPickupPoint)
        {
            AutoDiscoverPointsIfEmpty();
            if (deliveryPoints.Count == 0)
                return null;
            if (deliveryPoints.Count == 1)
                return deliveryPoints[0];

            // Pass 1: strictly exclude currentPickupPoint AND recent destinations so consecutive runs visit fresh districts
            _candidateBuffer.Clear();
            for (int i = 0; i < deliveryPoints.Count; i++)
            {
                DeliveryPoint pt = deliveryPoints[i];
                if (pt == null || pt == currentPickupPoint)
                    continue;
                if (pt == _lastDestinationPoint)
                    continue;
                if (deliveryPoints.Count >= 4 && pt == _secondLastDestinationPoint)
                    continue;

                _candidateBuffer.Add(pt);
            }

            // Pass 2: relax second-last constraint if needed, keeping currentPickupPoint & _lastDestinationPoint excluded
            if (_candidateBuffer.Count == 0)
            {
                for (int i = 0; i < deliveryPoints.Count; i++)
                {
                    DeliveryPoint pt = deliveryPoints[i];
                    if (pt != null && pt != currentPickupPoint && pt != _lastDestinationPoint)
                        _candidateBuffer.Add(pt);
                }
            }

            // Pass 3: 2-point map fallback — strictly exclude currentPickupPoint
            if (_candidateBuffer.Count == 0)
            {
                for (int i = 0; i < deliveryPoints.Count; i++)
                {
                    DeliveryPoint pt = deliveryPoints[i];
                    if (pt != null && pt != currentPickupPoint)
                        _candidateBuffer.Add(pt);
                }
            }

            DeliveryPoint selected = PickVariedCandidate(_candidateBuffer);
            _secondLastDestinationPoint = _lastDestinationPoint;
            _lastDestinationPoint = selected;
            return selected;
        }

        public float UpdateRouteTelemetry(Vector3 vehiclePosition, Vector3 objectivePosition, bool recalculateRoadPath = false)
        {
            Vector3 flatDelta = objectivePosition - vehiclePosition;
            flatDelta.y = 0f;
            CurrentStraightLineDistance = flatDelta.magnitude;

            if (recalculateRoadPath)
            {
                ComputeOptionalRoadPath(vehiclePosition, objectivePosition);
            }

            return CurrentStraightLineDistance;
        }

        public void ComputeOptionalRoadPath(Vector3 startWorld, Vector3 targetWorld)
        {
            _activeRoadPath.Clear();
            if (!enableRoadGridPath || _roadNodes == null || _roadNodes.Length == 0)
            {
                _activeRoadPath.Add(targetWorld);
                CurrentRoadPathDistance = Vector3.Distance(
                    new Vector3(startWorld.x, 0f, startWorld.z),
                    new Vector3(targetWorld.x, 0f, targetWorld.z));
                return;
            }

            int startNode = FindNearestRoadNode(new Vector2(startWorld.x, startWorld.z));
            int endNode = FindNearestRoadNode(new Vector2(targetWorld.x, targetWorld.z));

            if (startNode < 0 || endNode < 0 || startNode == endNode)
            {
                _activeRoadPath.Add(targetWorld);
                CurrentRoadPathDistance = Vector3.Distance(
                    new Vector3(startWorld.x, 0f, startWorld.z),
                    new Vector3(targetWorld.x, 0f, targetWorld.z));
                return;
            }

            int n = _roadNodes.Length;
            for (int i = 0; i < n; i++)
            {
                _dijkstraDist[i] = float.MaxValue;
                _dijkstraPrev[i] = -1;
                _dijkstraVisited[i] = false;
            }

            _dijkstraDist[startNode] = 0f;

            for (int step = 0; step < n; step++)
            {
                int u = -1;
                float best = float.MaxValue;
                for (int i = 0; i < n; i++)
                {
                    if (!_dijkstraVisited[i] && _dijkstraDist[i] < best)
                    {
                        best = _dijkstraDist[i];
                        u = i;
                    }
                }

                if (u < 0 || u == endNode)
                    break;

                _dijkstraVisited[u] = true;
                List<int> neighbors = _roadAdjacency[u];
                for (int k = 0; k < neighbors.Count; k++)
                {
                    int v = neighbors[k];
                    if (_dijkstraVisited[v])
                        continue;

                    float edgeCost = Vector2.Distance(_roadNodes[u], _roadNodes[v]);
                    float cand = _dijkstraDist[u] + edgeCost;
                    if (cand < _dijkstraDist[v])
                    {
                        _dijkstraDist[v] = cand;
                        _dijkstraPrev[v] = u;
                    }
                }
            }

            // Reconstruct forward path
            int cur = endNode;
            while (cur >= 0 && _activeRoadPath.Count < n)
            {
                Vector2 p = _roadNodes[cur];
                _activeRoadPath.Add(new Vector3(p.x, 0.15f, p.y));
                if (cur == startNode)
                    break;
                cur = _dijkstraPrev[cur];
            }

            _activeRoadPath.Reverse();
            _activeRoadPath.Add(targetWorld);

            float totalDist = 0f;
            Vector3 prevPt = new Vector3(startWorld.x, 0.15f, startWorld.z);
            for (int i = 0; i < _activeRoadPath.Count; i++)
            {
                totalDist += Vector3.Distance(prevPt, _activeRoadPath[i]);
                prevPt = _activeRoadPath[i];
            }
            CurrentRoadPathDistance = totalDist;
        }

        public void ResetHistory()
        {
            _lastPickupPoint = null;
            _lastDestinationPoint = null;
            _secondLastDestinationPoint = null;
            _activeRoadPath.Clear();
            CurrentStraightLineDistance = 0f;
            CurrentRoadPathDistance = 0f;
        }

        private DeliveryPoint PickVariedCandidate(List<DeliveryPoint> candidates)
        {
            if (candidates == null || candidates.Count == 0)
                return null;

            _selectionSeedCounter++;
            int idx = UnityEngine.Random.Range(0, candidates.Count);
            return candidates[idx];
        }

        private int FindNearestRoadNode(Vector2 pos)
        {
            int bestIdx = -1;
            float bestSq = float.MaxValue;
            for (int i = 0; i < _roadNodes.Length; i++)
            {
                float sq = (_roadNodes[i] - pos).sqrMagnitude;
                if (sq < bestSq)
                {
                    bestSq = sq;
                    bestIdx = i;
                }
            }
            return bestIdx;
        }

        private void BuildDefaultCityRoadGraph()
        {
            float[] coords = { -90f, -60f, 0f, 60f, 90f };
            var nodes = new List<Vector2>(25);
            var indexMap = new Dictionary<int, int>(25);

            for (int ix = 0; ix < coords.Length; ix++)
            {
                for (int iz = 0; iz < coords.Length; iz++)
                {
                    int idx = nodes.Count;
                    nodes.Add(new Vector2(coords[ix], coords[iz]));
                    indexMap[ix * 10 + iz] = idx;
                }
            }

            _roadNodes = nodes.ToArray();
            _roadAdjacency = new List<int>[_roadNodes.Length];
            for (int i = 0; i < _roadAdjacency.Length; i++)
                _roadAdjacency[i] = new List<int>(4);

            for (int ix = 0; ix < coords.Length; ix++)
            {
                for (int iz = 0; iz < coords.Length; iz++)
                {
                    int a = indexMap[ix * 10 + iz];
                    if (ix + 1 < coords.Length)
                    {
                        int b = indexMap[(ix + 1) * 10 + iz];
                        _roadAdjacency[a].Add(b);
                        _roadAdjacency[b].Add(a);
                    }
                    if (iz + 1 < coords.Length)
                    {
                        int c = indexMap[ix * 10 + (iz + 1)];
                        _roadAdjacency[a].Add(c);
                        _roadAdjacency[c].Add(a);
                    }
                }
            }

            _dijkstraDist = new float[_roadNodes.Length];
            _dijkstraPrev = new int[_roadNodes.Length];
            _dijkstraVisited = new bool[_roadNodes.Length];
        }

        private static void ArraySortByName(DeliveryPoint[] arr)
        {
            if (arr == null || arr.Length <= 1)
                return;

            System.Array.Sort(arr, (a, b) =>
            {
                string na = a != null ? a.name : string.Empty;
                string nb = b != null ? b.name : string.Empty;
                return string.CompareOrdinal(na, nb);
            });
        }
    }
}
