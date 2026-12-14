using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [DisallowMultipleComponent]
    public class LaneSegment : MonoBehaviour
    {
        [Header("Identity & Topology")]
        public string laneId;
        public string corridorId;
        public string roadName;
        public int laneIndex;
        public int laneCountInDirection = 1;
        public float laneWidth = 3.5f;
        public float speedLimit = 13.9f;
        public bool isOneWay;
        public bool isRoundaboutArc;
        public bool isBlockedByIncident;
        public string fromNodeId;
        public string toNodeId;
        public bool isSpawnerLane;
        public bool isSinkLane;

        public const float EffectivePcuSlotMeters = 6.2f;
        public float StorageCapacityPcu => Mathf.Max(2.0f, totalLength / EffectivePcuSlotMeters);

        [Header("Graph Connections")]
        public List<JunctionConnector> incomingConnectors = new List<JunctionConnector>();
        public List<JunctionConnector> outgoingConnectors = new List<JunctionConnector>();
        public LoopDetector loopDetector;

        [Header("World-Space Spline Geometry")]
        [SerializeField] private Vector3[] sampledPoints;
        [SerializeField] private Vector3[] sampledTangents;
        [SerializeField] private float[] cumulativeLengths;
        [SerializeField] private float totalLength;

        private readonly List<IRoadVehicle> _vehicles = new List<IRoadVehicle>(16);

        public float TotalLength => totalLength;

        public Vector3 StartPoint =>
            sampledPoints != null && sampledPoints.Length > 0 ? sampledPoints[0] : transform.position;

        public Vector3 EndPoint =>
            sampledPoints != null && sampledPoints.Length > 0 ? sampledPoints[sampledPoints.Length - 1] : transform.position;

        public Vector3 StartTangent =>
            sampledTangents != null && sampledTangents.Length > 0 ? sampledTangents[0] : Vector3.forward;

        public Vector3 EndTangent =>
            sampledTangents != null && sampledTangents.Length > 0 ? sampledTangents[sampledTangents.Length - 1] : Vector3.forward;

        public IReadOnlyList<IRoadVehicle> Vehicles => _vehicles;

        public IReadOnlyList<Vector3> SampledPoints => sampledPoints;

        public void InitializeGeometry(Vector3[] worldPoints)
        {
            if (worldPoints == null || worldPoints.Length < 2)
            {
                sampledPoints = new[] { transform.position, transform.position + Vector3.forward };
                sampledTangents = new[] { Vector3.forward, Vector3.forward };
                cumulativeLengths = new[] { 0f, 1f };
                totalLength = 1f;
                return;
            }

            int count = worldPoints.Length;
            sampledPoints = new Vector3[count];
            sampledTangents = new Vector3[count];
            cumulativeLengths = new float[count];

            for (int i = 0; i < count; i++)
            {
                sampledPoints[i] = worldPoints[i];
            }

            RoadSplineUtility.BuildArcLengthTableFromPolyline(sampledPoints, cumulativeLengths, sampledTangents);
            totalLength = RoadSplineUtility.TotalLength(cumulativeLengths);
        }

        public Vector3 SamplePosition(float distance)
        {
            RoadSplineUtility.SampleAtDistance(sampledPoints, cumulativeLengths, distance, out Vector3 pos, out _, sampledTangents);
            return pos;
        }

        public Vector3 SampleTangent(float distance)
        {
            RoadSplineUtility.SampleAtDistance(sampledPoints, cumulativeLengths, distance, out _, out Vector3 tangent, sampledTangents);
            return tangent;
        }

        public void SampleAtDistance(float distance, out Vector3 position, out Vector3 tangent)
        {
            RoadSplineUtility.SampleAtDistance(sampledPoints, cumulativeLengths, distance, out position, out tangent, sampledTangents);
        }

        public void RegisterVehicle(IRoadVehicle vehicle)
        {
            if (vehicle == null)
            {
                return;
            }

            if (!_vehicles.Contains(vehicle))
            {
                _vehicles.Add(vehicle);
            }
        }

        public void UnregisterVehicle(IRoadVehicle vehicle)
        {
            if (vehicle == null)
            {
                return;
            }

            _vehicles.Remove(vehicle);
        }

        public void ClearVehicles()
        {
            _vehicles.Clear();
        }

        public float GetOccupancy()
        {
            if (totalLength <= 0.1f || _vehicles.Count == 0)
            {
                return 0f;
            }

            float occupiedMeters = 0f;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                IRoadVehicle v = _vehicles[i];
                if (v != null)
                {
                    occupiedMeters += v.Length + 1.8f;
                }
            }

            return Mathf.Clamp01(occupiedMeters / totalLength);
        }

        public int GetQueueCount(float speedThreshold = 1.5f)
        {
            int count = 0;
            for (int i = 0; i < _vehicles.Count; i++)
            {
                IRoadVehicle v = _vehicles[i];
                if (v != null && (v.Speed <= speedThreshold || v.IsStopped))
                {
                    count++;
                }
            }

            return count;
        }
    }
}
