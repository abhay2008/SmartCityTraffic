using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.CameraSystem;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.TrafficAI;
using SmartCityTraffic.UI;

namespace SmartCityTraffic.Tests.PlayMode
{
    [TestFixture]
    public class ViewCameraAndUIPlayModeTests
    {
        [TearDown]
        public void TearDown()
        {
            Time.timeScale = 1.0f;
            VehicleAgent.ClearStaticRegistries();
        }

        [UnityTest]
        public IEnumerator CameraViewToggle_JunctionPresets_OverlayAndDashboardUI_WorkEndToEnd()
        {
            VehicleAgent.ClearStaticRegistries();
            AsyncOperation loadOp = SceneManager.LoadSceneAsync("SmartCity", LoadSceneMode.Single);
            Assert.IsNotNull(loadOp, "Failed to load SmartCity scene.");
            while (!loadOp.isDone)
            {
                yield return null;
            }

            yield return null;
            yield return null;

            CityCameraController camCtrl = Object.FindAnyObjectByType<CityCameraController>();
            TacticalMapOverlay overlay = Object.FindAnyObjectByType<TacticalMapOverlay>();
            DashboardUIController dashboard = Object.FindAnyObjectByType<DashboardUIController>();
            TrafficControllerManager controllerMgr = Object.FindAnyObjectByType<TrafficControllerManager>();
            TrafficSpawner spawner = Object.FindAnyObjectByType<TrafficSpawner>();
            SimulationMetricsManager metrics = Object.FindAnyObjectByType<SimulationMetricsManager>();

            Assert.IsNotNull(camCtrl, "CityCameraController missing.");
            Assert.IsNotNull(overlay, "TacticalMapOverlay missing.");
            Assert.IsNotNull(dashboard, "DashboardUIController missing.");
            Assert.IsNotNull(controllerMgr, "TrafficControllerManager missing.");
            Assert.IsNotNull(spawner, "TrafficSpawner missing.");
            Assert.IsNotNull(metrics, "SimulationMetricsManager missing.");
            Assert.IsNotNull(camCtrl.targetCamera, "CityCameraController.targetCamera missing.");
            Assert.IsNotNull(dashboard.TargetCanvas, "Dashboard TargetCanvas missing.");
            Assert.IsNotNull(dashboard.InspectorPanel, "JunctionInspectorPanel missing.");

            // 1. TacticalMapOverlay built counts.
            overlay.EnsureBuilt();
            bool isBengaluru = controllerMgr.roadGraph != null &&
                               controllerMgr.roadGraph.topologyMode == CityTopologyMode.BengaluruCBD;
            if (isBengaluru)
            {
                Assert.GreaterOrEqual(overlay.StopBarCount, 40, "Expected Bengaluru CBD signalized stop-line bars.");
            }
            else
            {
                Assert.AreEqual(24, overlay.StopBarCount, "Expected 24 signalized stop-line bars.");
            }
            Assert.Greater(overlay.ChevronCount, 0, "Expected procedural one-way chevrons.");
            Assert.Greater(overlay.QueueStripCount, 0, "Expected queue density strips.");

            // 2. Toggle 3D <-> 2D via Dashboard button.
            camCtrl.SetViewMode(false);
            yield return null;
            overlay.RefreshVisuals(Time.unscaledTime);
            Assert.IsFalse(camCtrl.Is2DMapMode);
            Assert.IsFalse(camCtrl.targetCamera.orthographic);
            Transform chevronsRoot = overlay.transform.Find("TacticalOverlayGenerated/OneWayChevrons");
            Assert.IsNotNull(chevronsRoot, "Missing TacticalOverlayGenerated/OneWayChevrons container.");
            Assert.Greater(overlay.ChevronCount, 0, "Expected ChevronCount > 0 in 3D mode.");
            Assert.IsFalse(chevronsRoot.gameObject.activeSelf, "TacticalMapOverlay must hide OneWayChevrons in 3D View.");

            dashboard.ViewModeButton.onClick.Invoke();
            yield return null;
            Assert.IsTrue(camCtrl.Is2DMapMode, "ViewModeButton must switch camera to 2D Map mode.");
            Assert.IsTrue(camCtrl.targetCamera.orthographic, "2D Map mode must use orthographic camera.");
            Assert.AreEqual(camCtrl.EffectiveDefaultMapOrthoSize, camCtrl.targetCamera.orthographicSize, 0.5f);
            Assert.IsTrue(overlay.Is2DHighlightActive, "TacticalMapOverlay must activate 2D highlights in 2D Map mode.");
            Assert.Greater(overlay.ChevronCount, 0, "Expected ChevronCount > 0 in 2D Map mode.");
            Assert.IsTrue(chevronsRoot.gameObject.activeSelf, "TacticalMapOverlay must activate OneWayChevrons in 2D Map mode.");

            dashboard.ViewModeButton.onClick.Invoke();
            yield return null;
            Assert.IsFalse(camCtrl.Is2DMapMode, "Second ViewModeButton click must return to 3D Perspective mode.");
            Assert.IsFalse(camCtrl.targetCamera.orthographic);
            Assert.IsFalse(chevronsRoot.gameObject.activeSelf, "TacticalMapOverlay must hide OneWayChevrons after returning to 3D View.");

            // 3. Test all 6 junction preset quick-jump buttons & JunctionInspectorPanel.
            string[] junctionIds = isBengaluru
                ? new[] { "N_6", "N_90", "N_74", "N_9", "N_60", "N_59" }
                : new[] { "J4_A", "J4_B", "J4_C", "JT_1", "JT_2", "RB_1" };
            for (int i = 0; i < junctionIds.Length; i++)
            {
                string jId = junctionIds[i];
                var btn = dashboard.GetJunctionButton(jId);
                Assert.IsNotNull(btn, $"Missing junction preset button for '{jId}'.");
                btn.onClick.Invoke();
                camCtrl.SnapToTarget();
                yield return null;

                Assert.AreEqual(jId, camCtrl.SelectedJunctionId);
                Assert.IsTrue(dashboard.InspectorPanel.IsOpen, $"Inspector must open for '{jId}'.");
                Assert.AreEqual(jId, dashboard.InspectorPanel.InspectedNodeId);
                Assert.IsTrue(dashboard.InspectorPanel.HeaderText.text.Contains(jId));
                Assert.IsFalse(string.IsNullOrEmpty(dashboard.InspectorPanel.PhaseStatusText.text));
                Assert.IsFalse(string.IsNullOrEmpty(dashboard.InspectorPanel.QueueDetailsText.text));
                Assert.IsFalse(string.IsNullOrEmpty(dashboard.InspectorPanel.DemandScoreText.text));
                Assert.IsFalse(string.IsNullOrEmpty(dashboard.InspectorPanel.NeighborMessagesText.text));
            }

            dashboard.InspectorPanel.CloseButton.onClick.Invoke();
            yield return null;
            Assert.IsFalse(dashboard.InspectorPanel.IsOpen, "CloseButton must close JunctionInspectorPanel.");

            // 4. Test collapse / expand HUD toggle.
            dashboard.CollapseButton.onClick.Invoke();
            yield return null;
            Assert.IsTrue(dashboard.IsCollapsed);
            dashboard.CollapseButton.onClick.Invoke();
            yield return null;
            Assert.IsFalse(dashboard.IsCollapsed);

            // 5. Test TimeScale buttons, SpawnRateSlider, RushHourButton, and OverviewButton.
            dashboard.TimeScale05Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(0.5f, Time.timeScale, 0.01f, "TimeScale05Button must set Time.timeScale to 0.5.");

            dashboard.TimeScale2Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(2.0f, Time.timeScale, 0.01f, "TimeScale2Button must set Time.timeScale to 2.0.");

            dashboard.TimeScale4Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(4.0f, Time.timeScale, 0.01f, "TimeScale4Button must set Time.timeScale to 4.0.");

            dashboard.TimeScale1Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(1.0f, Time.timeScale, 0.01f, "TimeScale1Button must restore Time.timeScale to 1.0.");

            bool initialRush = spawner.rushHourActive;
            dashboard.RushHourButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(!initialRush, spawner.rushHourActive, "RushHourButton must toggle spawner.rushHourActive.");
            dashboard.RushHourButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(initialRush, spawner.rushHourActive, "Second RushHourButton click must toggle spawner.rushHourActive back.");

            dashboard.SpawnRateSlider.value = 72.0f;
            yield return null;
            Canvas.ForceUpdateCanvases();
            Assert.AreEqual(72.0f, spawner.spawnRatePerMinute, 0.1f, "SpawnRateSlider must update spawner.spawnRatePerMinute.");
            Assert.IsTrue(
                dashboard.SpawnRateLabel.text.Contains("72"),
                $"SpawnRateLabel should display updated rate (got '{dashboard.SpawnRateLabel.text}').");

            RectTransform sliderHandleRect = dashboard.SpawnRateSlider.handleRect;
            Assert.IsNotNull(sliderHandleRect, "SpawnRateSlider.handleRect missing.");
            AssertRectsDoNotOverlap(
                sliderHandleRect,
                dashboard.SpawnRateLabel.rectTransform,
                "SpawnRateSlider handle must not overlap SpawnRateLabel.");
            AssertRectsDoNotOverlap(
                sliderHandleRect,
                dashboard.RushHourButton.GetComponent<RectTransform>(),
                "SpawnRateSlider handle must not overlap RushHourButton.");

            string firstJunctionId = isBengaluru ? "N_6" : "J4_A";
            dashboard.GetJunctionButton(firstJunctionId).onClick.Invoke();
            yield return null;
            Assert.AreEqual(firstJunctionId, camCtrl.SelectedJunctionId);
            dashboard.OverviewButton.onClick.Invoke();
            yield return null;
            Assert.IsTrue(
                string.IsNullOrEmpty(camCtrl.SelectedJunctionId),
                "OverviewButton must reset SelectedJunctionId to empty.");

            // 6. Test live algorithm switching via UI buttons.
            dashboard.FixedTimeButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(ControlMode.FixedTime, controllerMgr.ActiveMode);

            dashboard.LocalAdaptiveButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(ControlMode.LocalAdaptive, controllerMgr.ActiveMode);

            dashboard.NetworkedSmartButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(ControlMode.NetworkedSmart, controllerMgr.ActiveMode);

            // 7. Run NetworkedSmart briefly so vehicles populate corridors, metrics update, and V2I comm arrows appear.
            spawner.ClearAllVehicles();
            controllerMgr.ResetAllSignals();
            metrics.ResetMetrics();
            spawner.SetSeed(42);
            spawner.SetSpawnRate(95.0f);
            spawner.SetRushHour(true);

            Time.timeScale = 8.0f;
            float startReal = Time.realtimeSinceStartup;
            while ((metrics.SimulatedTimeSeconds < 24.0f || overlay.ActiveCommArrowCount == 0) &&
                   (Time.realtimeSinceStartup - startReal) < 20.0f)
            {
                yield return null;
            }

            Time.timeScale = 1.0f;
            overlay.RefreshVisuals(Time.unscaledTime);
            dashboard.RefreshTelemetry();
            string inspectNodeId = "J4_B";
            if (isBengaluru && controllerMgr.signalControllers.Count > 0 && controllerMgr.signalControllers[0].intersectionNode != null)
            {
                inspectNodeId = controllerMgr.signalControllers[0].intersectionNode.nodeId;
            }
            dashboard.OnJumpToJunctionClicked(inspectNodeId);
            yield return null;
            Canvas.ForceUpdateCanvases();

            Assert.Greater(metrics.TotalSpawnedCount, 0, "Expected vehicles to spawn.");
            Assert.Greater(overlay.ActiveCommArrowCount, 0, "Expected active V2I comm arrows in NetworkedSmart mode.");
            Assert.IsFalse(dashboard.SimTimeText.text.Contains("0.0 s"), "Dashboard SimTimeText should update.");
            Assert.IsTrue(dashboard.InspectorPanel.IsOpen);
            Assert.IsTrue(
                dashboard.InspectorPanel.NeighborMessagesText.text.Contains("IN ("),
                "JunctionInspectorPanel should display live V2I message sections in NetworkedSmart mode.");
            Assert.IsTrue(
                dashboard.InspectorPanel.DemandScoreText.text.Contains(isBengaluru ? "P1" : "P4"),
                isBengaluru
                    ? "Bengaluru Inspector DemandScoreText should display multi-phase demand (P0, P1...)."
                    : "J4_B Inspector DemandScoreText should display all 5 phases (P0..P4).");

            RectTransform inspectorPanelRect = dashboard.InspectorPanel.PanelRoot.GetComponent<RectTransform>();
            Assert.IsNotNull(inspectorPanelRect, "JunctionInspectorPanel PanelRoot RectTransform missing.");
            AssertTextWithinSectionAndPanelBounds(dashboard.InspectorPanel.PhaseStatusText, inspectorPanelRect, "PhaseStatusText");
            AssertTextWithinSectionAndPanelBounds(dashboard.InspectorPanel.QueueDetailsText, inspectorPanelRect, "QueueDetailsText");
            AssertTextWithinSectionAndPanelBounds(dashboard.InspectorPanel.DemandScoreText, inspectorPanelRect, "DemandScoreText");
            AssertTextWithinSectionAndPanelBounds(dashboard.InspectorPanel.NeighborMessagesText, inspectorPanelRect, "NeighborMessagesText");

            // 8. Switching from NetworkedSmart to FixedTime must clear V2I comm arrows, and ResetMetricsButton must clear metrics.
            dashboard.FixedTimeButton.onClick.Invoke();
            yield return null;
            overlay.RefreshVisuals(Time.unscaledTime);
            Assert.AreEqual(0, overlay.ActiveCommArrowCount, "Switching to FixedTime must clear ActiveCommArrowCount.");

            dashboard.ResetMetricsButton.onClick.Invoke();
            yield return null;
            Assert.AreEqual(0, metrics.CompletedVehicleCount, "ResetMetricsButton must reset CompletedVehicleCount to 0.");
            Assert.Less(metrics.SimulatedTimeSeconds, 1.0f, "ResetMetricsButton must reset SimulatedTimeSeconds.");
        }

        private static void AssertRectsDoNotOverlap(RectTransform a, RectTransform b, string message)
        {
            Assert.IsNotNull(a);
            Assert.IsNotNull(b);

            Vector3[] cornersA = new Vector3[4];
            Vector3[] cornersB = new Vector3[4];
            a.GetWorldCorners(cornersA);
            b.GetWorldCorners(cornersB);

            float aMinX = cornersA[0].x;
            float aMaxX = cornersA[2].x;
            float aMinY = cornersA[0].y;
            float aMaxY = cornersA[2].y;

            float bMinX = cornersB[0].x;
            float bMaxX = cornersB[2].x;
            float bMinY = cornersB[0].y;
            float bMaxY = cornersB[2].y;

            const float eps = 0.25f;
            bool overlapX = aMaxX > bMinX + eps && bMaxX > aMinX + eps;
            bool overlapY = aMaxY > bMinY + eps && bMaxY > aMinY + eps;
            Assert.IsFalse(overlapX && overlapY, $"{message} (A=[{aMinX:F1}..{aMaxX:F1}, {aMinY:F1}..{aMaxY:F1}], B=[{bMinX:F1}..{bMaxX:F1}, {bMinY:F1}..{bMaxY:F1}])");
        }

        private static void AssertTextWithinSectionAndPanelBounds(Text textComp, RectTransform panelRect, string label)
        {
            Assert.IsNotNull(textComp, $"{label} missing.");
            RectTransform textRect = textComp.rectTransform;
            RectTransform sectionRect = textRect.parent as RectTransform;
            Assert.IsNotNull(sectionRect, $"{label} parent section RectTransform missing.");

            Vector3[] textCorners = new Vector3[4];
            Vector3[] sectionCorners = new Vector3[4];
            Vector3[] panelCorners = new Vector3[4];
            textRect.GetWorldCorners(textCorners);
            sectionRect.GetWorldCorners(sectionCorners);
            panelRect.GetWorldCorners(panelCorners);

            const float tol = 1.0f;
            Assert.GreaterOrEqual(textCorners[0].x, sectionCorners[0].x - tol, $"{label} left overflows section.");
            Assert.LessOrEqual(textCorners[2].x, sectionCorners[2].x + tol, $"{label} right overflows section.");
            Assert.GreaterOrEqual(textCorners[0].y, sectionCorners[0].y - tol, $"{label} bottom overflows section.");
            Assert.LessOrEqual(textCorners[2].y, sectionCorners[2].y + tol, $"{label} top overflows section.");

            Assert.GreaterOrEqual(sectionCorners[0].x, panelCorners[0].x - tol, $"{label} section left overflows panel.");
            Assert.LessOrEqual(sectionCorners[2].x, panelCorners[2].x + tol, $"{label} section right overflows panel.");
            Assert.GreaterOrEqual(sectionCorners[0].y, panelCorners[0].y - tol, $"{label} section bottom overflows panel.");
            Assert.LessOrEqual(sectionCorners[2].y, panelCorners[2].y + tol, $"{label} section top overflows panel.");
        }
    }
}
