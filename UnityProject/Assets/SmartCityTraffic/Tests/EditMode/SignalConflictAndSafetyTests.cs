using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.Tests.EditMode
{
    [TestFixture]
    public class SignalConflictAndSafetyTests
    {
        private GameObject _root;
        private RoadGraph _graph;
        private List<SignalController> _controllers;

        private sealed class StubTrafficController : ITrafficController
        {
            public bool RequestSwitch { get; set; }
            public int TargetNextPhase { get; set; } = -1;

            public ControlMode Mode => ControlMode.FixedTime;
            public string DisplayName => "StubController";

            public void Initialize(SignalController controller) { }

            public ControllerDecision Evaluate(SignalController controller, float dt, IReadOnlyList<NeighborMessage> incomingMessages)
            {
                int next = TargetNextPhase >= 0
                    ? TargetNextPhase
                    : (controller.ActivePhaseIndex + 1) % controller.phases.Count;

                return new ControllerDecision
                {
                    shouldSwitch = RequestSwitch,
                    nextPhaseIndex = next,
                    reason = RequestSwitch ? "StubSwitch" : "StubHold",
                    activePhaseScore = 1.0f,
                    isExtending = !RequestSwitch,
                    targetOrRemainingSeconds = 1.0f
                };
            }

            public IReadOnlyList<NeighborMessage> ProduceOutgoingMessages(SignalController controller, float simTime)
            {
                return null;
            }

            public void ResetControllerState() { }
        }

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("TestSignalsCity");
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
                Object.DestroyImmediate(_root);
                _root = null;
                _graph = null;
                _controllers = null;
            }
        }

        [Test]
        public void AllFiveSignalizedJunctions_HaveConflictFreePhases_AndRB1IsUnsignalized()
        {
            Assert.AreEqual(5, _controllers.Count, "Expected exactly 5 SignalControllers (J4_A, J4_B, J4_C, JT_1, JT_2).");

            HashSet<string> controllerNodeIds = new HashSet<string>();
            for (int i = 0; i < _controllers.Count; i++)
            {
                SignalController sc = _controllers[i];
                Assert.IsNotNull(sc);
                Assert.IsNotNull(sc.intersectionNode);
                controllerNodeIds.Add(sc.intersectionNode.nodeId);

                Assert.GreaterOrEqual(sc.phases.Count, 2, $"Junction '{sc.intersectionNode.nodeId}' must have at least 2 phases.");

                for (int p = 0; p < sc.phases.Count; p++)
                {
                    SignalPhase phase = sc.phases[p];
                    Assert.Greater(phase.allowedConnectors.Count, 0, $"Phase '{phase.phaseId}' must allow >= 1 connector.");
                    bool ok = ConflictMatrix.ValidatePhaseConflictFree(phase, out string details);
                    Assert.IsTrue(ok, details);
                }
            }

            Assert.IsTrue(controllerNodeIds.Contains("J4_A"));
            Assert.IsTrue(controllerNodeIds.Contains("J4_B"));
            Assert.IsTrue(controllerNodeIds.Contains("J4_C"));
            Assert.IsTrue(controllerNodeIds.Contains("JT_1"));
            Assert.IsTrue(controllerNodeIds.Contains("JT_2"));

            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            Assert.IsNotNull(rb1);
            Assert.IsFalse(rb1.isSignalized);
            Assert.IsNull(rb1.GetComponent<SignalController>(), "RB_1 must remain unsignalized.");
        }

        [Test]
        public void ConflictMatrix_DistinguishesDivergingFromCrossingAndMerging()
        {
            // Diverging from same incoming lane: JT_1 W->E and JT_1 W->S share Seg_Feeder_NW_L0.
            JunctionConnector jt1WE = _graph.GetConnector("JT_1__Seg_Feeder_NW_L0__TO__C_JT1_RB1_Fwd_L0");
            JunctionConnector jt1WS = _graph.GetConnector("JT_1__Seg_Feeder_NW_L0__TO__C_JT1_J4A_Fwd_L0");
            Assert.IsNotNull(jt1WE);
            Assert.IsNotNull(jt1WS);
            Assert.IsFalse(
                ConflictMatrix.DoConnectorsConflict(jt1WE, jt1WS),
                "Shared-origin diverging connectors must not conflict.");

            // Diverging 1->2 fan-out from same incoming lane: JT_2 N->E (lane 0 & lane 1).
            JunctionConnector jt2NE0 = _graph.GetConnector("JT_2__C_J4B_JT2_Fwd_L0__TO__Seg_Loop_SE_L0");
            JunctionConnector jt2NE1 = _graph.GetConnector("JT_2__C_J4B_JT2_Fwd_L0__TO__Seg_Loop_SE_L1");
            Assert.IsNotNull(jt2NE0);
            Assert.IsNotNull(jt2NE1);
            Assert.IsFalse(
                ConflictMatrix.DoConnectorsConflict(jt2NE0, jt2NE1),
                "Shared-origin 1->2 fan-out connectors must not conflict.");

            // Crossing connectors: J4_A W->E vs J4_A N->S.
            JunctionConnector j4aWE = _graph.GetConnector("J4_A__C_W_J4A_Fwd_L0__TO__C_J4A_J4B_Fwd_L0");
            JunctionConnector j4aNS = _graph.GetConnector("J4_A__C_JT1_J4A_Fwd_L0__TO__Seg_Bypass_SW_L0");
            Assert.IsNotNull(j4aWE);
            Assert.IsNotNull(j4aNS);
            Assert.IsTrue(
                ConflictMatrix.DoConnectorsConflict(j4aWE, j4aNS),
                "Crossing movements W->E and N->S at J4_A must conflict.");

            // Merging connectors into same outgoing lane: J4_A W->E[0] and J4_A N->E[0] both enter C_J4A_J4B_Fwd_L0.
            JunctionConnector j4aNE = _graph.GetConnector("J4_A__C_JT1_J4A_Fwd_L0__TO__C_J4A_J4B_Fwd_L0");
            Assert.IsNotNull(j4aNE);
            Assert.IsTrue(
                ConflictMatrix.DoConnectorsConflict(j4aWE, j4aNE),
                "Merging connectors sharing outgoingLane must conflict.");
        }

        [Test]
        public void StepControl_EnforcesMinGreen_Amber_AllRed_AndMaxGreen_WithoutConflictingGreens()
        {
            const float dt = 0.02f;
            SignalController j4a = _graph.GetIntersection("J4_A").GetComponent<SignalController>();
            Assert.IsNotNull(j4a);
            j4a.DrivenExternally = true;

            var stub = new StubTrafficController { RequestSwitch = true };
            j4a.SetController(stub);
            j4a.ResetSignalState();

            // 1. MinGreen enforcement (5.0 s): even with continuous switch request, must remain Green for < 5.0 s.
            float simTime = 0f;
            int minGreenSteps = Mathf.RoundToInt(4.90f / dt);
            for (int s = 0; s < minGreenSteps; s++)
            {
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
                Assert.AreEqual(SignalAspect.Green, j4a.CurrentAspect, $"Must stay Green before minGreen at t={simTime:F2}s.");
                Assert.AreEqual(0, j4a.ActivePhaseIndex);
                AssertNoConflictingConnectorsGreenOrAmber(j4a);
            }

            // Cross 5.0 s -> must enter Amber (2.5 s).
            for (int s = 0; s < 10 && j4a.CurrentAspect == SignalAspect.Green; s++)
            {
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
            }
            Assert.AreEqual(SignalAspect.Amber, j4a.CurrentAspect, "Must transition from Green to Amber once minGreen elapses.");

            // 2. Amber enforcement (2.5 s).
            float amberTime = dt;
            while (j4a.CurrentAspect == SignalAspect.Amber && amberTime < 4.0f)
            {
                AssertNoConflictingConnectorsGreenOrAmber(j4a);
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
                if (j4a.CurrentAspect == SignalAspect.Amber)
                {
                    amberTime += dt;
                }
            }
            Assert.AreEqual(2.5f, amberTime, 0.05f, "Amber duration must be 2.5 s.");
            Assert.AreEqual(SignalAspect.Red, j4a.CurrentAspect, "Amber must transition into All-Red clearance.");

            // 3. All-Red enforcement (1.2 s) where every signalized connector is Red.
            float allRedTime = dt;
            while (j4a.CurrentAspect == SignalAspect.Red && allRedTime < 3.0f)
            {
                AssertAllSignalizedConnectorsRed(j4a);
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
                if (j4a.CurrentAspect == SignalAspect.Red)
                {
                    allRedTime += dt;
                }
            }
            Assert.AreEqual(1.2f, allRedTime, 0.05f, "All-Red duration must be 1.2 s.");
            Assert.AreEqual(SignalAspect.Green, j4a.CurrentAspect, "All-Red must transition to nextPhase.Green.");
            Assert.AreEqual(1, j4a.ActivePhaseIndex, "ActivePhaseIndex must advance to Phase 1 after All-Red.");

            // 4. MaxGreen enforcement (28.0 s): even when controller never requests a switch, must force switch at 28.0 s.
            stub.RequestSwitch = false;
            int stepsBeforeMax = Mathf.RoundToInt(27.90f / dt);
            for (int s = 0; s < stepsBeforeMax; s++)
            {
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
                Assert.AreEqual(SignalAspect.Green, j4a.CurrentAspect, $"Must hold Green before maxGreen at step {s}.");
                Assert.AreEqual(1, j4a.ActivePhaseIndex);
                AssertNoConflictingConnectorsGreenOrAmber(j4a);
            }

            for (int s = 0; s < 15 && j4a.CurrentAspect == SignalAspect.Green; s++)
            {
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
            }
            Assert.AreEqual(SignalAspect.Amber, j4a.CurrentAspect, "MaxGreen (28.0 s) must force transition from Green to Amber.");
        }

        [Test]
        public void FallbackStepping_AllFiveJunctions_NeverActivateConflictingConnectorsSimultaneously()
        {
            const float dt = 0.05f;
            for (int i = 0; i < _controllers.Count; i++)
            {
                _controllers[i].DrivenExternally = true;
                _controllers[i].ResetSignalState();
            }

            // Step 45 seconds across all 5 signalized junctions to cover multiple full cycles.
            int totalSteps = Mathf.RoundToInt(45.0f / dt);
            for (int step = 0; step < totalSteps; step++)
            {
                float simTime = (step + 1) * dt;
                for (int i = 0; i < _controllers.Count; i++)
                {
                    SignalController sc = _controllers[i];
                    sc.StepControl(dt, simTime, null);
                    AssertNoConflictingConnectorsGreenOrAmber(sc);
                }
            }
        }

        private static void AssertNoConflictingConnectorsGreenOrAmber(SignalController sc)
        {
            List<JunctionConnector> connectors = sc.intersectionNode.connectors;
            for (int i = 0; i < connectors.Count; i++)
            {
                JunctionConnector a = connectors[i];
                if (a == null || !a.isSignalized || a.EffectiveAspect == SignalAspect.Red)
                {
                    continue;
                }

                for (int j = i + 1; j < connectors.Count; j++)
                {
                    JunctionConnector b = connectors[j];
                    if (b == null || !b.isSignalized || b.EffectiveAspect == SignalAspect.Red)
                    {
                        continue;
                    }

                    Assert.IsFalse(
                        ConflictMatrix.DoConnectorsConflict(a, b),
                        $"Junction '{sc.intersectionNode.nodeId}' activated conflicting connectors '{a.connectorId}' ({a.EffectiveAspect}) and '{b.connectorId}' ({b.EffectiveAspect}).");
                }
            }
        }

        private static void AssertAllSignalizedConnectorsRed(SignalController sc)
        {
            List<JunctionConnector> connectors = sc.intersectionNode.connectors;
            for (int i = 0; i < connectors.Count; i++)
            {
                JunctionConnector c = connectors[i];
                if (c != null && c.isSignalized)
                {
                    Assert.AreEqual(
                        SignalAspect.Red,
                        c.EffectiveAspect,
                        $"During All-Red at '{sc.intersectionNode.nodeId}', connector '{c.connectorId}' must be Red.");
                }
            }
        }
    }
}
