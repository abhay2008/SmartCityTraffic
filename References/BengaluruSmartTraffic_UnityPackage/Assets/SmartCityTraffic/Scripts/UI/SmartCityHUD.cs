using System;
using System.IO;
using SmartCityTraffic.CameraControl;
using SmartCityTraffic.Core;
using SmartCityTraffic.MapOverlay;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using SmartCityTraffic.TrafficAI;
using UnityEngine;

namespace SmartCityTraffic.UI
{
    /// <summary>
    /// Zero-dependency runtime Command Center HUD for Central Bengaluru Smart Traffic.
    /// Switches algorithms, map overlays, scenarios, camera views, spawns ambulances, and exports CSV benchmarks.
    /// </summary>
    public class SmartCityHUD : MonoBehaviour
    {
        private DualViewCameraController _camCtrl;
        private BengaluruMapOverlay _mapOverlay;
        private BengaluruTrafficSpawner _spawner;

        private void Start()
        {
            _camCtrl = FindFirstObjectByType<DualViewCameraController>();
            _mapOverlay = FindFirstObjectByType<BengaluruMapOverlay>();
            _spawner = FindFirstObjectByType<BengaluruTrafficSpawner>();
        }

        private void OnGUI()
        {
            var coord = NetworkCoordinator.Instance;
            GUI.Box(new Rect(12, 12, 340, 420), "BENGALURU CBD SMART TRAFFIC (LHT)");

            float y = 40f;
            if (GUI.Button(new Rect(24, y, 150, 26), _camCtrl != null && _camCtrl.Is2DMode ? "View: 2D Map (Tab)" : "View: 3D City (Tab)"))
                _camCtrl?.ToggleMode();
            if (GUI.Button(new Rect(182, y, 158, 26), "Spawn Ambulance (EVP)"))
                _spawner?.SpawnAmbulanceEVP();

            y += 34f;
            GUI.Label(new Rect(24, y, 310, 20), "Signal Control Algorithm:");
            y += 20f;
            if (coord != null)
            {
                if (GUI.Button(new Rect(24, y, 102, 24), "Fixed-Time")) { coord.ActiveMode = ControlAlgorithmMode.FixedTimeBaseline; coord.ResetMetrics(); }
                if (GUI.Button(new Rect(130, y, 102, 24), "Webster Act")) { coord.ActiveMode = ControlAlgorithmMode.WebsterActuatedLocal; coord.ResetMetrics(); }
                if (GUI.Button(new Rect(236, y, 104, 24), "BATCS MP-GW")) { coord.ActiveMode = ControlAlgorithmMode.SmartBengaluruMPGW; coord.ResetMetrics(); }
                y += 28f;
                GUI.Label(new Rect(24, y, 315, 20), $"Active: {coord.ActiveMode}");
            }

            y += 26f;
            GUI.Label(new Rect(24, y, 310, 20), "Map Overlay (Google Maps / OSM):");
            y += 20f;
            if (_mapOverlay != null)
            {
                if (GUI.Button(new Rect(24, y, 76, 24), "OSM")) _mapOverlay.SetProvider(MapOverlayProvider.OsmFallback);
                if (GUI.Button(new Rect(104, y, 76, 24), "Dark")) _mapOverlay.SetProvider(MapOverlayProvider.CartoDark);
                if (GUI.Button(new Rect(184, y, 76, 24), "G-Road")) _mapOverlay.SetProvider(MapOverlayProvider.GoogleRoadmap);
                if (GUI.Button(new Rect(264, y, 76, 24), "G-Sat")) _mapOverlay.SetProvider(MapOverlayProvider.GoogleSatellite);
                y += 28f;
                float op = GUI.HorizontalSlider(new Rect(24, y + 4, 316, 18), _mapOverlay.overlayOpacity, 0f, 1f);
                if (Mathf.Abs(op - _mapOverlay.overlayOpacity) > 0.01f) _mapOverlay.SetOpacity(op);
            }

            y += 28f;
            GUI.Label(new Rect(24, y, 310, 20), "Sim Speed & Scenarios:");
            y += 20f;
            if (GUI.Button(new Rect(24, y, 72, 24), "1x")) Time.timeScale = 1f;
            if (GUI.Button(new Rect(102, y, 72, 24), "2x")) Time.timeScale = 2f;
            if (GUI.Button(new Rect(180, y, 72, 24), "4x")) Time.timeScale = 4f;
            if (GUI.Button(new Rect(258, y, 82, 24), "Export CSV")) ExportBenchmarkCsv();

            y += 34f;
            if (coord != null)
            {
                float avgDelay = coord.TotalThroughputPcu > 1f ? coord.CumulativeDelayPcuS / coord.TotalThroughputPcu : 0f;
                GUI.Label(new Rect(24, y, 315, 22), $"Active Vehicles: {coord.ActiveVehicles}"); y += 20f;
                GUI.Label(new Rect(24, y, 315, 22), $"Throughput: {coord.TotalThroughputPcu:F1} PCU"); y += 20f;
                GUI.Label(new Rect(24, y, 315, 22), $"Avg Delay: {avgDelay:F2} s / PCU"); y += 20f;
                GUI.Label(new Rect(24, y, 315, 22), $"Spillback Alerts: {coord.SpillbackEvents}"); y += 24f;
            }

            // Quick-Jump Bengaluru Landmarks
            var net = BengaluruRoadNetwork.Instance;
            if (net != null && net.Data != null)
            {
                GUI.Label(new Rect(24, y, 310, 20), "Jump to Bengaluru Junction:");
                y += 20f;
                int shown = 0;
                foreach (var n in net.Data.nodes)
                {
                    if (!n.landmark || shown >= 3) continue;
                    if (GUI.Button(new Rect(24, y, 316, 22), n.name))
                        _camCtrl?.FocusOn(new Vector3(n.x, 0f, n.z), true);
                    y += 24f;
                    shown++;
                }
            }
        }

        private void ExportBenchmarkCsv()
        {
            var coord = NetworkCoordinator.Instance;
            if (coord == null) return;
            DirectoryInfo smartCityRoot = new DirectoryInfo(Application.dataPath).Parent?.Parent;
            string dir = Path.Combine(smartCityRoot != null ? smartCityRoot.FullName : Application.persistentDataPath, "Docs", "Benchmarks");
            Directory.CreateDirectory(dir);
            string file = Path.Combine(dir, $"bengaluru_benchmark_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
            float avgDelay = coord.TotalThroughputPcu > 1f ? coord.CumulativeDelayPcuS / coord.TotalThroughputPcu : 0f;
            string csv = "Timestamp,Mode,Scenario,SimTimeS,ActiveVehicles,ThroughputPCU,AvgDelaySecPerPCU,SpillbackEvents
" +
                         $"{DateTime.Now:O},{coord.ActiveMode},{coord.ActiveScenario},{coord.SimTimeElapsed:F1},{coord.ActiveVehicles},{coord.TotalThroughputPcu:F2},{avgDelay:F2},{coord.SpillbackEvents}
";
            File.WriteAllText(file, csv);
            Debug.Log($"[SmartCityHUD] Exported benchmark CSV to: {file}");
        }
    }
}
