using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.CameraSystem;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using SmartCityTraffic.TrafficAI;
using SmartCityTraffic.UI;

namespace SmartCityTraffic.Editor
{
    [InitializeOnLoad]
    public static class SmartCitySceneRebuilder
    {
        public const string SceneAssetPath = MaterialAndPrefabFactory.ScenesFolder + "/SmartCity.unity";
        public const string MeshesAssetPath = MaterialAndPrefabFactory.ScenesFolder + "/SmartCity_Meshes.asset";
        private const string AutoRebuildVersionKey = "SmartCity_AutoRebuildVersion";
        private const string CurrentLayoutVersion = "v17_signs_building_paths_peak_hardening";

        static SmartCitySceneRebuilder()
        {
            EditorApplication.delayCall += TryAutoRebuildIfNeeded;
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.EnteredEditMode)
                {
                    EditorApplication.delayCall += TryAutoRebuildIfNeeded;
                }
            };
        }

        private static void TryAutoRebuildIfNeeded()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || Application.isBatchMode)
            {
                return;
            }

            if (EditorPrefs.GetString(AutoRebuildVersionKey, string.Empty) == CurrentLayoutVersion)
            {
                return;
            }

            EditorPrefs.SetString(AutoRebuildVersionKey, CurrentLayoutVersion);
            RebuildAll();
        }

        [MenuItem("SmartCity/Rebuild Scene")]
        public static void RebuildAll()
        {
            SmartCityAssetBundle assets = MaterialAndPrefabFactory.EnsureAllAssets();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            ConfigureLighting();

            // 1. RoadNetwork + JunctionPickers + SignalControllers
            GameObject roadNetworkGo = new GameObject("RoadNetwork");
            RoadGraph roadGraph = CityTopologyBuilder.BuildInto(roadNetworkGo.transform);
            AttachJunctionPickers(roadGraph);
            List<SignalController> signalControllers = JunctionPhaseBuilder.BuildAllSignalControllers(roadGraph);

            // 2. Procedural Streetscape (ground, asphalt, markings, curbs, sidewalks, props, buildings)
            GameObject streetscapeGo = new GameObject("Streetscape");
            ProceduralStreetscapeMeshBuilder.BuildStreetscape(streetscapeGo.transform, roadGraph, assets, MeshesAssetPath);

            // 3. Cantilevered Signal Hardware & Stop-Line Glow Bars (16 signalized approaches)
            GameObject signalHardwareGo = new GameObject("SignalHardware");
            BuildSignalHardware(signalHardwareGo.transform, roadGraph, signalControllers, assets);

            // 3b. Pedestrian Sidewalk Graph, Signalized Crosswalks & Kinematic Walkers
            GameObject pedestrianSystemGo = new GameObject("PedestrianSystem");
            BuildPedestrianSystem(pedestrianSystemGo, streetscapeGo.transform, roadGraph, signalControllers, assets);

            // 4. TrafficSystem (TrafficControllerManager, SimulationMetricsManager, TrafficSpawner)
            GameObject trafficSystemGo = new GameObject("TrafficSystem");
            GameObject activeVehiclesGo = new GameObject("ActiveVehicles");
            activeVehiclesGo.transform.SetParent(trafficSystemGo.transform, false);

            SimulationMetricsManager metricsManager = trafficSystemGo.AddComponent<SimulationMetricsManager>();
            TrafficControllerManager controllerManager = trafficSystemGo.AddComponent<TrafficControllerManager>();
            controllerManager.roadGraph = roadGraph;
            IntersectionNode rbNode = roadGraph.GetIntersection("RB_1");
            controllerManager.roundaboutRing = rbNode != null ? rbNode.roundaboutRing : null;
            controllerManager.signalControllers = new List<SignalController>(signalControllers);
            controllerManager.SetControlMode(ControlMode.NetworkedSmart);
            metricsManager.SetActiveControlMode(ControlMode.NetworkedSmart);

            TrafficSpawner spawner = trafficSystemGo.AddComponent<TrafficSpawner>();
            spawner.roadGraph = roadGraph;
            spawner.metricsManager = metricsManager;
            spawner.vehicleContainer = activeVehiclesGo.transform;
            spawner.compactCarPrefab = assets.compactCarPrefab;
            spawner.sedanPrefab = assets.sedanPrefab;
            spawner.vanBusPrefab = assets.vanBusPrefab;
            spawner.spawnRatePerMinute = 50.0f;
            spawner.rushHourActive = false;
            spawner.maxActiveVehicles = 92;
            spawner.randomSeed = 42;

            // 5. Main Camera & CityCameraController
            GameObject camGo = new GameObject("MainCamera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = CityCameraController.DefaultPerspectiveFov;
            cam.nearClipPlane = 0.3f;
            cam.farClipPlane = 600.0f;
            cam.allowHDR = false;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.55f, 0.68f, 0.80f, 1.0f);
            camGo.AddComponent<AudioListener>();

            CityCameraController cameraController = camGo.AddComponent<CityCameraController>();
            cameraController.targetCamera = cam;
            cameraController.roadGraph = roadGraph;
            cameraController.ApplyCameraTransformImmediate();

            // 6. Tactical Map Overlay (builds dynamic overlay meshes cleanly on Start)
            GameObject overlayGo = new GameObject("TacticalMapOverlay");
            TacticalMapOverlay tacticalOverlay = overlayGo.AddComponent<TacticalMapOverlay>();
            tacticalOverlay.roadGraph = roadGraph;
            tacticalOverlay.controllerManager = controllerManager;
            tacticalOverlay.cameraController = cameraController;

            // 7. EventSystem (Legacy Input Manager)
            new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));

            // 8. DashboardCanvas + UI
            GameObject canvasGo = new GameObject("DashboardCanvas",
                typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            Canvas canvas = canvasGo.GetComponent<Canvas>();

            JunctionInspectorPanel inspectorPanel = canvasGo.AddComponent<JunctionInspectorPanel>();
            inspectorPanel.roadGraph = roadGraph;
            inspectorPanel.controllerManager = controllerManager;

            DashboardUIController dashboard = canvasGo.AddComponent<DashboardUIController>();
            dashboard.roadGraph = roadGraph;
            dashboard.controllerManager = controllerManager;
            dashboard.trafficSpawner = spawner;
            dashboard.metricsManager = metricsManager;
            dashboard.cameraController = cameraController;
            dashboard.tacticalOverlay = tacticalOverlay;
            dashboard.inspectorPanel = inspectorPanel;
            dashboard.BuildUI(canvas);

            // 9. Save Scene & Register in EditorBuildSettings
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, SceneAssetPath);
            RegisterSceneInBuildSettings(SceneAssetPath);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
        }

        private static void ConfigureLighting()
        {
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.64f, 0.76f, 0.92f, 1.0f);
            RenderSettings.ambientEquatorColor = new Color(0.50f, 0.54f, 0.58f, 1.0f);
            RenderSettings.ambientGroundColor = new Color(0.26f, 0.29f, 0.27f, 1.0f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = new Color(0.76f, 0.84f, 0.92f, 1.0f);
            RenderSettings.fogStartDistance = 175f;
            RenderSettings.fogEndDistance = 460f;

            GameObject lightGo = new GameObject("DirectionalLight");
            lightGo.transform.position = new Vector3(0f, 80f, 0f);
            lightGo.transform.rotation = Quaternion.Euler(48f, -34f, 0f);

            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.97f, 0.90f, 1.0f);
            light.intensity = 1.25f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.68f;
            light.shadowBias = 0.04f;
            light.shadowNormalBias = 0.35f;
        }

        private static void AttachJunctionPickers(RoadGraph graph)
        {
            if (graph == null || graph.intersections == null)
            {
                return;
            }

            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null)
                {
                    continue;
                }

                GameObject pickerGo = new GameObject("JunctionPickerCollider");
                pickerGo.transform.SetParent(node.transform, false);
                pickerGo.transform.localPosition = Vector3.zero;

                BoxCollider col = pickerGo.AddComponent<BoxCollider>();
                col.isTrigger = true;
                col.center = new Vector3(0f, 0.8f, 0f);
                float span = node.clearanceRadius * 1.9f;
                col.size = new Vector3(span, 1.6f, span);

                JunctionPicker picker = pickerGo.AddComponent<JunctionPicker>();
                picker.Configure(node.nodeId, node);
            }
        }

        private static void BuildSignalHardware(
            Transform parent,
            RoadGraph graph,
            List<SignalController> controllers,
            SmartCityAssetBundle assets)
        {
            if (graph == null || graph.intersections == null || assets.signalGantryPrefab == null)
            {
                return;
            }

            Dictionary<string, SignalController> controllerByNodeId = new Dictionary<string, SignalController>(StringComparer.Ordinal);
            if (controllers != null)
            {
                for (int i = 0; i < controllers.Count; i++)
                {
                    SignalController sc = controllers[i];
                    if (sc != null && sc.intersectionNode != null && !string.IsNullOrEmpty(sc.intersectionNode.nodeId))
                    {
                        controllerByNodeId[sc.intersectionNode.nodeId] = sc;
                    }
                }
            }

            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null || !node.isSignalized || node.incomingLanes == null)
                {
                    continue;
                }

                controllerByNodeId.TryGetValue(node.nodeId, out SignalController signalController);

                // Group incoming lanes by corridorId -> 1 cantilevered signal pole per incoming approach
                List<string> approachOrder = new List<string>(4);
                Dictionary<string, List<LaneSegment>> lanesByCorridor = new Dictionary<string, List<LaneSegment>>(StringComparer.Ordinal);

                for (int l = 0; l < node.incomingLanes.Count; l++)
                {
                    LaneSegment lane = node.incomingLanes[l];
                    if (lane == null)
                    {
                        continue;
                    }

                    string key = !string.IsNullOrEmpty(lane.corridorId) ? lane.corridorId : lane.laneId;
                    if (!lanesByCorridor.TryGetValue(key, out List<LaneSegment> group))
                    {
                        group = new List<LaneSegment>(2);
                        lanesByCorridor[key] = group;
                        approachOrder.Add(key);
                    }

                    group.Add(lane);
                }

                for (int a = 0; a < approachOrder.Count; a++)
                {
                    string corridorKey = approachOrder[a];
                    List<LaneSegment> approachLanes = lanesByCorridor[corridorKey];
                    approachLanes.Sort((x, y) => x.laneIndex.CompareTo(y.laneIndex));

                    // Indian LHT: mount signal gantry on the LEFT sidewalk beside the leftmost curb lane
                    LaneSegment outerLeftLane = approachLanes[0].isOneWay ? approachLanes[0] : approachLanes[approachLanes.Count - 1];
                    Vector3 endPos = outerLeftLane.EndPoint;
                    Vector3 endTan = outerLeftLane.EndTangent;
                    endTan.y = 0f;
                    endTan = endTan.sqrMagnitude > 1e-6f ? endTan.normalized : Vector3.forward;
                    Vector3 right = new Vector3(endTan.z, 0f, -endTan.x);

                    float poleLateralOffset = outerLeftLane.laneWidth * 0.5f +
                                              ProceduralStreetscapeMeshBuilder.CurbWidth + 0.65f;
                    Vector3 polePos = endPos - endTan * 1.15f - right * poleLateralOffset;
                    polePos.y = ProceduralStreetscapeMeshBuilder.SidewalkHeight;

                    GameObject gantryGo = PrefabUtility.InstantiatePrefab(assets.signalGantryPrefab, parent) as GameObject;
                    if (gantryGo == null)
                    {
                        gantryGo = UnityEngine.Object.Instantiate(assets.signalGantryPrefab, parent);
                    }

                    gantryGo.name = $"SignalGantry_{node.nodeId}_{corridorKey}";
                    gantryGo.transform.position = polePos;
                    gantryGo.transform.rotation = Quaternion.LookRotation(endTan, Vector3.up);

                    // Mirror cantilever arm to +X so it reaches rightward from the left sidewalk over the lanes
                    Transform arm = gantryGo.transform.Find("CantileverArm");
                    if (arm != null)
                    {
                        Transform armBeam = arm.Find("ArmBeam");
                        Transform signalHead = arm.Find("SignalHead");
                        Transform overheadBeacon = arm.Find("OverheadBeacon");

                        if (approachLanes.Count >= 2)
                        {
                            if (armBeam != null)
                            {
                                Vector3 beamPos = armBeam.localPosition;
                                beamPos.x = 3.35f;
                                armBeam.localPosition = beamPos;

                                Vector3 beamScale = armBeam.localScale;
                                beamScale.x = 6.9f;
                                armBeam.localScale = beamScale;
                            }

                            if (signalHead != null)
                            {
                                Vector3 headPos = signalHead.localPosition;
                                headPos.x = 4.6f;
                                signalHead.localPosition = headPos;
                            }

                            if (overheadBeacon != null)
                            {
                                Vector3 beaconPos = overheadBeacon.localPosition;
                                beaconPos.x = 4.6f;
                                overheadBeacon.localPosition = beaconPos;
                            }
                        }
                        else
                        {
                            if (armBeam != null)
                            {
                                Vector3 beamPos = armBeam.localPosition;
                                beamPos.x = Mathf.Abs(beamPos.x);
                                armBeam.localPosition = beamPos;
                            }

                            if (signalHead != null)
                            {
                                Vector3 headPos = signalHead.localPosition;
                                headPos.x = Mathf.Abs(headPos.x);
                                signalHead.localPosition = headPos;
                            }

                            if (overheadBeacon != null)
                            {
                                Vector3 beaconPos = overheadBeacon.localPosition;
                                beaconPos.x = Mathf.Abs(beaconPos.x);
                                overheadBeacon.localPosition = beaconPos;
                            }
                        }
                    }

                    // Create ground-level stop-line signal glow bar spanning all incoming lanes of this approach
                    Vector3 avgEnd = Vector3.zero;
                    float totalLaneW = 0f;
                    for (int l = 0; l < approachLanes.Count; l++)
                    {
                        avgEnd += approachLanes[l].EndPoint;
                        totalLaneW += approachLanes[l].laneWidth;
                    }
                    avgEnd /= approachLanes.Count;

                    Vector3 barPos = avgEnd - endTan * 0.55f;
                    barPos.y = 0.025f;

                    GameObject glowBarGo = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    glowBarGo.name = "StopLineGlowBar";
                    glowBarGo.transform.SetParent(gantryGo.transform, false);
                    glowBarGo.transform.position = barPos;
                    glowBarGo.transform.rotation = Quaternion.LookRotation(endTan, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
                    glowBarGo.transform.localScale = new Vector3(Mathf.Max(2.6f, totalLaneW - 0.45f), 0.50f, 1f);
                    MaterialAndPrefabFactory.StripCollider(glowBarGo);

                    Renderer barRenderer = glowBarGo.GetComponent<Renderer>();
                    barRenderer.sharedMaterial = assets.stopLineBar;
                    barRenderer.shadowCastingMode = ShadowCastingMode.Off;
                    barRenderer.receiveShadows = false;

                    SignalHardwareVisuals hw = gantryGo.GetComponent<SignalHardwareVisuals>();
                    if (hw != null)
                    {
                        hw.signalController = signalController;
                        hw.controlledLane = approachLanes[0];
                        hw.controlledLanes = new List<LaneSegment>(approachLanes);
                        hw.stopLineGlowBarRenderer = barRenderer;
                        hw.trackedConnectors.Clear();
                        hw.ResolveTrackedConnectors();
                        hw.RefreshFromLinkedState(forceUpdate: true);
                    }
                }
            }
        }

        private struct ArmPedEndpoint
        {
            public string corridorId;
            public int leftNodeId;
            public int rightNodeId;
            public Vector3 leftPos;
            public Vector3 rightPos;
            public Vector3 outwardDir;
            public float angle;
        }

        private static void BuildPedestrianSystem(
            GameObject pedestrianSystemGo,
            Transform streetscapeRoot,
            RoadGraph graph,
            List<SignalController> controllers,
            SmartCityAssetBundle assets)
        {
            PedestrianNetwork pedNet = pedestrianSystemGo.AddComponent<PedestrianNetwork>();
            GameObject crosswalksParent = new GameObject("PedestrianCrosswalks");
            crosswalksParent.transform.SetParent(pedestrianSystemGo.transform, false);

            Dictionary<string, SignalController> controllerByNodeId = new Dictionary<string, SignalController>(StringComparer.Ordinal);
            if (controllers != null)
            {
                for (int i = 0; i < controllers.Count; i++)
                {
                    SignalController sc = controllers[i];
                    if (sc != null && sc.intersectionNode != null && !string.IsNullOrEmpty(sc.intersectionNode.nodeId))
                    {
                        controllerByNodeId[sc.intersectionNode.nodeId] = sc;
                    }
                }
            }

            float sidewalkY = ProceduralStreetscapeMeshBuilder.SidewalkHeight;
            Dictionary<string, List<ArmPedEndpoint>> endpointsByNodeId = new Dictionary<string, List<ArmPedEndpoint>>(StringComparer.Ordinal);

            // 1. Build left & right sidewalk waypoint chains along every road corridor
            if (graph != null && graph.corridors != null)
            {
                for (int c = 0; c < graph.corridors.Count; c++)
                {
                    CorridorSegmentData cor = graph.corridors[c];
                    if (cor == null)
                    {
                        continue;
                    }

                    Vector3[] pts = (cor.trimmedCenterlinePoints != null && cor.trimmedCenterlinePoints.Length >= 2)
                        ? cor.trimmedCenterlinePoints
                        : cor.controlPoints;
                    if (pts == null || pts.Length < 2)
                    {
                        continue;
                    }

                    float sidewalkOffset = cor.roadWidth * 0.5f + ProceduralStreetscapeMeshBuilder.CurbWidth + ProceduralStreetscapeMeshBuilder.SidewalkWidth * 0.5f;
                    List<Vector3> sampled = SamplePolylineAtInterval(pts, 4.5f);
                    if (sampled.Count < 2)
                    {
                        continue;
                    }

                    int[] leftIds = new int[sampled.Count];
                    int[] rightIds = new int[sampled.Count];

                    for (int i = 0; i < sampled.Count; i++)
                    {
                        Vector3 tan;
                        if (i == 0)
                        {
                            tan = sampled[1] - sampled[0];
                        }
                        else if (i == sampled.Count - 1)
                        {
                            tan = sampled[i] - sampled[i - 1];
                        }
                        else
                        {
                            tan = sampled[i + 1] - sampled[i - 1];
                        }

                        tan.y = 0f;
                        tan = tan.sqrMagnitude > 1e-6f ? tan.normalized : Vector3.forward;
                        Vector3 right = new Vector3(tan.z, 0f, -tan.x);

                        Vector3 leftPos = sampled[i] - right * sidewalkOffset;
                        leftPos.y = sidewalkY;
                        Vector3 rightPos = sampled[i] + right * sidewalkOffset;
                        rightPos.y = sidewalkY;

                        leftIds[i] = pedNet.AddNode(leftPos, false);
                        rightIds[i] = pedNet.AddNode(rightPos, false);

                        if (i > 0)
                        {
                            pedNet.AddEdge(leftIds[i - 1], leftIds[i], false);
                            pedNet.AddEdge(rightIds[i - 1], rightIds[i], false);
                        }
                    }

                    // Register corridor endpoints at fromNodeId and toNodeId (if they are intersections)
                    RegisterEndpointForNode(graph, endpointsByNodeId, cor.fromNodeId, cor.corridorId,
                        leftIds[0], rightIds[0], pedNet.nodes[leftIds[0]].position, pedNet.nodes[rightIds[0]].position,
                        sampled[0], sampled[1]);

                    int last = sampled.Count - 1;
                    // Looking outward from toNodeId back along the corridor flips left/right
                    RegisterEndpointForNode(graph, endpointsByNodeId, cor.toNodeId, cor.corridorId,
                        rightIds[last], leftIds[last], pedNet.nodes[rightIds[last]].position, pedNet.nodes[leftIds[last]].position,
                        sampled[last], sampled[last - 1]);
                }
            }

            // 2. Build signalized crosswalks & sidewalk corner returns at every intersection
            foreach (KeyValuePair<string, List<ArmPedEndpoint>> kvp in endpointsByNodeId)
            {
                IntersectionNode node = graph.GetIntersection(kvp.Key);
                if (node == null)
                {
                    continue;
                }

                List<ArmPedEndpoint> arms = kvp.Value;
                if (arms.Count == 0)
                {
                    continue;
                }

                controllerByNodeId.TryGetValue(node.nodeId, out SignalController signalController);
                Vector3 nodeCenter = node.transform.position;

                // Sort arms clockwise around the intersection (by angle in XZ plane)
                arms.Sort((a, b) => a.angle.CompareTo(b.angle));

                for (int i = 0; i < arms.Count; i++)
                {
                    ArmPedEndpoint arm = arms[i];

                    // Create Crosswalk spanning this arm (leftPos <-> rightPos)
                    GameObject cwGo = new GameObject($"Crosswalk_{node.nodeId}_{arm.corridorId}");
                    cwGo.transform.SetParent(crosswalksParent.transform, false);
                    Vector3 mid = (arm.leftPos + arm.rightPos) * 0.5f;
                    mid.y = 0.02f;
                    cwGo.transform.position = mid;

                    PedestrianCrosswalk cw = cwGo.AddComponent<PedestrianCrosswalk>();
                    cw.crosswalkId = $"{node.nodeId}_{arm.corridorId}";
                    cw.intersectionNode = node;
                    cw.signalController = signalController;
                    cw.corridorId = arm.corridorId;
                    cw.isSignalized = node.isSignalized && signalController != null;
                    cw.curbPointA = arm.leftPos;
                    cw.curbPointB = arm.rightPos;
                    cw.center = mid;
                    cw.crossingLength = Vector3.Distance(
                        new Vector3(arm.leftPos.x, 0f, arm.leftPos.z),
                        new Vector3(arm.rightPos.x, 0f, arm.rightPos.z));
                    cw.crosswalkWidth = 2.4f;

                    // Spawn two curb-side Green/Red pedestrian signal posts + glowing curb bars on EVERY crosswalk
                    if (assets.pedestrianSignalPostPrefab != null)
                    {
                        Vector3 acrossDir = arm.rightPos - arm.leftPos;
                        acrossDir.y = 0f;
                        acrossDir = acrossDir.sqrMagnitude > 1e-6f ? acrossDir.normalized : Vector3.right;

                        SpawnPedestrianSignalPost(assets.pedestrianSignalPostPrefab, cwGo.transform,
                            "PedSignalPost_A", arm.leftPos - acrossDir * 0.55f, acrossDir,
                            out cw.walkLensA, out cw.dontWalkLensA, out cw.beaconA);

                        SpawnPedestrianSignalPost(assets.pedestrianSignalPostPrefab, cwGo.transform,
                            "PedSignalPost_B", arm.rightPos + acrossDir * 0.55f, -acrossDir,
                            out cw.walkLensB, out cw.dontWalkLensB, out cw.beaconB);

                        cw.curbBarA = CreatePedestrianCurbBar(cwGo.transform, "PedCurbBar_A",
                            arm.leftPos - acrossDir * 0.08f, acrossDir, assets.signalLens);
                        cw.curbBarB = CreatePedestrianCurbBar(cwGo.transform, "PedCurbBar_B",
                            arm.rightPos + acrossDir * 0.08f, -acrossDir, assets.signalLens);
                    }

                    int cwIndex = pedNet.crosswalks.Count;
                    pedNet.crosswalks.Add(cw);
                    pedNet.AddEdge(arm.leftNodeId, arm.rightNodeId, isCrosswalk: true, crosswalkIndex: cwIndex);
                    cw.UpdateSignalState(forceVisuals: true);

                    // Connect corner sidewalk from this arm's left sidewalk to the next clockwise arm's right sidewalk
                    if (arms.Count >= 2)
                    {
                        ArmPedEndpoint nextArm = arms[(i + 1) % arms.Count];
                        Vector3 p1 = arm.leftPos;
                        Vector3 p2 = nextArm.rightPos;
                        float cornerDist = Vector3.Distance(new Vector3(p1.x, 0f, p1.z), new Vector3(p2.x, 0f, p2.z));

                        if (node.intersectionType == IntersectionType.Roundabout)
                        {
                            // Multi-segment circular arc hugging the exact outer roundabout sidewalk centerline (zero road cutting!)
                            Vector3 d1 = p1 - nodeCenter; d1.y = 0f;
                            Vector3 d2 = p2 - nodeCenter; d2.y = 0f;
                            float a1 = Mathf.Atan2(d1.x, d1.z);
                            float a2 = Mathf.Atan2(d2.x, d2.z);
                            float deltaA = a2 - a1;
                            while (deltaA <= 0f) deltaA += Mathf.PI * 2f;
                            while (deltaA > Mathf.PI * 2f) deltaA -= Mathf.PI * 2f;

                            float ringSidewalkR = CityTopologyBuilder.RoundaboutOuterApronRadius +
                                                  ProceduralStreetscapeMeshBuilder.CurbWidth +
                                                  ProceduralStreetscapeMeshBuilder.SidewalkWidth * 0.5f;
                            float r1 = Mathf.Max(d1.magnitude, ringSidewalkR);
                            float r2 = Mathf.Max(d2.magnitude, ringSidewalkR);

                            int steps = Mathf.Max(5, Mathf.CeilToInt((deltaA * Mathf.Rad2Deg) / 9.0f));
                            int prevId = arm.leftNodeId;
                            for (int st = 1; st < steps; st++)
                            {
                                float t = st / (float)steps;
                                float ang = a1 + deltaA * t;
                                float endBlend = Mathf.Sin(t * Mathf.PI);
                                float rad = Mathf.Lerp(Mathf.Lerp(r1, r2, t), ringSidewalkR, endBlend);
                                rad = Mathf.Max(rad, ringSidewalkR);
                                Vector3 arcPos = new Vector3(
                                    nodeCenter.x + Mathf.Sin(ang) * rad,
                                    sidewalkY,
                                    nodeCenter.z + Mathf.Cos(ang) * rad);
                                int arcId = pedNet.AddNode(arcPos, false);
                                pedNet.AddEdge(prevId, arcId, false);
                                prevId = arcId;
                            }
                            pedNet.AddEdge(prevId, nextArm.rightNodeId, false);
                        }
                        else if (cornerDist > 3.2f)
                        {
                            // Smooth 4-segment quadratic Bezier corner arc hugging the outer sidewalk pavers
                            Vector3 dir1 = p1 - nodeCenter; dir1.y = 0f;
                            Vector3 dir2 = p2 - nodeCenter; dir2.y = 0f;
                            float avgR = (dir1.magnitude + dir2.magnitude) * 0.5f;
                            Vector3 bisector = dir1.normalized + dir2.normalized;
                            if (bisector.sqrMagnitude > 1e-4f)
                            {
                                Vector3 ctrlPos = nodeCenter + bisector.normalized * (avgR * 1.18f);
                                ctrlPos.y = sidewalkY;
                                const int cornerSteps = 4;
                                int prevId = arm.leftNodeId;
                                for (int st = 1; st < cornerSteps; st++)
                                {
                                    float t = st / (float)cornerSteps;
                                    float u = 1f - t;
                                    Vector3 qPos = u * u * p1 + 2f * u * t * ctrlPos + t * t * p2;
                                    qPos.y = sidewalkY;
                                    int qId = pedNet.AddNode(qPos, false);
                                    pedNet.AddEdge(prevId, qId, false);
                                    prevId = qId;
                                }
                                pedNet.AddEdge(prevId, nextArm.rightNodeId, false);
                            }
                            else
                            {
                                pedNet.AddEdge(arm.leftNodeId, nextArm.rightNodeId, false);
                            }
                        }
                        else
                        {
                            pedNet.AddEdge(arm.leftNodeId, nextArm.rightNodeId, false);
                        }
                    }
                }
            }

            // 3. Connect urban POIs & Building Doorways with subtle muted brown footpaths
            Transform urbanBuildings = streetscapeRoot != null ? streetscapeRoot.Find("UrbanBuildings") : null;
            if (urbanBuildings != null)
            {
                GameObject footpathsParent = new GameObject("BuildingFootpaths");
                footpathsParent.transform.SetParent(pedestrianSystemGo.transform, false);
                Material pathMat = assets.buildingFootpath != null ? assets.buildingFootpath : assets.sidewalk;

                string[] poiContainers = { "ParksAndPlazas", "RetailShopsAndCafes", "TowersAndOffices", "SportsGrounds" };
                for (int c = 0; c < poiContainers.Length; c++)
                {
                    Transform container = urbanBuildings.Find(poiContainers[c]);
                    if (container == null)
                    {
                        continue;
                    }

                    bool isEnterableBuilding = poiContainers[c] == "RetailShopsAndCafes" || poiContainers[c] == "TowersAndOffices";
                    bool isOpenGround = poiContainers[c] == "ParksAndPlazas" || poiContainers[c] == "SportsGrounds";

                    for (int i = 0; i < container.childCount; i++)
                    {
                        Transform poi = container.GetChild(i);
                        Vector3 poiWorld = poi.position;
                        poiWorld.y = sidewalkY;

                        int nearestSidewalkId = FindNearestRoadSafeSidewalkNode(pedNet, graph, poiWorld, 44.0f);
                        if (nearestSidewalkId < 0)
                        {
                            continue;
                        }

                        Vector3 swPos = pedNet.nodes[nearestSidewalkId].position;
                        Vector3 towardSw = swPos - poiWorld;
                        towardSw.y = 0f;
                        float dist = towardSw.magnitude;
                        Vector3 outwardDir = dist > 1e-4f ? towardSw / dist : Vector3.forward;

                        float standOff;
                        if (isEnterableBuilding)
                        {
                            Bounds b = new Bounds(poiWorld, Vector3.one * 4f);
                            Renderer[] rends = poi.GetComponentsInChildren<Renderer>();
                            if (rends != null && rends.Length > 0)
                            {
                                b = rends[0].bounds;
                                for (int r = 1; r < rends.Length; r++)
                                {
                                    if (rends[r] != null) b.Encapsulate(rends[r].bounds);
                                }
                            }
                            float halfExtentAlong = Mathf.Abs(outwardDir.x) * b.extents.x + Mathf.Abs(outwardDir.z) * b.extents.z;
                            standOff = Mathf.Clamp(halfExtentAlong + 0.35f, 2.0f, Mathf.Max(2.0f, dist - 0.8f));
                        }
                        else
                        {
                            standOff = isOpenGround ? Mathf.Min(dist * 0.25f, 3.0f) : Mathf.Min(dist * 0.62f, 5.5f);
                        }

                        Vector3 entrancePos = dist > 0.5f
                            ? poiWorld + outwardDir * standOff
                            : poiWorld;
                        entrancePos.y = isEnterableBuilding ? 0.05f : sidewalkY;

                        if (SegmentCrossesAnyRoad(graph, entrancePos, swPos))
                        {
                            continue;
                        }

                        float pathLen = Vector3.Distance(
                            new Vector3(swPos.x, 0f, swPos.z),
                            new Vector3(entrancePos.x, 0f, entrancePos.z));
                        if (pathLen >= 1.2f && pathMat != null)
                        {
                            Vector3 mid = (swPos + entrancePos) * 0.5f;
                            mid.y = 0.032f;
                            GameObject pathStrip = GameObject.CreatePrimitive(PrimitiveType.Cube);
                            pathStrip.name = $"Footpath_{poi.name}";
                            pathStrip.transform.SetParent(footpathsParent.transform, false);
                            pathStrip.transform.position = mid;
                            pathStrip.transform.rotation = Quaternion.LookRotation(outwardDir, Vector3.up);
                            pathStrip.transform.localScale = new Vector3(1.35f, 0.025f, pathLen + 0.35f);
                            MaterialAndPrefabFactory.StripCollider(pathStrip);
                            Renderer pr = pathStrip.GetComponent<Renderer>();
                            pr.sharedMaterial = pathMat;
                            pr.shadowCastingMode = ShadowCastingMode.Off;
                            pr.receiveShadows = true;
                        }

                        if (isEnterableBuilding && assets.buildingTrim != null)
                        {
                            GameObject door = GameObject.CreatePrimitive(PrimitiveType.Cube);
                            door.name = $"Doorway_{poi.name}";
                            door.transform.SetParent(footpathsParent.transform, false);
                            door.transform.position = new Vector3(entrancePos.x, 1.05f, entrancePos.z) - outwardDir * 0.25f;
                            door.transform.rotation = Quaternion.LookRotation(outwardDir, Vector3.up);
                            door.transform.localScale = new Vector3(1.30f, 2.10f, 0.22f);
                            MaterialAndPrefabFactory.StripCollider(door);
                            Renderer dr = door.GetComponent<Renderer>();
                            dr.sharedMaterial = assets.buildingTrim;
                            dr.shadowCastingMode = ShadowCastingMode.Off;
                        }

                        int poiNodeId = pedNet.AddNode(
                            entrancePos,
                            isPoi: true,
                            poiLabel: poi.name,
                            isBuildingDoorway: isEnterableBuilding,
                            doorwayOutwardDir: outwardDir);
                        pedNet.AddEdge(poiNodeId, nearestSidewalkId, false);
                    }
                }
            }

            pedNet.BuildEdgeLookup();

            // 4. Attach PedestrianManager
            GameObject activePedsGo = new GameObject("ActivePedestrians");
            activePedsGo.transform.SetParent(pedestrianSystemGo.transform, false);

            PedestrianManager pedManager = pedestrianSystemGo.AddComponent<PedestrianManager>();
            pedManager.pedestrianNetwork = pedNet;
            pedManager.pedestrianPrefab = assets.pedestrianPrefab;
            pedManager.pedestrianContainer = activePedsGo.transform;
            pedManager.initialPedestrianCount = 56;
            pedManager.randomSeed = 108;
        }


        private static int FindNearestRoadSafeSidewalkNode(
            PedestrianNetwork pedNet,
            RoadGraph graph,
            Vector3 worldPos,
            float maxDist)
        {
            int bestId = -1;
            float bestDistSq = maxDist * maxDist;

            for (int i = 0; i < pedNet.nodes.Count; i++)
            {
                PedestrianNode n = pedNet.nodes[i];
                if (n.isPoi)
                {
                    continue;
                }

                float dx = n.position.x - worldPos.x;
                float dz = n.position.z - worldPos.z;
                float dSq = dx * dx + dz * dz;
                if (dSq >= bestDistSq)
                {
                    continue;
                }

                if (SegmentCrossesAnyRoad(graph, worldPos, n.position))
                {
                    continue;
                }

                bestDistSq = dSq;
                bestId = i;
            }

            return bestId;
        }

        private static bool SegmentCrossesAnyRoad(RoadGraph graph, Vector3 a, Vector3 b)
        {
            if (graph == null)
            {
                return false;
            }

            Vector2 a2 = new Vector2(a.x, a.z);
            Vector2 b2 = new Vector2(b.x, b.z);
            float segLen = Vector2.Distance(a2, b2);
            int samples = Mathf.Max(4, Mathf.CeilToInt(segLen / 1.5f));

            // Check roundabout apron
            IntersectionNode rb = graph.GetIntersection("RB_1");
            Vector2 rbCenter = rb != null ? new Vector2(rb.transform.position.x, rb.transform.position.z) : Vector2.zero;
            float rbBlockR = CityTopologyBuilder.RoundaboutOuterApronRadius + 0.15f;
            float rbBlockRSq = rbBlockR * rbBlockR;

            for (int s = 1; s < samples; s++)
            {
                float t = s / (float)samples;
                Vector2 p = Vector2.Lerp(a2, b2, t);

                if (rb != null && (p - rbCenter).sqrMagnitude < rbBlockRSq)
                {
                    return true;
                }

                if (graph.corridors != null)
                {
                    for (int c = 0; c < graph.corridors.Count; c++)
                    {
                        CorridorSegmentData cor = graph.corridors[c];
                        if (cor == null || cor.trimmedCenterlinePoints == null || cor.trimmedCenterlinePoints.Length < 2)
                        {
                            continue;
                        }

                        float roadHalf = cor.roadWidth * 0.5f + 0.10f;
                        float roadHalfSq = roadHalf * roadHalf;
                        Vector3[] pts = cor.trimmedCenterlinePoints;
                        for (int k = 0; k < pts.Length - 1; k++)
                        {
                            Vector2 p0 = new Vector2(pts[k].x, pts[k].z);
                            Vector2 p1 = new Vector2(pts[k + 1].x, pts[k + 1].z);
                            Vector2 ab = p1 - p0;
                            float abLenSq = ab.sqrMagnitude;
                            float proj = abLenSq > 1e-5f ? Mathf.Clamp01(Vector2.Dot(p - p0, ab) / abLenSq) : 0f;
                            Vector2 closest = p0 + ab * proj;
                            if ((p - closest).sqrMagnitude < roadHalfSq)
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            return false;
        }

        private static void RegisterEndpointForNode(
            RoadGraph graph,
            Dictionary<string, List<ArmPedEndpoint>> endpointsByNodeId,
            string nodeId,
            string corridorId,
            int leftNodeId,
            int rightNodeId,
            Vector3 leftPos,
            Vector3 rightPos,
            Vector3 endpointCenter,
            Vector3 nextPoint)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            IntersectionNode node = graph.GetIntersection(nodeId);
            if (node == null)
            {
                return;
            }

            Vector3 outward = nextPoint - endpointCenter;
            outward.y = 0f;
            if (outward.sqrMagnitude < 1e-6f)
            {
                outward = endpointCenter - node.transform.position;
                outward.y = 0f;
            }
            outward = outward.sqrMagnitude > 1e-6f ? outward.normalized : Vector3.forward;

            // Clockwise angle in XZ plane around node center
            float angle = Mathf.Atan2(outward.x, outward.z);
            if (!endpointsByNodeId.TryGetValue(nodeId, out List<ArmPedEndpoint> list))
            {
                list = new List<ArmPedEndpoint>(4);
                endpointsByNodeId[nodeId] = list;
            }

            list.Add(new ArmPedEndpoint
            {
                corridorId = corridorId,
                leftNodeId = leftNodeId,
                rightNodeId = rightNodeId,
                leftPos = leftPos,
                rightPos = rightPos,
                outwardDir = outward,
                angle = angle
            });
        }

        private static void SpawnPedestrianSignalPost(
            GameObject prefab,
            Transform parent,
            string name,
            Vector3 position,
            Vector3 faceDir,
            out Renderer walkLens,
            out Renderer dontWalkLens,
            out Renderer topBeacon)
        {
            GameObject post = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (post == null)
            {
                post = UnityEngine.Object.Instantiate(prefab, parent);
            }

            post.name = name;
            post.transform.position = position;
            faceDir.y = 0f;
            post.transform.rotation = faceDir.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(faceDir.normalized, Vector3.up)
                : Quaternion.identity;

            Transform wl = post.transform.Find("WalkLens");
            Transform dwl = post.transform.Find("DontWalkLens");
            Transform tb = post.transform.Find("TopBeacon");

            walkLens = wl != null ? wl.GetComponent<Renderer>() : null;
            dontWalkLens = dwl != null ? dwl.GetComponent<Renderer>() : null;
            topBeacon = tb != null ? tb.GetComponent<Renderer>() : null;
        }

        private static Renderer CreatePedestrianCurbBar(
            Transform parent,
            string name,
            Vector3 position,
            Vector3 acrossDir,
            Material lensMat)
        {
            GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bar.name = name;
            bar.transform.SetParent(parent, false);
            bar.transform.position = new Vector3(position.x, ProceduralStreetscapeMeshBuilder.SidewalkHeight + 0.03f, position.z);
            bar.transform.rotation = acrossDir.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(acrossDir.normalized, Vector3.up)
                : Quaternion.identity;
            bar.transform.localScale = new Vector3(1.8f, 0.06f, 0.24f);
            MaterialAndPrefabFactory.StripCollider(bar);

            Renderer r = bar.GetComponent<Renderer>();
            r.sharedMaterial = lensMat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        private static List<Vector3> SamplePolylineAtInterval(Vector3[] pts, float stepMeters)
        {
            List<Vector3> result = new List<Vector3>(16);
            if (pts == null || pts.Length < 2)
            {
                return result;
            }

            float totalLen = 0f;
            for (int i = 1; i < pts.Length; i++)
            {
                totalLen += Vector3.Distance(
                    new Vector3(pts[i - 1].x, 0f, pts[i - 1].z),
                    new Vector3(pts[i].x, 0f, pts[i].z));
            }

            int segments = Mathf.Max(1, Mathf.RoundToInt(totalLen / Mathf.Max(4.0f, stepMeters)));
            result.Add(pts[0]);

            for (int s = 1; s < segments; s++)
            {
                float targetDist = totalLen * (s / (float)segments);
                float accum = 0f;
                for (int i = 1; i < pts.Length; i++)
                {
                    float segLen = Vector3.Distance(
                        new Vector3(pts[i - 1].x, 0f, pts[i - 1].z),
                        new Vector3(pts[i].x, 0f, pts[i].z));
                    if (accum + segLen >= targetDist || i == pts.Length - 1)
                    {
                        float t = segLen > 1e-4f ? Mathf.Clamp01((targetDist - accum) / segLen) : 0f;
                        result.Add(Vector3.Lerp(pts[i - 1], pts[i], t));
                        break;
                    }
                    accum += segLen;
                }
            }

            result.Add(pts[pts.Length - 1]);
            return result;
        }

        private static void RegisterSceneInBuildSettings(string scenePath)
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>();
            scenes.Add(new EditorBuildSettingsScene(scenePath, true));

            EditorBuildSettingsScene[] existing = EditorBuildSettings.scenes;
            for (int i = 0; i < existing.Length; i++)
            {
                if (existing[i] != null && !string.Equals(existing[i].path, scenePath, StringComparison.Ordinal))
                {
                    scenes.Add(existing[i]);
                }
            }

            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
