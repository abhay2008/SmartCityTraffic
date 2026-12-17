using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    public static class JunctionPhaseBuilder
    {
        public static List<SignalController> BuildAllSignalControllers(RoadGraph graph)
        {
            List<SignalController> controllers = new List<SignalController>();
            if (graph == null || graph.intersections == null)
            {
                return controllers;
            }

            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null || !node.isSignalized)
                {
                    continue;
                }

                SignalController controller = BuildForIntersection(node);
                if (controller != null)
                {
                    controllers.Add(controller);
                }
            }

            return controllers;
        }

        public static SignalController BuildForIntersection(IntersectionNode node)
        {
            if (node == null || !node.isSignalized)
            {
                return null;
            }

            SignalController controller = node.GetComponent<SignalController>();
            if (controller == null)
            {
                controller = node.gameObject.AddComponent<SignalController>();
            }

            controller.intersectionNode = node;
            controller.amberDuration = SignalController.DefaultAmberDuration;
            controller.allRedDuration = SignalController.DefaultAllRedDuration;
            controller.phases = BuildPhasesForNode(node);
            controller.ResetSignalState();
            return controller;
        }

        public static List<SignalPhase> BuildPhasesForNode(IntersectionNode node)
        {
            if (node == null)
            {
                return new List<SignalPhase>();
            }

            return node.nodeId switch
            {
                "J4_A" => BuildJ4APhases(node),
                "J4_B" => BuildJ4BPhases(node),
                "J4_C" => BuildJ4CPhases(node),
                "JT_1" => BuildJT1Phases(node),
                "JT_2" => BuildJT2Phases(node),
                _ => new List<SignalPhase>()
            };
        }

        private static List<SignalPhase> BuildJ4APhases(IntersectionNode node)
        {
            // Indian LHT conflict-free phasing:
            // Phase 0 EW_ThroughLeft (W->E, W->N curb-side left, E->W, E->S curb-side left)
            // Phase 1 EW_Right (W->S protected right, E->N protected right)
            // Phase 2 N_Approach (N->S, N->W, N->E)
            var p0 = CreatePhase("J4_A_P0", "EW_ThroughLeft", 16.0f);
            AddMatchingConnectors(p0, node, "C_W_J4A", "C_J4A_J4B", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_W_J4A", "C_JT1_J4A", TurnType.Left);
            AddMatchingConnectors(p0, node, "C_J4A_J4B", "C_W_J4A", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_J4A_J4B", "Seg_Bypass_SW", TurnType.Left);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("J4_A_P1", "EW_Right", 10.0f);
            AddMatchingConnectors(p1, node, "C_W_J4A", "Seg_Bypass_SW", TurnType.Right);
            AddMatchingConnectors(p1, node, "C_J4A_J4B", "C_JT1_J4A", TurnType.Right);
            p1.RebuildServedIncomingLanes();

            var p2 = CreatePhase("J4_A_P2", "N_Approach", 10.0f);
            AddMatchingConnectors(p2, node, "C_JT1_J4A", "Seg_Bypass_SW", TurnType.Straight);
            AddMatchingConnectors(p2, node, "C_JT1_J4A", "C_W_J4A", TurnType.Right);
            AddMatchingConnectors(p2, node, "C_JT1_J4A", "C_J4A_J4B", TurnType.Left);
            p2.RebuildServedIncomingLanes();

            return new List<SignalPhase> { p0, p1, p2 };
        }

        private static List<SignalPhase> BuildJ4BPhases(IntersectionNode node)
        {
            // Indian LHT conflict-free phasing (with N_Right and S_Right separated for >= 2.4 m clearance):
            // Phase 0 EW_ThroughLeft (W->E, W->N curb-side left, E->W, E->S curb-side left)
            // Phase 1 EW_Right (W->S protected right, E->N protected right)
            // Phase 2 NS_ThroughLeft (N->S, N->E curb-side left, S->N, S->W curb-side left)
            // Phase 3 N_Right (N->W)
            // Phase 4 S_Right (S->E)
            var p0 = CreatePhase("J4_B_P0", "EW_ThroughLeft", 14.0f);
            AddMatchingConnectors(p0, node, "C_J4A_J4B", "C_J4B_J4C", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_J4A_J4B", "C_J4B_RB1", TurnType.Left);
            AddMatchingConnectors(p0, node, "C_J4B_J4C", "C_J4A_J4B", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_J4B_J4C", "C_J4B_JT2", TurnType.Left);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("J4_B_P1", "EW_Right", 7.5f);
            AddMatchingConnectors(p1, node, "C_J4A_J4B", "C_J4B_JT2", TurnType.Right);
            AddMatchingConnectors(p1, node, "C_J4B_J4C", "C_J4B_RB1", TurnType.Right);
            p1.RebuildServedIncomingLanes();

            var p2 = CreatePhase("J4_B_P2", "NS_ThroughLeft", 9.5f);
            AddMatchingConnectors(p2, node, "C_J4B_RB1", "C_J4B_JT2", TurnType.Straight);
            AddMatchingConnectors(p2, node, "C_J4B_RB1", "C_J4B_J4C", TurnType.Left);
            AddMatchingConnectors(p2, node, "C_J4B_JT2", "C_J4B_RB1", TurnType.Straight);
            AddMatchingConnectors(p2, node, "C_J4B_JT2", "C_J4A_J4B", TurnType.Left);
            p2.RebuildServedIncomingLanes();

            var p3 = CreatePhase("J4_B_P3", "N_Right", 6.5f);
            AddMatchingConnectors(p3, node, "C_J4B_RB1", "C_J4A_J4B", TurnType.Right);
            p3.RebuildServedIncomingLanes();

            var p4 = CreatePhase("J4_B_P4", "S_Right", 6.5f);
            AddMatchingConnectors(p4, node, "C_J4B_JT2", "C_J4B_J4C", TurnType.Right);
            p4.RebuildServedIncomingLanes();

            return new List<SignalPhase> { p0, p1, p2, p3, p4 };
        }

        private static List<SignalPhase> BuildJ4CPhases(IntersectionNode node)
        {
            // SPEC 4.6:
            // Phase 0 EW_Through (W->E, E->W)
            // Phase 1 N_Approach (N->W, N->E)
            // Phase 2 S_Approach (S->E, S->W)
            var p0 = CreatePhase("J4_C_P0", "EW_Through", 15.0f);
            AddMatchingConnectors(p0, node, "C_J4B_J4C", "C_J4C_E", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_J4C_E", "C_J4B_J4C", TurnType.Straight);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("J4_C_P1", "N_Approach", 12.0f);
            AddMatchingConnectors(p1, node, "Seg_Relief_NE", "C_J4B_J4C", TurnType.Right);
            AddMatchingConnectors(p1, node, "Seg_Relief_NE", "C_J4C_E", TurnType.Left);
            p1.RebuildServedIncomingLanes();

            var p2 = CreatePhase("J4_C_P2", "S_Approach", 8.0f);
            AddMatchingConnectors(p2, node, "Seg_Loop_SE", "C_J4C_E", TurnType.Right);
            AddMatchingConnectors(p2, node, "Seg_Loop_SE", "C_J4B_J4C", TurnType.Left);
            p2.RebuildServedIncomingLanes();

            return new List<SignalPhase> { p0, p1, p2 };
        }

        private static List<SignalPhase> BuildJT1Phases(IntersectionNode node)
        {
            // SPEC 4.6:
            // Phase 0 W_Approach (W->E, W->S)
            // Phase 1 E_Left (E->S)
            // Phase 2 S_Right (S->E)
            var p0 = CreatePhase("JT_1_P0", "W_Approach", 16.0f);
            AddMatchingConnectors(p0, node, "Seg_Feeder_NW", "C_JT1_RB1", TurnType.Straight);
            AddMatchingConnectors(p0, node, "Seg_Feeder_NW", "C_JT1_J4A", TurnType.Right);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("JT_1_P1", "E_Left", 10.0f);
            AddMatchingConnectors(p1, node, "C_JT1_RB1", "C_JT1_J4A", TurnType.Left);
            p1.RebuildServedIncomingLanes();

            var p2 = CreatePhase("JT_1_P2", "S_Right", 10.0f);
            AddMatchingConnectors(p2, node, "C_JT1_J4A", "C_JT1_RB1", TurnType.Right);
            p2.RebuildServedIncomingLanes();

            return new List<SignalPhase> { p0, p1, p2 };
        }

        private static List<SignalPhase> BuildJT2Phases(IntersectionNode node)
        {
            // SPEC 4.6:
            // Phase 0 W_Approach (W->E, W->N)
            // Phase 1 N_Approach (N->E)
            var p0 = CreatePhase("JT_2_P0", "W_Approach", 16.0f);
            AddMatchingConnectors(p0, node, "Seg_Bypass_SW", "Seg_Loop_SE", TurnType.Straight);
            AddMatchingConnectors(p0, node, "Seg_Bypass_SW", "C_J4B_JT2", TurnType.Left);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("JT_2_P1", "N_Approach", 10.0f);
            AddMatchingConnectors(p1, node, "C_J4B_JT2", "Seg_Loop_SE", TurnType.Left);
            p1.RebuildServedIncomingLanes();

            return new List<SignalPhase> { p0, p1 };
        }

        private static SignalPhase CreatePhase(string phaseId, string phaseName, float fixedGreenDuration)
        {
            return new SignalPhase
            {
                phaseId = phaseId,
                phaseName = phaseName,
                fixedGreenDuration = fixedGreenDuration,
                minGreen = SignalController.DefaultMinGreen,
                maxGreen = SignalController.DefaultMaxGreen
            };
        }

        private static void AddMatchingConnectors(
            SignalPhase phase,
            IntersectionNode node,
            string incomingCorridorId,
            string outgoingCorridorId,
            TurnType turnType)
        {
            if (node == null || node.connectors == null)
            {
                return;
            }

            for (int i = 0; i < node.connectors.Count; i++)
            {
                JunctionConnector c = node.connectors[i];
                if (c == null || c.incomingLane == null || c.outgoingLane == null)
                {
                    continue;
                }

                if (c.incomingLane.corridorId == incomingCorridorId &&
                    c.outgoingLane.corridorId == outgoingCorridorId &&
                    c.turnType == turnType &&
                    !phase.allowedConnectors.Contains(c))
                {
                    phase.allowedConnectors.Add(c);
                }
            }
        }
    }
}
