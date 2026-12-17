using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    public interface IPedestrianSignalClient
    {
        bool HasWaitingPedestrians { get; }
        bool HasActiveCrossing { get; }
        bool ConflictsWithPhase(SignalPhase phase);
    }

    [DisallowMultipleComponent]
    public class SignalController : MonoBehaviour
    {
        public const float DefaultMinGreen = 5.0f;
        public const float DefaultMaxGreen = 28.0f;
        public const float DefaultAmberDuration = 2.5f;
        public const float DefaultAllRedDuration = 1.2f;
        public const float DefaultPedestrianWalkWindow = 5.5f;
        public const float DefaultPedestrianMinimumPhase = 2.0f;
        public const float DefaultPedestrianPhaseMinInterval = 15.0f;
        public const float DefaultPedestrianMaxClearanceHold = 12.0f;

        [Header("Junction & Phase Plan")]
        public IntersectionNode intersectionNode;
        public List<SignalPhase> phases = new List<SignalPhase>();

        [Header("Safety Timings (Seconds)")]
        public float amberDuration = DefaultAmberDuration;
        public float allRedDuration = DefaultAllRedDuration;
        public float pedestrianWalkWindowSeconds = DefaultPedestrianWalkWindow;
        public float pedestrianPhaseMinIntervalSeconds = DefaultPedestrianPhaseMinInterval;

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

        private ITrafficController _controller;
        private float[] _lastPhaseScores = Array.Empty<float>();
        private readonly List<NeighborMessage> _latestIncomingMessages = new List<NeighborMessage>(8);
        private readonly List<NeighborMessage> _latestOutgoingMessages = new List<NeighborMessage>(8);
        private readonly List<IPedestrianSignalClient> _pedestrianClients = new List<IPedestrianSignalClient>(16);
        private bool _pedestrianPhaseActive;
        private bool _pedestrianPhaseServedForPending;
        private float _pedestrianPhaseElapsed;
        private float _pedestrianPhaseCooldownRemaining;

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
        public IReadOnlyList<float> LastPhaseScores => _lastPhaseScores;
        public IReadOnlyList<NeighborMessage> IncomingMessages => _latestIncomingMessages;
        public IReadOnlyList<NeighborMessage> OutgoingMessages => _latestOutgoingMessages;

        public SignalPhase ActivePhase =>
            phases != null && activePhaseIndex >= 0 && activePhaseIndex < phases.Count
                ? phases[activePhaseIndex]
                : null;

        public bool PedestrianPhaseActive => _pedestrianPhaseActive;

        public bool PedestrianWalkPermitted =>
            _pedestrianPhaseActive &&
            _pedestrianPhaseElapsed <= GetEffectivePedestrianWalkWindow() + 1e-5f;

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

        public void RegisterPedestrianClient(IPedestrianSignalClient client)
        {
            if (client != null && !_pedestrianClients.Contains(client))
            {
                _pedestrianClients.Add(client);
            }
        }

        public void UnregisterPedestrianClient(IPedestrianSignalClient client)
        {
            if (client != null)
            {
                _pedestrianClients.Remove(client);
            }
        }

        public void ResetSignalState()
        {
            activePhaseIndex = 0;
            pendingPhaseIndex = 0;
            currentAspect = SignalAspect.Green;
            phaseElapsed = 0f;
            _pedestrianPhaseActive = false;
            _pedestrianPhaseServedForPending = false;
            _pedestrianPhaseElapsed = 0f;
            _pedestrianPhaseCooldownRemaining = 0f;
            lastActiveScore = 0f;
            lastIsExtending = false;
            lastRemainingOrTargetSeconds = phases != null && phases.Count > 0 ? phases[0].fixedGreenDuration : 0f;
            lastDecisionReason = "Reset";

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

            if (!_pedestrianPhaseActive && _pedestrianPhaseCooldownRemaining > 0f)
            {
                _pedestrianPhaseCooldownRemaining = Mathf.Max(0f, _pedestrianPhaseCooldownRemaining - stepDt);
            }

            if (!drivenExternally && intersectionNode != null && stepDt > 0f)
            {
                StepIncomingDetectors(stepDt);
            }

            CacheIncomingMessages(incomingMessages);
            EnsureScoreBufferCapacity();

            activePhaseIndex = Mathf.Clamp(activePhaseIndex, 0, phases.Count - 1);
            SignalPhase currentPhase = phases[activePhaseIndex];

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
                    _pedestrianPhaseActive = false;
                    _pedestrianPhaseServedForPending = false;
                    _pedestrianPhaseElapsed = 0f;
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
            else if (_pedestrianPhaseActive)
            {
                StepPedestrianPhase(stepDt);
            }
            else // SignalAspect.Red (All-Red clearance interval)
            {
                phaseElapsed += stepDt;
                float effectiveAllRed = Mathf.Max(0.1f, allRedDuration);
                lastIsExtending = false;
                lastRemainingOrTargetSeconds = Mathf.Max(0f, effectiveAllRed - phaseElapsed);

                if (phaseElapsed >= effectiveAllRed - 1e-5f)
                {
                    SignalPhase targetPhase = GetPendingPhase();
                    bool pedestrianDemand = HasWaitingPedestrians() || HasActivePedestrians();

                    if (!_pedestrianPhaseServedForPending && pedestrianDemand && _pedestrianPhaseCooldownRemaining <= 1e-5f)
                    {
                        BeginPedestrianPhase();
                    }
                    else if (HasConflictingActivePedestrians(targetPhase) &&
                             phaseElapsed < effectiveAllRed + DefaultPedestrianMaxClearanceHold)
                    {
                        // Hold all-red until active crossing pedestrians clear (capped at safety max).
                        lastRemainingOrTargetSeconds = 0.1f;
                        lastDecisionReason = "Holding all-red for crossing pedestrians";
                    }
                    else
                    {
                        AdvanceToPendingGreen();
                    }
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

        private float GetEffectivePedestrianWalkWindow()
        {
            return Mathf.Max(0.1f, pedestrianWalkWindowSeconds);
        }

        private SignalPhase GetPendingPhase()
        {
            if (phases == null || phases.Count == 0)
            {
                return null;
            }

            int index = (pendingPhaseIndex >= 0 && pendingPhaseIndex < phases.Count)
                ? pendingPhaseIndex
                : (activePhaseIndex + 1) % phases.Count;
            return phases[index];
        }

        private void BeginPedestrianPhase()
        {
            _pedestrianPhaseActive = true;
            _pedestrianPhaseServedForPending = true;
            _pedestrianPhaseElapsed = 0f;
            _pedestrianPhaseCooldownRemaining = Mathf.Max(0f, pedestrianPhaseMinIntervalSeconds);
            phaseElapsed = 0f;
            lastIsExtending = false;
            lastRemainingOrTargetSeconds = GetEffectivePedestrianWalkWindow();
            lastDecisionReason = "Pedestrian walk phase (all vehicles red)";
        }

        private void StepPedestrianPhase(float stepDt)
        {
            _pedestrianPhaseElapsed += stepDt;
            lastIsExtending = false;

            float walkWindow = GetEffectivePedestrianWalkWindow();
            bool walkWindowOpen = _pedestrianPhaseElapsed < walkWindow - 1e-5f;
            bool hasActive = HasActivePedestrians();
            bool hasWaiting = HasWaitingPedestrians();
            float minPhase = Mathf.Max(0.1f, DefaultPedestrianMinimumPhase);
            bool clearanceCapExceeded = _pedestrianPhaseElapsed >= walkWindow + DefaultPedestrianMaxClearanceHold;

            if (clearanceCapExceeded ||
                (_pedestrianPhaseElapsed >= minPhase - 1e-5f &&
                 ((!walkWindowOpen && !hasActive) || (!hasWaiting && !hasActive))))
            {
                AdvanceToPendingGreen();
                return;
            }

            lastRemainingOrTargetSeconds = walkWindowOpen
                ? Mathf.Max(0f, walkWindow - _pedestrianPhaseElapsed)
                : 0.1f;
            lastDecisionReason = walkWindowOpen
                ? $"Pedestrian walk phase ({Mathf.Max(0f, walkWindow - _pedestrianPhaseElapsed):F1}s left)"
                : "Pedestrian clearance (all vehicles red)";
        }

        private void AdvanceToPendingGreen()
        {
            activePhaseIndex = (pendingPhaseIndex >= 0 && pendingPhaseIndex < phases.Count)
                ? pendingPhaseIndex
                : (activePhaseIndex + 1) % phases.Count;
            currentAspect = SignalAspect.Green;
            phaseElapsed = 0f;
            _pedestrianPhaseActive = false;
            _pedestrianPhaseServedForPending = false;
            _pedestrianPhaseElapsed = 0f;

            SignalPhase nextPhase = phases[activePhaseIndex];
            float nextMin = Mathf.Max(0.1f, nextPhase.minGreen);
            float nextMax = Mathf.Max(nextMin, nextPhase.maxGreen);
            lastRemainingOrTargetSeconds = _controller != null && _controller.Mode == ControlMode.FixedTime
                ? Mathf.Clamp(nextPhase.fixedGreenDuration, nextMin, nextMax)
                : nextMax;
            lastDecisionReason = "Vehicle green after pedestrian clearance";
        }

        private bool HasWaitingPedestrians()
        {
            for (int i = 0; i < _pedestrianClients.Count; i++)
            {
                IPedestrianSignalClient client = _pedestrianClients[i];
                if (client != null && client.HasWaitingPedestrians)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasActivePedestrians()
        {
            for (int i = 0; i < _pedestrianClients.Count; i++)
            {
                IPedestrianSignalClient client = _pedestrianClients[i];
                if (client != null && client.HasActiveCrossing)
                {
                    return true;
                }
            }

            return false;
        }

        private bool HasConflictingActivePedestrians(SignalPhase targetPhase)
        {
            for (int i = 0; i < _pedestrianClients.Count; i++)
            {
                IPedestrianSignalClient client = _pedestrianClients[i];
                if (client != null && client.HasActiveCrossing && client.ConflictsWithPhase(targetPhase))
                {
                    return true;
                }
            }

            return false;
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
