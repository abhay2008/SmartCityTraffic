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
        [SerializeField] private float completedPcuSum;
        [SerializeField] private float cumulativeDelayPcuSeconds;
        [SerializeField] private int spillbackEvents;
        [SerializeField] private int totalSpawnedCount;
        [SerializeField] private float completedWaitSumSeconds;
        [SerializeField] private float completedMaxWaitSeconds;
        [SerializeField] private float simulatedTimeSeconds;
        [SerializeField] private ControlMode activeControlMode = ControlMode.FixedTime;
        [SerializeField] private SimulationScenario activeScenario = SimulationScenario.NormalDay;

        private readonly List<VehicleAgent> _activeVehicles = new List<VehicleAgent>(240);
        private readonly HashSet<int> _reportedSpillbackIds = new HashSet<int>();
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
        public SimulationScenario ActiveScenario => activeScenario;
        public int SpillbackEvents => spillbackEvents;
        public float CompletedPcuSum => completedPcuSum;
        public float CumulativeDelayPcuSeconds => cumulativeDelayPcuSeconds;

        public void SetActiveScenario(SimulationScenario scenario)
        {
            activeScenario = scenario;
        }

        public void RecordDelayPcuSeconds(float pcuSeconds)
        {
            if (pcuSeconds > 0f)
            {
                cumulativeDelayPcuSeconds += pcuSeconds;
            }
        }

        public void ReportSpillbackHold(VehicleAgent vehicle)
        {
            if (vehicle != null && _reportedSpillbackIds.Add(vehicle.VehicleId))
            {
                spillbackEvents++;
            }
        }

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
                ComputeActiveTelemetry(out float activeWaitSum, out _, out _, out _);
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
                ComputeActiveTelemetry(out _, out float activeMaxWait, out _, out _);
                return Mathf.Max(completedMaxWaitSeconds, activeMaxWait);
            }
        }

        public float AverageSpeedMps
        {
            get
            {
                ComputeActiveTelemetry(out _, out _, out float avgSpeed, out _);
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
                completedPcuSum += vehicle.PcuWeight;
                _reportedSpillbackIds.Remove(vehicle.VehicleId);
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
            ComputeActiveTelemetry(out float activeWaitSum, out float activeMaxWait, out float avgSpeed, out float activePcuSum);

            int activeCount = _activeVehicles.Count;
            int totalVeh = completedVehicleCount + activeCount;
            float avgWait = totalVeh > 0 ? (completedWaitSumSeconds + activeWaitSum) / totalVeh : 0f;
            float maxWait = Mathf.Max(completedMaxWaitSeconds, activeMaxWait);
            float throughput = simulatedTimeSeconds > 0.1f
                ? completedVehicleCount / (simulatedTimeSeconds / 60.0f)
                : 0f;
            float throughputPcu = simulatedTimeSeconds > 0.1f
                ? completedPcuSum / (simulatedTimeSeconds / 60.0f)
                : 0f;
            float totalPcu = completedPcuSum + activePcuSum;
            float avgDelayPerPcu = totalPcu > 0.1f ? cumulativeDelayPcuSeconds / totalPcu : avgWait;

            return new SimulationMetricsSnapshot
            {
                activeVehicleCount = activeCount,
                completedVehicleCount = completedVehicleCount,
                totalSpawnedCount = totalSpawnedCount,
                throughputVehiclesPerMinute = throughput,
                throughputPcuPerMinute = throughputPcu,
                averageWaitSeconds = avgWait,
                averageDelayPerPcuSeconds = avgDelayPerPcu,
                maxWaitSeconds = maxWait,
                averageSpeedMps = avgSpeed,
                simulatedTimeSeconds = simulatedTimeSeconds,
                spillbackEvents = spillbackEvents,
                activeControlMode = activeControlMode,
                activeScenario = activeScenario
            };
        }

        public string ExportBenchmarkCsv(string outputDirectory = null)
        {
            if (string.IsNullOrEmpty(outputDirectory))
            {
                System.IO.DirectoryInfo root = new System.IO.DirectoryInfo(Application.dataPath).Parent?.Parent;
                outputDirectory = System.IO.Path.Combine(
                    root != null ? root.FullName : Application.persistentDataPath,
                    "Docs",
                    "Benchmarks");
            }

            System.IO.Directory.CreateDirectory(outputDirectory);
            string filePath = System.IO.Path.Combine(
                outputDirectory,
                $"bengaluru_benchmark_{System.DateTime.Now:yyyyMMdd_HHmmss}.csv");

            SimulationMetricsSnapshot snap = GetSnapshot();
            string csv =
                "Timestamp,ControlMode,Scenario,SimTimeS,ActiveVehicles,CompletedVehicles,ThroughputVehPerMin,ThroughputPcuPerMin,AvgWaitSec,AvgDelaySecPerPCU,MaxWaitSec,AvgSpeedMps,SpillbackEvents\n" +
                $"{System.DateTime.Now:O},{snap.activeControlMode},{snap.activeScenario},{snap.simulatedTimeSeconds:F1},{snap.activeVehicleCount},{snap.completedVehicleCount},{snap.throughputVehiclesPerMinute:F2},{snap.throughputPcuPerMinute:F2},{snap.averageWaitSeconds:F2},{snap.averageDelayPerPcuSeconds:F2},{snap.maxWaitSeconds:F2},{snap.averageSpeedMps:F2},{snap.spillbackEvents}\n";

            System.IO.File.WriteAllText(filePath, csv);
            return filePath;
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
            completedPcuSum = 0f;
            cumulativeDelayPcuSeconds = 0f;
            spillbackEvents = 0;
            _reportedSpillbackIds.Clear();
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

        private void ComputeActiveTelemetry(out float activeWaitSum, out float activeMaxWait, out float avgSpeed, out float activePcuSum)
        {
            activeWaitSum = 0f;
            activeMaxWait = 0f;
            activePcuSum = 0f;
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

                activePcuSum += v.PcuWeight;
                float w = Mathf.Max(0f, v.WaitSeconds);
                activeWaitSum += w;
                if (w > activeMaxWait)
                {
                    activeMaxWait = w;
                }

                speedSum += v.Speed;
                validCount++;
            }

            avgSpeed = validCount > 0 ? speedSum / validCount : 0f;
        }
    }
}
