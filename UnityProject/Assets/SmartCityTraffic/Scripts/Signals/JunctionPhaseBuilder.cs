using System;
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

            List<SignalPhase> builtPhases = BuildPhasesForNode(node);
            if (builtPhases == null || builtPhases.Count <= 1)
            {
                // Single-phase merges or isolated nodes stay unsignalized (free flow)
                node.isSignalized = false;
                for (int i = 0; i < node.connectors.Count; i++)
                {
                    if (node.connectors[i] != null)
                    {
                        node.connectors[i].isSignalized = false;
                        node.connectors[i].currentAspect = SignalAspect.Green;
                    }
                }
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
            controller.phases = builtPhases;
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
                "J4_A" => BuildJ4APhasesLHT(node),
                "J4_B" => BuildJ4BPhasesLHT(node),
                "J4_C" => BuildJ4CPhasesLHT(node),
                "JT_1" => BuildJT1PhasesLHT(node),
                "JT_2" => BuildJT2PhasesLHT(node),
                _ => BuildAutomaticLhtPhases(node)
            };
        }

        private static List<SignalPhase> BuildJ4APhasesLHT(IntersectionNode node)
        {
            // LHT: Straight + Nearside Left paired; Protected Right turns separated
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

            return EnsureAllConnectorsConflictFree(node, new List<SignalPhase> { p0, p1, p2 });
        }

        private static List<SignalPhase> BuildJ4BPhasesLHT(IntersectionNode node)
        {
            // LHT: Straight + Nearside Left paired; Protected Right turns separated
            var p0 = CreatePhase("J4_B_P0", "EW_ThroughLeft", 16.0f);
            AddMatchingConnectors(p0, node, "C_J4A_J4B", "C_J4B_J4C", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_J4A_J4B", "C_J4B_RB1", TurnType.Left);
            AddMatchingConnectors(p0, node, "C_J4B_J4C", "C_J4A_J4B", TurnType.Straight);
            AddMatchingConnectors(p0, node, "C_J4B_J4C", "C_J4B_JT2", TurnType.Left);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("J4_B_P1", "EW_Right", 10.0f);
            AddMatchingConnectors(p1, node, "C_J4A_J4B", "C_J4B_JT2", TurnType.Right);
            AddMatchingConnectors(p1, node, "C_J4B_J4C", "C_J4B_RB1", TurnType.Right);
            p1.RebuildServedIncomingLanes();

            var p2 = CreatePhase("J4_B_P2", "NS_ThroughLeft", 10.0f);
            AddMatchingConnectors(p2, node, "C_J4B_RB1", "C_J4B_JT2", TurnType.Straight);
            AddMatchingConnectors(p2, node, "C_J4B_RB1", "C_J4B_J4C", TurnType.Left);
            AddMatchingConnectors(p2, node, "C_J4B_JT2", "C_J4B_RB1", TurnType.Straight);
            AddMatchingConnectors(p2, node, "C_J4B_JT2", "C_J4A_J4B", TurnType.Left);
            p2.RebuildServedIncomingLanes();

            var p3 = CreatePhase("J4_B_P3", "N_Right", 10.0f);
            AddMatchingConnectors(p3, node, "C_J4B_RB1", "C_J4A_J4B", TurnType.Right);
            p3.RebuildServedIncomingLanes();

            var p4 = CreatePhase("J4_B_P4", "S_Right", 10.0f);
            AddMatchingConnectors(p4, node, "C_J4B_JT2", "C_J4B_J4C", TurnType.Right);
            p4.RebuildServedIncomingLanes();

            return EnsureAllConnectorsConflictFree(node, new List<SignalPhase> { p0, p1, p2, p3, p4 });
        }

        private static List<SignalPhase> BuildJ4CPhasesLHT(IntersectionNode node)
        {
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

            return EnsureAllConnectorsConflictFree(node, new List<SignalPhase> { p0, p1, p2 });
        }

        private static List<SignalPhase> BuildJT1PhasesLHT(IntersectionNode node)
        {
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

            return EnsureAllConnectorsConflictFree(node, new List<SignalPhase> { p0, p1, p2 });
        }

        private static List<SignalPhase> BuildJT2PhasesLHT(IntersectionNode node)
        {
            var p0 = CreatePhase("JT_2_P0", "W_Approach", 16.0f);
            AddMatchingConnectors(p0, node, "Seg_Bypass_SW", "Seg_Loop_SE", TurnType.Straight);
            AddMatchingConnectors(p0, node, "Seg_Bypass_SW", "C_J4B_JT2", TurnType.Left);
            p0.RebuildServedIncomingLanes();

            var p1 = CreatePhase("JT_2_P1", "N_Approach", 10.0f);
            AddMatchingConnectors(p1, node, "C_J4B_JT2", "Seg_Loop_SE", TurnType.Left);
            p1.RebuildServedIncomingLanes();

            return EnsureAllConnectorsConflictFree(node, new List<SignalPhase> { p0, p1 });
        }

        /// <summary>
        /// Automatically partitions an arbitrary N-way Bengaluru CBD intersection's connectors
        /// into conflict-free LHT phases (opposing Straight+Left corridors + protected Right turns).
        /// </summary>
        public static List<SignalPhase> BuildAutomaticLhtPhases(IntersectionNode node)
        {
            var phases = new List<SignalPhase>();
            if (node == null || node.connectors == null || node.connectors.Count == 0)
            {
                return phases;
            }

            // Collect signalized connectors ordered: Straight & Left first (grouped by opposing corridor axis), then Right turns.
            var straightLeft = new List<JunctionConnector>();
            var rightTurns = new List<JunctionConnector>();
            for (int i = 0; i < node.connectors.Count; i++)
            {
                JunctionConnector c = node.connectors[i];
                if (c == null || c.incomingLane == null || c.outgoingLane == null)
                {
                    continue;
                }

                if (c.turnType == TurnType.Right)
                {
                    rightTurns.Add(c);
                }
                else
                {
                    straightLeft.Add(c);
                }
            }

            // Sort Straight+Left by axis angle mod PI so opposing approaches naturally cluster into the same phase.
            straightLeft.Sort((a, b) =>
            {
                float angA = GetAxisAngle0ToPi(a.incomingLane.EndTangent);
                float angB = GetAxisAngle0ToPi(b.incomingLane.EndTangent);
                int cmp = angA.CompareTo(angB);
                return cmp != 0 ? cmp : ((int)a.turnType).CompareTo((int)b.turnType);
            });

            int phaseCounter = 0;
            AssignConnectorsGreedy(node, straightLeft, phases, ref phaseCounter, "ThroughLeft", 16.0f);
            AssignConnectorsGreedy(node, rightTurns, phases, ref phaseCounter, "RightTurn", 10.0f);

            for (int i = 0; i < phases.Count; i++)
            {
                phases[i].RebuildServedIncomingLanes();
            }

            return phases;
        }

        private static void AssignConnectorsGreedy(
            IntersectionNode node,
            List<JunctionConnector> candidates,
            List<SignalPhase> phases,
            ref int phaseCounter,
            string labelPrefix,
            float fixedGreen)
        {
            for (int i = 0; i < candidates.Count; i++)
            {
                JunctionConnector c = candidates[i];
                if (c == null) continue;

                SignalPhase targetPhase = null;
                for (int p = 0; p < phases.Count; p++)
                {
                    if (IsCompatibleWithPhase(c, phases[p]))
                    {
                        targetPhase = phases[p];
                        break;
                    }
                }

                if (targetPhase == null)
                {
                    string roadTag = !string.IsNullOrEmpty(c.incomingLane.roadName)
                        ? c.incomingLane.roadName
                        : labelPrefix;
                    if (roadTag.Length > 18) roadTag = roadTag.Substring(0, 18);
                    targetPhase = CreatePhase($"{node.nodeId}_P{phaseCounter}", $"{roadTag} ({labelPrefix})", fixedGreen);
                    phases.Add(targetPhase);
                    phaseCounter++;
                }

                targetPhase.allowedConnectors.Add(c);
            }
        }

        private static List<SignalPhase> EnsureAllConnectorsConflictFree(IntersectionNode node, List<SignalPhase> candidatePhases)
        {
            // Verify every phase passes ConflictMatrix; split any conflicting connector into a clean phase.
            var cleanPhases = new List<SignalPhase>(candidatePhases.Count);
            var overflow = new List<JunctionConnector>();

            for (int p = 0; p < candidatePhases.Count; p++)
            {
                SignalPhase src = candidatePhases[p];
                var clean = CreatePhase(src.phaseId, src.phaseName, src.fixedGreenDuration);
                for (int i = 0; i < src.allowedConnectors.Count; i++)
                {
                    JunctionConnector c = src.allowedConnectors[i];
                    if (c == null) continue;
                    if (IsCompatibleWithPhase(c, clean))
                    {
                        clean.allowedConnectors.Add(c);
                    }
                    else
                    {
                        overflow.Add(c);
                    }
                }

                if (clean.allowedConnectors.Count > 0)
                {
                    clean.RebuildServedIncomingLanes();
                    cleanPhases.Add(clean);
                }
            }

            int idx = cleanPhases.Count;
            AssignConnectorsGreedy(node, overflow, cleanPhases, ref idx, "Protected", 10.0f);
            for (int p = 0; p < cleanPhases.Count; p++)
            {
                cleanPhases[p].RebuildServedIncomingLanes();
            }

            return cleanPhases;
        }

        private static bool IsCompatibleWithPhase(JunctionConnector candidate, SignalPhase phase)
        {
            if (candidate == null || phase == null || phase.allowedConnectors == null)
            {
                return false;
            }

            for (int i = 0; i < phase.allowedConnectors.Count; i++)
            {
                if (ConflictMatrix.DoConnectorsConflict(candidate, phase.allowedConnectors[i]))
                {
                    return false;
                }
            }

            return true;
        }

        private static float GetAxisAngle0ToPi(Vector3 tangent)
        {
            float ang = Mathf.Atan2(tangent.z, tangent.x);
            if (ang < 0f) ang += Mathf.PI;
            if (ang >= Mathf.PI) ang -= Mathf.PI;
            return Mathf.Round(ang * 6f) / 6f;
        }

        private static SignalPhase CreatePhase(string phaseId, string phaseName, float fixedGreen)
        {
            return new SignalPhase
            {
                phaseId = phaseId,
                phaseName = phaseName,
                fixedGreenDuration = fixedGreen,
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
            if (phase == null || node == null || node.connectors == null)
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
                    c.turnType == turnType)
                {
                    if (!phase.allowedConnectors.Contains(c))
                    {
                        phase.allowedConnectors.Add(c);
                    }
                }
            }
        }
    }
}
