using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [DisallowMultipleComponent]
    public class JunctionConnector : MonoBehaviour
    {
        [Header("Identity & Connectivity")]
        public string connectorId;
        public IntersectionNode intersectionNode;
        public LaneSegment incomingLane;
        public LaneSegment outgoingLane;
        public TurnType turnType;
        public float speedLimit = 9.0f;

        [Header("Flags & Signal State")]
        public bool isRoundaboutConnector;
        public bool isRoundaboutEntry;
        public bool isRoundaboutExit;
        public bool isSignalized = true;
        public SignalAspect currentAspect = SignalAspect.Green;

        [Header("World-Space Spline Geometry")]
        [SerializeField] private Vector3[] sampledPoints;
        [SerializeField] private Vector3[] sampledTangents;
        [SerializeField] private float[] cumulativeLengths;
        [SerializeField] private float totalLength;
        [SerializeField] private Vector2[] sampledPolyline2D;

        private readonly List<IRoadVehicle> _vehicles = new List<IRoadVehicle>(4);

        public float TotalLength => totalLength;

        public IReadOnlyList<IRoadVehicle> Vehicles => _vehicles;

        public SignalAspect EffectiveAspect => isSignalized ? currentAspect : SignalAspect.Green;

        public Vector3 StartPoint =>
            sampledPoints != null && sampledPoints.Length > 0 ? sampledPoints[0] : transform.position;

        public Vector3 EndPoint =>
            sampledPoints != null && sampledPoints.Length > 0 ? sampledPoints[sampledPoints.Length - 1] : transform.position;

        public void InitializeGeometry(int sampleCount = 16)
        {
            if (incomingLane == null || outgoingLane == null)
            {
                sampledPoints = new[] { transform.position, transform.position + Vector3.forward * 0.1f };
                sampledTangents = new[] { Vector3.forward, Vector3.forward };
                cumulativeLengths = new[] { 0f, 0.1f };
                totalLength = 0.1f;
                BuildPolyline2D();
                return;
            }

            Vector3 p0 = incomingLane.EndPoint;
            Vector3 p3 = outgoingLane.StartPoint;
            Vector3 t0 = incomingLane.EndTangent;
            Vector3 t3 = outgoingLane.StartTangent;

            t0.y = 0f;
            t3.y = 0f;
            t0 = t0.sqrMagnitude > 1e-6f ? t0.normalized : Vector3.forward;
            t3 = t3.sqrMagnitude > 1e-6f ? t3.normalized : Vector3.forward;

            float chord = Vector3.Distance(p0, p3);
            if (chord < 0.25f)
            {
                sampledPoints = new[] { p0, p3 };
                sampledTangents = new[] { t0, t3 };
                cumulativeLengths = new[] { 0f, chord };
                totalLength = chord;
                BuildPolyline2D();
                return;
            }

            float dot = Vector3.Dot(t0, t3);
            float handleScale = dot < 0.5f ? 0.45f : 0.38f;
            float handleLength = Mathf.Clamp(chord * handleScale, 1.5f, 12.0f);

            Vector3 p1 = p0 + t0 * handleLength;
            Vector3 p2 = p3 - t3 * handleLength;

            int count = Mathf.Max(4, sampleCount);
            sampledPoints = new Vector3[count];
            sampledTangents = new Vector3[count];
            cumulativeLengths = new float[count];

            float acc = 0f;
            for (int i = 0; i < count; i++)
            {
                float u = (float)i / (count - 1);
                Vector3 pos = RoadSplineUtility.EvaluateCubicBezier(p0, p1, p2, p3, u);
                Vector3 tan = RoadSplineUtility.EvaluateCubicBezierTangent(p0, p1, p2, p3, u);
                tan.y = 0f;
                if (tan.sqrMagnitude > 1e-6f)
                {
                    tan.Normalize();
                }
                else
                {
                    tan = t0;
                }

                sampledPoints[i] = pos;
                sampledTangents[i] = tan;
                if (i > 0)
                {
                    acc += Vector3.Distance(sampledPoints[i - 1], pos);
                }

                cumulativeLengths[i] = acc;
            }

            totalLength = acc;
            BuildPolyline2D();
        }

        private void BuildPolyline2D()
        {
            if (sampledPoints == null)
            {
                sampledPolyline2D = new Vector2[0];
                return;
            }

            sampledPolyline2D = new Vector2[sampledPoints.Length];
            for (int i = 0; i < sampledPoints.Length; i++)
            {
                sampledPolyline2D[i] = new Vector2(sampledPoints[i].x, sampledPoints[i].z);
            }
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

        public Vector2[] GetSampledPolyline2D()
        {
            if (sampledPolyline2D == null || (sampledPoints != null && sampledPolyline2D.Length != sampledPoints.Length))
            {
                BuildPolyline2D();
            }

            return sampledPolyline2D;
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
    }
}
