using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.CameraSystem
{
    [DisallowMultipleComponent]
    public class TacticalMapOverlay : MonoBehaviour
    {
        public const float StopBarLayerY = 0.029f;
        public const float TacticalQueueLayerY = 0.04f;
        public const float CommArrowLayerY = 3.6f;
        public const float CommArrowLayerY2D = 36.0f;
        private const int CommArcSegments = 15;
        private const int MaxCommArrowPool = 36;

        private static readonly int ColorPropertyId = Shader.PropertyToID("_Color");

        private static readonly Color SignalRedColor = new Color(0.98f, 0.16f, 0.16f, 1.0f);
        private static readonly Color SignalAmberColor = new Color(1.0f, 0.72f, 0.08f, 1.0f);
        private static readonly Color SignalGreenColor = new Color(0.14f, 0.94f, 0.34f, 1.0f);

        private static readonly Color QueueLowColor = new Color(0.16f, 0.56f, 0.38f, 0.18f);
        private static readonly Color QueueMediumColor = new Color(1.0f, 0.72f, 0.14f, 0.58f);
        private static readonly Color QueueHighColor = new Color(0.98f, 0.22f, 0.22f, 0.82f);

        private static readonly Color Chevron2DColor = new Color(0.28f, 0.90f, 1.0f, 0.92f);

        private static readonly Color PlatoonCommColor = new Color(0.12f, 0.95f, 0.72f, 1.0f);
        private static readonly Color BackpressureCommColor = new Color(1.0f, 0.42f, 0.12f, 1.0f);
        private static readonly Color RoundaboutThrottleCommColor = new Color(0.96f, 0.22f, 0.88f, 1.0f);

        [Header("Scene Dependencies")]
        public RoadGraph roadGraph;
        public TrafficControllerManager controllerManager;
        public CityCameraController cameraController;

        [Header("Display Options")]
        public bool showQueueStripsIn3D = false;
        public bool showCommArrowsIn3D = true;

        private struct StopBarEntry
        {
            public LaneSegment incomingLane;
            public List<JunctionConnector> trackedConnectors;
            public Renderer barRenderer;
            public SignalAspect lastAspect;
        }

        private struct QueueStripEntry
        {
            public LaneSegment lane;
            public Renderer stripRenderer;
            public Color lastColor;
        }

        private struct ChevronEntry
        {
            public Transform transform;
            public Renderer renderer;
            public Vector3 baseScale;
        }

        private struct CommArrowEntry
        {
            public GameObject root;
            public LineRenderer line;
            public Transform headTransform;
            public Renderer headRenderer;
        }

        private struct UniqueMessageKey : IEquatable<UniqueMessageKey>
        {
            public string sender;
            public string target;
            public NeighborMessageType type;

            public bool Equals(UniqueMessageKey other)
            {
                return type == other.type &&
                       string.Equals(sender, other.sender, StringComparison.Ordinal) &&
                       string.Equals(target, other.target, StringComparison.Ordinal);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = (int)type;
                    hash = (hash * 397) ^ (sender != null ? sender.GetHashCode() : 0);
                    hash = (hash * 397) ^ (target != null ? target.GetHashCode() : 0);
                    return hash;
                }
            }
        }

        private readonly List<StopBarEntry> _stopBars = new List<StopBarEntry>(24);
        private readonly List<QueueStripEntry> _queueStrips = new List<QueueStripEntry>(64);
        private readonly List<ChevronEntry> _oneWayChevrons = new List<ChevronEntry>(48);
        private readonly List<CommArrowEntry> _commArrows = new List<CommArrowEntry>(MaxCommArrowPool);
        private readonly List<NeighborMessage> _dedupedMessages = new List<NeighborMessage>(32);
        private readonly HashSet<UniqueMessageKey> _seenMessageKeys = new HashSet<UniqueMessageKey>();
        private readonly List<Mesh> _ownedMeshes = new List<Mesh>(64);

        private GameObject _overlayContainer;
        private GameObject _stopBarsRoot;
        private GameObject _queueStripsRoot;
        private GameObject _chevronsRoot;
        private GameObject _commArrowsRoot;

        private Material _unlitSharedMaterial;
        private Material _lineSharedMaterial;
        private Mesh _quadUnitMesh;
        private Mesh _chevronMesh;
        private Mesh _arrowHeadMesh;
        private MaterialPropertyBlock _mpb;

        private bool _isBuilt;
        private int _activeCommArrowCount;
        private bool _is2DHighlightActive;

        public int StopBarCount => _stopBars.Count;
        public int QueueStripCount => _queueStrips.Count;
        public int ChevronCount => _oneWayChevrons.Count;
        public int ActiveCommArrowCount => _activeCommArrowCount;
        public bool Is2DHighlightActive => _is2DHighlightActive;

        private void Awake()
        {
            EnsureMaterialsAndMeshes();
        }

        private void Start()
        {
            EnsureBuilt();
            RefreshVisuals(Time.unscaledTime);
        }

        private void LateUpdate()
        {
            if (!_isBuilt)
            {
                EnsureBuilt();
            }

            RefreshVisuals(Time.unscaledTime);
        }

        private void OnDestroy()
        {
            CleanupOwnedAssets();
        }

        public void Initialize(
            RoadGraph graph,
            TrafficControllerManager manager,
            CityCameraController camController)
        {
            roadGraph = graph != null ? graph : roadGraph;
            controllerManager = manager != null ? manager : controllerManager;
            cameraController = camController != null ? camController : cameraController;

            RebuildOverlay();
            RefreshVisuals(Time.unscaledTime);
        }

        public void EnsureBuilt()
        {
            if (_isBuilt)
            {
                return;
            }

            ResolveSceneReferences();
            if (roadGraph == null)
            {
                return;
            }

            RebuildOverlay();
        }

        public void RebuildOverlay()
        {
            ResolveSceneReferences();
            EnsureMaterialsAndMeshes();
            ClearExistingOverlayObjects();

            if (roadGraph == null)
            {
                return;
            }

            _overlayContainer = new GameObject("TacticalOverlayGenerated");
            _overlayContainer.transform.SetParent(transform, false);

            _stopBarsRoot = CreateSubContainer("StopLineSignalBars", _overlayContainer.transform);
            _queueStripsRoot = CreateSubContainer("QueueDensityStrips", _overlayContainer.transform);
            _chevronsRoot = CreateSubContainer("OneWayChevrons", _overlayContainer.transform);
            _commArrowsRoot = CreateSubContainer("InterJunctionCommArrows", _overlayContainer.transform);

            BuildStopLineSignalBars();
            BuildQueueDensityStrips();
            BuildOneWayChevrons();
            BuildCommArrowPool();

            _isBuilt = true;
        }

        public void RefreshVisuals(float unscaledTime)
        {
            if (!_isBuilt)
            {
                return;
            }

            bool is2D = cameraController != null && cameraController.Is2DMapMode;
            _is2DHighlightActive = is2D;

            UpdateStopLineBars();
            UpdateQueueDensityStrips(is2D);
            UpdateOneWayChevrons(is2D, unscaledTime);
            UpdateCommArrows(is2D, unscaledTime);
        }

        public Color GetQueueColorForLane(string laneId)
        {
            for (int i = 0; i < _queueStrips.Count; i++)
            {
                if (_queueStrips[i].lane != null &&
                    string.Equals(_queueStrips[i].lane.laneId, laneId, StringComparison.Ordinal))
                {
                    return _queueStrips[i].lastColor;
                }
            }

            return QueueLowColor;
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

            if (cameraController == null)
            {
                cameraController = UnityEngine.Object.FindAnyObjectByType<CityCameraController>();
            }
        }

        private void EnsureMaterialsAndMeshes()
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            if (_unlitSharedMaterial == null)
            {
                Shader unlitShader = Shader.Find("Unlit/Color");
                if (unlitShader == null)
                {
                    unlitShader = Shader.Find("Sprites/Default");
                }

                _unlitSharedMaterial = new Material(unlitShader)
                {
                    name = "TacticalOverlay_UnlitColor",
                    color = Color.white
                };
            }

            if (_lineSharedMaterial == null)
            {
                Shader spriteShader = Shader.Find("Sprites/Default");
                if (spriteShader == null)
                {
                    spriteShader = Shader.Find("Unlit/Color");
                }

                _lineSharedMaterial = new Material(spriteShader)
                {
                    name = "TacticalOverlay_LineMat",
                    color = Color.white
                };
            }

            if (_quadUnitMesh == null)
            {
                _quadUnitMesh = CreateUnitQuadXZ();
                _ownedMeshes.Add(_quadUnitMesh);
            }

            if (_chevronMesh == null)
            {
                _chevronMesh = CreateChevronMesh();
                _ownedMeshes.Add(_chevronMesh);
            }

            if (_arrowHeadMesh == null)
            {
                _arrowHeadMesh = CreateArrowHeadMesh();
                _ownedMeshes.Add(_arrowHeadMesh);
            }
        }

        private void BuildStopLineSignalBars()
        {
            _stopBars.Clear();
            if (roadGraph.intersections == null)
            {
                return;
            }

            for (int n = 0; n < roadGraph.intersections.Count; n++)
            {
                IntersectionNode node = roadGraph.intersections[n];
                if (node == null || !node.isSignalized || node.incomingLanes == null)
                {
                    continue;
                }

                for (int l = 0; l < node.incomingLanes.Count; l++)
                {
                    LaneSegment lane = node.incomingLanes[l];
                    if (lane == null || lane.TotalLength < 1.0f)
                    {
                        continue;
                    }

                    List<JunctionConnector> tracked = new List<JunctionConnector>(4);
                    node.GetConnectorsFrom(lane, tracked);
                    if (tracked.Count == 0)
                    {
                        continue;
                    }

                    Vector3 endPos = lane.EndPoint;
                    Vector3 endTan = lane.EndTangent;
                    endTan.y = 0f;
                    if (endTan.sqrMagnitude < 1e-6f)
                    {
                        endTan = Vector3.forward;
                    }
                    else
                    {
                        endTan.Normalize();
                    }

                    Vector3 barPos = endPos - endTan * 0.55f;
                    barPos.y = StopBarLayerY;

                    GameObject barObj = new GameObject($"StopBar_{node.nodeId}_{lane.laneId}");
                    barObj.transform.SetParent(_stopBarsRoot.transform, false);
                    barObj.transform.position = barPos;
                    barObj.transform.rotation = Quaternion.LookRotation(endTan, Vector3.up);
                    barObj.transform.localScale = new Vector3(Mathf.Max(2.2f, lane.laneWidth * 0.86f), 1.0f, 0.58f);

                    MeshFilter mf = barObj.AddComponent<MeshFilter>();
                    mf.sharedMesh = _quadUnitMesh;
                    MeshRenderer mr = barObj.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = _unlitSharedMaterial;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;

                    _stopBars.Add(new StopBarEntry
                    {
                        incomingLane = lane,
                        trackedConnectors = tracked,
                        barRenderer = mr,
                        lastAspect = SignalAspect.Red
                    });
                }
            }
        }

        private void BuildQueueDensityStrips()
        {
            _queueStrips.Clear();
            if (roadGraph.lanes == null)
            {
                return;
            }

            for (int i = 0; i < roadGraph.lanes.Count; i++)
            {
                LaneSegment lane = roadGraph.lanes[i];
                if (lane == null || lane.TotalLength < 2.0f)
                {
                    continue;
                }

                float stripWidth = lane.isRoundaboutArc
                    ? Mathf.Max(0.9f, lane.laneWidth * 0.34f)
                    : Mathf.Max(1.0f, lane.laneWidth * 0.36f);

                Mesh stripMesh = BuildLaneRibbonMesh(lane, stripWidth, TacticalQueueLayerY);
                if (stripMesh == null)
                {
                    continue;
                }

                _ownedMeshes.Add(stripMesh);

                GameObject stripObj = new GameObject($"QueueStrip_{lane.laneId}");
                stripObj.transform.SetParent(_queueStripsRoot.transform, false);

                MeshFilter mf = stripObj.AddComponent<MeshFilter>();
                mf.sharedMesh = stripMesh;
                MeshRenderer mr = stripObj.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _lineSharedMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                _queueStrips.Add(new QueueStripEntry
                {
                    lane = lane,
                    stripRenderer = mr,
                    lastColor = QueueLowColor
                });
            }
        }

        private void BuildOneWayChevrons()
        {
            _oneWayChevrons.Clear();
            if (roadGraph.corridors == null)
            {
                return;
            }

            for (int c = 0; c < roadGraph.corridors.Count; c++)
            {
                CorridorSegmentData corridor = roadGraph.corridors[c];
                if (corridor == null || !corridor.isOneWay || corridor.forwardLanes == null || corridor.forwardLanes.Count == 0)
                {
                    continue;
                }

                // Place chevrons along the corridor centerline by averaging or stepping along forward lane(s)
                LaneSegment refLane = corridor.forwardLanes[0];
                if (refLane == null || refLane.TotalLength < 8.0f)
                {
                    continue;
                }

                float length = refLane.TotalLength;
                bool isBengaluru = roadGraph.topologyMode == CityTopologyMode.BengaluruCBD;
                if (isBengaluru && length < 18.0f)
                {
                    continue;
                }

                int chevronCount = isBengaluru
                    ? Mathf.Clamp(Mathf.FloorToInt(length / 45.0f), 1, 4)
                    : Mathf.Clamp(Mathf.FloorToInt(length / 18.0f), 2, 7);
                float lateralOffsetToCenter = 0f;
                if (corridor.forwardLanes.Count == 2)
                {
                    lateralOffsetToCenter = corridor.laneWidth * 0.5f;
                }

                float scaleMult = isBengaluru ? 1.8f : 1.0f;
                Vector3 baseScale = corridor.forwardLanes.Count >= 2
                    ? new Vector3(2.6f * scaleMult, 1.0f, 2.8f * scaleMult)
                    : new Vector3(2.1f * scaleMult, 1.0f, 2.4f * scaleMult);

                for (int idx = 0; idx < chevronCount; idx++)
                {
                    float frac = (idx + 0.5f) / chevronCount;
                    float dist = Mathf.Lerp(6.0f, Mathf.Max(6.0f, length - 6.0f), frac);
                    refLane.SampleAtDistance(dist, out Vector3 pos, out Vector3 tan);
                    tan.y = 0f;
                    if (tan.sqrMagnitude < 1e-6f)
                    {
                        tan = Vector3.forward;
                    }
                    else
                    {
                        tan.Normalize();
                    }

                    Vector3 right = new Vector3(tan.z, 0f, -tan.x);
                    Vector3 chevronPos = pos + right * lateralOffsetToCenter;
                    chevronPos.y = TacticalQueueLayerY + 0.004f;

                    GameObject chevObj = new GameObject($"OneWayChevron_{corridor.corridorId}_{idx}");
                    chevObj.transform.SetParent(_chevronsRoot.transform, false);
                    chevObj.transform.position = chevronPos;
                    chevObj.transform.rotation = Quaternion.LookRotation(tan, Vector3.up);
                    chevObj.transform.localScale = baseScale;

                    MeshFilter mf = chevObj.AddComponent<MeshFilter>();
                    mf.sharedMesh = _chevronMesh;
                    MeshRenderer mr = chevObj.AddComponent<MeshRenderer>();
                    mr.sharedMaterial = _lineSharedMaterial;
                    mr.shadowCastingMode = ShadowCastingMode.Off;
                    mr.receiveShadows = false;

                    _oneWayChevrons.Add(new ChevronEntry
                    {
                        transform = chevObj.transform,
                        renderer = mr,
                        baseScale = baseScale
                    });
                }
            }
        }

        private void BuildCommArrowPool()
        {
            _commArrows.Clear();
            for (int i = 0; i < MaxCommArrowPool; i++)
            {
                GameObject root = new GameObject($"CommArrow_{i:D2}");
                root.transform.SetParent(_commArrowsRoot.transform, false);

                LineRenderer lr = root.AddComponent<LineRenderer>();
                lr.sharedMaterial = _lineSharedMaterial;
                lr.useWorldSpace = true;
                lr.positionCount = CommArcSegments + 1;
                lr.startWidth = 0.28f;
                lr.endWidth = 0.28f;
                lr.numCapVertices = 2;
                lr.shadowCastingMode = ShadowCastingMode.Off;
                lr.receiveShadows = false;

                GameObject headObj = new GameObject("ArrowHead");
                headObj.transform.SetParent(root.transform, false);
                headObj.transform.localScale = new Vector3(1.45f, 1.0f, 1.80f);

                MeshFilter mf = headObj.AddComponent<MeshFilter>();
                mf.sharedMesh = _arrowHeadMesh;
                MeshRenderer mr = headObj.AddComponent<MeshRenderer>();
                mr.sharedMaterial = _lineSharedMaterial;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;

                root.SetActive(false);

                _commArrows.Add(new CommArrowEntry
                {
                    root = root,
                    line = lr,
                    headTransform = headObj.transform,
                    headRenderer = mr
                });
            }
        }

        private void UpdateStopLineBars()
        {
            for (int i = 0; i < _stopBars.Count; i++)
            {
                StopBarEntry entry = _stopBars[i];
                if (entry.barRenderer == null)
                {
                    continue;
                }

                SignalAspect aspect = EvaluateConnectorsAspect(entry.trackedConnectors);
                entry.lastAspect = aspect;
                _stopBars[i] = entry;

                Color c = aspect switch
                {
                    SignalAspect.Green => SignalGreenColor,
                    SignalAspect.Amber => SignalAmberColor,
                    _ => SignalRedColor
                };

                _mpb.Clear();
                _mpb.SetColor(ColorPropertyId, c);
                entry.barRenderer.SetPropertyBlock(_mpb);
            }
        }

        private void UpdateQueueDensityStrips(bool is2D)
        {
            bool show = is2D || showQueueStripsIn3D;
            if (_queueStripsRoot != null && _queueStripsRoot.activeSelf != show)
            {
                _queueStripsRoot.SetActive(show);
            }

            for (int i = 0; i < _queueStrips.Count; i++)
            {
                QueueStripEntry entry = _queueStrips[i];
                if (entry.lane == null || entry.stripRenderer == null)
                {
                    continue;
                }

                float occ = entry.lane.GetOccupancy();
                int queueCount = entry.lane.GetQueueCount();

                Color targetColor;
                if (entry.lane.isBlockedByIncident)
                {
                    targetColor = new Color(1.0f, 0.08f, 0.08f, 0.92f);
                }
                else if (occ >= 0.55f || queueCount >= 4)
                {
                    targetColor = QueueHighColor;
                }
                else if (occ >= 0.22f || queueCount >= 1)
                {
                    float t = Mathf.Clamp01(Mathf.Max(occ / 0.55f, queueCount / 4.0f));
                    targetColor = Color.Lerp(QueueMediumColor, QueueHighColor, t * 0.5f);
                }
                else
                {
                    targetColor = QueueLowColor;
                }

                entry.lastColor = targetColor;
                _queueStrips[i] = entry;

                if (show)
                {
                    _mpb.Clear();
                    _mpb.SetColor(ColorPropertyId, targetColor);
                    entry.stripRenderer.SetPropertyBlock(_mpb);
                }
            }
        }

        private void UpdateOneWayChevrons(bool is2D, float unscaledTime)
        {
            if (_chevronsRoot != null && _chevronsRoot.activeSelf != is2D)
            {
                _chevronsRoot.SetActive(is2D);
            }

            if (!is2D)
            {
                return;
            }

            float pulse = 1.0f + 0.04f * Mathf.Sin(unscaledTime * 3.0f);
            for (int i = 0; i < _oneWayChevrons.Count; i++)
            {
                ChevronEntry entry = _oneWayChevrons[i];
                if (entry.transform != null)
                {
                    entry.transform.localScale = entry.baseScale * pulse;
                }

                if (entry.renderer != null)
                {
                    _mpb.Clear();
                    _mpb.SetColor(ColorPropertyId, Chevron2DColor);
                    entry.renderer.SetPropertyBlock(_mpb);
                }
            }
        }

        private void UpdateCommArrows(bool is2D, float unscaledTime)
        {
            bool networkActive = controllerManager != null && controllerManager.ActiveMode == ControlMode.NetworkedSmart;
            bool show = networkActive && (is2D || showCommArrowsIn3D);

            if (_commArrowsRoot != null && _commArrowsRoot.activeSelf != show)
            {
                _commArrowsRoot.SetActive(show);
            }

            if (!show || roadGraph == null)
            {
                _activeCommArrowCount = 0;
                for (int i = 0; i < _commArrows.Count; i++)
                {
                    if (_commArrows[i].root != null && _commArrows[i].root.activeSelf)
                    {
                        _commArrows[i].root.SetActive(false);
                    }
                }
                return;
            }

            _dedupedMessages.Clear();
            _seenMessageKeys.Clear();

            IReadOnlyList<NeighborMessage> rawMessages = controllerManager.ActiveMessages;
            if (rawMessages != null)
            {
                for (int i = 0; i < rawMessages.Count; i++)
                {
                    NeighborMessage msg = rawMessages[i];
                    if (string.IsNullOrEmpty(msg.senderNodeId) || string.IsNullOrEmpty(msg.targetNodeId))
                    {
                        continue;
                    }

                    UniqueMessageKey key = new UniqueMessageKey
                    {
                        sender = msg.senderNodeId,
                        target = msg.targetNodeId,
                        type = msg.messageType
                    };

                    if (_seenMessageKeys.Add(key))
                    {
                        _dedupedMessages.Add(msg);
                    }
                }
            }

            int activeCount = Mathf.Min(_dedupedMessages.Count, _commArrows.Count);
            int placedCount = 0;

            for (int i = 0; i < activeCount; i++)
            {
                NeighborMessage msg = _dedupedMessages[i];
                IntersectionNode fromNode = roadGraph.GetIntersection(msg.senderNodeId);
                IntersectionNode toNode = roadGraph.GetIntersection(msg.targetNodeId);
                if (fromNode == null || toNode == null)
                {
                    continue;
                }

                CommArrowEntry arrow = _commArrows[placedCount];
                placedCount++;

                if (!arrow.root.activeSelf)
                {
                    arrow.root.SetActive(true);
                }

                Vector3 start = fromNode.centerPosition;
                Vector3 end = toNode.centerPosition;
                Vector3 dir = end - start;
                dir.y = 0f;
                float dist = dir.magnitude;
                if (dist < 0.5f)
                {
                    arrow.root.SetActive(false);
                    placedCount--;
                    continue;
                }

                dir /= dist;
                Vector3 right = new Vector3(dir.z, 0f, -dir.x);

                float tierOffset = msg.messageType switch
                {
                    NeighborMessageType.PlatoonFeedForward => 0.0f,
                    NeighborMessageType.BackpressureReport => 2.8f,
                    NeighborMessageType.RoundaboutThrottle => 5.2f,
                    _ => 0.0f
                };

                float baseBow = Mathf.Clamp(dist * 0.10f, 4.0f, 9.0f);
                float bow = baseBow + tierOffset;

                float trim = Mathf.Min(7.5f, dist * 0.25f);
                Vector3 p0 = start + dir * trim;
                Vector3 p2 = end - dir * trim;
                Vector3 p1 = (p0 + p2) * 0.5f + right * bow;

                if (is2D)
                {
                    p0.y = CommArrowLayerY2D;
                    p1.y = CommArrowLayerY2D;
                    p2.y = CommArrowLayerY2D;
                }
                else
                {
                    p0.y = CommArrowLayerY;
                    p2.y = CommArrowLayerY;
                    p1.y = 7.4f + tierOffset * 0.7f;
                }

                Color commColor = GetColorForMessageType(msg.messageType);
                commColor.a = is2D ? 0.90f : 0.85f;

                int pointCount = CommArcSegments + 1;
                arrow.line.positionCount = pointCount;
                for (int s = 0; s < pointCount; s++)
                {
                    float u = (float)s / CommArcSegments;
                    float invU = 1.0f - u;
                    Vector3 arcPt = invU * invU * p0 + 2.0f * invU * u * p1 + u * u * p2;
                    arrow.line.SetPosition(s, arcPt);
                }

                float lineW = is2D ? 0.85f : 0.28f;
                arrow.line.startWidth = lineW;
                arrow.line.endWidth = lineW;
                arrow.line.startColor = commColor;
                arrow.line.endColor = commColor;

                float phase = Mathf.Repeat(unscaledTime * 0.95f + i * 0.19f, 1.0f);
                float invPhase = 1.0f - phase;
                Vector3 headPos = invPhase * invPhase * p0 + 2.0f * invPhase * phase * p1 + phase * phase * p2;
                Vector3 tangent = 2.0f * invPhase * (p1 - p0) + 2.0f * phase * (p2 - p1);
                if (tangent.sqrMagnitude > 1e-6f)
                {
                    tangent.Normalize();
                }
                else
                {
                    tangent = dir;
                }

                arrow.headTransform.position = headPos;
                arrow.headTransform.rotation = Quaternion.LookRotation(tangent, Vector3.up);
                float headScale = is2D ? 2.35f : 1.45f;
                arrow.headTransform.localScale = new Vector3(headScale, 1.0f, headScale * 1.2f);

                _mpb.Clear();
                _mpb.SetColor(ColorPropertyId, commColor);
                arrow.headRenderer.SetPropertyBlock(_mpb);
            }

            _activeCommArrowCount = placedCount;

            for (int i = placedCount; i < _commArrows.Count; i++)
            {
                if (_commArrows[i].root != null && _commArrows[i].root.activeSelf)
                {
                    _commArrows[i].root.SetActive(false);
                }
            }
        }

        private static Color GetColorForMessageType(NeighborMessageType msgType)
        {
            return msgType switch
            {
                NeighborMessageType.PlatoonFeedForward => PlatoonCommColor,
                NeighborMessageType.BackpressureReport => BackpressureCommColor,
                NeighborMessageType.RoundaboutThrottle => RoundaboutThrottleCommColor,
                _ => PlatoonCommColor
            };
        }

        private static SignalAspect EvaluateConnectorsAspect(List<JunctionConnector> connectors)
        {
            if (connectors == null || connectors.Count == 0)
            {
                return SignalAspect.Red;
            }

            bool anyAmber = false;
            for (int i = 0; i < connectors.Count; i++)
            {
                JunctionConnector c = connectors[i];
                if (c == null)
                {
                    continue;
                }

                SignalAspect aspect = c.EffectiveAspect;
                if (aspect == SignalAspect.Green)
                {
                    return SignalAspect.Green;
                }

                if (aspect == SignalAspect.Amber)
                {
                    anyAmber = true;
                }
            }

            return anyAmber ? SignalAspect.Amber : SignalAspect.Red;
        }

        private static GameObject CreateSubContainer(string objName, Transform parent)
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            return go;
        }

        private void ClearExistingOverlayObjects()
        {
            _stopBars.Clear();
            _queueStrips.Clear();
            _oneWayChevrons.Clear();
            _commArrows.Clear();
            _activeCommArrowCount = 0;
            _isBuilt = false;

            if (_overlayContainer != null)
            {
                DestroyObjectSafe(_overlayContainer);
                _overlayContainer = null;
            }

            // Also clean any leftover generated child from earlier runs
            Transform existing = transform.Find("TacticalOverlayGenerated");
            if (existing != null)
            {
                DestroyObjectSafe(existing.gameObject);
            }
        }

        private void CleanupOwnedAssets()
        {
            for (int i = 0; i < _ownedMeshes.Count; i++)
            {
                if (_ownedMeshes[i] != null)
                {
                    DestroyObjectSafe(_ownedMeshes[i]);
                }
            }

            _ownedMeshes.Clear();

            if (_unlitSharedMaterial != null)
            {
                DestroyObjectSafe(_unlitSharedMaterial);
                _unlitSharedMaterial = null;
            }

            if (_lineSharedMaterial != null)
            {
                DestroyObjectSafe(_lineSharedMaterial);
                _lineSharedMaterial = null;
            }
        }

        private static void DestroyObjectSafe(UnityEngine.Object obj)
        {
            if (obj == null)
            {
                return;
            }

            if (Application.isPlaying)
            {
                Destroy(obj);
            }
            else
            {
                DestroyImmediate(obj);
            }
        }

        private static Mesh BuildLaneRibbonMesh(LaneSegment lane, float width, float yHeight)
        {
            IReadOnlyList<Vector3> pts = lane.SampledPoints;
            if (pts == null || pts.Count < 2)
            {
                return null;
            }

            int count = pts.Count;
            Vector3[] verts = new Vector3[count * 2];
            int[] tris = new int[(count - 1) * 6];
            float halfW = width * 0.5f;

            for (int i = 0; i < count; i++)
            {
                Vector3 prev = i > 0 ? pts[i - 1] : pts[i];
                Vector3 next = i < count - 1 ? pts[i + 1] : pts[i];
                Vector3 tan = next - prev;
                tan.y = 0f;
                if (tan.sqrMagnitude < 1e-6f)
                {
                    tan = Vector3.forward;
                }
                else
                {
                    tan.Normalize();
                }

                Vector3 right = new Vector3(tan.z, 0f, -tan.x);
                Vector3 center = pts[i];
                center.y = yHeight;

                verts[i * 2] = center - right * halfW;
                verts[i * 2 + 1] = center + right * halfW;
            }

            for (int i = 0; i < count - 1; i++)
            {
                int v0 = i * 2;
                int v1 = v0 + 1;
                int v2 = v0 + 2;
                int v3 = v0 + 3;

                int triBase = i * 6;
                tris[triBase] = v0;
                tris[triBase + 1] = v2;
                tris[triBase + 2] = v1;

                tris[triBase + 3] = v1;
                tris[triBase + 4] = v2;
                tris[triBase + 5] = v3;
            }

            Mesh mesh = new Mesh
            {
                name = $"QueueRibbon_{lane.laneId}"
            };
            mesh.vertices = verts;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateUnitQuadXZ()
        {
            Mesh mesh = new Mesh { name = "TacticalUnitQuadXZ" };
            mesh.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, -0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
                new Vector3(0.5f, 0f, 0.5f)
            };
            mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateChevronMesh()
        {
            Mesh mesh = new Mesh { name = "TacticalChevronXZ" };
            mesh.vertices = new[]
            {
                new Vector3(0.0f, 0f, 0.50f),    // 0 outer tip
                new Vector3(-0.50f, 0f, -0.50f), // 1 left outer tail
                new Vector3(-0.26f, 0f, -0.50f), // 2 left inner tail
                new Vector3(0.0f, 0f, 0.02f),    // 3 inner tail notch
                new Vector3(0.26f, 0f, -0.50f),  // 4 right inner tail
                new Vector3(0.50f, 0f, -0.50f)   // 5 right outer tail
            };
            mesh.triangles = new[]
            {
                1, 0, 2,
                2, 0, 3,
                3, 0, 4,
                4, 0, 5
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateArrowHeadMesh()
        {
            Mesh mesh = new Mesh { name = "TacticalArrowHeadXZ" };
            mesh.vertices = new[]
            {
                new Vector3(0.0f, 0f, 0.55f),
                new Vector3(0.45f, 0f, -0.45f),
                new Vector3(0.0f, 0f, -0.18f),
                new Vector3(-0.45f, 0f, -0.45f)
            };
            mesh.triangles = new[]
            {
                0, 1, 2,
                0, 2, 3
            };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
