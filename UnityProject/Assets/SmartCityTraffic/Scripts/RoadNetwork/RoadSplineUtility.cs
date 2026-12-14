using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    /// <summary>
    /// Arc-length parameterized spline and Bezier sampling utilities with zero per-frame GC allocations.
    /// </summary>
    public static class RoadSplineUtility
    {
        public static Vector3 EvaluatePosition(IReadOnlyList<Vector3> controlPoints, float t)
        {
            if (controlPoints == null || controlPoints.Count == 0)
            {
                return Vector3.zero;
            }

            int count = controlPoints.Count;
            if (count == 1)
            {
                return controlPoints[0];
            }

            if (count == 2)
            {
                return Vector3.LerpUnclamped(controlPoints[0], controlPoints[1], Mathf.Clamp01(t));
            }

            float clampedT = Mathf.Clamp01(t);
            int segmentCount = count - 1;
            float scaled = clampedT * segmentCount;
            int segIndex = Mathf.Min(Mathf.FloorToInt(scaled), segmentCount - 1);
            float localT = scaled - segIndex;

            Vector3 p1 = controlPoints[segIndex];
            Vector3 p2 = controlPoints[segIndex + 1];
            Vector3 p0 = segIndex > 0 ? controlPoints[segIndex - 1] : (2f * p1 - p2);
            Vector3 p3 = segIndex + 2 < count ? controlPoints[segIndex + 2] : (2f * p2 - p1);

            return EvaluateCatmullRom(p0, p1, p2, p3, localT);
        }

        public static Vector3 EvaluateTangent(IReadOnlyList<Vector3> controlPoints, float t)
        {
            if (controlPoints == null || controlPoints.Count < 2)
            {
                return Vector3.forward;
            }

            int count = controlPoints.Count;
            if (count == 2)
            {
                Vector3 dir = controlPoints[1] - controlPoints[0];
                return dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.forward;
            }

            float clampedT = Mathf.Clamp01(t);
            int segmentCount = count - 1;
            float scaled = clampedT * segmentCount;
            int segIndex = Mathf.Min(Mathf.FloorToInt(scaled), segmentCount - 1);
            float localT = scaled - segIndex;

            Vector3 p1 = controlPoints[segIndex];
            Vector3 p2 = controlPoints[segIndex + 1];
            Vector3 p0 = segIndex > 0 ? controlPoints[segIndex - 1] : (2f * p1 - p2);
            Vector3 p3 = segIndex + 2 < count ? controlPoints[segIndex + 2] : (2f * p2 - p1);

            Vector3 tangent = EvaluateCatmullRomDerivative(p0, p1, p2, p3, localT);
            if (tangent.sqrMagnitude > 1e-8f)
            {
                return tangent.normalized;
            }

            Vector3 fallback = p2 - p1;
            return fallback.sqrMagnitude > 1e-8f ? fallback.normalized : Vector3.forward;
        }

        public static Vector3 EvaluateCatmullRom(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            float t3 = t2 * t;
            return 0.5f * (
                (2f * p1) +
                (-p0 + p2) * t +
                (2f * p0 - 5f * p1 + 4f * p2 - p3) * t2 +
                (-p0 + 3f * p1 - 3f * p2 + p3) * t3
            );
        }

        public static Vector3 EvaluateCatmullRomDerivative(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float t2 = t * t;
            return 0.5f * (
                (-p0 + p2) +
                2f * (2f * p0 - 5f * p1 + 4f * p2 - p3) * t +
                3f * (-p0 + 3f * p1 - 3f * p2 + p3) * t2
            );
        }

        public static Vector3 EvaluateCubicBezier(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            float u2 = u * u;
            float t2 = t * t;
            return (u2 * u) * p0
                 + (3f * u2 * t) * p1
                 + (3f * u * t2) * p2
                 + (t2 * t) * p3;
        }

        public static Vector3 EvaluateCubicBezierTangent(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, float t)
        {
            float u = 1f - t;
            Vector3 deriv = 3f * u * u * (p1 - p0)
                          + 6f * u * t * (p2 - p1)
                          + 3f * t * t * (p3 - p2);
            if (deriv.sqrMagnitude > 1e-8f)
            {
                return deriv.normalized;
            }

            Vector3 fallback = p3 - p0;
            return fallback.sqrMagnitude > 1e-8f ? fallback.normalized : Vector3.forward;
        }

        public static void BuildArcLengthTable(
            IReadOnlyList<Vector3> controlPoints,
            int sampleCount,
            Vector3[] sampledPoints,
            float[] cumulativeLengths)
        {
            if (sampledPoints == null || cumulativeLengths == null)
            {
                throw new ArgumentNullException("Output buffers must be non-null.");
            }

            if (sampleCount < 2 || sampledPoints.Length < sampleCount || cumulativeLengths.Length < sampleCount)
            {
                throw new ArgumentException("Sample count must be >= 2 and match preallocated buffer capacities.");
            }

            float accLength = 0f;
            Vector3 prev = EvaluatePosition(controlPoints, 0f);
            sampledPoints[0] = prev;
            cumulativeLengths[0] = 0f;

            for (int i = 1; i < sampleCount; i++)
            {
                float t = (float)i / (sampleCount - 1);
                Vector3 curr = EvaluatePosition(controlPoints, t);
                accLength += Vector3.Distance(prev, curr);
                sampledPoints[i] = curr;
                cumulativeLengths[i] = accLength;
                prev = curr;
            }
        }

        public static void BuildArcLengthTableFromPolyline(
            Vector3[] points,
            float[] cumulativeLengths,
            Vector3[] tangents)
        {
            if (points == null || cumulativeLengths == null || points.Length < 2)
            {
                return;
            }

            int count = points.Length;
            float acc = 0f;
            cumulativeLengths[0] = 0f;
            for (int i = 1; i < count; i++)
            {
                acc += Vector3.Distance(points[i - 1], points[i]);
                cumulativeLengths[i] = acc;
            }

            if (tangents != null && tangents.Length >= count)
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3 dir;
                    if (i == 0)
                    {
                        dir = points[1] - points[0];
                    }
                    else if (i == count - 1)
                    {
                        dir = points[count - 1] - points[count - 2];
                    }
                    else
                    {
                        dir = points[i + 1] - points[i - 1];
                    }

                    tangents[i] = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector3.forward;
                }
            }
        }

        public static float TotalLength(float[] cumulativeLengths)
        {
            if (cumulativeLengths == null || cumulativeLengths.Length == 0)
            {
                return 0f;
            }

            return cumulativeLengths[cumulativeLengths.Length - 1];
        }

        public static void SampleAtDistance(
            Vector3[] sampledPoints,
            float[] cumulativeLengths,
            float distance,
            out Vector3 position,
            out Vector3 tangent,
            Vector3[] sampledTangents = null)
        {
            if (sampledPoints == null || cumulativeLengths == null || sampledPoints.Length == 0)
            {
                position = Vector3.zero;
                tangent = Vector3.forward;
                return;
            }

            int count = sampledPoints.Length;
            if (count == 1)
            {
                position = sampledPoints[0];
                tangent = sampledTangents != null && sampledTangents.Length > 0 ? sampledTangents[0] : Vector3.forward;
                return;
            }

            float total = cumulativeLengths[count - 1];
            if (total <= 1e-5f)
            {
                position = sampledPoints[0];
                tangent = sampledTangents != null && sampledTangents.Length > 0 ? sampledTangents[0] : Vector3.forward;
                return;
            }

            float clamped = Mathf.Clamp(distance, 0f, total);

            // Binary search for segment [lo, lo + 1]
            int lo = 0;
            int hi = count - 2;
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                if (cumulativeLengths[mid + 1] < clamped)
                {
                    lo = mid + 1;
                }
                else if (cumulativeLengths[mid] > clamped)
                {
                    hi = mid - 1;
                }
                else
                {
                    lo = mid;
                    break;
                }
            }

            int idx = Mathf.Clamp(lo, 0, count - 2);
            float d0 = cumulativeLengths[idx];
            float d1 = cumulativeLengths[idx + 1];
            float span = d1 - d0;
            float lerpT = span > 1e-6f ? Mathf.Clamp01((clamped - d0) / span) : 0f;

            position = Vector3.LerpUnclamped(sampledPoints[idx], sampledPoints[idx + 1], lerpT);

            if (sampledTangents != null && sampledTangents.Length == count)
            {
                Vector3 tLerp = Vector3.LerpUnclamped(sampledTangents[idx], sampledTangents[idx + 1], lerpT);
                if (tLerp.sqrMagnitude > 1e-8f)
                {
                    tangent = tLerp.normalized;
                    return;
                }
            }

            Vector3 segDir = sampledPoints[idx + 1] - sampledPoints[idx];
            tangent = segDir.sqrMagnitude > 1e-8f ? segDir.normalized : Vector3.forward;
        }

        public static Vector3[] SampleTrimmedOffsetPath(
            IReadOnlyList<Vector3> controlPoints,
            float trimStartMeters,
            float trimEndMeters,
            float lateralOffsetRightMeters,
            bool reverseDirection,
            int outputSamples = 48)
        {
            const int denseCount = 256;
            Vector3[] densePts = new Vector3[denseCount];
            float[] denseLens = new float[denseCount];
            BuildArcLengthTable(controlPoints, denseCount, densePts, denseLens);

            float rawTotal = denseLens[denseCount - 1];
            float minS = Mathf.Clamp(trimStartMeters, 0f, Mathf.Max(0f, rawTotal - 1f));
            float maxS = Mathf.Clamp(rawTotal - trimEndMeters, minS + 0.5f, rawTotal);

            int n = Mathf.Max(2, outputSamples);
            Vector3[] result = new Vector3[n];

            for (int i = 0; i < n; i++)
            {
                float frac = (float)i / (n - 1);
                float s = reverseDirection
                    ? Mathf.Lerp(maxS, minS, frac)
                    : Mathf.Lerp(minS, maxS, frac);

                SampleAtDistance(densePts, denseLens, s, out Vector3 centerPos, out Vector3 fwdTangent);
                Vector3 travelTangent = reverseDirection ? -fwdTangent : fwdTangent;
                travelTangent.y = 0f;
                if (travelTangent.sqrMagnitude > 1e-8f)
                {
                    travelTangent.Normalize();
                }
                else
                {
                    travelTangent = Vector3.forward;
                }

                Vector3 right = Vector3.Cross(Vector3.up, travelTangent).normalized;
                result[i] = centerPos + right * lateralOffsetRightMeters;
            }

            return result;
        }

        public static Vector3[] SampleCircularArcCCW(
            Vector3 center,
            float radius,
            float startAngleRad,
            float endAngleRad,
            int outputSamples = 24)
        {
            float end = endAngleRad;
            while (end <= startAngleRad)
            {
                end += Mathf.PI * 2f;
            }

            int n = Mathf.Max(4, outputSamples);
            Vector3[] pts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float frac = (float)i / (n - 1);
                float angle = Mathf.Lerp(startAngleRad, end, frac);
                pts[i] = new Vector3(
                    center.x + radius * Mathf.Cos(angle),
                    center.y,
                    center.z + radius * Mathf.Sin(angle)
                );
            }

            return pts;
        }

        /// <summary>
        /// Samples a clockwise circulating roundabout arc (Indian Left-Hand Traffic).
        /// </summary>
        public static Vector3[] SampleCircularArcCW(
            Vector3 center,
            float radius,
            float startAngleRad,
            float endAngleRad,
            int outputSamples = 24)
        {
            float end = endAngleRad;
            while (end >= startAngleRad)
            {
                end -= Mathf.PI * 2f;
            }

            int n = Mathf.Max(4, outputSamples);
            Vector3[] pts = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float frac = (float)i / (n - 1);
                float angle = Mathf.Lerp(startAngleRad, end, frac);
                pts[i] = new Vector3(
                    center.x + radius * Mathf.Cos(angle),
                    center.y,
                    center.z + radius * Mathf.Sin(angle)
                );
            }

            return pts;
        }

        /// <summary>
        /// Samples a polyline directly (preserving sharp urban corners without Catmull-Rom overshoot),
        /// trimming junction clearance at both ends and shifting laterally (positive = right, negative = left).
        /// </summary>
        public static Vector3[] SampleTrimmedPolylineOffset(
            IReadOnlyList<Vector3> polylinePoints,
            float trimStartMeters,
            float trimEndMeters,
            float lateralOffsetRightMeters,
            bool reverseDirection,
            int outputSamples = 16)
        {
            if (polylinePoints == null || polylinePoints.Count < 2)
            {
                return new[] { Vector3.zero, Vector3.forward };
            }

            int rawCount = polylinePoints.Count;
            Vector3[] rawPts = new Vector3[rawCount];
            float[] rawLens = new float[rawCount];
            Vector3[] rawTans = new Vector3[rawCount];
            for (int i = 0; i < rawCount; i++)
            {
                rawPts[i] = polylinePoints[i];
            }
            BuildArcLengthTableFromPolyline(rawPts, rawLens, rawTans);

            float rawTotal = rawLens[rawCount - 1];
            float minS = Mathf.Clamp(trimStartMeters, 0f, Mathf.Max(0f, rawTotal - 1.0f));
            float maxS = Mathf.Clamp(rawTotal - trimEndMeters, minS + 0.5f, rawTotal);

            int n = Mathf.Max(2, outputSamples);
            Vector3[] result = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float frac = (float)i / (n - 1);
                float s = reverseDirection ? Mathf.Lerp(maxS, minS, frac) : Mathf.Lerp(minS, maxS, frac);
                SampleAtDistance(rawPts, rawLens, s, out Vector3 pos, out Vector3 fwdTan, rawTans);
                Vector3 travelTan = reverseDirection ? -fwdTan : fwdTan;
                travelTan.y = 0f;
                travelTan = travelTan.sqrMagnitude > 1e-8f ? travelTan.normalized : Vector3.forward;
                Vector3 right = Vector3.Cross(Vector3.up, travelTan).normalized;
                result[i] = pos + right * lateralOffsetRightMeters;
            }

            return result;
        }
    }
}
