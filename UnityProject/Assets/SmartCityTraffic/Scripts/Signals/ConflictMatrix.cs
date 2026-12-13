using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    public static class ConflictMatrix
    {
        public const float DefaultConflictThresholdMeters = 2.4f;

        public static bool DoConnectorsConflict(JunctionConnector a, JunctionConnector b)
        {
            return DoConnectorsConflict(a, b, DefaultConflictThresholdMeters);
        }

        public static bool DoConnectorsConflict(JunctionConnector a, JunctionConnector b, float clearanceThresholdMeters)
        {
            if (a == null || b == null || a == b)
            {
                return false;
            }

            // Diverging movements from a shared origin lane never conflict with themselves.
            if (a.incomingLane != null && a.incomingLane == b.incomingLane)
            {
                return false;
            }

            // Merging movements into the same outgoing lane conflict.
            if (a.outgoingLane != null && a.outgoingLane == b.outgoingLane)
            {
                return true;
            }

            Vector2[] polyA = a.GetSampledPolyline2D();
            Vector2[] polyB = b.GetSampledPolyline2D();
            if (polyA == null || polyB == null || polyA.Length < 2 || polyB.Length < 2)
            {
                return false;
            }

            float thresholdSqr = clearanceThresholdMeters * clearanceThresholdMeters;
            for (int i = 0; i < polyA.Length - 1; i++)
            {
                Vector2 a0 = polyA[i];
                Vector2 a1 = polyA[i + 1];

                for (int j = 0; j < polyB.Length - 1; j++)
                {
                    Vector2 b0 = polyB[j];
                    Vector2 b1 = polyB[j + 1];

                    if (SegmentsIntersectOrWithinDistanceSqr(a0, a1, b0, b1, thresholdSqr))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static bool ValidatePhaseConflictFree(SignalPhase phase, out string conflictDetails)
        {
            if (phase == null)
            {
                conflictDetails = "Phase is null.";
                return false;
            }

            if (phase.allowedConnectors == null || phase.allowedConnectors.Count <= 1)
            {
                conflictDetails = string.Empty;
                return true;
            }

            int count = phase.allowedConnectors.Count;
            for (int i = 0; i < count; i++)
            {
                JunctionConnector a = phase.allowedConnectors[i];
                for (int j = i + 1; j < count; j++)
                {
                    JunctionConnector b = phase.allowedConnectors[j];
                    if (DoConnectorsConflict(a, b))
                    {
                        string idA = a != null ? a.connectorId : "<null>";
                        string idB = b != null ? b.connectorId : "<null>";
                        conflictDetails = $"Phase '{phase.phaseId}' conflict between '{idA}' and '{idB}'.";
                        return false;
                    }
                }
            }

            conflictDetails = string.Empty;
            return true;
        }

        private static bool SegmentsIntersectOrWithinDistanceSqr(
            Vector2 a0, Vector2 a1,
            Vector2 b0, Vector2 b1,
            float thresholdSqr)
        {
            if (SegmentsIntersect2D(a0, a1, b0, b1))
            {
                return true;
            }

            float d0 = PointToSegmentDistanceSqr(a0, b0, b1);
            if (d0 <= thresholdSqr) return true;

            float d1 = PointToSegmentDistanceSqr(a1, b0, b1);
            if (d1 <= thresholdSqr) return true;

            float d2 = PointToSegmentDistanceSqr(b0, a0, a1);
            if (d2 <= thresholdSqr) return true;

            float d3 = PointToSegmentDistanceSqr(b1, a0, a1);
            return d3 <= thresholdSqr;
        }

        private static bool SegmentsIntersect2D(Vector2 p1, Vector2 p2, Vector2 q1, Vector2 q2)
        {
            float o1 = Cross2D(p2 - p1, q1 - p1);
            float o2 = Cross2D(p2 - p1, q2 - p1);
            float o3 = Cross2D(q2 - q1, p1 - q1);
            float o4 = Cross2D(q2 - q1, p2 - q1);

            const float eps = 1e-5f;
            if (((o1 > eps && o2 < -eps) || (o1 < -eps && o2 > eps)) &&
                ((o3 > eps && o4 < -eps) || (o3 < -eps && o4 > eps)))
            {
                return true;
            }

            if (Mathf.Abs(o1) <= eps && OnSegment2D(p1, p2, q1)) return true;
            if (Mathf.Abs(o2) <= eps && OnSegment2D(p1, p2, q2)) return true;
            if (Mathf.Abs(o3) <= eps && OnSegment2D(q1, q2, p1)) return true;
            if (Mathf.Abs(o4) <= eps && OnSegment2D(q1, q2, p2)) return true;

            return false;
        }

        private static float Cross2D(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }

        private static bool OnSegment2D(Vector2 a, Vector2 b, Vector2 p)
        {
            const float eps = 1e-5f;
            return p.x >= Mathf.Min(a.x, b.x) - eps && p.x <= Mathf.Max(a.x, b.x) + eps &&
                   p.y >= Mathf.Min(a.y, b.y) - eps && p.y <= Mathf.Max(a.y, b.y) + eps;
        }

        private static float PointToSegmentDistanceSqr(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float lenSqr = ab.sqrMagnitude;
            if (lenSqr <= 1e-8f)
            {
                return (p - a).sqrMagnitude;
            }

            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / lenSqr);
            Vector2 proj = a + t * ab;
            return (p - proj).sqrMagnitude;
        }
    }
}
