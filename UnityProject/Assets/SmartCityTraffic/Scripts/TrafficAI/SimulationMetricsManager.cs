using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.TrafficAI
{
    [DisallowMultipleComponent]
    public class SimulationMetricsManager : MonoBehaviour
    {
        [Header("Execution Mode")]
        [SerializeField] private bool drivenExternally;

        [Header("Live Runtime Telemetry (Read-Only)")]
        [SerializeField] private int completedVehicleCount;
        [SerializeField] private int totalSpawnedCount;
        [SerializeField] private float completedWaitSumSeconds;
        [SerializeField] private float completedMaxWaitSeconds;
        [SerializeField] private float simulatedTimeSeconds;
        [SerializeField] private ControlMode activeControlMode = ControlMode.FixedTime;

        private readonly List<VehicleAgent> _activeVehicles = new List<VehicleAgent>(160);
        private readonly HashSet<string> _visitedJunctionIds = new HashSet<string>();
        private readonly HashSet<string> _visitedCorridorIds = new HashSet<string>();
        private readonly Dictionary<string, int> _junctionTraversalCounts = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _corridorTraversalCounts = new Dictionary<string, int>();

        public bool DrivenExternally
        {
            get => drivenExternally;
            set => drivenExternally = value;
        }

        public IReadOnlyList<VehicleAgent> ActiveVehicles => _activeVehicles;
        public int ActiveVehicleCount => _activeVehicles.Count;
        public int CompletedVehicleCount => completedVehicleCount;
        public int TotalSpawnedCount => totalSpawnedCount;
        public float SimulatedTimeSeconds => simulatedTimeSeconds;
        public ControlMode ActiveControlMode => activeControlMode;

        public IReadOnlyCollection<string> VisitedJunctionIds => _visitedJunctionIds;
        public IReadOnlyCollection<string> VisitedCorridorIds => _visitedCorridorIds;
        public IReadOnlyDictionary<string, int> JunctionTraversalCounts => _junctionTraversalCounts;
        public IReadOnlyDictionary<string, int> CorridorTraversalCounts => _corridorTraversalCounts;

        public float ThroughputPerMinute
        {
            get
            {
                if (simulatedTimeSeconds <= 0.1f)
                {
                    return 0f;
                }

                return completedVehicleCount / (simulatedTimeSeconds / 60.0f);
            }
        }

        public float AverageWaitSeconds
        {
            get
            {
                ComputeActiveTelemetry(out float activeWaitSum, out _, out _);
                int totalCount = completedVehicleCount + _activeVehicles.Count;
                if (totalCount <= 0)
                {
                    return 0f;
                }

                return (completedWaitSumSeconds + activeWaitSum) / totalCount;
            }
        }

        public float MaxWaitSeconds
        {
            get
            {
                ComputeActiveTelemetry(out _, out float activeMaxWait, out _);
                return Mathf.Max(completedMaxWaitSeconds, activeMaxWait);
            }
        }

        public float AverageSpeedMps
        {
            get
            {
                ComputeActiveTelemetry(out _, out _, out float avgSpeed);
                return avgSpeed;
            }
        }

        private void FixedUpdate()
        {
            if (!drivenExternally)
            {
                StepMetrics(Time.fixedDeltaTime);
            }
        }

        public void StepMetrics(float dt)
        {
            if (dt > 0f)
            {
                simulatedTimeSeconds += dt;
            }
        }

        public void SetActiveControlMode(ControlMode mode)
        {
            activeControlMode = mode;
        }

        public void RegisterSpawnedVehicle(VehicleAgent vehicle)
        {
            if (vehicle == null)
            {
                return;
            }

            if (!_activeVehicles.Contains(vehicle))
            {
                _activeVehicles.Add(vehicle);
                totalSpawnedCount++;
            }
        }

        public void NotifyVehicleCompleted(VehicleAgent vehicle)
        {
            if (vehicle == null)
            {
                return;
            }

            if (_activeVehicles.Remove(vehicle))
            {
                completedVehicleCount++;
                float wait = Mathf.Max(0f, vehicle.WaitSeconds);
                completedWaitSumSeconds += wait;
                if (wait > completedMaxWaitSeconds)
                {
                    completedMaxWaitSeconds = wait;
                }
            }
        }

        public void UnregisterVehicleWithoutCompletion(VehicleAgent vehicle)
        {
            if (vehicle != null)
            {
                _activeVehicles.Remove(vehicle);
            }
        }

        public void NotifyJunctionTraversed(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            _visitedJunctionIds.Add(nodeId);
            if (_junctionTraversalCounts.TryGetValue(nodeId, out int count))
            {
                _junctionTraversalCounts[nodeId] = count + 1;
            }
            else
            {
                _junctionTraversalCounts[nodeId] = 1;
            }
        }

        public void NotifyCorridorTraversed(string corridorId)
        {
            if (string.IsNullOrEmpty(corridorId))
            {
                return;
            }

            _visitedCorridorIds.Add(corridorId);
            if (_corridorTraversalCounts.TryGetValue(corridorId, out int count))
            {
                _corridorTraversalCounts[corridorId] = count + 1;
            }
            else
            {
                _corridorTraversalCounts[corridorId] = 1;
            }
        }

        public int GetJunctionTraversalCount(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                return 0;
            }

            return _junctionTraversalCounts.TryGetValue(nodeId, out int count) ? count : 0;
        }

        public int GetCorridorTraversalCount(string corridorId)
        {
            if (string.IsNullOrEmpty(corridorId))
            {
                return 0;
            }

            return _corridorTraversalCounts.TryGetValue(corridorId, out int count) ? count : 0;
        }

        public SimulationMetricsSnapshot GetSnapshot()
        {
            ComputeActiveTelemetry(out float activeWaitSum, out float activeMaxWait, out float avgSpeed);

            int activeCount = _activeVehicles.Count;
            int totalVeh = completedVehicleCount + activeCount;
            float avgWait = totalVeh > 0 ? (completedWaitSumSeconds + activeWaitSum) / totalVeh : 0f;
            float maxWait = Mathf.Max(completedMaxWaitSeconds, activeMaxWait);
            float throughput = simulatedTimeSeconds > 0.1f
                ? completedVehicleCount / (simulatedTimeSeconds / 60.0f)
                : 0f;

            return new SimulationMetricsSnapshot
            {
                activeVehicleCount = activeCount,
                completedVehicleCount = completedVehicleCount,
                totalSpawnedCount = totalSpawnedCount,
                throughputVehiclesPerMinute = throughput,
                averageWaitSeconds = avgWait,
                maxWaitSeconds = maxWait,
                averageSpeedMps = avgSpeed,
                simulatedTimeSeconds = simulatedTimeSeconds,
                activeControlMode = activeControlMode
            };
        }

        public void ResetMetrics()
        {
            // Prune any destroyed references first
            for (int i = _activeVehicles.Count - 1; i >= 0; i--)
            {
                if (_activeVehicles[i] == null)
                {
                    _activeVehicles.RemoveAt(i);
                }
                else
                {
                    _activeVehicles[i].ResetWaitTracking(resetRoundaboutWait: false);
                }
            }

            completedVehicleCount = 0;
            totalSpawnedCount = _activeVehicles.Count;
            completedWaitSumSeconds = 0f;
            completedMaxWaitSeconds = 0f;
            simulatedTimeSeconds = 0f;
            _visitedJunctionIds.Clear();
            _visitedCorridorIds.Clear();
            _junctionTraversalCounts.Clear();
            _corridorTraversalCounts.Clear();
        }

        public void ClearAllTrackedVehicles()
        {
            _activeVehicles.Clear();
            ResetMetrics();
        }

        private void ComputeActiveTelemetry(out float activeWaitSum, out float activeMaxWait, out float avgSpeed)
        {
            activeWaitSum = 0f;
            activeMaxWait = 0f;
            float speedSum = 0f;
            int validCount = 0;

            for (int i = _activeVehicles.Count - 1; i >= 0; i--)
            {
                VehicleAgent v = _activeVehicles[i];
                if (v == null)
                {
                    _activeVehicles.RemoveAt(i);
                    continue;
                }

                float w = Mathf.Max(0f, v.WaitSeconds);
                activeWaitSum += w;
                if (w > activeMaxWait)
                {
                    activeMaxWait = w;
                }

                if (!v.IsParked)
                {
                    speedSum += v.Speed;
                    validCount++;
                }
            }

            avgSpeed = validCount > 0 ? speedSum / validCount : 0f;
        }
    }
}
