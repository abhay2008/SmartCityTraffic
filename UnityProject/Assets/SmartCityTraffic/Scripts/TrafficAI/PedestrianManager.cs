using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace SmartCityTraffic.TrafficAI
{
    /// <summary>
    /// Spawns and steps simplistic kinematic pedestrians across parks, shops, towers,
    /// sidewalks, and signalized crosswalks.
    /// </summary>
    [DisallowMultipleComponent]
    [NoAutoStaticsCleanup]
    public class PedestrianManager : MonoBehaviour
    {
        private static PedestrianManager _instance;

        [Header("Dependencies")]
        public PedestrianNetwork pedestrianNetwork;
        public GameObject pedestrianPrefab;
        public Transform pedestrianContainer;

        [Header("Population Settings")]
        public int initialPedestrianCount = 56;
        public int randomSeed = 108;

        [Header("Anti-Clustering Safety Dispersal")]
        public int maxClusterSizeBeforeVacate = 4;
        public float clusterRadiusMeters = 5.5f;
        public float clusterCheckIntervalSeconds = 0.25f;

        private readonly List<PedestrianAgent> _agents = new List<PedestrianAgent>(96);
        private readonly List<PedestrianAgent> _clusterScratch = new List<PedestrianAgent>(16);
        private readonly HashSet<int> _relocatedThisPass = new HashSet<int>();
        private float _clusterCheckAccum;
        private int _totalClusterRelocations;

        public static PedestrianManager Instance => _instance;
        public int ActivePedestrianCount => _agents.Count;
        public int TotalClusterRelocations => _totalClusterRelocations;

        public int CrossingPedestrianCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _agents.Count; i++)
                {
                    if (_agents[i] != null && _agents[i].IsCrossing)
                    {
                        count++;
                    }
                }
                return count;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearStaticInstance()
        {
            _instance = null;
        }

        private void Awake()
        {
            _instance = this;
        }

        private void OnEnable()
        {
            _instance = this;
            if (Application.isPlaying && _agents.Count == 0 && pedestrianContainer != null)
            {
                PedestrianAgent[] existing = pedestrianContainer.GetComponentsInChildren<PedestrianAgent>(false);
                for (int i = 0; i < existing.Length; i++)
                {
                    if (existing[i] != null && !_agents.Contains(existing[i]))
                    {
                        _agents.Add(existing[i]);
                    }
                }
            }
        }

        private void OnDestroy()
        {
            if (_instance == this)
            {
                _instance = null;
            }
        }

        private void Start()
        {
            if (pedestrianNetwork == null)
            {
                pedestrianNetwork = Object.FindAnyObjectByType<PedestrianNetwork>();
            }

            if (pedestrianContainer == null)
            {
                GameObject container = new GameObject("ActivePedestrians");
                container.transform.SetParent(transform, false);
                pedestrianContainer = container.transform;
            }

            SpawnInitialPopulation();
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f)
            {
                return;
            }

            for (int i = 0; i < _agents.Count; i++)
            {
                PedestrianAgent agent = _agents[i];
                if (agent != null && agent.gameObject.activeInHierarchy)
                {
                    agent.StepAgent(dt);
                }
            }

            _clusterCheckAccum += dt;
            if (_clusterCheckAccum >= clusterCheckIntervalSeconds)
            {
                _clusterCheckAccum = 0f;
                EnforceAntiClusteringDispersal();
            }
        }

        /// <summary>
        /// Force-vacate anti-clustering safety mechanism:
        /// Whenever more than maxClusterSizeBeforeVacate (default 4, i.e., 5+ people) cluster
        /// within clusterRadiusMeters, excess pedestrians are immediately relocated onto a nearby
        /// safe sidewalk/pavement node away from crosswalks and roadways so traffic is never blocked.
        /// </summary>
        public int EnforceAntiClusteringDispersal()
        {
            if (pedestrianNetwork == null || pedestrianNetwork.nodes == null || pedestrianNetwork.nodes.Count < 2)
            {
                return 0;
            }

            IReadOnlyList<PedestrianAgent> active = PedestrianAgent.ActivePedestrians;
            int n = active.Count;
            int threshold = Mathf.Max(3, maxClusterSizeBeforeVacate);
            if (n <= threshold)
            {
                return 0;
            }

            float radiusSq = clusterRadiusMeters * clusterRadiusMeters;
            _relocatedThisPass.Clear();
            int relocatedCount = 0;

            for (int i = 0; i < n; i++)
            {
                PedestrianAgent seed = active[i];
                if (seed == null || seed.IsIndoors || !seed.gameObject.activeInHierarchy || _relocatedThisPass.Contains(seed.PedestrianId))
                {
                    continue;
                }

                Vector3 seedPos = seed.transform.position;
                _clusterScratch.Clear();
                _clusterScratch.Add(seed);

                for (int j = 0; j < n; j++)
                {
                    if (j == i)
                    {
                        continue;
                    }

                    PedestrianAgent other = active[j];
                    if (other == null || other.IsIndoors || !other.gameObject.activeInHierarchy || _relocatedThisPass.Contains(other.PedestrianId))
                    {
                        continue;
                    }

                    Vector3 diff = other.transform.position - seedPos;
                    diff.y = 0f;
                    if (diff.sqrMagnitude <= radiusSq)
                    {
                        _clusterScratch.Add(other);
                    }
                }

                // Trigger if >4 people (5+) are clustered anywhere, or >=4 people are jammed inside/waiting on a crosswalk
                int crosswalkMembers = 0;
                for (int k = 0; k < _clusterScratch.Count; k++)
                {
                    if (_clusterScratch[k].IsCrossing || _clusterScratch[k].IsWaitingAtSignal)
                    {
                        crosswalkMembers++;
                    }
                }

                bool triggerDispersal = _clusterScratch.Count > threshold || crosswalkMembers >= 3;
                if (!triggerDispersal)
                {
                    continue;
                }

                // Keep at most 3 pedestrians at a sidewalk spot (or 1 if jamming a crosswalk); vacate all excess to safe pavement
                int keepCount = crosswalkMembers >= 3 ? 1 : Mathf.Min(3, threshold - 1);
                int toVacate = _clusterScratch.Count - keepCount;

                // Prioritize vacating crossing/waiting pedestrians first so roadways clear immediately
                for (int pass = 0; pass < 2 && toVacate > 0; pass++)
                {
                    bool targetCrosswalkFirst = pass == 0;
                    for (int k = _clusterScratch.Count - 1; k >= 0 && toVacate > 0; k--)
                    {
                        PedestrianAgent candidate = _clusterScratch[k];
                        if (candidate == null || _relocatedThisPass.Contains(candidate.PedestrianId))
                        {
                            continue;
                        }

                        bool isOnCw = candidate.IsCrossing || candidate.IsWaitingAtSignal;
                        if (targetCrosswalkFirst && !isOnCw)
                        {
                            continue;
                        }

                        int safeNodeId = pedestrianNetwork.FindNearestSafePavementNode(candidate.transform.position, 4.5f);
                        if (safeNodeId >= 0 && safeNodeId < pedestrianNetwork.nodes.Count)
                        {
                            Vector3 baseSafePos = pedestrianNetwork.nodes[safeNodeId].position;
                            // Spread relocated pedestrians slightly along a deterministic ring so they don't re-cluster
                            float ang = ((candidate.PedestrianId * 1.6180339f + relocatedCount * 0.75f) % 1.0f) * Mathf.PI * 2f;
                            Vector3 safePos = baseSafePos + new Vector3(Mathf.Cos(ang) * 0.45f, 0f, Mathf.Sin(ang) * 0.45f);
                            safePos.y = baseSafePos.y;
                            candidate.ForceRelocateToSafePavement(safeNodeId, safePos);
                            _relocatedThisPass.Add(candidate.PedestrianId);
                            relocatedCount++;
                            _totalClusterRelocations++;
                            toVacate--;
                        }
                    }
                }
            }

            return relocatedCount;
        }

        private void SpawnInitialPopulation()
        {
            if (pedestrianNetwork == null || pedestrianPrefab == null || pedestrianNetwork.nodes.Count < 2)
            {
                return;
            }

            pedestrianNetwork.BuildEdgeLookup();
            IReadOnlyList<int> buildingDoorways = pedestrianNetwork.GetBuildingDoorwayNodes();
            System.Random rng = new System.Random(randomSeed);

            int count = Mathf.Clamp(initialPedestrianCount, 8, 120);
            for (int i = 0; i < count; i++)
            {
                int startNodeId;
                if (buildingDoorways != null && buildingDoorways.Count > 0)
                {
                    // Distribute spawns evenly across all buildings so pedestrians start from buildings
                    startNodeId = buildingDoorways[i % buildingDoorways.Count];
                }
                else
                {
                    startNodeId = rng.Next(pedestrianNetwork.nodes.Count);
                }

                GameObject go = Instantiate(pedestrianPrefab, pedestrianContainer);
                go.name = $"Pedestrian_{i + 1:D2}";
                PedestrianAgent agent = go.GetComponent<PedestrianAgent>();
                if (agent != null)
                {
                    agent.Initialize(i + 1, pedestrianNetwork, startNodeId, randomSeed + i * 31);
                    _agents.Add(agent);
                }
            }
        }
    }
}
