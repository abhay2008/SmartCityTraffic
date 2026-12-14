using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.Algorithms
{
    public sealed class LocalAdaptiveController : ITrafficController
    {
        public const float QueueWeight = 1.0f;
        public const float OccupancyWeight = 4.0f;
        public const float ArrivalRateWeight = 1.5f;
        public const float MaxArrivalRate = 1.5f;
        public const float AntiStarvationCoeff = 0.35f;
        public const float AntiStarvationRate = 0.08f;
        public const float AntiStarvationMaxWaitCap = 45.0f;

        public const float GapOutThresholdSeconds = 2.2f;
        public const float MinCompetingScoreForGapOut = 0.25f;
        public const float StarvationOverrideWaitSeconds = 30.0f;
        public const float MinSwitchTargetScore = 0.01f;
        public const float PhaseSwitchHysteresis = 1.12f;
        public const float DynamicMaxGreenMinSeconds = 11.0f;
        public const float DynamicMaxGreenMaxSeconds = 24.0f;
        public const float BusPriorityBonusPcu = 4.5f;
        public const float EmergencySafetyMinGreenSeconds = 4.0f;

        private float[] _scoreBuffer = Array.Empty<float>();
        private float[] _maxWaitBuffer = Array.Empty<float>();
        private int[] _queueBuffer = Array.Empty<int>();
        private float[] _queuePcuBuffer = Array.Empty<float>();
        private bool[] _hasVehiclesBuffer = Array.Empty<bool>();
        private bool[] _hasUnblockedServableBuffer = Array.Empty<bool>();
        private bool[] _hasEmergencyBuffer = Array.Empty<bool>();
        private bool[] _usedLegacyBuffer = Array.Empty<bool>();
        private float[] _unservedSeconds = Array.Empty<float>();
        private float[] _phaseIdleSeconds = Array.Empty<float>();
        private int _lastActivePhaseIndex = -1;
        private readonly List<LaneSegment> _laneScratch = new List<LaneSegment>(8);
        private readonly List<LaneSegment> _activeLaneScratch = new List<LaneSegment>(8);
        private readonly List<LaneSegment> _candidateLaneScratch = new List<LaneSegment>(8);

        public ControlMode Mode => ControlMode.LocalAdaptive;
        public string DisplayName => "Local Adaptive";

        public void Initialize(SignalController controller)
        {
            EnsureBuffers(controller);
        }

        public float ComputePhaseScore(SignalController controller, int phaseIndex)
        {
            return ComputePhaseScoreInternal(
                controller,
                phaseIndex,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _,
                out _);
        }

        public ControllerDecision Evaluate(
            SignalController controller,
            float dt,
            IReadOnlyList<NeighborMessage> incomingMessages)
        {
            if (controller == null || controller.phases == null || controller.phases.Count == 0)
            {
                return default;
            }

            EnsureBuffers(controller);
            int phaseCount = controller.phases.Count;
            int activeIdx = Mathf.Clamp(controller.ActivePhaseIndex, 0, phaseCount - 1);
            SignalPhase currentPhase = controller.phases[activeIdx];

            if (activeIdx != _lastActivePhaseIndex)
            {
                _phaseIdleSeconds[activeIdx] = 0f;
                _lastActivePhaseIndex = activeIdx;
            }

            int activeQueue = 0;
            float activeQueuePcu = 0f;
            float activeMinTimeSinceDetection = 999f;
            float activeMaxWait = 0f;
            bool activeAnyServableInStopZone = false;
            bool activeAnyLegacyMode = false;
            bool activeAllLanesEmpty = true;

            for (int p = 0; p < phaseCount; p++)
            {
                float score = ComputePhaseScoreInternal(
                    controller,
                    p,
                    out int phaseQueue,
                    out float phaseQueuePcu,
                    out float phaseMinTimeSinceDet,
                    out float phaseMaxWait,
                    out bool phaseHasVehicles,
                    out bool phaseHasUnblockedServable,
                    out bool phaseAnyServableInStopZone,
                    out bool phaseAnyLegacyMode,
                    out bool phaseAllLanesEmpty,
                    out bool phaseHasEmergency);

                _scoreBuffer[p] = score;
                _maxWaitBuffer[p] = phaseMaxWait;
                _queueBuffer[p] = phaseQueue;
                _queuePcuBuffer[p] = phaseQueuePcu;
                _hasVehiclesBuffer[p] = phaseHasVehicles;
                _hasUnblockedServableBuffer[p] = phaseHasUnblockedServable;
                _hasEmergencyBuffer[p] = phaseHasEmergency;
                _usedLegacyBuffer[p] = phaseAnyLegacyMode;

                if (p == activeIdx)
                {
                    activeQueue = phaseQueue;
                    activeQueuePcu = phaseQueuePcu;
                    activeMinTimeSinceDetection = phaseMinTimeSinceDet;
                    activeMaxWait = phaseMaxWait;
                    activeAnyServableInStopZone = phaseAnyServableInStopZone;
                    activeAnyLegacyMode = phaseAnyLegacyMode;
                    activeAllLanesEmpty = phaseAllLanesEmpty;
                }
            }

            if (dt > 0f && controller.CurrentAspect == SignalAspect.Green)
            {
                if (activeAnyServableInStopZone)
                {
                    _phaseIdleSeconds[activeIdx] = 0f;
                }
                else
                {
                    _phaseIdleSeconds[activeIdx] += dt;
                }

                _unservedSeconds[activeIdx] = 0f;
                for (int p = 0; p < phaseCount; p++)
                {
                    if (p == activeIdx)
                    {
                        continue;
                    }

                    bool hasDemand = _queueBuffer[p] > 0 || _hasVehiclesBuffer[p];
                    if (!hasDemand)
                    {
                        _unservedSeconds[p] = 0f;
                    }
                    else if (_hasUnblockedServableBuffer[p])
                    {
                        _unservedSeconds[p] += dt;
                    }
                }
            }

            float activeIdleSeconds = activeAnyLegacyMode
                ? activeMinTimeSinceDetection
                : (activeAllLanesEmpty
                    ? Mathf.Max(_phaseIdleSeconds[activeIdx], activeMinTimeSinceDetection)
                    : _phaseIdleSeconds[activeIdx]);

            CollectUniqueIncomingLanes(currentPhase, _activeLaneScratch);

            int bestOtherIdx = activeIdx;
            float bestOtherScore = float.NegativeInfinity;
            bool anyOtherHighDemand = false;
            bool anyOtherStarving = false;
            bool anyOtherHasQueue = false;
            int mostStarvedIdx = -1;
            float mostStarvedWait = 0f;
            int longestUnservedIdx = -1;
            float longestUnservedWait = 0f;

            for (int offset = 1; offset < phaseCount; offset++)
            {
                int candidateIdx = (activeIdx + offset) % phaseCount;
                bool candidateHasDemand = _queueBuffer[candidateIdx] > 0 || _hasVehiclesBuffer[candidateIdx];
                if (!candidateHasDemand || !_hasUnblockedServableBuffer[candidateIdx])
                {
                    continue;
                }

                float candidateScore = _scoreBuffer[candidateIdx];
                bool sharesLane = SharesIncomingLane(_activeLaneScratch, controller.phases[candidateIdx], _candidateLaneScratch);
                float unserved = _unservedSeconds[candidateIdx];
                bool legacySharedWait = sharesLane && (_usedLegacyBuffer[activeIdx] || _usedLegacyBuffer[candidateIdx]);
                float candidateWait = legacySharedWait
                    ? unserved
                    : Mathf.Max(_maxWaitBuffer[candidateIdx], unserved);

                if (candidateScore > bestOtherScore)
                {
                    bestOtherScore = candidateScore;
                    bestOtherIdx = candidateIdx;
                }

                if (candidateScore > MinCompetingScoreForGapOut)
                {
                    anyOtherHighDemand = true;
                }

                if (_queueBuffer[candidateIdx] >= 1)
                {
                    anyOtherHasQueue = true;
                }

                if (unserved > longestUnservedWait)
                {
                    longestUnservedWait = unserved;
                    longestUnservedIdx = candidateIdx;
                }

                if (candidateWait >= StarvationOverrideWaitSeconds)
                {
                    anyOtherStarving = true;
                    if (candidateWait > mostStarvedWait)
                    {
                        mostStarvedWait = candidateWait;
                        mostStarvedIdx = candidateIdx;
                    }
                }
            }

            float minGreen = Mathf.Max(0.1f, currentPhase.minGreen);
            float maxGreen = Mathf.Max(minGreen, currentPhase.maxGreen);
            if (anyOtherHasQueue)
            {
                float pressureRatio = _scoreBuffer[activeIdx] / Mathf.Max(0.25f, bestOtherScore);
                float ratioT = Mathf.Clamp01((pressureRatio - 0.45f) / 1.85f);
                float dynamicCap = Mathf.Lerp(DynamicMaxGreenMinSeconds, DynamicMaxGreenMaxSeconds, ratioT);
                maxGreen = Mathf.Max(minGreen, Mathf.Min(maxGreen, dynamicCap));
            }

            float elapsed = controller.PhaseElapsed;
            bool activeHasEmergency = _hasEmergencyBuffer[activeIdx];
            int emergencyOtherIdx = -1;
            if (!activeHasEmergency)
            {
                for (int offset = 1; offset < phaseCount; offset++)
                {
                    int idx = (activeIdx + offset) % phaseCount;
                    if (_hasEmergencyBuffer[idx] && _hasUnblockedServableBuffer[idx])
                    {
                        emergencyOtherIdx = idx;
                        break;
                    }
                }
            }

            bool hasOtherPhase = phaseCount > 1;
            bool shouldSwitch = false;
            int nextPhaseIndex = activeIdx;
            bool isExtending = false;
            float remainingOrTarget;
            string reason;

            if (!hasOtherPhase)
            {
                remainingOrTarget = Mathf.Max(0f, maxGreen - elapsed);
                reason = "Single-phase adaptive hold";
            }
            else if (emergencyOtherIdx >= 0 && elapsed >= EmergencySafetyMinGreenSeconds - 1e-5f)
            {
                shouldSwitch = true;
                nextPhaseIndex = emergencyOtherIdx;
                remainingOrTarget = 0f;
                reason = $"EVP Ambulance Preemption -> P{emergencyOtherIdx}";
            }
            else if (elapsed < minGreen - 1e-5f)
            {
                remainingOrTarget = Mathf.Max(0f, minGreen - elapsed);
                reason = $"MinGreen hold ({elapsed:F1}/{minGreen:F1}s)";
            }
            else
            {
                // Lost-time hysteresis: retain active phase (1.12x) only while >= 2 queued vehicles remain
                float effectiveActiveScore = (activeQueue >= 2 || activeQueuePcu >= 1.5f)
                    ? _scoreBuffer[activeIdx] * PhaseSwitchHysteresis
                    : _scoreBuffer[activeIdx];

                bool maxOut = elapsed >= maxGreen - 1e-5f;
                bool hardStarvationByWait = mostStarvedIdx >= 0 &&
                    (mostStarvedWait >= 41.0f ||
                     _unservedSeconds[mostStarvedIdx] >= 18.0f ||
                     (activeQueue == 0 && activeMaxWait < 25.0f && mostStarvedWait >= 32.0f));
                bool hardStarvationByUnserved = longestUnservedIdx >= 0 && longestUnservedWait >= 18.0f;
                bool hardStarvation = hardStarvationByWait || hardStarvationByUnserved;

                bool emptyQueueYield = activeQueue == 0 &&
                    elapsed >= Mathf.Max(minGreen, currentPhase.fixedGreenDuration * 0.65f) - 1e-5f &&
                    bestOtherScore > effectiveActiveScore * 1.25f + 1.0f;
                bool gapOut = activeQueue == 0 &&
                    ((activeIdleSeconds > GapOutThresholdSeconds && anyOtherHighDemand) ||
                     anyOtherStarving ||
                     emptyQueueYield);

                bool canSwitchToBestOther = bestOtherIdx != activeIdx &&
                    bestOtherScore > MinSwitchTargetScore &&
                    _hasUnblockedServableBuffer[bestOtherIdx] &&
                    (_queueBuffer[bestOtherIdx] > 0 || _hasVehiclesBuffer[bestOtherIdx]);

                if (hardStarvation || ((gapOut || maxOut) && canSwitchToBestOther))
                {
                    int targetIdx;
                    if (hardStarvationByWait && mostStarvedIdx >= 0)
                    {
                        targetIdx = mostStarvedIdx;
                    }
                    else if (hardStarvationByUnserved && longestUnservedIdx >= 0)
                    {
                        targetIdx = longestUnservedIdx;
                    }
                    else if (anyOtherStarving && mostStarvedIdx >= 0)
                    {
                        targetIdx = mostStarvedIdx;
                    }
                    else
                    {
                        targetIdx = bestOtherIdx;
                    }

                    shouldSwitch = true;
                    nextPhaseIndex = targetIdx;
                    remainingOrTarget = 0f;

                    if (hardStarvation)
                    {
                        float starvSec = hardStarvationByWait ? mostStarvedWait : longestUnservedWait;
                        reason = $"Hard anti-starvation ({starvSec:F1}s) -> P{targetIdx}";
                    }
                    else if (maxOut)
                    {
                        reason = $"Max-Out ({elapsed:F1}s) -> P{targetIdx}";
                    }
                    else if (anyOtherStarving && mostStarvedIdx >= 0)
                    {
                        reason = $"Anti-starvation gap switch ({mostStarvedWait:F1}s) -> P{targetIdx}";
                    }
                    else if (emptyQueueYield && activeIdleSeconds <= GapOutThresholdSeconds)
                    {
                        reason = $"Empty-queue yield ({elapsed:F1}s) -> P{targetIdx}";
                    }
                    else
                    {
                        reason = $"Gap-Out ({activeIdleSeconds:F1}s idle) -> P{targetIdx}";
                    }
                }
                else
                {
                    shouldSwitch = false;
                    remainingOrTarget = Mathf.Max(0f, maxGreen - elapsed);
                    if (activeQueue > 0 && elapsed < maxGreen - 1e-5f)
                    {
                        isExtending = true;
                        reason = $"Extending green (Q={activeQueue}, S={_scoreBuffer[activeIdx]:F2})";
                    }
                    else
                    {
                        reason = "Holding green (low competing demand)";
                    }
                }
            }

            return new ControllerDecision
            {
                nextPhaseIndex = nextPhaseIndex,
                shouldSwitch = shouldSwitch,
                reason = reason,
                activePhaseScore = _scoreBuffer[activeIdx],
                phaseScores = _scoreBuffer,
                isExtending = isExtending,
                targetOrRemainingSeconds = remainingOrTarget
            };
        }

        public IReadOnlyList<NeighborMessage> ProduceOutgoingMessages(SignalController controller, float simTime)
        {
            return Array.Empty<NeighborMessage>();
        }

        public void ResetControllerState()
        {
            _lastActivePhaseIndex = -1;

            if (_scoreBuffer.Length > 0)
            {
                Array.Clear(_scoreBuffer, 0, _scoreBuffer.Length);
            }

            if (_maxWaitBuffer.Length > 0)
            {
                Array.Clear(_maxWaitBuffer, 0, _maxWaitBuffer.Length);
            }

            if (_queueBuffer.Length > 0)
            {
                Array.Clear(_queueBuffer, 0, _queueBuffer.Length);
            }

            if (_queuePcuBuffer.Length > 0)
            {
                Array.Clear(_queuePcuBuffer, 0, _queuePcuBuffer.Length);
            }

            if (_hasVehiclesBuffer.Length > 0)
            {
                Array.Clear(_hasVehiclesBuffer, 0, _hasVehiclesBuffer.Length);
            }

            if (_hasUnblockedServableBuffer.Length > 0)
            {
                Array.Clear(_hasUnblockedServableBuffer, 0, _hasUnblockedServableBuffer.Length);
            }

            if (_hasEmergencyBuffer.Length > 0)
            {
                Array.Clear(_hasEmergencyBuffer, 0, _hasEmergencyBuffer.Length);
            }

            if (_usedLegacyBuffer.Length > 0)
            {
                Array.Clear(_usedLegacyBuffer, 0, _usedLegacyBuffer.Length);
            }

            if (_unservedSeconds.Length > 0)
            {
                Array.Clear(_unservedSeconds, 0, _unservedSeconds.Length);
            }

            if (_phaseIdleSeconds.Length > 0)
            {
                Array.Clear(_phaseIdleSeconds, 0, _phaseIdleSeconds.Length);
            }
        }

        private float ComputePhaseScoreInternal(
            SignalController controller,
            int phaseIndex,
            out int totalQueue,
            out float totalQueuePcu,
            out float minTimeSinceDetection,
            out float maxWaitSeconds,
            out bool hasVehicles,
            out bool hasUnblockedServable,
            out bool anyServableInStopZone,
            out bool anyLegacyMode,
            out bool allLanesEmpty,
            out bool hasEmergencyVehicle)
        {
            totalQueue = 0;
            totalQueuePcu = 0f;
            minTimeSinceDetection = 999f;
            maxWaitSeconds = 0f;
            hasVehicles = false;
            hasUnblockedServable = false;
            anyServableInStopZone = false;
            anyLegacyMode = false;
            allLanesEmpty = true;
            hasEmergencyVehicle = false;

            if (controller == null || controller.phases == null ||
                phaseIndex < 0 || phaseIndex >= controller.phases.Count)
            {
                return 0f;
            }

            SignalPhase phase = controller.phases[phaseIndex];
            if (phase == null)
            {
                return 0f;
            }

            CollectUniqueIncomingLanes(phase, _laneScratch);

            float demandSum = 0f;
            for (int i = 0; i < _laneScratch.Count; i++)
            {
                LaneSegment lane = _laneScratch[i];
                LaneMovementDemand demand = MovementDemandHelper.AnalyzeLaneForPhase(controller, phase, lane);

                if (demand.usedLegacyTelemetry)
                {
                    anyLegacyMode = true;
                }

                if (!demand.isLaneEmpty)
                {
                    allLanesEmpty = false;
                }

                if (demand.hasVehiclesForPhase)
                {
                    hasVehicles = true;
                }

                if (demand.hasUnblockedServableDemand)
                {
                    hasUnblockedServable = true;
                }

                if (demand.hasServableInStopZone)
                {
                    anyServableInStopZone = true;
                }

                if (demand.hasEmergencyVehicle)
                {
                    hasEmergencyVehicle = true;
                }

                totalQueue += demand.servableQueue;
                totalQueuePcu += demand.servableQueuePcu;
                float busBonus = demand.hasBusPriority ? BusPriorityBonusPcu : 0f;
                demandSum += QueueWeight * demand.servableQueuePcu +
                    OccupancyWeight * demand.servableOccupancy +
                    ArrivalRateWeight * demand.scaledArrivalRate +
                    demand.blockerClearanceBoost +
                    busBonus;

                if (demand.maxWaitSeconds > maxWaitSeconds)
                {
                    maxWaitSeconds = demand.maxWaitSeconds;
                }

                if (demand.timeSinceLastDetection < minTimeSinceDetection)
                {
                    minTimeSinceDetection = demand.timeSinceLastDetection;
                }
            }

            float clampedWait = Mathf.Clamp(maxWaitSeconds, 0f, AntiStarvationMaxWaitCap);
            float antiStarvation = AntiStarvationCoeff * (Mathf.Exp(AntiStarvationRate * clampedWait) - 1.0f);
            return demandSum + antiStarvation;
        }

        internal static bool SharesIncomingLane(
            List<LaneSegment> activeLanes,
            SignalPhase candidatePhase,
            List<LaneSegment> candidateScratch)
        {
            if (activeLanes == null || activeLanes.Count == 0 || candidatePhase == null)
            {
                return false;
            }

            CollectUniqueIncomingLanes(candidatePhase, candidateScratch);
            for (int i = 0; i < candidateScratch.Count; i++)
            {
                LaneSegment lane = candidateScratch[i];
                if (lane != null && activeLanes.Contains(lane))
                {
                    return true;
                }
            }

            return false;
        }

        internal static void CollectUniqueIncomingLanes(SignalPhase phase, List<LaneSegment> results)
        {
            results.Clear();
            if (phase == null)
            {
                return;
            }

            if (phase.servedIncomingLanes != null && phase.servedIncomingLanes.Count > 0)
            {
                for (int i = 0; i < phase.servedIncomingLanes.Count; i++)
                {
                    LaneSegment lane = phase.servedIncomingLanes[i];
                    if (lane != null && !results.Contains(lane))
                    {
                        results.Add(lane);
                    }
                }

                return;
            }

            if (phase.allowedConnectors != null)
            {
                for (int i = 0; i < phase.allowedConnectors.Count; i++)
                {
                    JunctionConnector c = phase.allowedConnectors[i];
                    if (c != null && c.incomingLane != null && !results.Contains(c.incomingLane))
                    {
                        results.Add(c.incomingLane);
                    }
                }
            }
        }

        internal static DetectorTelemetry ReadLaneTelemetry(LaneSegment lane)
        {
            if (lane == null)
            {
                return default;
            }

            if (lane.loopDetector != null)
            {
                return lane.loopDetector.GetTelemetry();
            }

            int queueCount = lane.GetQueueCount();
            int totalCount = lane.Vehicles != null ? lane.Vehicles.Count : 0;
            float maxWait = 0f;

            if (lane.Vehicles != null)
            {
                for (int i = 0; i < lane.Vehicles.Count; i++)
                {
                    IRoadVehicle v = lane.Vehicles[i];
                    if (v != null && (v.Speed <= 1.5f || v.IsStopped) && v.WaitSeconds > maxWait)
                    {
                        maxWait = v.WaitSeconds;
                    }
                }
            }

            return new DetectorTelemetry
            {
                laneId = lane.laneId,
                queueCount = queueCount,
                totalVehicleCount = totalCount,
                occupancy = lane.GetOccupancy(),
                arrivalRateVehPerSec = 0f,
                timeSinceLastDetection = totalCount > 0 ? 0f : 10.0f,
                maxWaitSeconds = maxWait,
                platoonEtaSeconds = 999f
            };
        }

        private void EnsureBuffers(SignalController controller)
        {
            int count = controller != null && controller.phases != null ? controller.phases.Count : 0;
            if (_scoreBuffer.Length != count)
            {
                _scoreBuffer = count > 0 ? new float[count] : Array.Empty<float>();
                _maxWaitBuffer = count > 0 ? new float[count] : Array.Empty<float>();
                _queueBuffer = count > 0 ? new int[count] : Array.Empty<int>();
                _queuePcuBuffer = count > 0 ? new float[count] : Array.Empty<float>();
                _hasVehiclesBuffer = count > 0 ? new bool[count] : Array.Empty<bool>();
                _hasUnblockedServableBuffer = count > 0 ? new bool[count] : Array.Empty<bool>();
                _hasEmergencyBuffer = count > 0 ? new bool[count] : Array.Empty<bool>();
                _usedLegacyBuffer = count > 0 ? new bool[count] : Array.Empty<bool>();
                _unservedSeconds = count > 0 ? new float[count] : Array.Empty<float>();
                _phaseIdleSeconds = count > 0 ? new float[count] : Array.Empty<float>();
                _lastActivePhaseIndex = -1;
            }
        }
    }
}
