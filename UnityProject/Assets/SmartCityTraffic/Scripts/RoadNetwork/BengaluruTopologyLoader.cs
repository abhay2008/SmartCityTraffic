using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    /// <summary>
    /// Builds the real-world Central Bengaluru CBD road network from
    /// Resources/Data/bengaluru_cbd_network.json in strict Indian Left-Hand Traffic (LHT).
    /// Zero-trim on degree-2 pass-through nodes + high-fidelity Chaikin curve sampling
    /// eliminate mid-road gaps and keep roads tightly aligned to the Bengaluru map.
    /// </summary>
    public static class BengaluruTopologyLoader
    {
        public const float DefaultLaneWidth = 3.5f;
        public const float DefaultSignalizedClearance = 7.2f;
        public const float DefaultUnsignalizedClearance = 4.2f;

        private static Dictionary<string, string> CreateLandmarkOverrideMap()
        {
            return new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["N_6"] = "Anil Kumble Circle",
                ["N_90"] = "Trinity Circle",
                ["N_74"] = "Cash Pharmacy Jn",
                ["N_9"] = "Richmond Circle",
                ["N_60"] = "Queen's Circle",
                ["N_59"] = "Hudson Circle",
            };
        }

        public static RoadGraph BuildInto(Transform root)
        {
            if (root == null)
            {
                return null;
            }

            TextAsset jsonAsset = Resources.Load<TextAsset>("Data/bengaluru_cbd_network");
            if (jsonAsset == null)
            {
                Debug.LogError("[BengaluruTopologyLoader] Missing Resources/Data/bengaluru_cbd_network.json.");
                return null;
            }

            BengaluruNetworkData data = JsonUtility.FromJson<BengaluruNetworkData>(jsonAsset.text);
            if (data == null || data.nodes == null || data.roads == null)
            {
                Debug.LogError("[BengaluruTopologyLoader] Failed to deserialize bengaluru_cbd_network.json.");
                return null;
            }

            RoadGraph graph = root.GetComponent<RoadGraph>();
            if (graph == null)
            {
                graph = root.gameObject.AddComponent<RoadGraph>();
            }

            graph.topologyMode = CityTopologyMode.BengaluruCBD;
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

            // 1. Store Park Polygons (Cubbon Park)
            if (data.parks != null)
            {
                for (int i = 0; i < data.parks.Count; i++)
                {
                    BengaluruParkData pk = data.parks[i];
                    if (pk == null || pk.points == null || pk.points.Count < 3)
                    {
                        continue;
                    }

                    var parkPoly = new ParkPolygonData { parkName = pk.name };
                    for (int p = 0; p < pk.points.Count; p++)
                    {
                        parkPoly.points.Add(pk.points[p].ToVector3(0f));
                    }
                    graph.parks.Add(parkPoly);
                }
            }

            // 2. Compute true directed degrees, undirected arm counts, and min incident length per node
            var inDeg = new Dictionary<string, int>(StringComparer.Ordinal);
            var outDeg = new Dictionary<string, int>(StringComparer.Ordinal);
            var armCount = new Dictionary<string, int>(StringComparer.Ordinal);
            var minIncidentLen = new Dictionary<string, float>(StringComparer.Ordinal);
            var roundaboutNodes = new HashSet<string>(StringComparer.Ordinal);
            var nodeLookup = new Dictionary<string, BengaluruNodeData>(StringComparer.Ordinal);

            for (int i = 0; i < data.nodes.Count; i++)
            {
                BengaluruNodeData n = data.nodes[i];
                if (n == null || string.IsNullOrEmpty(n.id)) continue;
                nodeLookup[n.id] = n;
                inDeg[n.id] = 0;
                outDeg[n.id] = 0;
                armCount[n.id] = 0;
                minIncidentLen[n.id] = 999f;
            }

            for (int i = 0; i < data.roads.Count; i++)
            {
                BengaluruRoadData r = data.roads[i];
                if (r == null || r.points == null || r.points.Count < 2) continue;

                float len = Mathf.Max(5f, r.length_m);
                if (outDeg.ContainsKey(r.from_node)) outDeg[r.from_node]++;
                if (inDeg.ContainsKey(r.to_node)) inDeg[r.to_node]++;
                if (armCount.ContainsKey(r.from_node)) armCount[r.from_node]++;
                if (armCount.ContainsKey(r.to_node)) armCount[r.to_node]++;
                if (!r.oneway)
                {
                    if (inDeg.ContainsKey(r.from_node)) inDeg[r.from_node]++;
                    if (outDeg.ContainsKey(r.to_node)) outDeg[r.to_node]++;
                }

                if (minIncidentLen.ContainsKey(r.from_node))
                    minIncidentLen[r.from_node] = Mathf.Min(minIncidentLen[r.from_node], len);
                if (minIncidentLen.ContainsKey(r.to_node))
                    minIncidentLen[r.to_node] = Mathf.Min(minIncidentLen[r.to_node], len);

                if (r.is_roundabout)
                {
                    roundaboutNodes.Add(r.from_node);
                    roundaboutNodes.Add(r.to_node);
                }
            }

            Dictionary<string, string> landmarkNamesByNode = CreateLandmarkOverrideMap();

            // 3. Create BoundaryGates (pure sources/sinks) & IntersectionNodes
            var nodeClearance = new Dictionary<string, float>(StringComparer.Ordinal);
            for (int i = 0; i < data.nodes.Count; i++)
            {
                BengaluruNodeData n = data.nodes[i];
                if (n == null || string.IsNullOrEmpty(n.id)) continue;

                int ind = inDeg[n.id];
                int outd = outDeg[n.id];
                int arms = armCount[n.id];
                Vector3 pos = new Vector3(n.x, 0f, n.z);

                if (ind == 0 || outd == 0)
                {
                    nodeClearance[n.id] = 0f;
                    var gateGo = new GameObject(n.id);
                    gateGo.transform.SetParent(gatesRoot, false);
                    gateGo.transform.position = pos;

                    BoundaryGate gate = gateGo.AddComponent<BoundaryGate>();
                    gate.gateId = n.id;
                    gate.centerPosition = pos;
                    gate.isSpawner = ind == 0;
                    gate.isSink = outd == 0;
                    gate.connectedNodeId = n.id;
                    graph.gates.Add(gate);
                    continue;
                }

                bool isRbNode = roundaboutNodes.Contains(n.id);
                bool isPassThroughConnector = arms <= 2 && !n.signalized && !isRbNode;

                float minLen = minIncidentLen[n.id];
                float clearance;
                if (isPassThroughConnector)
                {
                    // Zero trim on degree-2 pass-through nodes so segments meet seamlessly with zero mid-road gaps!
                    clearance = 0.0f;
                }
                else
                {
                    float baseClear = n.signalized ? DefaultSignalizedClearance : DefaultUnsignalizedClearance;
                    clearance = Mathf.Clamp(Mathf.Min(baseClear, minLen * 0.18f), 0.8f, baseClear);
                }

                nodeClearance[n.id] = clearance;

                int totalArms = Mathf.Max(ind, outd);
                IntersectionType iType = isRbNode
                    ? IntersectionType.Roundabout
                    : (totalArms <= 2 && (ind + outd) <= 3 ? IntersectionType.TJunction : IntersectionType.FourWay);

                var nodeGo = new GameObject(n.id);
                nodeGo.transform.SetParent(intersectionsRoot, false);
                nodeGo.transform.position = pos;

                IntersectionNode node = nodeGo.AddComponent<IntersectionNode>();
                node.nodeId = n.id;
                node.isLandmark = landmarkNamesByNode.TryGetValue(n.id, out string lmName) || n.landmark;
                node.displayName = !string.IsNullOrEmpty(lmName) ? lmName : n.name;
                node.intersectionType = iType;
                node.centerPosition = pos;
                node.clearanceRadius = clearance;
                node.isSignalized = n.signalized && !isRbNode && ind >= 2;
                graph.intersections.Add(node);
            }

            // 4. Create Corridors & LHT LaneSegments with high-fidelity smooth curves
            var roundaboutArcLanes = new List<LaneSegment>();
            for (int i = 0; i < data.roads.Count; i++)
            {
                BengaluruRoadData r = data.roads[i];
                if (r == null || r.points == null || r.points.Count < 2) continue;

                int lanesPerDir = Mathf.Clamp(r.lanes, 1, 2);
                float speedMps = (r.speed_limit_kmh > 0f ? r.speed_limit_kmh : 40f) / 3.6f;
                float roadWidth = (r.oneway ? lanesPerDir : lanesPerDir * 2) * DefaultLaneWidth;
                float trimStart = nodeClearance.TryGetValue(r.from_node, out float cs) ? cs : 0f;
                float trimEnd = nodeClearance.TryGetValue(r.to_node, out float ce) ? ce : 0f;

                float rawLen = Mathf.Max(4f, r.length_m);
                float maxTrim = rawLen * 0.20f;
                trimStart = Mathf.Min(trimStart, maxTrim);
                trimEnd = Mathf.Min(trimEnd, maxTrim);

                Vector3[] rawControlPts = new Vector3[r.points.Count];
                for (int p = 0; p < r.points.Count; p++)
                {
                    rawControlPts[p] = r.points[p].ToVector3(0f);
                }

                // High-fidelity sampling (~1 vertex every 4.5m, minimum 2x OSM vertex count) so curves hug the map
                int sampleCount = Mathf.Clamp(
                    Mathf.Max(rawControlPts.Length * 2, Mathf.RoundToInt(rawLen / 4.5f)),
                    6,
                    64);

                Vector3[] trimmedCenter = RoadSplineUtility.SampleTrimmedPolylineOffset(
                    rawControlPts, trimStart, trimEnd, 0f, false, sampleCount);

                var corridor = new CorridorSegmentData
                {
                    corridorId = r.id,
                    roadName = r.name,
                    fromNodeId = r.from_node,
                    toNodeId = r.to_node,
                    isOneWay = r.oneway,
                    isRoundabout = r.is_roundabout,
                    lanesPerDirection = lanesPerDir,
                    laneWidth = DefaultLaneWidth,
                    roadWidth = roadWidth,
                    speedLimit = speedMps,
                    trimStartMeters = trimStart,
                    trimEndMeters = trimEnd,
                    controlPoints = rawControlPts,
                    trimmedCenterlinePoints = trimmedCenter
                };

                // Forward lanes (Indian LHT: negative lateralOffsetRight = shifted LEFT of centerline)
                for (int laneIdx = 0; laneIdx < lanesPerDir; laneIdx++)
                {
                    float offsetRight = r.oneway
                        ? ((laneIdx - (lanesPerDir - 1) * 0.5f) * DefaultLaneWidth)
                        : -(laneIdx + 0.5f) * DefaultLaneWidth;

                    Vector3[] pts = RoadSplineUtility.SampleTrimmedPolylineOffset(
                        rawControlPts, trimStart, trimEnd, offsetRight, false, sampleCount);
                    string laneId = r.oneway ? $"{r.id}_L{laneIdx}" : $"{r.id}_Fwd_L{laneIdx}";

                    LaneSegment lane = CreateLaneSegment(
                        graph, lanesRoot, laneId, r.id, r.name, laneIdx, lanesPerDir,
                        speedMps, r.oneway, r.is_roundabout, r.from_node, r.to_node, pts);
                    corridor.forwardLanes.Add(lane);
                    if (r.is_roundabout) roundaboutArcLanes.Add(lane);
                }

                // Reverse lanes for two-way roads (also shifted to ITS LEFT)
                if (!r.oneway)
                {
                    for (int laneIdx = 0; laneIdx < lanesPerDir; laneIdx++)
                    {
                        float offsetRight = -(laneIdx + 0.5f) * DefaultLaneWidth;
                        Vector3[] pts = RoadSplineUtility.SampleTrimmedPolylineOffset(
                            rawControlPts, trimStart, trimEnd, offsetRight, true, sampleCount);
                        string laneId = $"{r.id}_Rev_L{laneIdx}";

                        LaneSegment lane = CreateLaneSegment(
                            graph, lanesRoot, laneId, r.id, r.name, laneIdx, lanesPerDir,
                            speedMps, false, r.is_roundabout, r.to_node, r.from_node, pts);
                        corridor.reverseLanes.Add(lane);
                    }
                }

                graph.corridors.Add(corridor);
            }

            // 5. Attach RoundaboutRing component for Neelakantan Circle (topology-agnostic roundabout support)
            if (roundaboutArcLanes.Count > 0)
            {
                Vector3 rbCenter = Vector3.zero;
                int rbCount = 0;
                IntersectionNode primaryRbNode = null;
                foreach (string nid in roundaboutNodes)
                {
                    if (nodeLookup.TryGetValue(nid, out BengaluruNodeData nd))
                    {
                        rbCenter += new Vector3(nd.x, 0f, nd.z);
                        rbCount++;
                    }
                    IntersectionNode found = FindIntersection(graph.intersections, nid);
                    if (primaryRbNode == null && found != null)
                    {
                        primaryRbNode = found;
                    }
                }

                if (primaryRbNode != null && rbCount > 0)
                {
                    rbCenter /= rbCount;
                    RoundaboutRing ring = primaryRbNode.gameObject.AddComponent<RoundaboutRing>();
                    ring.centerPosition = rbCenter;
                    ring.centerIslandRadius = 18.0f;
                    ring.ringRadius = 24.0f;
                    ring.outerApronRadius = 29.0f;
                    ring.isClockwise = true;
                    ring.circulatingArcs.AddRange(roundaboutArcLanes);
                    primaryRbNode.roundaboutRing = ring;
                }
            }

            // 6. Generate smooth JunctionConnectors at every IntersectionNode
            var nonUTurnScratch = new List<LaneSegment>(8);
            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null || node.incomingLanes.Count == 0 || node.outgoingLanes.Count == 0)
                {
                    continue;
                }

                bool isRbNode = roundaboutNodes.Contains(node.nodeId);

                for (int inIdx = 0; inIdx < node.incomingLanes.Count; inIdx++)
                {
                    LaneSegment inLane = node.incomingLanes[inIdx];
                    if (inLane == null) continue;

                    nonUTurnScratch.Clear();
                    Vector3 inTan = inLane.EndTangent;
                    inTan.y = 0f;
                    inTan = inTan.sqrMagnitude > 1e-6f ? inTan.normalized : Vector3.forward;

                    for (int outIdx = 0; outIdx < node.outgoingLanes.Count; outIdx++)
                    {
                        LaneSegment outLane = node.outgoingLanes[outIdx];
                        if (outLane == null) continue;
                        if (string.Equals(inLane.corridorId, outLane.corridorId, StringComparison.Ordinal))
                        {
                            continue;
                        }

                        Vector3 outTan = outLane.StartTangent;
                        outTan.y = 0f;
                        outTan = outTan.sqrMagnitude > 1e-6f ? outTan.normalized : Vector3.forward;
                        if (Vector3.Dot(inTan, outTan) > -0.92f)
                        {
                            nonUTurnScratch.Add(outLane);
                        }
                    }

                    List<LaneSegment> targets = nonUTurnScratch.Count > 0 ? nonUTurnScratch : node.outgoingLanes;
                    for (int tIdx = 0; tIdx < targets.Count; tIdx++)
                    {
                        LaneSegment outLane = targets[tIdx];
                        if (outLane == null || outLane == inLane) continue;

                        Vector3 outTan = outLane.StartTangent;
                        outTan.y = 0f;
                        outTan = outTan.sqrMagnitude > 1e-6f ? outTan.normalized : Vector3.forward;

                        float crossY = Vector3.Cross(inTan, outTan).y;
                        TurnType turn = crossY > 0.35f
                            ? TurnType.Right
                            : (crossY < -0.35f ? TurnType.Left : TurnType.Straight);

                        float connSpeed = turn == TurnType.Straight
                            ? Mathf.Min(inLane.speedLimit, outLane.speedLimit)
                            : 9.0f;

                        bool isRbConn = isRbNode && (inLane.isRoundaboutArc || outLane.isRoundaboutArc);
                        bool isRbEntry = isRbConn && !inLane.isRoundaboutArc && outLane.isRoundaboutArc;
                        bool isRbExit = isRbConn && inLane.isRoundaboutArc && !outLane.isRoundaboutArc;

                        CreateConnector(
                            graph, connectorsRoot, node, inLane, outLane,
                            turn, connSpeed, node.isSignalized && !isRbConn,
                            isRbConn, isRbEntry, isRbExit);
                    }
                }
            }

            graph.RebuildLookup();
            return graph;
        }

        private static Transform CreateContainer(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static LaneSegment CreateLaneSegment(
            RoadGraph graph,
            Transform lanesRoot,
            string laneId,
            string corridorId,
            string roadName,
            int laneIndex,
            int laneCountInDir,
            float speedLimit,
            bool isOneWay,
            bool isRoundaboutArc,
            string fromId,
            string toId,
            Vector3[] worldPoints)
        {
            var go = new GameObject(laneId);
            go.transform.SetParent(lanesRoot, false);
            go.transform.position = worldPoints != null && worldPoints.Length > 0 ? worldPoints[0] : Vector3.zero;

            LaneSegment lane = go.AddComponent<LaneSegment>();
            lane.laneId = laneId;
            lane.corridorId = corridorId;
            lane.roadName = roadName;
            lane.laneIndex = laneIndex;
            lane.laneCountInDirection = laneCountInDir;
            lane.laneWidth = DefaultLaneWidth;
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

            BoundaryGate fromGate = FindGate(graph.gates, fromId);
            if (fromGate != null)
            {
                lane.isSpawnerLane = true;
                fromGate.outgoingSpawnerLanes.Add(lane);
            }
            else
            {
                IntersectionNode fromNode = FindIntersection(graph.intersections, fromId);
                if (fromNode != null)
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
                if (toNode != null)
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
            bool isRoundaboutConnector,
            bool isRoundaboutEntry,
            bool isRoundaboutExit)
        {
            string connectorId = $"{node.nodeId}__{incoming.laneId}__TO__{outgoing.laneId}";
            var go = new GameObject(connectorId);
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
            connector.InitializeGeometry(20);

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
                if (gates[i] != null && gates[i].gateId == id) return gates[i];
            }
            return null;
        }

        private static IntersectionNode FindIntersection(List<IntersectionNode> nodes, string id)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] != null && nodes[i].nodeId == id) return nodes[i];
            }
            return null;
        }
    }
}
