using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.CameraSystem;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.TrafficAI;

namespace SmartCityTraffic.UI
{
    [DisallowMultipleComponent]
    public class DashboardUIController : MonoBehaviour
    {
        public static readonly string[] JunctionIds = { "J4_A", "J4_B", "J4_C", "JT_1", "JT_2", "RB_1" };
        public static (string nodeId, string label)[] GetBengaluruLandmarks()
        {
            return new[]
            {
                ("N_6", "Anil Kumble"),
                ("N_90", "Trinity Circle"),
                ("N_74", "Cash Pharm"),
                ("N_9", "Richmond Cir"),
                ("N_60", "Queen's Cir"),
                ("N_59", "Hudson Cir")
            };
        }

        [Header("Scene Dependencies")]
        public RoadGraph roadGraph;
        public TrafficControllerManager controllerManager;
        public TrafficSpawner trafficSpawner;
        public SimulationMetricsManager metricsManager;
        public CityCameraController cameraController;
        public TacticalMapOverlay tacticalOverlay;
        public BengaluruMapOverlay mapOverlay;
        public JunctionInspectorPanel inspectorPanel;

        [Header("Canvas & Containers")]
        [SerializeField] private Canvas targetCanvas;
        [SerializeField] private GameObject hudBodyContainer;
        [SerializeField] private Button collapseButton;
        [SerializeField] private Text collapseButtonText;
        [SerializeField] private bool isCollapsed;

        [Header("View & Camera Controls")]
        [SerializeField] private Button viewModeButton;
        [SerializeField] private Text viewModeButtonText;
        [SerializeField] private Button overviewButton;
        [SerializeField] private List<Button> junctionButtons = new List<Button>(6);

        [Header("Algorithm Controls")]
        [SerializeField] private Button fixedTimeButton;
        [SerializeField] private Button localAdaptiveButton;
        [SerializeField] private Button networkedSmartButton;

        [Header("Simulation Speed & Demand Controls")]
        [SerializeField] private Button timeScale05Button;
        [SerializeField] private Button timeScale1Button;
        [SerializeField] private Button timeScale2Button;
        [SerializeField] private Button timeScale4Button;
        [SerializeField] private Slider spawnRateSlider;
        [SerializeField] private Text spawnRateLabel;
        [SerializeField] private Button rushHourButton;
        [SerializeField] private Text rushHourButtonText;
        [SerializeField] private Button resetMetricsButton;

        [Header("Map Overlay & Scenario Controls")]
        [SerializeField] private Button mapOsmButton;
        [SerializeField] private Button mapDarkButton;
        [SerializeField] private Button mapGoogleRoadButton;
        [SerializeField] private Button mapGoogleSatButton;
        [SerializeField] private Button mapOffButton;
        [SerializeField] private Slider mapOpacitySlider;
        [SerializeField] private Text mapOpacityLabel;
        [SerializeField] private Button scenarioNormalButton;
        [SerializeField] private Button scenarioAmRushButton;
        [SerializeField] private Button scenarioPmPeakButton;
        [SerializeField] private Button scenarioRainButton;
        [SerializeField] private Button spawnAmbulanceButton;
        [SerializeField] private Button incidentToggleButton;
        [SerializeField] private Text incidentToggleButtonText;
        [SerializeField] private Button exportCsvButton;
        [SerializeField] private List<string> activeJunctionPresetIds = new List<string>(6);

        [Header("Live Telemetry Readouts")]
        [SerializeField] private Text activeVehiclesText;
        [SerializeField] private Text throughputText;
        [SerializeField] private Text avgWaitText;
        [SerializeField] private Text maxWaitText;
        [SerializeField] private Text avgSpeedText;
        [SerializeField] private Text simTimeText;
        [SerializeField] private Text activeModeStatusText;

        private float _lastRefreshUnscaledTime = -10f;
        private bool _listenersWired;
        private bool _cameraEventsSubscribed;
        private float _activeTimeScaleSetting = 1.0f;

        public Canvas TargetCanvas => targetCanvas;
        public bool IsCollapsed => isCollapsed;
        public Button CollapseButton => collapseButton;
        public Button ViewModeButton => viewModeButton;
        public Button OverviewButton => overviewButton;
        public IReadOnlyList<Button> JunctionButtons => junctionButtons;
        public Button FixedTimeButton => fixedTimeButton;
        public Button LocalAdaptiveButton => localAdaptiveButton;
        public Button NetworkedSmartButton => networkedSmartButton;
        public Button TimeScale05Button => timeScale05Button;
        public Button TimeScale1Button => timeScale1Button;
        public Button TimeScale2Button => timeScale2Button;
        public Button TimeScale4Button => timeScale4Button;
        public Slider SpawnRateSlider => spawnRateSlider;
        public Text SpawnRateLabel => spawnRateLabel;
        public Button RushHourButton => rushHourButton;
        public Button ResetMetricsButton => resetMetricsButton;
        public Text ActiveVehiclesText => activeVehiclesText;
        public Text ThroughputText => throughputText;
        public Text AvgWaitText => avgWaitText;
        public Text MaxWaitText => maxWaitText;
        public Text AvgSpeedText => avgSpeedText;
        public Text SimTimeText => simTimeText;
        public JunctionInspectorPanel InspectorPanel => inspectorPanel;

        private void Awake()
        {
            _activeTimeScaleSetting = Time.timeScale > 0.01f ? Time.timeScale : 1.0f;
        }

        private void Start()
        {
            Initialize();
        }

        private void OnDestroy()
        {
            UnsubscribeExternalEvents();
        }

        private void Update()
        {
            if (Time.unscaledTime - _lastRefreshUnscaledTime >= 0.10f)
            {
                RefreshTelemetry();
            }
        }

        public void Initialize()
        {
            ResolveSceneReferences();

            if (!HasAllUiReferencesWired())
            {
                BuildUI(targetCanvas);
            }
            else
            {
                EnsureEventSystemExists();
                if (inspectorPanel != null)
                {
                    inspectorPanel.Initialize(roadGraph, controllerManager);
                }
            }

            WireControlListeners();
            SubscribeExternalEvents();
            SyncControlsFromSimulation();
            RefreshTelemetry();
        }

        public void BuildUI(Canvas canvas)
        {
            ResolveSceneReferences();

            if (canvas != null)
            {
                targetCanvas = canvas;
            }

            if (targetCanvas == null)
            {
                targetCanvas = GetComponent<Canvas>();
            }

            if (targetCanvas == null)
            {
                targetCanvas = UnityEngine.Object.FindAnyObjectByType<Canvas>();
            }

            if (targetCanvas == null)
            {
                GameObject canvasGo = new GameObject("DashboardCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
                targetCanvas = canvasGo.GetComponent<Canvas>();
            }

            ConfigureCanvas(targetCanvas);
            EnsureEventSystemExists();

            RectTransform canvasRect = targetCanvas.GetComponent<RectTransform>();
            ClearGeneratedDashboardChildren(canvasRect);

            // Left Docked Control & Metrics Panel
            RectTransform leftPanel = UiStyleHelper.CreatePanel("DashboardPanel", canvasRect, UiStyleHelper.PanelBackground);
            leftPanel.anchorMin = new Vector2(0f, 1f);
            leftPanel.anchorMax = new Vector2(0f, 1f);
            leftPanel.pivot = new Vector2(0f, 1f);
            leftPanel.anchoredPosition = new Vector2(18f, -18f);
            leftPanel.sizeDelta = new Vector2(368f, 0f);
            UiStyleHelper.AddPanelBorder(leftPanel, UiStyleHelper.PanelBorder, 1.0f);

            VerticalLayoutGroup rootLayout = leftPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            rootLayout.padding = new RectOffset(10, 10, 8, 8);
            rootLayout.spacing = 5f;
            rootLayout.childControlWidth = true;
            rootLayout.childControlHeight = true;
            rootLayout.childForceExpandWidth = true;
            rootLayout.childForceExpandHeight = false;

            ContentSizeFitter rootFitter = leftPanel.gameObject.AddComponent<ContentSizeFitter>();
            rootFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            rootFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Header Bar (always visible even when collapsed)
            RectTransform headerBar = UiStyleHelper.CreatePanel("HeaderBar", leftPanel, UiStyleHelper.HeaderBackground);
            LayoutElement headerLe = headerBar.gameObject.AddComponent<LayoutElement>();
            headerLe.preferredHeight = 36f;

            HorizontalLayoutGroup headerLayout = headerBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            headerLayout.padding = new RectOffset(10, 6, 4, 4);
            headerLayout.spacing = 8f;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = true;

            string titleLabel = (roadGraph != null && roadGraph.topologyMode == CityTopologyMode.BengaluruCBD)
                ? "BENGALURU CBD TRAFFIC (LHT)"
                : "SMART CITY TRAFFIC (LHT)";
            Text title = UiStyleHelper.CreateText("TitleText", headerBar, titleLabel, 14, UiStyleHelper.AccentCyan, FontStyle.Bold, TextAnchor.MiddleLeft);
            LayoutElement titleLe = title.gameObject.AddComponent<LayoutElement>();
            titleLe.flexibleWidth = 1f;

            collapseButton = UiStyleHelper.CreateButton("CollapseButton", headerBar, "Hide HUD", 11, UiStyleHelper.ButtonNormal, out collapseButtonText);
            LayoutElement collapseLe = collapseButton.gameObject.AddComponent<LayoutElement>();
            collapseLe.preferredWidth = 82f;

            // Collapsible Body
            GameObject bodyGo = new GameObject("DashboardBody", typeof(RectTransform));
            bodyGo.transform.SetParent(leftPanel, false);
            hudBodyContainer = bodyGo;

            VerticalLayoutGroup bodyLayout = bodyGo.AddComponent<VerticalLayoutGroup>();
            bodyLayout.spacing = 5f;
            bodyLayout.childControlWidth = true;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandWidth = true;
            bodyLayout.childForceExpandHeight = false;

            BuildCameraAndJunctionSection(bodyGo.GetComponent<RectTransform>());
            BuildAlgorithmSection(bodyGo.GetComponent<RectTransform>());
            BuildMapOverlaySection(bodyGo.GetComponent<RectTransform>());
            BuildSpeedAndDemandSection(bodyGo.GetComponent<RectTransform>());
            BuildMetricsSection(bodyGo.GetComponent<RectTransform>());

            // Junction Inspector Panel (Right-docked)
            if (inspectorPanel == null)
            {
                inspectorPanel = GetComponent<JunctionInspectorPanel>();
                if (inspectorPanel == null)
                {
                    inspectorPanel = targetCanvas.GetComponent<JunctionInspectorPanel>();
                }
                if (inspectorPanel == null)
                {
                    inspectorPanel = gameObject.AddComponent<JunctionInspectorPanel>();
                }
            }

            inspectorPanel.Initialize(roadGraph, controllerManager);
            inspectorPanel.BuildUI(canvasRect);

            isCollapsed = false;
            hudBodyContainer.SetActive(true);
            _listenersWired = false;
            WireControlListeners();
            SyncControlsFromSimulation();
            RefreshTelemetry();
        }

        public void SetCollapsed(bool collapsed)
        {
            isCollapsed = collapsed;
            if (hudBodyContainer != null)
            {
                hudBodyContainer.SetActive(!collapsed);
            }

            if (collapseButtonText != null)
            {
                collapseButtonText.text = collapsed ? "Show HUD" : "Hide HUD";
            }
        }

        public void ToggleCollapsed()
        {
            SetCollapsed(!isCollapsed);
        }

        public Button GetJunctionButton(string nodeId)
        {
            for (int i = 0; i < activeJunctionPresetIds.Count && i < junctionButtons.Count; i++)
            {
                if (string.Equals(activeJunctionPresetIds[i], nodeId, StringComparison.Ordinal))
                {
                    return junctionButtons[i];
                }
            }

            for (int i = 0; i < JunctionIds.Length && i < junctionButtons.Count; i++)
            {
                if (string.Equals(JunctionIds[i], nodeId, StringComparison.Ordinal))
                {
                    return junctionButtons[i];
                }
            }

            return null;
        }

        public void SelectControlMode(ControlMode mode)
        {
            ResolveSceneReferences();
            if (controllerManager != null)
            {
                controllerManager.SetControlMode(mode);
            }

            if (metricsManager != null)
            {
                metricsManager.SetActiveControlMode(mode);
            }

            if (tacticalOverlay != null)
            {
                tacticalOverlay.RefreshVisuals(Time.unscaledTime);
            }

            UpdateAlgorithmHighlights(mode);
            RefreshTelemetry();

            if (inspectorPanel != null && inspectorPanel.IsOpen)
            {
                inspectorPanel.RefreshDisplay();
            }
        }

        public void SetTimeScale(float scale)
        {
            _activeTimeScaleSetting = Mathf.Clamp(scale, 0.25f, 8.0f);
            Time.timeScale = _activeTimeScaleSetting;
            UpdateTimeScaleHighlights(_activeTimeScaleSetting);
        }

        public void OnJumpToJunctionClicked(string nodeId)
        {
            ResolveSceneReferences();
            SubscribeExternalEvents();
            bool focused = cameraController != null && cameraController.FocusJunction(nodeId);
            if ((!focused || !_cameraEventsSubscribed) && inspectorPanel != null)
            {
                inspectorPanel.OpenForJunction(nodeId);
            }
        }

        public void RefreshTelemetry()
        {
            _lastRefreshUnscaledTime = Time.unscaledTime;

            if (metricsManager != null)
            {
                SimulationMetricsSnapshot snap = metricsManager.GetSnapshot();
                if (activeVehiclesText != null)
                {
                    activeVehiclesText.text = $"Active Vehicles: {snap.activeVehicleCount}";
                }

                if (throughputText != null)
                {
                    throughputText.text = $"Throughput: {snap.throughputVehiclesPerMinute:F1} veh/m ({snap.throughputPcuPerMinute:F1} PCU/m)";
                }

                if (avgWaitText != null)
                {
                    avgWaitText.text = $"Avg Delay: {snap.averageDelayPerPcuSeconds:F2} s/PCU (Wait {snap.averageWaitSeconds:F2} s)";
                }

                if (maxWaitText != null)
                {
                    maxWaitText.text = $"Max Wait: {snap.maxWaitSeconds:F2} s | Spillbacks: {snap.spillbackEvents}";
                }

                if (avgSpeedText != null)
                {
                    float kmh = snap.averageSpeedMps * 3.6f;
                    avgSpeedText.text = $"Avg Speed: {snap.averageSpeedMps:F1} m/s ({kmh:F0} km/h)";
                }

                if (simTimeText != null)
                {
                    simTimeText.text = $"Sim Time: {snap.simulatedTimeSeconds:F1} s";
                }
            }

            if (activeModeStatusText != null && controllerManager != null)
            {
                string busInfo = controllerManager.ActiveMode == ControlMode.NetworkedSmart
                    ? $" | V2I Msgs: {controllerManager.ActiveMessages.Count}"
                    : string.Empty;
                activeModeStatusText.text = $"Controller: {FormatControlMode(controllerManager.ActiveMode)}{busInfo}";
            }

            if (inspectorPanel != null && inspectorPanel.IsOpen)
            {
                inspectorPanel.RefreshDisplay();
            }
        }

        private void BuildCameraAndJunctionSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "CameraAndJunctionsSection", "CAMERA & JUNCTION PRESETS", out VerticalLayoutGroup vlg);
            vlg.spacing = 6f;

            // Row 1: View Mode + Overview
            RectTransform viewRow = CreateRow(section, "ViewRow", 32f, 6f);
            viewModeButton = UiStyleHelper.CreateButton("ViewModeButton", viewRow, "View: 3D View", 12, UiStyleHelper.ButtonNormal, out viewModeButtonText);
            viewModeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            overviewButton = UiStyleHelper.CreateButton("OverviewButton", viewRow, "Overview", 12, UiStyleHelper.ButtonNormal, out _);
            overviewButton.gameObject.AddComponent<LayoutElement>().preferredWidth = 84f;

            // 3x2 Junction / Landmark Quick-Jump Grid
            junctionButtons.Clear();
            activeJunctionPresetIds.Clear();
            RectTransform gridGo = new GameObject("JunctionPresetGrid", typeof(RectTransform)).GetComponent<RectTransform>();
            gridGo.SetParent(section, false);
            GridLayoutGroup grid = gridGo.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(107f, 26f);
            grid.spacing = new Vector2(5f, 5f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;

            LayoutElement gridLe = gridGo.gameObject.AddComponent<LayoutElement>();
            gridLe.preferredHeight = 58f;

            bool isBengaluru = roadGraph != null && roadGraph.topologyMode == CityTopologyMode.BengaluruCBD;
            if (isBengaluru)
            {
                (string nodeId, string label)[] landmarks = GetBengaluruLandmarks();
                for (int i = 0; i < landmarks.Length; i++)
                {
                    (string nid, string lbl) = landmarks[i];
                    activeJunctionPresetIds.Add(nid);
                    Button btn = UiStyleHelper.CreateButton($"Btn_{nid}", gridGo, lbl, 11, UiStyleHelper.ButtonNormal, out _);
                    junctionButtons.Add(btn);
                }
            }
            else
            {
                for (int i = 0; i < JunctionIds.Length; i++)
                {
                    string jId = JunctionIds[i];
                    activeJunctionPresetIds.Add(jId);
                    Button btn = UiStyleHelper.CreateButton($"Btn_{jId}", gridGo, jId, 11, UiStyleHelper.ButtonNormal, out _);
                    junctionButtons.Add(btn);
                }
            }
        }

        private void BuildMapOverlaySection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "MapOverlaySection", "MAP OVERLAY (GOOGLE / OSM)", out VerticalLayoutGroup vlg);
            vlg.spacing = 4f;

            RectTransform row = CreateRow(section, "MapProviderRow", 26f, 4f);
            mapOsmButton = UiStyleHelper.CreateButton("Btn_MapOSM", row, "OSM", 10, UiStyleHelper.ButtonActive, out _);
            mapDarkButton = UiStyleHelper.CreateButton("Btn_MapDark", row, "Dark", 10, UiStyleHelper.ButtonNormal, out _);
            mapGoogleRoadButton = UiStyleHelper.CreateButton("Btn_MapGRoad", row, "G-Road", 10, UiStyleHelper.ButtonNormal, out _);
            mapGoogleSatButton = UiStyleHelper.CreateButton("Btn_MapGSat", row, "G-Sat", 10, UiStyleHelper.ButtonNormal, out _);
            mapOffButton = UiStyleHelper.CreateButton("Btn_MapOff", row, "Off", 10, UiStyleHelper.ButtonNormal, out _);

            mapOpacityLabel = UiStyleHelper.CreateText("MapOpacityLabel", section, "Overlay Opacity: 85%", 11, UiStyleHelper.TextPrimary, FontStyle.Normal, TextAnchor.MiddleLeft);
            mapOpacityLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;

            mapOpacitySlider = UiStyleHelper.CreateSlider("MapOpacitySlider", section, 0f, 1f, 0.85f);
            mapOpacitySlider.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;
        }

        private void BuildAlgorithmSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "AlgorithmSection", "SIGNAL CONTROL ALGORITHM", out VerticalLayoutGroup vlg);
            vlg.spacing = 6f;

            RectTransform row = CreateRow(section, "AlgorithmRow", 34f, 5f);
            fixedTimeButton = UiStyleHelper.CreateButton("Btn_FixedTime", row, "Fixed-Time", 11, UiStyleHelper.ButtonNormal, out _);
            fixedTimeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.95f;

            localAdaptiveButton = UiStyleHelper.CreateButton("Btn_LocalAdaptive", row, "Local Adaptive", 11, UiStyleHelper.ButtonNormal, out _);
            localAdaptiveButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.12f;

            networkedSmartButton = UiStyleHelper.CreateButton("Btn_NetworkedSmart", row, "Networked Smart", 11, UiStyleHelper.ButtonActive, out _);
            networkedSmartButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.25f;

            activeModeStatusText = UiStyleHelper.CreateText("ActiveModeStatus", section, "Controller: Networked Smart", 11, UiStyleHelper.AccentCyan, FontStyle.Normal, TextAnchor.MiddleLeft);
            activeModeStatusText.verticalOverflow = VerticalWrapMode.Truncate;
            activeModeStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;
        }

        private void BuildSpeedAndDemandSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "SpeedAndDemandSection", "TIME SCALE & TRAFFIC DEMAND", out VerticalLayoutGroup vlg);
            vlg.spacing = 7f;

            RectTransform speedRow = CreateRow(section, "TimeScaleRow", 28f, 6f);
            timeScale05Button = UiStyleHelper.CreateButton("Btn_TimeScale_05x", speedRow, "0.5x", 11, UiStyleHelper.ButtonNormal, out _);
            timeScale05Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            timeScale1Button = UiStyleHelper.CreateButton("Btn_TimeScale_1x", speedRow, "1x", 11, UiStyleHelper.ButtonActive, out _);
            timeScale1Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            timeScale2Button = UiStyleHelper.CreateButton("Btn_TimeScale_2x", speedRow, "2x", 11, UiStyleHelper.ButtonNormal, out _);
            timeScale2Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            timeScale4Button = UiStyleHelper.CreateButton("Btn_TimeScale_4x", speedRow, "4x", 11, UiStyleHelper.ButtonNormal, out _);
            timeScale4Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            spawnRateLabel = UiStyleHelper.CreateText("SpawnRateLabel", section, "Spawn Rate: 50 veh/min", 12, UiStyleHelper.TextPrimary, FontStyle.Normal, TextAnchor.MiddleLeft);
            spawnRateLabel.verticalOverflow = VerticalWrapMode.Truncate;
            spawnRateLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 18f;

            spawnRateSlider = UiStyleHelper.CreateSlider("SpawnRateSlider", section, 10f, 120f, 50f);
            spawnRateSlider.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            RectTransform actionRow = CreateRow(section, "ActionRow", 28f, 5f);
            rushHourButton = UiStyleHelper.CreateButton("Btn_RushHour", actionRow, "Rush-Hour: OFF", 11, UiStyleHelper.ButtonNormal, out rushHourButtonText);
            rushHourButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.25f;

            resetMetricsButton = UiStyleHelper.CreateButton("Btn_ResetMetrics", actionRow, "Reset", 11, UiStyleHelper.ButtonDanger, out _);
            resetMetricsButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.85f;

            RectTransform scenarioRow = CreateRow(section, "ScenarioRow", 26f, 4f);
            scenarioNormalButton = UiStyleHelper.CreateButton("Btn_ScenNormal", scenarioRow, "Normal", 10, UiStyleHelper.ButtonActive, out _);
            scenarioAmRushButton = UiStyleHelper.CreateButton("Btn_ScenAmRush", scenarioRow, "AM Rush", 10, UiStyleHelper.ButtonNormal, out _);
            scenarioPmPeakButton = UiStyleHelper.CreateButton("Btn_ScenPmPeak", scenarioRow, "PM Peak", 10, UiStyleHelper.ButtonNormal, out _);
            scenarioRainButton = UiStyleHelper.CreateButton("Btn_ScenRain", scenarioRow, "Rain", 10, UiStyleHelper.ButtonNormal, out _);

            RectTransform toolsRow = CreateRow(section, "ToolsRow", 28f, 4f);
            spawnAmbulanceButton = UiStyleHelper.CreateButton("Btn_SpawnEvp", toolsRow, "Ambulance EVP", 10, UiStyleHelper.ButtonAlert, out _);
            incidentToggleButton = UiStyleHelper.CreateButton("Btn_Incident", toolsRow, "Block Road", 10, UiStyleHelper.ButtonNormal, out incidentToggleButtonText);
            exportCsvButton = UiStyleHelper.CreateButton("Btn_ExportCsv", toolsRow, "Export CSV", 10, UiStyleHelper.ButtonNormal, out _);
        }

        private void BuildMetricsSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "MetricsSection", "LIVE NETWORK METRICS", out VerticalLayoutGroup vlg);
            vlg.spacing = 4f;

            activeVehiclesText = CreateMetricLine(section, "ActiveVehiclesText", "Active Vehicles: 0");
            throughputText = CreateMetricLine(section, "ThroughputText", "Throughput: 0.0 veh/min (0 done)");
            avgWaitText = CreateMetricLine(section, "AvgWaitText", "Avg Wait: 0.00 s");
            maxWaitText = CreateMetricLine(section, "MaxWaitText", "Max Wait: 0.00 s");
            avgSpeedText = CreateMetricLine(section, "AvgSpeedText", "Avg Speed: 0.0 m/s (0 km/h)");
            simTimeText = CreateMetricLine(section, "SimTimeText", "Sim Time: 0.0 s");
        }

        private static Text CreateMetricLine(RectTransform parent, string objName, string initialText)
        {
            Text txt = UiStyleHelper.CreateText(objName, parent, initialText, 12, UiStyleHelper.TextPrimary, FontStyle.Normal, TextAnchor.MiddleLeft);
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            txt.gameObject.AddComponent<LayoutElement>().preferredHeight = 19f;
            return txt;
        }

        private static RectTransform CreateSection(RectTransform parent, string objName, string title, out VerticalLayoutGroup vlg)
        {
            RectTransform rect = UiStyleHelper.CreatePanel(objName, parent, UiStyleHelper.SectionBackground);
            UiStyleHelper.AddPanelBorder(rect, new Color(UiStyleHelper.PanelBorder.r, UiStyleHelper.PanelBorder.g, UiStyleHelper.PanelBorder.b, 0.50f), 1.0f);
            vlg = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 8);
            vlg.spacing = 5f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            Text header = UiStyleHelper.CreateText("SectionHeader", rect, title, 11, UiStyleHelper.TextMuted, FontStyle.Bold, TextAnchor.MiddleLeft);
            header.gameObject.AddComponent<LayoutElement>().preferredHeight = 16f;
            return rect;
        }

        private static RectTransform CreateRow(RectTransform parent, string objName, float height, float spacing)
        {
            GameObject go = new GameObject(objName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            LayoutElement le = go.AddComponent<LayoutElement>();
            le.preferredHeight = height;

            HorizontalLayoutGroup hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = spacing;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            hlg.childForceExpandHeight = true;
            return go.GetComponent<RectTransform>();
        }

        private void WireControlListeners()
        {
            if (_listenersWired)
            {
                return;
            }

            if (collapseButton != null)
            {
                collapseButton.onClick.RemoveAllListeners();
                collapseButton.onClick.AddListener(ToggleCollapsed);
            }

            if (viewModeButton != null)
            {
                viewModeButton.onClick.RemoveAllListeners();
                viewModeButton.onClick.AddListener(HandleViewModeButtonClicked);
            }

            if (overviewButton != null)
            {
                overviewButton.onClick.RemoveAllListeners();
                overviewButton.onClick.AddListener(HandleOverviewButtonClicked);
            }

            for (int i = 0; i < junctionButtons.Count; i++)
            {
                Button btn = junctionButtons[i];
                if (btn == null)
                {
                    continue;
                }

                string capturedId = i < activeJunctionPresetIds.Count
                    ? activeJunctionPresetIds[i]
                    : (i < JunctionIds.Length ? JunctionIds[i] : string.Empty);
                if (string.IsNullOrEmpty(capturedId)) continue;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(() => OnJumpToJunctionClicked(capturedId));
            }

            if (fixedTimeButton != null)
            {
                fixedTimeButton.onClick.RemoveAllListeners();
                fixedTimeButton.onClick.AddListener(() => SelectControlMode(ControlMode.FixedTime));
            }

            if (localAdaptiveButton != null)
            {
                localAdaptiveButton.onClick.RemoveAllListeners();
                localAdaptiveButton.onClick.AddListener(() => SelectControlMode(ControlMode.LocalAdaptive));
            }

            if (networkedSmartButton != null)
            {
                networkedSmartButton.onClick.RemoveAllListeners();
                networkedSmartButton.onClick.AddListener(() => SelectControlMode(ControlMode.NetworkedSmart));
            }

            if (timeScale05Button != null)
            {
                timeScale05Button.onClick.RemoveAllListeners();
                timeScale05Button.onClick.AddListener(() => SetTimeScale(0.5f));
            }

            if (timeScale1Button != null)
            {
                timeScale1Button.onClick.RemoveAllListeners();
                timeScale1Button.onClick.AddListener(() => SetTimeScale(1.0f));
            }

            if (timeScale2Button != null)
            {
                timeScale2Button.onClick.RemoveAllListeners();
                timeScale2Button.onClick.AddListener(() => SetTimeScale(2.0f));
            }

            if (timeScale4Button != null)
            {
                timeScale4Button.onClick.RemoveAllListeners();
                timeScale4Button.onClick.AddListener(() => SetTimeScale(4.0f));
            }

            if (spawnRateSlider != null)
            {
                spawnRateSlider.onValueChanged.RemoveAllListeners();
                spawnRateSlider.onValueChanged.AddListener(HandleSpawnRateChanged);
            }

            if (rushHourButton != null)
            {
                rushHourButton.onClick.RemoveAllListeners();
                rushHourButton.onClick.AddListener(HandleRushHourToggled);
            }

            if (resetMetricsButton != null)
            {
                resetMetricsButton.onClick.RemoveAllListeners();
                resetMetricsButton.onClick.AddListener(HandleResetMetricsClicked);
            }

            if (mapOsmButton != null)
            {
                mapOsmButton.onClick.RemoveAllListeners();
                mapOsmButton.onClick.AddListener(() => SelectMapProvider(MapOverlayProvider.OsmFallback));
            }

            if (mapDarkButton != null)
            {
                mapDarkButton.onClick.RemoveAllListeners();
                mapDarkButton.onClick.AddListener(() => SelectMapProvider(MapOverlayProvider.CartoDark));
            }

            if (mapGoogleRoadButton != null)
            {
                mapGoogleRoadButton.onClick.RemoveAllListeners();
                mapGoogleRoadButton.onClick.AddListener(() => SelectMapProvider(MapOverlayProvider.GoogleRoadmap));
            }

            if (mapGoogleSatButton != null)
            {
                mapGoogleSatButton.onClick.RemoveAllListeners();
                mapGoogleSatButton.onClick.AddListener(() => SelectMapProvider(MapOverlayProvider.GoogleSatellite));
            }

            if (mapOffButton != null)
            {
                mapOffButton.onClick.RemoveAllListeners();
                mapOffButton.onClick.AddListener(() => SelectMapProvider(MapOverlayProvider.Off));
            }

            if (mapOpacitySlider != null)
            {
                mapOpacitySlider.onValueChanged.RemoveAllListeners();
                mapOpacitySlider.onValueChanged.AddListener(HandleMapOpacityChanged);
            }

            if (scenarioNormalButton != null)
            {
                scenarioNormalButton.onClick.RemoveAllListeners();
                scenarioNormalButton.onClick.AddListener(() => SelectScenario(SimulationScenario.NormalDay));
            }

            if (scenarioAmRushButton != null)
            {
                scenarioAmRushButton.onClick.RemoveAllListeners();
                scenarioAmRushButton.onClick.AddListener(() => SelectScenario(SimulationScenario.MorningRushInbound));
            }

            if (scenarioPmPeakButton != null)
            {
                scenarioPmPeakButton.onClick.RemoveAllListeners();
                scenarioPmPeakButton.onClick.AddListener(() => SelectScenario(SimulationScenario.EveningPeakOutbound));
            }

            if (scenarioRainButton != null)
            {
                scenarioRainButton.onClick.RemoveAllListeners();
                scenarioRainButton.onClick.AddListener(() => SelectScenario(SimulationScenario.RainSlowdown));
            }

            if (spawnAmbulanceButton != null)
            {
                spawnAmbulanceButton.onClick.RemoveAllListeners();
                spawnAmbulanceButton.onClick.AddListener(HandleSpawnAmbulanceClicked);
            }

            if (incidentToggleButton != null)
            {
                incidentToggleButton.onClick.RemoveAllListeners();
                incidentToggleButton.onClick.AddListener(HandleIncidentModeToggled);
            }

            if (exportCsvButton != null)
            {
                exportCsvButton.onClick.RemoveAllListeners();
                exportCsvButton.onClick.AddListener(HandleExportCsvClicked);
            }

            _listenersWired = true;
        }

        private void SubscribeExternalEvents()
        {
            if (_cameraEventsSubscribed)
            {
                return;
            }

            if (cameraController != null)
            {
                cameraController.OnViewModeChanged += HandleCameraViewModeChanged;
                cameraController.OnJunctionSelected += HandleCameraJunctionSelected;
                _cameraEventsSubscribed = true;
            }
        }

        private void UnsubscribeExternalEvents()
        {
            if (!_cameraEventsSubscribed)
            {
                return;
            }

            if (cameraController != null)
            {
                cameraController.OnViewModeChanged -= HandleCameraViewModeChanged;
                cameraController.OnJunctionSelected -= HandleCameraJunctionSelected;
            }

            _cameraEventsSubscribed = false;
        }

        private void HandleViewModeButtonClicked()
        {
            ResolveSceneReferences();
            if (cameraController != null)
            {
                cameraController.ToggleViewMode();
            }
        }

        private void HandleOverviewButtonClicked()
        {
            ResolveSceneReferences();
            if (cameraController != null)
            {
                cameraController.ResetOverview();
            }

            UpdateJunctionHighlights(string.Empty);
        }

        private void HandleCameraViewModeChanged(bool is2DMap)
        {
            UpdateViewModeVisuals(is2DMap);
            if (tacticalOverlay != null)
            {
                tacticalOverlay.RefreshVisuals(Time.unscaledTime);
            }
        }

        private void HandleCameraJunctionSelected(string nodeId)
        {
            UpdateJunctionHighlights(nodeId);
            if (inspectorPanel != null && !string.IsNullOrEmpty(nodeId))
            {
                inspectorPanel.OpenForJunction(nodeId);
            }
        }

        private void HandleSpawnRateChanged(float value)
        {
            ResolveSceneReferences();
            if (trafficSpawner != null)
            {
                trafficSpawner.SetSpawnRate(value);
            }

            UpdateSpawnRateLabel(value);
        }

        public void SetRushHour(bool active)
        {
            ResolveSceneReferences();
            if (trafficSpawner != null)
            {
                trafficSpawner.SetRushHour(active);
            }

            UpdateRushHourVisuals(active);
        }

        private void HandleRushHourToggled()
        {
            ResolveSceneReferences();
            bool nextState = trafficSpawner != null && !trafficSpawner.rushHourActive;
            SetRushHour(nextState);
        }

        private void HandleResetMetricsClicked()
        {
            ResolveSceneReferences();
            if (metricsManager != null)
            {
                metricsManager.ResetMetrics();
            }

            RefreshTelemetry();
        }

        public void SelectMapProvider(MapOverlayProvider provider)
        {
            ResolveSceneReferences();
            if (mapOverlay != null)
            {
                mapOverlay.SetProvider(provider);
                UpdateMapProviderHighlights(mapOverlay.ActiveProvider);
            }
        }

        private void HandleMapOpacityChanged(float value)
        {
            ResolveSceneReferences();
            if (mapOverlay != null)
            {
                mapOverlay.SetOpacity(value);
            }

            if (mapOpacityLabel != null)
            {
                mapOpacityLabel.text = $"Overlay Opacity: {Mathf.RoundToInt(Mathf.Clamp01(value) * 100f)}%";
            }
        }

        public void SelectScenario(SimulationScenario scenario)
        {
            ResolveSceneReferences();
            if (trafficSpawner != null)
            {
                trafficSpawner.SetScenario(scenario);
            }
            else if (metricsManager != null)
            {
                metricsManager.SetActiveScenario(scenario);
            }

            UpdateScenarioHighlights(scenario);
            UpdateRushHourVisuals(trafficSpawner != null && trafficSpawner.rushHourActive);
        }

        private void HandleSpawnAmbulanceClicked()
        {
            ResolveSceneReferences();
            if (trafficSpawner != null)
            {
                VehicleAgent amb = trafficSpawner.SpawnAmbulanceEVP();
                if (amb != null && cameraController != null && !cameraController.Is2DMapMode)
                {
                    cameraController.FollowVehicle(amb);
                }
            }
        }

        private void HandleIncidentModeToggled()
        {
            ResolveSceneReferences();
            if (cameraController != null)
            {
                bool next = !cameraController.IncidentClickMode;
                cameraController.SetIncidentClickMode(next);
                if (incidentToggleButtonText != null)
                {
                    incidentToggleButtonText.text = next ? "Block: ON" : "Block Road";
                }
                UiStyleHelper.SetButtonHighlight(incidentToggleButton, next, UiStyleHelper.ButtonAlert);
            }
        }

        private void HandleExportCsvClicked()
        {
            ResolveSceneReferences();
            if (metricsManager != null)
            {
                string path = metricsManager.ExportBenchmarkCsv();
                if (activeModeStatusText != null)
                {
                    activeModeStatusText.text = $"CSV Exported: {System.IO.Path.GetFileName(path)}";
                }
            }
        }

        private void UpdateMapProviderHighlights(MapOverlayProvider provider)
        {
            UiStyleHelper.SetButtonHighlight(mapOsmButton, provider == MapOverlayProvider.OsmFallback);
            UiStyleHelper.SetButtonHighlight(mapDarkButton, provider == MapOverlayProvider.CartoDark);
            UiStyleHelper.SetButtonHighlight(mapGoogleRoadButton, provider == MapOverlayProvider.GoogleRoadmap);
            UiStyleHelper.SetButtonHighlight(mapGoogleSatButton, provider == MapOverlayProvider.GoogleSatellite);
            UiStyleHelper.SetButtonHighlight(mapOffButton, provider == MapOverlayProvider.Off);
        }

        private void UpdateScenarioHighlights(SimulationScenario scenario)
        {
            UiStyleHelper.SetButtonHighlight(scenarioNormalButton, scenario == SimulationScenario.NormalDay);
            UiStyleHelper.SetButtonHighlight(scenarioAmRushButton, scenario == SimulationScenario.MorningRushInbound);
            UiStyleHelper.SetButtonHighlight(scenarioPmPeakButton, scenario == SimulationScenario.EveningPeakOutbound);
            UiStyleHelper.SetButtonHighlight(scenarioRainButton, scenario == SimulationScenario.RainSlowdown);
        }

        private void SyncControlsFromSimulation()
        {
            ControlMode mode = controllerManager != null ? controllerManager.ActiveMode : ControlMode.NetworkedSmart;
            UpdateAlgorithmHighlights(mode);

            if (metricsManager != null && controllerManager != null)
            {
                metricsManager.SetActiveControlMode(mode);
            }

            bool is2D = cameraController != null && cameraController.Is2DMapMode;
            UpdateViewModeVisuals(is2D);
            UpdateJunctionHighlights(cameraController != null ? cameraController.SelectedJunctionId : string.Empty);

            float currentRate = trafficSpawner != null ? Mathf.Clamp(trafficSpawner.spawnRatePerMinute, 10f, 120f) : 50f;
            if (spawnRateSlider != null)
            {
                spawnRateSlider.SetValueWithoutNotify(currentRate);
            }
            UpdateSpawnRateLabel(currentRate);

            bool rush = trafficSpawner != null && trafficSpawner.rushHourActive;
            UpdateRushHourVisuals(rush);
            UpdateTimeScaleHighlights(_activeTimeScaleSetting);
            UpdateScenarioHighlights(trafficSpawner != null ? trafficSpawner.activeScenario : SimulationScenario.NormalDay);

            if (mapOverlay != null)
            {
                UpdateMapProviderHighlights(mapOverlay.ActiveProvider);
                if (mapOpacitySlider != null)
                {
                    mapOpacitySlider.SetValueWithoutNotify(mapOverlay.OverlayOpacity);
                }
                if (mapOpacityLabel != null)
                {
                    mapOpacityLabel.text = $"Overlay Opacity: {Mathf.RoundToInt(mapOverlay.OverlayOpacity * 100f)}%";
                }
            }
        }

        private void UpdateViewModeVisuals(bool is2DMap)
        {
            if (viewModeButtonText != null)
            {
                viewModeButtonText.text = is2DMap ? "View: 2D Map" : "View: 3D View";
            }

            UiStyleHelper.SetButtonHighlight(viewModeButton, is2DMap);
        }

        private void UpdateJunctionHighlights(string selectedNodeId)
        {
            for (int i = 0; i < junctionButtons.Count; i++)
            {
                string id = i < activeJunctionPresetIds.Count
                    ? activeJunctionPresetIds[i]
                    : (i < JunctionIds.Length ? JunctionIds[i] : string.Empty);
                bool active = !string.IsNullOrEmpty(selectedNodeId) &&
                              string.Equals(id, selectedNodeId, StringComparison.Ordinal);
                UiStyleHelper.SetButtonHighlight(junctionButtons[i], active);
            }
        }

        private void UpdateAlgorithmHighlights(ControlMode mode)
        {
            UiStyleHelper.SetButtonHighlight(fixedTimeButton, mode == ControlMode.FixedTime);
            UiStyleHelper.SetButtonHighlight(localAdaptiveButton, mode == ControlMode.LocalAdaptive);
            UiStyleHelper.SetButtonHighlight(networkedSmartButton, mode == ControlMode.NetworkedSmart);
        }

        private void UpdateTimeScaleHighlights(float scale)
        {
            UiStyleHelper.SetButtonHighlight(timeScale05Button, Mathf.Abs(scale - 0.5f) < 0.1f);
            UiStyleHelper.SetButtonHighlight(timeScale1Button, Mathf.Abs(scale - 1.0f) < 0.1f);
            UiStyleHelper.SetButtonHighlight(timeScale2Button, Mathf.Abs(scale - 2.0f) < 0.1f);
            UiStyleHelper.SetButtonHighlight(timeScale4Button, Mathf.Abs(scale - 4.0f) < 0.1f);
        }

        private void UpdateSpawnRateLabel(float value)
        {
            if (spawnRateLabel != null)
            {
                bool rush = trafficSpawner != null && trafficSpawner.rushHourActive;
                if (rush)
                {
                    float effective = trafficSpawner.EffectiveSpawnRatePerMinute;
                    spawnRateLabel.text = $"Spawn Rate: {value:F0} veh/min (Eff: {effective:F0})";
                }
                else
                {
                    spawnRateLabel.text = $"Spawn Rate: {value:F0} veh/min";
                }
            }
        }

        private void UpdateRushHourVisuals(bool active)
        {
            if (rushHourButtonText != null)
            {
                rushHourButtonText.text = active ? "Rush-Hour Spike: ON" : "Rush-Hour Spike: OFF";
            }

            UiStyleHelper.SetButtonHighlight(rushHourButton, active, UiStyleHelper.ButtonAlert);
            float rate = spawnRateSlider != null ? spawnRateSlider.value : (trafficSpawner != null ? trafficSpawner.spawnRatePerMinute : 50f);
            UpdateSpawnRateLabel(rate);
        }

        private bool HasAllUiReferencesWired()
        {
            return targetCanvas != null &&
                   hudBodyContainer != null &&
                   collapseButton != null &&
                   viewModeButton != null &&
                   junctionButtons != null &&
                   junctionButtons.Count == JunctionIds.Length &&
                   fixedTimeButton != null &&
                   localAdaptiveButton != null &&
                   networkedSmartButton != null &&
                   timeScale05Button != null &&
                   timeScale1Button != null &&
                   timeScale2Button != null &&
                   timeScale4Button != null &&
                   spawnRateSlider != null &&
                   rushHourButton != null &&
                   resetMetricsButton != null &&
                   activeVehiclesText != null &&
                   throughputText != null &&
                   avgWaitText != null &&
                   maxWaitText != null &&
                   avgSpeedText != null &&
                   inspectorPanel != null;
        }

        private void ResolveSceneReferences()
        {
            if (roadGraph == null)
            {
                roadGraph = UnityEngine.Object.FindAnyObjectByType<RoadGraph>();
            }

            if (controllerManager == null)
            {
                controllerManager = UnityEngine.Object.FindAnyObjectByType<TrafficControllerManager>();
            }

            if (trafficSpawner == null)
            {
                trafficSpawner = UnityEngine.Object.FindAnyObjectByType<TrafficSpawner>();
            }

            if (metricsManager == null)
            {
                metricsManager = UnityEngine.Object.FindAnyObjectByType<SimulationMetricsManager>();
            }

            if (cameraController == null)
            {
                cameraController = UnityEngine.Object.FindAnyObjectByType<CityCameraController>();
            }

            if (tacticalOverlay == null)
            {
                tacticalOverlay = UnityEngine.Object.FindAnyObjectByType<TacticalMapOverlay>();
            }

            if (mapOverlay == null)
            {
                mapOverlay = UnityEngine.Object.FindAnyObjectByType<BengaluruMapOverlay>();
            }
        }

        private static void ConfigureCanvas(Canvas canvas)
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.pixelPerfect = false;
            canvas.sortingOrder = 10;

            CanvasScaler scaler = canvas.GetComponent<CanvasScaler>();
            if (scaler == null)
            {
                scaler = canvas.gameObject.AddComponent<CanvasScaler>();
            }

            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            if (canvas.GetComponent<GraphicRaycaster>() == null)
            {
                canvas.gameObject.AddComponent<GraphicRaycaster>();
            }
        }

        private static void EnsureEventSystemExists()
        {
            EventSystem es = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                es = esGo.GetComponent<EventSystem>();
            }
            else if (es.GetComponent<StandaloneInputModule>() == null)
            {
                es.gameObject.AddComponent<StandaloneInputModule>();
            }
        }

        private static void ClearGeneratedDashboardChildren(RectTransform canvasRect)
        {
            for (int i = canvasRect.childCount - 1; i >= 0; i--)
            {
                Transform child = canvasRect.GetChild(i);
                if (child.name == "DashboardPanel" || child.name == "JunctionInspectorPanel")
                {
                    if (Application.isPlaying)
                    {
                        Destroy(child.gameObject);
                    }
                    else
                    {
                        DestroyImmediate(child.gameObject);
                    }
                }
            }
        }

        private static string FormatControlMode(ControlMode mode)
        {
            return mode switch
            {
                ControlMode.FixedTime => "Fixed-Time",
                ControlMode.LocalAdaptive => "Local Adaptive",
                ControlMode.NetworkedSmart => "Networked Smart",
                _ => mode.ToString()
            };
        }
    }
}
