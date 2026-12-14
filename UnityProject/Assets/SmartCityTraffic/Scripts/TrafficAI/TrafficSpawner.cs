using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.TrafficAI
{
    [DisallowMultipleComponent]
    public class TrafficSpawner : MonoBehaviour
    {
        [Header("Scene Dependencies")]
        public RoadGraph roadGraph;
        public SimulationMetricsManager metricsManager;
        public Transform vehicleContainer;

        [Header("Vehicle Prefabs (Optional Runtime Fallback Built if Null)")]
        public GameObject compactCarPrefab;
        public GameObject sedanPrefab;
        public GameObject vanBusPrefab;

        [Header("Spawn & Demand Configuration")]
        [Range(5f, 180f)]
        public float spawnRatePerMinute = 50.0f;
        public bool rushHourActive;
        public float rushHourMultiplier = 1.85f;
        public SimulationScenario activeScenario = SimulationScenario.NormalDay;
        public int maxActiveVehicles = 140;
        public int randomSeed = 42;

        [Header("Execution Mode")]
        [SerializeField] private bool drivenExternally;

        private System.Random _rng;
        private float _spawnAccumulator;
        private int _nextVehicleId = 1;
        private readonly List<BoundaryGate> _spawnerGates = new List<BoundaryGate>(4);

        private Material _fallbackBodyMat;
        private Material _fallbackGlassMat;
        private Material _fallbackLightMat;

        public bool DrivenExternally
        {
            get => drivenExternally;
            set => drivenExternally = value;
        }

        public float EffectiveSpawnRatePerMinute
        {
            get
            {
                float scenarioMult = activeScenario switch
                {
                    SimulationScenario.MorningRushInbound => Mathf.Max(1.0f, rushHourMultiplier),
                    SimulationScenario.EveningPeakOutbound => Mathf.Max(1.0f, rushHourMultiplier),
                    SimulationScenario.RainSlowdown => 1.15f,
                    _ => rushHourActive ? Mathf.Max(1.0f, rushHourMultiplier) : 1.0f
                };
                return Mathf.Max(0f, spawnRatePerMinute) * scenarioMult;
            }
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnDestroy()
        {
            DestroyFallbackMaterial(ref _fallbackBodyMat);
            DestroyFallbackMaterial(ref _fallbackGlassMat);
            DestroyFallbackMaterial(ref _fallbackLightMat);
        }

        private void FixedUpdate()
        {
            if (!drivenExternally)
            {
                StepSpawner(Time.fixedDeltaTime);
            }
        }

        public void EnsureInitialized()
        {
            if (_rng == null)
            {
                _rng = new System.Random(randomSeed);
            }

            if (roadGraph == null)
            {
                roadGraph = Object.FindAnyObjectByType<RoadGraph>();
            }

            if (metricsManager == null)
            {
                metricsManager = Object.FindAnyObjectByType<SimulationMetricsManager>();
            }

            RefreshSpawnerGates();
        }

        public void SetSeed(int seed)
        {
            randomSeed = seed;
            _rng = new System.Random(seed);
            _spawnAccumulator = 0f;
            _nextVehicleId = 1;
        }

        public void SetSpawnRate(float vehiclesPerMinute)
        {
            spawnRatePerMinute = Mathf.Clamp(vehiclesPerMinute, 0f, 300f);
        }

        public void SetRushHour(bool active)
        {
            rushHourActive = active;
            if (active && activeScenario == SimulationScenario.NormalDay)
            {
                activeScenario = SimulationScenario.MorningRushInbound;
            }
            else if (!active && (activeScenario == SimulationScenario.MorningRushInbound || activeScenario == SimulationScenario.EveningPeakOutbound))
            {
                activeScenario = SimulationScenario.NormalDay;
            }
        }

        public void SetScenario(SimulationScenario scenario)
        {
            activeScenario = scenario;
            rushHourActive = scenario == SimulationScenario.MorningRushInbound ||
                             scenario == SimulationScenario.EveningPeakOutbound;
            if (metricsManager != null)
            {
                metricsManager.SetActiveScenario(scenario);
            }
        }

        public VehicleAgent SpawnAmbulanceEVP()
        {
            EnsureInitialized();
            if (roadGraph == null || _spawnerGates.Count == 0)
            {
                return null;
            }

            float ambLen = GetArchetypeLength(VehicleArchetype.Ambulance);
            for (int attempt = 0; attempt < _spawnerGates.Count; attempt++)
            {
                BoundaryGate gate = _spawnerGates[(_rng.Next(_spawnerGates.Count) + attempt) % _spawnerGates.Count];
                if (TrySpawnAtGate(gate, VehicleArchetype.Ambulance, ambLen, 0, out VehicleAgent amb))
                {
                    return amb;
                }
            }

            return null;
        }

        public void StepSpawner(float dt)
        {
            if (dt <= 0f)
            {
                return;
            }

            EnsureInitialized();

            if (roadGraph == null || _spawnerGates.Count == 0)
            {
                return;
            }

            float effectiveRatePerSec = EffectiveSpawnRatePerMinute / 60.0f;
            if (effectiveRatePerSec <= 0f)
            {
                return;
            }

            _spawnAccumulator += effectiveRatePerSec * dt;
            // Cap backlog so temporary congestion doesn't burst-spawn dozens of vehicles at once
            _spawnAccumulator = Mathf.Min(_spawnAccumulator, 3.0f);

            int activeCount = metricsManager != null
                ? metricsManager.ActiveVehicleCount
                : VehicleAgent.ActiveAgents.Count;

            while (_spawnAccumulator >= 1.0f && activeCount < maxActiveVehicles)
            {
                _spawnAccumulator -= 1.0f;
                if (TrySpawnOneVehicle() != null)
                {
                    activeCount++;
                }
                else
                {
                    // Entry lanes are currently full; retain fractional wait and try next step.
                    _spawnAccumulator = Mathf.Min(_spawnAccumulator + 0.5f, 1.0f);
                    break;
                }
            }
        }

        public VehicleAgent TrySpawnOneVehicle()
        {
            EnsureInitialized();
            if (roadGraph == null || _spawnerGates.Count == 0)
            {
                return null;
            }

            int activeCount = metricsManager != null
                ? metricsManager.ActiveVehicleCount
                : VehicleAgent.ActiveAgents.Count;

            if (activeCount >= maxActiveVehicles)
            {
                return null;
            }

            VehicleArchetype archetype = ChooseArchetype();
            float vehLength = GetArchetypeLength(archetype);
            int paintIdx = _rng.Next(VehicleVisuals.UrbanPaintPalette.Length);

            BoundaryGate primaryGate = ChooseSpawnerGate();
            if (TrySpawnAtGate(primaryGate, archetype, vehLength, paintIdx, out VehicleAgent spawned))
            {
                return spawned;
            }

            // Fallback to another spawner gate if the selected gate's entry is temporarily congested
            for (int i = 0; i < _spawnerGates.Count; i++)
            {
                BoundaryGate gate = _spawnerGates[i];
                if (gate != null && gate != primaryGate)
                {
                    if (TrySpawnAtGate(gate, archetype, vehLength, paintIdx, out spawned))
                    {
                        return spawned;
                    }
                }
            }

            return null;
        }

        public void ClearAllVehicles()
        {
            // Destroy all active VehicleAgent GameObjects
            List<VehicleAgent> snapshot = new List<VehicleAgent>(VehicleAgent.ActiveAgents);
            for (int i = 0; i < snapshot.Count; i++)
            {
                VehicleAgent agent = snapshot[i];
                if (agent == null)
                {
                    continue;
                }

                if (Application.isPlaying)
                {
                    agent.gameObject.SetActive(false);
                    Destroy(agent.gameObject);
                }
                else
                {
                    DestroyImmediate(agent.gameObject);
                }
            }

            VehicleAgent.ClearStaticRegistries();

            if (roadGraph != null && roadGraph.lanes != null)
            {
                for (int i = 0; i < roadGraph.lanes.Count; i++)
                {
                    if (roadGraph.lanes[i] != null)
                    {
                        roadGraph.lanes[i].ClearVehicles();
                    }
                }
            }

            if (metricsManager != null)
            {
                metricsManager.ClearAllTrackedVehicles();
            }

            _spawnAccumulator = 0f;
        }

        private bool TrySpawnAtGate(
            BoundaryGate gate,
            VehicleArchetype archetype,
            float vehLength,
            int paintIdx,
            out VehicleAgent agent)
        {
            agent = null;
            if (gate == null || gate.outgoingSpawnerLanes == null || gate.outgoingSpawnerLanes.Count == 0)
            {
                return false;
            }

            // Check which spawner lanes have safe entry clearance
            List<LaneSegment> clearLanes = new List<LaneSegment>(gate.outgoingSpawnerLanes.Count);
            for (int i = 0; i < gate.outgoingSpawnerLanes.Count; i++)
            {
                LaneSegment lane = gate.outgoingSpawnerLanes[i];
                if (lane != null && HasSafeEntryClearance(lane, vehLength))
                {
                    clearLanes.Add(lane);
                }
            }

            if (clearLanes.Count == 0)
            {
                return false;
            }

            RoutePlan plan = RoutePlanner.PlanRouteFromGate(roadGraph, gate, _rng, rushHourActive, clearLanes);
            if (plan != null && plan.IsValid)
            {
                agent = InstantiateVehicle(archetype, plan, paintIdx);
                if (agent != null)
                {
                    return true;
                }
            }

            return false;
        }

        private VehicleAgent InstantiateVehicle(VehicleArchetype archetype, RoutePlan plan, int paintIdx)
        {
            GameObject prefab = GetPrefabForArchetype(archetype);
            Transform parent = vehicleContainer != null ? vehicleContainer : transform;

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, parent);
            }
            else
            {
                go = CreateProceduralFallbackVehicle(archetype, parent);
            }

            int id = _nextVehicleId++;
            go.name = $"Veh_{id:D4}_{archetype}";

            VehicleAgent agent = go.GetComponent<VehicleAgent>();
            if (agent == null)
            {
                agent = go.AddComponent<VehicleAgent>();
            }

            agent.DrivenExternally = drivenExternally;

            // Match initial speed smoothly to avoid rear-end shockwaves at spawn
            float initialSpeed = -1f;
            LaneSegment startLane = plan.StartLane;
            if (startLane != null && startLane.Vehicles.Count > 0)
            {
                float nearestDist = float.PositiveInfinity;
                float nearestSpeed = startLane.speedLimit * 0.7f;
                for (int i = 0; i < startLane.Vehicles.Count; i++)
                {
                    IRoadVehicle v = startLane.Vehicles[i];
                    if (v != null && v.DistanceAlongLane < nearestDist)
                    {
                        nearestDist = v.DistanceAlongLane;
                        nearestSpeed = v.Speed;
                    }
                }

                if (nearestDist < 22.0f)
                {
                    initialSpeed = Mathf.Max(1.0f, nearestSpeed);
                }
            }

            agent.Initialize(id, archetype, plan, metricsManager, initialSpeed, paintIdx);
            return agent;
        }

        private static bool HasSafeEntryClearance(LaneSegment lane, float newVehicleLength)
        {
            float spawnNosePos = newVehicleLength + 0.6f;
            float requiredClearance = spawnNosePos + 2.4f;

            IReadOnlyList<IRoadVehicle> vehicles = lane.Vehicles;
            for (int i = 0; i < vehicles.Count; i++)
            {
                IRoadVehicle v = vehicles[i];
                if (v == null)
                {
                    continue;
                }

                float rearBumper = v.DistanceAlongLane - 0.5f * v.Length;
                if (rearBumper < requiredClearance)
                {
                    return false;
                }
            }

            return true;
        }

        private void RefreshSpawnerGates()
        {
            _spawnerGates.Clear();
            if (roadGraph == null || roadGraph.gates == null)
            {
                return;
            }

            for (int i = 0; i < roadGraph.gates.Count; i++)
            {
                BoundaryGate gate = roadGraph.gates[i];
                if (gate != null && gate.isSpawner && gate.outgoingSpawnerLanes != null && gate.outgoingSpawnerLanes.Count > 0)
                {
                    _spawnerGates.Add(gate);
                }
            }
        }

        private BoundaryGate ChooseSpawnerGate()
        {
            if (_spawnerGates.Count == 1)
            {
                return _spawnerGates[0];
            }

            float totalWeight = 0f;
            float[] weights = new float[_spawnerGates.Count];

            for (int i = 0; i < _spawnerGates.Count; i++)
            {
                float w = GetGateSpawnWeight(_spawnerGates[i].gateId, rushHourActive);
                weights[i] = w;
                totalWeight += w;
            }

            if (totalWeight <= 1e-5f)
            {
                return _spawnerGates[_rng.Next(_spawnerGates.Count)];
            }

            float roll = (float)_rng.NextDouble() * totalWeight;
            float acc = 0f;
            for (int i = 0; i < _spawnerGates.Count; i++)
            {
                acc += weights[i];
                if (roll <= acc)
                {
                    return _spawnerGates[i];
                }
            }

            return _spawnerGates[_spawnerGates.Count - 1];
        }

        private static float GetGateSpawnWeight(string gateId, bool rushHour)
        {
            if (rushHour)
            {
                switch (gateId)
                {
                    case "Gate_W": return 0.45f;
                    case "Gate_NW": return 0.30f;
                    case "Gate_E": return 0.15f;
                    case "Gate_N": return 0.10f;
                    default: return 0.25f;
                }
            }

            switch (gateId)
            {
                case "Gate_W": return 0.35f;
                case "Gate_E": return 0.30f;
                case "Gate_NW": return 0.15f;
                case "Gate_N": return 0.20f;
                default: return 0.25f;
            }
        }

        private VehicleArchetype ChooseArchetype()
        {
            double roll = _rng.NextDouble();
            if (roadGraph != null && roadGraph.topologyMode == CityTopologyMode.BengaluruCBD)
            {
                // Realistic Bengaluru CBD IRC:106 mix: 38% 2W, 20% Auto, 14% Compact, 18% Sedan, 10% BMTC Bus
                if (roll < 0.38) return VehicleArchetype.TwoWheeler;
                if (roll < 0.58) return VehicleArchetype.AutoRickshaw;
                if (roll < 0.72) return VehicleArchetype.CompactCar;
                if (roll < 0.90) return VehicleArchetype.Sedan;
                return VehicleArchetype.BmtcBus;
            }

            if (roll < 0.35)
            {
                return VehicleArchetype.CompactCar;
            }

            if (roll < 0.85)
            {
                return VehicleArchetype.Sedan;
            }

            return VehicleArchetype.VanBus;
        }

        private static float GetArchetypeLength(VehicleArchetype archetype)
        {
            switch (archetype)
            {
                case VehicleArchetype.TwoWheeler: return 2.0f;
                case VehicleArchetype.AutoRickshaw: return 2.7f;
                case VehicleArchetype.CompactCar: return 3.8f;
                case VehicleArchetype.VanBus: return 6.2f;
                case VehicleArchetype.BmtcBus: return 9.0f;
                case VehicleArchetype.Ambulance: return 5.6f;
                default: return 4.5f;
            }
        }

        private GameObject GetPrefabForArchetype(VehicleArchetype archetype)
        {
            switch (archetype)
            {
                case VehicleArchetype.TwoWheeler:
                case VehicleArchetype.AutoRickshaw:
                case VehicleArchetype.BmtcBus:
                case VehicleArchetype.Ambulance:
                    return null; // Use tailored procedural dimensions & styling for Bengaluru IRC:106 vehicles
                case VehicleArchetype.CompactCar: return compactCarPrefab;
                case VehicleArchetype.VanBus: return vanBusPrefab;
                default: return sedanPrefab;
            }
        }

        private GameObject CreateProceduralFallbackVehicle(VehicleArchetype archetype, Transform parent)
        {
            float len = 4.5f;
            float wid = 1.85f;
            float hgt = 1.50f;
            if (archetype == VehicleArchetype.TwoWheeler)
            {
                len = 2.0f;
                wid = 0.80f;
                hgt = 1.15f;
            }
            else if (archetype == VehicleArchetype.AutoRickshaw)
            {
                len = 2.7f;
                wid = 1.35f;
                hgt = 1.70f;
            }
            else if (archetype == VehicleArchetype.CompactCar)
            {
                len = 3.8f;
                wid = 1.75f;
                hgt = 1.45f;
            }
            else if (archetype == VehicleArchetype.VanBus)
            {
                len = 6.2f;
                wid = 2.15f;
                hgt = 2.45f;
            }
            else if (archetype == VehicleArchetype.BmtcBus)
            {
                len = 9.0f;
                wid = 2.45f;
                hgt = 3.00f;
            }
            else if (archetype == VehicleArchetype.Ambulance)
            {
                len = 5.6f;
                wid = 2.05f;
                hgt = 2.45f;
            }

            EnsureFallbackMaterials();

            GameObject root = new GameObject($"Fallback_{archetype}");
            if (parent != null)
            {
                root.transform.SetParent(parent, false);
            }

            BoxCollider col = root.AddComponent<BoxCollider>();
            col.center = new Vector3(0f, hgt * 0.5f, 0f);
            col.size = new Vector3(wid, hgt, len);

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localPosition = new Vector3(0f, hgt * 0.36f, 0f);
            body.transform.localScale = new Vector3(wid, hgt * 0.52f, len);
            RemoveCollider(body);
            body.GetComponent<Renderer>().sharedMaterial = _fallbackBodyMat;

            GameObject cabin = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cabin.name = "Cabin";
            cabin.transform.SetParent(root.transform, false);
            cabin.transform.localPosition = new Vector3(0f, hgt * 0.74f, -len * 0.05f);
            cabin.transform.localScale = new Vector3(wid * 0.86f, hgt * 0.38f, len * 0.54f);
            RemoveCollider(cabin);
            cabin.GetComponent<Renderer>().sharedMaterial = _fallbackGlassMat;

            CreateLightQuad(root.transform, "Headlight_L", new Vector3(-wid * 0.32f, hgt * 0.34f, len * 0.505f), new Vector3(0.28f, 0.14f, 0.04f));
            CreateLightQuad(root.transform, "Headlight_R", new Vector3(wid * 0.32f, hgt * 0.34f, len * 0.505f), new Vector3(0.28f, 0.14f, 0.04f));
            CreateLightQuad(root.transform, "BrakeLight_L", new Vector3(-wid * 0.32f, hgt * 0.34f, -len * 0.505f), new Vector3(0.28f, 0.14f, 0.04f));
            CreateLightQuad(root.transform, "BrakeLight_R", new Vector3(wid * 0.32f, hgt * 0.34f, -len * 0.505f), new Vector3(0.28f, 0.14f, 0.04f));
            CreateLightQuad(root.transform, "LeftSignal_F", new Vector3(-wid * 0.44f, hgt * 0.34f, len * 0.49f), new Vector3(0.14f, 0.14f, 0.08f));
            CreateLightQuad(root.transform, "LeftSignal_R", new Vector3(-wid * 0.44f, hgt * 0.34f, -len * 0.49f), new Vector3(0.14f, 0.14f, 0.08f));
            CreateLightQuad(root.transform, "RightSignal_F", new Vector3(wid * 0.44f, hgt * 0.34f, len * 0.49f), new Vector3(0.14f, 0.14f, 0.08f));
            CreateLightQuad(root.transform, "RightSignal_R", new Vector3(wid * 0.44f, hgt * 0.34f, -len * 0.49f), new Vector3(0.14f, 0.14f, 0.08f));

            root.AddComponent<VehicleVisuals>();
            root.AddComponent<VehicleAgent>();
            return root;
        }

        private void CreateLightQuad(Transform parent, string lightName, Vector3 localPos, Vector3 localScale)
        {
            GameObject lightObj = GameObject.CreatePrimitive(PrimitiveType.Cube);
            lightObj.name = lightName;
            lightObj.transform.SetParent(parent, false);
            lightObj.transform.localPosition = localPos;
            lightObj.transform.localScale = localScale;
            RemoveCollider(lightObj);
            lightObj.GetComponent<Renderer>().sharedMaterial = _fallbackLightMat;
        }

        private static void RemoveCollider(GameObject obj)
        {
            Collider c = obj.GetComponent<Collider>();
            if (c != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(c);
                }
                else
                {
                    DestroyImmediate(c);
                }
            }
        }

        private void EnsureFallbackMaterials()
        {
            if (_fallbackBodyMat == null)
            {
                Shader stdShader = Shader.Find("Standard");
                _fallbackBodyMat = new Material(stdShader)
                {
                    name = "FallbackVehicleBodyMat"
                };
            }

            if (_fallbackGlassMat == null)
            {
                Shader stdShader = Shader.Find("Standard");
                _fallbackGlassMat = new Material(stdShader)
                {
                    name = "FallbackVehicleGlassMat",
                    color = new Color(0.16f, 0.20f, 0.24f, 1f)
                };
            }

            if (_fallbackLightMat == null)
            {
                Shader unlitShader = Shader.Find("Unlit/Color");
                _fallbackLightMat = new Material(unlitShader)
                {
                    name = "FallbackVehicleLightMat",
                    color = Color.white
                };
            }
        }

        private static void DestroyFallbackMaterial(ref Material mat)
        {
            if (mat != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(mat);
                }
                else
                {
                    DestroyImmediate(mat);
                }

                mat = null;
            }
        }
    }
}
