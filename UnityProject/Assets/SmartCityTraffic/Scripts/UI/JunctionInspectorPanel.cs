using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.UI
{
    [DisallowMultipleComponent]
    public class JunctionInspectorPanel : MonoBehaviour
    {
        [Header("Scene References")]
        public RoadGraph roadGraph;
        public TrafficControllerManager controllerManager;

        [Header("UI Elements (Auto-Built if Null)")]
        [SerializeField] private GameObject panelRoot;
        [SerializeField] private Text headerText;
        [SerializeField] private Text phaseStatusText;
        [SerializeField] private Text queueDetailsText;
        [SerializeField] private Text demandScoreText;
        [SerializeField] private Text neighborMessagesText;
        [SerializeField] private Button closeButton;

        [Header("State")]
        [SerializeField] private string inspectedNodeId = string.Empty;
        [SerializeField] private bool isOpen;

        private readonly StringBuilder _sb = new StringBuilder(1024);
        private readonly Dictionary<string, int> _queueScratch = new Dictionary<string, int>(8);
        private bool _listenersWired;

        public bool IsOpen => isOpen && panelRoot != null && panelRoot.activeSelf;
        public string InspectedNodeId => inspectedNodeId;
        public GameObject PanelRoot => panelRoot;
        public Text HeaderText => headerText;
        public Text PhaseStatusText => phaseStatusText;
        public Text QueueDetailsText => queueDetailsText;
        public Text DemandScoreText => demandScoreText;
        public Text NeighborMessagesText => neighborMessagesText;
        public Button CloseButton => closeButton;

        private void Awake()
        {
            WireButtonListeners();
        }

        public void Initialize(RoadGraph graph, TrafficControllerManager manager)
        {
            if (graph != null)
            {
                roadGraph = graph;
            }

            if (manager != null)
            {
                controllerManager = manager;
            }

            ResolveSceneReferences();
            WireButtonListeners();
        }

        public void BuildUI(RectTransform canvasRoot)
        {
            if (canvasRoot == null)
            {
                return;
            }

            if (panelRoot != null && headerText != null && phaseStatusText != null &&
                queueDetailsText != null && demandScoreText != null && neighborMessagesText != null)
            {
                WireButtonListeners();
                panelRoot.SetActive(isOpen);
                return;
            }

            Transform existing = canvasRoot.Find("JunctionInspectorPanel");
            if (existing != null)
            {
                if (Application.isPlaying)
                {
                    Destroy(existing.gameObject);
                }
                else
                {
                    DestroyImmediate(existing.gameObject);
                }
            }

            RectTransform rootRect = UiStyleHelper.CreatePanel("JunctionInspectorPanel", canvasRoot, UiStyleHelper.PanelBackground);
            rootRect.anchorMin = new Vector2(1f, 1f);
            rootRect.anchorMax = new Vector2(1f, 1f);
            rootRect.pivot = new Vector2(1f, 1f);
            rootRect.anchoredPosition = new Vector2(-18f, -18f);
            rootRect.sizeDelta = new Vector2(400f, 0f);
            panelRoot = rootRect.gameObject;
            UiStyleHelper.AddPanelBorder(rootRect, UiStyleHelper.PanelBorder, 1.0f);

            VerticalLayoutGroup rootLayout = panelRoot.AddComponent<VerticalLayoutGroup>();
            rootLayout.padding = new RectOffset(10, 10, 10, 10);
            rootLayout.spacing = 7f;
            rootLayout.childControlWidth = true;
            rootLayout.childControlHeight = true;
            rootLayout.childForceExpandWidth = true;
            rootLayout.childForceExpandHeight = false;

            ContentSizeFitter rootFitter = panelRoot.AddComponent<ContentSizeFitter>();
            rootFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            rootFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Header Row
            RectTransform headerBar = UiStyleHelper.CreatePanel("HeaderBar", rootRect, UiStyleHelper.HeaderBackground);
            LayoutElement headerBarLe = headerBar.gameObject.AddComponent<LayoutElement>();
            headerBarLe.preferredHeight = 40f;

            HorizontalLayoutGroup headerLayout = headerBar.gameObject.AddComponent<HorizontalLayoutGroup>();
            headerLayout.padding = new RectOffset(10, 6, 4, 4);
            headerLayout.spacing = 8f;
            headerLayout.childControlWidth = true;
            headerLayout.childControlHeight = true;
            headerLayout.childForceExpandWidth = false;
            headerLayout.childForceExpandHeight = true;

            headerText = UiStyleHelper.CreateText("HeaderTitle", headerBar, "JUNCTION INSPECTOR", 16, UiStyleHelper.AccentCyan, FontStyle.Bold, TextAnchor.MiddleLeft);
            LayoutElement titleLe = headerText.gameObject.AddComponent<LayoutElement>();
            titleLe.flexibleWidth = 1f;

            closeButton = UiStyleHelper.CreateButton("CloseButton", headerBar, "X", 15, UiStyleHelper.ButtonDanger, out _);
            LayoutElement closeLe = closeButton.gameObject.AddComponent<LayoutElement>();
            closeLe.preferredWidth = 34f;

            // Sections (dynamic preferred height driven by wrapped text, compact minHeight floor)
            phaseStatusText = CreateSectionBox(rootRect, "PhaseStatusSection", "PHASE & SIGNAL STATUS", 72f, 12, out _);
            queueDetailsText = CreateSectionBox(rootRect, "QueueDetailsSection", "LANE QUEUES & DETECTORS", 72f, 11, out _);
            demandScoreText = CreateSectionBox(rootRect, "DemandScoresSection", "PHASE DEMAND SCORES", 72f, 11, out _);
            neighborMessagesText = CreateSectionBox(rootRect, "NeighborMessagesSection", "NEIGHBOR V2I MESSAGES", 72f, 11, out _);

            isOpen = false;
            panelRoot.SetActive(false);
            WireButtonListeners();
        }

        public void OpenForJunction(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            ResolveSceneReferences();
            inspectedNodeId = nodeId;
            isOpen = true;

            if (panelRoot != null)
            {
                panelRoot.SetActive(true);
            }

            RefreshDisplay();
        }

        public void Close()
        {
            isOpen = false;
            if (panelRoot != null)
            {
                panelRoot.SetActive(false);
            }
        }

        public void RefreshDisplay()
        {
            if (!isOpen || string.IsNullOrEmpty(inspectedNodeId))
            {
                return;
            }

            ResolveSceneReferences();

            IntersectionNode node = roadGraph != null ? roadGraph.GetIntersection(inspectedNodeId) : null;
            SignalController sc = FindSignalControllerForNode(inspectedNodeId);

            if (headerText != null)
            {
                string typeLabel = node != null ? FormatIntersectionType(node.intersectionType) : "Unknown";
                string display = node != null && !string.IsNullOrEmpty(node.displayName)
                    ? $"{node.displayName} ({inspectedNodeId})"
                    : inspectedNodeId;
                headerText.text = $"{display}  [{typeLabel}]";
            }

            if (node != null && node.intersectionType == IntersectionType.Roundabout)
            {
                PopulateRoundaboutView(node);
                return;
            }

            PopulateSignalizedView(node, sc);
        }

        private void PopulateRoundaboutView(IntersectionNode node)
        {
            RoundaboutRing ring = node.roundaboutRing;
            float ringOcc = ring != null ? ring.GetCirculatingOccupancy() : 0f;
            int ringVehCount = ring != null ? ring.GetCirculatingVehicleCount() : 0;

            if (phaseStatusText != null)
            {
                _sb.Clear();
                _sb.AppendLine("Mode: Unsignalized Yield-on-Entry");
                _sb.AppendLine($"Circulating Vehicles: {ringVehCount}");
                _sb.AppendLine($"Circulating Occupancy: {ringOcc * 100f:F1}%");
                string throttleState = ringOcc >= TrafficControllerManager.RoundaboutThrottleOccupancyThreshold
                    ? "THROTTLING ACTIVE (>= 55%)"
                    : "Normal Flow (< 55%)";
                _sb.Append($"Saturation Guard: {throttleState}");
                phaseStatusText.text = _sb.ToString();
            }

            if (queueDetailsText != null)
            {
                _sb.Clear();
                if (node.incomingLanes != null && node.incomingLanes.Count > 0)
                {
                    for (int i = 0; i < node.incomingLanes.Count; i++)
                    {
                        LaneSegment lane = node.incomingLanes[i];
                        if (lane == null)
                        {
                            continue;
                        }

                        int q = lane.loopDetector != null ? lane.loopDetector.GetTelemetry().queueCount : lane.GetQueueCount();
                        float occ = lane.GetOccupancy() * 100f;
                        _sb.AppendLine($"Entry {lane.laneId}: Q={q} | Veh={lane.Vehicles.Count} | Occ={occ:F0}%");
                    }
                }
                else
                {
                    _sb.AppendLine("No entry lanes.");
                }

                queueDetailsText.text = _sb.ToString().TrimEnd();
            }

            if (demandScoreText != null)
            {
                _sb.Clear();
                if (ring != null && ring.circulatingArcs != null)
                {
                    for (int i = 0; i < ring.circulatingArcs.Count; i++)
                    {
                        LaneSegment arc = ring.circulatingArcs[i];
                        if (arc != null)
                        {
                            _sb.AppendLine($"{arc.laneId}: {arc.Vehicles.Count} veh ({arc.GetOccupancy() * 100f:F0}%)");
                        }
                    }
                }
                else
                {
                    _sb.Append("Roundabout circulating arcs unavailable.");
                }

                demandScoreText.text = _sb.ToString().TrimEnd();
            }

            PopulateNeighborMessages(node, null);
        }

        private void PopulateSignalizedView(IntersectionNode node, SignalController sc)
        {
            if (phaseStatusText != null)
            {
                if (sc != null)
                {
                    PhaseStatusSnapshot snap = sc.GetStatusSnapshot();
                    _sb.Clear();
                    _sb.AppendLine($"Phase P{snap.activePhaseIndex}: {snap.activePhaseName} ({snap.activePhaseId})");
                    _sb.AppendLine($"Aspect: {snap.activeAspect}  |  Mode: {FormatControlMode(snap.controlMode)}");
                    string extText = snap.isExtending ? "EXTENDING" : "Fixed/Hold";
                    _sb.AppendLine($"Elapsed: {snap.phaseElapsedSeconds:F1}s  |  Target/Rem: {snap.remainingOrTargetSeconds:F1}s ({extText})");
                    _sb.Append($"Reason: {sc.DecisionReason}");
                    phaseStatusText.text = _sb.ToString();
                }
                else
                {
                    phaseStatusText.text = "No SignalController linked.";
                }
            }

            if (queueDetailsText != null)
            {
                _sb.Clear();
                if (node != null && node.incomingLanes != null && node.incomingLanes.Count > 0)
                {
                    if (sc != null)
                    {
                        sc.GetPerLaneQueues(_queueScratch);
                    }
                    else
                    {
                        _queueScratch.Clear();
                    }

                    for (int i = 0; i < node.incomingLanes.Count; i++)
                    {
                        LaneSegment lane = node.incomingLanes[i];
                        if (lane == null)
                        {
                            continue;
                        }

                        int q = _queueScratch.TryGetValue(lane.laneId, out int qVal) ? qVal : lane.GetQueueCount();
                        DetectorTelemetry tel = lane.loopDetector != null ? lane.loopDetector.GetTelemetry() : default;
                        float occ = lane.loopDetector != null ? tel.occupancy * 100f : lane.GetOccupancy() * 100f;
                        _sb.AppendLine($"{lane.laneId}: Q={q} | Occ={occ:F0}% | Arr={tel.arrivalRateVehPerSec:F2}/s");
                    }
                }
                else
                {
                    _sb.Append("No incoming lanes.");
                }

                queueDetailsText.text = _sb.ToString().TrimEnd();
            }

            if (demandScoreText != null)
            {
                _sb.Clear();
                if (sc != null && sc.phases != null && sc.phases.Count > 0)
                {
                    IReadOnlyList<float> scores = sc.LastPhaseScores;
                    for (int i = 0; i < sc.phases.Count; i++)
                    {
                        SignalPhase p = sc.phases[i];
                        float score = scores != null && i < scores.Count ? scores[i] : 0f;
                        string marker = i == sc.ActivePhaseIndex ? ">>" : "  ";
                        string pName = p != null ? p.phaseName : $"Phase_{i}";
                        _sb.AppendLine($"{marker} P{i} ({pName}): {score:F2}");
                    }
                }
                else
                {
                    _sb.Append("No signal phases.");
                }

                demandScoreText.text = _sb.ToString().TrimEnd();
            }

            PopulateNeighborMessages(node, sc);
        }

        private void PopulateNeighborMessages(IntersectionNode node, SignalController sc)
        {
            if (neighborMessagesText == null)
            {
                return;
            }

            ControlMode mode = controllerManager != null ? controllerManager.ActiveMode : ControlMode.FixedTime;
            if (mode != ControlMode.NetworkedSmart)
            {
                neighborMessagesText.text = $"Neighbor bus inactive in {FormatControlMode(mode)} mode.\nSwitch to Networked Smart to view live V2I coordination.";
                return;
            }

            IReadOnlyList<NeighborMessage> incoming = node != null && node.LatestIncomingMessages.Count > 0
                ? node.LatestIncomingMessages
                : (sc != null ? sc.IncomingMessages : Array.Empty<NeighborMessage>());

            IReadOnlyList<NeighborMessage> outgoing = node != null && node.LatestOutgoingMessages.Count > 0
                ? node.LatestOutgoingMessages
                : (sc != null ? sc.OutgoingMessages : Array.Empty<NeighborMessage>());

            _sb.Clear();
            _sb.AppendLine($"IN ({incoming.Count}):");
            if (incoming.Count == 0)
            {
                _sb.AppendLine("  (none)");
            }
            else
            {
                int limit = Mathf.Min(4, incoming.Count);
                for (int i = 0; i < limit; i++)
                {
                    NeighborMessage m = incoming[i];
                    _sb.AppendLine($"  {m.senderNodeId}: {m.messageType} | {m.summary}");
                }
            }

            _sb.AppendLine($"OUT ({outgoing.Count}):");
            if (outgoing.Count == 0)
            {
                _sb.AppendLine("  (none)");
            }
            else
            {
                int limit = Mathf.Min(4, outgoing.Count);
                for (int i = 0; i < limit; i++)
                {
                    NeighborMessage m = outgoing[i];
                    _sb.AppendLine($"  -> {m.targetNodeId}: {m.messageType} | {m.summary}");
                }
            }

            neighborMessagesText.text = _sb.ToString().TrimEnd();
        }

        private SignalController FindSignalControllerForNode(string nodeId)
        {
            if (controllerManager != null && controllerManager.SignalControllers != null)
            {
                IReadOnlyList<SignalController> list = controllerManager.SignalControllers;
                for (int i = 0; i < list.Count; i++)
                {
                    SignalController sc = list[i];
                    if (sc != null && sc.intersectionNode != null &&
                        string.Equals(sc.intersectionNode.nodeId, nodeId, StringComparison.Ordinal))
                    {
                        return sc;
                    }
                }
            }

            if (roadGraph != null)
            {
                IntersectionNode node = roadGraph.GetIntersection(nodeId);
                if (node != null)
                {
                    return node.GetComponent<SignalController>();
                }
            }

            return null;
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
        }

        private void WireButtonListeners()
        {
            if (_listenersWired)
            {
                return;
            }

            if (closeButton != null)
            {
                closeButton.onClick.RemoveListener(Close);
                closeButton.onClick.AddListener(Close);
                _listenersWired = true;
            }
        }

        private static Text CreateSectionBox(
            RectTransform parent,
            string sectionName,
            string title,
            float minHeight,
            int bodyFontSize,
            out RectTransform sectionRect)
        {
            sectionRect = UiStyleHelper.CreatePanel(sectionName, parent, UiStyleHelper.SectionBackground);
            UiStyleHelper.AddPanelBorder(sectionRect, new Color(UiStyleHelper.PanelBorder.r, UiStyleHelper.PanelBorder.g, UiStyleHelper.PanelBorder.b, 0.50f), 1.0f);
            LayoutElement le = sectionRect.gameObject.AddComponent<LayoutElement>();
            le.minHeight = minHeight;
            le.preferredHeight = -1f;

            VerticalLayoutGroup vlg = sectionRect.gameObject.AddComponent<VerticalLayoutGroup>();
            vlg.padding = new RectOffset(8, 8, 6, 6);
            vlg.spacing = 4f;
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            Text header = UiStyleHelper.CreateText("SectionTitle", sectionRect, title, 11, UiStyleHelper.TextMuted, FontStyle.Bold, TextAnchor.MiddleLeft);
            LayoutElement headerLe = header.gameObject.AddComponent<LayoutElement>();
            headerLe.preferredHeight = 16f;

            Text body = UiStyleHelper.CreateText("BodyText", sectionRect, "-", bodyFontSize, UiStyleHelper.TextPrimary, FontStyle.Normal, TextAnchor.UpperLeft);
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.verticalOverflow = VerticalWrapMode.Overflow;
            LayoutElement bodyLe = body.gameObject.AddComponent<LayoutElement>();
            bodyLe.preferredHeight = -1f;

            return body;
        }

        private static string FormatIntersectionType(IntersectionType t)
        {
            return t switch
            {
                IntersectionType.FourWay => "4-Way Signal",
                IntersectionType.TJunction => "T-Junction Signal",
                IntersectionType.Roundabout => "Roundabout",
                _ => t.ToString()
            };
        }

        private static string FormatControlMode(ControlMode m)
        {
            return m switch
            {
                ControlMode.FixedTime => "Fixed-Time",
                ControlMode.LocalAdaptive => "Local Adaptive",
                ControlMode.NetworkedSmart => "Networked Smart",
                _ => m.ToString()
            };
        }
    }
}
