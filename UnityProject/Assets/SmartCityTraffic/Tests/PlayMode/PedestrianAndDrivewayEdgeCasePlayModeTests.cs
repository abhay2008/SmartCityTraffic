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
    public class PedestrianAndDrivewayEdgeCasePlayModeTests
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
            PedestrianAgent.ClearStaticRegistries();
            PedestrianCrosswalk.ClearStaticRegistries();
        }

        [UnityTest]
        public IEnumerator SmartCity_45sRushHour_ZeroPedestrianHits_SafeRoundaboutSidewalk_AndPedSeparation()
        {
            _capturedConsoleIssues.Clear();
            Application.logMessageReceived += HandleLogMessage;
            _listeningLogs = true;

            VehicleAgent.ClearStaticRegistries();
            PedestrianAgent.ClearStaticRegistries();
            PedestrianCrosswalk.ClearStaticRegistries();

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

            // Locate roundabout RB_1 center for sidewalk containment check
            Vector3 rb1Center = Vector3.zero;
            bool foundRb1 = false;
            IntersectionNode[] nodes = Object.FindObjectsByType<IntersectionNode>(FindObjectsSortMode.None);
            for (int i = 0; i < nodes.Length; i++)
            {
                if (nodes[i] != null && nodes[i].nodeId == "RB_1")
                {
                    rb1Center = nodes[i].transform.position;
                    foundRb1 = true;
                    break;
                }
            }

            spawner.ClearAllVehicles();
            controllerMgr.ResetAllSignals();
            metrics.ResetMetrics();

            controllerMgr.SetControlMode(ControlMode.NetworkedSmart);
            metrics.SetActiveControlMode(ControlMode.NetworkedSmart);
            spawner.SetSeed(77);
            spawner.SetSpawnRate(75.0f);
            spawner.SetRushHour(true);

            int vehiclePedestrianCollisions = 0;
            int roundaboutAsphaltViolations = 0;
            float minPedPedSeparation = float.MaxValue;
            int maxActivePedestriansSeen = 0;
            string firstCollisionDetail = string.Empty;
            string firstRbViolationDetail = string.Empty;

            Time.timeScale = 6.0f;
            float startRealtime = Time.realtimeSinceStartup;
            while (metrics.SimulatedTimeSeconds < 45.0f && (Time.realtimeSinceStartup - startRealtime) < 35.0f)
            {
                IReadOnlyList<PedestrianAgent> peds = PedestrianAgent.ActivePedestrians;
                IReadOnlyList<VehicleAgent> vehs = VehicleAgent.ActiveAgents;

                if (peds != null)
                {
                    if (peds.Count > maxActivePedestriansSeen)
                    {
                        maxActivePedestriansSeen = peds.Count;
                    }

                    // 1. Check pedestrian-vehicle oriented bounding-box collisions
                    if (vehs != null)
                    {
                        for (int vIdx = 0; vIdx < vehs.Count; vIdx++)
                        {
                            VehicleAgent v = vehs[vIdx];
                            if (v == null || v.IsCompleted)
                            {
                                continue;
                            }

                            Vector3 vPos = v.transform.position;
                            Vector3 vFwd = v.transform.forward;
                            vFwd.y = 0f;
                            if (vFwd.sqrMagnitude < 1e-5f)
                            {
                                continue;
                            }
                            vFwd.Normalize();
                            Vector3 vRight = new Vector3(vFwd.z, 0f, -vFwd.x);
                            float halfLen = v.Length * 0.5f + 0.12f;
                            float halfWid = v.Width * 0.5f + 0.12f;

                            for (int pIdx = 0; pIdx < peds.Count; pIdx++)
                            {
                                PedestrianAgent p = peds[pIdx];
                                if (p == null)
                                {
                                    continue;
                                }

                                Vector3 delta = p.transform.position - vPos;
                                delta.y = 0f;
                                if (delta.sqrMagnitude > 25.0f)
                                {
                                    continue;
                                }

                                float fwd = Mathf.Abs(Vector3.Dot(delta, vFwd));
                                float lat = Mathf.Abs(Vector3.Dot(delta, vRight));
                                if (fwd < halfLen && lat < halfWid)
                                {
                                    vehiclePedestrianCollisions++;
                                    if (string.IsNullOrEmpty(firstCollisionDetail))
                                    {
                                        firstCollisionDetail =
                                            $"t={metrics.SimulatedTimeSeconds:F1}s Veh#{v.VehicleId}({v.Archetype}, speed={v.Speed:F2}) " +
                                            $"hit Ped#{p.PedestrianId}(crossing={p.IsCrossing}) fwd={fwd:F2} lat={lat:F2}";
                                    }
                                }
                            }
                        }
                    }

                    // 2. Check roundabout RB_1 asphalt containment for non-crossing pedestrians
                    if (foundRb1)
                    {
                        for (int pIdx = 0; pIdx < peds.Count; pIdx++)
                        {
                            PedestrianAgent p = peds[pIdx];
                            if (p == null || p.IsCrossing)
                            {
                                continue;
                            }

                            Vector3 d = p.transform.position - rb1Center;
                            d.y = 0f;
                            float r = d.magnitude;
                            // Roundabout outer apron radius is 17.5 m; sidewalk begins at 17.75 m
                            if (r < 17.45f)
                            {
                                roundaboutAsphaltViolations++;
                                if (string.IsNullOrEmpty(firstRbViolationDetail))
                                {
                                    firstRbViolationDetail =
                                        $"t={metrics.SimulatedTimeSeconds:F1}s Ped#{p.PedestrianId} on RB_1 asphalt at r={r:F2} m";
                                }
                            }
                        }
                    }

                    // 3. Check pedestrian-pedestrian minimum separation
                    for (int i = 0; i < peds.Count; i++)
                    {
                        PedestrianAgent a = peds[i];
                        if (a == null) continue;
                        for (int j = i + 1; j < peds.Count; j++)
                        {
                            PedestrianAgent b = peds[j];
                            if (b == null) continue;
                            float d = Vector3.Distance(
                                new Vector3(a.transform.position.x, 0f, a.transform.position.z),
                                new Vector3(b.transform.position.x, 0f, b.transform.position.z));
                            if (d < minPedPedSeparation)
                            {
                                minPedPedSeparation = d;
                            }
                        }
                    }
                }

                yield return null;
            }

            Time.timeScale = 1.0f;

            TestContext.Out.WriteLine(
                $"[PedestrianEdgeCase 45s] SimTime={metrics.SimulatedTimeSeconds:F1}s MaxPeds={maxActivePedestriansSeen} " +
                $"Collisions={vehiclePedestrianCollisions} RB1Violations={roundaboutAsphaltViolations} MinPedSep={minPedPedSeparation:F3}m");

            Assert.GreaterOrEqual(metrics.SimulatedTimeSeconds, 45.0f, "Simulation did not reach 45 s within wall-clock timeout.");
            Assert.Greater(maxActivePedestriansSeen, 0, "Expected active pedestrians in SmartCity scene.");
            Assert.AreEqual(0, vehiclePedestrianCollisions,
                $"Detected {vehiclePedestrianCollisions} vehicle-pedestrian collision frame(s)! First: {firstCollisionDetail}");
            Assert.AreEqual(0, roundaboutAsphaltViolations,
                $"Detected {roundaboutAsphaltViolations} non-crossing pedestrian frame(s) on RB_1 asphalt! First: {firstRbViolationDetail}");
            if (maxActivePedestriansSeen >= 2)
            {
                Assert.GreaterOrEqual(minPedPedSeparation, 0.35f,
                    $"Pedestrians overlapped too closely! Min separation={minPedPedSeparation:F3} m.");
            }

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
