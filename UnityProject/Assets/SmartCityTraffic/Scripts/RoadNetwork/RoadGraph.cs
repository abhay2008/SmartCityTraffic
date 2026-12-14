using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [Serializable]
    public class CorridorSegmentData
    {
        public string corridorId;
        public string roadName;
        public string fromNodeId;
        public string toNodeId;
        public bool isOneWay;
        public bool isRoundabout;
        public int lanesPerDirection;
        public float laneWidth = 3.5f;
        public float roadWidth = 7.0f;
        public float speedLimit = 13.9f;
        public float trimStartMeters;
        public float trimEndMeters;
        public Vector3[] controlPoints;
        public Vector3[] trimmedCenterlinePoints;
        public List<LaneSegment> forwardLanes = new List<LaneSegment>();
        public List<LaneSegment> reverseLanes = new List<LaneSegment>();
    }

    [Serializable]
    public class ParkPolygonData
    {
        public string parkName;
        public List<Vector3> points = new List<Vector3>();
    }

    [DisallowMultipleComponent]
    public class RoadGraph : MonoBehaviour
    {
        [Header("Topology Mode")]
        public CityTopologyMode topologyMode = CityTopologyMode.BengaluruCBD;
        public bool isLeftHandTraffic = true;

        [Header("Graph Collections")]
        public List<IntersectionNode> intersections = new List<IntersectionNode>();
        public List<BoundaryGate> gates = new List<BoundaryGate>();
        public List<LaneSegment> lanes = new List<LaneSegment>();
        public List<JunctionConnector> connectors = new List<JunctionConnector>();
        public List<CorridorSegmentData> corridors = new List<CorridorSegmentData>();
        public List<ParkPolygonData> parks = new List<ParkPolygonData>();

        private readonly Dictionary<string, IntersectionNode> _intersectionLookup = new Dictionary<string, IntersectionNode>(StringComparer.Ordinal);
        private readonly Dictionary<string, BoundaryGate> _gateLookup = new Dictionary<string, BoundaryGate>(StringComparer.Ordinal);
        private readonly Dictionary<string, LaneSegment> _laneLookup = new Dictionary<string, LaneSegment>(StringComparer.Ordinal);
        private readonly Dictionary<string, JunctionConnector> _connectorLookup = new Dictionary<string, JunctionConnector>(StringComparer.Ordinal);
        private readonly Dictionary<string, CorridorSegmentData> _corridorLookup = new Dictionary<string, CorridorSegmentData>(StringComparer.Ordinal);
        private bool _lookupBuilt;

        private void Awake()
        {
            RebuildLookup();
        }

        public void RebuildLookup()
        {
            _intersectionLookup.Clear();
            for (int i = 0; i < intersections.Count; i++)
            {
                IntersectionNode node = intersections[i];
                if (node != null && !string.IsNullOrEmpty(node.nodeId))
                {
                    _intersectionLookup[node.nodeId] = node;
                }
            }

            _gateLookup.Clear();
            for (int i = 0; i < gates.Count; i++)
            {
                BoundaryGate gate = gates[i];
                if (gate != null && !string.IsNullOrEmpty(gate.gateId))
                {
                    _gateLookup[gate.gateId] = gate;
                }
            }

            _laneLookup.Clear();
            for (int i = 0; i < lanes.Count; i++)
            {
                LaneSegment lane = lanes[i];
                if (lane != null && !string.IsNullOrEmpty(lane.laneId))
                {
                    _laneLookup[lane.laneId] = lane;
                }
            }

            _connectorLookup.Clear();
            for (int i = 0; i < connectors.Count; i++)
            {
                JunctionConnector c = connectors[i];
                if (c != null && !string.IsNullOrEmpty(c.connectorId))
                {
                    _connectorLookup[c.connectorId] = c;
                }
            }

            _corridorLookup.Clear();
            for (int i = 0; i < corridors.Count; i++)
            {
                CorridorSegmentData cor = corridors[i];
                if (cor != null && !string.IsNullOrEmpty(cor.corridorId))
                {
                    _corridorLookup[cor.corridorId] = cor;
                }
            }

            _lookupBuilt = true;
        }

        private void EnsureLookup()
        {
            if (!_lookupBuilt)
            {
                RebuildLookup();
            }
        }

        public IntersectionNode GetIntersection(string nodeId)
        {
            EnsureLookup();
            return !string.IsNullOrEmpty(nodeId) && _intersectionLookup.TryGetValue(nodeId, out IntersectionNode node) ? node : null;
        }

        public BoundaryGate GetGate(string gateId)
        {
            EnsureLookup();
            return !string.IsNullOrEmpty(gateId) && _gateLookup.TryGetValue(gateId, out BoundaryGate gate) ? gate : null;
        }

        public LaneSegment GetLane(string laneId)
        {
            EnsureLookup();
            return !string.IsNullOrEmpty(laneId) && _laneLookup.TryGetValue(laneId, out LaneSegment lane) ? lane : null;
        }

        public JunctionConnector GetConnector(string connectorId)
        {
            EnsureLookup();
            return !string.IsNullOrEmpty(connectorId) && _connectorLookup.TryGetValue(connectorId, out JunctionConnector c) ? c : null;
        }

        public CorridorSegmentData GetCorridor(string corridorId)
        {
            EnsureLookup();
            return !string.IsNullOrEmpty(corridorId) && _corridorLookup.TryGetValue(corridorId, out CorridorSegmentData cor) ? cor : null;
        }

        public IReadOnlyList<IntersectionNode> GetAllIntersections() => intersections;
        public IReadOnlyList<BoundaryGate> GetAllGates() => gates;
        public IReadOnlyList<LaneSegment> GetAllLanes() => lanes;
        public IReadOnlyList<JunctionConnector> GetAllConnectors() => connectors;
        public IReadOnlyList<CorridorSegmentData> GetAllCorridors() => corridors;
    }
}
