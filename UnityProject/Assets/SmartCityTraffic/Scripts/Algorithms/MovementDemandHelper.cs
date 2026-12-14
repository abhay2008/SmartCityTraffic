using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.Algorithms
{
    internal struct LaneMovementDemand
    {
        public bool usedLegacyTelemetry;
        public int servableQueue;
        public float servableQueuePcu;
        public float servableOccupancy;
        public float scaledArrivalRate;
        public float maxWaitSeconds;
        public float timeSinceLastDetection;
        public float blockerClearanceBoost;
        public bool hasVehiclesForPhase;
        public bool hasServableInStopZone;
        public bool hasUnblockedServableDemand;
        public bool isLaneEmpty;
        public int servableVehicleCount;
        public float servableTotalPcu;
        public bool hasEmergencyVehicle;
        public bool hasBusPriority;
    }

    [NoAutoStaticsCleanup]
    internal static class MovementDemandHelper
    {
        public const float BlockerClearanceWeight = 2.5f;
        public const float DefaultStopLineWindowMeters = 28.0f;
        public const float DefaultQueuedSpeedThreshold = 1.5f;

        private static readonly List<IRoutedRoadVehicle> StopZoneScratch = new List<IRoutedRoadVehicle>(24);
        private static readonly List<IRoutedRoadVehicle> ConnectorZoneScratch = new List<IRoutedRoadVehicle>(24);

        public static bool ShouldUseLegacyTelemetry(LaneSegment lane)
        {
            if (lane == null)
            {
                return true;
            }

            if (lane.loopDetector != null && lane.loopDetector.HasOverrideTelemetry)
            {
                return true;
            }

            IReadOnlyList<IRoadVehicle> vehicles = lane.Vehicles;
            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    IRoadVehicle v = vehicles[i];
                    if (v != null && !(v is IRoutedRoadVehicle))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public static LaneMovementDemand AnalyzeLaneForPhase(
            SignalController controller,
            SignalPhase phase,
            LaneSegment lane)
        {
            if (lane == null || phase == null)
            {
                return new LaneMovementDemand
                {
                    usedLegacyTelemetry = true,
                    timeSinceLastDetection = 999f,
                    isLaneEmpty = true
                };
            }

            DetectorTelemetry tel = LocalAdaptiveController.ReadLaneTelemetry(lane);

            if (ShouldUseLegacyTelemetry(lane))
            {
                int q = Mathf.Max(0, tel.queueCount);
                bool hasVeh = q > 0 || tel.totalVehicleCount > 0;
                float rho = Mathf.Clamp01(tel.occupancy);
                float lambda = Mathf.Clamp(tel.arrivalRateVehPerSec, 0f, LocalAdaptiveController.MaxArrivalRate);
                int totalCnt = Mathf.Max(tel.totalVehicleCount, q);
                float qPcu = tel.queuePcu > 0f ? tel.queuePcu : q;
                float totPcu = tel.totalPcu > 0f ? tel.totalPcu : totalCnt;
                return new LaneMovementDemand
                {
                    usedLegacyTelemetry = true,
                    servableQueue = q,
                    servableQueuePcu = qPcu,
                    servableOccupancy = rho,
                    scaledArrivalRate = lambda,
                    maxWaitSeconds = tel.maxWaitSeconds,
                    timeSinceLastDetection = tel.timeSinceLastDetection,
                    blockerClearanceBoost = 0f,
                    hasVehiclesForPhase = hasVeh,
                    hasServableInStopZone = q > 0 || rho > 0.01f,
                    hasUnblockedServableDemand = hasVeh,
                    isLaneEmpty = tel.totalVehicleCount <= 0,
                    servableVehicleCount = totalCnt,
                    servableTotalPcu = totPcu,
                    hasEmergencyVehicle = tel.hasEmergencyVehicle,
                    hasBusPriority = tel.hasBusPriority
                };
            }

            float length = lane.TotalLength;
            float stopWindow = lane.loopDetector != null
                ? lane.loopDetector.stopLineWindowMeters
                : DefaultStopLineWindowMeters;
            float queueSpeedThresh = lane.loopDetector != null
                ? lane.loopDetector.queuedSpeedThreshold
                : DefaultQueuedSpeedThreshold;
            float stopStart = Mathf.Max(0f, length - stopWindow);
            float stopZoneLen = Mathf.Max(1.0f, length - stopStart);

            IReadOnlyList<IRoadVehicle> vehicles = lane.Vehicles;
            int totalVehiclesOnLane = 0;
            int phaseVehicleCountOnLane = 0;
            float phasePcuTotalOnLane = 0f;
            float phaseMaxWait = 0f;
            bool phaseHasEmergencyOnLane = false;
            bool phaseHasBusOnLane = false;

            StopZoneScratch.Clear();

            if (vehicles != null)
            {
                for (int i = 0; i < vehicles.Count; i++)
                {
                    IRoadVehicle v = vehicles[i];
                    if (v == null)
                    {
                        continue;
                    }

                    IRoutedRoadVehicle rv = (IRoutedRoadVehicle)v;
                    totalVehiclesOnLane++;

                    bool wantsPhase = IsVehicleInPhase(rv, phase);
                    if (wantsPhase)
                    {
                        float pcu = RoadVehicleExtensions.GetPcuWeight(rv);
                        phaseVehicleCountOnLane++;
                        phasePcuTotalOnLane += pcu;

                        if (RoadVehicleExtensions.IsEmergency(rv))
                        {
                            phaseHasEmergencyOnLane = true;
                        }

                        if (RoadVehicleExtensions.IsBus(rv))
                        {
                            phaseHasBusOnLane = true;
                        }

                        if ((rv.Speed <= queueSpeedThresh || rv.IsStopped) && rv.WaitSeconds > phaseMaxWait)
                        {
                            phaseMaxWait = rv.WaitSeconds;
                        }
                    }

                    float dist = rv.DistanceAlongLane;
                    if (dist >= stopStart && dist <= length + 0.5f)
                    {
                        StopZoneScratch.Add(rv);
                    }
                }
            }

            bool isLaneEmpty = totalVehiclesOnLane == 0;
            bool hasVehiclesForPhase = phaseVehicleCountOnLane > 0;

            SortDescendingByDistance(StopZoneScratch);

            IRoutedRoadVehicle head = StopZoneScratch.Count > 0 ? StopZoneScratch[0] : null;
            bool headBlocked = head != null &&
                head.UpcomingConnector != null &&
                !phase.ContainsConnector(head.UpcomingConnector);

            if (headBlocked)
            {
                StopZoneScratch.Clear();
                return new LaneMovementDemand
                {
                    usedLegacyTelemetry = false,
                    servableQueue = 0,
                    servableQueuePcu = 0f,
                    servableOccupancy = 0f,
                    scaledArrivalRate = 0f,
                    maxWaitSeconds = phaseMaxWait,
                    timeSinceLastDetection = 999f,
                    blockerClearanceBoost = 0f,
                    hasVehiclesForPhase = hasVehiclesForPhase,
                    hasServableInStopZone = false,
                    hasUnblockedServableDemand = false,
                    isLaneEmpty = false,
                    servableVehicleCount = 0,
                    servableTotalPcu = 0f,
                    hasEmergencyVehicle = false,
                    hasBusPriority = false
                };
            }

            int servableQueue = 0;
            float servableQueuePcu = 0f;
            int servableInZoneCount = 0;
            float servableInZonePcu = 0f;
            float servableOccMeters = 0f;
            bool hasServableInStopZone = false;
            bool hitBlockerInZone = false;
            bool servableEmergency = false;
            bool servableBus = false;

            for (int i = 0; i < StopZoneScratch.Count; i++)
            {
                IRoutedRoadVehicle rv = StopZoneScratch[i];
                bool wantsPhase = IsVehicleInPhase(rv, phase);

                if (!wantsPhase)
                {
                    if (rv.Speed <= queueSpeedThresh || rv.IsStopped)
                    {
                        hitBlockerInZone = true;
                        break;
                    }

                    continue;
                }

                float pcu = RoadVehicleExtensions.GetPcuWeight(rv);
                hasServableInStopZone = true;
                servableInZoneCount++;
                servableInZonePcu += pcu;
                servableOccMeters += rv.Length + 1.8f;

                if (RoadVehicleExtensions.IsEmergency(rv))
                {
                    servableEmergency = true;
                }

                if (RoadVehicleExtensions.IsBus(rv))
                {
                    servableBus = true;
                }

                if (rv.Speed <= queueSpeedThresh || rv.IsStopped)
                {
                    servableQueue++;
                    servableQueuePcu += pcu;
                }
            }

            float servableOccupancy = Mathf.Clamp01(servableOccMeters / stopZoneLen);
            bool hasUnblockedServable = servableQueue > 0 || hasServableInStopZone || phaseVehicleCountOnLane > 0;
            int servableVehicleCount = hitBlockerInZone ? servableInZoneCount : phaseVehicleCountOnLane;
            float servableTotalPcu = hitBlockerInZone ? servableInZonePcu : phasePcuTotalOnLane;

            if (!hitBlockerInZone)
            {
                servableEmergency |= phaseHasEmergencyOnLane;
                servableBus |= phaseHasBusOnLane;
            }

            float blockerClearanceBoost = 0f;
            if (head != null && IsVehicleInPhase(head, phase) && IsSharedLaneAcrossPhases(controller, lane))
            {
                float blockedBehindPcu = 0f;
                for (int i = 1; i < StopZoneScratch.Count; i++)
                {
                    IRoutedRoadVehicle rv = StopZoneScratch[i];
                    if (!IsVehicleInPhase(rv, phase) && (rv.Speed <= queueSpeedThresh || rv.IsStopped))
                    {
                        blockedBehindPcu += RoadVehicleExtensions.GetPcuWeight(rv);
                    }
                }

                if (blockedBehindPcu > 0f)
                {
                    blockerClearanceBoost = BlockerClearanceWeight * blockedBehindPcu;
                }
            }

            float scaledArrival = 0f;
            if (totalVehiclesOnLane > 0 && phaseVehicleCountOnLane > 0)
            {
                float rawLambda = Mathf.Clamp(tel.arrivalRateVehPerSec, 0f, LocalAdaptiveController.MaxArrivalRate);
                scaledArrival = rawLambda * ((float)phaseVehicleCountOnLane / totalVehiclesOnLane);
            }

            float timeSinceDet = hasServableInStopZone
                ? 0f
                : (isLaneEmpty ? tel.timeSinceLastDetection : 999f);

            StopZoneScratch.Clear();

            return new LaneMovementDemand
            {
                usedLegacyTelemetry = false,
                servableQueue = servableQueue,
                servableQueuePcu = servableQueuePcu,
                servableOccupancy = servableOccupancy,
                scaledArrivalRate = scaledArrival,
                maxWaitSeconds = phaseMaxWait,
                timeSinceLastDetection = timeSinceDet,
                blockerClearanceBoost = blockerClearanceBoost,
                hasVehiclesForPhase = hasVehiclesForPhase,
                hasServableInStopZone = hasServableInStopZone,
                hasUnblockedServableDemand = hasUnblockedServable,
                isLaneEmpty = isLaneEmpty,
                servableVehicleCount = servableVehicleCount,
                servableTotalPcu = servableTotalPcu,
                hasEmergencyVehicle = servableEmergency,
                hasBusPriority = servableBus
            };
        }

        public static int CountUnblockedConnectorVehicles(
            LaneSegment lane,
            SignalPhase phase,
            JunctionConnector targetConnector)
        {
            return CountUnblockedConnectorDemand(lane, phase, targetConnector, out _);
        }

        public static float ComputeUnblockedConnectorPcu(
            LaneSegment lane,
            SignalPhase phase,
            JunctionConnector targetConnector)
        {
            CountUnblockedConnectorDemand(lane, phase, targetConnector, out float pcuTotal);
            return pcuTotal;
        }

        public static int CountUnblockedConnectorDemand(
            LaneSegment lane,
            SignalPhase phase,
            JunctionConnector targetConnector,
            out float pcuTotal)
        {
            pcuTotal = 0f;
            if (lane == null || phase == null || targetConnector == null)
            {
                return 0;
            }

            IReadOnlyList<IRoadVehicle> vehicles = lane.Vehicles;
            if (vehicles == null || vehicles.Count == 0)
            {
                return 0;
            }

            float length = lane.TotalLength;
            float stopWindow = lane.loopDetector != null
                ? lane.loopDetector.stopLineWindowMeters
                : DefaultStopLineWindowMeters;
            float queueSpeedThresh = lane.loopDetector != null
                ? lane.loopDetector.queuedSpeedThreshold
                : DefaultQueuedSpeedThreshold;
            float stopStart = Mathf.Max(0f, length - stopWindow);

            ConnectorZoneScratch.Clear();
            int outsideZoneMatches = 0;
            float outsideZonePcu = 0f;

            for (int i = 0; i < vehicles.Count; i++)
            {
                IRoadVehicle v = vehicles[i];
                if (!(v is IRoutedRoadVehicle rv))
                {
                    continue;
                }

                float dist = rv.DistanceAlongLane;
                if (dist >= stopStart && dist <= length + 0.5f)
                {
                    ConnectorZoneScratch.Add(rv);
                }
                else if (rv.UpcomingConnector == targetConnector)
                {
                    outsideZoneMatches++;
                    outsideZonePcu += RoadVehicleExtensions.GetPcuWeight(rv);
                }
            }

            SortDescendingByDistance(ConnectorZoneScratch);

            IRoutedRoadVehicle head = ConnectorZoneScratch.Count > 0 ? ConnectorZoneScratch[0] : null;
            if (head != null && head.UpcomingConnector != null && !phase.ContainsConnector(head.UpcomingConnector))
            {
                ConnectorZoneScratch.Clear();
                return 0;
            }

            int count = 0;
            bool hitBlocker = false;
            for (int i = 0; i < ConnectorZoneScratch.Count; i++)
            {
                IRoutedRoadVehicle rv = ConnectorZoneScratch[i];
                if (!IsVehicleInPhase(rv, phase))
                {
                    if (rv.Speed <= queueSpeedThresh || rv.IsStopped)
                    {
                        hitBlocker = true;
                        break;
                    }

                    continue;
                }

                if (rv.UpcomingConnector == targetConnector)
                {
                    count++;
                    pcuTotal += RoadVehicleExtensions.GetPcuWeight(rv);
                }
            }

            if (!hitBlocker)
            {
                count += outsideZoneMatches;
                pcuTotal += outsideZonePcu;
            }

            ConnectorZoneScratch.Clear();
            return count;
        }

        public static bool IsVehicleInPhase(IRoutedRoadVehicle rv, SignalPhase phase)
        {
            if (rv == null || phase == null)
            {
                return false;
            }

            JunctionConnector upcoming = rv.UpcomingConnector;
            return upcoming == null || phase.ContainsConnector(upcoming);
        }

        public static bool IsSharedLaneAcrossPhases(SignalController controller, LaneSegment lane)
        {
            if (controller == null || controller.phases == null || lane == null)
            {
                return false;
            }

            int servingPhaseCount = 0;
            for (int p = 0; p < controller.phases.Count; p++)
            {
                SignalPhase phase = controller.phases[p];
                if (phase == null || phase.allowedConnectors == null)
                {
                    continue;
                }

                for (int c = 0; c < phase.allowedConnectors.Count; c++)
                {
                    JunctionConnector conn = phase.allowedConnectors[c];
                    if (conn != null && conn.incomingLane == lane)
                    {
                        servingPhaseCount++;
                        break;
                    }
                }

                if (servingPhaseCount >= 2)
                {
                    return true;
                }
            }

            return false;
        }

        private static void SortDescendingByDistance(List<IRoutedRoadVehicle> list)
        {
            for (int i = 1; i < list.Count; i++)
            {
                IRoutedRoadVehicle key = list[i];
                float keyDist = key.DistanceAlongLane;
                int j = i - 1;
                while (j >= 0 && list[j].DistanceAlongLane < keyDist)
                {
                    list[j + 1] = list[j];
                    j--;
                }

                list[j + 1] = key;
            }
        }
    }
}
