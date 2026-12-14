#if UNITY_EDITOR
using SmartCityTraffic.CameraControl;
using SmartCityTraffic.MapOverlay;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using SmartCityTraffic.TrafficAI;
using SmartCityTraffic.UI;
using UnityEditor;
using UnityEngine;

namespace SmartCityTraffic.EditorTools
{
    public static class BengaluruCitySceneBuilder
    {
        [MenuItem("SmartCity/Rebuild Bengaluru CBD Scene")]
        public static void RebuildBengaluruScene()
        {
            GameObject existing = GameObject.Find("BengaluruSmartCityRoot");
            if (existing != null) Object.DestroyImmediate(existing);

            GameObject root = new GameObject("BengaluruSmartCityRoot");
            root.AddComponent<NetworkCoordinator>();
            var net = root.AddComponent<BengaluruRoadNetwork>();
            root.AddComponent<BengaluruTrafficSpawner>();
            root.AddComponent<SmartCityHUD>();

            GameObject mapObj = new GameObject("BengaluruMapOverlay");
            mapObj.transform.SetParent(root.transform, false);
            mapObj.AddComponent<BengaluruMapOverlay>();

            net.LoadAndBuildRuntimeGraph(buildVisualMeshes: true);

            // Configure Main Camera for Dual 2D/3D mode
            UnityEngine.Camera mainCam = UnityEngine.Camera.main;
            if (mainCam == null)
            {
                GameObject camGo = new GameObject("Main Camera");
                camGo.tag = "MainCamera";
                mainCam = camGo.AddComponent<UnityEngine.Camera>();
            }
            if (mainCam.GetComponent<DualViewCameraController>() == null)
                mainCam.gameObject.AddComponent<DualViewCameraController>();

            Debug.Log("[BengaluruCitySceneBuilder] Built Central Bengaluru CBD Smart Traffic Scene (LHT + Map Overlay + BATCS-MP-GW). Press Play!");
        }
    }
}
#endif
