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
    public static class SmartCitySceneRebuilder
    {
        public const string SceneAssetPath = MaterialAndPrefabFactory.ScenesFolder + "/SmartCity.unity";
        public const string MeshesAssetPath = MaterialAndPrefabFactory.ScenesFolder + "/SmartCity_Meshes.asset";

        [MenuItem("SmartCity/Rebuild Scene %#r")]
        public static void RebuildAll()
        {
            RebuildAll(CityTopologyMode.BengaluruCBD);
        }

        [MenuItem("SmartCity/Rebuild Compact District (LHT)")]
        public static void RebuildCompactDistrict()
        {
            RebuildAll(CityTopologyMode.CompactDistrictLHT);
        }

        public static void RebuildAll(CityTopologyMode mode)
        {
            SmartCityAssetBundle assets = MaterialAndPrefabFactory.EnsureAllAssets();

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

            ConfigureLighting();

            // 1. RoadNetwork + JunctionPickers + SignalControllers
            GameObject roadNetworkGo = new GameObject("RoadNetwork");
            RoadGraph roadGraph = CityTopologyBuilder.BuildInto(roadNetworkGo.transform, mode);
            AttachJunctionPickers(roadGraph);
            List<SignalController> signalControllers = JunctionPhaseBuilder.BuildAllSignalControllers(roadGraph);

            // 2. Procedural Streetscape (ground, asphalt, markings, curbs, sidewalks, props, buildings)
            GameObject streetscapeGo = new GameObject("Streetscape");
            ProceduralStreetscapeMeshBuilder.BuildStreetscape(streetscapeGo.transform, roadGraph, assets, MeshesAssetPath);

            // 3. Cantilevered Signal Hardware & Stop-Line Glow Bars
            GameObject signalHardwareGo = new GameObject("SignalHardware");
            BuildSignalHardware(signalHardwareGo.transform, roadGraph, signalControllers, assets);

            // 4. TrafficSystem (TrafficControllerManager, SimulationMetricsManager, TrafficSpawner)
            GameObject trafficSystemGo = new GameObject("TrafficSystem");
            GameObject activeVehiclesGo = new GameObject("ActiveVehicles");
            activeVehiclesGo.transform.SetParent(trafficSystemGo.transform, false);

            SimulationMetricsManager metricsManager = trafficSystemGo.AddComponent<SimulationMetricsManager>();
            TrafficControllerManager controllerManager = trafficSystemGo.AddComponent<TrafficControllerManager>();
            controllerManager.roadGraph = roadGraph;
            RoundaboutRing firstRing = null;
            if (roadGraph.intersections != null)
            {
                for (int i = 0; i < roadGraph.intersections.Count; i++)
                {
                    if (roadGraph.intersections[i] != null && roadGraph.intersections[i].roundaboutRing != null)
                    {
                        firstRing = roadGraph.intersections[i].roundaboutRing;
                        break;
                    }
                }
            }
            controllerManager.roundaboutRing = firstRing;
            controllerManager.signalControllers = new List<SignalController>(signalControllers);
            controllerManager.SetControlMode(ControlMode.NetworkedSmart);
            metricsManager.SetActiveControlMode(ControlMode.NetworkedSmart);

            bool isBengaluru = mode == CityTopologyMode.BengaluruCBD;
            TrafficSpawner spawner = trafficSystemGo.AddComponent<TrafficSpawner>();
            spawner.roadGraph = roadGraph;
            spawner.metricsManager = metricsManager;
            spawner.vehicleContainer = activeVehiclesGo.transform;
            spawner.compactCarPrefab = assets.compactCarPrefab;
            spawner.sedanPrefab = assets.sedanPrefab;
            spawner.vanBusPrefab = assets.vanBusPrefab;
            spawner.spawnRatePerMinute = isBengaluru ? 90.0f : 50.0f;
            spawner.rushHourActive = false;
            spawner.maxActiveVehicles = isBengaluru ? 190 : 120;
            spawner.randomSeed = 42;

            // 5. Main Camera & CityCameraController
            GameObject camGo = new GameObject("MainCamera");
            camGo.tag = "MainCamera";
            Camera cam = camGo.AddComponent<Camera>();
            cam.fieldOfView = CityCameraController.DefaultPerspectiveFov;
            cam.nearClipPlane = 0.5f;
            cam.farClipPlane = isBengaluru ? 6000.0f : 900.0f;
            cam.allowHDR = false;
            cam.clearFlags = CameraClearFlags.Skybox;
            cam.backgroundColor = new Color(0.55f, 0.68f, 0.80f, 1.0f);
            camGo.AddComponent<AudioListener>();

            CityCameraController cameraController = camGo.AddComponent<CityCameraController>();
            cameraController.targetCamera = cam;
            cameraController.roadGraph = roadGraph;
            cameraController.ApplyCameraTransformImmediate();

            // 6. Tactical Map Overlay + Geo-Aligned Bengaluru Map Overlay
            GameObject overlayGo = new GameObject("TacticalMapOverlay");
            TacticalMapOverlay tacticalOverlay = overlayGo.AddComponent<TacticalMapOverlay>();
            tacticalOverlay.roadGraph = roadGraph;
            tacticalOverlay.controllerManager = controllerManager;
            tacticalOverlay.cameraController = cameraController;

            BengaluruMapOverlay mapOverlay = null;
            if (isBengaluru)
            {
                GameObject geoMapGo = new GameObject("BengaluruMapOverlay");
                mapOverlay = geoMapGo.AddComponent<BengaluruMapOverlay>();
                mapOverlay.activeProvider = MapOverlayProvider.OsmFallback;
                mapOverlay.overlayOpacity = 0.85f;
            }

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
            dashboard.mapOverlay = mapOverlay;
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
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.86f, 1.0f);
            RenderSettings.ambientEquatorColor = new Color(0.46f, 0.50f, 0.54f, 1.0f);
            RenderSettings.ambientGroundColor = new Color(0.24f, 0.27f, 0.25f, 1.0f);
            RenderSettings.fog = false;

            GameObject lightGo = new GameObject("DirectionalLight");
            lightGo.transform.position = new Vector3(0f, 80f, 0f);
            lightGo.transform.rotation = Quaternion.Euler(50f, -32f, 0f);

            Light light = lightGo.AddComponent<Light>();
            light.type = LightType.Directional;
            light.color = new Color(1.0f, 0.96f, 0.88f, 1.0f);
            light.intensity = 1.15f;
            light.shadows = LightShadows.Soft;
            light.shadowStrength = 0.65f;
            light.shadowBias = 0.05f;
            light.shadowNormalBias = 0.4f;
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

                    LaneSegment curbEdgeLane = approachLanes[0];
                    Vector3 refTan = curbEdgeLane.EndTangent;
                    refTan.y = 0f;
                    refTan = refTan.sqrMagnitude > 1e-6f ? refTan.normalized : Vector3.forward;
                    Vector3 refRight = new Vector3(refTan.z, 0f, -refTan.x);

                    bool lht = graph.isLeftHandTraffic;
                    float bestLat = Vector3.Dot(curbEdgeLane.EndPoint, refRight);
                    for (int l = 1; l < approachLanes.Count; l++)
                    {
                        float lat = Vector3.Dot(approachLanes[l].EndPoint, refRight);
                        if ((lht && lat < bestLat) || (!lht && lat > bestLat))
                        {
                            bestLat = lat;
                            curbEdgeLane = approachLanes[l];
                        }
                    }

                    Vector3 endPos = curbEdgeLane.EndPoint;
                    Vector3 endTan = curbEdgeLane.EndTangent;
                    endTan.y = 0f;
                    endTan = endTan.sqrMagnitude > 1e-6f ? endTan.normalized : Vector3.forward;
                    Vector3 right = new Vector3(endTan.z, 0f, -endTan.x);

                    float poleLateralOffset = curbEdgeLane.laneWidth * 0.5f +
                                              ProceduralStreetscapeMeshBuilder.CurbWidth + 0.65f;
                    Vector3 sideDir = lht ? -right : right;
                    Vector3 polePos = endPos - endTan * 1.15f + sideDir * poleLateralOffset;
                    polePos.y = ProceduralStreetscapeMeshBuilder.SidewalkHeight;

                    GameObject gantryGo = PrefabUtility.InstantiatePrefab(assets.signalGantryPrefab, parent) as GameObject;
                    if (gantryGo == null)
                    {
                        gantryGo = UnityEngine.Object.Instantiate(assets.signalGantryPrefab, parent);
                    }

                    gantryGo.name = $"SignalGantry_{node.nodeId}_{corridorKey}";
                    gantryGo.transform.position = polePos;
                    gantryGo.transform.rotation = Quaternion.LookRotation(endTan, Vector3.up);

                    // Extend cantilever over the lanes (to +X from left curb in LHT, or -X from right curb in RHT)
                    float armSign = lht ? 1f : -1f;
                    Transform arm = gantryGo.transform.Find("CantileverArm");
                    if (arm != null)
                    {
                        bool multiLane = approachLanes.Count >= 2;
                        Transform armBeam = arm.Find("ArmBeam");
                        if (armBeam != null)
                        {
                            Vector3 beamPos = armBeam.localPosition;
                            beamPos.x = armSign * (multiLane ? 3.35f : 2.4f);
                            armBeam.localPosition = beamPos;

                            if (multiLane)
                            {
                                Vector3 beamScale = armBeam.localScale;
                                beamScale.x = 6.9f;
                                armBeam.localScale = beamScale;
                            }
                        }

                        Transform signalHead = arm.Find("SignalHead");
                        if (signalHead != null)
                        {
                            Vector3 headPos = signalHead.localPosition;
                            headPos.x = armSign * (multiLane ? 4.6f : 3.3f);
                            signalHead.localPosition = headPos;
                        }

                        Transform overheadBeacon = arm.Find("OverheadBeacon");
                        if (overheadBeacon != null)
                        {
                            Vector3 beaconPos = overheadBeacon.localPosition;
                            beaconPos.x = armSign * (multiLane ? 4.6f : 3.3f);
                            overheadBeacon.localPosition = beaconPos;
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
