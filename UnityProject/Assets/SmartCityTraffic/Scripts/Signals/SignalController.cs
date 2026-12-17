using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    [DisallowMultipleComponent]
    public class SignalController : MonoBehaviour
    {
        public const float DefaultMinGreen = 5.0f;
        public const float DefaultMaxGreen = 28.0f;
        public const float DefaultAmberDuration = 2.5f;
        public const float DefaultAllRedDuration = 1.2f;

        [Header("Junction & Phase Plan")]
        public IntersectionNode intersectionNode;
        public List<SignalPhase> phases = new List<SignalPhase>();

        [Header("Safety Timings (Seconds)")]
        public float amberDuration = DefaultAmberDuration;
        public float allRedDuration = DefaultAllRedDuration;

        [Header("Execution Mode")]
        [SerializeField] private bool drivenExternally;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private int activePhaseIndex;
        [SerializeField] private int pendingPhaseIndex;
        [SerializeField] private SignalAspect currentAspect = SignalAspect.Green;
        [SerializeField] private float phaseElapsed;
        [SerializeField] private string lastDecisionReason = "Initialized";
        [SerializeField] private float lastActiveScore;
        [SerializeField] private bool lastIsExtending;
        [SerializeField] private float lastRemainingOrTargetSeconds;

        [Header("Exclusive Pedestrian Phase (All-Red for Cars)")]
        public float pedestrianScrambleDuration = 8.5f;
        public float pedestrianScrambleCooldown = 14.0f;

        private ITrafficController _controller;
        private float[] _lastPhaseScores = Array.Empty<float>();
        private readonly List<NeighborMessage> _latestIncomingMessages = new List<NeighborMessage>(8);
        private readonly List<NeighborMessage> _latestOutgoingMessages = new List<NeighborMessage>(8);
        private bool _pedPhaseRequested;
        private bool _pedScrambleActive;
        private float _pedScrambleRemaining;
        private float _pedScrambleCooldownRemaining;

        public bool DrivenExternally
        {
            get => drivenExternally;
            set => drivenExternally = value;
        }

        public ITrafficController ActiveController => _controller;
        public int ActivePhaseIndex => activePhaseIndex;
        public int PendingPhaseIndex => pendingPhaseIndex;
        public SignalAspect CurrentAspect => currentAspect;
        public float PhaseElapsed => phaseElapsed;
        public string DecisionReason => lastDecisionReason;
        public float ActivePhaseScore => lastActiveScore;
        public bool IsExtending => lastIsExtending;
        public bool IsPedestrianScrambleActive => _pedScrambleActive;
        public float PedestrianScrambleRemainingSeconds => _pedScrambleRemaining;
        public IReadOnlyList<float> LastPhaseScores => _lastPhaseScores;
        public IReadOnlyList<NeighborMessage> IncomingMessages => _latestIncomingMessages;
        public IReadOnlyList<NeighborMessage> OutgoingMessages => _latestOutgoingMessages;

        public void RequestPedestrianPhase()
        {
            _pedPhaseRequested = true;
        }

        public SignalPhase ActivePhase =>
            phases != null && activePhaseIndex >= 0 && activePhaseIndex < phases.Count
                ? phases[activePhaseIndex]
                : null;

        private void Awake()
        {
            if (intersectionNode == null)
            {
                intersectionNode = GetComponent<IntersectionNode>();
            }
        }

        private void Start()
        {
            if (phases != null && phases.Count > 0)
            {
                ApplyConnectorAspects();
            }
        }

        private void FixedUpdate()
        {
            if (!drivenExternally)
            {
                StepControl(Time.fixedDeltaTime, Time.time, null);
            }
        }

        public void SetController(ITrafficController controller, bool resetControllerState = true)
        {
            _controller = controller;
            if (_controller != null)
            {
                _controller.Initialize(this);
                if (resetControllerState)
                {
                    _controller.ResetControllerState();
                }

                lastDecisionReason = $"Switched to {_controller.DisplayName}";
            }
            else
            {
                lastDecisionReason = "No controller assigned";
            }
        }

        public void ResetSignalState()
        {
            activePhaseIndex = 0;
            pendingPhaseIndex = 0;
            currentAspect = SignalAspect.Green;
            phaseElapsed = 0f;
            lastActiveScore = 0f;
            lastIsExtending = false;
            lastRemainingOrTargetSeconds = phases != null && phases.Count > 0 ? phases[0].fixedGreenDuration : 0f;
            lastDecisionReason = "Reset";
            _pedPhaseRequested = false;
            _pedScrambleActive = false;
            _pedScrambleRemaining = 0f;
            _pedScrambleCooldownRemaining = 0f;

            EnsureScoreBufferCapacity();
            Array.Clear(_lastPhaseScores, 0, _lastPhaseScores.Length);

            _latestIncomingMessages.Clear();
            _latestOutgoingMessages.Clear();

            if (_controller != null)
            {
                _controller.Initialize(this);
                _controller.ResetControllerState();
            }

            ApplyConnectorAspects();
        }

        public void StepControl(float dt, float simTime, IReadOnlyList<NeighborMessage> incomingMessages)
        {
            if (phases == null || phases.Count == 0)
            {
                return;
            }

            float stepDt = Mathf.Max(0f, dt);

            if (!drivenExternally && intersectionNode != null && stepDt > 0f)
            {
                StepIncomingDetectors(stepDt);
            }

            CacheIncomingMessages(incomingMessages);
            EnsureScoreBufferCapacity();

            if (!_pedScrambleActive && _pedScrambleCooldownRemaining > 0f)
            {
                _pedScrambleCooldownRemaining = Mathf.Max(0f, _pedScrambleCooldownRemaining - stepDt);
            }

            activePhaseIndex = Mathf.Clamp(activePhaseIndex, 0, phases.Count - 1);
            SignalPhase currentPhase = phases[activePhaseIndex];

            if (_pedScrambleActive)
            {
                currentAspect = SignalAspect.Red;
                _pedScrambleRemaining = Mathf.Max(0f, _pedScrambleRemaining - stepDt);
                lastIsExtending = false;
                lastDecisionReason = "Pedestrian Crossing Phase (All-Red)";
                lastRemainingOrTargetSeconds = _pedScrambleRemaining;

                if (_pedScrambleRemaining <= 1e-5f)
                {
                    _pedScrambleActive = false;
                    _pedPhaseRequested = false;
                    _pedScrambleCooldownRemaining = Mathf.Max(4.0f, pedestrianScrambleCooldown);

                    activePhaseIndex = (pendingPhaseIndex >= 0 && pendingPhaseIndex < phases.Count)
                        ? pendingPhaseIndex
                        : (activePhaseIndex + 1) % phases.Count;
                    currentAspect = SignalAspect.Green;
                    phaseElapsed = 0f;

                    SignalPhase nextPhase = phases[activePhaseIndex];
                    float nextMin = Mathf.Max(0.1f, nextPhase.minGreen);
                    float nextMax = Mathf.Max(nextMin, nextPhase.maxGreen);
                    lastRemainingOrTargetSeconds = _controller != null && _controller.Mode == ControlMode.FixedTime
                        ? Mathf.Clamp(nextPhase.fixedGreenDuration, nextMin, nextMax)
                        : nextMax;
                }

                ApplyConnectorAspects();
                return;
            }

            if (currentAspect == SignalAspect.Green)
            {
                phaseElapsed += stepDt;

                float effectiveMinGreen = Mathf.Max(0.1f, currentPhase.minGreen);
                float effectiveMaxGreen = Mathf.Max(effectiveMinGreen, currentPhase.maxGreen);

                ControllerDecision decision = default;
                if (_controller != null)
                {
                    decision = _controller.Evaluate(this, stepDt, _latestIncomingMessages);
                    lastActiveScore = decision.activePhaseScore;
                    lastIsExtending = decision.isExtending;
                    if (!string.IsNullOrEmpty(decision.reason))
                    {
                        lastDecisionReason = decision.reason;
                    }

                    if (decision.phaseScores != null)
                    {
                        int copyLen = Mathf.Min(_lastPhaseScores.Length, decision.phaseScores.Length);
                        for (int i = 0; i < copyLen; i++)
                        {
                            _lastPhaseScores[i] = decision.phaseScores[i];
                        }
                    }
                }
                else
                {
                    // Fallback fixed-duration behavior when no external ITrafficController is attached
                    float targetFixed = Mathf.Clamp(currentPhase.fixedGreenDuration, effectiveMinGreen, effectiveMaxGreen);
                    decision.shouldSwitch = phaseElapsed >= targetFixed;
                    decision.nextPhaseIndex = (activePhaseIndex + 1) % phases.Count;
                    decision.reason = decision.shouldSwitch ? "Fallback Fixed Green Complete" : "Fallback Fixed Hold";
                    decision.targetOrRemainingSeconds = Mathf.Max(0f, targetFixed - phaseElapsed);
                    lastDecisionReason = decision.reason;
                    lastIsExtending = false;
                }

                bool hasOtherPhase = phases.Count > 1;
                bool minGreenSatisfied = phaseElapsed >= effectiveMinGreen - 1e-5f;
                bool maxGreenForced = hasOtherPhase && phaseElapsed >= effectiveMaxGreen - 1e-5f;
                bool allowSwitch = hasOtherPhase && (maxGreenForced || (minGreenSatisfied && decision.shouldSwitch));

                if (maxGreenForced && !decision.shouldSwitch)
                {
                    lastDecisionReason = "Max-Out Forced Switch";
                }

                if (allowSwitch)
                {
                    int targetIndex = decision.nextPhaseIndex;
                    if (targetIndex < 0 || targetIndex >= phases.Count || targetIndex == activePhaseIndex)
                    {
                        targetIndex = (activePhaseIndex + 1) % phases.Count;
                    }

                    pendingPhaseIndex = targetIndex;
                    currentAspect = SignalAspect.Amber;
                    phaseElapsed = 0f;
                    lastIsExtending = false;
                    lastRemainingOrTargetSeconds = Mathf.Max(0.1f, amberDuration);
                }
                else
                {
                    if (_controller != null && decision.targetOrRemainingSeconds > 0f)
                    {
                        lastRemainingOrTargetSeconds = decision.targetOrRemainingSeconds;
                    }
                    else
                    {
                        lastRemainingOrTargetSeconds = Mathf.Max(0f, effectiveMaxGreen - phaseElapsed);
                    }
                }
            }
            else if (currentAspect == SignalAspect.Amber)
            {
                phaseElapsed += stepDt;
                float effectiveAmber = Mathf.Max(0.1f, amberDuration);
                lastIsExtending = false;
                lastRemainingOrTargetSeconds = Mathf.Max(0f, effectiveAmber - phaseElapsed);

                if (phaseElapsed >= effectiveAmber - 1e-5f)
                {
                    currentAspect = SignalAspect.Red;
                    phaseElapsed = 0f;
                    lastRemainingOrTargetSeconds = Mathf.Max(0.1f, allRedDuration);
                }
            }
            else // SignalAspect.Red (All-Red clearance interval)
            {
                phaseElapsed += stepDt;
                float effectiveAllRed = Mathf.Max(0.1f, allRedDuration);
                lastIsExtending = false;
                lastRemainingOrTargetSeconds = Mathf.Max(0f, effectiveAllRed - phaseElapsed);

                if (phaseElapsed >= effectiveAllRed - 1e-5f)
                {
                    // If waiting pedestrians requested an exclusive crossing phase, hold ALL cars on RED
                    // and grant a dedicated conflict-free pedestrian Walk + FlashingDontWalk window first.
                    if (_pedPhaseRequested && _pedScrambleCooldownRemaining <= 0f)
                    {
                        _pedScrambleActive = true;
                        _pedScrambleRemaining = Mathf.Max(5.0f, pedestrianScrambleDuration);
                        _pedPhaseRequested = false;
                        currentAspect = SignalAspect.Red;
                        phaseElapsed = 0f;
                        lastDecisionReason = "Pedestrian Crossing Phase (All-Red)";
                        lastRemainingOrTargetSeconds = _pedScrambleRemaining;
                        ApplyConnectorAspects();
                        return;
                    }

                    activePhaseIndex = (pendingPhaseIndex >= 0 && pendingPhaseIndex < phases.Count)
                        ? pendingPhaseIndex
                        : (activePhaseIndex + 1) % phases.Count;
                    currentAspect = SignalAspect.Green;
                    phaseElapsed = 0f;

                    SignalPhase nextPhase = phases[activePhaseIndex];
                    float nextMin = Mathf.Max(0.1f, nextPhase.minGreen);
                    float nextMax = Mathf.Max(nextMin, nextPhase.maxGreen);
                    lastRemainingOrTargetSeconds = _controller != null && _controller.Mode == ControlMode.FixedTime
                        ? Mathf.Clamp(nextPhase.fixedGreenDuration, nextMin, nextMax)
                        : nextMax;
                }
            }

            ApplyConnectorAspects();
        }

        public IReadOnlyList<NeighborMessage> ProduceOutgoingMessages(float simTime)
        {
            _latestOutgoingMessages.Clear();
            if (_controller == null)
            {
                return _latestOutgoingMessages;
            }

            IReadOnlyList<NeighborMessage> produced = _controller.ProduceOutgoingMessages(this, simTime);
            if (produced != null)
            {
                for (int i = 0; i < produced.Count; i++)
                {
                    _latestOutgoingMessages.Add(produced[i]);
                }
            }

            return _latestOutgoingMessages;
        }

        public void ApplyConnectorAspects()
        {
            if (intersectionNode == null || intersectionNode.connectors == null)
            {
                return;
            }

            SignalPhase active = ActivePhase;
            List<JunctionConnector> allConnectors = intersectionNode.connectors;
            for (int i = 0; i < allConnectors.Count; i++)
            {
                JunctionConnector c = allConnectors[i];
                if (c == null)
                {
                    continue;
                }

                if (!c.isSignalized)
                {
                    c.currentAspect = SignalAspect.Green;
                    continue;
                }

                if (currentAspect == SignalAspect.Red || active == null)
                {
                    c.currentAspect = SignalAspect.Red;
                }
                else
                {
                    c.currentAspect = active.ContainsConnector(c) ? currentAspect : SignalAspect.Red;
                }
            }
        }

        public PhaseStatusSnapshot GetStatusSnapshot()
        {
            SignalPhase active = ActivePhase;
            return new PhaseStatusSnapshot
            {
                nodeId = intersectionNode != null ? intersectionNode.nodeId : gameObject.name,
                activePhaseIndex = activePhaseIndex,
                activePhaseId = active != null ? active.phaseId : string.Empty,
                activePhaseName = active != null ? active.phaseName : string.Empty,
                activeAspect = currentAspect,
                phaseElapsedSeconds = phaseElapsed,
                remainingOrTargetSeconds = lastRemainingOrTargetSeconds,
                isExtending = lastIsExtending,
                activeDemandScore = lastActiveScore,
                controlMode = _controller != null ? _controller.Mode : ControlMode.FixedTime
            };
        }

        public void GetPerLaneQueues(Dictionary<string, int> results)
        {
            if (results == null)
            {
                return;
            }

            results.Clear();
            if (intersectionNode == null || intersectionNode.incomingLanes == null)
            {
                return;
            }

            for (int i = 0; i < intersectionNode.incomingLanes.Count; i++)
            {
                LaneSegment lane = intersectionNode.incomingLanes[i];
                if (lane == null || string.IsNullOrEmpty(lane.laneId))
                {
                    continue;
                }

                int q = lane.loopDetector != null
                    ? lane.loopDetector.GetTelemetry().queueCount
                    : lane.GetQueueCount();
                results[lane.laneId] = q;
            }
        }

        private void StepIncomingDetectors(float dt)
        {
            List<LaneSegment> inLanes = intersectionNode.incomingLanes;
            for (int i = 0; i < inLanes.Count; i++)
            {
                LaneSegment lane = inLanes[i];
                if (lane != null && lane.loopDetector != null)
                {
                    lane.loopDetector.StepDetector(dt);
                }
            }
        }

        private void CacheIncomingMessages(IReadOnlyList<NeighborMessage> incomingMessages)
        {
            _latestIncomingMessages.Clear();
            IReadOnlyList<NeighborMessage> source = incomingMessages;
            if (source == null && intersectionNode != null)
            {
                source = intersectionNode.LatestIncomingMessages;
            }

            if (source != null)
            {
                for (int i = 0; i < source.Count; i++)
                {
                    _latestIncomingMessages.Add(source[i]);
                }
            }
        }

        private void EnsureScoreBufferCapacity()
        {
            int count = phases != null ? phases.Count : 0;
            if (_lastPhaseScores.Length != count)
            {
                _lastPhaseScores = count > 0 ? new float[count] : Array.Empty<float>();
            }
        }
    }
}
