using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.Algorithms
{
    [DisallowMultipleComponent]
    public class TrafficControllerManager : MonoBehaviour
    {
        public const float MaxFixedStepSeconds = 0.05f;
        public const float RoundaboutThrottleOccupancyThreshold = 0.55f;
        public const float RoundaboutThrottleRingTriggerThreshold = 0.55f;
        public const float RoundaboutThrottleArcTriggerThreshold = 0.85f;

        [Header("Scene References")]
        public RoadGraph roadGraph;
        public RoundaboutRing roundaboutRing;
        public List<SignalController> signalControllers = new List<SignalController>();

        [Header("Controller Configuration")]
        [SerializeField] private ControlMode activeMode = ControlMode.NetworkedSmart;
        [SerializeField] private float messageBusInterval = 0.25f;

        [Header("Execution Mode")]
        [SerializeField] private bool drivenExternally;

        private readonly List<NeighborMessage> _activeMessagesSnapshot = new List<NeighborMessage>(32);
        private readonly Dictionary<string, List<NeighborMessage>> _incomingByNode =
            new Dictionary<string, List<NeighborMessage>>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<NeighborMessage>> _outgoingByNode =
            new Dictionary<string, List<NeighborMessage>>(StringComparer.Ordinal);
        private readonly List<SignalHardwareVisuals> _hardwareVisuals = new List<SignalHardwareVisuals>(24);
        private readonly List<RoundaboutRing> _roundaboutRings = new List<RoundaboutRing>(8);
        private readonly HashSet<string> _throttledTargetsScratch = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<LaneSegment> _steppedLanesScratch = new HashSet<LaneSegment>();

        private float _simulatedTime;
        private float _messageBusTimer;
        private bool _initialized;

        public bool DrivenExternally
        {
            get => drivenExternally;
            set => drivenExternally = value;
        }

        public ControlMode ActiveMode => activeMode;
        public float MessageBusInterval => messageBusInterval;
        public float SimulatedTime => _simulatedTime;
        public IReadOnlyList<NeighborMessage> ActiveMessages => _activeMessagesSnapshot;
        public IReadOnlyList<SignalController> SignalControllers => signalControllers;

        public event Action<ControlMode> OnControlModeChanged;

        private void Awake()
        {
            InitializeControllers();
        }

        private void FixedUpdate()
        {
            if (drivenExternally)
            {
                return;
            }

            StepSimulation(Time.fixedDeltaTime);
        }

        public void InitializeControllers()
        {
            ResolveSceneReferences();

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc != null)
                {
                    sc.DrivenExternally = true;
                }
            }

            SetControlMode(activeMode);
            _initialized = true;
        }

        public void SetControlMode(ControlMode mode)
        {
            ResolveSceneReferences();

            activeMode = mode;
            _messageBusTimer = 0f;

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc == null)
                {
                    continue;
                }

                sc.DrivenExternally = true;
                sc.SetController(CreateControllerForMode(mode), resetControllerState: true);
            }

            if (mode != ControlMode.NetworkedSmart)
            {
                ClearAllNeighborMessageBuffers();

                // Flush cached per-controller message lists and refresh decision scores with 0 dt
                for (int i = 0; i < signalControllers.Count; i++)
                {
                    SignalController sc = signalControllers[i];
                    if (sc != null)
                    {
                        sc.ProduceOutgoingMessages(_simulatedTime);
                        sc.StepControl(0f, _simulatedTime, Array.Empty<NeighborMessage>());
                    }
                }
            }
            else
            {
                EvaluateMessageBus();
                for (int i = 0; i < signalControllers.Count; i++)
                {
                    SignalController sc = signalControllers[i];
                    if (sc != null)
                    {
                        IReadOnlyList<NeighborMessage> incoming = GetIncomingBufferForController(sc);
                        sc.StepControl(0f, _simulatedTime, incoming);
                    }
                }
            }

            RefreshHardwareVisuals();
            _initialized = true;
            OnControlModeChanged?.Invoke(activeMode);
        }

        public void StepSimulation(float dt)
        {
            if (!_initialized)
            {
                InitializeControllers();
            }

            float stepDt = Mathf.Clamp(dt, 0f, MaxFixedStepSeconds);
            if (stepDt <= 0f)
            {
                return;
            }

            _simulatedTime += stepDt;

            StepAllLoopDetectors(stepDt);

            if (activeMode == ControlMode.NetworkedSmart)
            {
                _messageBusTimer += stepDt;
                float interval = Mathf.Max(0.02f, messageBusInterval);
                if (_messageBusTimer >= interval - 1e-5f)
                {
                    _messageBusTimer = 0f;
                    EvaluateMessageBus();
                }
            }

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc == null)
                {
                    continue;
                }

                IReadOnlyList<NeighborMessage> incoming = activeMode == ControlMode.NetworkedSmart
                    ? GetIncomingBufferForController(sc)
                    : Array.Empty<NeighborMessage>();

                sc.StepControl(stepDt, _simulatedTime, incoming);
            }

            RefreshHardwareVisuals();
        }

        public void ResetAllSignals()
        {
            ResolveSceneReferences();

            _simulatedTime = 0f;
            _messageBusTimer = 0f;
            ClearAllNeighborMessageBuffers();

            if (roadGraph != null && roadGraph.lanes != null)
            {
                for (int i = 0; i < roadGraph.lanes.Count; i++)
                {
                    LaneSegment lane = roadGraph.lanes[i];
                    if (lane != null && lane.loopDetector != null)
                    {
                        lane.loopDetector.ResetDetector();
                    }
                }
            }

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc != null)
                {
                    sc.ResetSignalState();
                }
            }

            if (activeMode == ControlMode.NetworkedSmart)
            {
                EvaluateMessageBus();
            }

            RefreshHardwareVisuals();
        }

        private void ResolveSceneReferences()
        {
            if (roadGraph == null)
            {
                roadGraph = UnityEngine.Object.FindAnyObjectByType<RoadGraph>();
            }

            _roundaboutRings.Clear();
            RoundaboutRing[] foundRings = UnityEngine.Object.FindObjectsByType<RoundaboutRing>();
            for (int i = 0; i < foundRings.Length; i++)
            {
                if (foundRings[i] != null)
                {
                    _roundaboutRings.Add(foundRings[i]);
                }
            }

            if (roundaboutRing == null && _roundaboutRings.Count > 0)
            {
                roundaboutRing = _roundaboutRings[0];
            }
            else if (roundaboutRing != null && !_roundaboutRings.Contains(roundaboutRing))
            {
                _roundaboutRings.Add(roundaboutRing);
            }

            if (signalControllers == null)
            {
                signalControllers = new List<SignalController>();
            }

            if (signalControllers.Count == 0)
            {
                SignalController[] found = UnityEngine.Object.FindObjectsByType<SignalController>();
                for (int i = 0; i < found.Length; i++)
                {
                    if (found[i] != null)
                    {
                        signalControllers.Add(found[i]);
                    }
                }

                signalControllers.Sort((a, b) =>
                {
                    string idA = a != null && a.intersectionNode != null ? a.intersectionNode.nodeId : string.Empty;
                    string idB = b != null && b.intersectionNode != null ? b.intersectionNode.nodeId : string.Empty;
                    return string.Compare(idA, idB, StringComparison.Ordinal);
                });
            }

            _hardwareVisuals.Clear();
            SignalHardwareVisuals[] foundVisuals = UnityEngine.Object.FindObjectsByType<SignalHardwareVisuals>();
            for (int i = 0; i < foundVisuals.Length; i++)
            {
                if (foundVisuals[i] != null)
                {
                    _hardwareVisuals.Add(foundVisuals[i]);
                }
            }
        }

        private void StepAllLoopDetectors(float dt)
        {
            _steppedLanesScratch.Clear();

            if (roadGraph != null && roadGraph.lanes != null)
            {
                for (int i = 0; i < roadGraph.lanes.Count; i++)
                {
                    LaneSegment lane = roadGraph.lanes[i];
                    if (lane != null && lane.loopDetector != null && _steppedLanesScratch.Add(lane))
                    {
                        lane.loopDetector.StepDetector(dt);
                    }
                }
            }

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc == null || sc.intersectionNode == null)
                {
                    continue;
                }

                StepNodeLaneDetectors(sc.intersectionNode.incomingLanes, dt);
                StepNodeLaneDetectors(sc.intersectionNode.outgoingLanes, dt);
            }
        }

        private void StepNodeLaneDetectors(List<LaneSegment> lanes, float dt)
        {
            if (lanes == null)
            {
                return;
            }

            for (int i = 0; i < lanes.Count; i++)
            {
                LaneSegment lane = lanes[i];
                if (lane != null && lane.loopDetector != null && _steppedLanesScratch.Add(lane))
                {
                    lane.loopDetector.StepDetector(dt);
                }
            }
        }

        private void EvaluateMessageBus()
        {
            _activeMessagesSnapshot.Clear();
            ClearDictionaryLists(_incomingByNode);
            ClearDictionaryLists(_outgoingByNode);

            // 1. Collect outgoing messages from every signalized junction
            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc == null)
                {
                    continue;
                }

                IReadOnlyList<NeighborMessage> produced = sc.ProduceOutgoingMessages(_simulatedTime);
                if (produced == null)
                {
                    continue;
                }

                for (int m = 0; m < produced.Count; m++)
                {
                    DispatchMessage(produced[m]);
                }
            }

            // 2. Topology-agnostic Multi-Roundabout targeted saturation throttling
            for (int rIdx = 0; rIdx < _roundaboutRings.Count; rIdx++)
            {
                RoundaboutRing ring = _roundaboutRings[rIdx];
                if (ring == null)
                {
                    continue;
                }

                float ringOccupancy = ring.GetCirculatingOccupancy();
                float maxArcOccupancy = 0f;
                if (ring.circulatingArcs != null)
                {
                    for (int a = 0; a < ring.circulatingArcs.Count; a++)
                    {
                        LaneSegment arc = ring.circulatingArcs[a];
                        if (arc != null)
                        {
                            float arcOcc = arc.GetOccupancy();
                            if (arcOcc > maxArcOccupancy)
                            {
                                maxArcOccupancy = arcOcc;
                            }
                        }
                    }
                }

                if (ringOccupancy >= RoundaboutThrottleRingTriggerThreshold ||
                    maxArcOccupancy >= RoundaboutThrottleArcTriggerThreshold)
                {
                    float ringExcess = Mathf.Clamp01((ringOccupancy - RoundaboutThrottleRingTriggerThreshold) / 0.35f);
                    float arcExcess = Mathf.Clamp01((maxArcOccupancy - RoundaboutThrottleArcTriggerThreshold) / 0.15f);
                    float normalizedExcess = Mathf.Max(ringExcess, arcExcess);
                    float throttleFactor = Mathf.Clamp01(0.30f + 0.70f * normalizedExcess);
                    float reportedOccupancy = Mathf.Max(ringOccupancy, maxArcOccupancy);

                    IntersectionNode rbNode = ring.GetComponent<IntersectionNode>();
                    string rbNodeId = rbNode != null && !string.IsNullOrEmpty(rbNode.nodeId)
                        ? rbNode.nodeId
                        : ring.gameObject.name;

                    _throttledTargetsScratch.Clear();
                    if (rbNode != null && rbNode.incomingLanes != null)
                    {
                        for (int lIdx = 0; lIdx < rbNode.incomingLanes.Count; lIdx++)
                        {
                            LaneSegment inLane = rbNode.incomingLanes[lIdx];
                            if (inLane == null || inLane.isRoundaboutArc || inLane.isSpawnerLane ||
                                string.IsNullOrEmpty(inLane.fromNodeId))
                            {
                                continue;
                            }

                            if (!_throttledTargetsScratch.Add(inLane.fromNodeId))
                            {
                                continue;
                            }

                            DispatchMessage(new NeighborMessage
                            {
                                senderNodeId = rbNodeId,
                                targetNodeId = inLane.fromNodeId,
                                messageType = NeighborMessageType.RoundaboutThrottle,
                                timestamp = _simulatedTime,
                                targetApproachOrLaneId = inLane.laneId,
                                downstreamOccupancy = reportedOccupancy,
                                roundaboutThrottleFactor = throttleFactor,
                                summary = $"{rbNodeId} occ={ringOccupancy * 100f:F0}% arcMax={maxArcOccupancy * 100f:F0}% throttle={throttleFactor:F2}"
                            });
                        }
                    }
                }
            }

            // 3. Push incoming/outgoing message snapshots to IntersectionNodes for Inspector & Overlay
            if (roadGraph != null && roadGraph.intersections != null)
            {
                for (int i = 0; i < roadGraph.intersections.Count; i++)
                {
                    PushMessagesToNode(roadGraph.intersections[i]);
                }
            }

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc != null && sc.intersectionNode != null)
                {
                    PushMessagesToNode(sc.intersectionNode);
                }
            }
        }

        private void DispatchMessage(NeighborMessage msg)
        {
            _activeMessagesSnapshot.Add(msg);

            if (!string.IsNullOrEmpty(msg.senderNodeId))
            {
                GetOrCreateBucket(_outgoingByNode, msg.senderNodeId).Add(msg);
            }

            if (!string.IsNullOrEmpty(msg.targetNodeId))
            {
                GetOrCreateBucket(_incomingByNode, msg.targetNodeId).Add(msg);
            }
        }

        private void PushMessagesToNode(IntersectionNode node)
        {
            if (node == null || string.IsNullOrEmpty(node.nodeId))
            {
                return;
            }

            _incomingByNode.TryGetValue(node.nodeId, out List<NeighborMessage> incoming);
            _outgoingByNode.TryGetValue(node.nodeId, out List<NeighborMessage> outgoing);
            node.SetNeighborMessages(incoming, outgoing);
        }

        private void ClearAllNeighborMessageBuffers()
        {
            _activeMessagesSnapshot.Clear();
            ClearDictionaryLists(_incomingByNode);
            ClearDictionaryLists(_outgoingByNode);

            if (roadGraph != null && roadGraph.intersections != null)
            {
                for (int i = 0; i < roadGraph.intersections.Count; i++)
                {
                    if (roadGraph.intersections[i] != null)
                    {
                        roadGraph.intersections[i].ClearNeighborMessages();
                    }
                }
            }

            for (int i = 0; i < signalControllers.Count; i++)
            {
                SignalController sc = signalControllers[i];
                if (sc != null && sc.intersectionNode != null)
                {
                    sc.intersectionNode.ClearNeighborMessages();
                }
            }
        }

        private IReadOnlyList<NeighborMessage> GetIncomingBufferForController(SignalController sc)
        {
            if (sc != null && sc.intersectionNode != null && !string.IsNullOrEmpty(sc.intersectionNode.nodeId) &&
                _incomingByNode.TryGetValue(sc.intersectionNode.nodeId, out List<NeighborMessage> list))
            {
                return list;
            }

            return Array.Empty<NeighborMessage>();
        }

        private void RefreshHardwareVisuals()
        {
            for (int i = 0; i < _hardwareVisuals.Count; i++)
            {
                SignalHardwareVisuals vis = _hardwareVisuals[i];
                if (vis != null)
                {
                    vis.RefreshFromLinkedState(forceUpdate: false);
                }
            }
        }

        private static ITrafficController CreateControllerForMode(ControlMode mode)
        {
            return mode switch
            {
                ControlMode.FixedTime => new FixedTimeController(),
                ControlMode.LocalAdaptive => new LocalAdaptiveController(),
                ControlMode.NetworkedSmart => new NetworkedSmartController(),
                _ => new FixedTimeController()
            };
        }

        private static List<NeighborMessage> GetOrCreateBucket(
            Dictionary<string, List<NeighborMessage>> dict,
            string key)
        {
            if (!dict.TryGetValue(key, out List<NeighborMessage> list))
            {
                list = new List<NeighborMessage>(8);
                dict[key] = list;
            }

            return list;
        }

        private static void ClearDictionaryLists(Dictionary<string, List<NeighborMessage>> dict)
        {
            foreach (KeyValuePair<string, List<NeighborMessage>> kvp in dict)
            {
                kvp.Value.Clear();
            }
        }
    }
}
