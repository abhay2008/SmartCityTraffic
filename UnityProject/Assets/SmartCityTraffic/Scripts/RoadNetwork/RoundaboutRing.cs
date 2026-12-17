using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [DisallowMultipleComponent]
    public class RoundaboutRing : MonoBehaviour
    {
        [Header("Geometry & Thresholds")]
        public Vector3 centerPosition = new Vector3(0f, 0f, 4f);
        public float centerIslandRadius = 10.0f;
        public float ringRadius = 14.0f;
        public float outerApronRadius = 17.5f;

        [Header("Yield-on-Entry Gap Rules")]
        public float criticalGapMeters = 10.5f;
        public float criticalTtcSeconds = 1.55f;
        public float deadlockWaitThresholdSeconds = 8.0f;
        public float deadlockImmediateClearMeters = 6.5f;
        public float maxEntryRingOccupancy = 0.48f;
        public float downstreamClearanceMeters = 11.0f;

        [Header("Circulating CW Arcs")]
        public List<LaneSegment> circulatingArcs = new List<LaneSegment>();

        public float GetCirculatingOccupancy()
        {
            if (circulatingArcs == null || circulatingArcs.Count == 0)
            {
                return 0f;
            }

            float totalLength = 0f;
            float occupiedMeters = 0f;

            for (int i = 0; i < circulatingArcs.Count; i++)
            {
                LaneSegment arc = circulatingArcs[i];
                if (arc == null)
                {
                    continue;
                }

                totalLength += arc.TotalLength;
                IReadOnlyList<IRoadVehicle> vehicles = arc.Vehicles;
                for (int vIdx = 0; vIdx < vehicles.Count; vIdx++)
                {
                    IRoadVehicle v = vehicles[vIdx];
                    if (v != null)
                    {
                        occupiedMeters += v.Length + 1.8f;
                    }
                }

                List<JunctionConnector> outgoing = arc.outgoingConnectors;
                if (outgoing != null)
                {
                    for (int cIdx = 0; cIdx < outgoing.Count; cIdx++)
                    {
                        JunctionConnector c = outgoing[cIdx];
                        if (!IsCirculatingContinuationConnector(c) && (c == null || !c.isRoundaboutExit))
                        {
                            continue;
                        }

                        if (IsCirculatingContinuationConnector(c))
                        {
                            totalLength += c.TotalLength;
                        }
                        IReadOnlyList<IRoadVehicle> connVehicles = c.Vehicles;
                        for (int vIdx = 0; vIdx < connVehicles.Count; vIdx++)
                        {
                            IRoadVehicle v = connVehicles[vIdx];
                            if (v != null)
                            {
                                occupiedMeters += v.Length + 1.8f;
                            }
                        }
                    }
                }

                List<JunctionConnector> incoming = arc.incomingConnectors;
                if (incoming != null)
                {
                    for (int cIdx = 0; cIdx < incoming.Count; cIdx++)
                    {
                        JunctionConnector c = incoming[cIdx];
                        if (c == null || !c.isRoundaboutEntry)
                        {
                            continue;
                        }

                        IReadOnlyList<IRoadVehicle> connVehicles = c.Vehicles;
                        for (int vIdx = 0; vIdx < connVehicles.Count; vIdx++)
                        {
                            IRoadVehicle v = connVehicles[vIdx];
                            if (v != null)
                            {
                                occupiedMeters += v.Length + 1.8f;
                            }
                        }
                    }
                }
            }

            if (totalLength <= 0.1f)
            {
                totalLength = 2f * Mathf.PI * Mathf.Max(1f, ringRadius);
            }

            return Mathf.Clamp01(occupiedMeters / totalLength);
        }

        public int GetCirculatingVehicleCount()
        {
            if (circulatingArcs == null)
            {
                return 0;
            }

            int total = 0;
            for (int i = 0; i < circulatingArcs.Count; i++)
            {
                LaneSegment arc = circulatingArcs[i];
                if (arc == null)
                {
                    continue;
                }

                total += arc.Vehicles.Count;

                List<JunctionConnector> outgoing = arc.outgoingConnectors;
                if (outgoing != null)
                {
                    for (int cIdx = 0; cIdx < outgoing.Count; cIdx++)
                    {
                        JunctionConnector c = outgoing[cIdx];
                        if (IsCirculatingContinuationConnector(c) || (c != null && c.isRoundaboutExit))
                        {
                            total += c.Vehicles.Count;
                        }
                    }
                }

                List<JunctionConnector> incoming = arc.incomingConnectors;
                if (incoming != null)
                {
                    for (int cIdx = 0; cIdx < incoming.Count; cIdx++)
                    {
                        JunctionConnector c = incoming[cIdx];
                        if (c != null && c.isRoundaboutEntry)
                        {
                            total += c.Vehicles.Count;
                        }
                    }
                }
            }

            return total;
        }

        public bool HasStalledCirculatingTraffic(float speedThreshold = 0.45f)
        {
            if (circulatingArcs == null)
            {
                return false;
            }

            int stalledCount = 0;
            for (int i = 0; i < circulatingArcs.Count; i++)
            {
                LaneSegment arc = circulatingArcs[i];
                if (arc == null)
                {
                    continue;
                }

                IReadOnlyList<IRoadVehicle> vehicles = arc.Vehicles;
                for (int vIdx = 0; vIdx < vehicles.Count; vIdx++)
                {
                    IRoadVehicle v = vehicles[vIdx];
                    if (v != null && v.Speed <= speedThreshold)
                    {
                        stalledCount++;
                        if (stalledCount >= 2)
                        {
                            return true;
                        }
                    }
                }

                List<JunctionConnector> outgoing = arc.outgoingConnectors;
                if (outgoing != null)
                {
                    for (int cIdx = 0; cIdx < outgoing.Count; cIdx++)
                    {
                        JunctionConnector c = outgoing[cIdx];
                        if (!IsCirculatingContinuationConnector(c) && (c == null || !c.isRoundaboutExit))
                        {
                            continue;
                        }

                        IReadOnlyList<IRoadVehicle> connVehicles = c.Vehicles;
                        for (int vIdx = 0; vIdx < connVehicles.Count; vIdx++)
                        {
                            IRoadVehicle v = connVehicles[vIdx];
                            if (v != null && v.Speed <= speedThreshold)
                            {
                                stalledCount++;
                                if (stalledCount >= 2)
                                {
                                    return true;
                                }
                            }
                        }
                    }
                }
            }

            return false;
        }

        public void GetCirculatingVehicles(List<IRoadVehicle> results)
        {
            results.Clear();
            if (circulatingArcs == null)
            {
                return;
            }

            for (int i = 0; i < circulatingArcs.Count; i++)
            {
                LaneSegment arc = circulatingArcs[i];
                if (arc == null)
                {
                    continue;
                }

                IReadOnlyList<IRoadVehicle> vehicles = arc.Vehicles;
                for (int vIdx = 0; vIdx < vehicles.Count; vIdx++)
                {
                    IRoadVehicle v = vehicles[vIdx];
                    if (v != null)
                    {
                        results.Add(v);
                    }
                }

                List<JunctionConnector> outgoing = arc.outgoingConnectors;
                if (outgoing != null)
                {
                    for (int cIdx = 0; cIdx < outgoing.Count; cIdx++)
                    {
                        JunctionConnector c = outgoing[cIdx];
                        if (!IsCirculatingContinuationConnector(c))
                        {
                            continue;
                        }

                        IReadOnlyList<IRoadVehicle> connVehicles = c.Vehicles;
                        for (int vIdx = 0; vIdx < connVehicles.Count; vIdx++)
                        {
                            IRoadVehicle v = connVehicles[vIdx];
                            if (v != null)
                            {
                                results.Add(v);
                            }
                        }
                    }
                }
            }
        }

        public float GetWorldAngleRad(Vector3 worldPos)
        {
            return Mathf.Atan2(worldPos.z - centerPosition.z, worldPos.x - centerPosition.x);
        }

        public bool EvaluateEntryGap(
            Vector3 entryPoint,
            float entryAngleRad,
            float waitingSeconds,
            out float minGapMeters,
            out float minTtcSeconds)
        {
            float circumference = 2f * Mathf.PI * Mathf.Max(1f, ringRadius);
            minGapMeters = circumference;
            minTtcSeconds = 999f;

            if (circulatingArcs == null || circulatingArcs.Count == 0)
            {
                return true;
            }

            float targetAngle = float.IsNaN(entryAngleRad) ? GetWorldAngleRad(entryPoint) : entryAngleRad;

            for (int i = 0; i < circulatingArcs.Count; i++)
            {
                LaneSegment arc = circulatingArcs[i];
                if (arc == null)
                {
                    continue;
                }

                IReadOnlyList<IRoadVehicle> vehicles = arc.Vehicles;
                for (int vIdx = 0; vIdx < vehicles.Count; vIdx++)
                {
                    IRoadVehicle v = vehicles[vIdx];
                    if (v == null)
                    {
                        continue;
                    }

                    Vector3 vehPos = arc.SamplePosition(v.DistanceAlongLane);
                    EvaluateCirculatingVehicleGap(v, vehPos, targetAngle, ref minGapMeters, ref minTtcSeconds);
                }

                List<JunctionConnector> outgoing = arc.outgoingConnectors;
                if (outgoing != null)
                {
                    for (int cIdx = 0; cIdx < outgoing.Count; cIdx++)
                    {
                        JunctionConnector c = outgoing[cIdx];
                        if (!IsCirculatingContinuationConnector(c))
                        {
                            continue;
                        }

                        IReadOnlyList<IRoadVehicle> connVehicles = c.Vehicles;
                        for (int vIdx = 0; vIdx < connVehicles.Count; vIdx++)
                        {
                            IRoadVehicle v = connVehicles[vIdx];
                            if (v == null)
                            {
                                continue;
                            }

                            Vector3 vehPos = (v as Component) != null
                                ? ((Component)v).transform.position
                                : c.SamplePosition(c.TotalLength * 0.5f);
                            EvaluateCirculatingVehicleGap(v, vehPos, targetAngle, ref minGapMeters, ref minTtcSeconds);
                        }
                    }
                }
            }

            // Anti-gridlock saturation & stall gate: never admit new vehicles when the circulating ring is
            // saturated or has stalled circulating vehicles, allowing the ring to drain cleanly out of exits.
            if (GetCirculatingOccupancy() >= maxEntryRingOccupancy || HasStalledCirculatingTraffic())
            {
                return false;
            }

            if (minGapMeters >= criticalGapMeters && minTtcSeconds >= criticalTtcSeconds)
            {
                return true;
            }

            // Deadlock wait override may only proceed if there is no stopped/slow queue immediately downstream.
            if (waitingSeconds >= deadlockWaitThresholdSeconds &&
                minGapMeters > deadlockImmediateClearMeters &&
                minTtcSeconds > 0.25f)
            {
                return true;
            }

            return false;
        }

        private static bool IsCirculatingContinuationConnector(JunctionConnector c)
        {
            return c != null && c.isRoundaboutConnector && !c.isRoundaboutEntry && !c.isRoundaboutExit;
        }

        private void EvaluateCirculatingVehicleGap(
            IRoadVehicle v,
            Vector3 vehPos,
            float targetAngle,
            ref float minGapMeters,
            ref float minTtcSeconds)
        {
            float vehAngle = GetWorldAngleRad(vehPos);
            // Clockwise (CW) Indian LHT yield-to-right gap: approaching vehicles have larger angle than entry
            float cwDeltaToEntry = NormalizeAngle0To2Pi(vehAngle - targetAngle);
            float downstreamArc = (2f * Mathf.PI - cwDeltaToEntry) * ringRadius;

            // Check for vehicles immediately downstream of the entry mouth (or queued/slow on the target arc)
            // so entering traffic never dives into the tail of a stopped circulating queue.
            if (downstreamArc < 5.5f || (downstreamArc < downstreamClearanceMeters && v.Speed <= 3.5f))
            {
                float clearance = Mathf.Max(0f, downstreamArc - v.Length * 0.5f);
                if (clearance < minGapMeters)
                {
                    minGapMeters = clearance;
                }

                if (v.Speed <= 3.5f)
                {
                    minTtcSeconds = 0f;
                }

                return;
            }

            // Signal-free fast-flow optimization: if an approaching circulating vehicle is already
            // scheduled to exit the roundabout BEFORE reaching this entry point, don't needlessly yield to it.
            if (v is IRoutedRoadVehicle routed &&
                routed.UpcomingConnector != null &&
                routed.UpcomingConnector.isRoundaboutExit)
            {
                float exitAngle = GetWorldAngleRad(routed.UpcomingConnector.StartPoint);
                float cwDeltaToExit = NormalizeAngle0To2Pi(vehAngle - exitAngle);
                if (cwDeltaToExit + 0.08f < cwDeltaToEntry)
                {
                    return;
                }
            }

            float rawGapMeters = cwDeltaToEntry * ringRadius;
            float gapMeters = Mathf.Max(0f, rawGapMeters - v.Length * 0.5f);
            if (gapMeters < minGapMeters)
            {
                minGapMeters = gapMeters;
            }

            float ttc = v.Speed > 0.25f ? gapMeters / v.Speed : 999f;
            if (ttc < minTtcSeconds)
            {
                minTtcSeconds = ttc;
            }
        }

        private static float NormalizeAngle0To2Pi(float angleRad)
        {
            const float twoPi = Mathf.PI * 2f;
            float result = angleRad % twoPi;
            if (result < 0f)
            {
                result += twoPi;
            }

            return result;
        }
    }
}
