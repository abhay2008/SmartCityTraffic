using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using SmartCityTraffic.TrafficAI;

namespace SmartCityTraffic.Tests.EditMode
{
    [TestFixture]
    public class AlgorithmScoringTests
    {
        private GameObject _root;
        private RoadGraph _graph;
        private List<SignalController> _controllers;

        private sealed class StubRoadVehicle : IRoadVehicle
        {
            public int VehicleId { get; set; }
            public float DistanceAlongLane { get; set; }
            public float Speed { get; set; }
            public float Length { get; set; } = 4.5f;
            public float WaitSeconds { get; set; }
            public bool IsStopped { get; set; }
            public LaneSegment CurrentLane { get; set; }
        }

        private sealed class StubRoutedRoadVehicle : IRoutedRoadVehicle
        {
            public int VehicleId { get; set; }
            public float DistanceAlongLane { get; set; }
            public float Speed { get; set; }
            public float Length { get; set; } = 4.5f;
            public float WaitSeconds { get; set; }
            public bool IsStopped { get; set; }
            public LaneSegment CurrentLane { get; set; }
            public JunctionConnector UpcomingConnector { get; set; }
        }

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("TestAlgorithmsCity");
            _graph = CityTopologyBuilder.BuildInto(_root.transform);
            _controllers = JunctionPhaseBuilder.BuildAllSignalControllers(_graph);
            Assert.IsNotNull(_graph);
            Assert.IsNotNull(_controllers);
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null)
            {
                UnityEngine.Object.DestroyImmediate(_root);
                _root = null;
                _graph = null;
                _controllers = null;
            }
        }

        [Test]
        public void FixedTimeController_CyclesRoundRobinIgnoringDetectorsAndMessages()
        {
            SignalController j4a = GetController("J4_A");
            var fixedCtrl = new FixedTimeController();
            j4a.DrivenExternally = true;
            j4a.SetController(fixedCtrl);
            j4a.ResetSignalState();

            // Inject heavy demand + platoon message on Phase 2 (N_Approach) to ensure FixedTime ignores them.
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 12, total: 14, occ: 0.92f, arrivalRate: 1.4f, timeSinceDet: 0f, maxWait: 40f);
            var incomingMsgs = new List<NeighborMessage>
            {
                new NeighborMessage
                {
                    senderNodeId = "JT_1",
                    targetNodeId = "J4_A",
                    messageType = NeighborMessageType.PlatoonFeedForward,
                    targetApproachOrLaneId = "C_JT1_J4A_Fwd_L0",
                    platoonSize = 6,
                    platoonEtaSeconds = 2.0f
                }
            };

            const float dt = 0.05f;
            float simTime = 0f;

            // Phase 0 fixedGreenDuration = 16.0 s -> must remain Phase 0 Green until 16.0 s, then transition to Phase 1 (not Phase 2).
            StepUntilNextPhaseGreen(j4a, dt, ref simTime, incomingMsgs, out float phase0GreenTime);
            Assert.AreEqual(16.0f, phase0GreenTime, 0.1f, "FixedTime Phase 0 must run for fixedGreenDuration (16.0 s).");
            Assert.AreEqual(1, j4a.ActivePhaseIndex, "FixedTime must advance round-robin 0 -> 1 even when Phase 2 is congested.");

            // Phase 1 fixedGreenDuration = 10.0 s -> advances 1 -> 2.
            StepUntilNextPhaseGreen(j4a, dt, ref simTime, incomingMsgs, out float phase1GreenTime);
            Assert.AreEqual(10.0f, phase1GreenTime, 0.1f, "FixedTime Phase 1 must run for fixedGreenDuration (10.0 s).");
            Assert.AreEqual(2, j4a.ActivePhaseIndex, "FixedTime must advance round-robin 1 -> 2.");

            // Phase 2 fixedGreenDuration = 10.0 s -> wraps 2 -> 0.
            StepUntilNextPhaseGreen(j4a, dt, ref simTime, incomingMsgs, out float phase2GreenTime);
            Assert.AreEqual(10.0f, phase2GreenTime, 0.1f, "FixedTime Phase 2 must run for fixedGreenDuration (10.0 s).");
            Assert.AreEqual(0, j4a.ActivePhaseIndex, "FixedTime must wrap round-robin 2 -> 0.");
        }

        [Test]
        public void LocalAdaptiveController_ScoreIncreasesWithDemandAndNonlinearAntiStarvation()
        {
            SignalController j4a = GetController("J4_A");
            var adaptive = new LocalAdaptiveController();
            j4a.DrivenExternally = true;
            j4a.SetController(adaptive);
            j4a.ResetSignalState();

            // J4_A Phase 2 (N_Approach) has single incoming lane C_JT1_J4A_Fwd_L0.
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 0, total: 0, occ: 0f, arrivalRate: 0f, timeSinceDet: 10f, maxWait: 0f);
            float baseScore = adaptive.ComputePhaseScore(j4a, 2);
            Assert.AreEqual(0f, baseScore, 1e-4f);

            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 3, total: 3, occ: 0f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float qScore = adaptive.ComputePhaseScore(j4a, 2);
            Assert.Greater(qScore, baseScore);

            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 3, total: 3, occ: 0.5f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float occScore = adaptive.ComputePhaseScore(j4a, 2);
            Assert.Greater(occScore, qScore);

            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 3, total: 3, occ: 0.5f, arrivalRate: 1.0f, timeSinceDet: 0f, maxWait: 0f);
            float arrScore = adaptive.ComputePhaseScore(j4a, 2);
            Assert.Greater(arrScore, occScore);

            // Exponential anti-starvation: wait delta [20 -> 40] must exceed [0 -> 20].
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 1, total: 1, occ: 0.1f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float w0 = adaptive.ComputePhaseScore(j4a, 2);
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 1, total: 1, occ: 0.1f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 20f);
            float w20 = adaptive.ComputePhaseScore(j4a, 2);
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 1, total: 1, occ: 0.1f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 40f);
            float w40 = adaptive.ComputePhaseScore(j4a, 2);

            Assert.Greater(w40 - w20, (w20 - w0) * 2.0f, "Anti-starvation term must grow non-linearly with wait time.");

            // Starvation override (>= 30s) when active Phase 0 queue is empty (even if timeSinceLastDetection <= 2.2 s).
            SetPhaseZeroTelemetry(queue: 1, total: 1, occ: 0.1f, arrivalRate: 0.2f, timeSinceDet: 0f, maxWait: 0f);
            AdvanceElapsedPastMinGreen(j4a, 5.2f);

            SetPhaseZeroTelemetry(queue: 0, total: 1, occ: 0.05f, arrivalRate: 0f, timeSinceDet: 0.5f, maxWait: 0f);
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 1, total: 1, occ: 0.1f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 32.0f);

            ControllerDecision decision = adaptive.Evaluate(j4a, 0.05f, null);
            Assert.IsTrue(decision.shouldSwitch, "Starving competing phase (>= 30 s) with empty active queue must trigger switch.");
            Assert.AreEqual(2, decision.nextPhaseIndex);
        }

        [Test]
        public void LocalAdaptiveController_GapOutTriggersEarlySwitchAfterMinGreen()
        {
            SignalController j4a = GetController("J4_A");
            var adaptive = new LocalAdaptiveController();
            j4a.DrivenExternally = true;
            j4a.SetController(adaptive);
            j4a.ResetSignalState();

            // Active Phase 0 idle (> 2.2 s), Phase 2 has demand > 0.25.
            SetPhaseZeroTelemetry(queue: 0, total: 0, occ: 0f, arrivalRate: 0f, timeSinceDet: 2.5f, maxWait: 0f);
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 3, total: 3, occ: 0.3f, arrivalRate: 0.5f, timeSinceDet: 0f, maxWait: 5f);

            // Before minGreen (5.0 s): must NOT gap out.
            j4a.StepControl(2.0f, 2.0f, null);
            ControllerDecision beforeMin = adaptive.Evaluate(j4a, 0.05f, null);
            Assert.IsFalse(beforeMin.shouldSwitch, "Must not gap out before minGreen (5.0 s).");

            // Hold Phase 0 Green past minGreen (5.2 s) with an active queue, then clear Phase 0 idle (> 2.2 s).
            SetPhaseZeroTelemetry(queue: 1, total: 1, occ: 0.1f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            AdvanceElapsedPastMinGreen(j4a, 5.2f);
            Assert.AreEqual(SignalAspect.Green, j4a.CurrentAspect);

            // If active Phase 0 still has a queue, must extend instead of gapping out.
            SetPhaseZeroTelemetry(queue: 2, total: 2, occ: 0.2f, arrivalRate: 0.3f, timeSinceDet: 0f, maxWait: 1f);
            ControllerDecision extending = adaptive.Evaluate(j4a, 0.05f, null);
            Assert.IsFalse(extending.shouldSwitch, "Must extend green while active queue > 0.");
            Assert.IsTrue(extending.isExtending);

            // Once Phase 0 queue clears and idle > 2.2 s after minGreen, must gap out to Phase 2.
            SetPhaseZeroTelemetry(queue: 0, total: 0, occ: 0f, arrivalRate: 0f, timeSinceDet: 2.5f, maxWait: 0f);
            ControllerDecision afterMin = adaptive.Evaluate(j4a, 0.05f, null);
            Assert.IsTrue(afterMin.shouldSwitch, "Must gap out after minGreen when active queue == 0 and idle > 2.2 s.");
            Assert.AreEqual(2, afterMin.nextPhaseIndex);

            j4a.StepControl(0.05f, 5.25f, null);
            Assert.AreEqual(SignalAspect.Amber, j4a.CurrentAspect, "StepControl must transition Green -> Amber on gap-out.");
        }

        [Test]
        public void NetworkedSmartController_PlatoonFeedForwardBoostsScoreAndSuppressesGapOut()
        {
            SignalController j4a = GetController("J4_A");
            var smart = new NetworkedSmartController();
            j4a.DrivenExternally = true;
            j4a.SetController(smart);
            j4a.ResetSignalState();

            // Active Phase 0 is momentarily idle past minGreen, while Phase 2 has waiting vehicles.
            SetPhaseZeroTelemetry(queue: 1, total: 1, occ: 0.1f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            AdvanceElapsedPastMinGreen(j4a, 5.2f);
            SetPhaseZeroTelemetry(queue: 0, total: 0, occ: 0f, arrivalRate: 0f, timeSinceDet: 3.0f, maxWait: 0f);
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 2, total: 2, occ: 0.2f, arrivalRate: 0.2f, timeSinceDet: 0f, maxWait: 4f);

            // Baseline without messages -> gaps out.
            float baselineScore = smart.ComputePhaseScore(j4a, 0, null);
            ControllerDecision withoutPlatoon = smart.Evaluate(j4a, 0.05f, null);
            Assert.IsTrue(withoutPlatoon.shouldSwitch, "Without platoon message, idle Phase 0 should gap out.");

            // Incoming PlatoonFeedForward with ETA = 3.5 s (<= 4.0 s) and clear downstream -> boosts score and holds green.
            var platoonMsgs = new List<NeighborMessage>
            {
                new NeighborMessage
                {
                    senderNodeId = "Gate_W",
                    targetNodeId = "J4_A",
                    messageType = NeighborMessageType.PlatoonFeedForward,
                    targetApproachOrLaneId = "C_W_J4A_Fwd_L0",
                    platoonSize = 4,
                    platoonEtaSeconds = 3.5f,
                    downstreamOccupancy = 0.1f
                }
            };

            float boostedScore = smart.ComputePhaseScore(j4a, 0, platoonMsgs);
            float expectedBonus = NetworkedSmartController.PlatoonBonusWeight * 4 * (1.0f - 3.5f / 10.0f);
            Assert.AreEqual(baselineScore + expectedBonus, boostedScore, 0.05f, "PlatoonFeedForward must boost target phase score.");

            ControllerDecision withPlatoon = smart.Evaluate(j4a, 0.05f, platoonMsgs);
            Assert.IsFalse(withPlatoon.shouldSwitch, "Platoon with ETA <= 4.0 s and clear downstream must suppress gap-out.");
            Assert.IsTrue(withPlatoon.isExtending);

            // If downstream lane C_J4A_J4B_Fwd_L0 is congested (occ >= 0.80), platoon hold must NOT suppress gap-out.
            SetLaneTelemetry("C_J4A_J4B_Fwd_L0", queue: 8, total: 10, occ: 0.90f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 10f);
            ControllerDecision withCongestedDownstream = smart.Evaluate(j4a, 0.05f, platoonMsgs);
            Assert.IsTrue(withCongestedDownstream.shouldSwitch, "Platoon hold must be disabled when downstream link is congested.");
        }

        [Test]
        public void NetworkedSmartController_BackpressureSuppressesSpillbackIntoCongestedDownstream()
        {
            SignalController j4a = GetController("J4_A");
            var smart = new NetworkedSmartController();
            j4a.DrivenExternally = true;
            j4a.SetController(smart);
            j4a.ResetSignalState();

            // Give incoming lane for Phase 0 (C_W_J4A_Fwd_L0) and Phase 2 (C_JT1_J4A_Fwd_L0) equal local demand.
            SetLaneTelemetry("C_W_J4A_Fwd_L0", queue: 5, total: 6, occ: 0.45f, arrivalRate: 0.4f, timeSinceDet: 0f, maxWait: 3f);
            SetLaneTelemetry("C_JT1_J4A_Fwd_L0", queue: 5, total: 6, occ: 0.45f, arrivalRate: 0.4f, timeSinceDet: 0f, maxWait: 3f);

            float clearScoreP0 = smart.ComputePhaseScore(j4a, 0, null);

            // Congest Phase 0's downstream lane C_J4A_J4B_Fwd_L0 (occ >= 0.80) and leave Phase 2's downstream clear.
            SetLaneTelemetry("C_J4A_J4B_Fwd_L0", queue: 8, total: 8, occ: 0.88f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 15f);
            var backpressureMsgs = new List<NeighborMessage>
            {
                new NeighborMessage
                {
                    senderNodeId = "J4_B",
                    targetNodeId = "J4_A",
                    messageType = NeighborMessageType.BackpressureReport,
                    targetApproachOrLaneId = "C_J4A_J4B_Fwd_L0",
                    downstreamOccupancy = 0.88f,
                    backpressureValue = 8f
                }
            };

            float congestedScoreP0 = smart.ComputePhaseScore(j4a, 0, backpressureMsgs);
            float clearScoreP2 = smart.ComputePhaseScore(j4a, 2, backpressureMsgs);

            Assert.Less(congestedScoreP0, clearScoreP0 * 0.5f, "Downstream spillback (occ >= 0.80) must strongly suppress feeding phase score.");
            Assert.Greater(clearScoreP2, congestedScoreP0, "Uncongested Phase 2 must outscore spillback-constrained Phase 0.");
        }

        [Test]
        public void NetworkedSmartController_RoundaboutThrottleAttenuatesRB1BoundsWithoutThrottlingJ4BThrough()
        {
            SignalController j4b = GetController("J4_B");
            SignalController jt1 = GetController("JT_1");
            var smart = new NetworkedSmartController();
            j4b.DrivenExternally = true;
            jt1.DrivenExternally = true;
            j4b.SetController(smart);
            jt1.SetController(smart);

            // 1. J4_B East-West arterial through lanes (C_J4A_J4B_Fwd_L0 & C_J4B_J4C_Rev_L0) do NOT go to RB_1.
            // Phase 0 score on those lanes must suffer ZERO attenuation under RoundaboutThrottle.
            SetLaneTelemetry("C_J4A_J4B_Fwd_L0", queue: 5, total: 6, occ: 0.50f, arrivalRate: 0.6f, timeSinceDet: 0f, maxWait: 2f);
            SetLaneTelemetry("C_J4B_J4C_Rev_L0", queue: 4, total: 5, occ: 0.40f, arrivalRate: 0.5f, timeSinceDet: 0f, maxWait: 2f);

            var rbMsgsForJ4B = new List<NeighborMessage>
            {
                new NeighborMessage
                {
                    senderNodeId = "RB_1",
                    targetNodeId = "J4_B",
                    messageType = NeighborMessageType.RoundaboutThrottle,
                    roundaboutThrottleFactor = 1.0f,
                    downstreamOccupancy = 0.85f
                }
            };

            float ewThroughNoThrottle = smart.ComputePhaseScore(j4b, 0, null);
            float ewThroughWithThrottle = smart.ComputePhaseScore(j4b, 0, rbMsgsForJ4B);
            Assert.AreEqual(ewThroughNoThrottle, ewThroughWithThrottle, 1e-4f, "J4_B E-W arterial through traffic must NEVER be throttled by RB_1.");

            // 2. J4_B Phase 2 (S->N leads to RB_1 via C_J4B_JT2_Rev_L0 -> C_J4B_RB1_Fwd_L0) MUST be attenuated.
            SetLaneTelemetry("C_J4B_JT2_Rev_L0", queue: 5, total: 6, occ: 0.50f, arrivalRate: 0.5f, timeSinceDet: 0f, maxWait: 0f);
            float j4bNsNoThrottle = smart.ComputePhaseScore(j4b, 2, null);
            float j4bNsWithThrottle = smart.ComputePhaseScore(j4b, 2, rbMsgsForJ4B);
            Assert.Less(j4bNsWithThrottle, j4bNsNoThrottle * 0.85f, "J4_B S->N RB_1-bound contribution must be attenuated.");

            // 3. JT_1 Phase 2 (S_Right: S->E ONLY goes to RB_1) must be strongly attenuated (0.25x at tau=1.0) and accelerate gap-out (1.2 s).
            jt1.ResetSignalState();
            SetLaneTelemetry("C_JT1_J4A_Rev_L0", queue: 4, total: 5, occ: 0.45f, arrivalRate: 0.5f, timeSinceDet: 0f, maxWait: 0f);
            var rbMsgsForJt1 = new List<NeighborMessage>
            {
                new NeighborMessage
                {
                    senderNodeId = "RB_1",
                    targetNodeId = "JT_1",
                    messageType = NeighborMessageType.RoundaboutThrottle,
                    roundaboutThrottleFactor = 1.0f,
                    downstreamOccupancy = 0.85f
                }
            };

            float jt1SNoThrottle = smart.ComputePhaseScore(jt1, 2, null);
            float jt1SWithThrottle = smart.ComputePhaseScore(jt1, 2, rbMsgsForJt1);
            Assert.AreEqual(jt1SNoThrottle * 0.25f, jt1SWithThrottle, 0.05f, "JT_1 S->E RB_1-only phase must scale by (1 - 0.75 * tau).");

            // Force JT_1 into Phase 2 past minGreen, then test accelerated 1.2s gap-out vs standard 2.2s.
            SetLaneTelemetry("Seg_Feeder_NW_L0", queue: 0, total: 0, occ: 0f, arrivalRate: 0f, timeSinceDet: 5f, maxWait: 0f);
            SetLaneTelemetry("C_JT1_J4A_Rev_L0", queue: 2, total: 2, occ: 0.2f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float t = 0f;
            StepUntilSpecificPhaseGreen(jt1, 2, 0.05f, ref t);
            AdvanceElapsedPastMinGreen(jt1, 5.2f);

            // Empty active Phase 2 with timeSinceDet = 1.5 s (between 1.2 s and 2.2 s) while Phase 0 has demand.
            SetLaneTelemetry("Seg_Feeder_NW_L0", queue: 3, total: 3, occ: 0.3f, arrivalRate: 0.4f, timeSinceDet: 0f, maxWait: 2f);
            SetLaneTelemetry("C_JT1_J4A_Rev_L0", queue: 0, total: 0, occ: 0f, arrivalRate: 0f, timeSinceDet: 1.5f, maxWait: 0f);

            ControllerDecision withoutThrottleGap = smart.Evaluate(jt1, 0.05f, null);
            ControllerDecision withThrottleGap = smart.Evaluate(jt1, 0.05f, rbMsgsForJt1);
            Assert.IsFalse(withoutThrottleGap.shouldSwitch, "At 1.5 s idle without throttle, standard 2.2 s gap-out must hold.");
            Assert.IsTrue(withThrottleGap.shouldSwitch, "At 1.5 s idle under RB_1 throttle, accelerated 1.2 s gap-out must switch.");
        }

        [Test]
        public void TrafficControllerManager_SetControlMode_ClearsNeighborMessagesWhenLeavingNetworkedSmart()
        {
            TrafficControllerManager mgr = _root.AddComponent<TrafficControllerManager>();
            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            mgr.roadGraph = _graph;
            mgr.roundaboutRing = rb1.roundaboutRing;
            mgr.signalControllers = new List<SignalController>(_controllers);
            mgr.SetControlMode(ControlMode.NetworkedSmart);

            // Saturate RB_1 ring above 0.55 occupancy so the message bus emits RoundaboutThrottle messages.
            List<StubRoadVehicle> stubs = new List<StubRoadVehicle>();
            int nextId = 1;
            for (int i = 0; i < rb1.roundaboutRing.circulatingArcs.Count; i++)
            {
                LaneSegment arc = rb1.roundaboutRing.circulatingArcs[i];
                for (int k = 0; k < 3; k++)
                {
                    var veh = new StubRoadVehicle
                    {
                        VehicleId = nextId++,
                        DistanceAlongLane = k * 5.0f,
                        Speed = 4.0f,
                        Length = 4.5f,
                        CurrentLane = arc
                    };
                    arc.RegisterVehicle(veh);
                    stubs.Add(veh);
                }
            }

            // Step 0.30 s (past 0.25 s message bus interval).
            for (int s = 0; s < 6; s++)
            {
                mgr.StepSimulation(0.05f);
            }

            Assert.Greater(mgr.ActiveMessages.Count, 0, "NetworkedSmart mode should emit messages when RB_1 is congested.");
            Assert.Greater(_graph.GetIntersection("J4_B").LatestIncomingMessages.Count, 0);

            // Switch to LocalAdaptive -> all cached message buffers must clear immediately.
            mgr.SetControlMode(ControlMode.LocalAdaptive);
            Assert.AreEqual(0, mgr.ActiveMessages.Count, "ActiveMessages must clear on switch out of NetworkedSmart.");
            for (int i = 0; i < _graph.intersections.Count; i++)
            {
                IntersectionNode node = _graph.intersections[i];
                Assert.AreEqual(0, node.LatestIncomingMessages.Count, $"Node '{node.nodeId}' incoming messages must clear.");
                Assert.AreEqual(0, node.LatestOutgoingMessages.Count, $"Node '{node.nodeId}' outgoing messages must clear.");
            }

            for (int i = 0; i < _controllers.Count; i++)
            {
                Assert.AreEqual(0, _controllers[i].IncomingMessages.Count);
                Assert.AreEqual(0, _controllers[i].OutgoingMessages.Count);
            }

            // Clean up vehicle registrations.
            for (int i = 0; i < stubs.Count; i++)
            {
                stubs[i].CurrentLane.UnregisterVehicle(stubs[i]);
            }
        }

        [Test]
        public void RoutePlanner_AllSpawnerGatesProduceLegalRoutesObeyingOneWaysAndNoUTurns()
        {
            var rng = new System.Random(42);
            bool[] rushModes = { false, true };

            for (int r = 0; r < rushModes.Length; r++)
            {
                bool rushHour = rushModes[r];
                for (int g = 0; g < _graph.gates.Count; g++)
                {
                    BoundaryGate gate = _graph.gates[g];
                    if (!gate.isSpawner)
                    {
                        continue;
                    }

                    for (int sample = 0; sample < 6; sample++)
                    {
                        RoutePlan plan = RoutePlanner.PlanRouteFromGate(_graph, gate, rng, rushHour);
                        Assert.IsNotNull(plan, $"RoutePlanner failed from '{gate.gateId}' (rush={rushHour}, sample={sample}).");
                        Assert.IsTrue(plan.IsValid, $"Invalid RoutePlan from '{gate.gateId}'.");
                        Assert.AreEqual(gate, plan.originGate);
                        Assert.IsNotNull(plan.destinationGate);
                        Assert.AreNotEqual(gate, plan.destinationGate);
                        Assert.IsTrue(plan.StartLane.isSpawnerLane);
                        Assert.IsTrue(plan.EndLane.isSinkLane);

                        for (int cIdx = 0; cIdx < plan.connectors.Count; cIdx++)
                        {
                            JunctionConnector c = plan.connectors[cIdx];
                            Assert.AreEqual(plan.lanes[cIdx], c.incomingLane);
                            Assert.AreEqual(plan.lanes[cIdx + 1], c.outgoingLane);

                            Vector2 inTan = new Vector2(c.incomingLane.EndTangent.x, c.incomingLane.EndTangent.z).normalized;
                            Vector2 outTan = new Vector2(c.outgoingLane.StartTangent.x, c.outgoingLane.StartTangent.z).normalized;
                            Assert.Greater(Vector2.Dot(inTan, outTan), -0.85f, $"Route connector '{c.connectorId}' makes an illegal U-turn.");

                            if (c.outgoingLane.isOneWay && !c.outgoingLane.isRoundaboutArc)
                            {
                                Assert.AreEqual(
                                    c.intersectionNode.nodeId,
                                    c.outgoingLane.fromNodeId,
                                    $"Route entered one-way '{c.outgoingLane.laneId}' against flow.");
                            }
                        }
                    }
                }
            }
        }

        [Test]
        public void MovementAwareControllers_StraightOnlyOnSharedLane_DoNotScoreOrAccumulateUnservedOnLeftPhase()
        {
            var adaptive = new LocalAdaptiveController();
            AssertStraightOnlyDoesNotContaminateLeftPhase(adaptive, adaptive.ComputePhaseScore);

            var smart = new NetworkedSmartController();
            AssertStraightOnlyDoesNotContaminateLeftPhase(smart, smart.ComputePhaseScore);
        }

        [Test]
        public void MovementAwareControllers_HeadOfLaneLeftBlocker_AllowsThroughGapOutAndPrioritizesBlocker()
        {
            var adaptive = new LocalAdaptiveController();
            AssertHeadOfLaneBlockageBehavior(adaptive, adaptive.ComputePhaseScore);

            var smart = new NetworkedSmartController();
            AssertHeadOfLaneBlockageBehavior(smart, smart.ComputePhaseScore);
        }

        [Test]
        public void NetworkedSmartController_PlatoonFeedForward_FiltersByMovementAndPreservesPreEntryDischarge()
        {
            SignalController j4b = GetController("J4_B");
            SignalController j4c = GetController("J4_C");
            SignalController jt2 = GetController("JT_2");
            var smart = new NetworkedSmartController();

            j4b.DrivenExternally = true;
            j4c.DrivenExternally = true;
            jt2.DrivenExternally = true;
            j4b.SetController(smart);
            j4c.SetController(smart);
            jt2.SetController(smart);
            j4b.ResetSignalState();
            j4c.ResetSignalState();
            jt2.ResetSignalState();

            ResetIncomingDetectors(j4b.intersectionNode);
            ResetIncomingDetectors(j4c.intersectionNode);
            ResetIncomingDetectors(jt2.intersectionNode);

            LaneSegment l0 = _graph.GetLane("C_J4A_J4B_Fwd_L0");
            Assert.IsNotNull(l0);
            JunctionConnector straightConn = FindPhaseConnector(j4b.phases[0], l0, TurnType.Straight);
            Assert.IsNotNull(straightConn, "Missing J4_B P0 straight connector on C_J4A_J4B_Fwd_L0.");

            var platoonVehicles = new List<StubRoutedRoadVehicle>();
            try
            {
                float len = l0.TotalLength;
                for (int i = 0; i < 3; i++)
                {
                    var v = new StubRoutedRoadVehicle
                    {
                        VehicleId = 900 + i,
                        DistanceAlongLane = Mathf.Max(2.0f, len - (20.0f + i * 8.0f)),
                        Speed = 10.0f,
                        Length = 4.5f,
                        CurrentLane = l0,
                        UpcomingConnector = straightConn
                    };
                    l0.RegisterVehicle(v);
                    platoonVehicles.Add(v);
                }

                var j4bMsgs = new List<NeighborMessage>
                {
                    new NeighborMessage
                    {
                        senderNodeId = "J4_A",
                        targetNodeId = "J4_B",
                        messageType = NeighborMessageType.PlatoonFeedForward,
                        targetApproachOrLaneId = l0.laneId,
                        platoonSize = 3,
                        platoonEtaSeconds = 2.0f,
                        downstreamOccupancy = 0.1f
                    }
                };

                float p0Base = smart.ComputePhaseScore(j4b, 0, null);
                float p0Boosted = smart.ComputePhaseScore(j4b, 0, j4bMsgs);
                Assert.Greater(p0Boosted, p0Base, "Straight-bound platoon on C_J4A_J4B_Fwd_L0 must boost J4_B P0 (EW_ThroughRight).");

                float p1Base = smart.ComputePhaseScore(j4b, 1, null);
                float p1WithPlatoon = smart.ComputePhaseScore(j4b, 1, j4bMsgs);
                Assert.AreEqual(p1Base, p1WithPlatoon, 1e-4f, "Straight-bound platoon on C_J4A_J4B_Fwd_L0 must NOT boost J4_B P1 (EW_Left).");

                // Pre-entry discharge prediction when incoming lane is currently empty (no moving vehicles yet):
                // J4_C P2 (S_Approach) and JT_2 P1 (N_Approach) have only Left/Right connectors, so pre-entry must still match.
                LaneSegment j4cP2Lane = j4c.phases[2].servedIncomingLanes[0];
                var j4cMsgs = new List<NeighborMessage>
                {
                    new NeighborMessage
                    {
                        senderNodeId = j4cP2Lane.fromNodeId,
                        targetNodeId = "J4_C",
                        messageType = NeighborMessageType.PlatoonFeedForward,
                        targetApproachOrLaneId = j4cP2Lane.laneId,
                        platoonSize = 2,
                        platoonEtaSeconds = 3.0f,
                        downstreamOccupancy = 0.1f
                    }
                };

                float j4cP2Base = smart.ComputePhaseScore(j4c, 2, null);
                float j4cP2Boosted = smart.ComputePhaseScore(j4c, 2, j4cMsgs);
                Assert.Greater(j4cP2Boosted, j4cP2Base, "J4_C P2 pre-entry discharge PlatoonFeedForward must boost J4_C P2.");

                LaneSegment jt2P1Lane = jt2.phases[1].servedIncomingLanes[0];
                var jt2Msgs = new List<NeighborMessage>
                {
                    new NeighborMessage
                    {
                        senderNodeId = jt2P1Lane.fromNodeId,
                        targetNodeId = "JT_2",
                        messageType = NeighborMessageType.PlatoonFeedForward,
                        targetApproachOrLaneId = jt2P1Lane.laneId,
                        platoonSize = 2,
                        platoonEtaSeconds = 3.0f,
                        downstreamOccupancy = 0.1f
                    }
                };

                float jt2P1Base = smart.ComputePhaseScore(jt2, 1, null);
                float jt2P1Boosted = smart.ComputePhaseScore(jt2, 1, jt2Msgs);
                Assert.Greater(jt2P1Boosted, jt2P1Base, "JT_2 P1 pre-entry discharge PlatoonFeedForward must boost JT_2 P1.");
            }
            finally
            {
                for (int i = 0; i < platoonVehicles.Count; i++)
                {
                    l0.UnregisterVehicle(platoonVehicles[i]);
                }
            }
        }

        private void AssertStraightOnlyDoesNotContaminateLeftPhase(
            ITrafficController controller,
            Func<SignalController, int, float> computePhaseScore)
        {
            SignalController j4b = GetController("J4_B");
            j4b.DrivenExternally = true;
            j4b.SetController(controller);
            j4b.ResetSignalState();
            ResetIncomingDetectors(j4b.intersectionNode);

            LaneSegment l0 = _graph.GetLane("C_J4A_J4B_Fwd_L0");
            LaneSegment p2Lane = _graph.GetLane("C_J4B_RB1_Rev_L0");
            Assert.IsNotNull(l0);
            Assert.IsNotNull(p2Lane);

            JunctionConnector straightConn = FindPhaseConnector(j4b.phases[0], l0, TurnType.Straight);
            JunctionConnector p2Conn = FindPhaseConnector(j4b.phases[2], p2Lane, TurnType.Straight);
            Assert.IsNotNull(straightConn);
            Assert.IsNotNull(p2Conn);

            var vehicles = new List<StubRoutedRoadVehicle>();
            StubRoutedRoadVehicle p2Vehicle = null;
            try
            {
                float len = l0.TotalLength;
                vehicles.Add(new StubRoutedRoadVehicle
                {
                    VehicleId = 801,
                    DistanceAlongLane = len - 4.0f,
                    Speed = 0f,
                    WaitSeconds = 18.0f,
                    IsStopped = true,
                    CurrentLane = l0,
                    UpcomingConnector = straightConn
                });
                vehicles.Add(new StubRoutedRoadVehicle
                {
                    VehicleId = 802,
                    DistanceAlongLane = len - 11.0f,
                    Speed = 0f,
                    WaitSeconds = 14.0f,
                    IsStopped = true,
                    CurrentLane = l0,
                    UpcomingConnector = straightConn
                });
                vehicles.Add(new StubRoutedRoadVehicle
                {
                    VehicleId = 803,
                    DistanceAlongLane = Mathf.Max(1.0f, len - 30.0f),
                    Speed = 8.0f,
                    WaitSeconds = 0f,
                    IsStopped = false,
                    CurrentLane = l0,
                    UpcomingConnector = straightConn
                });

                for (int i = 0; i < vehicles.Count; i++)
                {
                    l0.RegisterVehicle(vehicles[i]);
                }

                l0.loopDetector.StepDetector(0.5f);
                Assert.Greater(l0.loopDetector.GetTelemetry().arrivalRateVehPerSec, 0f, "Expected non-zero lane arrival rate.");

                float p0Score = computePhaseScore(j4b, 0);
                float p1Score = computePhaseScore(j4b, 1);
                Assert.Greater(p0Score, 0f, $"{controller.DisplayName}: straight-only vehicles must score on P0.");
                Assert.AreEqual(0f, p1Score, 1e-4f, $"{controller.DisplayName}: straight-only vehicles on C_J4A_J4B_Fwd_L0 must NOT give J4_B P1 (EW_Left) phantom score.");

                // Step P0 Green for 27.0 s (> 26.0 s hardStarvationByUnserved threshold, < 28.0 s maxGreen).
                // If _unservedSeconds[1] had accumulated, Evaluate would trigger hard anti-starvation to P1.
                float simTime = 0f;
                const float dt = 0.5f;
                for (int s = 0; s < 54; s++)
                {
                    simTime += dt;
                    j4b.StepControl(dt, simTime, null);
                }

                Assert.AreEqual(0, j4b.ActivePhaseIndex, $"{controller.DisplayName}: J4_B must stay on P0 without phantom P1 starvation.");
                Assert.AreEqual(SignalAspect.Green, j4b.CurrentAspect);

                // Clear P0 and add real demand on P2; Evaluate must switch to P2, NOT P1.
                l0.ClearVehicles();
                l0.loopDetector.ResetDetector();
                p2Vehicle = new StubRoutedRoadVehicle
                {
                    VehicleId = 804,
                    DistanceAlongLane = p2Lane.TotalLength - 4.0f,
                    Speed = 0f,
                    WaitSeconds = 2.0f,
                    IsStopped = true,
                    CurrentLane = p2Lane,
                    UpcomingConnector = p2Conn
                };
                p2Lane.RegisterVehicle(p2Vehicle);

                ControllerDecision postClear = controller.Evaluate(j4b, dt, null);
                Assert.IsTrue(postClear.shouldSwitch, $"{controller.DisplayName}: expected switch to P2 after P0 cleared.");
                Assert.AreEqual(2, postClear.nextPhaseIndex, $"{controller.DisplayName}: _unservedSeconds[1] must stay 0 so P2 wins, not phantom P1.");
            }
            finally
            {
                l0.ClearVehicles();
                p2Lane.ClearVehicles();
                ResetIncomingDetectors(j4b.intersectionNode);
            }
        }

        private void AssertHeadOfLaneBlockageBehavior(
            ITrafficController controller,
            Func<SignalController, int, float> computePhaseScore)
        {
            SignalController j4b = GetController("J4_B");
            j4b.DrivenExternally = true;
            j4b.SetController(controller);
            j4b.ResetSignalState();
            ResetIncomingDetectors(j4b.intersectionNode);

            LaneSegment l0 = _graph.GetLane("C_J4A_J4B_Fwd_L0");
            Assert.IsNotNull(l0);

            JunctionConnector straightConn = FindPhaseConnector(j4b.phases[0], l0, TurnType.Straight);
            JunctionConnector rightTurnConn = FindPhaseConnector(j4b.phases[1], l0, TurnType.Right);
            Assert.IsNotNull(straightConn);
            Assert.IsNotNull(rightTurnConn);

            var vehicles = new List<StubRoutedRoadVehicle>();
            try
            {
                float len = l0.TotalLength;
                var headRightTurn = new StubRoutedRoadVehicle
                {
                    VehicleId = 850,
                    DistanceAlongLane = len - 3.0f,
                    Speed = 0f,
                    WaitSeconds = 0f,
                    IsStopped = true,
                    CurrentLane = l0,
                    UpcomingConnector = rightTurnConn
                };
                l0.RegisterVehicle(headRightTurn);
                vehicles.Add(headRightTurn);

                float p1SoloScore = computePhaseScore(j4b, 1);
                Assert.Greater(p1SoloScore, 0f);

                for (int i = 0; i < 3; i++)
                {
                    var behindStraight = new StubRoutedRoadVehicle
                    {
                        VehicleId = 851 + i,
                        DistanceAlongLane = len - (10.0f + i * 7.0f),
                        Speed = 0f,
                        WaitSeconds = 0f,
                        IsStopped = true,
                        CurrentLane = l0,
                        UpcomingConnector = straightConn
                    };
                    l0.RegisterVehicle(behindStraight);
                    vehicles.Add(behindStraight);
                }

                float p0BlockedScore = computePhaseScore(j4b, 0);
                float p1WithBlockedBehindScore = computePhaseScore(j4b, 1);

                Assert.AreEqual(0f, p0BlockedScore, 1e-4f, $"{controller.DisplayName}: head-blocked P0 must see 0 servable queue/demand on C_J4A_J4B_Fwd_L0.");
                Assert.Greater(
                    p1WithBlockedBehindScore,
                    p1SoloScore,
                    $"{controller.DisplayName}: P1 must receive head-blocker clearance priority when vehicles are queued behind the protected right-turner.");

                // Reset to P0 Green and step until transition: must gap-out right after minGreen (~5.25s), NOT hold 20s.
                j4b.ResetSignalState();
                float simTime = 0f;
                const float dt = 0.25f;
                for (int s = 0; s < 40 && j4b.CurrentAspect == SignalAspect.Green; s++)
                {
                    simTime += dt;
                    j4b.StepControl(dt, simTime, null);
                }

                Assert.AreEqual(SignalAspect.Amber, j4b.CurrentAspect, $"{controller.DisplayName}: head-blocked P0 must gap out into Amber after minGreen.");
                Assert.AreEqual(1, j4b.PendingPhaseIndex, $"{controller.DisplayName}: head-blocked P0 must switch to blocker phase P1 (EW_Right).");
                Assert.Less(simTime, 8.0f, $"{controller.DisplayName}: gap-out must occur near minGreen (~5.25s) instead of holding 20s.");
            }
            finally
            {
                l0.ClearVehicles();
                ResetIncomingDetectors(j4b.intersectionNode);
            }
        }

        [Test]
        public void NetworkedSmartController_TopologyAgnosticRoundaboutThrottle_SmoothSpillback_AndEvpPriority()
        {
            SignalController j4b = GetController("J4_B");
            var smart = new NetworkedSmartController();
            j4b.DrivenExternally = true;
            j4b.SetController(smart);
            j4b.ResetSignalState();
            ResetIncomingDetectors(j4b.intersectionNode);

            // 1. Topology-agnostic roundabout throttle: works for arbitrary roundabout nodeId (not just hardcoded RB_1)
            SetLaneTelemetry("C_J4B_JT2_Rev_L0", queue: 4, total: 4, occ: 0.4f, arrivalRate: 0.2f, timeSinceDet: 0f, maxWait: 5f);
            float baseP2Score = smart.ComputePhaseScore(j4b, 2, null);

            // Redirect roundabout throttling check via C_J4B_RB1 incoming -> Phase 2 serves C_J4B_RB1_Rev_L0 -> Phase 0 feeds C_J4B_RB1_Fwd_L0.
            SetLaneTelemetry("C_J4A_J4B_Fwd_L1", queue: 4, total: 4, occ: 0.35f, arrivalRate: 0.2f, timeSinceDet: 0f, maxWait: 5f);
            float baseP0Score = smart.ComputePhaseScore(j4b, 0, null);
            var rbThrottleMsg = new List<NeighborMessage>
            {
                new NeighborMessage
                {
                    senderNodeId = "RB_1",
                    targetNodeId = "J4_B",
                    messageType = NeighborMessageType.RoundaboutThrottle,
                    targetApproachOrLaneId = "C_J4B_RB1_Fwd_L0",
                    roundaboutThrottleFactor = 0.45f,
                    downstreamOccupancy = 0.85f
                }
            };
            float throttledP0Score = smart.ComputePhaseScore(j4b, 0, rbThrottleMsg);
            Assert.Less(throttledP0Score, baseP0Score, "RoundaboutThrottle message must attenuate phase feeding that roundabout.");
            Assert.GreaterOrEqual(baseP2Score, 0f);

            // 2. Smooth spillback damping ramp (0.65 -> 0.88) monotonically reduces downstream-congested phase score
            SetLaneTelemetry("C_J4B_J4C_Fwd_L0", queue: 4, total: 5, occ: 0.50f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            SetLaneTelemetry("C_J4B_J4C_Fwd_L1", queue: 4, total: 5, occ: 0.50f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float sClear = smart.ComputePhaseScore(j4b, 0, null);

            SetLaneTelemetry("C_J4B_J4C_Fwd_L0", queue: 7, total: 8, occ: 0.76f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            SetLaneTelemetry("C_J4B_J4C_Fwd_L1", queue: 7, total: 8, occ: 0.76f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float sMidRamp = smart.ComputePhaseScore(j4b, 0, null);

            SetLaneTelemetry("C_J4B_J4C_Fwd_L0", queue: 10, total: 11, occ: 0.92f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            SetLaneTelemetry("C_J4B_J4C_Fwd_L1", queue: 10, total: 11, occ: 0.92f, arrivalRate: 0f, timeSinceDet: 0f, maxWait: 0f);
            float sBlocked = smart.ComputePhaseScore(j4b, 0, null);

            Assert.Greater(sClear, sMidRamp, "Smooth spillback ramp at 0.76 occupancy must attenuate score relative to 0.50.");
            Assert.Greater(sMidRamp, sBlocked, "Smooth spillback ramp at 0.92 occupancy must attenuate further than 0.76.");

            // 3. Ambulance EVP priority triggers immediate switch after EmergencySafetyMinGreenSeconds (4.0s)
            ResetIncomingDetectors(j4b.intersectionNode);
            j4b.ResetSignalState();
            AdvanceElapsedPastMinGreen(j4b, 4.1f);
            SetLaneTelemetry("C_J4A_J4B_Fwd_L0", queue: 3, total: 3, occ: 0.3f, arrivalRate: 0.4f, timeSinceDet: 0f, maxWait: 2f);
            LaneSegment evpLane = _graph.GetLane("C_J4B_JT2_Rev_L0");
            evpLane.loopDetector.SetOverrideTelemetry(new DetectorTelemetry
            {
                laneId = "C_J4B_JT2_Rev_L0",
                queueCount = 1,
                totalVehicleCount = 1,
                occupancy = 0.2f,
                hasEmergencyVehicle = true,
                maxWaitSeconds = 1f
            });
            ControllerDecision evpDecision = smart.Evaluate(j4b, 0.05f, null);
            Assert.IsTrue(evpDecision.shouldSwitch, "Emergency vehicle on competing Phase 2 after 4.0s must trigger EVP switch.");
            Assert.AreEqual(2, evpDecision.nextPhaseIndex);
            ResetIncomingDetectors(j4b.intersectionNode);
        }

        private static void ResetIncomingDetectors(IntersectionNode node)
        {
            if (node == null || node.incomingLanes == null)
            {
                return;
            }

            for (int i = 0; i < node.incomingLanes.Count; i++)
            {
                LaneSegment lane = node.incomingLanes[i];
                if (lane != null && lane.loopDetector != null)
                {
                    lane.loopDetector.ResetDetector();
                }
            }
        }

        private static JunctionConnector FindPhaseConnector(SignalPhase phase, LaneSegment incomingLane, TurnType turnType)
        {
            if (phase == null || phase.allowedConnectors == null)
            {
                return null;
            }

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                JunctionConnector c = phase.allowedConnectors[i];
                if (c != null && c.incomingLane == incomingLane && c.turnType == turnType)
                {
                    return c;
                }
            }

            return null;
        }

        private SignalController GetController(string nodeId)
        {
            IntersectionNode node = _graph.GetIntersection(nodeId);
            Assert.IsNotNull(node, $"Missing intersection '{nodeId}'.");
            SignalController sc = node.GetComponent<SignalController>();
            Assert.IsNotNull(sc, $"Missing SignalController on '{nodeId}'.");
            return sc;
        }

        private void SetLaneTelemetry(
            string laneId,
            int queue,
            int total,
            float occ,
            float arrivalRate,
            float timeSinceDet,
            float maxWait)
        {
            LaneSegment lane = _graph.GetLane(laneId);
            Assert.IsNotNull(lane, $"Missing lane '{laneId}'.");
            Assert.IsNotNull(lane.loopDetector, $"Missing LoopDetector on '{laneId}'.");
            lane.loopDetector.SetOverrideTelemetry(new DetectorTelemetry
            {
                laneId = laneId,
                queueCount = queue,
                totalVehicleCount = total,
                occupancy = occ,
                arrivalRateVehPerSec = arrivalRate,
                timeSinceLastDetection = timeSinceDet,
                maxWaitSeconds = maxWait,
                cumulativeWaitSeconds = maxWait * queue,
                platoonCount = 0,
                platoonEtaSeconds = 999f
            });
        }

        private void SetPhaseZeroTelemetry(int queue, int total, float occ, float arrivalRate, float timeSinceDet, float maxWait)
        {
            string[] p0Lanes = { "C_W_J4A_Fwd_L0", "C_W_J4A_Fwd_L1", "C_J4A_J4B_Rev_L0", "C_J4A_J4B_Rev_L1" };
            for (int i = 0; i < p0Lanes.Length; i++)
            {
                SetLaneTelemetry(p0Lanes[i], queue, total, occ, arrivalRate, timeSinceDet, maxWait);
            }
        }

        private static void AdvanceElapsedPastMinGreen(SignalController sc, float targetElapsed)
        {
            const float dt = 0.1f;
            int safety = 0;
            while (sc.PhaseElapsed < targetElapsed && safety < 200)
            {
                sc.StepControl(dt, (safety + 1) * dt, null);
                safety++;
            }

            Assert.AreEqual(SignalAspect.Green, sc.CurrentAspect, "Expected controller to hold Green while advancing past minGreen.");
            Assert.GreaterOrEqual(sc.PhaseElapsed, targetElapsed - 1e-3f);
        }

        private static void StepUntilNextPhaseGreen(
            SignalController sc,
            float dt,
            ref float simTime,
            IReadOnlyList<NeighborMessage> msgs,
            out float greenDuration)
        {
            int startPhase = sc.ActivePhaseIndex;
            greenDuration = 0f;

            for (int step = 0; step < 1000; step++)
            {
                if (sc.CurrentAspect == SignalAspect.Green && sc.ActivePhaseIndex == startPhase)
                {
                    greenDuration += dt;
                }

                simTime += dt;
                sc.StepControl(dt, simTime, msgs);

                if (sc.CurrentAspect == SignalAspect.Green && sc.ActivePhaseIndex != startPhase)
                {
                    return;
                }
            }

            Assert.Fail($"Controller '{sc.intersectionNode.nodeId}' failed to transition from phase {startPhase}.");
        }

        private static void StepUntilSpecificPhaseGreen(SignalController sc, int targetPhase, float dt, ref float simTime)
        {
            for (int step = 0; step < 2000; step++)
            {
                if (sc.ActivePhaseIndex == targetPhase && sc.CurrentAspect == SignalAspect.Green)
                {
                    return;
                }

                simTime += dt;
                sc.StepControl(dt, simTime, null);
            }

            Assert.Fail($"Controller '{sc.intersectionNode.nodeId}' never reached phase {targetPhase} Green.");
        }
    }
}
