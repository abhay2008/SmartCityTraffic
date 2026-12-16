using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.TrafficAI
{
    [Serializable]
    public class RoutePlan
    {
        public BoundaryGate originGate;
        public BoundaryGate destinationGate;
        public List<LaneSegment> lanes = new List<LaneSegment>();
        public List<JunctionConnector> connectors = new List<JunctionConnector>();
        public float estimatedTravelTimeSeconds;

        public bool IsValid =>
            lanes != null &&
            lanes.Count > 0 &&
            connectors != null &&
            connectors.Count == lanes.Count - 1;

        public LaneSegment StartLane => lanes != null && lanes.Count > 0 ? lanes[0] : null;
        public LaneSegment EndLane => lanes != null && lanes.Count > 0 ? lanes[lanes.Count - 1] : null;
    }

    public class RoutePlanner
    {
        private struct HeapNode
        {
            public int LaneIndex;
            public float Cost;
        }

        private const float LeftTurnPenaltySeconds = 0.75f;
        private const float RightTurnPenaltySeconds = 0.35f;

        /// <summary>
        /// Computes a shortest-time legal route from startLane to targetSinkLane using Dijkstra
        /// strictly obeying one-ways, RB_1 circulating arcs, and lane-to-lane connector legality.
        /// </summary>
        public static RoutePlan FindShortestRoute(
            RoadGraph roadGraph,
            LaneSegment startLane,
            LaneSegment targetSinkLane,
            System.Random rng = null,
            float stochasticJitter = 0f)
        {
            return FindShortestRouteInternal(
                roadGraph,
                startLane,
                targetSinkLane,
                rng,
                stochasticJitter,
                null,
                1.0f);
        }

        private static RoutePlan FindShortestRouteInternal(
            RoadGraph roadGraph,
            LaneSegment startLane,
            LaneSegment targetSinkLane,
            System.Random rng,
            float stochasticJitter,
            HashSet<string> penalizedCorridors,
            float corridorPenaltyMultiplier)
        {
            if (startLane == null || targetSinkLane == null)
            {
                return null;
            }

            List<LaneSegment> allLanes = CollectAllLanes(roadGraph, startLane);
            int laneCount = allLanes.Count;
            if (laneCount == 0)
            {
                return null;
            }

            Dictionary<LaneSegment, int> laneToIndex = new Dictionary<LaneSegment, int>(laneCount);
            for (int i = 0; i < laneCount; i++)
            {
                laneToIndex[allLanes[i]] = i;
            }

            if (!laneToIndex.TryGetValue(startLane, out int startIdx) ||
                !laneToIndex.TryGetValue(targetSinkLane, out int targetIdx))
            {
                return null;
            }

            // Precompute per-lane jitter if stochastic route diversity is requested.
            float[] laneMultipliers = null;
            if (rng != null && stochasticJitter > 0f)
            {
                laneMultipliers = new float[laneCount];
                for (int i = 0; i < laneCount; i++)
                {
                    laneMultipliers[i] = 1.0f + (float)rng.NextDouble() * stochasticJitter;
                }
            }

            // Build adjacency fallback if any lane lacks populated outgoingConnectors
            List<JunctionConnector>[] adjacency = BuildAdjacency(roadGraph, allLanes, laneToIndex);

            float[] dist = new float[laneCount];
            int[] prevLane = new int[laneCount];
            JunctionConnector[] prevConn = new JunctionConnector[laneCount];
            bool[] visited = new bool[laneCount];

            for (int i = 0; i < laneCount; i++)
            {
                dist[i] = float.PositiveInfinity;
                prevLane[i] = -1;
            }

            dist[startIdx] = 0f;
            List<HeapNode> heap = new List<HeapNode>(64);
            HeapPush(heap, new HeapNode { LaneIndex = startIdx, Cost = 0f });

            while (heap.Count > 0)
            {
                HeapNode current = HeapPop(heap);
                int u = current.LaneIndex;
                if (visited[u])
                {
                    continue;
                }

                visited[u] = true;
                if (u == targetIdx)
                {
                    break;
                }

                LaneSegment uLane = allLanes[u];
                List<JunctionConnector> outgoing = adjacency[u];
                if (outgoing == null || outgoing.Count == 0)
                {
                    continue;
                }

                for (int i = 0; i < outgoing.Count; i++)
                {
                    JunctionConnector conn = outgoing[i];
                    if (conn == null || conn.incomingLane != uLane || conn.outgoingLane == null)
                    {
                        continue;
                    }

                    LaneSegment vLane = conn.outgoingLane;
                    // Never traverse through an intermediate sink lane that is not the target.
                    if (vLane.isSinkLane && vLane != targetSinkLane)
                    {
                        continue;
                    }

                    if (!laneToIndex.TryGetValue(vLane, out int v))
                    {
                        continue;
                    }

                    if (visited[v])
                    {
                        continue;
                    }

                    // Enforce no revisiting an already-exited IntersectionNode
                    // (except staying inside RB_1 ring arcs where fromNodeId == toNodeId).
                    if (WouldRevisitIntersection(u, conn, vLane, allLanes, prevLane))
                    {
                        continue;
                    }

                    float edgeCost = ComputeEdgeCost(conn, vLane);
                    if (laneMultipliers != null)
                    {
                        edgeCost *= laneMultipliers[v];
                    }

                    if (penalizedCorridors != null &&
                        !string.IsNullOrEmpty(vLane.corridorId) &&
                        penalizedCorridors.Contains(vLane.corridorId))
                    {
                        edgeCost *= corridorPenaltyMultiplier;
                    }

                    float alt = dist[u] + edgeCost;
                    if (alt < dist[v])
                    {
                        dist[v] = alt;
                        prevLane[v] = u;
                        prevConn[v] = conn;
                        HeapPush(heap, new HeapNode { LaneIndex = v, Cost = alt });
                    }
                }
            }

            if (float.IsPositiveInfinity(dist[targetIdx]))
            {
                return null;
            }

            RoutePlan plan = new RoutePlan();

            List<LaneSegment> revLanes = new List<LaneSegment>(16);
            List<JunctionConnector> revConns = new List<JunctionConnector>(16);

            int curr = targetIdx;
            while (curr != -1)
            {
                revLanes.Add(allLanes[curr]);
                if (prevConn[curr] != null)
                {
                    revConns.Add(prevConn[curr]);
                }

                curr = prevLane[curr];
            }

            for (int i = revLanes.Count - 1; i >= 0; i--)
            {
                plan.lanes.Add(revLanes[i]);
            }

            for (int i = revConns.Count - 1; i >= 0; i--)
            {
                plan.connectors.Add(revConns[i]);
            }

            if (!plan.IsValid)
            {
                return null;
            }

            float trueTravelTime = startLane.TotalLength / Mathf.Max(1.0f, startLane.speedLimit);
            for (int i = 0; i < plan.connectors.Count; i++)
            {
                trueTravelTime += ComputeEdgeCost(plan.connectors[i], plan.lanes[i + 1]);
            }

            plan.estimatedTravelTimeSeconds = trueTravelTime;
            return plan;
        }

        private static bool WouldRevisitIntersection(
            int u,
            JunctionConnector conn,
            LaneSegment vLane,
            List<LaneSegment> allLanes,
            int[] prevLane)
        {
            if (vLane == null)
            {
                return false;
            }

            // Inside RB_1 ring arcs (fromNodeId == toNodeId), allow circulating around the ring,
            // but forbid re-entering RB_1 after having already exited it onto a non-roundabout lane.
            if (vLane.isRoundaboutArc)
            {
                string rbId = !string.IsNullOrEmpty(vLane.fromNodeId)
                    ? vLane.fromNodeId
                    : (conn != null && conn.intersectionNode != null ? conn.intersectionNode.nodeId : null);
                if (string.IsNullOrEmpty(rbId))
                {
                    return false;
                }

                int curr = u;
                while (curr != -1)
                {
                    LaneSegment ancestor = allLanes[curr];
                    if (ancestor != null && !ancestor.isRoundaboutArc && ancestor.fromNodeId == rbId)
                    {
                        return true;
                    }

                    curr = prevLane[curr];
                }

                return false;
            }

            string targetNodeId = vLane.toNodeId;
            if (string.IsNullOrEmpty(targetNodeId))
            {
                return false;
            }

            int cursor = u;
            while (cursor != -1)
            {
                LaneSegment ancestor = allLanes[cursor];
                if (ancestor != null &&
                    (ancestor.toNodeId == targetNodeId || ancestor.fromNodeId == targetNodeId))
                {
                    return true;
                }

                cursor = prevLane[cursor];
            }

            return false;
        }

        /// <summary>
        /// Plans a randomized yet deterministic legal route from originGate to a distinct reachable sink gate.
        /// </summary>
        public static RoutePlan PlanRouteFromGate(
            RoadGraph roadGraph,
            BoundaryGate originGate,
            System.Random rng,
            bool rushHourBias = false,
            LaneSegment preferredStartLane = null)
        {
            IReadOnlyList<LaneSegment> allowedStartLanes = null;
            if (preferredStartLane != null)
            {
                allowedStartLanes = new[] { preferredStartLane };
            }
            else if (originGate != null)
            {
                allowedStartLanes = originGate.outgoingSpawnerLanes;
            }

            return PlanRouteFromGate(roadGraph, originGate, rng, rushHourBias, allowedStartLanes);
        }

        /// <summary>
        /// Plans a deterministic legal route from originGate using only lanes in allowedStartLanes,
        /// evaluating all valid (startLane, sinkLane) pairs and picking a minimum-travel-time route
        /// (with bounded secondary corridor diversity when multiple distinct corridors exist).
        /// </summary>
        public static RoutePlan PlanRouteFromGate(
            RoadGraph roadGraph,
            BoundaryGate originGate,
            System.Random rng,
            bool rushHourBias,
            IReadOnlyList<LaneSegment> allowedStartLanes)
        {
            if (roadGraph == null || originGate == null || !originGate.isSpawner)
            {
                return null;
            }

            if (allowedStartLanes == null || allowedStartLanes.Count == 0)
            {
                return null;
            }

            List<LaneSegment> candidateStartLanes = new List<LaneSegment>(allowedStartLanes.Count);
            for (int i = 0; i < allowedStartLanes.Count; i++)
            {
                if (allowedStartLanes[i] != null)
                {
                    candidateStartLanes.Add(allowedStartLanes[i]);
                }
            }

            if (candidateStartLanes.Count == 0)
            {
                return null;
            }

            List<BoundaryGate> remainingSinks = FindReachableSinkGatesInternal(roadGraph, originGate, candidateStartLanes);
            if (remainingSinks.Count == 0)
            {
                return null;
            }

            List<RoutePlan> validPlans = new List<RoutePlan>(8);
            List<RoutePlan> nearBestPlans = new List<RoutePlan>(8);

            while (remainingSinks.Count > 0)
            {
                BoundaryGate chosenSink = ChooseTargetSinkGate(originGate, remainingSinks, rng, rushHourBias);
                remainingSinks.Remove(chosenSink);

                if (chosenSink == null || chosenSink.incomingSinkLanes == null || chosenSink.incomingSinkLanes.Count == 0)
                {
                    continue;
                }

                validPlans.Clear();
                float minTime = float.PositiveInfinity;

                for (int s = 0; s < candidateStartLanes.Count; s++)
                {
                    LaneSegment startLane = candidateStartLanes[s];
                    for (int t = 0; t < chosenSink.incomingSinkLanes.Count; t++)
                    {
                        LaneSegment sinkLane = chosenSink.incomingSinkLanes[t];
                        if (sinkLane == null)
                        {
                            continue;
                        }

                        RoutePlan plan = FindShortestRouteInternal(roadGraph, startLane, sinkLane, null, 0f, null, 1.0f);
                        if (plan != null && plan.IsValid)
                        {
                            validPlans.Add(plan);
                            if (plan.estimatedTravelTimeSeconds < minTime)
                            {
                                minTime = plan.estimatedTravelTimeSeconds;
                            }
                        }
                    }
                }

                if (validPlans.Count == 0)
                {
                    continue;
                }

                // Select among routes within 1.20x of the fastest travel time so equivalent parallel
                // lanes (e.g. L0/L1) share load evenly while forced turn lanes (e.g. Fwd_L0 for Gate_N)
                // are selected reliably.
                nearBestPlans.Clear();
                float primaryCutoff = minTime * 1.20f;
                for (int i = 0; i < validPlans.Count; i++)
                {
                    if (validPlans[i].estimatedTravelTimeSeconds <= primaryCutoff)
                    {
                        nearBestPlans.Add(validPlans[i]);
                    }
                }

                RoutePlan chosenPlan = nearBestPlans.Count > 1 && rng != null
                    ? nearBestPlans[rng.Next(nearBestPlans.Count)]
                    : nearBestPlans[0];

                // Bounded secondary-corridor probe (<= 1.70x fastest) so one-way bypass corridors
                // (e.g. Seg_Bypass_SW -> JT_2 -> Seg_Loop_SE and Seg_Relief_NE) receive steady,
                // visible flow alongside the main arterial without creating loops.
                double altProbeChance = rushHourBias ? 0.48 : 0.38;
                if (rng != null && chosenPlan.lanes.Count > 2 && rng.NextDouble() < altProbeChance)
                {
                    HashSet<string> penalizedCorridors = new HashSet<string>();
                    for (int i = 1; i < chosenPlan.lanes.Count - 1; i++)
                    {
                        LaneSegment mid = chosenPlan.lanes[i];
                        if (mid != null && !mid.isRoundaboutArc && !string.IsNullOrEmpty(mid.corridorId))
                        {
                            penalizedCorridors.Add(mid.corridorId);
                        }
                    }

                    if (penalizedCorridors.Count > 0)
                    {
                        float altCutoff = minTime * 1.70f;
                        RoutePlan bestAlt = null;
                        for (int s = 0; s < candidateStartLanes.Count; s++)
                        {
                            LaneSegment startLane = candidateStartLanes[s];
                            for (int t = 0; t < chosenSink.incomingSinkLanes.Count; t++)
                            {
                                LaneSegment sinkLane = chosenSink.incomingSinkLanes[t];
                                if (sinkLane == null)
                                {
                                    continue;
                                }

                                RoutePlan alt = FindShortestRouteInternal(
                                    roadGraph,
                                    startLane,
                                    sinkLane,
                                    rng,
                                    0.10f,
                                    penalizedCorridors,
                                    3.5f);

                                if (alt != null && alt.IsValid && alt.estimatedTravelTimeSeconds <= altCutoff)
                                {
                                    if (bestAlt == null || alt.estimatedTravelTimeSeconds < bestAlt.estimatedTravelTimeSeconds)
                                    {
                                        bestAlt = alt;
                                    }
                                }
                            }
                        }

                        if (bestAlt != null)
                        {
                            chosenPlan = bestAlt;
                        }
                    }
                }

                chosenPlan.originGate = originGate;
                chosenPlan.destinationGate = chosenSink;
                return chosenPlan;
            }

            return null;
        }

        public static List<BoundaryGate> FindReachableSinkGates(
            RoadGraph roadGraph,
            BoundaryGate originGate,
            LaneSegment specificStartLane = null)
        {
            IReadOnlyList<LaneSegment> startLanes = null;
            if (specificStartLane != null)
            {
                startLanes = new[] { specificStartLane };
            }
            else if (originGate != null)
            {
                startLanes = originGate.outgoingSpawnerLanes;
            }

            return FindReachableSinkGatesInternal(roadGraph, originGate, startLanes);
        }

        private static List<BoundaryGate> FindReachableSinkGatesInternal(
            RoadGraph roadGraph,
            BoundaryGate originGate,
            IReadOnlyList<LaneSegment> startLanes)
        {
            List<BoundaryGate> reachable = new List<BoundaryGate>(4);
            if (roadGraph == null || originGate == null || roadGraph.gates == null)
            {
                return reachable;
            }

            HashSet<LaneSegment> reachableLanes = new HashSet<LaneSegment>();
            Queue<LaneSegment> queue = new Queue<LaneSegment>(32);

            if (startLanes != null)
            {
                for (int i = 0; i < startLanes.Count; i++)
                {
                    LaneSegment lane = startLanes[i];
                    if (lane != null && reachableLanes.Add(lane))
                    {
                        queue.Enqueue(lane);
                    }
                }
            }

            while (queue.Count > 0)
            {
                LaneSegment lane = queue.Dequeue();
                if (lane.outgoingConnectors != null)
                {
                    for (int i = 0; i < lane.outgoingConnectors.Count; i++)
                    {
                        JunctionConnector conn = lane.outgoingConnectors[i];
                        if (conn != null && conn.incomingLane == lane && conn.outgoingLane != null)
                        {
                            if (reachableLanes.Add(conn.outgoingLane))
                            {
                                queue.Enqueue(conn.outgoingLane);
                            }
                        }
                    }
                }

                if (roadGraph.connectors != null)
                {
                    for (int i = 0; i < roadGraph.connectors.Count; i++)
                    {
                        JunctionConnector conn = roadGraph.connectors[i];
                        if (conn != null && conn.incomingLane == lane && conn.outgoingLane != null)
                        {
                            if (reachableLanes.Add(conn.outgoingLane))
                            {
                                queue.Enqueue(conn.outgoingLane);
                            }
                        }
                    }
                }
            }

            for (int i = 0; i < roadGraph.gates.Count; i++)
            {
                BoundaryGate gate = roadGraph.gates[i];
                if (gate == null || gate == originGate || !gate.isSink || gate.incomingSinkLanes == null)
                {
                    continue;
                }

                for (int j = 0; j < gate.incomingSinkLanes.Count; j++)
                {
                    if (reachableLanes.Contains(gate.incomingSinkLanes[j]))
                    {
                        reachable.Add(gate);
                        break;
                    }
                }
            }

            return reachable;
        }

        private static BoundaryGate ChooseTargetSinkGate(
            BoundaryGate originGate,
            List<BoundaryGate> candidates,
            System.Random rng,
            bool rushHourBias)
        {
            if (candidates.Count == 1 || rng == null)
            {
                return candidates[0];
            }

            float totalWeight = 0f;
            float[] weights = new float[candidates.Count];

            for (int i = 0; i < candidates.Count; i++)
            {
                float w = GetDestinationWeight(originGate.gateId, candidates[i].gateId, rushHourBias);
                weights[i] = w;
                totalWeight += w;
            }

            if (totalWeight <= 1e-5f)
            {
                return candidates[rng.Next(candidates.Count)];
            }

            float roll = (float)rng.NextDouble() * totalWeight;
            float acc = 0f;
            for (int i = 0; i < candidates.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                {
                    return candidates[i];
                }
            }

            return candidates[candidates.Count - 1];
        }

        private static float GetDestinationWeight(string originId, string destId, bool rushHourBias)
        {
            if (string.IsNullOrEmpty(originId) || string.IsNullOrEmpty(destId))
            {
                return 1.0f;
            }

            if (rushHourBias)
            {
                if (originId == "Gate_W")
                {
                    if (destId == "Gate_E") return 0.72f;
                    if (destId == "Gate_N") return 0.28f;
                }
                else if (originId == "Gate_NW")
                {
                    if (destId == "Gate_E") return 0.65f;
                    if (destId == "Gate_N") return 0.20f;
                    if (destId == "Gate_W") return 0.15f;
                }
                else if (originId == "Gate_N")
                {
                    if (destId == "Gate_E") return 0.65f;
                    if (destId == "Gate_W") return 0.35f;
                }
                else if (originId == "Gate_E")
                {
                    if (destId == "Gate_W") return 0.65f;
                    if (destId == "Gate_N") return 0.35f;
                }
            }
            else
            {
                if (originId == "Gate_W")
                {
                    if (destId == "Gate_E") return 0.62f;
                    if (destId == "Gate_N") return 0.38f;
                }
                else if (originId == "Gate_NW")
                {
                    if (destId == "Gate_E") return 0.50f;
                    if (destId == "Gate_N") return 0.28f;
                    if (destId == "Gate_W") return 0.22f;
                }
                else if (originId == "Gate_N")
                {
                    if (destId == "Gate_E") return 0.55f;
                    if (destId == "Gate_W") return 0.45f;
                }
                else if (originId == "Gate_E")
                {
                    if (destId == "Gate_W") return 0.60f;
                    if (destId == "Gate_N") return 0.40f;
                }
            }

            return 1.0f;
        }

        private static float ComputeEdgeCost(JunctionConnector conn, LaneSegment nextLane)
        {
            float connSpeed = Mathf.Max(1.0f, conn.speedLimit);
            float laneSpeed = Mathf.Max(1.0f, nextLane.speedLimit);

            float connTime = conn.TotalLength / connSpeed;
            float laneTime = nextLane.TotalLength / laneSpeed;

            // Congestion-aware weighting: when a main arterial builds up occupancy during live simulation,
            // naturally divert newly spawned traffic onto open one-way bypass corridors.
            if (!nextLane.isSinkLane)
            {
                float occ = nextLane.GetOccupancy();
                if (occ > 0.05f)
                {
                    laneTime *= (1.0f + 0.85f * occ * occ);
                }
            }

            float turnPenalty = 0f;
            if (conn.turnType == TurnType.Left)
            {
                turnPenalty = LeftTurnPenaltySeconds;
            }
            else if (conn.turnType == TurnType.Right)
            {
                turnPenalty = RightTurnPenaltySeconds;
            }

            return connTime + laneTime + turnPenalty;
        }

        private static List<JunctionConnector>[] BuildAdjacency(
            RoadGraph roadGraph,
            List<LaneSegment> allLanes,
            Dictionary<LaneSegment, int> laneToIndex)
        {
            int laneCount = allLanes.Count;
            List<JunctionConnector>[] adj = new List<JunctionConnector>[laneCount];

            for (int i = 0; i < laneCount; i++)
            {
                LaneSegment lane = allLanes[i];
                List<JunctionConnector> list = new List<JunctionConnector>(4);
                if (lane != null && lane.outgoingConnectors != null)
                {
                    for (int j = 0; j < lane.outgoingConnectors.Count; j++)
                    {
                        JunctionConnector c = lane.outgoingConnectors[j];
                        if (c != null && c.incomingLane == lane && c.outgoingLane != null && !list.Contains(c))
                        {
                            list.Add(c);
                        }
                    }
                }

                adj[i] = list;
            }

            if (roadGraph != null && roadGraph.connectors != null)
            {
                for (int i = 0; i < roadGraph.connectors.Count; i++)
                {
                    JunctionConnector c = roadGraph.connectors[i];
                    if (c == null || c.incomingLane == null || c.outgoingLane == null)
                    {
                        continue;
                    }

                    if (laneToIndex.TryGetValue(c.incomingLane, out int idx) && !adj[idx].Contains(c))
                    {
                        adj[idx].Add(c);
                    }
                }
            }

            return adj;
        }

        private static List<LaneSegment> CollectAllLanes(RoadGraph roadGraph, LaneSegment seedLane)
        {
            if (roadGraph != null && roadGraph.lanes != null && roadGraph.lanes.Count > 0)
            {
                List<LaneSegment> list = new List<LaneSegment>(roadGraph.lanes.Count);
                for (int i = 0; i < roadGraph.lanes.Count; i++)
                {
                    if (roadGraph.lanes[i] != null)
                    {
                        list.Add(roadGraph.lanes[i]);
                    }
                }

                return list;
            }

            // Fallback BFS discovery when RoadGraph is not passed (e.g., isolated unit tests).
            List<LaneSegment> discovered = new List<LaneSegment>(32);
            HashSet<LaneSegment> seen = new HashSet<LaneSegment>();
            Queue<LaneSegment> queue = new Queue<LaneSegment>(32);

            if (seedLane != null)
            {
                seen.Add(seedLane);
                queue.Enqueue(seedLane);
            }

            while (queue.Count > 0)
            {
                LaneSegment lane = queue.Dequeue();
                discovered.Add(lane);
                if (lane.outgoingConnectors == null)
                {
                    continue;
                }

                for (int i = 0; i < lane.outgoingConnectors.Count; i++)
                {
                    JunctionConnector c = lane.outgoingConnectors[i];
                    if (c != null && c.outgoingLane != null && seen.Add(c.outgoingLane))
                    {
                        queue.Enqueue(c.outgoingLane);
                    }
                }
            }

            return discovered;
        }

        private static void HeapPush(List<HeapNode> heap, HeapNode node)
        {
            heap.Add(node);
            int idx = heap.Count - 1;
            while (idx > 0)
            {
                int parent = (idx - 1) >> 1;
                if (heap[parent].Cost <= heap[idx].Cost)
                {
                    break;
                }

                HeapNode tmp = heap[parent];
                heap[parent] = heap[idx];
                heap[idx] = tmp;
                idx = parent;
            }
        }

        private static HeapNode HeapPop(List<HeapNode> heap)
        {
            HeapNode root = heap[0];
            int last = heap.Count - 1;
            heap[0] = heap[last];
            heap.RemoveAt(last);

            int idx = 0;
            int count = heap.Count;
            while (true)
            {
                int left = (idx << 1) + 1;
                int right = left + 1;
                int smallest = idx;

                if (left < count && heap[left].Cost < heap[smallest].Cost)
                {
                    smallest = left;
                }

                if (right < count && heap[right].Cost < heap[smallest].Cost)
                {
                    smallest = right;
                }

                if (smallest == idx)
                {
                    break;
                }

                HeapNode tmp = heap[idx];
                heap[idx] = heap[smallest];
                heap[smallest] = tmp;
                idx = smallest;
            }

            return root;
        }
    }
}
