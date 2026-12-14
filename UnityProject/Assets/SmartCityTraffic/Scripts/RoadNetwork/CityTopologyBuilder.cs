using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    public static class CityTopologyBuilder
    {
        public const float LaneWidth = 3.5f;
        public const float ClearanceFourWay = 12.5f;
        public const float ClearanceTJunction = 10.5f;
        public const float ClearanceRoundabout = 17.5f;
        public const float ClearanceGate = 0.0f;

        public const float RoundaboutCenterIslandRadius = 10.0f;
        public const float RoundaboutRingRadius = 14.0f;
        public const float RoundaboutOuterApronRadius = 17.5f;

        public static RoadGraph BuildInto(Transform root, CityTopologyMode mode = CityTopologyMode.CompactDistrictLHT)
        {
            if (root == null)
            {
                return null;
            }

            ClearChildren(root);

            if (mode == CityTopologyMode.BengaluruCBD)
            {
                return BengaluruTopologyLoader.BuildInto(root);
            }

            RoadGraph graph = root.GetComponent<RoadGraph>();
            if (graph == null)
            {
                graph = root.gameObject.AddComponent<RoadGraph>();
            }

            graph.topologyMode = CityTopologyMode.CompactDistrictLHT;
            graph.isLeftHandTraffic = true;
            graph.intersections.Clear();
            graph.gates.Clear();
            graph.lanes.Clear();
            graph.connectors.Clear();
            graph.corridors.Clear();
            graph.parks.Clear();

            Transform intersectionsRoot = CreateContainer(root, "Intersections");
            Transform gatesRoot = CreateContainer(root, "Gates");
            Transform lanesRoot = CreateContainer(root, "Lanes");
            Transform connectorsRoot = CreateContainer(root, "Connectors");

            // 1. Junction Nodes (SPEC 4.2)
            IntersectionNode j4A = CreateIntersection(graph, intersectionsRoot, "J4_A", IntersectionType.FourWay, new Vector3(-76f, 0f, -18f), ClearanceFourWay, true);
            IntersectionNode j4B = CreateIntersection(graph, intersectionsRoot, "J4_B", IntersectionType.FourWay, new Vector3(-6f, 0f, -8f), ClearanceFourWay, true);
            IntersectionNode j4C = CreateIntersection(graph, intersectionsRoot, "J4_C", IntersectionType.FourWay, new Vector3(74f, 0f, -20f), ClearanceFourWay, true);
            IntersectionNode jt1 = CreateIntersection(graph, intersectionsRoot, "JT_1", IntersectionType.TJunction, new Vector3(-64f, 0f, 44f), ClearanceTJunction, true);
            IntersectionNode jt2 = CreateIntersection(graph, intersectionsRoot, "JT_2", IntersectionType.TJunction, new Vector3(6f, 0f, -68f), ClearanceTJunction, true);
            IntersectionNode rb1 = CreateIntersection(graph, intersectionsRoot, "RB_1", IntersectionType.Roundabout, new Vector3(20f, 0f, 48f), ClearanceRoundabout, false);

            RoundaboutRing rbRing = rb1.gameObject.AddComponent<RoundaboutRing>();
            rbRing.centerPosition = rb1.centerPosition;
            rbRing.centerIslandRadius = RoundaboutCenterIslandRadius;
            rbRing.ringRadius = RoundaboutRingRadius;
            rbRing.outerApronRadius = RoundaboutOuterApronRadius;
            rbRing.isClockwise = true;
            rbRing.criticalGapMeters = 15.0f;
            rbRing.criticalTtcSeconds = 2.1f;
            rbRing.deadlockWaitThresholdSeconds = 18.0f;
            rbRing.deadlockImmediateClearMeters = 8.5f;
            rb1.roundaboutRing = rbRing;

            // 2. Boundary Gates (SPEC 4.3)
            BoundaryGate gateW = CreateGate(graph, gatesRoot, "Gate_W", new Vector3(-146f, 0f, -22f), true, true, "J4_A");
            BoundaryGate gateE = CreateGate(graph, gatesRoot, "Gate_E", new Vector3(146f, 0f, -22f), true, true, "J4_C");
            BoundaryGate gateNW = CreateGate(graph, gatesRoot, "Gate_NW", new Vector3(-140f, 0f, 48f), true, false, "JT_1");
            BoundaryGate gateN = CreateGate(graph, gatesRoot, "Gate_N", new Vector3(20f, 0f, 96f), true, true, "RB_1");

            // 3. Corridors & Lanes (SPEC 4.4)
            CorridorSegmentData cWJ4A = CreateCorridor(
                graph, lanesRoot, "C_W_J4A", "Gate_W", "J4_A", false, 2, 14.0f, 13.9f,
                ClearanceGate, ClearanceFourWay,
                new[] { P(-146f, -22f), P(-112f, -14f), P(-76f, -18f) });

            CorridorSegmentData cJ4AJ4B = CreateCorridor(
                graph, lanesRoot, "C_J4A_J4B", "J4_A", "J4_B", false, 2, 14.0f, 13.9f,
                ClearanceFourWay, ClearanceFourWay,
                new[] { P(-76f, -18f), P(-42f, -4f), P(-6f, -8f) });

            CorridorSegmentData cJ4BJ4C = CreateCorridor(
                graph, lanesRoot, "C_J4B_J4C", "J4_B", "J4_C", false, 2, 14.0f, 13.9f,
                ClearanceFourWay, ClearanceFourWay,
                new[] { P(-6f, -8f), P(34f, -20f), P(74f, -20f) });

            CorridorSegmentData cJ4CE = CreateCorridor(
                graph, lanesRoot, "C_J4C_E", "J4_C", "Gate_E", false, 2, 14.0f, 13.9f,
                ClearanceFourWay, ClearanceGate,
                new[] { P(74f, -20f), P(110f, -16f), P(146f, -22f) });

            CorridorSegmentData cJT1J4A = CreateCorridor(
                graph, lanesRoot, "C_JT1_J4A", "JT_1", "J4_A", false, 1, 7.0f, 11.1f,
                ClearanceTJunction, ClearanceFourWay,
                new[] { P(-64f, 44f), P(-74f, 14f), P(-76f, -18f) });

            CorridorSegmentData cJT1RB1 = CreateCorridor(
                graph, lanesRoot, "C_JT1_RB1", "JT_1", "RB_1", false, 1, 7.0f, 11.1f,
                ClearanceTJunction, ClearanceRoundabout,
                new[] { P(-64f, 44f), P(-22f, 56f), P(20f, 48f) });

            CorridorSegmentData cRB1N = CreateCorridor(
                graph, lanesRoot, "C_RB1_N", "RB_1", "Gate_N", false, 1, 7.0f, 11.1f,
                ClearanceRoundabout, ClearanceGate,
                new[] { P(20f, 48f), P(20f, 72f), P(20f, 96f) });

            CorridorSegmentData cJ4BRB1 = CreateCorridor(
                graph, lanesRoot, "C_J4B_RB1", "J4_B", "RB_1", false, 1, 7.0f, 11.1f,
                ClearanceFourWay, ClearanceRoundabout,
                new[] { P(-6f, -8f), P(4f, 22f), P(20f, 48f) });

            CorridorSegmentData cJ4BJT2 = CreateCorridor(
                graph, lanesRoot, "C_J4B_JT2", "J4_B", "JT_2", false, 1, 7.0f, 11.1f,
                ClearanceFourWay, ClearanceTJunction,
                new[] { P(-6f, -8f), P(-2f, -38f), P(6f, -68f) });

            // 4 Strategic One-Ways
            CorridorSegmentData segBypassSW = CreateCorridor(
                graph, lanesRoot, "Seg_Bypass_SW", "J4_A", "JT_2", true, 2, 7.0f, 13.9f,
                ClearanceFourWay, ClearanceTJunction,
                new[] { P(-76f, -18f), P(-66f, -64f), P(-28f, -74f), P(6f, -68f) });

            CorridorSegmentData segLoopSE = CreateCorridor(
                graph, lanesRoot, "Seg_Loop_SE", "JT_2", "J4_C", true, 2, 7.0f, 13.9f,
                ClearanceTJunction, ClearanceFourWay,
                new[] { P(6f, -68f), P(48f, -72f), P(76f, -52f), P(74f, -20f) });

            CorridorSegmentData segFeederNW = CreateCorridor(
                graph, lanesRoot, "Seg_Feeder_NW", "Gate_NW", "JT_1", true, 1, 4.2f, 11.1f,
                ClearanceGate, ClearanceTJunction,
                new[] { P(-140f, 48f), P(-102f, 52f), P(-64f, 44f) });

            CorridorSegmentData segReliefNE = CreateCorridor(
                graph, lanesRoot, "Seg_Relief_NE", "RB_1", "J4_C", true, 1, 4.2f, 12.5f,
                ClearanceRoundabout, ClearanceFourWay,
                new[] { P(20f, 48f), P(68f, 38f), P(78f, 10f), P(74f, -20f) });

            // 4. Roundabout RB_1 4 Clockwise Circulating Arcs (Indian LHT, r = 14.0 m)
            float thetaN = AngleAround(rb1.centerPosition, cRB1N.trimmedCenterlinePoints[0]);
            float thetaSE = EnsureLesserAngle(AngleAround(rb1.centerPosition, segReliefNE.trimmedCenterlinePoints[0]), thetaN);
            float thetaSW = EnsureLesserAngle(AngleAround(rb1.centerPosition, cJ4BRB1.trimmedCenterlinePoints[cJ4BRB1.trimmedCenterlinePoints.Length - 1]), thetaSE);
            float thetaW = EnsureLesserAngle(AngleAround(rb1.centerPosition, cJT1RB1.trimmedCenterlinePoints[cJT1RB1.trimmedCenterlinePoints.Length - 1]), thetaSW);
            float thetaNPrev = thetaN - Mathf.PI * 2f;

            const float halfMouthRad = 0.125f;
            LaneSegment arcNSE = CreateRoundaboutArc(graph, lanesRoot, rb1, "RB1_Arc_N_SE", thetaN - halfMouthRad, thetaSE + halfMouthRad);
            LaneSegment arcSESW = CreateRoundaboutArc(graph, lanesRoot, rb1, "RB1_Arc_SE_SW", thetaSE - halfMouthRad, thetaSW + halfMouthRad);
            LaneSegment arcSWW = CreateRoundaboutArc(graph, lanesRoot, rb1, "RB1_Arc_SW_W", thetaSW - halfMouthRad, thetaW + halfMouthRad);
            LaneSegment arcWN = CreateRoundaboutArc(graph, lanesRoot, rb1, "RB1_Arc_W_N", thetaW - halfMouthRad, thetaNPrev + halfMouthRad);

            rbRing.circulatingArcs.Add(arcNSE);
            rbRing.circulatingArcs.Add(arcSESW);
            rbRing.circulatingArcs.Add(arcSWW);
            rbRing.circulatingArcs.Add(arcWN);

            // 5. Junction Connectors (SPEC 4.5 & 4.6)

            // --- J4_A ---
            // W -> E (Straight)
            CreateConnector(graph, connectorsRoot, j4A, cWJ4A.forwardLanes[0], cJ4AJ4B.forwardLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, j4A, cWJ4A.forwardLanes[1], cJ4AJ4B.forwardLanes[1], TurnType.Straight, 13.9f, true);
            // W -> N (Left from outermost left lane [1])
            CreateConnector(graph, connectorsRoot, j4A, cWJ4A.forwardLanes[1], cJT1J4A.reverseLanes[0], TurnType.Left, 8.5f, true);
            // W -> S (Right from innermost centerline lane [0])
            CreateConnector(graph, connectorsRoot, j4A, cWJ4A.forwardLanes[0], segBypassSW.forwardLanes[1], TurnType.Right, 9.5f, true);
            // E -> W (Straight)
            CreateConnector(graph, connectorsRoot, j4A, cJ4AJ4B.reverseLanes[0], cWJ4A.reverseLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, j4A, cJ4AJ4B.reverseLanes[1], cWJ4A.reverseLanes[1], TurnType.Straight, 13.9f, true);
            // E -> N (Right from innermost centerline lane [0])
            CreateConnector(graph, connectorsRoot, j4A, cJ4AJ4B.reverseLanes[0], cJT1J4A.reverseLanes[0], TurnType.Right, 8.5f, true);
            // E -> S (Left from outermost left lane [1] fan-out to Seg_Bypass_SW[0] & [1])
            CreateConnector(graph, connectorsRoot, j4A, cJ4AJ4B.reverseLanes[1], segBypassSW.forwardLanes[0], TurnType.Left, 9.0f, true);
            CreateConnector(graph, connectorsRoot, j4A, cJ4AJ4B.reverseLanes[1], segBypassSW.forwardLanes[1], TurnType.Left, 9.0f, true);
            // N -> S (Straight, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4A, cJT1J4A.forwardLanes[0], segBypassSW.forwardLanes[0], TurnType.Straight, 11.1f, true);
            CreateConnector(graph, connectorsRoot, j4A, cJT1J4A.forwardLanes[0], segBypassSW.forwardLanes[1], TurnType.Straight, 11.1f, true);
            // N -> W (Right, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4A, cJT1J4A.forwardLanes[0], cWJ4A.reverseLanes[0], TurnType.Right, 8.5f, true);
            CreateConnector(graph, connectorsRoot, j4A, cJT1J4A.forwardLanes[0], cWJ4A.reverseLanes[1], TurnType.Right, 8.5f, true);
            // N -> E (Left, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4A, cJT1J4A.forwardLanes[0], cJ4AJ4B.forwardLanes[0], TurnType.Left, 8.5f, true);
            CreateConnector(graph, connectorsRoot, j4A, cJT1J4A.forwardLanes[0], cJ4AJ4B.forwardLanes[1], TurnType.Left, 8.5f, true);

            // --- J4_B ---
            // W -> E (Straight)
            CreateConnector(graph, connectorsRoot, j4B, cJ4AJ4B.forwardLanes[0], cJ4BJ4C.forwardLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, j4B, cJ4AJ4B.forwardLanes[1], cJ4BJ4C.forwardLanes[1], TurnType.Straight, 13.9f, true);
            // W -> N (Left from outermost left lane [1])
            CreateConnector(graph, connectorsRoot, j4B, cJ4AJ4B.forwardLanes[1], cJ4BRB1.forwardLanes[0], TurnType.Left, 8.5f, true);
            // W -> S (Right from innermost centerline lane [0])
            CreateConnector(graph, connectorsRoot, j4B, cJ4AJ4B.forwardLanes[0], cJ4BJT2.forwardLanes[0], TurnType.Right, 8.5f, true);
            // E -> W (Straight)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJ4C.reverseLanes[0], cJ4AJ4B.reverseLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJ4C.reverseLanes[1], cJ4AJ4B.reverseLanes[1], TurnType.Straight, 13.9f, true);
            // E -> S (Left from outermost left lane [1])
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJ4C.reverseLanes[1], cJ4BJT2.forwardLanes[0], TurnType.Left, 8.5f, true);
            // E -> N (Right from innermost centerline lane [0])
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJ4C.reverseLanes[0], cJ4BRB1.forwardLanes[0], TurnType.Right, 8.5f, true);
            // N -> S (Straight)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BRB1.reverseLanes[0], cJ4BJT2.forwardLanes[0], TurnType.Straight, 11.1f, true);
            // N -> W (Right, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BRB1.reverseLanes[0], cJ4AJ4B.reverseLanes[0], TurnType.Right, 8.5f, true);
            CreateConnector(graph, connectorsRoot, j4B, cJ4BRB1.reverseLanes[0], cJ4AJ4B.reverseLanes[1], TurnType.Right, 8.5f, true);
            // N -> E (Left, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BRB1.reverseLanes[0], cJ4BJ4C.forwardLanes[0], TurnType.Left, 8.5f, true);
            CreateConnector(graph, connectorsRoot, j4B, cJ4BRB1.reverseLanes[0], cJ4BJ4C.forwardLanes[1], TurnType.Left, 8.5f, true);
            // S -> N (Straight)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJT2.reverseLanes[0], cJ4BRB1.forwardLanes[0], TurnType.Straight, 11.1f, true);
            // S -> E (Right, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJT2.reverseLanes[0], cJ4BJ4C.forwardLanes[0], TurnType.Right, 8.5f, true);
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJT2.reverseLanes[0], cJ4BJ4C.forwardLanes[1], TurnType.Right, 8.5f, true);
            // S -> W (Left, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJT2.reverseLanes[0], cJ4AJ4B.reverseLanes[0], TurnType.Left, 8.5f, true);
            CreateConnector(graph, connectorsRoot, j4B, cJ4BJT2.reverseLanes[0], cJ4AJ4B.reverseLanes[1], TurnType.Left, 8.5f, true);

            // --- J4_C ---
            // W -> E (Straight)
            CreateConnector(graph, connectorsRoot, j4C, cJ4BJ4C.forwardLanes[0], cJ4CE.forwardLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, j4C, cJ4BJ4C.forwardLanes[1], cJ4CE.forwardLanes[1], TurnType.Straight, 13.9f, true);
            // E -> W (Straight)
            CreateConnector(graph, connectorsRoot, j4C, cJ4CE.reverseLanes[0], cJ4BJ4C.reverseLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, j4C, cJ4CE.reverseLanes[1], cJ4BJ4C.reverseLanes[1], TurnType.Straight, 13.9f, true);
            // N -> W (Right, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4C, segReliefNE.forwardLanes[0], cJ4BJ4C.reverseLanes[0], TurnType.Right, 9.0f, true);
            CreateConnector(graph, connectorsRoot, j4C, segReliefNE.forwardLanes[0], cJ4BJ4C.reverseLanes[1], TurnType.Right, 9.0f, true);
            // N -> E (Left, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, j4C, segReliefNE.forwardLanes[0], cJ4CE.forwardLanes[0], TurnType.Left, 9.0f, true);
            CreateConnector(graph, connectorsRoot, j4C, segReliefNE.forwardLanes[0], cJ4CE.forwardLanes[1], TurnType.Left, 9.0f, true);
            // S -> E (Right)
            CreateConnector(graph, connectorsRoot, j4C, segLoopSE.forwardLanes[1], cJ4CE.forwardLanes[1], TurnType.Right, 9.5f, true);
            // S -> W (Left)
            CreateConnector(graph, connectorsRoot, j4C, segLoopSE.forwardLanes[0], cJ4BJ4C.reverseLanes[0], TurnType.Left, 9.0f, true);

            // --- JT_1 ---
            // W -> E (Straight)
            CreateConnector(graph, connectorsRoot, jt1, segFeederNW.forwardLanes[0], cJT1RB1.forwardLanes[0], TurnType.Straight, 11.1f, true);
            // W -> S (Right)
            CreateConnector(graph, connectorsRoot, jt1, segFeederNW.forwardLanes[0], cJT1J4A.forwardLanes[0], TurnType.Right, 8.5f, true);
            // E -> S (Left)
            CreateConnector(graph, connectorsRoot, jt1, cJT1RB1.reverseLanes[0], cJT1J4A.forwardLanes[0], TurnType.Left, 8.5f, true);
            // S -> E (Right)
            CreateConnector(graph, connectorsRoot, jt1, cJT1J4A.reverseLanes[0], cJT1RB1.forwardLanes[0], TurnType.Right, 8.5f, true);

            // --- JT_2 ---
            // W -> E (Straight 2-lane->2-lane)
            CreateConnector(graph, connectorsRoot, jt2, segBypassSW.forwardLanes[0], segLoopSE.forwardLanes[0], TurnType.Straight, 13.9f, true);
            CreateConnector(graph, connectorsRoot, jt2, segBypassSW.forwardLanes[1], segLoopSE.forwardLanes[1], TurnType.Straight, 13.9f, true);
            // W -> N (Left)
            CreateConnector(graph, connectorsRoot, jt2, segBypassSW.forwardLanes[0], cJ4BJT2.reverseLanes[0], TurnType.Left, 8.5f, true);
            // N -> E (Left, 1->2 fan-out)
            CreateConnector(graph, connectorsRoot, jt2, cJ4BJT2.forwardLanes[0], segLoopSE.forwardLanes[0], TurnType.Left, 9.0f, true);
            CreateConnector(graph, connectorsRoot, jt2, cJ4BJT2.forwardLanes[0], segLoopSE.forwardLanes[1], TurnType.Left, 9.0f, true);

            // --- RB_1 (Unsignalized Yield-on-Entry Clockwise LHT Roundabout) ---
            // Entry connectors (nearside Left turn into clockwise ring)
            CreateConnector(graph, connectorsRoot, rb1, cRB1N.reverseLanes[0], arcNSE, TurnType.Left, 8.5f, false, true, true, false);
            CreateConnector(graph, connectorsRoot, rb1, cJT1RB1.forwardLanes[0], arcWN, TurnType.Left, 8.5f, false, true, true, false);
            CreateConnector(graph, connectorsRoot, rb1, cJ4BRB1.forwardLanes[0], arcSWW, TurnType.Left, 8.5f, false, true, true, false);

            // Circulating clockwise continuation connectors
            CreateConnector(graph, connectorsRoot, rb1, arcNSE, arcSESW, TurnType.Straight, 9.5f, false, true, false, false);
            CreateConnector(graph, connectorsRoot, rb1, arcSESW, arcSWW, TurnType.Straight, 9.5f, false, true, false, false);
            CreateConnector(graph, connectorsRoot, rb1, arcSWW, arcWN, TurnType.Straight, 9.5f, false, true, false, false);
            CreateConnector(graph, connectorsRoot, rb1, arcWN, arcNSE, TurnType.Straight, 9.5f, false, true, false, false);

            // Exit connectors (nearside Left turn out of clockwise ring)
            CreateConnector(graph, connectorsRoot, rb1, arcNSE, segReliefNE.forwardLanes[0], TurnType.Left, 9.5f, false, true, false, true);
            CreateConnector(graph, connectorsRoot, rb1, arcSESW, cJ4BRB1.reverseLanes[0], TurnType.Left, 9.0f, false, true, false, true);
            CreateConnector(graph, connectorsRoot, rb1, arcSWW, cJT1RB1.reverseLanes[0], TurnType.Left, 9.0f, false, true, false, true);
            CreateConnector(graph, connectorsRoot, rb1, arcWN, cRB1N.forwardLanes[0], TurnType.Left, 9.0f, false, true, false, true);

            graph.RebuildLookup();
            return graph;
        }

        private static Vector3 P(float x, float z) => new Vector3(x, 0f, z);

        private static float AngleAround(Vector3 center, Vector3 pt)
        {
            return Mathf.Atan2(pt.z - center.z, pt.x - center.x);
        }

        private static float EnsureLesserAngle(float angleRad, float referenceRad)
        {
            const float twoPi = Mathf.PI * 2f;
            float adjusted = angleRad;
            while (adjusted >= referenceRad)
            {
                adjusted -= twoPi;
            }

            while (adjusted + twoPi < referenceRad)
            {
                adjusted += twoPi;
            }

            return adjusted;
        }

        private static Transform CreateContainer(Transform parent, string name)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = Vector3.zero;
            go.transform.localRotation = Quaternion.identity;
            return go.transform;
        }

        private static IntersectionNode CreateIntersection(
            RoadGraph graph,
            Transform parent,
            string nodeId,
            IntersectionType type,
            Vector3 center,
            float clearance,
            bool isSignalized)
        {
            GameObject go = new GameObject(nodeId);
            go.transform.SetParent(parent, false);
            go.transform.position = center;

            IntersectionNode node = go.AddComponent<IntersectionNode>();
            node.nodeId = nodeId;
            node.intersectionType = type;
            node.centerPosition = center;
            node.clearanceRadius = clearance;
            node.isSignalized = isSignalized;

            graph.intersections.Add(node);
            return node;
        }

        private static BoundaryGate CreateGate(
            RoadGraph graph,
            Transform parent,
            string gateId,
            Vector3 center,
            bool isSpawner,
            bool isSink,
            string connectedNodeId)
        {
            GameObject go = new GameObject(gateId);
            go.transform.SetParent(parent, false);
            go.transform.position = center;

            BoundaryGate gate = go.AddComponent<BoundaryGate>();
            gate.gateId = gateId;
            gate.centerPosition = center;
            gate.isSpawner = isSpawner;
            gate.isSink = isSink;
            gate.connectedNodeId = connectedNodeId;

            graph.gates.Add(gate);
            return gate;
        }

        private static CorridorSegmentData CreateCorridor(
            RoadGraph graph,
            Transform lanesRoot,
            string corridorId,
            string fromId,
            string toId,
            bool isOneWay,
            int lanesPerDir,
            float roadWidth,
            float speedLimit,
            float trimStart,
            float trimEnd,
            Vector3[] controlPoints)
        {
            CorridorSegmentData corridor = new CorridorSegmentData
            {
                corridorId = corridorId,
                fromNodeId = fromId,
                toNodeId = toId,
                isOneWay = isOneWay,
                lanesPerDirection = lanesPerDir,
                laneWidth = LaneWidth,
                roadWidth = roadWidth,
                speedLimit = speedLimit,
                trimStartMeters = trimStart,
                trimEndMeters = trimEnd,
                controlPoints = controlPoints,
                trimmedCenterlinePoints = RoadSplineUtility.SampleTrimmedOffsetPath(controlPoints, trimStart, trimEnd, 0f, false, 48)
            };

            // Forward lanes (fromId -> toId), shifted LEFT for Indian LHT
            for (int laneIdx = 0; laneIdx < lanesPerDir; laneIdx++)
            {
                float offsetRight;
                if (isOneWay)
                {
                    offsetRight = lanesPerDir == 1 ? 0f : (laneIdx == 0 ? -LaneWidth * 0.5f : LaneWidth * 0.5f);
                }
                else
                {
                    offsetRight = -(laneIdx + 0.5f) * LaneWidth;
                }

                Vector3[] pts = RoadSplineUtility.SampleTrimmedOffsetPath(controlPoints, trimStart, trimEnd, offsetRight, false, 48);
                string laneId = isOneWay
                    ? $"{corridorId}_L{laneIdx}"
                    : $"{corridorId}_Fwd_L{laneIdx}";

                LaneSegment lane = CreateLaneSegment(
                    graph, lanesRoot, laneId, corridorId, laneIdx, lanesPerDir,
                    speedLimit, isOneWay, false, fromId, toId, pts);
                corridor.forwardLanes.Add(lane);
            }

            // Reverse lanes (toId -> fromId) for 2-way roads, shifted LEFT of reverse travel direction
            if (!isOneWay)
            {
                for (int laneIdx = 0; laneIdx < lanesPerDir; laneIdx++)
                {
                    float offsetRight = -(laneIdx + 0.5f) * LaneWidth;
                    Vector3[] pts = RoadSplineUtility.SampleTrimmedOffsetPath(controlPoints, trimStart, trimEnd, offsetRight, true, 48);
                    string laneId = $"{corridorId}_Rev_L{laneIdx}";

                    LaneSegment lane = CreateLaneSegment(
                        graph, lanesRoot, laneId, corridorId, laneIdx, lanesPerDir,
                        speedLimit, false, false, toId, fromId, pts);
                    corridor.reverseLanes.Add(lane);
                }
            }

            graph.corridors.Add(corridor);
            return corridor;
        }

        private static LaneSegment CreateRoundaboutArc(
            RoadGraph graph,
            Transform lanesRoot,
            IntersectionNode rbNode,
            string laneId,
            float startAngleRad,
            float endAngleRad)
        {
            Vector3[] pts = RoadSplineUtility.SampleCircularArcCW(
                rbNode.centerPosition, RoundaboutRingRadius, startAngleRad, endAngleRad, 24);

            LaneSegment arc = CreateLaneSegment(
                graph, lanesRoot, laneId, "RB_1_Ring", 0, 1,
                9.5f, true, true, rbNode.nodeId, rbNode.nodeId, pts);
            return arc;
        }

        private static LaneSegment CreateLaneSegment(
            RoadGraph graph,
            Transform lanesRoot,
            string laneId,
            string corridorId,
            int laneIndex,
            int laneCountInDir,
            float speedLimit,
            bool isOneWay,
            bool isRoundaboutArc,
            string fromId,
            string toId,
            Vector3[] worldPoints)
        {
            GameObject go = new GameObject(laneId);
            go.transform.SetParent(lanesRoot, false);
            go.transform.position = worldPoints != null && worldPoints.Length > 0 ? worldPoints[0] : Vector3.zero;

            LaneSegment lane = go.AddComponent<LaneSegment>();
            lane.laneId = laneId;
            lane.corridorId = corridorId;
            lane.laneIndex = laneIndex;
            lane.laneCountInDirection = laneCountInDir;
            lane.laneWidth = LaneWidth;
            lane.speedLimit = speedLimit;
            lane.isOneWay = isOneWay;
            lane.isRoundaboutArc = isRoundaboutArc;
            lane.fromNodeId = fromId;
            lane.toNodeId = toId;
            lane.InitializeGeometry(worldPoints);

            LoopDetector detector = go.AddComponent<LoopDetector>();
            detector.laneSegment = lane;
            detector.ResetDetector();
            lane.loopDetector = detector;

            // Wire node/gate references
            BoundaryGate fromGate = FindGate(graph.gates, fromId);
            if (fromGate != null)
            {
                lane.isSpawnerLane = true;
                fromGate.outgoingSpawnerLanes.Add(lane);
            }
            else
            {
                IntersectionNode fromNode = FindIntersection(graph.intersections, fromId);
                if (fromNode != null && !isRoundaboutArc)
                {
                    fromNode.outgoingLanes.Add(lane);
                }
            }

            BoundaryGate toGate = FindGate(graph.gates, toId);
            if (toGate != null)
            {
                lane.isSinkLane = true;
                toGate.incomingSinkLanes.Add(lane);
            }
            else
            {
                IntersectionNode toNode = FindIntersection(graph.intersections, toId);
                if (toNode != null && !isRoundaboutArc)
                {
                    toNode.incomingLanes.Add(lane);
                }
            }

            graph.lanes.Add(lane);
            return lane;
        }

        private static JunctionConnector CreateConnector(
            RoadGraph graph,
            Transform connectorsRoot,
            IntersectionNode node,
            LaneSegment incoming,
            LaneSegment outgoing,
            TurnType turnType,
            float speedLimit,
            bool isSignalized,
            bool isRoundaboutConnector = false,
            bool isRoundaboutEntry = false,
            bool isRoundaboutExit = false)
        {
            string connectorId = $"{node.nodeId}__{incoming.laneId}__TO__{outgoing.laneId}";
            GameObject go = new GameObject(connectorId);
            go.transform.SetParent(connectorsRoot, false);
            go.transform.position = incoming.EndPoint;

            JunctionConnector connector = go.AddComponent<JunctionConnector>();
            connector.connectorId = connectorId;
            connector.intersectionNode = node;
            connector.incomingLane = incoming;
            connector.outgoingLane = outgoing;
            connector.turnType = turnType;
            connector.speedLimit = speedLimit;
            connector.isSignalized = isSignalized;
            connector.isRoundaboutConnector = isRoundaboutConnector;
            connector.isRoundaboutEntry = isRoundaboutEntry;
            connector.isRoundaboutExit = isRoundaboutExit;
            connector.currentAspect = isSignalized ? SignalAspect.Red : SignalAspect.Green;
            connector.InitializeGeometry(16);

            incoming.outgoingConnectors.Add(connector);
            outgoing.incomingConnectors.Add(connector);
            node.connectors.Add(connector);
            graph.connectors.Add(connector);
            return connector;
        }

        private static BoundaryGate FindGate(List<BoundaryGate> gates, string id)
        {
            for (int i = 0; i < gates.Count; i++)
            {
                if (gates[i] != null && gates[i].gateId == id)
                {
                    return gates[i];
                }
            }

            return null;
        }

        private static IntersectionNode FindIntersection(List<IntersectionNode> nodes, string id)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] != null && nodes[i].nodeId == id)
                {
                    return nodes[i];
                }
            }

            return null;
        }

        private static void ClearChildren(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                GameObject child = root.GetChild(i).gameObject;
                if (Application.isPlaying)
                {
                    Object.Destroy(child);
                }
                else
                {
                    Object.DestroyImmediate(child);
                }
            }
        }
    }
}
