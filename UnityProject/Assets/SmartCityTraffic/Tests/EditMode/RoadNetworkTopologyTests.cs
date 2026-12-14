using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Tests.EditMode
{
    [TestFixture]
    public class RoadNetworkTopologyTests
    {
        private GameObject _root;
        private RoadGraph _graph;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("TestCityTopology");
            _graph = CityTopologyBuilder.BuildInto(_root.transform);
            Assert.IsNotNull(_graph, "CityTopologyBuilder.BuildInto must return a valid RoadGraph.");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null)
            {
                Object.DestroyImmediate(_root);
                _root = null;
                _graph = null;
            }
        }

        [Test]
        public void AllSixJunctions_ExistWithExpectedTypesAndCenters()
        {
            Assert.AreEqual(6, _graph.intersections.Count, "City must contain exactly 6 junctions.");

            AssertJunction("J4_A", IntersectionType.FourWay, true, new Vector3(-76f, 0f, -18f), 12.5f);
            AssertJunction("J4_B", IntersectionType.FourWay, true, new Vector3(-6f, 0f, -8f), 12.5f);
            AssertJunction("J4_C", IntersectionType.FourWay, true, new Vector3(74f, 0f, -20f), 12.5f);
            AssertJunction("JT_1", IntersectionType.TJunction, true, new Vector3(-64f, 0f, 44f), 10.5f);
            AssertJunction("JT_2", IntersectionType.TJunction, true, new Vector3(6f, 0f, -68f), 10.5f);
            AssertJunction("RB_1", IntersectionType.Roundabout, false, new Vector3(20f, 0f, 48f), 17.5f);
        }

        [Test]
        public void J4B_HasAngledNonOrthogonalApproachGeometry()
        {
            IntersectionNode j4b = _graph.GetIntersection("J4_B");
            Assert.IsNotNull(j4b);

            // Verify chord angles match SPEC 4.2 angled layout:
            // W (+8.2 deg), E (-8.5 deg), N (+65.1 deg), S (-78.7 deg)
            AssertCorridorChordAngle("C_J4A_J4B", 8.13f, 1.0f);
            AssertCorridorChordAngle("C_J4B_J4C", -8.53f, 1.0f);
            AssertCorridorChordAngle("C_J4B_RB1", 65.10f, 1.0f);
            AssertCorridorChordAngle("C_J4B_JT2", -78.69f, 1.0f);

            // Verify incoming/outgoing lane tangents at J4_B are tilted (not axis-aligned multiples of 90 deg).
            Assert.AreEqual(6, j4b.incomingLanes.Count, "J4_B must have 6 incoming lanes (2 W, 2 E, 1 N, 1 S).");
            for (int i = 0; i < j4b.incomingLanes.Count; i++)
            {
                LaneSegment lane = j4b.incomingLanes[i];
                Vector3 t = lane.EndTangent;
                float angleDeg = Mathf.Atan2(t.z, t.x) * Mathf.Rad2Deg;
                float distToAxis = DistanceToNearestMultipleOf90(angleDeg);
                Assert.GreaterOrEqual(
                    distToAxis,
                    3.0f,
                    $"Incoming lane '{lane.laneId}' into J4_B should be angled away from orthogonal axes (angle={angleDeg:F2} deg).");
            }
        }

        [Test]
        public void AllFourBoundaryGates_ExistWithExpectedRolesAndConnections()
        {
            Assert.AreEqual(4, _graph.gates.Count, "City must contain exactly 4 boundary gates.");

            AssertGate("Gate_W", new Vector3(-146f, 0f, -22f), true, true, "J4_A", 2, 2);
            AssertGate("Gate_E", new Vector3(146f, 0f, -22f), true, true, "J4_C", 2, 2);
            AssertGate("Gate_NW", new Vector3(-140f, 0f, 48f), true, false, "JT_1", 1, 0);
            AssertGate("Gate_N", new Vector3(20f, 0f, 96f), true, true, "RB_1", 1, 1);
        }

        [Test]
        public void AllFourOneWays_ExistWithCorrectDirectionAndLaneCounts()
        {
            AssertOneWayCorridor("Seg_Bypass_SW", "J4_A", "JT_2", 2, 7.0f);
            AssertOneWayCorridor("Seg_Loop_SE", "JT_2", "J4_C", 2, 7.0f);
            AssertOneWayCorridor("Seg_Feeder_NW", "Gate_NW", "JT_1", 1, 4.2f);
            AssertOneWayCorridor("Seg_Relief_NE", "RB_1", "J4_C", 1, 4.2f);
        }

        [Test]
        public void RB1_HasFourCwArcsAtRadius14MetersAndClosedRingConnectors()
        {
            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            Assert.IsNotNull(rb1);
            Assert.IsNotNull(rb1.roundaboutRing);
            Assert.IsTrue(rb1.roundaboutRing.isClockwise, "RB_1 must use Indian LHT clockwise circulation.");
            Assert.AreEqual(14.0f, rb1.roundaboutRing.ringRadius, 0.01f);

            List<LaneSegment> arcs = rb1.roundaboutRing.circulatingArcs;
            Assert.AreEqual(4, arcs.Count, "RB_1 must have 4 clockwise circulating arcs.");

            string[] expectedIds = { "RB1_Arc_N_SE", "RB1_Arc_SE_SW", "RB1_Arc_SW_W", "RB1_Arc_W_N" };
            for (int i = 0; i < expectedIds.Length; i++)
            {
                LaneSegment arc = arcs[i];
                Assert.IsNotNull(arc);
                Assert.AreEqual(expectedIds[i], arc.laneId);
                Assert.IsTrue(arc.isRoundaboutArc);
                Assert.IsTrue(arc.isOneWay);

                IReadOnlyList<Vector3> pts = arc.SampledPoints;
                Assert.GreaterOrEqual(pts.Count, 4);

                for (int p = 0; p < pts.Count; p++)
                {
                    Vector2 delta = new Vector2(pts[p].x - rb1.centerPosition.x, pts[p].z - rb1.centerPosition.z);
                    Assert.AreEqual(14.0f, delta.magnitude, 0.05f, $"Arc '{arc.laneId}' point {p} must lie on r = 14.0 m.");

                    if (p > 0)
                    {
                        Vector2 prev = new Vector2(pts[p - 1].x - rb1.centerPosition.x, pts[p - 1].z - rb1.centerPosition.z);
                        float cross = prev.x * delta.y - prev.y * delta.x;
                        Assert.Less(cross, 0f, $"Arc '{arc.laneId}' must progress clockwise around RB_1.");
                    }
                }

                // Each arc must connect forward to the next CW arc and to an exit road.
                LaneSegment expectedNextArc = arcs[(i + 1) % arcs.Count];
                bool hasContinue = false;
                bool hasExit = false;
                for (int cIdx = 0; cIdx < arc.outgoingConnectors.Count; cIdx++)
                {
                    JunctionConnector c = arc.outgoingConnectors[cIdx];
                    Assert.IsTrue(c.isRoundaboutConnector);
                    Assert.IsFalse(c.isSignalized);
                    if (c.outgoingLane == expectedNextArc)
                    {
                        hasContinue = true;
                    }
                    else if (c.isRoundaboutExit)
                    {
                        hasExit = true;
                    }
                }

                Assert.IsTrue(hasContinue, $"Arc '{arc.laneId}' must continue clockwise to '{expectedNextArc.laneId}'.");
                Assert.IsTrue(hasExit, $"Arc '{arc.laneId}' must have an exit connector.");
            }
        }

        [Test]
        public void ZeroDeadEnds_OnAllNonSinkLanes()
        {
            Assert.Greater(_graph.lanes.Count, 0);

            for (int i = 0; i < _graph.lanes.Count; i++)
            {
                LaneSegment lane = _graph.lanes[i];
                Assert.IsNotNull(lane);
                if (lane.isSinkLane)
                {
                    Assert.AreEqual(0, lane.outgoingConnectors.Count, $"Sink lane '{lane.laneId}' must not have outgoing connectors.");
                }
                else
                {
                    Assert.GreaterOrEqual(
                        lane.outgoingConnectors.Count,
                        1,
                        $"Non-sink lane '{lane.laneId}' has a dead end (0 outgoing connectors).");
                }
            }
        }

        [Test]
        public void EverySpawnerGate_ReachesAtLeastTwoDistinctSinks()
        {
            for (int gIdx = 0; gIdx < _graph.gates.Count; gIdx++)
            {
                BoundaryGate gate = _graph.gates[gIdx];
                if (!gate.isSpawner)
                {
                    continue;
                }

                HashSet<string> reachedSinkGates = new HashSet<string>();
                for (int lIdx = 0; lIdx < gate.outgoingSpawnerLanes.Count; lIdx++)
                {
                    LaneSegment startLane = gate.outgoingSpawnerLanes[lIdx];
                    HashSet<string> laneSinks = CollectReachableSinkGates(startLane);
                    Assert.GreaterOrEqual(
                        laneSinks.Count,
                        2,
                        $"Spawner lane '{startLane.laneId}' from '{gate.gateId}' must reach at least 2 distinct sinks.");
                    foreach (string s in laneSinks)
                    {
                        reachedSinkGates.Add(s);
                    }
                }

                Assert.GreaterOrEqual(
                    reachedSinkGates.Count,
                    2,
                    $"Spawner gate '{gate.gateId}' must reach at least 2 distinct exit sinks.");
            }
        }

        [Test]
        public void TurnAndOneWayLegality_NoUTurnsNoReverseEntryAndFanOutVerified()
        {
            for (int i = 0; i < _graph.connectors.Count; i++)
            {
                JunctionConnector c = _graph.connectors[i];
                Assert.IsNotNull(c.incomingLane);
                Assert.IsNotNull(c.outgoingLane);
                Assert.IsNotNull(c.intersectionNode);

                // Strict turn type set {Straight, Left, Right} and no 180-deg U-turn geometry.
                Assert.IsTrue(
                    c.turnType == TurnType.Straight || c.turnType == TurnType.Left || c.turnType == TurnType.Right,
                    $"Connector '{c.connectorId}' has invalid turn type.");

                Vector2 inTan = new Vector2(c.incomingLane.EndTangent.x, c.incomingLane.EndTangent.z).normalized;
                Vector2 outTan = new Vector2(c.outgoingLane.StartTangent.x, c.outgoingLane.StartTangent.z).normalized;
                float dirDot = Vector2.Dot(inTan, outTan);
                Assert.Greater(
                    dirDot,
                    -0.85f,
                    $"Connector '{c.connectorId}' appears to make an illegal U-turn (dot={dirDot:F2}).");

                // One-way flow legality.
                if (c.outgoingLane.isOneWay && !c.outgoingLane.isRoundaboutArc)
                {
                    Assert.AreEqual(
                        c.intersectionNode.nodeId,
                        c.outgoingLane.fromNodeId,
                        $"Connector '{c.connectorId}' enters one-way '{c.outgoingLane.laneId}' against its flow direction.");
                }

                if (c.incomingLane.isOneWay && !c.incomingLane.isRoundaboutArc)
                {
                    Assert.AreEqual(
                        c.intersectionNode.nodeId,
                        c.incomingLane.toNodeId,
                        $"Connector '{c.connectorId}' exits one-way '{c.incomingLane.laneId}' at the wrong end.");
                }

                // 2-lane->2-lane Straight must map lane-to-lane (0->0, 1->1).
                if (c.turnType == TurnType.Straight &&
                    c.incomingLane.laneCountInDirection == 2 &&
                    c.outgoingLane.laneCountInDirection == 2)
                {
                    Assert.AreEqual(
                        c.incomingLane.laneIndex,
                        c.outgoingLane.laneIndex,
                        $"2-lane Straight connector '{c.connectorId}' must preserve lane index.");
                }
            }

            // Verify 1-lane -> 2-lane fan-out on JT_2 N->E (C_J4B_JT2_Fwd_L0 -> Seg_Loop_SE_L0 and Seg_Loop_SE_L1).
            IntersectionNode jt2 = _graph.GetIntersection("JT_2");
            LaneSegment jt2NorthIn = _graph.GetLane("C_J4B_JT2_Fwd_L0");
            Assert.IsNotNull(jt2);
            Assert.IsNotNull(jt2NorthIn);

            List<JunctionConnector> jt2NorthOut = new List<JunctionConnector>();
            jt2.GetConnectorsFrom(jt2NorthIn, jt2NorthOut);
            Assert.AreEqual(2, jt2NorthOut.Count, "JT_2 N->E 1-lane approach must fan out to both lanes of Seg_Loop_SE.");

            HashSet<string> targetLanes = new HashSet<string>();
            for (int i = 0; i < jt2NorthOut.Count; i++)
            {
                Assert.AreEqual(TurnType.Left, jt2NorthOut[i].turnType);
                targetLanes.Add(jt2NorthOut[i].outgoingLane.laneId);
            }

            Assert.IsTrue(targetLanes.Contains("Seg_Loop_SE_L0"));
            Assert.IsTrue(targetLanes.Contains("Seg_Loop_SE_L1"));
        }

        private void AssertJunction(string id, IntersectionType expectedType, bool expectedSignalized, Vector3 expectedPos, float expectedClearance)
        {
            IntersectionNode node = _graph.GetIntersection(id);
            Assert.IsNotNull(node, $"Missing junction '{id}'.");
            Assert.AreEqual(expectedType, node.intersectionType, $"Wrong type for '{id}'.");
            Assert.AreEqual(expectedSignalized, node.isSignalized, $"Wrong isSignalized for '{id}'.");
            Assert.LessOrEqual(Vector3.Distance(expectedPos, node.centerPosition), 0.01f, $"Wrong center for '{id}'.");
            Assert.AreEqual(expectedClearance, node.clearanceRadius, 0.01f, $"Wrong clearance for '{id}'.");
        }

        private void AssertGate(string id, Vector3 expectedPos, bool expectedSpawner, bool expectedSink, string expectedConnectedNode, int expectedOutCount, int expectedInCount)
        {
            BoundaryGate gate = _graph.GetGate(id);
            Assert.IsNotNull(gate, $"Missing gate '{id}'.");
            Assert.LessOrEqual(Vector3.Distance(expectedPos, gate.centerPosition), 0.01f, $"Wrong center for '{id}'.");
            Assert.AreEqual(expectedSpawner, gate.isSpawner, $"Wrong isSpawner for '{id}'.");
            Assert.AreEqual(expectedSink, gate.isSink, $"Wrong isSink for '{id}'.");
            Assert.AreEqual(expectedConnectedNode, gate.connectedNodeId, $"Wrong connectedNodeId for '{id}'.");
            Assert.AreEqual(expectedOutCount, gate.outgoingSpawnerLanes.Count, $"Wrong spawner lane count for '{id}'.");
            Assert.AreEqual(expectedInCount, gate.incomingSinkLanes.Count, $"Wrong sink lane count for '{id}'.");
        }

        private void AssertOneWayCorridor(string id, string expectedFrom, string expectedTo, int expectedLanes, float expectedRoadWidth)
        {
            CorridorSegmentData cor = _graph.GetCorridor(id);
            Assert.IsNotNull(cor, $"Missing one-way corridor '{id}'.");
            Assert.IsTrue(cor.isOneWay, $"Corridor '{id}' must be one-way.");
            Assert.AreEqual(expectedFrom, cor.fromNodeId, $"Wrong fromNodeId on '{id}'.");
            Assert.AreEqual(expectedTo, cor.toNodeId, $"Wrong toNodeId on '{id}'.");
            Assert.AreEqual(expectedLanes, cor.forwardLanes.Count, $"Wrong forward lane count on '{id}'.");
            Assert.AreEqual(0, cor.reverseLanes.Count, $"One-way corridor '{id}' must have 0 reverse lanes.");
            Assert.AreEqual(expectedRoadWidth, cor.roadWidth, 0.01f, $"Wrong road width on '{id}'.");
        }

        private void AssertCorridorChordAngle(string corridorId, float expectedDeg, float toleranceDeg)
        {
            CorridorSegmentData cor = _graph.GetCorridor(corridorId);
            Assert.IsNotNull(cor);
            Vector3 first = cor.controlPoints[0];
            Vector3 last = cor.controlPoints[cor.controlPoints.Length - 1];
            float actualDeg = Mathf.Atan2(last.z - first.z, last.x - first.x) * Mathf.Rad2Deg;
            float delta = Mathf.Abs(Mathf.DeltaAngle(expectedDeg, actualDeg));
            Assert.LessOrEqual(delta, toleranceDeg, $"Corridor '{corridorId}' chord angle {actualDeg:F2} deg differs from {expectedDeg:F2} deg.");
        }

        private static float DistanceToNearestMultipleOf90(float angleDeg)
        {
            float mod = Mathf.Repeat(angleDeg, 90f);
            return Mathf.Min(mod, 90f - mod);
        }

        [Test]
        public void BengaluruCBD_LoadsValidLhtGraph_WithSignalsParksAndClockwiseRoundabout()
        {
            var go = new GameObject("TestBengaluruCBD");
            try
            {
                RoadGraph blr = CityTopologyBuilder.BuildInto(go.transform, CityTopologyMode.BengaluruCBD);
                Assert.IsNotNull(blr);
                Assert.AreEqual(CityTopologyMode.BengaluruCBD, blr.topologyMode);
                Assert.IsTrue(blr.isLeftHandTraffic, "Bengaluru CBD must use Indian LHT.");
                Assert.Greater(blr.intersections.Count, 50);
                Assert.Greater(blr.corridors.Count, 300);
                Assert.GreaterOrEqual(blr.parks.Count, 1, "Expected Cubbon Park polygon in BengaluruCBD graph.");

                string[] landmarks = { "N_6", "N_90", "N_74", "N_9", "N_60", "N_59" };
                for (int i = 0; i < landmarks.Length; i++)
                {
                    IntersectionNode lm = blr.GetIntersection(landmarks[i]);
                    Assert.IsNotNull(lm, $"Expected Bengaluru landmark node '{landmarks[i]}'.");
                }

                List<SmartCityTraffic.Signals.SignalController> controllers =
                    SmartCityTraffic.Signals.JunctionPhaseBuilder.BuildAllSignalControllers(blr);
                Assert.GreaterOrEqual(controllers.Count, 20);
                for (int i = 0; i < controllers.Count; i++)
                {
                    SmartCityTraffic.Signals.SignalController sc = controllers[i];
                    for (int p = 0; p < sc.phases.Count; p++)
                    {
                        Assert.IsTrue(
                            SmartCityTraffic.Signals.ConflictMatrix.ValidatePhaseConflictFree(sc.phases[p], out string err),
                            $"Bengaluru junction '{sc.intersectionNode.nodeId}' phase {p} failed conflict check: {err}");
                    }
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private HashSet<string> CollectReachableSinkGates(LaneSegment startLane)
        {
            HashSet<string> sinkGates = new HashSet<string>();
            HashSet<LaneSegment> visited = new HashSet<LaneSegment>();
            Queue<LaneSegment> queue = new Queue<LaneSegment>();

            visited.Add(startLane);
            queue.Enqueue(startLane);

            while (queue.Count > 0)
            {
                LaneSegment cur = queue.Dequeue();
                if (cur.isSinkLane)
                {
                    sinkGates.Add(cur.toNodeId);
                    continue;
                }

                for (int i = 0; i < cur.outgoingConnectors.Count; i++)
                {
                    LaneSegment next = cur.outgoingConnectors[i].outgoingLane;
                    if (next != null && visited.Add(next))
                    {
                        queue.Enqueue(next);
                    }
                }
            }

            return sinkGates;
        }
    }
}
