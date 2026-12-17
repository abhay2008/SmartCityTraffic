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

        private readonly List<PedestrianAgent> _agents = new List<PedestrianAgent>(96);

        public static PedestrianManager Instance => _instance;
        public int ActivePedestrianCount => _agents.Count;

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
        }

        private void SpawnInitialPopulation()
        {
            if (pedestrianNetwork == null || pedestrianPrefab == null || pedestrianNetwork.nodes.Count < 2)
            {
                return;
            }

            pedestrianNetwork.BuildEdgeLookup();
            System.Random rng = new System.Random(randomSeed);

            int count = Mathf.Clamp(initialPedestrianCount, 8, 120);
            for (int i = 0; i < count; i++)
            {
                int startNodeId;
                if (pedestrianNetwork.poiNodeIndices.Count > 0 && i % 2 == 0)
                {
                    startNodeId = pedestrianNetwork.poiNodeIndices[rng.Next(pedestrianNetwork.poiNodeIndices.Count)];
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
