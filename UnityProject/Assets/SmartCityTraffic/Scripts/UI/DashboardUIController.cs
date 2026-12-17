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

        [Header("Scene Dependencies")]
        public RoadGraph roadGraph;
        public TrafficControllerManager controllerManager;
        public TrafficSpawner trafficSpawner;
        public SimulationMetricsManager metricsManager;
        public CityCameraController cameraController;
        public TacticalMapOverlay tacticalOverlay;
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

        [Header("Live Telemetry Readouts")]
        [SerializeField] private Text activeVehiclesText;
        [SerializeField] private Text pedestriansText;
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

        private void OnEnable()
        {
            _listenersWired = false;
            _cameraEventsSubscribed = false;
            ResolveSceneReferences();
            if (HasAllUiReferencesWired())
            {
                if (targetCanvas != null)
                {
                    targetCanvas.gameObject.SetActive(true);
                    UiStyleHelper.EnsureCrispFontsOnHierarchy(targetCanvas.transform);
                }
                EnsureEventSystemExists();
                WireControlListeners();
                SubscribeExternalEvents();
                SyncControlsFromSimulation();
            }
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
            if (EventSystem.current == null)
            {
                EnsureEventSystemExists();
            }

            if (Input.GetKeyDown(KeyCode.Alpha1))
            {
                SetTimeScale(0.5f);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha2))
            {
                SetTimeScale(1.0f);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha3))
            {
                SetTimeScale(2.0f);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha4))
            {
                SetTimeScale(4.0f);
            }
            else if (Input.GetKeyDown(KeyCode.R))
            {
                HandleRushHourToggled();
            }
            else if (Input.GetKeyDown(KeyCode.M))
            {
                HandleSpawnRateChanged(120f);
                if (spawnRateSlider != null)
                {
                    spawnRateSlider.SetValueWithoutNotify(120f);
                }
                SetRushHour(true);
            }
            else if (Input.GetKeyDown(KeyCode.Alpha5))
            {
                OnJumpToJunctionClicked("J4_A");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha6))
            {
                OnJumpToJunctionClicked("J4_B");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha7))
            {
                OnJumpToJunctionClicked("J4_C");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha8))
            {
                OnJumpToJunctionClicked("JT_1");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha9))
            {
                OnJumpToJunctionClicked("JT_2");
            }
            else if (Input.GetKeyDown(KeyCode.Alpha0))
            {
                OnJumpToJunctionClicked("RB_1");
            }
            else if (Input.GetKeyDown(KeyCode.O))
            {
                HandleOverviewButtonClicked();
            }
            else if (Input.GetKeyDown(KeyCode.F))
            {
                SelectControlMode(ControlMode.FixedTime);
            }
            else if (Input.GetKeyDown(KeyCode.L))
            {
                SelectControlMode(ControlMode.LocalAdaptive);
            }
            else if (Input.GetKeyDown(KeyCode.N))
            {
                SelectControlMode(ControlMode.NetworkedSmart);
            }
            else if (Input.GetKeyDown(KeyCode.X))
            {
                HandleResetMetricsClicked();
            }

            if (Time.unscaledTime - _lastRefreshUnscaledTime >= 0.10f)
            {
                RefreshTelemetry();
            }
        }

        public void Initialize()
        {
            ResolveSceneReferences();

            if (!HasAllUiReferencesWired() || activeVehiclesText == null || activeVehiclesText.font == null)
            {
                BuildUI(targetCanvas);
            }
            else
            {
                targetCanvas.gameObject.SetActive(true);
                ConfigureCanvas(targetCanvas);
                UiStyleHelper.EnsureCrispFontsOnHierarchy(targetCanvas.transform);
                EnsureEventSystemExists();
                if (inspectorPanel != null)
                {
                    inspectorPanel.Initialize(roadGraph, controllerManager);
                }
            }

            SetCollapsed(false);
            _listenersWired = false;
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

            // Left Docked High-Resolution Control & Metrics Panel
            RectTransform leftPanel = UiStyleHelper.CreatePanel("DashboardPanel", canvasRect, UiStyleHelper.PanelBackground);
            leftPanel.anchorMin = new Vector2(0f, 1f);
            leftPanel.anchorMax = new Vector2(0f, 1f);
            leftPanel.pivot = new Vector2(0f, 1f);
            leftPanel.anchoredPosition = new Vector2(20f, -20f);
            leftPanel.sizeDelta = new Vector2(432f, 0f);
            UiStyleHelper.AddPanelBorder(leftPanel, UiStyleHelper.PanelBorder, 1.5f);

            VerticalLayoutGroup rootLayout = leftPanel.gameObject.AddComponent<VerticalLayoutGroup>();
            rootLayout.padding = new RectOffset(14, 14, 14, 14);
            rootLayout.spacing = 9f;
            rootLayout.childControlWidth = true;
            rootLayout.childControlHeight = true;
            rootLayout.childForceExpandWidth = true;
            rootLayout.childForceExpandHeight = false;

            ContentSizeFitter rootFitter = leftPanel.gameObject.AddComponent<ContentSizeFitter>();
            rootFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            rootFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Header Bar (always visible even when collapsed)
            RectTransform headerBar = UiStyleHelper.CreatePanel("HeaderBar", leftPanel, UiStyleHelper.HeaderBackground);
            UiStyleHelper.AddPanelBorder(headerBar, new Color(0.32f, 0.74f, 0.98f, 0.65f), 1.0f);
            LayoutElement headerLe = headerBar.gameObject.AddComponent<LayoutElement>();
            headerLe.preferredHeight = 48f;

            HorizontalLayoutGroup headerLayout = headerBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            headerLayout.padding = new RectOffset(14, 10, 6, 6);
            headerLayout.spacing = 8f;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = true;

            Text title = UiStyleHelper.CreateText("TitleText", headerBar, "SMART CITY TRAFFIC", 20, UiStyleHelper.AccentCyan, FontStyle.Bold, TextAnchor.MiddleLeft);
            LayoutElement titleLe = title.gameObject.AddComponent<LayoutElement>();
            titleLe.flexibleWidth = 1f;

            collapseButton = UiStyleHelper.CreateButton("CollapseButton", headerBar, "Hide HUD", 14, UiStyleHelper.ButtonNormal, out collapseButtonText);
            LayoutElement collapseLe = collapseButton.gameObject.AddComponent<LayoutElement>();
            collapseLe.preferredWidth = 104f;

            // Collapsible Body
            GameObject bodyGo = new GameObject("DashboardBody", typeof(RectTransform));
            bodyGo.transform.SetParent(leftPanel, false);
            hudBodyContainer = bodyGo;

            VerticalLayoutGroup bodyLayout = bodyGo.AddComponent<VerticalLayoutGroup>();
            bodyLayout.spacing = 7f;
            bodyLayout.childControlWidth = true;
            bodyLayout.childControlHeight = true;
            bodyLayout.childForceExpandWidth = true;
            bodyLayout.childForceExpandHeight = false;

            BuildCameraAndJunctionSection(bodyGo.GetComponent<RectTransform>());
            BuildAlgorithmSection(bodyGo.GetComponent<RectTransform>());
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

                if (pedestriansText != null)
                {
                    PedestrianManager pedMgr = PedestrianManager.Instance;
                    int pedTotal = pedMgr != null ? pedMgr.ActivePedestrianCount : PedestrianAgent.ActivePedestrians.Count;
                    int pedCrossing = pedMgr != null ? pedMgr.CrossingPedestrianCount : 0;
                    pedestriansText.text = $"Pedestrians: {pedTotal} ({pedCrossing} crossing)";
                }

                if (throughputText != null)
                {
                    throughputText.text = $"Throughput: {snap.throughputVehiclesPerMinute:F1} veh/min ({snap.completedVehicleCount} done)";
                }

                if (avgWaitText != null)
                {
                    avgWaitText.text = $"Avg Wait: {snap.averageWaitSeconds:F2} s";
                }

                if (maxWaitText != null)
                {
                    maxWaitText.text = $"Max Wait: {snap.maxWaitSeconds:F2} s";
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
            vlg.spacing = 7f;

            // Row 1: View Mode + Overview
            RectTransform viewRow = CreateRow(section, "ViewRow", 38f, 7f);
            viewModeButton = UiStyleHelper.CreateButton("ViewModeButton", viewRow, "View: 3D View", 14, UiStyleHelper.ButtonNormal, out viewModeButtonText);
            viewModeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            overviewButton = UiStyleHelper.CreateButton("OverviewButton", viewRow, "Overview", 14, UiStyleHelper.ButtonNormal, out _);
            overviewButton.gameObject.AddComponent<LayoutElement>().preferredWidth = 108f;

            // 3x2 Junction Quick-Jump Grid
            junctionButtons.Clear();
            RectTransform gridGo = new GameObject("JunctionPresetGrid", typeof(RectTransform)).GetComponent<RectTransform>();
            gridGo.SetParent(section, false);
            GridLayoutGroup grid = gridGo.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(122f, 34f);
            grid.spacing = new Vector2(7f, 7f);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 3;

            LayoutElement gridLe = gridGo.gameObject.AddComponent<LayoutElement>();
            gridLe.preferredHeight = 75f;

            for (int i = 0; i < JunctionIds.Length; i++)
            {
                string jId = JunctionIds[i];
                Button btn = UiStyleHelper.CreateButton($"Btn_{jId}", gridGo, jId, 14, UiStyleHelper.ButtonNormal, out _);
                junctionButtons.Add(btn);
            }
        }

        private void BuildAlgorithmSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "AlgorithmSection", "SIGNAL CONTROL ALGORITHM", out VerticalLayoutGroup vlg);
            vlg.spacing = 7f;

            RectTransform row = CreateRow(section, "AlgorithmRow", 38f, 6f);
            fixedTimeButton = UiStyleHelper.CreateButton("Btn_FixedTime", row, "Fixed-Time", 13, UiStyleHelper.ButtonNormal, out _);
            fixedTimeButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 0.92f;

            localAdaptiveButton = UiStyleHelper.CreateButton("Btn_LocalAdaptive", row, "Local Adaptive", 13, UiStyleHelper.ButtonNormal, out _);
            localAdaptiveButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.12f;

            networkedSmartButton = UiStyleHelper.CreateButton("Btn_NetworkedSmart", row, "Networked Smart", 13, UiStyleHelper.ButtonActive, out _);
            networkedSmartButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.28f;

            activeModeStatusText = UiStyleHelper.CreateText("ActiveModeStatus", section, "Controller: Networked Smart", 14, UiStyleHelper.AccentCyan, FontStyle.Bold, TextAnchor.MiddleLeft);
            activeModeStatusText.verticalOverflow = VerticalWrapMode.Truncate;
            activeModeStatusText.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;
        }

        private void BuildSpeedAndDemandSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "SpeedAndDemandSection", "TIME SCALE & TRAFFIC DEMAND", out VerticalLayoutGroup vlg);
            vlg.spacing = 7f;

            RectTransform speedRow = CreateRow(section, "TimeScaleRow", 36f, 6f);
            timeScale05Button = UiStyleHelper.CreateButton("Btn_TimeScale_05x", speedRow, "0.5x", 14, UiStyleHelper.ButtonNormal, out _);
            timeScale05Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            timeScale1Button = UiStyleHelper.CreateButton("Btn_TimeScale_1x", speedRow, "1x", 14, UiStyleHelper.ButtonActive, out _);
            timeScale1Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            timeScale2Button = UiStyleHelper.CreateButton("Btn_TimeScale_2x", speedRow, "2x", 14, UiStyleHelper.ButtonNormal, out _);
            timeScale2Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            timeScale4Button = UiStyleHelper.CreateButton("Btn_TimeScale_4x", speedRow, "4x", 14, UiStyleHelper.ButtonNormal, out _);
            timeScale4Button.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;

            spawnRateLabel = UiStyleHelper.CreateText("SpawnRateLabel", section, "Spawn Rate: 50 veh/min", 14, UiStyleHelper.TextPrimary, FontStyle.Bold, TextAnchor.MiddleLeft);
            spawnRateLabel.verticalOverflow = VerticalWrapMode.Truncate;
            spawnRateLabel.gameObject.AddComponent<LayoutElement>().preferredHeight = 22f;

            spawnRateSlider = UiStyleHelper.CreateSlider("SpawnRateSlider", section, 10f, 120f, 50f);
            spawnRateSlider.gameObject.AddComponent<LayoutElement>().preferredHeight = 26f;

            RectTransform actionRow = CreateRow(section, "ActionRow", 38f, 6f);
            rushHourButton = UiStyleHelper.CreateButton("Btn_RushHour", actionRow, "Rush-Hour Spike: OFF", 13, UiStyleHelper.ButtonNormal, out rushHourButtonText);
            rushHourButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1.38f;

            resetMetricsButton = UiStyleHelper.CreateButton("Btn_ResetMetrics", actionRow, "Reset Metrics", 13, UiStyleHelper.ButtonDanger, out _);
            resetMetricsButton.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        }

        private void BuildMetricsSection(RectTransform parent)
        {
            RectTransform section = CreateSection(parent, "MetricsSection", "LIVE NETWORK METRICS", out VerticalLayoutGroup vlg);
            vlg.spacing = 5f;

            activeVehiclesText = CreateMetricLine(section, "ActiveVehiclesText", "Active Vehicles: 0", UiStyleHelper.AccentCyan);
            pedestriansText = CreateMetricLine(section, "PedestriansText", "Pedestrians: 0 (0 crossing)", UiStyleHelper.AccentCyan);
            throughputText = CreateMetricLine(section, "ThroughputText", "Throughput: 0.0 veh/min (0 done)", UiStyleHelper.AccentGreen);
            avgWaitText = CreateMetricLine(section, "AvgWaitText", "Avg Wait: 0.00 s", UiStyleHelper.AccentAmber);
            maxWaitText = CreateMetricLine(section, "MaxWaitText", "Max Wait: 0.00 s", UiStyleHelper.TextPrimary);
            avgSpeedText = CreateMetricLine(section, "AvgSpeedText", "Avg Speed: 0.0 m/s (0 km/h)", UiStyleHelper.TextPrimary);
            simTimeText = CreateMetricLine(section, "SimTimeText", "Sim Time: 0.0 s", UiStyleHelper.TextMuted);
        }

        private static Text CreateMetricLine(RectTransform parent, string objName, string initialText, Color? colorOverride = null)
        {
            Text txt = UiStyleHelper.CreateText(objName, parent, initialText, 15, colorOverride ?? UiStyleHelper.TextPrimary, FontStyle.Bold, TextAnchor.MiddleLeft);
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            txt.gameObject.AddComponent<LayoutElement>().preferredHeight = 24f;
            return txt;
        }

        private static RectTransform CreateSection(RectTransform parent, string objName, string title, out VerticalLayoutGroup vlg)
        {
            RectTransform rect = UiStyleHelper.CreatePanel(objName, parent, UiStyleHelper.SectionBackground);
            UiStyleHelper.AddPanelBorder(rect, new Color(UiStyleHelper.PanelBorder.r, UiStyleHelper.PanelBorder.g, UiStyleHelper.PanelBorder.b, 0.55f), 1.0f);
            vlg = rect.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(12, 12, 9, 10);
            vlg.spacing = 6f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            Text header = UiStyleHelper.CreateText("SectionHeader", rect, title, 13, UiStyleHelper.TextMuted, FontStyle.Bold, TextAnchor.MiddleLeft);
            header.gameObject.AddComponent<LayoutElement>().preferredHeight = 20f;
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

            for (int i = 0; i < JunctionIds.Length && i < junctionButtons.Count; i++)
            {
                Button btn = junctionButtons[i];
                if (btn == null)
                {
                    continue;
                }

                string capturedId = JunctionIds[i];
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
            for (int i = 0; i < JunctionIds.Length && i < junctionButtons.Count; i++)
            {
                bool active = !string.IsNullOrEmpty(selectedNodeId) &&
                              string.Equals(JunctionIds[i], selectedNodeId, StringComparison.Ordinal);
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
        }

        private static void ConfigureCanvas(Canvas canvas)
        {
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Disable pixelPerfect for SDF text on Retina / QHD / scaled Game Views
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
            scaler.referencePixelsPerUnit = 100f;
            scaler.dynamicPixelsPerUnit = 2.0f;

            GraphicRaycaster raycaster = canvas.GetComponent<GraphicRaycaster>();
            if (raycaster == null)
            {
                raycaster = canvas.gameObject.AddComponent<GraphicRaycaster>();
            }
            raycaster.enabled = true;
        }

        private static void EnsureEventSystemExists()
        {
            EventSystem es = UnityEngine.Object.FindAnyObjectByType<EventSystem>();
            if (es == null)
            {
                GameObject esGo = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
                es = esGo.GetComponent<EventSystem>();
            }

            es.enabled = true;
            StandaloneInputModule sim = es.GetComponent<StandaloneInputModule>();
            if (sim == null)
            {
                sim = es.gameObject.AddComponent<StandaloneInputModule>();
            }
            sim.enabled = true;
            es.UpdateModules();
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
