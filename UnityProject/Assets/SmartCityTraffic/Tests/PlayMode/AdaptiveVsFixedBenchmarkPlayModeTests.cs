using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.TrafficAI;

namespace SmartCityTraffic.Tests.PlayMode
{
    [TestFixture]
    public class AdaptiveVsFixedBenchmarkPlayModeTests
    {
        private const int BenchmarkSeed = 42;
        private const float BenchmarkSpawnRatePerMinute = 55.0f;
        private const float BenchmarkDurationSeconds = 120.0f;
        private const float FixedStepDt = 0.02f;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1.0f;
            VehicleAgent.ClearStaticRegistries();
        }

        [UnityTest]
        public IEnumerator PairedBenchmark_LocalAdaptiveAndNetworkedSmart_OutperformFixedTimeWithZeroDeadlocks()
        {
            SimulationMetricsSnapshot fixedSnap = default;
            SimulationMetricsSnapshot localSnap = default;
            SimulationMetricsSnapshot smartSnap = default;

            yield return RunSingleModeBenchmark(ControlMode.FixedTime, s => fixedSnap = s);
            yield return RunSingleModeBenchmark(ControlMode.LocalAdaptive, s => localSnap = s);
            yield return RunSingleModeBenchmark(ControlMode.NetworkedSmart, s => smartSnap = s);

            TestContext.Out.WriteLine(
                $"[Benchmark FixedTime]      avgWait={fixedSnap.averageWaitSeconds:F2}s, maxWait={fixedSnap.maxWaitSeconds:F2}s, " +
                $"completed={fixedSnap.completedVehicleCount}, throughput={fixedSnap.throughputVehiclesPerMinute:F1}/min, avgSpeed={fixedSnap.averageSpeedMps:F2}m/s");
            TestContext.Out.WriteLine(
                $"[Benchmark LocalAdaptive]  avgWait={localSnap.averageWaitSeconds:F2}s, maxWait={localSnap.maxWaitSeconds:F2}s, " +
                $"completed={localSnap.completedVehicleCount}, throughput={localSnap.throughputVehiclesPerMinute:F1}/min, avgSpeed={localSnap.averageSpeedMps:F2}m/s");
            TestContext.Out.WriteLine(
                $"[Benchmark NetworkedSmart] avgWait={smartSnap.averageWaitSeconds:F2}s, maxWait={smartSnap.maxWaitSeconds:F2}s, " +
                $"completed={smartSnap.completedVehicleCount}, throughput={smartSnap.throughputVehiclesPerMinute:F1}/min, avgSpeed={smartSnap.averageSpeedMps:F2}m/s");

            Assert.GreaterOrEqual(fixedSnap.completedVehicleCount, 25, "FixedTime completed too few vehicles.");
            Assert.GreaterOrEqual(localSnap.completedVehicleCount, 25, "LocalAdaptive completed too few vehicles.");
            Assert.GreaterOrEqual(smartSnap.completedVehicleCount, 25, "NetworkedSmart completed too few vehicles.");

            Assert.Less(fixedSnap.maxWaitSeconds, 90.0f, "FixedTime deadlocked.");
            Assert.Less(localSnap.maxWaitSeconds, 75.0f, "LocalAdaptive deadlocked.");
            Assert.Less(smartSnap.maxWaitSeconds, 75.0f, "NetworkedSmart deadlocked.");

            Assert.LessOrEqual(
                localSnap.averageWaitSeconds,
                fixedSnap.averageWaitSeconds * 0.90f,
                $"Expected LocalAdaptive avgWait ({localSnap.averageWaitSeconds:F2}s) <= 0.90 * FixedTime ({fixedSnap.averageWaitSeconds:F2}s).");

            Assert.LessOrEqual(
                smartSnap.averageWaitSeconds,
                fixedSnap.averageWaitSeconds * 0.82f,
                $"Expected NetworkedSmart avgWait ({smartSnap.averageWaitSeconds:F2}s) <= 0.82 * FixedTime ({fixedSnap.averageWaitSeconds:F2}s).");
        }

        private static IEnumerator RunSingleModeBenchmark(
            ControlMode mode,
            System.Action<SimulationMetricsSnapshot> onComplete)
        {
            VehicleAgent.ClearStaticRegistries();
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("SmartCity", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, $"Failed to load SmartCity scene for {mode}.");
            while (!loadOp.isDone)
            {
                yield return null;
            }

            yield return null;
            yield return null;

            TrafficControllerManager controllerMgr = Object.FindAnyObjectByType<TrafficControllerManager>();
            TrafficSpawner spawner = Object.FindAnyObjectByType<TrafficSpawner>();
            SimulationMetricsManager metrics = Object.FindAnyObjectByType<SimulationMetricsManager>();

            Assert.IsNotNull(controllerMgr);
            Assert.IsNotNull(spawner);
            Assert.IsNotNull(metrics);

            controllerMgr.DrivenExternally = true;
            spawner.DrivenExternally = true;
            metrics.DrivenExternally = true;

            spawner.ClearAllVehicles();
            controllerMgr.ResetAllSignals();
            metrics.ResetMetrics();

            spawner.SetSeed(BenchmarkSeed);
            spawner.SetSpawnRate(BenchmarkSpawnRatePerMinute);
            spawner.SetRushHour(true);

            controllerMgr.SetControlMode(mode);
            metrics.SetActiveControlMode(mode);

            int totalSteps = Mathf.RoundToInt(BenchmarkDurationSeconds / FixedStepDt);
            List<VehicleAgent> agentScratch = new List<VehicleAgent>(160);

            for (int step = 0; step < totalSteps; step++)
            {
                controllerMgr.StepSimulation(FixedStepDt);

                agentScratch.Clear();
                IReadOnlyList<VehicleAgent> active = VehicleAgent.ActiveAgents;
                for (int i = 0; i < active.Count; i++)
                {
                    if (active[i] != null)
                    {
                        agentScratch.Add(active[i]);
                    }
                }

                for (int i = 0; i < agentScratch.Count; i++)
                {
                    VehicleAgent agent = agentScratch[i];
                    if (agent != null && !agent.IsCompleted)
                    {
                        agent.StepAgent(FixedStepDt);
                    }
                }

                spawner.StepSpawner(FixedStepDt);
                metrics.StepMetrics(FixedStepDt);

                if ((step % 250) == 249)
                {
                    yield return null;
                }
            }

            VehicleAgent worstVeh = null;
            IReadOnlyList<VehicleAgent> endActive = VehicleAgent.ActiveAgents;
            for (int i = 0; i < endActive.Count; i++)
            {
                if (endActive[i] != null && (worstVeh == null || endActive[i].WaitSeconds > worstVeh.WaitSeconds))
                {
                    worstVeh = endActive[i];
                }
            }
            if (worstVeh != null)
            {
                string loc = worstVeh.CurrentLane != null
                    ? worstVeh.CurrentLane.laneId
                    : (worstVeh.CurrentConnector != null ? worstVeh.CurrentConnector.connectorId : "parking/none");
                TestContext.Out.WriteLine($"[Benchmark {mode} WorstActive] Veh#{worstVeh.VehicleId} wait={worstVeh.WaitSeconds:F2}s at {loc} (speed={worstVeh.Speed:F2})");
            }

            onComplete?.Invoke(metrics.GetSnapshot());
        }
    }
}
