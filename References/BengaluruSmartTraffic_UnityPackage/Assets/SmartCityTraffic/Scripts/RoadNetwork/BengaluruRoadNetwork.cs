using System.Collections.Generic;
using SmartCityTraffic.Core;
using SmartCityTraffic.Signals;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    public class DirectedLinkRuntime
    {
        public string LinkId;
        public string RoadName;
        public string FromNodeId;
        public string ToNodeId;
        public bool IsRoundabout;
        public int Lanes;
        public float LengthM;
        public float SpeedLimitMps;
        public float CapacityPcu;
        public List<Vector3> WaypointsLHT = new List<Vector3>();
        public ApproachRuntime ApproachRef;
    }

    /// <summary>
    /// Loads bengaluru_cbd_network.json (real OSM Central Bengaluru major arterials),
    /// constructs Left-Hand Traffic (LHT) lane polylines, crisp white lane markings,
    /// raised curbs, footpaths, Cubbon Park, buildings, and LHT cantilevered traffic signals.
    /// </summary>
    public class BengaluruRoadNetwork : MonoBehaviour
    {
        public static BengaluruRoadNetwork Instance { get; private set; }

        public BengaluruNetworkData Data { get; private set; }
        public Dictionary<string, NetworkNodeData> NodesById = new Dictionary<string, NetworkNodeData>();
        public Dictionary<string, DirectedLinkRuntime> LinksById = new Dictionary<string, DirectedLinkRuntime>();
        public Dictionary<string, List<DirectedLinkRuntime>> OutgoingLinks = new Dictionary<string, List<DirectedLinkRuntime>>();
        public Dictionary<string, List<DirectedLinkRuntime>> IncomingLinks = new Dictionary<string, List<DirectedLinkRuntime>>();
        public Dictionary<string, JunctionController> JunctionsByNodeId = new Dictionary<string, JunctionController>();
        public List<DirectedLinkRuntime> EntryLinks = new List<DirectedLinkRuntime>();

        private void Awake()
        {
            Instance = this;
            if (LinksById.Count == 0)
                LoadAndBuildRuntimeGraph();
        }

        public void LoadAndBuildRuntimeGraph(bool buildVisualMeshes = false)
        {
            TextAsset jsonAsset = Resources.Load<TextAsset>("Data/bengaluru_cbd_network");
            if (jsonAsset == null)
            {
                Debug.LogError("[BengaluruRoadNetwork] Missing Resources/Data/bengaluru_cbd_network.json!");
                return;
            }

            Data = JsonUtility.FromJson<BengaluruNetworkData>(jsonAsset.text);
            NodesById.Clear();
            LinksById.Clear();
            OutgoingLinks.Clear();
            IncomingLinks.Clear();
            EntryLinks.Clear();

            foreach (var n in Data.nodes)
            {
                NodesById[n.id] = n;
                OutgoingLinks[n.id] = new List<DirectedLinkRuntime>();
                IncomingLinks[n.id] = new List<DirectedLinkRuntime>();
            }

            foreach (var r in Data.roads)
            {
                if (r.points == null || r.points.Count < 2) continue;
                int lanes = Mathf.Max(1, r.lanes);
                float speedMps = (r.speed_limit_kmh > 0 ? r.speed_limit_kmh : 40f) / 3.6f;

                // Forward direction (shifted to LEFT side of centerline if bidirectional -> Indian LHT)
                float lhtOffset = r.oneway ? 0f : -(lanes * IndianTrafficSpecs.LaneWidthM * 0.5f);
                var fwdPts = OffsetPolylineLeft(r.points, lhtOffset, false);
                AddDirectedLink(r.id + "_F", r.name, r.from_node, r.to_node, r.is_roundabout, lanes, r.length_m, speedMps, fwdPts);

                // Reverse direction only if NOT one-way (preserves exact Bengaluru one-way corridors!)
                if (!r.oneway)
                {
                    var revPts = OffsetPolylineLeft(r.points, lhtOffset, true);
                    AddDirectedLink(r.id + "_R", r.name, r.to_node, r.from_node, r.is_roundabout, lanes, r.length_m, speedMps, revPts);
                }
            }

            foreach (var lk in LinksById.Values)
            {
                if (!IncomingLinks.TryGetValue(lk.FromNodeId, out var inc) || inc.Count == 0)
                    EntryLinks.Add(lk);
            }

            if (buildVisualMeshes)
                BuildVisualCity();
            else
                BindExistingJunctions();
        }

        private void AddDirectedLink(string id, string name, string u, string v, bool isRb, int lanes, float lenM, float speedMps, List<Vector3> pts)
        {
            var lk = new DirectedLinkRuntime
            {
                LinkId = id,
                RoadName = name,
                FromNodeId = u,
                ToNodeId = v,
                IsRoundabout = isRb,
                Lanes = lanes,
                LengthM = Mathf.Max(10f, lenM),
                SpeedLimitMps = speedMps,
                CapacityPcu = Mathf.Max(4f, (Mathf.Max(10f, lenM) * lanes) / IndianTrafficSpecs.EffectivePcuHeadwayM),
                WaypointsLHT = pts
            };
            LinksById[id] = lk;
            if (OutgoingLinks.ContainsKey(u)) OutgoingLinks[u].Add(lk);
            if (IncomingLinks.ContainsKey(v)) IncomingLinks[v].Add(lk);
        }

        /// <summary>
        /// Offsets a centerline polyline to the LEFT of travel direction (Indian LHT).
        /// </summary>
        private static List<Vector3> OffsetPolylineLeft(List<PointXZ> pts, float leftOffsetM, bool reverse)
        {
            var result = new List<Vector3>(pts.Count);
            int count = pts.Count;
            for (int i = 0; i < count; i++)
            {
                int idx = reverse ? (count - 1 - i) : i;
                int prev = reverse ? Mathf.Min(count - 1, idx + 1) : Mathf.Max(0, idx - 1);
                int next = reverse ? Mathf.Max(0, idx - 1) : Mathf.Min(count - 1, idx + 1);

                Vector3 p = pts[idx].ToVector3(0.05f);
                Vector3 dir = (pts[next].ToVector3(0.05f) - pts[prev].ToVector3(0.05f)).normalized;
                // Left normal of forward vector (dx, 0, dz) in Unity (+Y up) is (-dz, 0, dx)
                Vector3 leftNormal = new Vector3(-dir.z, 0f, dir.x);
                result.Add(p + leftNormal * Mathf.Abs(leftOffsetM));
            }
            return result;
        }

        private void BindExistingJunctions()
        {
            JunctionsByNodeId.Clear();
            foreach (var jc in FindObjectsByType<JunctionController>(FindObjectsSortMode.None))
            {
                JunctionsByNodeId[jc.JunctionId] = jc;
                WireJunctionPhases(jc);
            }
        }

        public void BuildVisualCity()
        {
            Transform old = transform.Find("BengaluruCityGeometry");
            if (old != null) DestroyImmediate(old.gameObject);

            GameObject root = new GameObject("BengaluruCityGeometry");
            root.transform.SetParent(transform, false);

            Material asphaltMat = CreateMat(new Color(0.15f, 0.16f, 0.18f));
            Material curbMat = CreateMat(new Color(0.68f, 0.68f, 0.66f));
            Material lineMat = CreateMat(new Color(0.95f, 0.95f, 0.92f));
            Material parkMat = CreateMat(new Color(0.16f, 0.44f, 0.20f));
            Material poleMat = CreateMat(new Color(0.22f, 0.24f, 0.27f));

            // 1. Render Road Ribbons + Curbs + White Lane Markings
            GameObject roadsRoot = new GameObject("Roads");
            roadsRoot.transform.SetParent(root.transform, false);

            foreach (var r in Data.roads)
            {
                if (r.points == null || r.points.Count < 2) continue;
                float totalWidth = (r.oneway ? r.lanes : r.lanes * 2) * IndianTrafficSpecs.LaneWidthM;
                for (int i = 0; i < r.points.Count - 1; i++)
                {
                    Vector3 a = r.points[i].ToVector3(0.02f);
                    Vector3 b = r.points[i + 1].ToVector3(0.02f);
                    float len = Vector3.Distance(a, b);
                    if (len < 0.5f) continue;

                    GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    seg.name = $"{r.name}_{i}";
                    seg.transform.SetParent(roadsRoot.transform, false);
                    seg.transform.position = (a + b) * 0.5f;
                    seg.transform.rotation = Quaternion.LookRotation((b - a).normalized, Vector3.up);
                    seg.transform.localScale = new Vector3(totalWidth, 0.08f, len + 0.6f);
                    seg.GetComponent<Renderer>().sharedMaterial = asphaltMat;
                    DestroyImmediate(seg.GetComponent<Collider>());

                    // Raised footpath/curb strips on both edges
                    for (int side = -1; side <= 1; side += 2)
                    {
                        GameObject curb = GameObject.CreatePrimitive(PrimitiveType.Cube);
                        curb.transform.SetParent(seg.transform, false);
                        curb.transform.localPosition = new Vector3(side * (0.5f + 1.4f / totalWidth), 1.2f, 0f);
                        curb.transform.localScale = new Vector3(2.4f / totalWidth, 2.2f, 1f);
                        curb.GetComponent<Renderer>().sharedMaterial = curbMat;
                        DestroyImmediate(curb.GetComponent<Collider>());
                    }

                    // White dashed centerline / lane divider
                    GameObject dash = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    dash.transform.SetParent(seg.transform, false);
                    dash.transform.localPosition = new Vector3(0f, 0.62f, 0f);
                    dash.transform.localScale = new Vector3(0.18f / totalWidth, 0.1f, 0.72f);
                    dash.GetComponent<Renderer>().sharedMaterial = lineMat;
                    DestroyImmediate(dash.GetComponent<Collider>());
                }
            }

            // 2. Render Cubbon Park Landmark
            if (Data.parks != null && Data.parks.Count > 0)
            {
                var pk = Data.parks[0];
                if (pk.points.Count >= 4)
                {
                    Vector3 sum = Vector3.zero;
                    foreach (var p in pk.points) sum += p.ToVector3(0f);
                    Vector3 center = sum / pk.points.Count;
                    GameObject parkObj = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    parkObj.name = "CubbonPark_Landmark";
                    parkObj.transform.SetParent(root.transform, false);
                    parkObj.transform.position = new Vector3(center.x, -0.05f, center.z);
                    parkObj.transform.localScale = new Vector3(480f, 0.05f, 360f);
                    parkObj.GetComponent<Renderer>().sharedMaterial = parkMat;
                    DestroyImmediate(parkObj.GetComponent<Collider>());
                }
            }

            // 3. Build Signalized Junctions with LHT Cantilever Poles & 2D Stop-Line Bars
            GameObject jnRoot = new GameObject("SignalizedJunctions");
            jnRoot.transform.SetParent(root.transform, false);
            JunctionsByNodeId.Clear();

            foreach (var n in Data.nodes)
            {
                if (!n.signalized) continue;
                if (!IncomingLinks.TryGetValue(n.id, out var inc) || inc.Count < 2) continue;

                GameObject jObj = new GameObject($"JN_{n.name}");
                jObj.transform.SetParent(jnRoot.transform, false);
                jObj.transform.position = new Vector3(n.x, 0f, n.z);

                var jc = jObj.AddComponent<JunctionController>();
                jc.JunctionId = n.id;
                jc.JunctionName = n.name;
                JunctionsByNodeId[n.id] = jc;
                WireJunctionPhases(jc, poleMat);
            }
        }

        private void WireJunctionPhases(JunctionController jc, Material poleMat = null)
        {
            jc.Phases.Clear();
            jc.OutgoingLinkIds.Clear();
            if (OutgoingLinks.TryGetValue(jc.JunctionId, out var outs))
                foreach (var lo in outs) jc.OutgoingLinkIds.Add(lo.LinkId);

            if (!IncomingLinks.TryGetValue(jc.JunctionId, out var inc) || inc.Count == 0) return;

            var approaches = new List<ApproachRuntime>();
            foreach (var lk in inc)
            {
                var app = new ApproachRuntime
                {
                    LinkId = lk.LinkId,
                    LinkCapacityPcu = lk.CapacityPcu,
                    SatFlowPcuS = IndianTrafficSpecs.UrbanSatFlowPcuPerSecPerLane * lk.Lanes
                };
                lk.ApproachRef = app;
                approaches.Add(app);

                if (poleMat != null && lk.WaypointsLHT.Count >= 2)
                {
                    Vector3 endPt = lk.WaypointsLHT[lk.WaypointsLHT.Count - 1];
                    Vector3 prevPt = lk.WaypointsLHT[lk.WaypointsLHT.Count - 2];
                    Vector3 dir = (endPt - prevPt).normalized;
                    Vector3 leftNormal = new Vector3(-dir.z, 0f, dir.x);
                    Vector3 polePos = endPt - dir * 5.5f + leftNormal * (lk.Lanes * 1.6f + 1.5f);

                    GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    pole.name = $"SignalPole_{lk.LinkId}";
                    pole.transform.SetParent(jc.transform, false);
                    pole.transform.position = polePos + Vector3.up * 3.2f;
                    pole.transform.localScale = new Vector3(0.28f, 3.2f, 0.28f);
                    pole.GetComponent<Renderer>().sharedMaterial = poleMat;
                    DestroyImmediate(pole.GetComponent<Collider>());

                    app.SignalRed = CreateLens(pole.transform, new Vector3(0f, 0.42f, 0f), "Red");
                    app.SignalAmber = CreateLens(pole.transform, new Vector3(0f, 0.26f, 0f), "Amber");
                    app.SignalGreen = CreateLens(pole.transform, new Vector3(0f, 0.10f, 0f), "Green");

                    // 2D Top-Down glowing stop-line bar
                    GameObject bar = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    bar.name = $"StopBar2D_{lk.LinkId}";
                    bar.transform.SetParent(jc.transform, false);
                    bar.transform.position = endPt - dir * 4.5f + Vector3.up * 0.25f;
                    bar.transform.rotation = Quaternion.LookRotation(dir, Vector3.up);
                    bar.transform.localScale = new Vector3(lk.Lanes * IndianTrafficSpecs.LaneWidthM, 0.15f, 1.4f);
                    bar.GetComponent<Renderer>().sharedMaterial = CreateMat(Color.red);
                    DestroyImmediate(bar.GetComponent<Collider>());
                    app.MapBar2D = bar.GetComponent<Renderer>();
                }
            }

            // Group approaches into conflict-safe phases
            if (approaches.Count <= 3)
            {
                foreach (var a in approaches) jc.Phases.Add(new List<ApproachRuntime> { a });
            }
            else
            {
                for (int i = 0; i < approaches.Count; i += 2)
                {
                    var grp = new List<ApproachRuntime> { approaches[i] };
                    if (i + 1 < approaches.Count) grp.Add(approaches[i + 1]);
                    jc.Phases.Add(grp);
                }
            }
            jc.UpdateSignalVisuals();
        }

        private static Renderer CreateLens(Transform parent, Vector3 localPos, string label)
        {
            GameObject sph = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sph.name = $"Lens_{label}";
            sph.transform.SetParent(parent, false);
            sph.transform.localPosition = localPos;
            sph.transform.localScale = new Vector3(2.8f, 0.22f, 2.8f);
            sph.GetComponent<Renderer>().sharedMaterial = CreateMat(Color.black);
            DestroyImmediate(sph.GetComponent<Collider>());
            return sph.GetComponent<Renderer>();
        }

        private static Material CreateMat(Color c)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            var m = new Material(sh) { color = c };
            return m;
        }
    }
}
