using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.TrafficAI
{
    [Serializable]
    public class PedestrianNode
    {
        public int id;
        public Vector3 position;
        public bool isPoi;
        public bool isBuildingDoorway;
        public Vector3 doorwayOutwardDir;
        public string poiLabel;
        public List<int> neighborNodeIds = new List<int>();
    }

    [Serializable]
    public class PedestrianEdge
    {
        public int nodeA;
        public int nodeB;
        public bool isCrosswalk;
        public int crosswalkIndex = -1;
        public float length;
    }

    /// <summary>
    /// Connected sidewalk, curb-return, crosswalk, and urban POI waypoint graph
    /// supporting Dijkstra shortest-path routing for kinematic pedestrians.
    /// </summary>
    [DisallowMultipleComponent]
    public class PedestrianNetwork : MonoBehaviour
    {
        public List<PedestrianNode> nodes = new List<PedestrianNode>();
        public List<PedestrianEdge> edges = new List<PedestrianEdge>();
        public List<PedestrianCrosswalk> crosswalks = new List<PedestrianCrosswalk>();
        public List<int> poiNodeIndices = new List<int>();

        private Dictionary<long, PedestrianEdge> _edgeLookup;
        private List<int> _buildingDoorwayIndices;

        private void Awake()
        {
            BuildEdgeLookup();
        }

        public void BuildEdgeLookup()
        {
            _edgeLookup = new Dictionary<long, PedestrianEdge>(edges.Count * 2 + 16);
            for (int i = 0; i < edges.Count; i++)
            {
                PedestrianEdge e = edges[i];
                if (e == null)
                {
                    continue;
                }

                _edgeLookup[PackEdgeKey(e.nodeA, e.nodeB)] = e;
                _edgeLookup[PackEdgeKey(e.nodeB, e.nodeA)] = e;
            }

            RebuildBuildingDoorwayCache();
        }

        public void RebuildBuildingDoorwayCache()
        {
            if (_buildingDoorwayIndices == null)
            {
                _buildingDoorwayIndices = new List<int>(32);
            }
            else
            {
                _buildingDoorwayIndices.Clear();
            }

            for (int i = 0; i < nodes.Count; i++)
            {
                if (nodes[i] != null && nodes[i].isBuildingDoorway)
                {
                    _buildingDoorwayIndices.Add(i);
                }
            }
        }

        /// <summary>
        /// Returns all building doorway node indices (falling back to poiNodeIndices only
        /// in minimal synthetic test graphs that have no building doorway nodes).
        /// </summary>
        public IReadOnlyList<int> GetBuildingDoorwayNodes()
        {
            if (_buildingDoorwayIndices == null || _buildingDoorwayIndices.Count == 0)
            {
                RebuildBuildingDoorwayCache();
            }

            if (_buildingDoorwayIndices != null && _buildingDoorwayIndices.Count > 0)
            {
                return _buildingDoorwayIndices;
            }

            return poiNodeIndices;
        }

        public bool IsNodeOnAnyCrosswalk(int nodeId)
        {
            if (nodeId < 0 || nodeId >= nodes.Count)
            {
                return false;
            }

            List<int> neighbors = nodes[nodeId].neighborNodeIds;
            if (neighbors == null)
            {
                return false;
            }

            for (int i = 0; i < neighbors.Count; i++)
            {
                PedestrianEdge e = GetEdgeBetween(nodeId, neighbors[i]);
                if (e != null && e.isCrosswalk)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Finds a safe sidewalk/pavement node away from all crosswalks and roadway curbs
        /// for anti-clustering dispersal.
        /// </summary>
        public int FindNearestSafePavementNode(Vector3 worldPos, float minCrosswalkClearance = 4.2f)
        {
            if (_edgeLookup == null)
            {
                BuildEdgeLookup();
            }

            float minCwDistSq = minCrosswalkClearance * minCrosswalkClearance;
            int bestNonCrosswalkId = -1;
            float bestNonCrosswalkDistSq = float.PositiveInfinity;
            int bestFallbackId = -1;
            float bestFallbackDistSq = float.PositiveInfinity;

            for (int i = 0; i < nodes.Count; i++)
            {
                PedestrianNode n = nodes[i];
                if (n == null || n.isBuildingDoorway)
                {
                    continue;
                }

                float dx = n.position.x - worldPos.x;
                float dz = n.position.z - worldPos.z;
                float dSq = dx * dx + dz * dz;
                // Prefer moving at least 3.5m away from the congested cluster center
                if (dSq < 3.5f * 3.5f)
                {
                    continue;
                }

                bool nearCrosswalk = IsNodeOnAnyCrosswalk(i);
                if (!nearCrosswalk && crosswalks != null)
                {
                    for (int c = 0; c < crosswalks.Count; c++)
                    {
                        PedestrianCrosswalk cw = crosswalks[c];
                        if (cw == null)
                        {
                            continue;
                        }
                        float cx = n.position.x - cw.center.x;
                        float cz = n.position.z - cw.center.z;
                        if (cx * cx + cz * cz < minCwDistSq)
                        {
                            nearCrosswalk = true;
                            break;
                        }
                    }
                }

                if (!nearCrosswalk)
                {
                    if (dSq < bestNonCrosswalkDistSq)
                    {
                        bestNonCrosswalkDistSq = dSq;
                        bestNonCrosswalkId = i;
                    }
                }
                else if (dSq < bestFallbackDistSq)
                {
                    bestFallbackDistSq = dSq;
                    bestFallbackId = i;
                }
            }

            return bestNonCrosswalkId >= 0 ? bestNonCrosswalkId : bestFallbackId;
        }

        public int AddNode(
            Vector3 position,
            bool isPoi = false,
            string poiLabel = "",
            bool isBuildingDoorway = false,
            Vector3 doorwayOutwardDir = default)
        {
            int id = nodes.Count;
            nodes.Add(new PedestrianNode
            {
                id = id,
                position = position,
                isPoi = isPoi,
                isBuildingDoorway = isBuildingDoorway,
                doorwayOutwardDir = doorwayOutwardDir,
                poiLabel = poiLabel ?? string.Empty
            });

            if (isPoi)
            {
                poiNodeIndices.Add(id);
            }

            return id;
        }

        public void AddEdge(int nodeA, int nodeB, bool isCrosswalk = false, int crosswalkIndex = -1)
        {
            if (nodeA == nodeB || nodeA < 0 || nodeB < 0 || nodeA >= nodes.Count || nodeB >= nodes.Count)
            {
                return;
            }

            PedestrianNode a = nodes[nodeA];
            PedestrianNode b = nodes[nodeB];
            if (a.neighborNodeIds.Contains(nodeB))
            {
                return;
            }

            float len = Vector3.Distance(
                new Vector3(a.position.x, 0f, a.position.z),
                new Vector3(b.position.x, 0f, b.position.z));

            a.neighborNodeIds.Add(nodeB);
            b.neighborNodeIds.Add(nodeA);

            PedestrianEdge edge = new PedestrianEdge
            {
                nodeA = nodeA,
                nodeB = nodeB,
                isCrosswalk = isCrosswalk,
                crosswalkIndex = crosswalkIndex,
                length = Mathf.Max(0.25f, len)
            };
            edges.Add(edge);

            if (_edgeLookup != null)
            {
                _edgeLookup[PackEdgeKey(nodeA, nodeB)] = edge;
                _edgeLookup[PackEdgeKey(nodeB, nodeA)] = edge;
            }
        }

        public PedestrianEdge GetEdgeBetween(int a, int b)
        {
            if (_edgeLookup == null)
            {
                BuildEdgeLookup();
            }

            return _edgeLookup.TryGetValue(PackEdgeKey(a, b), out PedestrianEdge edge) ? edge : null;
        }

        public PedestrianCrosswalk GetCrosswalk(int crosswalkIndex)
        {
            if (crosswalkIndex < 0 || crosswalkIndex >= crosswalks.Count)
            {
                return null;
            }

            return crosswalks[crosswalkIndex];
        }

        public int FindNearestNode(Vector3 worldPos, bool sidewalkOnly = false, float maxDist = float.PositiveInfinity)
        {
            int bestId = -1;
            float bestDistSq = float.IsPositiveInfinity(maxDist) ? float.PositiveInfinity : maxDist * maxDist;

            for (int i = 0; i < nodes.Count; i++)
            {
                PedestrianNode n = nodes[i];
                if (sidewalkOnly && n.isPoi)
                {
                    continue;
                }

                float dx = n.position.x - worldPos.x;
                float dz = n.position.z - worldPos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq < bestDistSq)
                {
                    bestDistSq = dSq;
                    bestId = i;
                }
            }

            return bestId;
        }

        /// <summary>
        /// Dijkstra shortest-path query on the pedestrian sidewalk &amp; crosswalk graph.
        /// Optionally penalizes re-entering a recently crossed crosswalk to prevent ping-pong loops.
        /// </summary>
        public bool TryFindPath(int startNodeId, int goalNodeId, List<int> outPath)
        {
            return TryFindPath(startNodeId, goalNodeId, outPath, -1);
        }

        public bool TryFindPath(int startNodeId, int goalNodeId, List<int> outPath, int avoidCrosswalkIndex)
        {
            outPath.Clear();
            int nCount = nodes.Count;
            if (startNodeId < 0 || startNodeId >= nCount || goalNodeId < 0 || goalNodeId >= nCount)
            {
                return false;
            }

            if (startNodeId == goalNodeId)
            {
                outPath.Add(startNodeId);
                return true;
            }

            if (_edgeLookup == null)
            {
                BuildEdgeLookup();
            }

            float[] dist = new float[nCount];
            int[] prev = new int[nCount];
            bool[] visited = new bool[nCount];
            for (int i = 0; i < nCount; i++)
            {
                dist[i] = float.PositiveInfinity;
                prev[i] = -1;
            }

            dist[startNodeId] = 0f;
            List<int> open = new List<int>(64) { startNodeId };

            while (open.Count > 0)
            {
                int bestOpenIdx = 0;
                int u = open[0];
                float bestDist = dist[u];
                for (int i = 1; i < open.Count; i++)
                {
                    int candidate = open[i];
                    if (dist[candidate] < bestDist)
                    {
                        bestDist = dist[candidate];
                        u = candidate;
                        bestOpenIdx = i;
                    }
                }

                open.RemoveAt(bestOpenIdx);
                if (visited[u])
                {
                    continue;
                }

                visited[u] = true;
                if (u == goalNodeId)
                {
                    break;
                }

                List<int> neighbors = nodes[u].neighborNodeIds;
                for (int i = 0; i < neighbors.Count; i++)
                {
                    int v = neighbors[i];
                    if (visited[v])
                    {
                        continue;
                    }

                    PedestrianEdge edge = GetEdgeBetween(u, v);
                    float edgeCost = edge != null ? edge.length : 5.0f;
                    // Slight preference for sidewalks when equal distance, while still crossing freely
                    if (edge != null && edge.isCrosswalk)
                    {
                        edgeCost += 2.0f;
                        // Strongly discourage immediately turning around across a just-crossed crosswalk
                        if (avoidCrosswalkIndex >= 0 && edge.crosswalkIndex == avoidCrosswalkIndex)
                        {
                            edgeCost += 90.0f;
                        }
                    }

                    float alt = dist[u] + edgeCost;
                    if (alt < dist[v])
                    {
                        dist[v] = alt;
                        prev[v] = u;
                        open.Add(v);
                    }
                }
            }

            if (prev[goalNodeId] == -1)
            {
                return false;
            }

            int curr = goalNodeId;
            int guard = 0;
            while (curr != -1 && guard++ <= nCount)
            {
                outPath.Add(curr);
                if (curr == startNodeId)
                {
                    break;
                }
                curr = prev[curr];
            }

            outPath.Reverse();
            return outPath.Count >= 2 && outPath[0] == startNodeId;
        }

        private static long PackEdgeKey(int a, int b)
        {
            return ((long)a << 32) | (uint)b;
        }
    }
}
