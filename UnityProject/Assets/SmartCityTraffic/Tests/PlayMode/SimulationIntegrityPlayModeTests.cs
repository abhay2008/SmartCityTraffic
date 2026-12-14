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
    public class SimulationIntegrityPlayModeTests
    {
        private readonly List<string> _capturedConsoleIssues = new List<string>();
        private bool _listeningLogs;

        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1.0f;
            if (_listeningLogs)
            {
                Application.logMessageReceived -= HandleLogMessage;
                _listeningLogs = false;
            }

            VehicleAgent.ClearStaticRegistries();
        }

        [UnityTest]
        public IEnumerator SmartCitySimulation_Runs90SecondsRushHourWithZeroErrorsDeadlocksOrIllegalTurns()
        {
            _capturedConsoleIssues.Clear();
            Application.logMessageReceived += HandleLogMessage;
            _listeningLogs = true;

            VehicleAgent.ClearStaticRegistries();
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("SmartCity", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "Failed to start loading SmartCity scene.");
            while (!loadOp.isDone)
            {
                yield return null;
            }

            yield return null;
            yield return null;

            TrafficControllerManager controllerMgr = Object.FindAnyObjectByType<TrafficControllerManager>();
            TrafficSpawner spawner = Object.FindAnyObjectByType<TrafficSpawner>();
            SimulationMetricsManager metrics = Object.FindAnyObjectByType<SimulationMetricsManager>();

            Assert.IsNotNull(controllerMgr, "TrafficControllerManager missing in SmartCity scene.");
            Assert.IsNotNull(spawner, "TrafficSpawner missing in SmartCity scene.");
            Assert.IsNotNull(metrics, "SimulationMetricsManager missing in SmartCity scene.");

            spawner.ClearAllVehicles();
            controllerMgr.ResetAllSignals();
            metrics.ResetMetrics();

            controllerMgr.SetControlMode(ControlMode.NetworkedSmart);
            metrics.SetActiveControlMode(ControlMode.NetworkedSmart);
            spawner.SetSeed(42);
            spawner.SetSpawnRate(85.0f);
            spawner.SetRushHour(true);

            // Run live Unity FixedUpdate loop at 8x timeScale until >= 90 s simulated time.
            Time.timeScale = 8.0f;
            float startRealtime = Time.realtimeSinceStartup;
            while (metrics.SimulatedTimeSeconds < 90.0f && (Time.realtimeSinceStartup - startRealtime) < 40.0f)
            {
                yield return null;
            }

            Time.timeScale = 1.0f;

            Assert.GreaterOrEqual(metrics.SimulatedTimeSeconds, 90.0f, "Simulation did not reach 90 s within wall-clock timeout.");
            Assert.GreaterOrEqual(metrics.CompletedVehicleCount, 20, "Expected >= 20 completed trips over 90 s rush-hour run.");
            Assert.Less(metrics.MaxWaitSeconds, 75.0f, "Detected potential deadlock (maxWaitSeconds >= 75 s).");
            Assert.Greater(metrics.AverageSpeedMps, 0.5f, "Active traffic appears stalled (averageSpeedMps <= 0.5).");

            // Junction & one-way coverage checks
            bool isBengaluru = controllerMgr != null && controllerMgr.roadGraph != null &&
                               controllerMgr.roadGraph.topologyMode == CityTopologyMode.BengaluruCBD;
            if (isBengaluru)
            {
                string[] blrLandmarks = { "N_6", "N_90", "N_74", "N_9", "N_60", "N_59" };
                int traversedLandmarks = 0;
                for (int i = 0; i < blrLandmarks.Length; i++)
                {
                    if (metrics.GetJunctionTraversalCount(blrLandmarks[i]) > 0)
                    {
                        traversedLandmarks++;
                    }
                }
                Assert.GreaterOrEqual(traversedLandmarks, 3, "Expected at least 3 major Bengaluru CBD landmarks traversed in 90 s.");

                int traversedSignalized = 0;
                for (int i = 0; i < controllerMgr.signalControllers.Count; i++)
                {
                    SmartCityTraffic.Signals.SignalController sc = controllerMgr.signalControllers[i];
                    if (sc != null && sc.intersectionNode != null &&
                        metrics.GetJunctionTraversalCount(sc.intersectionNode.nodeId) > 0)
                    {
                        traversedSignalized++;
                    }
                }
                Assert.GreaterOrEqual(traversedSignalized, 12, "Expected >= 12 Bengaluru signalized junctions traversed in 90 s.");

                int traversedOneWays = 0;
                var corridors = controllerMgr.roadGraph.corridors;
                for (int i = 0; i < corridors.Count; i++)
                {
                    if (corridors[i] != null && corridors[i].isOneWay &&
                        metrics.GetCorridorTraversalCount(corridors[i].corridorId) > 0)
                    {
                        traversedOneWays++;
                    }
                }
                Assert.GreaterOrEqual(traversedOneWays, 20, "Expected >= 20 Bengaluru one-way corridors traversed in 90 s.");
            }
            else
            {
                string[] expectedJunctions = { "J4_A", "J4_B", "J4_C", "JT_1", "JT_2", "RB_1" };
                for (int i = 0; i < expectedJunctions.Length; i++)
                {
                    string jId = expectedJunctions[i];
                    Assert.Greater(
                        metrics.GetJunctionTraversalCount(jId),
                        0,
                        $"Junction '{jId}' had zero vehicle traversals during 90 s rush-hour run.");
                }

                // All 4 one-way corridors traversed.
                string[] expectedOneWays = { "Seg_Bypass_SW", "Seg_Loop_SE", "Seg_Feeder_NW", "Seg_Relief_NE" };
                for (int i = 0; i < expectedOneWays.Length; i++)
                {
                    string cId = expectedOneWays[i];
                    Assert.Greater(
                        metrics.GetCorridorTraversalCount(cId),
                        0,
                        $"One-way corridor '{cId}' had zero traversals during 90 s rush-hour run.");
                }
            }

            // Verify every active vehicle has a legal route obeying one-ways and no U-turns.
            IReadOnlyList<VehicleAgent> active = VehicleAgent.ActiveAgents;
            for (int i = 0; i < active.Count; i++)
            {
                VehicleAgent agent = active[i];
                if (agent == null)
                {
                    continue;
                }

                RoutePlan route = agent.Route;
                Assert.IsNotNull(route);
                Assert.IsTrue(route.IsValid, $"Vehicle {agent.VehicleId} has invalid route.");

                for (int cIdx = 0; cIdx < route.connectors.Count; cIdx++)
                {
                    JunctionConnector c = route.connectors[cIdx];
                    Assert.IsNotNull(c);
                    Assert.IsTrue(
                        c.turnType == TurnType.Straight || c.turnType == TurnType.Left || c.turnType == TurnType.Right,
                        $"Illegal turn type on vehicle {agent.VehicleId}.");

                    if (c.outgoingLane != null && c.outgoingLane.isOneWay && !c.outgoingLane.isRoundaboutArc)
                    {
                        Assert.AreEqual(
                            c.intersectionNode.nodeId,
                            c.outgoingLane.fromNodeId,
                            $"Vehicle {agent.VehicleId} routed into one-way '{c.outgoingLane.laneId}' against flow.");
                    }
                }
            }

            TestContext.Out.WriteLine(
                $"[Integrity 90s] SimTime={metrics.SimulatedTimeSeconds:F1}s Completed={metrics.CompletedVehicleCount} " +
                $"Active={metrics.ActiveVehicleCount} AvgWait={metrics.AverageWaitSeconds:F2}s MaxWait={metrics.MaxWaitSeconds:F2}s");

            Assert.AreEqual(
                0,
                _capturedConsoleIssues.Count,
                "Console errors/warnings detected:\n" + string.Join("\n", _capturedConsoleIssues));
        }

        private void HandleLogMessage(string condition, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Assert || type == LogType.Exception || type == LogType.Warning)
            {
                _capturedConsoleIssues.Add($"[{type}] {condition}");
            }
        }
    }
}
