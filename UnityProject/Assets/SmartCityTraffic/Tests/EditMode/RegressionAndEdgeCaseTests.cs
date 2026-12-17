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
    public class RegressionAndEdgeCaseTests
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

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("TestRegressionCity");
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
        public void RoundaboutRing_DetectsVehiclesOnContinuationConnector_InCountOccupancyAndEntryGap()
        {
            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            Assert.IsNotNull(rb1);
            RoundaboutRing ring = rb1.roundaboutRing;
            Assert.IsNotNull(ring);
            Assert.AreEqual(0, ring.GetCirculatingVehicleCount());
            Assert.AreEqual(0f, ring.GetCirculatingOccupancy(), 1e-5f);

            // Pick a circulating continuation connector (between two circulating arcs).
            JunctionConnector contConn = null;
            for (int i = 0; i < ring.circulatingArcs.Count && contConn == null; i++)
            {
                LaneSegment arc = ring.circulatingArcs[i];
                for (int c = 0; c < arc.outgoingConnectors.Count; c++)
                {
                    JunctionConnector cand = arc.outgoingConnectors[c];
                    if (cand != null && cand.isRoundaboutConnector && !cand.isRoundaboutEntry && !cand.isRoundaboutExit)
                    {
                        contConn = cand;
                        break;
                    }
                }
            }

            Assert.IsNotNull(contConn, "Expected a circulating continuation connector on RB_1.");

            var stub = new StubRoadVehicle
            {
                VehicleId = 701,
                DistanceAlongLane = 0f,
                Speed = 6.0f,
                Length = 4.5f
            };
            contConn.RegisterVehicle(stub);

            try
            {
                Assert.AreEqual(1, ring.GetCirculatingVehicleCount(), "Continuation connector vehicle must be counted.");
                Assert.Greater(ring.GetCirculatingOccupancy(), 0f, "Continuation connector vehicle must contribute to occupancy.");

                // Entry point 10 deg CW ahead of the continuation connector midpoint should see a small gap & yield.
                Vector3 connPos = contConn.SamplePosition(contConn.TotalLength * 0.5f);
                float connAngle = ring.GetWorldAngleRad(connPos);
                float entryAngle = connAngle - 10f * Mathf.Deg2Rad;
                Vector3 entryPoint = ring.centerPosition +
                    new Vector3(Mathf.Cos(entryAngle), 0f, Mathf.Sin(entryAngle)) * ring.ringRadius;

                bool canEnter = ring.EvaluateEntryGap(entryPoint, entryAngle, 0f, out float minGap, out float minTtc);
                Assert.IsFalse(canEnter, "Approaching entry must yield to vehicle on circulating continuation connector.");
                Assert.Less(minGap, ring.criticalGapMeters);
                Assert.Less(minTtc, ring.criticalTtcSeconds);
            }
            finally
            {
                contConn.UnregisterVehicle(stub);
            }
        }

        [Test]
        public void LoopDetector_StepDetector_ComputesQueueOccupancyEmaArrivalMaxWaitAndIdleTime()
        {
            LaneSegment lane = _graph.GetLane("C_W_J4A_Fwd_L0");
            Assert.IsNotNull(lane);
            LoopDetector detector = lane.loopDetector;
            Assert.IsNotNull(detector);

            detector.SetOverrideTelemetry(null);
            detector.ResetDetector();

            // Empty lane step advances timeSinceLastDetection.
            detector.StepDetector(1.0f);
            DetectorTelemetry emptyTel = detector.GetTelemetry();
            Assert.AreEqual(0, emptyTel.queueCount);
            Assert.AreEqual(0f, emptyTel.occupancy, 1e-5f);
            Assert.AreEqual(11.0f, emptyTel.timeSinceLastDetection, 0.01f);

            float len = lane.TotalLength;
            var q1 = new StubRoadVehicle
            {
                VehicleId = 101,
                DistanceAlongLane = len - 4.0f,
                Speed = 0f,
                Length = 4.5f,
                WaitSeconds = 25.0f,
                IsStopped = true,
                CurrentLane = lane
            };
            var q2 = new StubRoadVehicle
            {
                VehicleId = 102,
                DistanceAlongLane = len - 11.0f,
                Speed = 0.5f,
                Length = 4.5f,
                WaitSeconds = 12.0f,
                IsStopped = false,
                CurrentLane = lane
            };
            var upstream = new StubRoadVehicle
            {
                VehicleId = 103,
                DistanceAlongLane = Mathf.Max(1.0f, len - 32.0f),
                Speed = 9.0f,
                Length = 4.5f,
                WaitSeconds = 0f,
                IsStopped = false,
                CurrentLane = lane
            };

            lane.RegisterVehicle(q1);
            lane.RegisterVehicle(q2);
            lane.RegisterVehicle(upstream);

            try
            {
                detector.StepDetector(0.5f);
                DetectorTelemetry busyTel = detector.GetTelemetry();

                Assert.AreEqual(2, busyTel.queueCount, "Both slow/stopped vehicles in stop zone must be counted in queue.");
                Assert.AreEqual(3, busyTel.totalVehicleCount);
                Assert.Greater(busyTel.occupancy, 0f);
                Assert.AreEqual(25.0f, busyTel.maxWaitSeconds, 0.01f);
                Assert.AreEqual(0f, busyTel.timeSinceLastDetection, 1e-5f);
                Assert.Greater(busyTel.arrivalRateVehPerSec, 0f, "New upstream vehicle must raise EMA arrival rate.");

                float arrivalAfterHit = busyTel.arrivalRateVehPerSec;

                // Clear lane and step again -> timeSinceLastDetection advances and EMA decays.
                lane.ClearVehicles();
                detector.StepDetector(1.5f);
                DetectorTelemetry postClear = detector.GetTelemetry();
                Assert.AreEqual(0, postClear.queueCount);
                Assert.AreEqual(1.5f, postClear.timeSinceLastDetection, 0.01f);
                Assert.Less(postClear.arrivalRateVehPerSec, arrivalAfterHit);
            }
            finally
            {
                lane.ClearVehicles();
                detector.ResetDetector();
            }
        }

        [Test]
        public void SignalController_LiveHotSwapMidAmberAndMidAllRed_CompletesClearanceWithoutConflicts()
        {
            const float dt = 0.05f;
            SignalController j4a = _graph.GetIntersection("J4_A").GetComponent<SignalController>();
            Assert.IsNotNull(j4a);
            j4a.DrivenExternally = true;
            j4a.SetController(new FixedTimeController());
            j4a.ResetSignalState();

            float simTime = 0f;
            // Advance Phase 0 until Amber starts (fixedGreenDuration = 16.0 s).
            for (int s = 0; s < 400 && j4a.CurrentAspect == SignalAspect.Green; s++)
            {
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
            }
            Assert.AreEqual(SignalAspect.Amber, j4a.CurrentAspect);

            // Step partially into Amber, then hot-swap to LocalAdaptive mid-Amber.
            simTime += dt;
            j4a.StepControl(dt, simTime, null);
            Assert.AreEqual(SignalAspect.Amber, j4a.CurrentAspect);
            j4a.SetController(new LocalAdaptiveController());

            for (int s = 0; s < 100 && j4a.CurrentAspect == SignalAspect.Amber; s++)
            {
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
                AssertNoConflictingConnectorsActive(j4a);
            }

            Assert.AreEqual(SignalAspect.Red, j4a.CurrentAspect, "Mid-Amber hot-swap must still enter All-Red clearance.");

            // Step partially into All-Red, then hot-swap to NetworkedSmart mid-All-Red.
            simTime += dt;
            j4a.StepControl(dt, simTime, null);
            Assert.AreEqual(SignalAspect.Red, j4a.CurrentAspect);
            j4a.SetController(new NetworkedSmartController());

            for (int s = 0; s < 100 && j4a.CurrentAspect == SignalAspect.Red; s++)
            {
                for (int c = 0; c < j4a.intersectionNode.connectors.Count; c++)
                {
                    JunctionConnector conn = j4a.intersectionNode.connectors[c];
                    if (conn != null && conn.isSignalized)
                    {
                        Assert.AreEqual(SignalAspect.Red, conn.EffectiveAspect);
                    }
                }
                simTime += dt;
                j4a.StepControl(dt, simTime, null);
            }

            Assert.AreEqual(SignalAspect.Green, j4a.CurrentAspect, "Mid-All-Red hot-swap must complete clearance to Green.");
            Assert.AreEqual(1, j4a.ActivePhaseIndex, "Pending phase 1 must become active after All-Red.");
            AssertNoConflictingConnectorsActive(j4a);
        }

        [Test]
        public void LocalAdaptiveAndNetworkedSmart_ServeMinorPhaseP3OnJ4B_Within45sUnderContinuousP0P1Load()
        {
            AssertJ4BMinorPhaseP3ServedWithin45Seconds(new LocalAdaptiveController());
            AssertJ4BMinorPhaseP3ServedWithin45Seconds(new NetworkedSmartController());
        }

        [Test]
        public void RoutePlanner_NeverRevisitsNonRoundaboutIntersection_Across30SampledRoutesPerGate()
        {
            var rng = new System.Random(1337);

            for (int g = 0; g < _graph.gates.Count; g++)
            {
                BoundaryGate gate = _graph.gates[g];
                if (!gate.isSpawner)
                {
                    continue;
                }

                for (int sample = 0; sample < 30; sample++)
                {
                    bool rushHour = (sample % 2) == 1;
                    RoutePlan plan = RoutePlanner.PlanRouteFromGate(_graph, gate, rng, rushHour);
                    Assert.IsNotNull(plan, $"RoutePlanner failed for '{gate.gateId}' sample {sample}.");
                    Assert.IsTrue(plan.IsValid);

                    HashSet<string> visitedNonRbNodes = new HashSet<string>();
                    for (int cIdx = 0; cIdx < plan.connectors.Count; cIdx++)
                    {
                        JunctionConnector c = plan.connectors[cIdx];
                        if (c.intersectionNode == null)
                        {
                            continue;
                        }

                        string nodeId = c.intersectionNode.nodeId;
                        if (nodeId == "RB_1")
                        {
                            continue;
                        }

                        bool added = visitedNonRbNodes.Add(nodeId);
                        Assert.IsTrue(
                            added,
                            $"Route from '{gate.gateId}' (sample {sample}) revisited non-roundabout junction '{nodeId}'.");
                    }
                }
            }
        }

        private void AssertJ4BMinorPhaseP3ServedWithin45Seconds(ITrafficController controller)
        {
            SignalController j4b = _graph.GetIntersection("J4_B").GetComponent<SignalController>();
            Assert.IsNotNull(j4b);
            j4b.DrivenExternally = true;
            j4b.SetController(controller);
            j4b.ResetSignalState();

            Assert.Greater(j4b.phases.Count, 3, "J4_B must have minor phase P3.");
            Assert.AreEqual("J4_B_P3", j4b.phases[3].phaseId);

            // Reset all J4_B incoming lane overrides.
            for (int i = 0; i < j4b.intersectionNode.incomingLanes.Count; i++)
            {
                LaneSegment lane = j4b.intersectionNode.incomingLanes[i];
                if (lane != null && lane.loopDetector != null)
                {
                    lane.loopDetector.ResetDetector();
                }
            }

            const float dt = 0.1f;
            float simTime = 0f;
            float p3Wait = 0f;
            bool p3Served = false;

            for (int step = 0; step < 450; step++)
            {
                simTime += dt;
                bool p3ActiveGreen = j4b.ActivePhaseIndex == 3 && j4b.CurrentAspect == SignalAspect.Green;
                if (p3ActiveGreen)
                {
                    p3Served = true;
                    break;
                }

                p3Wait += dt;

                // Continuous heavy asymmetric load on P0/P1 E-W lanes.
                SetOverride("C_J4A_J4B_Fwd_L0", 7, 9, 0.70f, 0.9f, 0f, 8f);
                SetOverride("C_J4A_J4B_Fwd_L1", 6, 8, 0.65f, 0.8f, 0f, 8f);
                SetOverride("C_J4B_J4C_Rev_L0", 7, 9, 0.70f, 0.9f, 0f, 8f);
                SetOverride("C_J4B_J4C_Rev_L1", 6, 8, 0.65f, 0.8f, 0f, 8f);

                // Waiting vehicle on J4_B North incoming lane (serves P2 and P3).
                SetOverride("C_J4B_RB1_Rev_L0", 1, 1, 0.12f, 0.05f, 0f, p3Wait);

                j4b.StepControl(dt, simTime, null);
            }

            Assert.IsTrue(
                p3Served,
                $"{controller.DisplayName} failed to serve J4_B minor phase P3 within 45.0 s under continuous P0/P1 load.");
        }

        private void SetOverride(
            string laneId,
            int queue,
            int total,
            float occ,
            float arrivalRate,
            float timeSinceDet,
            float maxWait)
        {
            LaneSegment lane = _graph.GetLane(laneId);
            Assert.IsNotNull(lane);
            Assert.IsNotNull(lane.loopDetector);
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

        private static void AssertNoConflictingConnectorsActive(SignalController sc)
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
                        $"Hot-swap produced conflicting active connectors '{a.connectorId}' and '{b.connectorId}'.");
                }
            }
        }

        [Test]
        public void TrafficSpawner_PeakHourMaxSpawnRate_NeverOverlapsVehiclesAtEntryGate()
        {
            VehicleAgent.ClearStaticRegistries();
            try
            {
                GameObject spawnerGo = new GameObject("PeakSpawner");
                spawnerGo.transform.SetParent(_root.transform, false);
                TrafficSpawner spawner = spawnerGo.AddComponent<TrafficSpawner>();
                spawner.roadGraph = _graph;
                spawner.DrivenExternally = true;
                spawner.spawnRatePerMinute = 180.0f;
                spawner.rushHourActive = true;
                spawner.maxActiveVehicles = 92;
                spawner.SetSeed(99);

                for (int s = 0; s < 1200; s++)
                {
                    spawner.StepSpawner(0.1f);
                }

                Assert.Greater(VehicleAgent.ActiveAgents.Count, 0, "Peak-hour spawner should spawn vehicles.");
                Assert.LessOrEqual(VehicleAgent.ActiveAgents.Count, spawner.maxActiveVehicles,
                    "Active vehicles must never exceed anti-gridlock cap.");

                for (int g = 0; g < _graph.gates.Count; g++)
                {
                    BoundaryGate gate = _graph.gates[g];
                    if (gate == null || !gate.isSpawner || gate.outgoingSpawnerLanes == null) continue;
                    for (int l = 0; l < gate.outgoingSpawnerLanes.Count; l++)
                    {
                        LaneSegment lane = gate.outgoingSpawnerLanes[l];
                        for (int i = 0; i < lane.Vehicles.Count; i++)
                        {
                            for (int j = i + 1; j < lane.Vehicles.Count; j++)
                            {
                                IRoadVehicle a = lane.Vehicles[i];
                                IRoadVehicle b = lane.Vehicles[j];
                                float centerGap = Mathf.Abs(a.DistanceAlongLane - b.DistanceAlongLane);
                                float minCenterGap = (a.Length + b.Length) * 0.5f;
                                Assert.Greater(centerGap, minCenterGap,
                                    $"Peak-hour spawn overlap on {lane.laneId}: gap {centerGap:F2}m <= {minCenterGap:F2}m.");
                            }
                        }
                    }
                }
            }
            finally
            {
                VehicleAgent.ClearStaticRegistries();
            }
        }

        [Test]
        public void PedestrianBuildingDoorway_EntersIndoorsDuringDwell_AndExitsBackToSidewalk()
        {
            PedestrianAgent.ClearStaticRegistries();
            try
            {
                GameObject netGo = new GameObject("BuildingDoorNet");
                netGo.transform.SetParent(_root.transform, false);
                PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
                int sw0 = net.AddNode(new Vector3(0f, 0.14f, 0f), isPoi: false);
                int door = net.AddNode(
                    new Vector3(0f, 0.05f, 4.0f),
                    isPoi: true,
                    poiLabel: "TestShop",
                    isBuildingDoorway: true,
                    doorwayOutwardDir: new Vector3(0f, 0f, -1f));
                net.AddEdge(sw0, door, false);
                net.BuildEdgeLookup();

                GameObject pedGo = new GameObject("DoorPed");
                pedGo.transform.SetParent(_root.transform, false);
                GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
                body.transform.SetParent(pedGo.transform, false);
                PedestrianAgent ped = pedGo.AddComponent<PedestrianAgent>();
                ped.Initialize(1, net, sw0, 77);

                bool enteredIndoors = false;
                bool exitedBackOutdoors = false;

                for (int s = 0; s < 1200; s++)
                {
                    ped.StepAgent(0.02f);
                    if (ped.IsIndoors)
                    {
                        enteredIndoors = true;
                        Assert.IsFalse(body.GetComponent<Renderer>().enabled,
                            "Pedestrian renderer should be hidden while indoors.");
                    }
                    else if (enteredIndoors)
                    {
                        exitedBackOutdoors = true;
                        Assert.IsTrue(body.GetComponent<Renderer>().enabled,
                            "Pedestrian renderer must re-enable upon exiting the building.");
                        break;
                    }
                }

                Assert.IsTrue(enteredIndoors, "Pedestrian should walk into the building doorway and enter indoors.");
                Assert.IsTrue(exitedBackOutdoors, "Pedestrian should exit the building back outdoors after dwelling.");
            }
            finally
            {
                PedestrianAgent.ClearStaticRegistries();
            }
        }

        [Test]
        public void RoundaboutRing_CountsExitAndEntryConnectorVehicles_InOccupancyAndCount()
        {
            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            Assert.IsNotNull(rb1);
            RoundaboutRing ring = rb1.roundaboutRing;
            Assert.IsNotNull(ring);

            JunctionConnector entryConn = null;
            JunctionConnector exitConn = null;
            for (int i = 0; i < rb1.connectors.Count; i++)
            {
                JunctionConnector c = rb1.connectors[i];
                if (c == null) continue;
                if (entryConn == null && c.isRoundaboutEntry) entryConn = c;
                if (exitConn == null && c.isRoundaboutExit) exitConn = c;
            }
            Assert.IsNotNull(entryConn, "Expected a roundabout entry connector on RB_1.");
            Assert.IsNotNull(exitConn, "Expected a roundabout exit connector on RB_1.");

            var vEntry = new StubRoadVehicle { VehicleId = 801, Speed = 3.0f, Length = 4.5f };
            var vExit = new StubRoadVehicle { VehicleId = 802, Speed = 2.0f, Length = 4.5f };
            entryConn.RegisterVehicle(vEntry);
            exitConn.RegisterVehicle(vExit);
            try
            {
                Assert.AreEqual(2, ring.GetCirculatingVehicleCount(),
                    "Both roundabout entry and exit connector vehicles must be counted in ring load.");
                Assert.Greater(ring.GetCirculatingOccupancy(), 0.10f,
                    "Entry and exit connector vehicles must contribute to circulating ring occupancy.");
            }
            finally
            {
                entryConn.UnregisterVehicle(vEntry);
                exitConn.UnregisterVehicle(vExit);
            }
        }

        [Test]
        public void RoundaboutRing_StalledCirculatingTrafficAndDownstreamQueue_NeverBypassedByDeadlockWaitTimer()
        {
            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            Assert.IsNotNull(rb1);
            RoundaboutRing ring = rb1.roundaboutRing;
            Assert.IsNotNull(ring);
            Assert.GreaterOrEqual(ring.circulatingArcs.Count, 2);

            LaneSegment arc0 = ring.circulatingArcs[0];
            LaneSegment arc1 = ring.circulatingArcs[1];
            var stalled1 = new StubRoadVehicle { VehicleId = 811, DistanceAlongLane = arc0.TotalLength * 0.5f, Speed = 0.0f, Length = 4.5f };
            var stalled2 = new StubRoadVehicle { VehicleId = 812, DistanceAlongLane = arc1.TotalLength * 0.5f, Speed = 0.1f, Length = 4.5f };
            arc0.RegisterVehicle(stalled1);
            arc1.RegisterVehicle(stalled2);
            try
            {
                Assert.IsTrue(ring.HasStalledCirculatingTraffic(),
                    "Two stopped circulating vehicles must trigger stalled-ring protection.");
                Vector3 entryPos = arc0.StartPoint;
                bool canEnter = ring.EvaluateEntryGap(entryPos, float.NaN, 25.0f, out _, out _);
                Assert.IsFalse(canEnter,
                    "New entries must be blocked while circulating traffic is stalled, even after deadlock wait threshold.");
            }
            finally
            {
                arc0.UnregisterVehicle(stalled1);
                arc1.UnregisterVehicle(stalled2);
            }

            // Single stopped vehicle 8.0 m downstream of an entry mouth (clearance > deadlockImmediateClearMeters, minTtc == 0)
            var downstreamStopped = new StubRoadVehicle
            {
                VehicleId = 813,
                DistanceAlongLane = Mathf.Min(arc0.TotalLength - 1.0f, 8.0f),
                Speed = 0.0f,
                Length = 4.5f
            };
            arc0.RegisterVehicle(downstreamStopped);
            try
            {
                Vector3 entryPoint = arc0.StartPoint;
                bool canEnter = ring.EvaluateEntryGap(entryPoint, float.NaN, 25.0f, out _, out float minTtc);
                Assert.AreEqual(0f, minTtc, 1e-4f, "Stopped vehicle downstream of entry mouth must report zero TTC.");
                Assert.IsFalse(canEnter,
                    "Deadlock wait timer must NEVER force a vehicle into a stopped downstream queue.");
            }
            finally
            {
                arc0.UnregisterVehicle(downstreamStopped);
            }
        }

        [Test]
        public void RoundaboutRing_MultiArmStressSimulation_ZeroCircularDeadlock()
        {
            VehicleAgent.ClearStaticRegistries();
            try
            {
                GameObject spawnerGo = new GameObject("RBStressSpawner");
                spawnerGo.transform.SetParent(_root.transform, false);
                TrafficSpawner spawner = spawnerGo.AddComponent<TrafficSpawner>();
                spawner.roadGraph = _graph;
                spawner.DrivenExternally = true;
                spawner.spawnRatePerMinute = 140.0f;
                spawner.rushHourActive = true;
                spawner.maxActiveVehicles = 64;
                spawner.SetSeed(2026);

                IntersectionNode rb1 = _graph.GetIntersection("RB_1");
                Assert.IsNotNull(rb1);
                RoundaboutRing ring = rb1.roundaboutRing;
                Assert.IsNotNull(ring);

                for (int i = 0; i < _controllers.Count; i++)
                {
                    _controllers[i].DrivenExternally = true;
                    _controllers[i].SetController(new NetworkedSmartController());
                    _controllers[i].ResetSignalState();
                }

                const float dt = 0.05f;
                float simTime = 0f;
                float continuousRingStallSeconds = 0f;
                float maxContinuousRingStallSeconds = 0f;
                int rbEntriesObserved = 0;

                // Simulate 45 seconds of heavy rush-hour load
                for (int step = 0; step < 900; step++)
                {
                    simTime += dt;
                    for (int i = 0; i < _controllers.Count; i++)
                    {
                        _controllers[i].StepControl(dt, simTime, null);
                    }
                    spawner.StepSpawner(dt);

                    IReadOnlyList<VehicleAgent> agents = VehicleAgent.ActiveAgents;
                    for (int a = agents.Count - 1; a >= 0; a--)
                    {
                        if (a < agents.Count && agents[a] != null)
                        {
                            agents[a].StepAgent(dt);
                        }
                    }

                    int ringCount = ring.GetCirculatingVehicleCount();
                    if (ringCount > 0)
                    {
                        rbEntriesObserved++;
                        bool allStopped = ring.HasStalledCirculatingTraffic(0.35f) && ringCount >= 3;
                        if (allStopped)
                        {
                            continuousRingStallSeconds += dt;
                            if (continuousRingStallSeconds > maxContinuousRingStallSeconds)
                            {
                                maxContinuousRingStallSeconds = continuousRingStallSeconds;
                            }
                        }
                        else
                        {
                            continuousRingStallSeconds = 0f;
                        }
                    }
                    else
                    {
                        continuousRingStallSeconds = 0f;
                    }
                }

                Assert.Greater(rbEntriesObserved, 20, "Roundabout RB_1 should carry active traffic during rush-hour stress test.");
                Assert.Less(maxContinuousRingStallSeconds, 10.0f,
                    $"Roundabout RB_1 stalled continuously for {maxContinuousRingStallSeconds:F2}s (>= 10s deadlock threshold).");
            }
            finally
            {
                VehicleAgent.ClearStaticRegistries();
            }
        }

        [Test]
        public void RoundaboutCrosswalk_DefersUnsignalizedPedPriority_WhileRingIsCongested()
        {
            PedestrianCrosswalk.ClearStaticRegistries();
            IntersectionNode rb1 = _graph.GetIntersection("RB_1");
            Assert.IsNotNull(rb1);
            RoundaboutRing ring = rb1.roundaboutRing;
            Assert.IsNotNull(ring);

            GameObject cwGo = new GameObject("RB1_TestCrosswalk");
            cwGo.transform.SetParent(_root.transform, false);
            PedestrianCrosswalk cw = cwGo.AddComponent<PedestrianCrosswalk>();
            cw.intersectionNode = rb1;
            cw.isSignalized = false;
            cw.curbPointA = new Vector3(-20f, 0.14f, 0f);
            cw.curbPointB = new Vector3(-20f, 0.14f, 8f);
            cw.center = new Vector3(-20f, 0.02f, 4f);
            cw.crossingLength = 8.0f;
            cw.RegisterWaitingPedestrian();

            // Load RB_1 arcs above 0.42 occupancy
            List<(LaneSegment arc, StubRoadVehicle v)> placed = new List<(LaneSegment, StubRoadVehicle)>();
            for (int i = 0; i < ring.circulatingArcs.Count; i++)
            {
                LaneSegment arc = ring.circulatingArcs[i];
                for (int k = 0; k < 2; k++)
                {
                    var stub = new StubRoadVehicle
                    {
                        VehicleId = 900 + i * 10 + k,
                        DistanceAlongLane = Mathf.Min(arc.TotalLength - 1f, 3f + k * 7f),
                        Speed = 4.0f,
                        Length = 4.5f
                    };
                    arc.RegisterVehicle(stub);
                    placed.Add((arc, stub));
                }
            }

            try
            {
                Assert.GreaterOrEqual(ring.GetCirculatingOccupancy(), 0.42f);
                cw.UpdateSignalState(forceVisuals: true);
                Assert.AreEqual(PedestrianSignalAspect.DontWalk, cw.CurrentAspect,
                    "Unsignalized roundabout crosswalk must hold DontWalk while RB_1 ring is congested so exits drain.");
            }
            finally
            {
                for (int i = 0; i < placed.Count; i++)
                {
                    placed[i].arc.UnregisterVehicle(placed[i].v);
                }
                PedestrianCrosswalk.ClearStaticRegistries();
            }
        }

        [Test]
        public void Crosswalk_OpposingEightPedestrianCrowd_NeverLocksInMiddleOfZebra()
        {
            PedestrianAgent.ClearStaticRegistries();
            PedestrianCrosswalk.ClearStaticRegistries();
            try
            {
                GameObject netGo = new GameObject("OpposingCrosswalkNet");
                netGo.transform.SetParent(_root.transform, false);
                PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();

                int leftNode = net.AddNode(new Vector3(-5.0f, 0.14f, 0f), isPoi: true, poiLabel: "WestCurb");
                int rightNode = net.AddNode(new Vector3(5.0f, 0.14f, 0f), isPoi: true, poiLabel: "EastCurb");

                GameObject cwGo = new GameObject("OpposingCrosswalk");
                cwGo.transform.SetParent(netGo.transform, false);
                PedestrianCrosswalk cw = cwGo.AddComponent<PedestrianCrosswalk>();
                cw.isSignalized = false;
                cw.curbPointA = net.nodes[leftNode].position;
                cw.curbPointB = net.nodes[rightNode].position;
                cw.center = Vector3.zero;
                cw.crossingLength = 10.0f;
                cw.crosswalkWidth = 2.4f;
                net.crosswalks.Add(cw);
                net.AddEdge(leftNode, rightNode, isCrosswalk: true, crosswalkIndex: 0);
                net.BuildEdgeLookup();

                List<PedestrianAgent> peds = new List<PedestrianAgent>(8);
                bool[] crossed = new bool[8];
                for (int i = 0; i < 8; i++)
                {
                    bool fromLeft = i < 4;
                    GameObject pGo = new GameObject($"CrossPed_{i}");
                    pGo.transform.SetParent(netGo.transform, false);
                    PedestrianAgent pa = pGo.AddComponent<PedestrianAgent>();
                    pa.Initialize(i + 1, net, fromLeft ? leftNode : rightNode, 500 + i);
                    peds.Add(pa);
                }

                // Step 16 seconds: every pedestrian in the opposing 4-vs-4 crowd must reach the opposite curb
                for (int step = 0; step < 800; step++)
                {
                    cw.UpdateSignalState(forceVisuals: false);
                    for (int i = 0; i < peds.Count; i++)
                    {
                        peds[i].StepAgent(0.02f);
                        bool fromLeft = i < 4;
                        float x = peds[i].transform.position.x;
                        if ((fromLeft && x >= 3.8f) || (!fromLeft && x <= -3.8f))
                        {
                            crossed[i] = true;
                        }
                    }
                }

                int finishedCount = 0;
                for (int i = 0; i < crossed.Length; i++)
                {
                    if (crossed[i]) finishedCount++;
                }

                Assert.AreEqual(8, finishedCount,
                    $"Opposing 4-vs-4 crosswalk crowd deadlocked: only {finishedCount}/8 reached the opposite curb.");
            }
            finally
            {
                PedestrianAgent.ClearStaticRegistries();
                PedestrianCrosswalk.ClearStaticRegistries();
            }
        }
    }
}
