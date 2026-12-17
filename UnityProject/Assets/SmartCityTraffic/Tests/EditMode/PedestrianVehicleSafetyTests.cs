using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using SmartCityTraffic.TrafficAI;

namespace SmartCityTraffic.Tests.EditMode
{
    [TestFixture]
    public class PedestrianVehicleSafetyTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            VehicleAgent.ClearStaticRegistries();
            PedestrianAgent.ClearStaticRegistries();
            PedestrianCrosswalk.ClearStaticRegistries();
            ParkingLotZone.ClearStaticRegistry();
            _root = new GameObject("PedestrianVehicleSafetyTestsRoot");
        }

        [TearDown]
        public void TearDown()
        {
            if (_root != null)
            {
                Object.DestroyImmediate(_root);
                _root = null;
            }
            VehicleAgent.ClearStaticRegistries();
            PedestrianAgent.ClearStaticRegistries();
            PedestrianCrosswalk.ClearStaticRegistries();
            ParkingLotZone.ClearStaticRegistry();
        }

        private PedestrianCrosswalk CreateCrosswalk(string corridorId = "Test_Corridor")
        {
            GameObject go = new GameObject("TestCrosswalk");
            go.transform.SetParent(_root.transform, false);
            PedestrianCrosswalk cw = go.AddComponent<PedestrianCrosswalk>();
            cw.crosswalkId = "CW_Test";
            cw.corridorId = corridorId;
            cw.isSignalized = false;
            cw.curbPointA = new Vector3(-4.0f, 0.14f, 0f);
            cw.curbPointB = new Vector3(4.0f, 0.14f, 0f);
            cw.center = Vector3.zero;
            cw.crossingLength = 8.0f;
            cw.crosswalkWidth = 2.4f;
            return cw;
        }

        private LaneSegment CreateStraightLane(string id, string corridorId, Vector3 start, Vector3 end, float speedLimit = 13.9f)
        {
            GameObject go = new GameObject(id);
            go.transform.SetParent(_root.transform, false);
            LaneSegment lane = go.AddComponent<LaneSegment>();
            lane.laneId = id;
            lane.corridorId = corridorId;
            lane.speedLimit = speedLimit;
            lane.laneWidth = 3.5f;
            lane.isOneWay = true;
            lane.InitializeGeometry(new[] { start, Vector3.Lerp(start, end, 0.5f), end });
            return lane;
        }

        private VehicleAgent CreateTestVehicle(int id, LaneSegment lane, float distAlongLane, float speed, VehicleArchetype type = VehicleArchetype.Sedan)
        {
            GameObject go = new GameObject($"Veh_{id}");
            go.transform.SetParent(_root.transform, false);
            VehicleAgent agent = go.AddComponent<VehicleAgent>();
            RoutePlan plan = new RoutePlan { lanes = new List<LaneSegment> { lane } };
            agent.DrivenExternally = true;
            agent.Initialize(id, type, plan, null, initialSpeed: speed, initialDistance: distAlongLane);
            return agent;
        }

        private PedestrianAgent CreateTestPedestrian(int id, PedestrianNetwork net, int startNodeId)
        {
            GameObject go = new GameObject($"Ped_{id}");
            go.transform.SetParent(_root.transform, false);
            PedestrianAgent ped = go.AddComponent<PedestrianAgent>();
            ped.Initialize(id, net, startNodeId, 100 + id);
            return ped;
        }

        [Test]
        public void Pedestrian_Waits_WhenVehicleOccupiesCrosswalk_EvenIfStopped()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -30f), new Vector3(0f, 0f, 30f));
            CreateTestVehicle(1, lane, 30.0f, 0f);

            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must NOT step into crosswalk when a vehicle is occupying it, even if stopped.");
        }

        [Test]
        public void Pedestrian_Crosses_WhenVehicleIsStoppedOutsideCrosswalk()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -30f), new Vector3(0f, 0f, 30f));
            // Crosswalk half-width (1.2) + Sedan half-length (2.25) = 3.45 m. At z = -5.5 m, edgeGap = 2.05 m > 1.0 m.
            CreateTestVehicle(1, lane, 24.5f, 0.1f);

            Assert.IsTrue(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian SHOULD cross when approaching vehicle is stopped (<= 0.35 m/s) safely outside crosswalk.");
        }

        [Test]
        public void Pedestrian_Waits_WhenSlowCreepingVehicleIsInsideMinLimit()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -40f), new Vector3(0f, 0f, 40f));
            // Creeping at 0.8 m/s (> 0.35 m/s), 5.0 m from crosswalk edge (z = -8.45 m) -> inside 7.0 m minimum limit
            CreateTestVehicle(1, lane, 31.55f, 0.8f);

            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must wait for a creeping vehicle inside the 7.0 m minimum safe edge gap.");
        }

        [Test]
        public void Pedestrian_Waits_WhenFastVehicleExceedsBrakingAndTimeGapLimit()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -50f), new Vector3(0f, 0f, 50f));
            // Moving at 12 m/s, 20 m from crosswalk edge (needs ~35.4 m braking+buffer). Must wait!
            CreateTestVehicle(1, lane, 26.55f, 12.0f);

            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must wait when approaching vehicle at 12 m/s is within braking/time-gap limit.");
        }

        [Test]
        public void Pedestrian_Crosses_WhenMovingVehicleIsFarAwayBeyondLimit()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -50f), new Vector3(0f, 0f, 50f));
            // Moving at 10 m/s, 35 m from crosswalk edge (required ~26.4 m). Safe to cross!
            CreateTestVehicle(1, lane, 11.55f, 10.0f);

            Assert.IsTrue(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian should cross when approaching vehicle is beyond the required braking & time-gap limit.");
        }

        [Test]
        public void Pedestrian_Crosses_WhenVehicleHasAlreadyPassedCrosswalk()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -40f), new Vector3(0f, 0f, 40f));
            // Vehicle is at z = +6.5 m moving away (+Z) at 10 m/s -> crosswalk is behind it!
            CreateTestVehicle(1, lane, 46.5f, 10.0f);

            Assert.IsTrue(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian should cross once the moving vehicle has passed the crosswalk and is moving away.");
        }

        [Test]
        public void Vehicle_StopsZeroHit_BeforeCrossingPedestrian()
        {
            LaneSegment lane = CreateStraightLane("L1", "Test_Corridor", new Vector3(0f, 0f, -40f), new Vector3(0f, 0f, 40f));
            VehicleAgent veh = CreateTestVehicle(1, lane, 12.0f, 11.0f);

            GameObject netGo = new GameObject("Net");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-4f, 0.14f, 0f));
            int n1 = net.AddNode(new Vector3(4f, 0.14f, 0f));
            PedestrianCrosswalk cw = CreateCrosswalk();
            net.crosswalks.Add(cw);
            net.AddEdge(n0, n1, isCrosswalk: true, crosswalkIndex: 0);
            net.BuildEdgeLookup();

            PedestrianAgent ped = CreateTestPedestrian(1, net, n0);
            ped.transform.position = new Vector3(0f, 0.02f, 0f);
            cw.NotifyPedestrianEntered();

            for (int s = 0; s < 200; s++)
            {
                veh.StepAgent(0.02f);
            }

            float distToPed = Vector3.Distance(
                new Vector3(veh.transform.position.x, 0f, veh.transform.position.z),
                new Vector3(ped.transform.position.x, 0f, ped.transform.position.z));

            Assert.Greater(distToPed, veh.Length * 0.5f + 0.5f,
                $"Vehicle hit or overlapped pedestrian! Distance was {distToPed:F2} m.");
            Assert.Less(veh.Speed, 0.25f,
                "Vehicle should come to a complete stop before the pedestrian/crosswalk.");
        }

        [Test]
        public void Pedestrians_MaintainHardSeparation_WhenWalkingTowardEachOther()
        {
            GameObject netGo = new GameObject("SidewalkNet");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-12f, 0.14f, 0f));
            int n1 = net.AddNode(new Vector3(0f, 0.14f, 0f));
            int n2 = net.AddNode(new Vector3(12f, 0.14f, 0f));
            net.AddEdge(n0, n1, false);
            net.AddEdge(n1, n2, false);
            net.BuildEdgeLookup();

            PedestrianAgent pedA = CreateTestPedestrian(1, net, n0);
            PedestrianAgent pedB = CreateTestPedestrian(2, net, n2);

            pedA.transform.position = new Vector3(-3.0f, 0.14f, 0f);
            pedB.transform.position = new Vector3(3.0f, 0.14f, 0f);

            float minDist = float.MaxValue;
            for (int s = 0; s < 300; s++)
            {
                pedA.StepAgent(0.02f);
                pedB.StepAgent(0.02f);
                float d = Vector3.Distance(
                    new Vector3(pedA.transform.position.x, 0f, pedA.transform.position.z),
                    new Vector3(pedB.transform.position.x, 0f, pedB.transform.position.z));
                if (d < minDist)
                {
                    minDist = d;
                }
            }

            Assert.GreaterOrEqual(minDist, 0.58f,
                $"Pedestrians walked into each other! Minimum separation was {minDist:F3} m.");
        }

        [Test]
        public void Vehicle_StopsZeroHit_ForPedestrianAroundCurvedLane()
        {
            GameObject go = new GameObject("CurvedLane");
            go.transform.SetParent(_root.transform, false);
            LaneSegment curvedLane = go.AddComponent<LaneSegment>();
            curvedLane.laneId = "Curved_L0";
            curvedLane.corridorId = "Curved_Corridor";
            curvedLane.speedLimit = 12.0f;
            curvedLane.laneWidth = 3.5f;
            curvedLane.isRoundaboutArc = true;

            const int segs = 16;
            Vector3[] pts = new Vector3[segs + 1];
            for (int i = 0; i <= segs; i++)
            {
                float ang = (i / (float)segs) * (Mathf.PI * 0.5f);
                pts[i] = new Vector3(20f - Mathf.Cos(ang) * 20f, 0f, Mathf.Sin(ang) * 20f);
            }
            curvedLane.InitializeGeometry(pts);

            VehicleAgent veh = CreateTestVehicle(7, curvedLane, 4.0f, 10.0f);

            curvedLane.SampleAtDistance(20.0f, out Vector3 pedPos, out _);
            GameObject netGo = new GameObject("NetCurve");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(pedPos);
            net.BuildEdgeLookup();
            PedestrianAgent ped = CreateTestPedestrian(9, net, n0);
            ped.transform.position = pedPos;

            for (int s = 0; s < 200; s++)
            {
                veh.StepAgent(0.02f);
            }

            float distToPed = Vector3.Distance(
                new Vector3(veh.transform.position.x, 0f, veh.transform.position.z),
                new Vector3(ped.transform.position.x, 0f, ped.transform.position.z));

            Assert.Greater(distToPed, veh.Length * 0.5f + 0.4f,
                $"Vehicle hit pedestrian around curved lane! Distance was {distToPed:F2} m.");
            Assert.Less(veh.Speed, 0.25f, "Vehicle must stop before pedestrian around curve.");
        }

        [Test]
        public void VanBus_LongerHull_TriggersCrosswalkWait_AndStopsZeroHit()
        {
            PedestrianCrosswalk cw = CreateCrosswalk();
            LaneSegment lane = CreateStraightLane("L_Bus", "Test_Corridor", new Vector3(0f, 0f, -50f), new Vector3(0f, 0f, 50f), 13.9f);
            // VanBus length = 6.2 m (half = 3.1 m). At z = -22 m (dist = 28 m), edgeGap = 22 - (1.2 + 3.1) = 17.7 m.
            // At 11.0 m/s, required braking/time-gap is ~30.7 m -> pedestrian must wait.
            VehicleAgent bus = CreateTestVehicle(11, lane, 28.0f, 11.0f, VehicleArchetype.VanBus);

            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must wait when a 6.2 m VanBus is approaching inside braking/time-gap limit.");

            GameObject netGo = new GameObject("NetBus");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-4f, 0.14f, 0f));
            int n1 = net.AddNode(new Vector3(4f, 0.14f, 0f));
            net.crosswalks.Add(cw);
            net.AddEdge(n0, n1, isCrosswalk: true, crosswalkIndex: 0);
            net.BuildEdgeLookup();

            PedestrianAgent ped = CreateTestPedestrian(12, net, n0);
            ped.transform.position = new Vector3(0f, 0.02f, 0f);
            cw.NotifyPedestrianEntered();

            for (int s = 0; s < 250; s++)
            {
                bus.StepAgent(0.02f);
            }

            float distToPed = Vector3.Distance(
                new Vector3(bus.transform.position.x, 0f, bus.transform.position.z),
                new Vector3(ped.transform.position.x, 0f, ped.transform.position.z));

            Assert.Greater(distToPed, bus.Length * 0.5f + 0.5f,
                $"VanBus hit or overlapped pedestrian! Center distance was {distToPed:F2} m (half-length {bus.Length * 0.5f:F2} m).");
            Assert.Less(bus.Speed, 0.25f, "VanBus must come to a complete stop before crossing pedestrian.");
        }

        [Test]
        public void TwoWayOpposingTraffic_PedestrianWaits_WhenNearLaneStoppedButOpposingLaneApproaching()
        {
            PedestrianCrosswalk cw = CreateCrosswalk("TwoWay_Corridor");
            // Indian LHT two-way corridor: Left lane (+Z at x = -1.75), Opposing lane (-Z at x = +1.75)
            LaneSegment nearLane = CreateStraightLane("L_North", "TwoWay_Corridor", new Vector3(-1.75f, 0f, -45f), new Vector3(-1.75f, 0f, 45f));
            LaneSegment oppLane = CreateStraightLane("L_South", "TwoWay_Corridor", new Vector3(1.75f, 0f, 45f), new Vector3(1.75f, 0f, -45f));

            // Car 1 stopped safely outside crosswalk on near lane (z = -6.0 m)
            CreateTestVehicle(21, nearLane, 39.0f, 0.05f);
            // Car 2 approaching at 10 m/s on opposing lane (z = +18.0 m, dist = 27.0 m from +45)
            CreateTestVehicle(22, oppLane, 27.0f, 10.0f);

            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must NOT cross when near lane is stopped but opposing lane has a fast approaching vehicle.");
        }

        [Test]
        public void RoundaboutExitVehicle_ForcesPedestrianToWait_BeforeSteppingIntoCorridorCrosswalk()
        {
            PedestrianCrosswalk cw = CreateCrosswalk("Exit_Corridor");
            cw.curbPointA = new Vector3(18.0f, 0.14f, -4.0f);
            cw.curbPointB = new Vector3(18.0f, 0.14f, 4.0f);
            cw.center = new Vector3(18.0f, 0f, 0f);

            LaneSegment rbArc = CreateStraightLane("RB_Arc", "RB_Ring", new Vector3(10f, 0f, -12f), new Vector3(10f, 0f, 12f), 8.5f);
            rbArc.isRoundaboutArc = true;
            LaneSegment exitLane = CreateStraightLane("Exit_L0", "Exit_Corridor", new Vector3(15f, 0f, 0f), new Vector3(45f, 0f, 0f), 11.0f);

            GameObject connGo = new GameObject("RB_ExitConn");
            connGo.transform.SetParent(_root.transform, false);
            JunctionConnector exitConn = connGo.AddComponent<JunctionConnector>();
            exitConn.connectorId = "RB_Exit_C0";
            exitConn.incomingLane = rbArc;
            exitConn.outgoingLane = exitLane;
            exitConn.isRoundaboutConnector = true;
            exitConn.isRoundaboutExit = true;
            exitConn.isSignalized = false;
            exitConn.InitializeGeometry();

            GameObject vehGo = new GameObject("RB_ExitingVeh");
            vehGo.transform.SetParent(_root.transform, false);
            VehicleAgent veh = vehGo.AddComponent<VehicleAgent>();
            RoutePlan plan = new RoutePlan
            {
                lanes = new List<LaneSegment> { rbArc, exitLane },
                connectors = new List<JunctionConnector> { exitConn }
            };
            veh.DrivenExternally = true;
            // Place moving vehicle on roundabout arc ~10 m from crosswalk center with upcoming exit connector into Exit_Corridor
            veh.Initialize(31, VehicleArchetype.Sedan, plan, null, initialSpeed: 6.5f, initialDistance: 10.0f);

            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must wait when a roundabout vehicle within 16 m is about to exit into this crosswalk's corridor.");
        }

        [Test]
        public void TurningConnectorVehicle_ForcesPedestrianToWait_WhenTurningIntoCrosswalkCorridor()
        {
            PedestrianCrosswalk cw = CreateCrosswalk("Turn_Out_Corridor");
            cw.curbPointA = new Vector3(12.0f, 0.14f, -4.0f);
            cw.curbPointB = new Vector3(12.0f, 0.14f, 4.0f);
            cw.center = new Vector3(12.0f, 0f, 0f);

            LaneSegment inLane = CreateStraightLane("In_L0", "North_Corridor", new Vector3(0f, 0f, -25f), new Vector3(0f, 0f, -6f), 11.0f);
            LaneSegment outLane = CreateStraightLane("Out_L0", "Turn_Out_Corridor", new Vector3(8f, 0f, 0f), new Vector3(40f, 0f, 0f), 11.0f);

            GameObject connGo = new GameObject("TurnConn");
            connGo.transform.SetParent(_root.transform, false);
            JunctionConnector turnConn = connGo.AddComponent<JunctionConnector>();
            turnConn.connectorId = "Turn_C0";
            turnConn.incomingLane = inLane;
            turnConn.outgoingLane = outLane;
            turnConn.turnType = TurnType.Right;
            turnConn.isSignalized = false;
            turnConn.InitializeGeometry();

            GameObject vehGo = new GameObject("TurningVeh");
            vehGo.transform.SetParent(_root.transform, false);
            VehicleAgent veh = vehGo.AddComponent<VehicleAgent>();
            RoutePlan plan = new RoutePlan
            {
                lanes = new List<LaneSegment> { inLane, outLane },
                connectors = new List<JunctionConnector> { turnConn }
            };
            veh.DrivenExternally = true;
            // Start near end of incoming lane and step until inside the turning connector
            veh.Initialize(32, VehicleArchetype.Sedan, plan, null, initialSpeed: 7.5f, initialDistance: inLane.TotalLength - 1.0f);
            for (int s = 0; s < 25 && veh.CurrentConnector == null; s++)
            {
                veh.StepAgent(0.02f);
            }

            Assert.IsNotNull(veh.CurrentConnector, "Test vehicle should have entered the turning connector.");
            Assert.IsFalse(cw.IsSafeToStepIntoCrosswalk(),
                "Pedestrian must wait when a vehicle is actively turning through a connector into this crosswalk's corridor.");
        }

        [Test]
        public void WaitingCrowdAtRedCrosswalk_StaysBehindCurb_AndMaintainsSeparation()
        {
            PedestrianCrosswalk cw = CreateCrosswalk("Crowd_Corridor");
            // Block crosswalk with a stopped vehicle so IsSafeToStepIntoCrosswalk() is false -> Red/DontWalk
            LaneSegment lane = CreateStraightLane("L_Crowd", "Crowd_Corridor", new Vector3(0f, 0f, -25f), new Vector3(0f, 0f, 25f));
            CreateTestVehicle(41, lane, 25.0f, 0f);
            cw.UpdateSignalState(true);

            GameObject netGo = new GameObject("CrowdNet");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-4.0f, 0.14f, 0f));
            int n1 = net.AddNode(new Vector3(4.0f, 0.14f, 0f));
            net.crosswalks.Add(cw);
            net.AddEdge(n0, n1, isCrosswalk: true, crosswalkIndex: 0);
            net.BuildEdgeLookup();

            List<PedestrianAgent> crowd = new List<PedestrianAgent>(6);
            for (int i = 0; i < 6; i++)
            {
                PedestrianAgent p = CreateTestPedestrian(50 + i, net, n0);
                p.transform.position = new Vector3(-4.6f - (i % 2) * 0.45f, 0.14f, (i - 2.5f) * 0.35f);
                crowd.Add(p);
            }

            // Step 4.0 seconds so initial dwell timers expire and all 6 crowd around the curb
            for (int s = 0; s < 200; s++)
            {
                for (int i = 0; i < crowd.Count; i++)
                {
                    crowd[i].StepAgent(0.02f);
                }
            }

            // Verify every waiting pedestrian stayed safely behind the curb (x <= -4.0 - 0.18)
            for (int i = 0; i < crowd.Count; i++)
            {
                Assert.LessOrEqual(crowd[i].transform.position.x, -4.18f,
                    $"Waiting pedestrian {i} was pushed onto the crosswalk road! x={crowd[i].transform.position.x:F2}");
            }

            // Verify crowd maintains non-overlapping separation
            float minPairDist = float.MaxValue;
            for (int i = 0; i < crowd.Count; i++)
            {
                for (int j = i + 1; j < crowd.Count; j++)
                {
                    float d = Vector3.Distance(
                        new Vector3(crowd[i].transform.position.x, 0f, crowd[i].transform.position.z),
                        new Vector3(crowd[j].transform.position.x, 0f, crowd[j].transform.position.z));
                    if (d < minPairDist)
                    {
                        minPairDist = d;
                    }
                }
            }

            Assert.GreaterOrEqual(minPairDist, 0.50f,
                $"Waiting crowd pedestrians overlapped! Minimum separation was {minPairDist:F3} m.");
        }

        [Test]
        public void PedestrianMood_TransitionsOnWait_AndDecaysToNeutralAfter60Seconds()
        {
            PedestrianCrosswalk cw = CreateCrosswalk("Mood_Corridor");
            LaneSegment lane = CreateStraightLane("L_Mood", "Mood_Corridor", new Vector3(0f, 0f, -25f), new Vector3(0f, 0f, 25f));
            VehicleAgent blocker = CreateTestVehicle(61, lane, 25.0f, 0f);
            cw.UpdateSignalState(true);

            GameObject netGo = new GameObject("MoodNet");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-4.0f, 0.14f, 0f));
            int n1 = net.AddNode(new Vector3(4.0f, 0.14f, 0f));
            int n2 = net.AddNode(new Vector3(120.0f, 0.14f, 0f), isPoi: true, poiLabel: "FarSidewalk");
            int n3 = net.AddNode(new Vector3(220.0f, 0.14f, 0f), isPoi: true, poiLabel: "FarSidewalkEnd");
            net.crosswalks.Add(cw);
            net.AddEdge(n0, n1, isCrosswalk: true, crosswalkIndex: 0);
            net.AddEdge(n1, n2, isCrosswalk: false);
            net.AddEdge(n2, n3, isCrosswalk: false);
            net.BuildEdgeLookup();

            PedestrianAgent ped = CreateTestPedestrian(62, net, n0);
            // Step until pedestrian is waiting at the red crosswalk (clears random initial dwell <= 1.5 s)
            for (int s = 0; s < 100 && !ped.IsWaitingAtSignal; s++)
            {
                ped.StepAgent(0.02f);
            }
            Assert.IsTrue(ped.IsWaitingAtSignal, "Pedestrian should be waiting at the blocked crosswalk.");

            // Wait 4.2 s -> Neutral
            for (int s = 0; s < 210; s++)
            {
                ped.StepAgent(0.02f);
            }
            Assert.AreEqual(PedestrianMood.Neutral, ped.CurrentMood, "After 4.2 s wait, mood should be Neutral.");

            // Wait another 4.5 s (total >= 8.7 s) -> Angry
            for (int s = 0; s < 225; s++)
            {
                ped.StepAgent(0.02f);
            }
            Assert.AreEqual(PedestrianMood.Angry, ped.CurrentMood, "After >= 8.0 s wait, mood should become Angry.");

            // Clear the blocking vehicle and update crosswalk signal to Walk
            Object.DestroyImmediate(blocker.gameObject);
            cw.UpdateSignalState(true);
            Assert.AreEqual(PedestrianSignalAspect.Walk, cw.CurrentAspect, "Crosswalk should turn Walk when clear.");

            // Step until pedestrian enters crossing and finishes reaching the opposite curb
            bool enteredCrossing = false;
            for (int s = 0; s < 600; s++)
            {
                ped.StepAgent(0.02f);
                if (ped.IsCrossing)
                {
                    enteredCrossing = true;
                }
                else if (enteredCrossing)
                {
                    break;
                }
            }

            Assert.IsTrue(enteredCrossing, "Pedestrian should have crossed once signal turned Walk.");
            Assert.IsFalse(ped.IsCrossing, "Pedestrian should have finished crossing.");
            Assert.AreEqual(PedestrianMood.Angry, ped.CurrentMood, "Pedestrian should still be Angry right after finishing crossing.");

            // Walk/dwell for 61 seconds without entering another red crosswalk (keep crosswalk open)
            for (int s = 0; s < 3050; s++)
            {
                if (ped.IsWaitingAtSignal)
                {
                    cw.UpdateSignalState(true);
                }
                ped.StepAgent(0.02f);
            }

            Assert.AreEqual(PedestrianMood.Neutral, ped.CurrentMood,
                "Post-crossing Angry expression must decay back to Neutral after ~60 seconds.");
        }

        [Test]
        public void RoundaboutOuterSidewalk_CurvedArc_PedestrianNeverStepsOntoAsphalt()
        {
            const float outerApronRadius = 17.5f;
            const float curbWidth = 0.25f;
            const float sidewalkCenterRadius = 18.875f; // Matches SmartCitySceneRebuilder
            const float asphaltSafeMinRadius = outerApronRadius + curbWidth; // 17.75 m
            const int arcNodes = 40; // 9-degree spacing

            GameObject netGo = new GameObject("RoundaboutSidewalkNet");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();

            for (int i = 0; i < arcNodes; i++)
            {
                float ang = (i / (float)arcNodes) * Mathf.PI * 2f;
                Vector3 pos = new Vector3(Mathf.Cos(ang) * sidewalkCenterRadius, 0.14f, Mathf.Sin(ang) * sidewalkCenterRadius);
                net.AddNode(pos, isPoi: (i % 10 == 0), poiLabel: i % 10 == 0 ? $"RB_POI_{i}" : "");
            }
            for (int i = 0; i < arcNodes; i++)
            {
                net.AddEdge(i, (i + 1) % arcNodes, isCrosswalk: false);
            }
            net.BuildEdgeLookup();

            List<PedestrianAgent> walkers = new List<PedestrianAgent>(4);
            for (int i = 0; i < 4; i++)
            {
                walkers.Add(CreateTestPedestrian(70 + i, net, i * 10));
            }

            float minRadiusObserved = float.MaxValue;
            for (int s = 0; s < 600; s++) // 12 seconds of walking around the curved ring
            {
                for (int i = 0; i < walkers.Count; i++)
                {
                    walkers[i].StepAgent(0.02f);
                    Vector3 p = walkers[i].transform.position;
                    float r = Mathf.Sqrt(p.x * p.x + p.z * p.z);
                    if (r < minRadiusObserved)
                    {
                        minRadiusObserved = r;
                    }
                }
            }

            Assert.GreaterOrEqual(minRadiusObserved, asphaltSafeMinRadius,
                $"Pedestrian stepped off roundabout sidewalk onto asphalt! Min radius was {minRadiusObserved:F3} m (must be >= {asphaltSafeMinRadius:F2} m).");
        }

        [Test]
        public void ParkingDriveway_VehicleYieldsZeroHit_WhenPedestrianCrossesDrivewayMouth()
        {
            LaneSegment lane = CreateStraightLane("L_Park", "Park_Corridor", new Vector3(0f, 0f, -20f), new Vector3(0f, 0f, 40f), 11.0f);

            GameObject lotGo = new GameObject("TestParkingLot");
            lotGo.transform.SetParent(_root.transform, false);
            ParkingLotZone lot = lotGo.AddComponent<ParkingLotZone>();
            lot.lotId = "LOT_EDGE_TEST";
            lot.connectedLaneId = lane.laneId;
            lot.laneEntryDistance = 20.0f; // z = 0
            lot.roadConnectionPoint = new Vector3(0f, 0f, 0f);
            lot.drivewayEntrancePoint = new Vector3(-9.0f, 0f, 0f);
            lot.aisleCenterPoint = new Vector3(-16.0f, 0f, 0f);
            lot.entryCurvePoints = new List<Vector3>
            {
                new Vector3(-3.0f, 0f, 0f),
                new Vector3(-6.0f, 0f, 0f),
                new Vector3(-9.0f, 0f, 0f)
            };
            lot.openStalls = new List<ParkingStallSlot>
            {
                new ParkingStallSlot
                {
                    worldPosition = new Vector3(-18.0f, 0f, 4.0f),
                    worldRotation = Quaternion.identity,
                    aisleApproachPosition = new Vector3(-16.0f, 0f, 4.0f)
                }
            };

            // Pick deterministic vehicleId that passes TryInitiateParking's (hash % 100 < 20) check
            int parkingVehId = 1;
            int lotHash = lot.lotId.GetHashCode();
            for (int candidate = 1; candidate < 200; candidate++)
            {
                int h = (candidate * 37 + lotHash) & 0x7FFFFFFF;
                if (h % 100 < 20)
                {
                    parkingVehId = candidate;
                    break;
                }
            }

            VehicleAgent veh = CreateTestVehicle(parkingVehId, lane, 18.0f, 5.0f, VehicleArchetype.Sedan);

            // Place pedestrian directly across the driveway mouth at (-5.2, 0.14, 0)
            GameObject netGo = new GameObject("DrivewayNet");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-5.2f, 0.14f, 0f));
            net.BuildEdgeLookup();
            PedestrianAgent ped = CreateTestPedestrian(81, net, n0);
            ped.transform.position = new Vector3(-5.2f, 0.14f, 0f);

            for (int s = 0; s < 150; s++) // 3.0 seconds
            {
                veh.StepAgent(0.02f);
            }

            float distToPed = Vector3.Distance(
                new Vector3(veh.transform.position.x, 0f, veh.transform.position.z),
                new Vector3(ped.transform.position.x, 0f, ped.transform.position.z));

            Assert.Greater(distToPed, veh.Length * 0.5f + 0.35f,
                $"Parking vehicle hit pedestrian crossing driveway mouth! Distance was {distToPed:F2} m.");
            Assert.Less(veh.Speed, 0.25f,
                "Parking vehicle should yield and stop before pedestrian crossing the driveway.");
        }

        [Test]
        public void Vehicle_YieldsForCrossingPedestrian_ThenResumesCleanly_NoDeadlock()
        {
            LaneSegment lane = CreateStraightLane("L_Resume", "Resume_Corridor", new Vector3(0f, 0f, -40f), new Vector3(0f, 0f, 50f), 12.0f);
            VehicleAgent veh = CreateTestVehicle(91, lane, 14.0f, 10.0f);

            GameObject netGo = new GameObject("ResumeNet");
            netGo.transform.SetParent(_root.transform, false);
            PedestrianNetwork net = netGo.AddComponent<PedestrianNetwork>();
            int n0 = net.AddNode(new Vector3(-4.0f, 0.14f, 0f));
            int n1 = net.AddNode(new Vector3(4.0f, 0.14f, 0f));
            PedestrianCrosswalk cw = CreateCrosswalk("Resume_Corridor");
            net.crosswalks.Add(cw);
            net.AddEdge(n0, n1, isCrosswalk: true, crosswalkIndex: 0);
            net.BuildEdgeLookup();

            PedestrianAgent ped = CreateTestPedestrian(92, net, n0);
            ped.transform.position = new Vector3(0f, 0.02f, 0f);
            cw.NotifyPedestrianEntered();

            // Phase 1: Vehicle stops cleanly for pedestrian in crosswalk
            for (int s = 0; s < 180; s++)
            {
                veh.StepAgent(0.02f);
            }
            Assert.Less(veh.Speed, 0.25f, "Vehicle should stop while pedestrian is crossing.");

            // Phase 2: Pedestrian finishes crossing and steps onto far sidewalk
            cw.NotifyPedestrianExited();
            ped.transform.position = new Vector3(6.5f, 0.14f, 0f);

            // Phase 3: Vehicle resumes accelerating with zero deadlock
            for (int s = 0; s < 150; s++)
            {
                veh.StepAgent(0.02f);
            }
            Assert.Greater(veh.Speed, 4.0f,
                $"Vehicle failed to resume after pedestrian cleared crosswalk! Speed was {veh.Speed:F2} m/s.");
        }

        [Test]
        public void SignalizedCrosswalk_WaitsForPedestrianPhase_AndHoldsCarsRedUntilClear()
        {
            LaneSegment inLane = CreateStraightLane("L_In", "EW", new Vector3(-30f, 0f, 0f), new Vector3(-6f, 0f, 0f));
            LaneSegment outStraight = CreateStraightLane("L_OutEW", "EW", new Vector3(6f, 0f, 0f), new Vector3(30f, 0f, 0f));
            LaneSegment outTurn = CreateStraightLane("L_OutNS", "NS", new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, 30f));

            GameObject connStraightGo = new GameObject("ConnStraight");
            connStraightGo.transform.SetParent(_root.transform, false);
            JunctionConnector connStraight = connStraightGo.AddComponent<JunctionConnector>();
            connStraight.connectorId = "C_Straight";
            connStraight.incomingLane = inLane;
            connStraight.outgoingLane = outStraight;
            connStraight.turnType = TurnType.Straight;
            connStraight.InitializeGeometry();

            GameObject connTurnGo = new GameObject("ConnTurn");
            connTurnGo.transform.SetParent(_root.transform, false);
            JunctionConnector connTurn = connTurnGo.AddComponent<JunctionConnector>();
            connTurn.connectorId = "C_TurnNS";
            connTurn.incomingLane = inLane;
            connTurn.outgoingLane = outTurn;
            connTurn.turnType = TurnType.Left;
            connTurn.InitializeGeometry();

            GameObject nodeGo = new GameObject("SignalizedNode");
            nodeGo.transform.SetParent(_root.transform, false);
            IntersectionNode node = nodeGo.AddComponent<IntersectionNode>();
            node.nodeId = "J_Test";
            node.isSignalized = true;
            node.incomingLanes.Add(inLane);
            node.outgoingLanes.Add(outStraight);
            node.outgoingLanes.Add(outTurn);
            node.connectors.Add(connStraight);
            node.connectors.Add(connTurn);

            GameObject ctrlGo = new GameObject("SignalController");
            ctrlGo.transform.SetParent(_root.transform, false);
            SignalController controller = ctrlGo.AddComponent<SignalController>();
            controller.intersectionNode = node;
            controller.DrivenExternally = true;
            controller.amberDuration = 0.2f;
            controller.allRedDuration = 0.2f;
            controller.pedestrianWalkWindowSeconds = 0.4f;
            controller.pedestrianPhaseMinIntervalSeconds = 0f;
            controller.phases = new List<SignalPhase>
            {
                new SignalPhase
                {
                    phaseId = "P_TurnNS_A",
                    allowedConnectors = new List<JunctionConnector> { connTurn },
                    fixedGreenDuration = 0.5f,
                    minGreen = 0.2f,
                    maxGreen = 1.0f
                },
                new SignalPhase
                {
                    phaseId = "P_TurnNS_B",
                    allowedConnectors = new List<JunctionConnector> { connTurn },
                    fixedGreenDuration = 0.5f,
                    minGreen = 0.2f,
                    maxGreen = 1.0f
                }
            };

            PedestrianCrosswalk cw = CreateCrosswalk("NS");
            cw.isSignalized = true;
            cw.signalController = controller;
            cw.crossingLength = 8.0f;

            controller.ResetSignalState();
            cw.UpdateSignalState(true);

            Assert.AreEqual(SignalAspect.Green, controller.CurrentAspect);
            Assert.AreEqual(SignalAspect.Green, connTurn.EffectiveAspect);
            Assert.AreEqual(PedestrianSignalAspect.DontWalk, cw.CurrentAspect,
                "Crosswalk must show Don't Walk while a conflicting car movement has green.");

            // A waiting pedestrian still cannot step off the curb during the conflicting car green.
            cw.RegisterWaitingPedestrian();
            cw.UpdateSignalState(true);
            Assert.AreEqual(PedestrianSignalAspect.DontWalk, cw.CurrentAspect,
                "Waiting must not override a conflicting vehicle green.");
            Assert.IsFalse(cw.CanPedestrianStartCrossingNow(),
                "Pedestrian must not start crossing while cars have green.");
            Assert.AreEqual(SignalAspect.Green, connTurn.EffectiveAspect,
                "Car green must stay green while the crosswalk is red.");

            // Advance through green -> amber -> all-red -> exclusive pedestrian phase.
            for (int i = 0; i < 60 && !controller.PedestrianPhaseActive; i++)
            {
                controller.StepControl(0.05f, i * 0.05f, null);
                cw.UpdateSignalState(true);
            }

            Assert.IsTrue(controller.PedestrianPhaseActive, "Waiting pedestrians should start an exclusive pedestrian phase.");
            Assert.AreEqual(SignalAspect.Red, controller.CurrentAspect, "All vehicles must be red during the pedestrian phase.");
            Assert.AreEqual(SignalAspect.Red, connTurn.EffectiveAspect);
            Assert.AreEqual(SignalAspect.Red, connStraight.EffectiveAspect);
            Assert.AreEqual(PedestrianSignalAspect.Walk, cw.CurrentAspect, "Crosswalk must show Walk during the pedestrian phase.");
            Assert.IsTrue(cw.CanPedestrianStartCrossingNow(), "Pedestrian should be allowed to start on Walk.");

            // Pedestrian steps into the crosswalk; the walk window ends but the person is still inside.
            cw.UnregisterWaitingPedestrian();
            cw.NotifyPedestrianEntered();
            for (int i = 0; i < 20; i++)
            {
                controller.StepControl(0.05f, 3.0f + i * 0.05f, null);
                cw.UpdateSignalState(true);
            }

            Assert.IsTrue(controller.PedestrianPhaseActive, "Controller must hold all-red until the crosswalk clears.");
            Assert.AreEqual(SignalAspect.Red, controller.CurrentAspect);
            Assert.AreEqual(SignalAspect.Red, connTurn.EffectiveAspect, "Conflicting car movement must stay red while a pedestrian is crossing.");
            Assert.AreEqual(PedestrianSignalAspect.FlashingDontWalk, cw.CurrentAspect);
            Assert.IsFalse(cw.CanPedestrianStartCrossingNow(), "No new pedestrian may start after the walk window closes.");

            // Pedestrian exits; next car green is released and the crosswalk returns to Don't Walk.
            cw.NotifyPedestrianExited();
            cw.UpdateSignalState(true);
            controller.StepControl(0.05f, 4.0f, null);
            cw.UpdateSignalState(true);

            Assert.IsFalse(controller.PedestrianPhaseActive, "Pedestrian phase should end after the crosswalk clears.");
            Assert.AreEqual(SignalAspect.Green, controller.CurrentAspect, "Next vehicle green should be released after clearance.");
            Assert.AreEqual(SignalAspect.Green, connTurn.EffectiveAspect);
            Assert.AreEqual(PedestrianSignalAspect.DontWalk, cw.CurrentAspect,
                "Crosswalk must return to Don't Walk when the next car green starts.");
        }
    }
}
