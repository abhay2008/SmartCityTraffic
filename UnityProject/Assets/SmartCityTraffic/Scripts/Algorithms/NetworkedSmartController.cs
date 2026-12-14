using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.Algorithms
{
    public sealed class NetworkedSmartController : ITrafficController
    {
        public const float BackpressureWeight = 0.85f;
        public const float DownstreamWeight = 1.15f;
        public const float SpillbackRampStartOccupancy = 0.65f;
        public const float SpillbackOccupancyThreshold = 0.88f;
        public const float SpillbackPenaltyFactor = 0.15f;
        public const float UpstreamBackpressureEmitThreshold = 0.65f;

        public const float PhaseSwitchHysteresis = 1.12f;
        public const float DynamicMaxGreenMinSeconds = 11.0f;
        public const float DynamicMaxGreenMaxSeconds = 24.0f;
        public const float BusPriorityBonusPcu = 4.5f;
        public const float EmergencySafetyMinGreenSeconds = 4.0f;

        public const float PlatoonBonusWeight = 1.4f;
        public const float PlatoonMaxEtaWindow = 9.0f;
        public const float PlatoonEtaDenominator = 10.0f;
        public const float PlatoonHoldEtaThreshold = 4.0f;
        public const float PlatoonHoldDownstreamOccThreshold = 0.75f;

        public const float RoundaboutThrottleStrength = 0.75f;
        public const float StandardGapOutSeconds = 2.2f;
        public const float ThrottledGapOutSeconds = 1.2f;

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
        private readonly List<JunctionConnector> _connectorScratch = new List<JunctionConnector>(12);
        private readonly List<NeighborMessage> _outgoingBuffer = new List<NeighborMessage>(12);
        private readonly HashSet<string> _roundaboutSenderIdsScratch = new HashSet<string>(StringComparer.Ordinal);
        private RoadGraph _cachedRoadGraph;

        public ControlMode Mode => ControlMode.NetworkedSmart;
        public string DisplayName => "Networked Smart";

        public void Initialize(SignalController controller)
        {
            EnsureBuffers(controller);
        }

        public float ComputePhaseScore(SignalController controller, int phaseIndex)
        {
            IReadOnlyList<NeighborMessage> msgs = controller != null ? controller.IncomingMessages : null;
            return ComputePhaseScore(controller, phaseIndex, msgs);
        }

        public float ComputePhaseScore(
            SignalController controller,
            int phaseIndex,
            IReadOnlyList<NeighborMessage> incomingMessages)
        {
            return ComputePhaseScoreInternal(
                controller,
                phaseIndex,
                incomingMessages,
                out _,
                out _,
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
            string myNodeId = controller.intersectionNode != null
                ? controller.intersectionNode.nodeId
                : string.Empty;

            if (activeIdx != _lastActivePhaseIndex)
            {
                _phaseIdleSeconds[activeIdx] = 0f;
                _lastActivePhaseIndex = activeIdx;
            }

            int activeQueue = 0;
            float activeQueuePcu = 0f;
            float activeMinTimeSinceDet = 999f;
            float activeMaxWait = 0f;
            bool activeAnyServableInStopZone = false;
            bool activeAnyLegacyMode = false;
            bool activeAllLanesEmpty = true;
            bool activePlatoonHold = false;
            bool activeUseAcceleratedGapOut = false;

            for (int p = 0; p < phaseCount; p++)
            {
                float score = ComputePhaseScoreInternal(
                    controller,
                    p,
                    incomingMessages,
                    out int phaseQueue,
                    out float phaseQueuePcu,
                    out float phaseMinTimeSinceDet,
                    out float phaseMaxWait,
                    out bool phaseHasVehicles,
                    out bool phaseHasUnblockedServable,
                    out bool phaseAnyServableInStopZone,
                    out bool phaseAnyLegacyMode,
                    out bool phaseAllLanesEmpty,
                    out bool phaseHasEmergency,
                    out bool platoonHold,
                    out bool acceleratedGapOut);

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
                    activeMinTimeSinceDet = phaseMinTimeSinceDet;
                    activeMaxWait = phaseMaxWait;
                    activeAnyServableInStopZone = phaseAnyServableInStopZone;
                    activeAnyLegacyMode = phaseAnyLegacyMode;
                    activeAllLanesEmpty = phaseAllLanesEmpty;
                    activePlatoonHold = platoonHold;
                    activeUseAcceleratedGapOut = acceleratedGapOut;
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
                ? activeMinTimeSinceDet
                : (activeAllLanesEmpty
                    ? Mathf.Max(_phaseIdleSeconds[activeIdx], activeMinTimeSinceDet)
                    : _phaseIdleSeconds[activeIdx]);

            LocalAdaptiveController.CollectUniqueIncomingLanes(currentPhase, _activeLaneScratch);

            int bestOtherIdx = activeIdx;
            float bestOtherScore = float.NegativeInfinity;
            bool anyOtherHighDemand = false;
            bool anyOtherStarving = false;
            bool anyOtherHasQueue = false;
            int mostStarvedIdx = -1;
            float mostStarvedWait = 0f;
            int longestUnservedIdx = -1;
            float longestUnservedWait = 0f;
            float maxCompetingWait = 0f;

            for (int offset = 1; offset < phaseCount; offset++)
            {
                int candidateIdx = (activeIdx + offset) % phaseCount;
                bool candidateHasDemand = _queueBuffer[candidateIdx] > 0 || _hasVehiclesBuffer[candidateIdx];
                if (!candidateHasDemand || !_hasUnblockedServableBuffer[candidateIdx])
                {
                    continue;
                }

                float candidateScore = _scoreBuffer[candidateIdx];
                bool sharesLane = LocalAdaptiveController.SharesIncomingLane(
                    _activeLaneScratch,
                    controller.phases[candidateIdx],
                    _candidateLaneScratch);
                float unserved = _unservedSeconds[candidateIdx];
                bool legacySharedWait = sharesLane && (_usedLegacyBuffer[activeIdx] || _usedLegacyBuffer[candidateIdx]);
                float candidateWait = legacySharedWait
                    ? unserved
                    : Mathf.Max(_maxWaitBuffer[candidateIdx], unserved);

                if (candidateWait > maxCompetingWait)
                {
                    maxCompetingWait = candidateWait;
                }

                if (candidateScore > bestOtherScore)
                {
                    bestOtherScore = candidateScore;
                    bestOtherIdx = candidateIdx;
                }

                if (candidateScore > LocalAdaptiveController.MinCompetingScoreForGapOut)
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

                if (candidateWait >= LocalAdaptiveController.StarvationOverrideWaitSeconds)
                {
                    anyOtherStarving = true;
                    if (candidateWait > mostStarvedWait)
                    {
                        mostStarvedWait = candidateWait;
                        mostStarvedIdx = candidateIdx;
                    }
                }
            }

            bool activeDownstreamBlocked = IsPhaseDownstreamBlocked(currentPhase, incomingMessages, myNodeId);

            // Lost-time hysteresis: retain active phase (1.12x) only while activeQueue >= 2 and downstream uncongested
            float effectiveActiveScore = ((activeQueue >= 2 || activeQueuePcu >= 1.5f) && !activeDownstreamBlocked)
                ? _scoreBuffer[activeIdx] * PhaseSwitchHysteresis
                : _scoreBuffer[activeIdx];

            float minGreen = Mathf.Max(0.1f, currentPhase.minGreen);
            float maxGreen = Mathf.Max(minGreen, currentPhase.maxGreen);
            if (anyOtherHasQueue)
            {
                float pressureRatio = effectiveActiveScore / Mathf.Max(0.25f, bestOtherScore);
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
                reason = "Single-phase networked hold";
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
                bool maxOut = elapsed >= maxGreen - 1e-5f;
                bool hardStarvationByWait = mostStarvedIdx >= 0 &&
                    (mostStarvedWait >= 41.0f ||
                     _unservedSeconds[mostStarvedIdx] >= 20.0f ||
                     (activeQueue == 0 && activeMaxWait < 25.0f && mostStarvedWait >= 32.0f));
                bool hardStarvationByUnserved = longestUnservedIdx >= 0 && longestUnservedWait >= 20.0f;
                bool hardStarvation = hardStarvationByWait || hardStarvationByUnserved;

                bool downstreamBlockedSkip = false;
                int unblockedTargetIdx = -1;
                if (elapsed >= Mathf.Max(minGreen, 5.5f) - 1e-5f && activeDownstreamBlocked)
                {
                    unblockedTargetIdx = FindBestUnblockedCompetingPhase(
                        controller,
                        activeIdx,
                        incomingMessages,
                        myNodeId);
                    downstreamBlockedSkip = unblockedTargetIdx >= 0;
                }

                float gapThreshold = activeUseAcceleratedGapOut ? ThrottledGapOutSeconds : StandardGapOutSeconds;
                bool allowPlatoonHold = activePlatoonHold &&
                    !maxOut &&
                    !hardStarvation &&
                    !downstreamBlockedSkip &&
                    !activeDownstreamBlocked &&
                    elapsed < 12.0f &&
                    maxCompetingWait < 16.0f &&
                    longestUnservedWait < 13.0f &&
                    effectiveActiveScore >= bestOtherScore * 0.45f;

                if (allowPlatoonHold)
                {
                    shouldSwitch = false;
                    isExtending = true;
                    remainingOrTarget = Mathf.Max(0f, maxGreen - elapsed);
                    reason = "Green-Wave platoon hold (ETA <= 4.0s)";
                }
                else
                {
                    bool emptyQueueYield = activeQueue == 0 &&
                        elapsed >= Mathf.Max(minGreen, currentPhase.fixedGreenDuration * 0.65f) - 1e-5f &&
                        bestOtherScore > effectiveActiveScore * 1.25f + 1.0f;
                    bool gapOut = activeQueue == 0 &&
                        ((activeIdleSeconds > gapThreshold && anyOtherHighDemand) ||
                         anyOtherStarving ||
                         emptyQueueYield);

                    bool canSwitchToBestOther = bestOtherIdx != activeIdx &&
                        bestOtherScore > LocalAdaptiveController.MinSwitchTargetScore &&
                        _hasUnblockedServableBuffer[bestOtherIdx] &&
                        (_queueBuffer[bestOtherIdx] > 0 || _hasVehiclesBuffer[bestOtherIdx]);

                    if (hardStarvation ||
                        downstreamBlockedSkip ||
                        ((gapOut || maxOut) && canSwitchToBestOther))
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
                        else if (downstreamBlockedSkip && unblockedTargetIdx >= 0)
                        {
                            targetIdx = unblockedTargetIdx;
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
                        else if (downstreamBlockedSkip)
                        {
                            reason = $"Downstream blocked skip -> P{targetIdx}";
                        }
                        else if (maxOut)
                        {
                            reason = $"Max-Out ({elapsed:F1}s) -> P{targetIdx}";
                        }
                        else if (anyOtherStarving && mostStarvedIdx >= 0)
                        {
                            reason = $"Anti-starvation gap switch ({mostStarvedWait:F1}s) -> P{targetIdx}";
                        }
                        else if (activeUseAcceleratedGapOut && activeIdleSeconds > gapThreshold && anyOtherHighDemand)
                        {
                            reason = $"RB_1 Throttled Gap-Out ({activeIdleSeconds:F1}s) -> P{targetIdx}";
                        }
                        else if (emptyQueueYield && activeIdleSeconds <= gapThreshold)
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
                            reason = $"Networked extend (Q={activeQueue}, S={_scoreBuffer[activeIdx]:F2})";
                        }
                        else
                        {
                            reason = "Holding green (networked)";
                        }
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
            _outgoingBuffer.Clear();
            if (controller == null || controller.intersectionNode == null)
            {
                return _outgoingBuffer;
            }

            IntersectionNode node = controller.intersectionNode;
            string myNodeId = node.nodeId ?? string.Empty;

            // 1. Downstream PlatoonFeedForward along outgoing corridors toward signalized junctions
            if (node.outgoingLanes != null)
            {
                SignalPhase activePhase = controller.ActivePhase;
                bool isGreen = controller.CurrentAspect == SignalAspect.Green;

                for (int i = 0; i < node.outgoingLanes.Count; i++)
                {
                    LaneSegment outLane = node.outgoingLanes[i];
                    if (outLane == null || outLane.isSinkLane || string.IsNullOrEmpty(outLane.toNodeId))
                    {
                        continue;
                    }

                    if (!IsSignalizedDestination(outLane))
                    {
                        continue;
                    }

                    int platoonCount = 0;
                    float platoonPcu = 0f;
                    float minEta = 999f;

                    IReadOnlyList<IRoadVehicle> outVehicles = outLane.Vehicles;
                    float outLen = Mathf.Max(1.0f, outLane.TotalLength);
                    for (int vIdx = 0; vIdx < outVehicles.Count; vIdx++)
                    {
                        IRoadVehicle v = outVehicles[vIdx];
                        if (v == null || v.Speed <= 1.0f)
                        {
                            continue;
                        }

                        if (v is IRoutedRoadVehicle routed &&
                            routed.UpcomingConnector != null &&
                            !routed.UpcomingConnector.isSignalized)
                        {
                            continue;
                        }

                        float remainingDist = Mathf.Max(0f, outLen - v.DistanceAlongLane);
                        float eta = remainingDist / Mathf.Max(v.Speed, 3.0f);
                        if (eta <= PlatoonMaxEtaWindow)
                        {
                            platoonCount++;
                            platoonPcu += RoadVehicleExtensions.GetPcuWeight(v);
                            if (eta < minEta)
                            {
                                minEta = eta;
                            }
                        }
                    }

                    // Also anticipate vehicles currently discharging on active green connectors into outLane
                    if (isGreen && activePhase != null && activePhase.allowedConnectors != null)
                    {
                        for (int cIdx = 0; cIdx < activePhase.allowedConnectors.Count; cIdx++)
                        {
                            JunctionConnector c = activePhase.allowedConnectors[cIdx];
                            if (c == null || c.outgoingLane != outLane || c.incomingLane == null)
                            {
                                continue;
                            }

                            LaneSegment inLane = c.incomingLane;
                            float inLen = inLane.TotalLength;
                            IReadOnlyList<IRoadVehicle> inVehicles = inLane.Vehicles;
                            for (int vIdx = 0; vIdx < inVehicles.Count; vIdx++)
                            {
                                IRoadVehicle v = inVehicles[vIdx];
                                if (v == null)
                                {
                                    continue;
                                }

                                if (v is IRoutedRoadVehicle routed &&
                                    routed.UpcomingConnector != null &&
                                    routed.UpcomingConnector != c)
                                {
                                    continue;
                                }

                                float distToStop = Mathf.Max(0f, inLen - v.DistanceAlongLane);
                                if (distToStop > 32.0f)
                                {
                                    continue;
                                }

                                float approxSpeed = Mathf.Max(v.Speed, Mathf.Min(outLane.speedLimit, 8.0f));
                                float eta = (distToStop + c.TotalLength + outLen) / approxSpeed;
                                if (eta <= PlatoonMaxEtaWindow)
                                {
                                    platoonCount++;
                                    platoonPcu += RoadVehicleExtensions.GetPcuWeight(v);
                                    if (eta < minEta)
                                    {
                                        minEta = eta;
                                    }
                                }
                            }
                        }
                    }

                    if (platoonCount > 0 && minEta <= PlatoonMaxEtaWindow)
                    {
                        float outOcc = outLane.GetOccupancy();
                        _outgoingBuffer.Add(new NeighborMessage
                        {
                            senderNodeId = myNodeId,
                            targetNodeId = outLane.toNodeId,
                            messageType = NeighborMessageType.PlatoonFeedForward,
                            timestamp = simTime,
                            targetApproachOrLaneId = outLane.laneId,
                            platoonSize = platoonCount,
                            platoonPcu = platoonPcu,
                            platoonEtaSeconds = minEta,
                            downstreamOccupancy = outOcc,
                            backpressureValue = 0f,
                            roundaboutThrottleFactor = 0f,
                            summary = $"Platoon({platoonPcu:F1} PCU) -> {outLane.toNodeId} ETA {minEta:F1}s"
                        });
                    }
                }
            }

            // 2. Upstream BackpressureReport when any incoming lane occupancy >= 0.70
            if (node.incomingLanes != null)
            {
                for (int i = 0; i < node.incomingLanes.Count; i++)
                {
                    LaneSegment inLane = node.incomingLanes[i];
                    if (inLane == null || inLane.isSpawnerLane || string.IsNullOrEmpty(inLane.fromNodeId))
                    {
                        continue;
                    }

                    DetectorTelemetry tel = LocalAdaptiveController.ReadLaneTelemetry(inLane);
                    float occ = Mathf.Clamp01(tel.occupancy);
                    if (occ >= UpstreamBackpressureEmitThreshold)
                    {
                        _outgoingBuffer.Add(new NeighborMessage
                        {
                            senderNodeId = myNodeId,
                            targetNodeId = inLane.fromNodeId,
                            messageType = NeighborMessageType.BackpressureReport,
                            timestamp = simTime,
                            targetApproachOrLaneId = inLane.laneId,
                            platoonSize = 0,
                            platoonEtaSeconds = 0f,
                            downstreamOccupancy = occ,
                            backpressureValue = Mathf.Max(tel.totalVehicleCount, tel.queueCount),
                            roundaboutThrottleFactor = 0f,
                            summary = $"Spillback {inLane.laneId} occ={occ * 100f:F0}%"
                        });
                    }
                }
            }

            return _outgoingBuffer;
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

            _outgoingBuffer.Clear();
        }

        private float ComputePhaseScoreInternal(
            SignalController controller,
            int phaseIndex,
            IReadOnlyList<NeighborMessage> incomingMessages,
            out int totalQueue,
            out float totalQueuePcu,
            out float minTimeSinceDetection,
            out float maxWaitSeconds,
            out bool hasVehicles,
            out bool hasUnblockedServable,
            out bool anyServableInStopZone,
            out bool anyLegacyMode,
            out bool allLanesEmpty,
            out bool hasEmergencyVehicle,
            out bool platoonHoldActive,
            out bool acceleratedGapOut)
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
            platoonHoldActive = false;
            acceleratedGapOut = false;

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

            string myNodeId = controller.intersectionNode != null
                ? controller.intersectionNode.nodeId
                : string.Empty;

            float rbThrottleTau = ExtractRoundaboutThrottle(incomingMessages, myNodeId, _roundaboutSenderIdsScratch);
            float rbAttenuation = 1.0f - RoundaboutThrottleStrength * rbThrottleTau;

            LocalAdaptiveController.CollectUniqueIncomingLanes(phase, _laneScratch);

            float totalScore = 0f;
            bool hasAnyRbConnector = false;
            bool hasNonRbDemand = false;

            for (int i = 0; i < _laneScratch.Count; i++)
            {
                LaneSegment inLane = _laneScratch[i];
                LaneMovementDemand demand = MovementDemandHelper.AnalyzeLaneForPhase(controller, phase, inLane);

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

                int q = demand.servableQueue;
                float qPcu = demand.servableQueuePcu;
                float xiPcu = demand.servableTotalPcu > 0f ? demand.servableTotalPcu : demand.servableVehicleCount;
                float rhoI = demand.servableOccupancy;
                float lambdaI = demand.scaledArrivalRate;
                float inCapPcu = inLane != null ? inLane.StorageCapacityPcu : 10f;

                totalQueue += q;
                totalQueuePcu += qPcu;
                if (demand.maxWaitSeconds > maxWaitSeconds)
                {
                    maxWaitSeconds = demand.maxWaitSeconds;
                }

                if (demand.timeSinceLastDetection < minTimeSinceDetection)
                {
                    minTimeSinceDetection = demand.timeSinceLastDetection;
                }

                CollectPhaseConnectorsFromLane(phase, inLane, _connectorScratch);

                float busBonus = demand.hasBusPriority ? BusPriorityBonusPcu : 0f;
                float laneLocalDemand =
                    LocalAdaptiveController.OccupancyWeight * rhoI +
                    LocalAdaptiveController.ArrivalRateWeight * lambdaI +
                    busBonus;

                if (_connectorScratch.Count > 0)
                {
                    float totalConnMatchedPcu = 0f;
                    if (!demand.usedLegacyTelemetry && demand.servableVehicleCount > 0)
                    {
                        for (int cIdx = 0; cIdx < _connectorScratch.Count; cIdx++)
                        {
                            totalConnMatchedPcu += MovementDemandHelper.ComputeUnblockedConnectorPcu(
                                inLane,
                                phase,
                                _connectorScratch[cIdx]);
                        }
                    }

                    bool useConnWeights = !demand.usedLegacyTelemetry && totalConnMatchedPcu > 0.01f;
                    float invCount = 1.0f / _connectorScratch.Count;
                    float pressureSum = 0f;
                    float spillRbFactorSum = 0f;
                    float maxSpillFactor = 0f;
                    bool anyBelowPhysicalSpillback = false;
                    float effectiveRbAttenuation = demand.blockerClearanceBoost > 0f ? 1.0f : rbAttenuation;

                    for (int cIdx = 0; cIdx < _connectorScratch.Count; cIdx++)
                    {
                        JunctionConnector c = _connectorScratch[cIdx];
                        float connVehPcu = useConnWeights
                            ? MovementDemandHelper.ComputeUnblockedConnectorPcu(inLane, phase, c)
                            : 0f;
                        if (useConnWeights && connVehPcu <= 0.01f)
                        {
                            continue;
                        }

                        float weight = useConnWeights
                            ? connVehPcu / totalConnMatchedPcu
                            : invCount;

                        LaneSegment outLane = c.outgoingLane;
                        bool leadsToRb = LeadsToRoundabout(outLane, _roundaboutSenderIdsScratch, GetRoadGraphCached());

                        if (leadsToRb)
                        {
                            hasAnyRbConnector = true;
                        }
                        else if (useConnWeights
                            ? connVehPcu > 0.01f
                            : (q > 0 || xiPcu > 0f || rhoI > 0.05f))
                        {
                            hasNonRbDemand = true;
                        }

                        float connRbFactor = leadsToRb ? effectiveRbAttenuation : 1.0f;

                        float xjPcu = 0f;
                        float rhoJ = 0f;
                        float outCapPcu = 10f;
                        if (outLane != null)
                        {
                            outCapPcu = outLane.StorageCapacityPcu;
                            DetectorTelemetry outTel = LocalAdaptiveController.ReadLaneTelemetry(outLane);
                            if (MovementDemandHelper.ShouldUseLegacyTelemetry(outLane))
                            {
                                float fallbackTotal = outTel.totalPcu > 0f ? outTel.totalPcu : Mathf.Max(outTel.totalVehicleCount, outTel.queueCount);
                                xjPcu = fallbackTotal;
                            }
                            else
                            {
                                float qOutPcu = outTel.queuePcu > 0f ? outTel.queuePcu : outTel.queueCount;
                                float totOutPcu = outTel.totalPcu > 0f ? outTel.totalPcu : outTel.totalVehicleCount;
                                float movingOutPcu = Mathf.Max(0f, totOutPcu - qOutPcu);
                                xjPcu = qOutPcu + 0.45f * movingOutPcu;
                            }

                            rhoJ = Mathf.Clamp01(outTel.occupancy);
                        }

                        float msgOcc = GetReportedDownstreamOccupancy(incomingMessages, myNodeId, outLane);
                        if (msgOcc > rhoJ)
                        {
                            rhoJ = msgOcc;
                        }

                        if (rhoJ < 0.90f)
                        {
                            anyBelowPhysicalSpillback = true;
                        }

                        // Capacity-normalized finite-storage backpressure (normalizes short CBD links vs long arterials)
                        float upSat = Mathf.Clamp01(Mathf.Max(rhoI, xiPcu / inCapPcu));
                        float downSat = Mathf.Clamp01(Mathf.Max(rhoJ, xjPcu / outCapPcu));
                        float pij = Mathf.Max(0f, upSat - DownstreamWeight * downSat) * inCapPcu * (1.0f - 0.35f * downSat);
                        float sSpill = ComputeSmoothSpillbackDamping(rhoJ);
                        if (sSpill > maxSpillFactor)
                        {
                            maxSpillFactor = sSpill;
                        }

                        float factor = sSpill * connRbFactor;
                        spillRbFactorSum += weight * factor;
                        pressureSum += weight * (1.35f * LocalAdaptiveController.QueueWeight * qPcu + BackpressureWeight * pij) * factor;
                    }

                    totalScore += pressureSum;
                    totalScore += laneLocalDemand * spillRbFactorSum;
                    if (demand.blockerClearanceBoost > 0f)
                    {
                        float clearanceScale = anyBelowPhysicalSpillback
                            ? 1.0f
                            : (maxSpillFactor > 0f ? maxSpillFactor : 1.0f);
                        totalScore += demand.blockerClearanceBoost * clearanceScale;
                    }
                }
                else
                {
                    if (q > 0 || xiPcu > 0f || rhoI > 0.05f)
                    {
                        hasNonRbDemand = true;
                    }

                    totalScore += (1.35f * LocalAdaptiveController.QueueWeight * qPcu + BackpressureWeight * xiPcu) +
                        laneLocalDemand + demand.blockerClearanceBoost;
                }
            }

            // Platoon Feed-Forward (Green Wave)
            float phasePlatoonFactor = ComputePhasePlatoonAttenuation(phase, rbAttenuation, _roundaboutSenderIdsScratch, GetRoadGraphCached());
            float platoonBonus = EvaluatePlatoonFeedForward(
                controller,
                phase,
                _laneScratch,
                myNodeId,
                incomingMessages,
                out platoonHoldActive);

            totalScore += platoonBonus * phasePlatoonFactor;

            // Exponential anti-starvation wait term
            float clampedWait = Mathf.Clamp(maxWaitSeconds, 0f, LocalAdaptiveController.AntiStarvationMaxWaitCap);
            float antiStarvation = LocalAdaptiveController.AntiStarvationCoeff *
                (Mathf.Exp(LocalAdaptiveController.AntiStarvationRate * clampedWait) - 1.0f);
            totalScore += antiStarvation;

            acceleratedGapOut = rbThrottleTau > 0f && hasAnyRbConnector && !hasNonRbDemand;
            return totalScore;
        }

        private float EvaluatePlatoonFeedForward(
            SignalController controller,
            SignalPhase phase,
            List<LaneSegment> servedLanes,
            string myNodeId,
            IReadOnlyList<NeighborMessage> incomingMessages,
            out bool platoonHoldActive)
        {
            platoonHoldActive = false;
            if (incomingMessages == null || incomingMessages.Count == 0)
            {
                return 0f;
            }

            float bonus = 0f;

            for (int i = 0; i < incomingMessages.Count; i++)
            {
                NeighborMessage msg = incomingMessages[i];
                if (msg.messageType != NeighborMessageType.PlatoonFeedForward)
                {
                    continue;
                }

                if (!IsMessageTargetedAtNode(msg, myNodeId))
                {
                    continue;
                }

                if (msg.platoonSize <= 0 || msg.platoonEtaSeconds < 0f || msg.platoonEtaSeconds > PlatoonMaxEtaWindow)
                {
                    continue;
                }

                if (!TryMatchMessageToPhase(msg, phase, servedLanes, out LaneSegment targetLane))
                {
                    continue;
                }

                float effectivePlatoonSize = msg.platoonPcu > 0f ? msg.platoonPcu : msg.platoonSize;
                float effectiveEta = msg.platoonEtaSeconds;
                bool movementAwarePlatoon = targetLane != null && !MovementDemandHelper.ShouldUseLegacyTelemetry(targetLane);

                if (movementAwarePlatoon)
                {
                    IReadOnlyList<IRoadVehicle> laneVehicles = targetLane.Vehicles;
                    float laneLen = Mathf.Max(1.0f, targetLane.TotalLength);
                    int totalMovingOnLane = 0;
                    float phaseMovingPcuOnLane = 0f;
                    float minPhaseEta = 999f;

                    if (laneVehicles != null)
                    {
                        for (int vIdx = 0; vIdx < laneVehicles.Count; vIdx++)
                        {
                            if (!(laneVehicles[vIdx] is IRoutedRoadVehicle rv) || rv.Speed <= 1.0f)
                            {
                                continue;
                            }

                            float remDist = Mathf.Max(0f, laneLen - rv.DistanceAlongLane);
                            float vehEta = remDist / Mathf.Max(rv.Speed, 3.0f);
                            if (vehEta > PlatoonMaxEtaWindow)
                            {
                                continue;
                            }

                            totalMovingOnLane++;
                            if (MovementDemandHelper.IsVehicleInPhase(rv, phase))
                            {
                                phaseMovingPcuOnLane += RoadVehicleExtensions.GetPcuWeight(rv);
                                if (vehEta < minPhaseEta)
                                {
                                    minPhaseEta = vehEta;
                                }
                            }
                        }
                    }

                    if (totalMovingOnLane > 0)
                    {
                        if (phaseMovingPcuOnLane <= 0.01f)
                        {
                            continue;
                        }

                        effectivePlatoonSize = phaseMovingPcuOnLane;
                        effectiveEta = minPhaseEta;
                    }
                    else
                    {
                        // Pre-entry discharge prediction: prefer Straight phases when targetLane has Straight movements
                        bool anyPhaseHasStraight = AnyPhaseHasStraightOnLane(controller, targetLane);
                        if (anyPhaseHasStraight && !PhaseHasStraightOnLane(phase, targetLane))
                        {
                            continue;
                        }
                    }
                }

                float etaFactor = Mathf.Clamp01(1.0f - effectiveEta / PlatoonEtaDenominator);
                bonus += PlatoonBonusWeight * effectivePlatoonSize * etaFactor;

                int minHoldSize = movementAwarePlatoon ? 2 : 3;
                float maxHoldEta = movementAwarePlatoon ? PlatoonHoldEtaThreshold : Mathf.Min(PlatoonHoldEtaThreshold, 3.8f);
                if (effectivePlatoonSize >= minHoldSize && effectiveEta <= maxHoldEta)
                {
                    bool downstreamCongested = IsDownstreamCongestedForMessage(
                        msg,
                        phase,
                        incomingMessages,
                        myNodeId);

                    if (!downstreamCongested)
                    {
                        platoonHoldActive = true;
                    }
                }
            }

            return bonus;
        }

        private static bool AnyPhaseHasStraightOnLane(SignalController controller, LaneSegment lane)
        {
            if (controller == null || controller.phases == null || lane == null)
            {
                return false;
            }

            for (int p = 0; p < controller.phases.Count; p++)
            {
                if (PhaseHasStraightOnLane(controller.phases[p], lane))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool PhaseHasStraightOnLane(SignalPhase phase, LaneSegment lane)
        {
            if (phase == null || phase.allowedConnectors == null || lane == null)
            {
                return false;
            }

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c != null && c.incomingLane == lane && c.turnType == TurnType.Straight)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool TryMatchMessageToPhase(
            NeighborMessage msg,
            SignalPhase phase,
            List<LaneSegment> servedLanes,
            out LaneSegment matchedLane)
        {
            matchedLane = null;
            if (phase == null)
            {
                return false;
            }

            string targetKey = msg.targetApproachOrLaneId;
            if (!string.IsNullOrEmpty(targetKey))
            {
                if (string.Equals(targetKey, phase.phaseId, StringComparison.Ordinal) ||
                    string.Equals(targetKey, phase.phaseName, StringComparison.Ordinal))
                {
                    return true;
                }

                for (int i = 0; i < servedLanes.Count; i++)
                {
                    LaneSegment lane = servedLanes[i];
                    if (lane == null)
                    {
                        continue;
                    }

                    if (string.Equals(lane.laneId, targetKey, StringComparison.Ordinal) ||
                        string.Equals(lane.corridorId, targetKey, StringComparison.Ordinal))
                    {
                        matchedLane = lane;
                        return true;
                    }
                }

                return false;
            }

            if (!string.IsNullOrEmpty(msg.senderNodeId))
            {
                for (int i = 0; i < servedLanes.Count; i++)
                {
                    LaneSegment lane = servedLanes[i];
                    if (lane != null && string.Equals(lane.fromNodeId, msg.senderNodeId, StringComparison.Ordinal))
                    {
                        matchedLane = lane;
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool IsDownstreamCongestedForMessage(
            NeighborMessage msg,
            SignalPhase phase,
            IReadOnlyList<NeighborMessage> incomingMessages,
            string myNodeId)
        {
            if (phase == null || phase.allowedConnectors == null || phase.allowedConnectors.Count == 0)
            {
                return msg.downstreamOccupancy >= PlatoonHoldDownstreamOccThreshold;
            }

            bool matchedSpecificLane = false;
            bool anyUncongestedSpecific = false;
            bool anyUncongestedPhase = false;

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c == null || c.outgoingLane == null)
                {
                    continue;
                }

                float occ = LocalAdaptiveController.ReadLaneTelemetry(c.outgoingLane).occupancy;
                float reportedOcc = GetReportedDownstreamOccupancy(incomingMessages, myNodeId, c.outgoingLane);
                if (reportedOcc > occ)
                {
                    occ = reportedOcc;
                }

                bool uncongested = occ < PlatoonHoldDownstreamOccThreshold;
                if (uncongested)
                {
                    anyUncongestedPhase = true;
                }

                if (c.incomingLane != null && !string.IsNullOrEmpty(msg.targetApproachOrLaneId) &&
                    (c.incomingLane.laneId == msg.targetApproachOrLaneId ||
                     c.incomingLane.corridorId == msg.targetApproachOrLaneId))
                {
                    matchedSpecificLane = true;
                    if (uncongested)
                    {
                        anyUncongestedSpecific = true;
                    }
                }
            }

            if (matchedSpecificLane)
            {
                return !anyUncongestedSpecific;
            }

            return !anyUncongestedPhase;
        }

        private static float ExtractRoundaboutThrottle(
            IReadOnlyList<NeighborMessage> incomingMessages,
            string myNodeId,
            HashSet<string> roundaboutSenderIds)
        {
            roundaboutSenderIds?.Clear();
            if (incomingMessages == null || incomingMessages.Count == 0)
            {
                return 0f;
            }

            float maxTau = 0f;
            for (int i = 0; i < incomingMessages.Count; i++)
            {
                NeighborMessage msg = incomingMessages[i];
                if (msg.messageType != NeighborMessageType.RoundaboutThrottle)
                {
                    continue;
                }

                if (!IsMessageTargetedAtNode(msg, myNodeId))
                {
                    continue;
                }

                if (roundaboutSenderIds != null && !string.IsNullOrEmpty(msg.senderNodeId))
                {
                    roundaboutSenderIds.Add(msg.senderNodeId);
                }

                float tau = Mathf.Clamp01(msg.roundaboutThrottleFactor);
                if (tau > maxTau)
                {
                    maxTau = tau;
                }
            }

            return maxTau;
        }

        private static float GetReportedDownstreamOccupancy(
            IReadOnlyList<NeighborMessage> incomingMessages,
            string myNodeId,
            LaneSegment outgoingLane)
        {
            if (incomingMessages == null || outgoingLane == null)
            {
                return 0f;
            }

            float maxOcc = 0f;
            for (int i = 0; i < incomingMessages.Count; i++)
            {
                NeighborMessage msg = incomingMessages[i];
                if (msg.messageType != NeighborMessageType.BackpressureReport)
                {
                    continue;
                }

                if (!IsMessageTargetedAtNode(msg, myNodeId))
                {
                    continue;
                }

                if (string.IsNullOrEmpty(msg.targetApproachOrLaneId) ||
                    string.Equals(msg.targetApproachOrLaneId, outgoingLane.laneId, StringComparison.Ordinal) ||
                    string.Equals(msg.targetApproachOrLaneId, outgoingLane.corridorId, StringComparison.Ordinal))
                {
                    float occ = Mathf.Clamp01(msg.downstreamOccupancy);
                    if (occ > maxOcc)
                    {
                        maxOcc = occ;
                    }
                }
            }

            return maxOcc;
        }

        private static bool IsMessageTargetedAtNode(NeighborMessage msg, string myNodeId)
        {
            return string.IsNullOrEmpty(msg.targetNodeId) ||
                string.IsNullOrEmpty(myNodeId) ||
                string.Equals(msg.targetNodeId, myNodeId, StringComparison.Ordinal);
        }

        private static void CollectPhaseConnectorsFromLane(
            SignalPhase phase,
            LaneSegment incomingLane,
            List<JunctionConnector> results)
        {
            results.Clear();
            if (phase == null || phase.allowedConnectors == null || incomingLane == null)
            {
                return;
            }

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c != null && c.incomingLane == incomingLane)
                {
                    results.Add(c);
                }
            }
        }

        private static float ComputePhasePlatoonAttenuation(
            SignalPhase phase,
            float rbAttenuation,
            HashSet<string> roundaboutSenderIds,
            RoadGraph roadGraph)
        {
            if (phase == null || phase.allowedConnectors == null || phase.allowedConnectors.Count == 0)
            {
                return 1.0f;
            }

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c != null && !LeadsToRoundabout(c.outgoingLane, roundaboutSenderIds, roadGraph))
                {
                    return 1.0f;
                }
            }

            return rbAttenuation;
        }

        public static float ComputeSmoothSpillbackDamping(float occupancy)
        {
            if (occupancy <= SpillbackRampStartOccupancy)
            {
                return 1.0f;
            }

            if (occupancy >= SpillbackOccupancyThreshold)
            {
                return SpillbackPenaltyFactor;
            }

            float t = Mathf.Clamp01((occupancy - SpillbackRampStartOccupancy) /
                                    (SpillbackOccupancyThreshold - SpillbackRampStartOccupancy));
            float smooth = t * t * (3.0f - 2.0f * t);
            return Mathf.Lerp(1.0f, SpillbackPenaltyFactor, smooth);
        }

        private RoadGraph GetRoadGraphCached()
        {
            if (_cachedRoadGraph == null)
            {
                _cachedRoadGraph = UnityEngine.Object.FindAnyObjectByType<RoadGraph>();
            }
            return _cachedRoadGraph;
        }

        private static bool LeadsToRoundabout(
            LaneSegment outgoingLane,
            HashSet<string> roundaboutSenderIds,
            RoadGraph roadGraph)
        {
            if (outgoingLane == null || string.IsNullOrEmpty(outgoingLane.toNodeId))
            {
                return false;
            }

            if (roundaboutSenderIds != null && roundaboutSenderIds.Contains(outgoingLane.toNodeId))
            {
                return true;
            }

            if (roadGraph != null)
            {
                IntersectionNode dest = roadGraph.GetIntersection(outgoingLane.toNodeId);
                if (dest != null && (dest.roundaboutRing != null || dest.intersectionType == IntersectionType.Roundabout))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsSignalizedDestination(LaneSegment outgoingLane)
        {
            if (outgoingLane == null || outgoingLane.outgoingConnectors == null || outgoingLane.outgoingConnectors.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < outgoingLane.outgoingConnectors.Count; i++)
            {
                JunctionConnector c = outgoingLane.outgoingConnectors[i];
                if (c != null && c.isSignalized)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsPhaseDownstreamBlocked(
            SignalPhase phase,
            IReadOnlyList<NeighborMessage> incomingMessages,
            string myNodeId)
        {
            if (phase == null || phase.allowedConnectors == null || phase.allowedConnectors.Count == 0)
            {
                return false;
            }

            bool anyActiveConnector = false;
            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c == null || c.incomingLane == null)
                {
                    continue;
                }

                if (MovementDemandHelper.ShouldUseLegacyTelemetry(c.incomingLane))
                {
                    DetectorTelemetry inTel = LocalAdaptiveController.ReadLaneTelemetry(c.incomingLane);
                    if (inTel.queueCount <= 0 && inTel.totalVehicleCount <= 0)
                    {
                        continue;
                    }
                }
                else
                {
                    if (MovementDemandHelper.CountUnblockedConnectorVehicles(c.incomingLane, phase, c) <= 0)
                    {
                        continue;
                    }
                }

                anyActiveConnector = true;
                if (c.outgoingLane == null)
                {
                    return false;
                }

                float occ = LocalAdaptiveController.ReadLaneTelemetry(c.outgoingLane).occupancy;
                float reportedOcc = GetReportedDownstreamOccupancy(incomingMessages, myNodeId, c.outgoingLane);
                if (Mathf.Max(occ, reportedOcc) < 0.88f)
                {
                    return false;
                }
            }

            return anyActiveConnector;
        }

        private int FindBestUnblockedCompetingPhase(
            SignalController controller,
            int activeIdx,
            IReadOnlyList<NeighborMessage> incomingMessages,
            string myNodeId)
        {
            int phaseCount = controller.phases.Count;
            int bestUnblockedIdx = -1;
            float bestUnblockedScore = float.NegativeInfinity;
            int bestUnservedIdx = -1;
            float bestUnservedSec = -1f;

            for (int offset = 1; offset < phaseCount; offset++)
            {
                int candidateIdx = (activeIdx + offset) % phaseCount;
                SignalPhase candidatePhase = controller.phases[candidateIdx];
                bool hasDemand = _queueBuffer[candidateIdx] > 0 && _hasUnblockedServableBuffer[candidateIdx];
                if (!hasDemand)
                {
                    continue;
                }

                if (!HasUnblockedConnectorWithDemand(candidatePhase, incomingMessages, myNodeId))
                {
                    continue;
                }

                if (_unservedSeconds[candidateIdx] >= 18.0f && _unservedSeconds[candidateIdx] > bestUnservedSec)
                {
                    bestUnservedSec = _unservedSeconds[candidateIdx];
                    bestUnservedIdx = candidateIdx;
                }

                if (_scoreBuffer[candidateIdx] > bestUnblockedScore)
                {
                    bestUnblockedScore = _scoreBuffer[candidateIdx];
                    bestUnblockedIdx = candidateIdx;
                }
            }

            return bestUnservedIdx >= 0 ? bestUnservedIdx : bestUnblockedIdx;
        }

        private static bool HasUnblockedConnectorWithDemand(
            SignalPhase phase,
            IReadOnlyList<NeighborMessage> incomingMessages,
            string myNodeId)
        {
            if (phase == null || phase.allowedConnectors == null || phase.allowedConnectors.Count == 0)
            {
                return true;
            }

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c == null || c.incomingLane == null)
                {
                    continue;
                }

                if (MovementDemandHelper.ShouldUseLegacyTelemetry(c.incomingLane))
                {
                    DetectorTelemetry inTel = LocalAdaptiveController.ReadLaneTelemetry(c.incomingLane);
                    if (inTel.queueCount <= 0 && inTel.totalVehicleCount <= 0)
                    {
                        continue;
                    }
                }
                else
                {
                    if (MovementDemandHelper.CountUnblockedConnectorVehicles(c.incomingLane, phase, c) <= 0)
                    {
                        continue;
                    }
                }

                if (c.outgoingLane == null)
                {
                    return true;
                }

                float occ = LocalAdaptiveController.ReadLaneTelemetry(c.outgoingLane).occupancy;
                float reportedOcc = GetReportedDownstreamOccupancy(incomingMessages, myNodeId, c.outgoingLane);
                if (Mathf.Max(occ, reportedOcc) < SpillbackOccupancyThreshold)
                {
                    return true;
                }
            }

            return false;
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
