using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Editor
{
    [NoAutoStaticsCleanup]
    public static class ProceduralStreetscapeMeshBuilder
    {
        public const float CurbWidth = 0.25f;
        public const float SidewalkWidth = 2.00f;
        public const float CurbHeight = 0.15f;
        public const float SidewalkHeight = 0.14f;
        public const float GroundY = -0.05f;
        public const float AsphaltY = 0.00f;
        public const float MarkingY = 0.015f;

        private sealed class MeshBuilderBuffer
        {
            public readonly string name;
            public readonly List<Vector3> vertices = new List<Vector3>(4096);
            public readonly List<Vector3> normals = new List<Vector3>(4096);
            public readonly List<Vector2> uvs = new List<Vector2>(4096);
            public readonly List<int> triangles = new List<int>(8192);

            public MeshBuilderBuffer(string meshName)
            {
                name = meshName;
            }

            public void AddQuad(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3, Vector3 normal)
            {
                int baseIdx = vertices.Count;
                vertices.Add(v0);
                vertices.Add(v1);
                vertices.Add(v2);
                vertices.Add(v3);

                normals.Add(normal);
                normals.Add(normal);
                normals.Add(normal);
                normals.Add(normal);

                uvs.Add(uv0);
                uvs.Add(uv1);
                uvs.Add(uv2);
                uvs.Add(uv3);

                // Ensure triangle winding matches requested normal
                Vector3 cross = Vector3.Cross(v1 - v0, v2 - v0);
                if (Vector3.Dot(cross, normal) >= 0f)
                {
                    triangles.Add(baseIdx);
                    triangles.Add(baseIdx + 1);
                    triangles.Add(baseIdx + 2);
                    triangles.Add(baseIdx);
                    triangles.Add(baseIdx + 2);
                    triangles.Add(baseIdx + 3);
                }
                else
                {
                    triangles.Add(baseIdx);
                    triangles.Add(baseIdx + 2);
                    triangles.Add(baseIdx + 1);
                    triangles.Add(baseIdx);
                    triangles.Add(baseIdx + 3);
                    triangles.Add(baseIdx + 2);
                }
            }

            public void AddTriangle(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 normal)
            {
                int baseIdx = vertices.Count;
                vertices.Add(v0);
                vertices.Add(v1);
                vertices.Add(v2);

                normals.Add(normal);
                normals.Add(normal);
                normals.Add(normal);

                uvs.Add(new Vector2(v0.x * 0.25f, v0.z * 0.25f));
                uvs.Add(new Vector2(v1.x * 0.25f, v1.z * 0.25f));
                uvs.Add(new Vector2(v2.x * 0.25f, v2.z * 0.25f));

                Vector3 cross = Vector3.Cross(v1 - v0, v2 - v0);
                if (Vector3.Dot(cross, normal) >= 0f)
                {
                    triangles.Add(baseIdx);
                    triangles.Add(baseIdx + 1);
                    triangles.Add(baseIdx + 2);
                }
                else
                {
                    triangles.Add(baseIdx);
                    triangles.Add(baseIdx + 2);
                    triangles.Add(baseIdx + 1);
                }
            }

            public Mesh ToMesh()
            {
                Mesh mesh = new Mesh
                {
                    name = name
                };
                if (vertices.Count > 65000)
                {
                    mesh.indexFormat = IndexFormat.UInt32;
                }
                mesh.SetVertices(vertices);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(triangles, 0);
                mesh.RecalculateBounds();
                return mesh;
            }
        }

        private struct JunctionArmInfo
        {
            public float angleRad;
            public Vector3 mouthCenter;
            public Vector3 outwardDir;
            public Vector3 rightDir;
            public float halfRoadWidth;
            public Vector3 trailingCorner; // +right (smaller angle)
            public Vector3 leadingCorner;  // -right (larger angle)
        }

        private enum UrbanLotType
        {
            TallTower,
            ParkingLot,
            RetailShop,
            SportsGround,
            ParkPlaza
        }

        private struct BuildingFootprint
        {
            public Vector2 center;
            public Vector2 halfSize;
            public float height;
            public int matIndex;
            public bool hasUpperTier;
            public UrbanLotType lotType;
            public float yawDegrees;
        }

        private struct ClearanceSample
        {
            public Vector2 pos;
            public float minClearRadius;
        }

        public static void BuildStreetscape(
            Transform root,
            RoadGraph graph,
            SmartCityAssetBundle assets,
            string meshesAssetPath)
        {
            if (root == null || graph == null || assets == null)
            {
                return;
            }

            ClearChildren(root);
            ActiveDrivewayCutouts.Clear();

            MeshBuilderBuffer groundBuf = new MeshBuilderBuffer("Mesh_DistrictGround");
            MeshBuilderBuffer asphaltBuf = new MeshBuilderBuffer("Mesh_AsphaltNetwork");
            MeshBuilderBuffer curbBuf = new MeshBuilderBuffer("Mesh_Curbs");
            MeshBuilderBuffer sidewalkBuf = new MeshBuilderBuffer("Mesh_Sidewalks");
            MeshBuilderBuffer grassBuf = new MeshBuilderBuffer("Mesh_RoundaboutGrass");
            MeshBuilderBuffer markWhiteBuf = new MeshBuilderBuffer("Mesh_Markings_White");
            MeshBuilderBuffer markYellowBuf = new MeshBuilderBuffer("Mesh_Markings_Yellow");

            // 0. Plan 3-4 large, 100%-connected parking lots first so road curbs/sidewalks have exact driveway cutouts
            List<ClearanceSample> preRoadClearances = BuildRoadClearanceSamples(graph);
            List<PlannedParkingLot> plannedParkingLots = PlanConnectedParkingLots(graph, preRoadClearances);
            for (int p = 0; p < plannedParkingLots.Count; p++)
            {
                PlannedParkingLot pl = plannedParkingLots[p];
                ActiveDrivewayCutouts.Add(new DrivewayCutoutInfo
                {
                    roadEdgePoint = pl.roadEdgePoint,
                    lotMouthPoint = pl.lotMouthPoint,
                    roadTangent = pl.laneTangent,
                    outwardNormal = pl.outwardNormal,
                    drivewayHalfW = 2.15f,
                    filletRadius = 1.85f,
                    apronSpan = pl.apronSpan
                });
            }

            // 1. District ground plane (Y = -0.05)
            AddFlatGroundQuad(groundBuf, -210f, 210f, -140f, 150f, GroundY);

            // 2. Corridors: asphalt, curbs, sidewalks (with clean driveway curb cuts), lane markings
            BuildCorridorGeometry(graph, asphaltBuf, curbBuf, sidewalkBuf, markWhiteBuf, markYellowBuf);

            // 3. Intersections & Roundabout RB_1: asphalt decks, curb returns, roundabout island, crosswalks, arrows
            BuildIntersectionAndRoundaboutGeometry(graph, asphaltBuf, curbBuf, sidewalkBuf, grassBuf, markWhiteBuf);

            // 3b. Smooth cubic-Bezier parking driveways, flush road-level tarmac, curved curbs & pavements
            BuildConnectedParkingDrivewayMeshes(plannedParkingLots, asphaltBuf, curbBuf, sidewalkBuf, markWhiteBuf);

            // 4. Persist all procedural meshes into SmartCity_Meshes.asset
            List<Mesh> persistedMeshes = new List<Mesh>(8);
            Mesh groundMesh = RegisterMesh(groundBuf, persistedMeshes);
            Mesh asphaltMesh = RegisterMesh(asphaltBuf, persistedMeshes);
            Mesh curbMesh = RegisterMesh(curbBuf, persistedMeshes);
            Mesh sidewalkMesh = RegisterMesh(sidewalkBuf, persistedMeshes);
            Mesh grassMesh = RegisterMesh(grassBuf, persistedMeshes);
            Mesh whiteMarkMesh = RegisterMesh(markWhiteBuf, persistedMeshes);
            Mesh yellowMarkMesh = RegisterMesh(markYellowBuf, persistedMeshes);

            PersistMeshesAsset(persistedMeshes, meshesAssetPath);

            CreateMeshObject("DistrictGround", root, groundMesh, assets.ground, false);
            CreateMeshObject("AsphaltRoadways", root, asphaltMesh, assets.asphalt, false);
            CreateMeshObject("RaisedCurbs", root, curbMesh, assets.curb, true);
            CreateMeshObject("Sidewalks", root, sidewalkMesh, assets.sidewalk, false);
            CreateMeshObject("RoundaboutIslandGrass", root, grassMesh, assets.grass, false);
            CreateMeshObject("RoadMarkings_White", root, whiteMarkMesh, assets.markWhite, false);
            CreateMeshObject("RoadMarkings_Yellow", root, yellowMarkMesh, assets.markYellow, false);

            // 5. Props, Streetlights, Road Signs, Greenery & Urban Buildings (zero colliders!)
            Transform propsRoot = CreateContainer("StreetProps", root);
            Transform buildingsRoot = CreateContainer("UrbanBuildings", root);

            PlaceRoundaboutIslandProps(graph, assets, propsRoot);
            PlaceStreetLightsAndSignsAndFurniture(graph, assets, propsRoot);
            PlaceUrbanBuildings(graph, assets, buildingsRoot, plannedParkingLots);
            ActiveDrivewayCutouts.Clear();
        }

        private static void BuildCorridorGeometry(
            RoadGraph graph,
            MeshBuilderBuffer asphaltBuf,
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf,
            MeshBuilderBuffer markWhiteBuf,
            MeshBuilderBuffer markYellowBuf)
        {
            if (graph.corridors == null)
            {
                return;
            }

            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.trimmedCenterlinePoints == null || cor.trimmedCenterlinePoints.Length < 2)
                {
                    continue;
                }

                Vector3[] basePts = cor.trimmedCenterlinePoints;
                float halfW = cor.roadWidth * 0.5f;

                // Extend asphalt ends slightly into intersections so there are zero hairline gaps
                bool startIsJunction = graph.GetIntersection(cor.fromNodeId) != null;
                bool endIsJunction = graph.GetIntersection(cor.toNodeId) != null;

                Vector3[] asphaltPts = ExtendEndpointsForAsphalt(basePts, startIsJunction ? 1.15f : 0f, endIsJunction ? 1.15f : 0f);
                AppendHorizontalRibbon(asphaltBuf, asphaltPts, -halfW, halfW, AsphaltY, 0.25f);

                // Curbs and sidewalks along both edges of the trimmed corridor
                AppendCurbAndSidewalkStrip(curbBuf, sidewalkBuf, basePts, halfW, true);
                AppendCurbAndSidewalkStrip(curbBuf, sidewalkBuf, basePts, halfW, false);

                // Solid white edge lines (cut cleanly at parking driveway mouths)
                float edgeCenter = halfW - 0.18f;
                AppendHorizontalRibbon(markWhiteBuf, basePts, edgeCenter - 0.07f, edgeCenter + 0.07f, MarkingY, 1f, respectDrivewayCutouts: true);
                AppendHorizontalRibbon(markWhiteBuf, basePts, -edgeCenter - 0.07f, -edgeCenter + 0.07f, MarkingY, 1f, respectDrivewayCutouts: true);

                if (!cor.isOneWay)
                {
                    // Double yellow centerlines
                    AppendHorizontalRibbon(markYellowBuf, basePts, -0.20f, -0.08f, MarkingY, 1f);
                    AppendHorizontalRibbon(markYellowBuf, basePts, 0.08f, 0.20f, MarkingY, 1f);

                    // Dashed lane dividers for 2-lane-per-direction arterials
                    if (cor.lanesPerDirection >= 2)
                    {
                        AppendDashedLine(markWhiteBuf, basePts, cor.laneWidth, 0.14f, 3.0f, 4.5f, MarkingY);
                        AppendDashedLine(markWhiteBuf, basePts, -cor.laneWidth, 0.14f, 3.0f, 4.5f, MarkingY);
                    }

                    // Clean mid-block directional traffic flow arrows on both directions
                    PlaceCorridorFlowArrows(markWhiteBuf, cor);
                }
                else
                {
                    // 1-way 2-lane dashed divider at centerline
                    if (cor.lanesPerDirection >= 2)
                    {
                        AppendDashedLine(markWhiteBuf, basePts, 0f, 0.14f, 3.0f, 4.5f, MarkingY);
                    }

                    // Prominent one-way road-surface directional chevrons/arrows
                    PlaceOneWaySurfaceArrows(markWhiteBuf, cor);
                }
            }
        }

        private static void BuildIntersectionAndRoundaboutGeometry(
            RoadGraph graph,
            MeshBuilderBuffer asphaltBuf,
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf,
            MeshBuilderBuffer grassBuf,
            MeshBuilderBuffer markWhiteBuf)
        {
            if (graph.intersections == null)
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

                if (node.intersectionType == IntersectionType.Roundabout)
                {
                    BuildRoundaboutGeometry(graph, node, asphaltBuf, curbBuf, sidewalkBuf, grassBuf, markWhiteBuf);
                }
                else
                {
                    BuildSignalizedIntersectionDeck(graph, node, asphaltBuf, curbBuf, sidewalkBuf);
                }

                // Stop bars, yield bars, crosswalks, and directional lane arrows on all incoming lanes
                BuildApproachMarkings(node, markWhiteBuf);
            }
        }

        private static void BuildRoundaboutGeometry(
            RoadGraph graph,
            IntersectionNode rbNode,
            MeshBuilderBuffer asphaltBuf,
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf,
            MeshBuilderBuffer grassBuf,
            MeshBuilderBuffer markWhiteBuf)
        {
            Vector3 c = rbNode.centerPosition;
            const float innerR = CityTopologyBuilder.RoundaboutCenterIslandRadius; // 10.0
            const float outerR = CityTopologyBuilder.RoundaboutOuterApronRadius;   // 17.5
            const int segs = 64;

            // Asphalt circulating ring
            AppendAnnulus(asphaltBuf, c, innerR - 0.1f, outerR + 0.15f, AsphaltY, segs);

            // Center island curb apron (9.4 .. 10.0), grass mound (3.6 .. 9.45), central plaza (0 .. 3.65)
            AppendAnnulus(curbBuf, c, 9.4f, innerR, CurbHeight + 0.01f, segs);
            AppendCylindricalWall(curbBuf, c, innerR, AsphaltY, CurbHeight + 0.01f, segs, outwardNormal: true);
            AppendAnnulus(grassBuf, c, 3.55f, 9.45f, 0.22f, segs);
            AppendAnnulus(sidewalkBuf, c, 0f, 3.65f, 0.24f, 32);

            // Circulating lane edge markings
            AppendAnnulus(markWhiteBuf, c, innerR + 0.16f, innerR + 0.30f, MarkingY, segs);

            // Outer roundabout curb & sidewalk between the 4 arm mouths
            List<JunctionArmInfo> arms = GatherJunctionArms(graph, rbNode);
            if (arms.Count > 0)
            {
                for (int k = 0; k < arms.Count; k++)
                {
                    JunctionArmInfo a = arms[k];
                    JunctionArmInfo b = arms[(k + 1) % arms.Count];

                    float halfMouthRadA = Mathf.Asin(Mathf.Clamp((a.halfRoadWidth + 0.2f) / outerR, 0f, 0.9f));
                    float halfMouthRadB = Mathf.Asin(Mathf.Clamp((b.halfRoadWidth + 0.2f) / outerR, 0f, 0.9f));

                    float startAng = a.angleRad + halfMouthRadA;
                    float endAng = b.angleRad - halfMouthRadB;
                    while (endAng <= startAng)
                    {
                        endAng += Mathf.PI * 2f;
                    }

                    if (endAng - startAng > 0.08f)
                    {
                        int arcSteps = Mathf.Max(6, Mathf.CeilToInt((endAng - startAng) * 16f));
                        Vector3[] arcPts = new Vector3[arcSteps + 1];
                        for (int s = 0; s <= arcSteps; s++)
                        {
                            float ang = Mathf.Lerp(startAng, endAng, (float)s / arcSteps);
                            arcPts[s] = new Vector3(c.x + outerR * Mathf.Cos(ang), 0f, c.z + outerR * Mathf.Sin(ang));
                        }

                        // Curb & sidewalk on outer edge (normal points outward from roundabout, so "left" of CCW arc is inward, "right" is outward!)
                        AppendCurbAndSidewalkStripFromEdge(curbBuf, sidewalkBuf, arcPts, outwardIsRight: true);

                        // Outer white edge marking inside asphalt ring
                        AppendAnnulusArc(markWhiteBuf, c, outerR - 0.30f, outerR - 0.16f, startAng, endAng, MarkingY, arcSteps);
                    }
                }
            }
        }

        private static void BuildSignalizedIntersectionDeck(
            RoadGraph graph,
            IntersectionNode node,
            MeshBuilderBuffer asphaltBuf,
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf)
        {
            List<JunctionArmInfo> arms = GatherJunctionArms(graph, node);
            if (arms.Count < 2)
            {
                return;
            }

            List<Vector3> perimeter = new List<Vector3>(arms.Count * 10);

            for (int k = 0; k < arms.Count; k++)
            {
                JunctionArmInfo a = arms[k];
                JunctionArmInfo b = arms[(k + 1) % arms.Count];

                perimeter.Add(a.trailingCorner);
                perimeter.Add(a.leadingCorner);

                // Compute curved curb return from a.leadingCorner to b.trailingCorner
                float angleSpan = b.angleRad - a.angleRad;
                while (angleSpan <= 0f)
                {
                    angleSpan += Mathf.PI * 2f;
                }

                Vector3 p0 = a.leadingCorner;
                Vector3 p2 = b.trailingCorner;
                Vector3[] cornerCurve;

                if (angleSpan > 2.40f)
                {
                    // Flat side of a T-junction: straight curb/sidewalk across the top
                    cornerCurve = new[] { p0, Vector3.Lerp(p0, p2, 0.5f), p2 };
                }
                else
                {
                    // Quadratic Bezier fillet along inward arm tangents (-a.outwardDir, -b.outwardDir)
                    Vector3 t0 = -a.outwardDir;
                    Vector3 t1 = -b.outwardDir;
                    Vector3 controlPt = ComputeLineIntersectionXZ(p0, t0, p2, t1);
                    float maxDist = Vector3.Distance(p0, p2) * 1.15f;
                    if (Vector3.Distance(controlPt, p0) > maxDist || Vector3.Distance(controlPt, p2) > maxDist)
                    {
                        Vector3 mid = (p0 + p2) * 0.5f;
                        Vector3 toCenter = (node.centerPosition - mid);
                        toCenter.y = 0f;
                        controlPt = mid + toCenter.normalized * (Vector3.Distance(p0, p2) * 0.25f);
                    }

                    const int filletSteps = 7;
                    cornerCurve = new Vector3[filletSteps + 1];
                    for (int s = 0; s <= filletSteps; s++)
                    {
                        float u = (float)s / filletSteps;
                        float inv = 1f - u;
                        cornerCurve[s] = inv * inv * p0 + 2f * inv * u * controlPt + u * u * p2;
                    }
                }

                for (int s = 1; s < cornerCurve.Length - 1; s++)
                {
                    perimeter.Add(cornerCurve[s]);
                }

                // Extrude curb & sidewalk along the corner curve (moving CCW around junction: outside is to the RIGHT of curve tangent? Let's check!)
                // From a.leadingCorner to b.trailingCorner moves CCW around node.centerPosition;
                // tangent points CCW, so right-hand vector points OUTWARD away from junction center!
                AppendCurbAndSidewalkStripFromEdge(curbBuf, sidewalkBuf, cornerCurve, outwardIsRight: true);
            }

            // Triangulate star-convex intersection asphalt deck around node.centerPosition
            Vector3 center = new Vector3(node.centerPosition.x, AsphaltY, node.centerPosition.z);
            for (int p = 0; p < perimeter.Count; p++)
            {
                Vector3 v1 = perimeter[p];
                Vector3 v2 = perimeter[(p + 1) % perimeter.Count];
                v1.y = AsphaltY;
                v2.y = AsphaltY;
                asphaltBuf.AddTriangle(center, v2, v1, Vector3.up);
            }
        }

        private static void BuildApproachMarkings(IntersectionNode node, MeshBuilderBuffer markWhiteBuf)
        {
            if (node.incomingLanes == null || node.incomingLanes.Count == 0)
            {
                return;
            }

            for (int i = 0; i < node.incomingLanes.Count; i++)
            {
                LaneSegment lane = node.incomingLanes[i];
                if (lane == null || lane.TotalLength < 3.0f)
                {
                    continue;
                }

                Vector3 endPos = lane.EndPoint;
                Vector3 endTan = FlatNormalized(lane.EndTangent);
                Vector3 right = new Vector3(endTan.z, 0f, -endTan.x);

                // Stop bar (solid white) for signalized junctions, Yield bar (dashed) for RB_1
                if (node.isSignalized)
                {
                    Vector3 barCenter = endPos - endTan * 0.55f;
                    AddCenteredOrientedQuad(markWhiteBuf, barCenter, endTan, right, lane.laneWidth - 0.35f, 0.45f, MarkingY);
                }
                else if (node.intersectionType == IntersectionType.Roundabout)
                {
                    Vector3 barCenter = endPos - endTan * 0.60f;
                    float half = (lane.laneWidth - 0.4f) * 0.5f;
                    for (float x = -half + 0.3f; x <= half - 0.2f; x += 0.78f)
                    {
                        AddCenteredOrientedQuad(markWhiteBuf, barCenter + right * x, endTan, right, 0.42f, 0.45f, MarkingY);
                    }
                }

                // Directional lane arrow ~10.5 m before stop bar
                if (lane.TotalLength >= 15.0f)
                {
                    lane.SampleAtDistance(lane.TotalLength - 10.5f, out Vector3 arrowPos, out Vector3 arrowTan);
                    arrowTan = FlatNormalized(arrowTan);
                    Vector3 arrowRight = new Vector3(arrowTan.z, 0f, -arrowTan.x);
                    DetermineLaneTurns(node, lane, out bool hasStraight, out bool hasLeft, out bool hasRight);
                    AddLaneTurnArrow(markWhiteBuf, arrowPos, arrowTan, arrowRight, hasStraight, hasLeft, hasRight, MarkingY);
                }

                // Zebra crosswalk just past the stop bar (signalized) or just outside yield bar (RB_1)
                if (node.isSignalized)
                {
                    Vector3 xwalkCenter = endPos + endTan * 1.15f;
                    float span = lane.laneWidth - 0.25f;
                    float startX = -span * 0.5f + 0.32f;
                    for (float x = startX; x <= span * 0.5f - 0.25f; x += 0.85f)
                    {
                        AddCenteredOrientedQuad(markWhiteBuf, xwalkCenter + right * x, endTan, right, 0.42f, 2.35f, MarkingY);
                    }
                }
                else if (node.intersectionType == IntersectionType.Roundabout)
                {
                    Vector3 xwalkCenter = endPos - endTan * 2.25f;
                    float span = lane.laneWidth - 0.25f;
                    float startX = -span * 0.5f + 0.32f;
                    for (float x = startX; x <= span * 0.5f - 0.25f; x += 0.85f)
                    {
                        AddCenteredOrientedQuad(markWhiteBuf, xwalkCenter + right * x, endTan, right, 0.42f, 2.10f, MarkingY);
                    }
                }
            }

            // Also draw crosswalk stripes across outgoing lanes at signalized junctions and RB_1 so every pedestrian crossing is zebra-striped
            if ((node.isSignalized || node.intersectionType == IntersectionType.Roundabout) && node.outgoingLanes != null)
            {
                for (int i = 0; i < node.outgoingLanes.Count; i++)
                {
                    LaneSegment lane = node.outgoingLanes[i];
                    if (lane == null || lane.TotalLength < 3.0f)
                    {
                        continue;
                    }

                    Vector3 startPos = lane.StartPoint;
                    Vector3 startTan = FlatNormalized(lane.StartTangent);
                    Vector3 right = new Vector3(startTan.z, 0f, -startTan.x);
                    Vector3 xwalkCenter = node.isSignalized
                        ? (startPos - startTan * 1.15f)
                        : (startPos + startTan * 1.85f);
                    float stripeLen = node.isSignalized ? 2.35f : 2.10f;
                    float span = lane.laneWidth - 0.25f;
                    float startX = -span * 0.5f + 0.32f;
                    for (float x = startX; x <= span * 0.5f - 0.25f; x += 0.85f)
                    {
                        AddCenteredOrientedQuad(markWhiteBuf, xwalkCenter + right * x, startTan, right, 0.42f, stripeLen, MarkingY);
                    }
                }
            }
        }

        private static void PlaceCorridorFlowArrows(MeshBuilderBuffer markWhiteBuf, CorridorSegmentData cor)
        {
            float y = MarkingY + 0.001f;
            PlaceLaneFlowArrows(markWhiteBuf, cor.forwardLanes, 32.0f, 0, 2, y);
            PlaceLaneFlowArrows(markWhiteBuf, cor.reverseLanes, 32.0f, 0, 2, y);
        }

        private static void PlaceOneWaySurfaceArrows(MeshBuilderBuffer markWhiteBuf, CorridorSegmentData cor)
        {
            float y = MarkingY + 0.001f;
            PlaceLaneFlowArrows(markWhiteBuf, cor.forwardLanes, 24.0f, 1, 4, y);
        }

        private static void PlaceLaneFlowArrows(
            MeshBuilderBuffer markWhiteBuf,
            List<LaneSegment> lanes,
            float spacingMeters,
            int minArrows,
            int maxArrows,
            float y)
        {
            if (lanes == null)
            {
                return;
            }

            for (int l = 0; l < lanes.Count; l++)
            {
                LaneSegment lane = lanes[l];
                if (lane == null)
                {
                    continue;
                }

                // Reserve a strict 20.5 m clear zone before the stop bar so mid-block flow arrows
                // NEVER overlap the junction approach turn arrow placed at TotalLength - 10.5 m.
                float minDist = 9.0f;
                float maxDist = lane.TotalLength - 20.5f;
                float usableSpan = maxDist - minDist;
                if (usableSpan < 6.0f)
                {
                    continue;
                }

                int maxBySpacing = Mathf.Max(1, Mathf.FloorToInt(usableSpan / Mathf.Max(14.0f, spacingMeters)) + 1);
                int arrowCount = Mathf.Clamp(Mathf.Min(maxBySpacing, Mathf.FloorToInt(usableSpan / spacingMeters) + 1), minArrows, maxArrows);
                if (arrowCount <= 0)
                {
                    continue;
                }

                for (int k = 0; k < arrowCount; k++)
                {
                    float frac = (k + 0.5f) / arrowCount;
                    float dist = Mathf.Lerp(minDist, maxDist, frac);
                    lane.SampleAtDistance(dist, out Vector3 pos, out Vector3 tan);
                    tan = FlatNormalized(tan);
                    Vector3 right = new Vector3(tan.z, 0f, -tan.x);

                    // Sleek elongated directional flow arrow (tapered chevron head + clean shaft)
                    AddArrowQuad(markWhiteBuf, pos, tan, right, -0.13f, 0.13f, -1.45f, 0.38f, y);
                    AddStraightArrowHead(markWhiteBuf, pos, tan, right, 1.55f, 0.18f, 0.38f, 0.54f, 0.13f, y);
                }
            }
        }

        private static void AddLaneTurnArrow(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            bool straight,
            bool left,
            bool rightTurn,
            float y)
        {
            if (!straight && !left && !rightTurn)
            {
                straight = true;
            }

            if (straight)
            {
                // Full straight shaft (0.28 m wide) seamlessly joined to notched MUTCD arrowhead
                AddArrowQuad(buf, center, fwd, right, -0.14f, 0.14f, -1.60f, 0.45f, y);
                AddStraightArrowHead(buf, center, fwd, right, 1.65f, 0.25f, 0.45f, 0.58f, 0.14f, y);

                if (left)
                {
                    AddCombinedTurnBranch(buf, center, fwd, right, -1f, y);
                }

                if (rightTurn)
                {
                    AddCombinedTurnBranch(buf, center, fwd, right, 1f, y);
                }

                return;
            }

            // Pure Left / Pure Right (or dual Left+Right fork without straight): shared stem + smooth 90 deg curved bend
            AddArrowQuad(buf, center, fwd, right, -0.14f, 0.14f, -1.55f, -0.25f, y);

            if (left)
            {
                AddPureTurnArm(buf, center, fwd, right, -1f, y);
            }

            if (rightTurn)
            {
                AddPureTurnArm(buf, center, fwd, right, 1f, y);
            }
        }

        private static void AddPureTurnArm(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            float sideSign,
            float y)
        {
            // Smooth 3-segment bend (0 -> 30 -> 60 -> 90 deg) from (0, -0.25) to (sideSign * 0.68, +0.45) + short neck
            const float rx = 0.68f;
            const float rz = 0.70f;
            const float startZ = -0.25f;
            Vector2[] spine =
            {
                new Vector2(0f, startZ - 0.04f),
                new Vector2(0f, startZ),
                new Vector2(sideSign * rx * (1f - Mathf.Cos(30f * Mathf.Deg2Rad)), startZ + rz * Mathf.Sin(30f * Mathf.Deg2Rad)),
                new Vector2(sideSign * rx * (1f - Mathf.Cos(60f * Mathf.Deg2Rad)), startZ + rz * Mathf.Sin(60f * Mathf.Deg2Rad)),
                new Vector2(sideSign * rx, startZ + rz),
                new Vector2(sideSign * 0.76f, startZ + rz)
            };

            AddMiteredRibbon2D(buf, center, fwd, right, spine, 0.14f, y);

            // Crisp lateral arrowhead with zero protruding top stub
            Vector3 tip = ArrowPt(center, fwd, right, sideSign * 1.28f, 0.45f, y);
            Vector3 topWing = ArrowPt(center, fwd, right, sideSign * 0.58f, 0.45f + 0.46f, y);
            Vector3 botWing = ArrowPt(center, fwd, right, sideSign * 0.58f, 0.45f - 0.46f, y);
            Vector3 topInner = ArrowPt(center, fwd, right, sideSign * 0.76f, 0.45f + 0.14f, y);
            Vector3 botInner = ArrowPt(center, fwd, right, sideSign * 0.76f, 0.45f - 0.14f, y);

            buf.AddTriangle(topWing, tip, topInner, Vector3.up);
            buf.AddTriangle(topInner, tip, botInner, Vector3.up);
            buf.AddTriangle(botInner, tip, botWing, Vector3.up);
        }

        private static void AddCombinedTurnBranch(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            float sideSign,
            float y)
        {
            // Clean lower-stem branch that curves neatly outward without touching the straight arrowhead
            Vector2 b0 = new Vector2(0f, -0.78f);
            Vector2 b1 = new Vector2(sideSign * 0.38f, -0.42f);
            Vector2 b2 = new Vector2(sideSign * 0.78f, -0.18f);
            Vector2 tip2D = new Vector2(sideSign * 1.24f, -0.02f);

            Vector2 headDir = (tip2D - b2).normalized;
            Vector2 b3 = b2 + headDir * 0.06f;

            Vector2[] spine = { b0, b1, b2, b3 };
            AddMiteredRibbon2D(buf, center, fwd, right, spine, 0.11f, y);

            Vector2 upperPerp = new Vector2(-sideSign * Mathf.Abs(headDir.y), Mathf.Abs(headDir.x));
            Vector2 wingBackCenter = b3 - headDir * 0.12f;

            Vector3 tip = ArrowPt(center, fwd, right, tip2D.x, tip2D.y, y);
            Vector2 uw = wingBackCenter + upperPerp * 0.34f;
            Vector2 lw = wingBackCenter - upperPerp * 0.34f;
            Vector2 ui = b3 + upperPerp * 0.11f;
            Vector2 li = b3 - upperPerp * 0.11f;

            Vector3 upperWing = ArrowPt(center, fwd, right, uw.x, uw.y, y);
            Vector3 lowerWing = ArrowPt(center, fwd, right, lw.x, lw.y, y);
            Vector3 upperInner = ArrowPt(center, fwd, right, ui.x, ui.y, y);
            Vector3 lowerInner = ArrowPt(center, fwd, right, li.x, li.y, y);

            buf.AddTriangle(upperWing, tip, upperInner, Vector3.up);
            buf.AddTriangle(upperInner, tip, lowerInner, Vector3.up);
            buf.AddTriangle(lowerInner, tip, lowerWing, Vector3.up);
        }

        private static void AddStraightArrowHead(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            float tipZ,
            float wingBackZ,
            float innerNotchZ,
            float wingHalfWidth,
            float shaftHalfWidth,
            float y)
        {
            Vector3 tip = ArrowPt(center, fwd, right, 0f, tipZ, y);
            Vector3 leftWing = ArrowPt(center, fwd, right, -wingHalfWidth, wingBackZ, y);
            Vector3 rightWing = ArrowPt(center, fwd, right, wingHalfWidth, wingBackZ, y);
            Vector3 leftInner = ArrowPt(center, fwd, right, -shaftHalfWidth, innerNotchZ, y);
            Vector3 rightInner = ArrowPt(center, fwd, right, shaftHalfWidth, innerNotchZ, y);

            buf.AddTriangle(leftWing, tip, leftInner, Vector3.up);
            buf.AddTriangle(leftInner, tip, rightInner, Vector3.up);
            buf.AddTriangle(rightInner, tip, rightWing, Vector3.up);
        }

        private static void AddArrowQuad(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            float xMin,
            float xMax,
            float zMin,
            float zMax,
            float y)
        {
            Vector3 v0 = ArrowPt(center, fwd, right, xMin, zMin, y);
            Vector3 v1 = ArrowPt(center, fwd, right, xMin, zMax, y);
            Vector3 v2 = ArrowPt(center, fwd, right, xMax, zMax, y);
            Vector3 v3 = ArrowPt(center, fwd, right, xMax, zMin, y);
            buf.AddQuad(v0, v1, v2, v3, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
        }

        private static void AddMiteredRibbon2D(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            Vector2[] spine,
            float halfWidth,
            float y)
        {
            if (spine == null || spine.Length < 2)
            {
                return;
            }

            int count = spine.Length;
            Vector3[] leftPts = new Vector3[count];
            Vector3[] rightPts = new Vector3[count];

            for (int i = 0; i < count; i++)
            {
                Vector2 tIn = i > 0 ? (spine[i] - spine[i - 1]).normalized : (spine[1] - spine[0]).normalized;
                Vector2 tOut = i < count - 1 ? (spine[i + 1] - spine[i]).normalized : (spine[count - 1] - spine[count - 2]).normalized;
                Vector2 tAvg = (tIn + tOut);
                if (tAvg.sqrMagnitude < 1e-6f)
                {
                    tAvg = tOut;
                }
                else
                {
                    tAvg.Normalize();
                }

                // 2D right normal of tangent (tx, tz) in (xRight, zFwd) space is (tz, -tx)
                Vector2 miterNorm = new Vector2(tAvg.y, -tAvg.x);
                Vector2 refNorm = new Vector2(tOut.y, -tOut.x);
                float cosAngle = Mathf.Max(0.5f, Vector2.Dot(miterNorm, refNorm));
                float miterHalfW = halfWidth / cosAngle;

                Vector2 l2 = spine[i] - miterNorm * miterHalfW;
                Vector2 r2 = spine[i] + miterNorm * miterHalfW;
                leftPts[i] = ArrowPt(center, fwd, right, l2.x, l2.y, y);
                rightPts[i] = ArrowPt(center, fwd, right, r2.x, r2.y, y);
            }

            for (int i = 0; i < count - 1; i++)
            {
                buf.AddQuad(leftPts[i], leftPts[i + 1], rightPts[i + 1], rightPts[i],
                    Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
            }
        }

        private static Vector3 ArrowPt(Vector3 center, Vector3 fwd, Vector3 right, float xRight, float zFwd, float y)
        {
            return new Vector3(
                center.x + right.x * xRight + fwd.x * zFwd,
                y,
                center.z + right.z * xRight + fwd.z * zFwd);
        }

        private static void DetermineLaneTurns(
            IntersectionNode node,
            LaneSegment lane,
            out bool hasStraight,
            out bool hasLeft,
            out bool hasRight)
        {
            hasStraight = false;
            hasLeft = false;
            hasRight = false;

            if (node == null || lane == null)
            {
                return;
            }

            for (int i = 0; i < lane.outgoingConnectors.Count; i++)
            {
                JunctionConnector c = lane.outgoingConnectors[i];
                if (c == null)
                {
                    continue;
                }

                switch (c.turnType)
                {
                    case TurnType.Straight: hasStraight = true; break;
                    case TurnType.Left: hasLeft = true; break;
                    case TurnType.Right: hasRight = true; break;
                }
            }
        }

        private static List<JunctionArmInfo> GatherJunctionArms(RoadGraph graph, IntersectionNode node)
        {
            List<JunctionArmInfo> arms = new List<JunctionArmInfo>(6);
            if (graph.corridors == null)
            {
                return arms;
            }

            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.trimmedCenterlinePoints == null || cor.trimmedCenterlinePoints.Length < 2)
                {
                    continue;
                }

                Vector3 mouth = Vector3.zero;
                Vector3 outward = Vector3.zero;
                bool matches = false;

                if (cor.fromNodeId == node.nodeId)
                {
                    mouth = cor.trimmedCenterlinePoints[0];
                    outward = FlatNormalized(cor.trimmedCenterlinePoints[1] - cor.trimmedCenterlinePoints[0]);
                    matches = true;
                }
                else if (cor.toNodeId == node.nodeId)
                {
                    int last = cor.trimmedCenterlinePoints.Length - 1;
                    mouth = cor.trimmedCenterlinePoints[last];
                    outward = FlatNormalized(cor.trimmedCenterlinePoints[last - 1] - cor.trimmedCenterlinePoints[last]);
                    matches = true;
                }

                if (!matches)
                {
                    continue;
                }

                Vector3 right = new Vector3(outward.z, 0f, -outward.x);
                float halfW = cor.roadWidth * 0.5f;
                float angle = Mathf.Atan2(mouth.z - node.centerPosition.z, mouth.x - node.centerPosition.x);

                arms.Add(new JunctionArmInfo
                {
                    angleRad = angle,
                    mouthCenter = mouth,
                    outwardDir = outward,
                    rightDir = right,
                    halfRoadWidth = halfW,
                    trailingCorner = mouth + right * halfW,
                    leadingCorner = mouth - right * halfW
                });
            }

            arms.Sort((a, b) => a.angleRad.CompareTo(b.angleRad));
            return arms;
        }

        private static void PlaceRoundaboutIslandProps(RoadGraph graph, SmartCityAssetBundle assets, Transform propsRoot)
        {
            IntersectionNode rb = graph.GetIntersection("RB_1");
            if (rb == null)
            {
                return;
            }

            Vector3 c = rb.centerPosition;

            // Grand Central Smart City Landmark Plaza (tiered pedestal + fountain basin + sculptural spire)
            GameObject monumentRoot = new GameObject("RB1_CentralLandmark");
            monumentRoot.transform.SetParent(propsRoot, false);
            monumentRoot.transform.position = new Vector3(c.x, 0.24f, c.z);

            CreateVisualPrimitive("PlazaStepBase", PrimitiveType.Cylinder, monumentRoot.transform,
                new Vector3(0f, 0.14f, 0f), new Vector3(5.6f, 0.14f, 5.6f), assets.curb);
            CreateVisualPrimitive("FountainRim", PrimitiveType.Cylinder, monumentRoot.transform,
                new Vector3(0f, 0.36f, 0f), new Vector3(4.2f, 0.22f, 4.2f), assets.buildingTrim);
            CreateVisualPrimitive("FountainWater", PrimitiveType.Cylinder, monumentRoot.transform,
                new Vector3(0f, 0.44f, 0f), new Vector3(3.7f, 0.08f, 3.7f), assets.waterSurface, false);
            CreateVisualPrimitive("PedestalCore", PrimitiveType.Cylinder, monumentRoot.transform,
                new Vector3(0f, 0.95f, 0f), new Vector3(1.55f, 0.65f, 1.55f), assets.buildingTrim);
            CreateVisualPrimitive("ObeliskShaft", PrimitiveType.Cube, monumentRoot.transform,
                new Vector3(0f, 3.45f, 0f), new Vector3(0.72f, 4.2f, 0.72f), assets.buildingFacades[0]);
            CreateVisualPrimitive("ObeliskAccentBand", PrimitiveType.Cube, monumentRoot.transform,
                new Vector3(0f, 4.6f, 0f), new Vector3(0.86f, 0.28f, 0.86f), assets.buildingWindow, false);
            CreateVisualPrimitive("ObeliskSpire", PrimitiveType.Cylinder, monumentRoot.transform,
                new Vector3(0f, 6.2f, 0f), new Vector3(0.16f, 1.15f, 0.16f), assets.buildingTrim);
            CreateVisualPrimitive("SpireCrownOrb", PrimitiveType.Sphere, monumentRoot.transform,
                new Vector3(0f, 7.45f, 0f), new Vector3(0.55f, 0.55f, 0.55f), assets.buildingWindow, false);

            // 8 lush ornamental trees + 8 small accent bushes around the grass ring
            for (int i = 0; i < 8; i++)
            {
                float ang = (i * 45f + 22.5f) * Mathf.Deg2Rad;
                float r = (i % 2 == 0) ? 7.2f : 6.2f;
                float scale = (i % 2 == 0) ? 1.05f : 0.85f;
                Vector3 treePos = new Vector3(c.x + r * Mathf.Cos(ang), 0.22f, c.z + r * Mathf.Sin(ang));
                InstantiateProp(assets.treePrefab, propsRoot, $"RB1_Tree_{i}", treePos, Quaternion.Euler(0f, i * 53f, 0f), Vector3.one * scale);

                float bAng = (i * 45f + 8.0f) * Mathf.Deg2Rad;
                float bR = (i % 2 == 0) ? 5.6f : 8.1f;
                float bScale = (i % 2 == 0) ? 0.92f : 0.78f;
                Vector3 bushPos = new Vector3(c.x + bR * Mathf.Cos(bAng), 0.22f, c.z + bR * Mathf.Sin(bAng));
                InstantiateProp(assets.bushPrefab, propsRoot, $"RB1_Bush_{i}", bushPos, Quaternion.Euler(0f, i * 67f, 0f), Vector3.one * bScale);
            }

            // 8 flower planters + 4 plaza benches + 4 ornamental plaza lights
            for (int i = 0; i < 8; i++)
            {
                float pAng = (i * 45f) * Mathf.Deg2Rad;
                Vector3 planterPos = new Vector3(c.x + 4.8f * Mathf.Cos(pAng), 0.22f, c.z + 4.8f * Mathf.Sin(pAng));
                InstantiateProp(assets.planterPrefab, propsRoot, $"RB1_Planter_{i}", planterPos, Quaternion.Euler(0f, i * 45f, 0f), Vector3.one);

                if (i % 2 == 0)
                {
                    Vector3 radialOut = new Vector3(Mathf.Cos(pAng), 0f, Mathf.Sin(pAng));
                    Vector3 benchPos = new Vector3(c.x + 3.4f * radialOut.x, 0.24f, c.z + 3.4f * radialOut.z);
                    InstantiateProp(assets.streetBenchPrefab, propsRoot, $"RB1_Bench_{i / 2}", benchPos, Quaternion.LookRotation(radialOut, Vector3.up), Vector3.one);

                    Vector3 lampPos = new Vector3(c.x + 8.3f * radialOut.x, 0.22f, c.z + 8.3f * radialOut.z);
                    InstantiateProp(assets.streetLightPrefab, propsRoot, $"RB1_Lamp_{i / 2}", lampPos, Quaternion.LookRotation(new Vector3(-radialOut.z, 0f, radialOut.x), Vector3.up), Vector3.one * 0.90f);
                }
            }
        }

        private static void PlaceStreetLightsAndSignsAndFurniture(
            RoadGraph graph,
            SmartCityAssetBundle assets,
            Transform propsRoot)
        {
            if (graph.corridors == null)
            {
                return;
            }

            int lightCounter = 0;
            int treeCounter = 0;
            int benchCounter = 0;
            int planterCounter = 0;
            int shelterCounter = 0;

            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.trimmedCenterlinePoints == null || cor.trimmedCenterlinePoints.Length < 2)
                {
                    continue;
                }

                float[] cumLens = new float[cor.trimmedCenterlinePoints.Length];
                Vector3[] tangents = new Vector3[cor.trimmedCenterlinePoints.Length];
                RoadSplineUtility.BuildArcLengthTableFromPolyline(cor.trimmedCenterlinePoints, cumLens, tangents);
                float totalLen = RoadSplineUtility.TotalLength(cumLens);
                if (totalLen < 16.0f)
                {
                    continue;
                }

                float halfW = cor.roadWidth * 0.5f;
                float curbPropOffset = halfW + CurbWidth + 0.65f;
                float outerSidewalkOffset = halfW + CurbWidth + SidewalkWidth - 0.50f;

                // Streetlights every ~20 m along corridors + richer sidewalk trees, planters & benches
                int lightCount = Mathf.Max(2, Mathf.FloorToInt((totalLen - 10f) / 20.0f));
                for (int i = 0; i < lightCount; i++)
                {
                    float dist = Mathf.Lerp(8.0f, totalLen - 8.0f, lightCount == 1 ? 0.5f : (float)i / (lightCount - 1));
                    RoadSplineUtility.SampleAtDistance(cor.trimmedCenterlinePoints, cumLens, dist, out Vector3 pos, out Vector3 tan, tangents);
                    tan = FlatNormalized(tan);
                    Vector3 right = new Vector3(tan.z, 0f, -tan.x);

                    bool rightSide = (i % 2 == 0) || cor.isOneWay;
                    float sideSign = rightSide ? 1f : -1f;
                    Vector3 lightPos = pos + right * (sideSign * curbPropOffset);
                    lightPos.y = SidewalkHeight;

                    if (IsNearAnyIntersection(graph, lightPos, 3.8f) || IsNearAnyDriveway(lightPos, 2.2f))
                    {
                        continue;
                    }

                    Quaternion rot = Quaternion.LookRotation(rightSide ? tan : -tan, Vector3.up);
                    InstantiateProp(assets.streetLightPrefab, propsRoot, $"StreetLight_{lightCounter++:D3}", lightPos, rot, Vector3.one);

                    // Sidewalk trees on opposite sidewalk for lush avenues
                    Vector3 treePos = pos - right * (sideSign * outerSidewalkOffset);
                    treePos.y = SidewalkHeight;
                    if (!IsNearAnyIntersection(graph, treePos, 5.5f) && !IsInsideAnyRoadClearance(graph, treePos, 1.8f, cor.corridorId) && !IsNearAnyDriveway(treePos, 2.2f))
                    {
                        float tScale = 0.84f + (treeCounter % 3) * 0.10f;
                        InstantiateProp(assets.treePrefab, propsRoot, $"SidewalkTree_{treeCounter++:D3}", treePos, Quaternion.Euler(0f, treeCounter * 47f, 0f), Vector3.one * tScale);

                        // Small low accent bush tucked along outer sidewalk edge beside every other tree
                        if (assets.bushPrefab != null && (treeCounter % 2 == 0))
                        {
                            Vector3 bushPos = treePos + tan * 1.55f - right * (sideSign * 0.20f);
                            bushPos.y = SidewalkHeight;
                            if (!IsNearAnyIntersection(graph, bushPos, 5.5f) && !IsInsideAnyRoadClearance(graph, bushPos, 1.8f, cor.corridorId) && !IsNearAnyDriveway(bushPos, 2.2f))
                            {
                                float bScale = 0.68f + (treeCounter % 3) * 0.09f;
                                InstantiateProp(assets.bushPrefab, propsRoot, $"SidewalkBush_{treeCounter:D3}", bushPos, Quaternion.Euler(0f, treeCounter * 71f, 0f), Vector3.one * bScale);
                            }
                        }
                    }

                    // Alternating planters & benches along sidewalks
                    if (i % 2 == 0 && totalLen > 28f)
                    {
                        Vector3 planterPos = pos + right * (sideSign * (halfW + CurbWidth + 1.45f)) + tan * 3.2f;
                        planterPos.y = SidewalkHeight;
                        if (!IsNearAnyIntersection(graph, planterPos, 6.0f) && !IsInsideAnyRoadClearance(graph, planterPos, 1.8f, cor.corridorId) && !IsNearAnyDriveway(planterPos, 2.2f))
                        {
                            InstantiateProp(assets.planterPrefab, propsRoot, $"SidewalkPlanter_{planterCounter++:D3}", planterPos, Quaternion.LookRotation(tan, Vector3.up), Vector3.one * 0.85f);
                        }
                    }
                    else if (totalLen > 32f)
                    {
                        Vector3 benchPos = pos - right * (sideSign * (halfW + CurbWidth + 1.45f)) - tan * 3.0f;
                        benchPos.y = SidewalkHeight;
                        if (!IsNearAnyIntersection(graph, benchPos, 6.5f) && !IsInsideAnyRoadClearance(graph, benchPos, 1.8f, cor.corridorId) && !IsNearAnyDriveway(benchPos, 2.2f))
                        {
                            Quaternion benchRot = Quaternion.LookRotation(rightSide ? right : -right, Vector3.up);
                            InstantiateProp(assets.streetBenchPrefab, propsRoot, $"Bench_{benchCounter++:D2}", benchPos, benchRot, Vector3.one);
                        }
                    }
                }

                // Modern glass transit bus shelters along wide 2-lane arterials
                if (!cor.isOneWay && cor.lanesPerDirection >= 2 && totalLen >= 34f)
                {
                    float midDist = totalLen * 0.5f;
                    RoadSplineUtility.SampleAtDistance(cor.trimmedCenterlinePoints, cumLens, midDist, out Vector3 midPos, out Vector3 midTan, tangents);
                    midTan = FlatNormalized(midTan);
                    Vector3 midRight = new Vector3(midTan.z, 0f, -midTan.x);
                    Vector3 shelterPos = midPos + midRight * (halfW + CurbWidth + 1.35f);
                    shelterPos.y = SidewalkHeight;
                    if (!IsNearAnyIntersection(graph, shelterPos, 7.0f) && !IsInsideAnyRoadClearance(graph, shelterPos, 1.6f, cor.corridorId) && !IsNearAnyDriveway(shelterPos, 2.6f))
                    {
                        CreateBusShelter($"BusShelter_{shelterCounter++:D2}", propsRoot, shelterPos, Quaternion.LookRotation(-midRight, Vector3.up), assets);
                    }
                }

                // One-Way Signs on all 4 one-way corridors
                if (cor.isOneWay && totalLen >= 18f)
                {
                    float[] signFracs = { 0.22f, 0.72f };
                    for (int s = 0; s < signFracs.Length; s++)
                    {
                        float d = totalLen * signFracs[s];
                        RoadSplineUtility.SampleAtDistance(cor.trimmedCenterlinePoints, cumLens, d, out Vector3 pos, out Vector3 tan, tangents);
                        tan = FlatNormalized(tan);
                        Vector3 right = new Vector3(tan.z, 0f, -tan.x);
                        Vector3 signPos = pos + right * (halfW + CurbWidth + 0.55f);
                        signPos.y = SidewalkHeight;
                        if (!IsNearAnyDriveway(signPos, 2.2f))
                        {
                            Quaternion signRot = Quaternion.LookRotation(-right, Vector3.up);
                            InstantiateProp(assets.roadSignOneWayPrefab, propsRoot, $"Sign_OneWay_{cor.corridorId}_{s}", signPos, signRot, Vector3.one);
                        }
                    }
                }
            }

            // Yield Signs on every RB_1 incoming entry lane
            IntersectionNode rbNode = graph.GetIntersection("RB_1");
            if (rbNode != null && rbNode.incomingLanes != null)
            {
                for (int i = 0; i < rbNode.incomingLanes.Count; i++)
                {
                    LaneSegment lane = rbNode.incomingLanes[i];
                    if (lane == null || lane.TotalLength < 4f)
                    {
                        continue;
                    }

                    Vector3 endPos = lane.EndPoint;
                    Vector3 endTan = FlatNormalized(lane.EndTangent);
                    Vector3 right = new Vector3(endTan.z, 0f, -endTan.x);
                    // Place yield sign on the left sidewalk for Indian LHT
                    Vector3 signPos = endPos - endTan * 2.2f - right * (lane.laneWidth * 0.5f + CurbWidth + 0.55f);
                    signPos.y = SidewalkHeight;
                    Quaternion signRot = Quaternion.LookRotation(endTan, Vector3.up);
                    InstantiateProp(assets.roadSignYieldPrefab, propsRoot, $"Sign_Yield_{lane.laneId}", signPos, signRot, Vector3.one);
                }
            }
        }

        private static void CreateBusShelter(
            string objName,
            Transform parent,
            Vector3 pos,
            Quaternion rot,
            SmartCityAssetBundle assets)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = pos;
            root.transform.rotation = rot;

            // Steel frame posts + tinted glass back + sleek cantilevered canopy + bench
            CreateVisualPrimitive("Post_L", PrimitiveType.Cube, root.transform, new Vector3(-1.45f, 1.25f, -0.45f), new Vector3(0.10f, 2.5f, 0.10f), assets.buildingTrim);
            CreateVisualPrimitive("Post_R", PrimitiveType.Cube, root.transform, new Vector3(1.45f, 1.25f, -0.45f), new Vector3(0.10f, 2.5f, 0.10f), assets.buildingTrim);
            CreateVisualPrimitive("BackGlass", PrimitiveType.Cube, root.transform, new Vector3(0f, 1.25f, -0.45f), new Vector3(2.85f, 2.0f, 0.06f), assets.buildingWindow, false);
            CreateVisualPrimitive("CanopyRoof", PrimitiveType.Cube, root.transform, new Vector3(0f, 2.52f, 0.15f), new Vector3(3.35f, 0.12f, 1.45f), assets.buildingTrim);
            CreateVisualPrimitive("TransitSeat", PrimitiveType.Cube, root.transform, new Vector3(0f, 0.48f, -0.15f), new Vector3(2.2f, 0.10f, 0.42f), assets.curb);
        }

        private static void PlaceUrbanBuildings(
            RoadGraph graph,
            SmartCityAssetBundle assets,
            Transform buildingsRoot,
            List<PlannedParkingLot> plannedParkingLots)
        {
            List<ClearanceSample> roadClearances = BuildRoadClearanceSamples(graph);
            List<BuildingFootprint> placed = new List<BuildingFootprint>(200);
            System.Random rng = new System.Random(2026);

            Transform towersRoot = CreateContainer("TowersAndOffices", buildingsRoot);
            Transform shopsRoot = CreateContainer("RetailShopsAndCafes", buildingsRoot);
            Transform parkingRoot = CreateContainer("ParkingLots", buildingsRoot);
            Transform groundsRoot = CreateContainer("SportsGrounds", buildingsRoot);
            Transform parksRoot = CreateContainer("ParksAndPlazas", buildingsRoot);

            int towerCount = 0;
            int shopCount = 0;
            int parkingCount = 0;
            int sportsCount = 0;
            int parkCount = 0;

            // Pass 0: Place the 3-4 large, 100%-connected parking lots first and reserve generous clearance
            // along every driveway, road mouth, and entry/exit curve so NO building or infill ever blocks them.
            if (plannedParkingLots != null)
            {
                for (int p = 0; p < plannedParkingLots.Count; p++)
                {
                    PlannedParkingLot plan = plannedParkingLots[p];
                    placed.Add(plan.footprint);

                    roadClearances.Add(new ClearanceSample
                    {
                        pos = new Vector2(plan.roadEdgePoint.x, plan.roadEdgePoint.z),
                        minClearRadius = 6.8f
                    });
                    roadClearances.Add(new ClearanceSample
                    {
                        pos = new Vector2(plan.lotMouthPoint.x, plan.lotMouthPoint.z),
                        minClearRadius = 6.5f
                    });

                    if (plan.apronCurvePoints != null)
                    {
                        for (int k = 0; k < plan.apronCurvePoints.Length; k++)
                        {
                            roadClearances.Add(new ClearanceSample
                            {
                                pos = new Vector2(plan.apronCurvePoints[k].x, plan.apronCurvePoints[k].z),
                                minClearRadius = 6.8f
                            });
                        }
                    }

                    if (plan.entryCurvePoints != null)
                    {
                        for (int k = 0; k < plan.entryCurvePoints.Count; k++)
                        {
                            roadClearances.Add(new ClearanceSample
                            {
                                pos = new Vector2(plan.entryCurvePoints[k].x, plan.entryCurvePoints[k].z),
                                minClearRadius = 5.6f
                            });
                        }
                    }

                    if (plan.exitCurvePoints != null)
                    {
                        for (int k = 0; k < plan.exitCurvePoints.Count; k++)
                        {
                            roadClearances.Add(new ClearanceSample
                            {
                                pos = new Vector2(plan.exitCurvePoints[k].x, plan.exitCurvePoints[k].z),
                                minClearRadius = 5.6f
                            });
                        }
                    }

                    CreatePlannedParkingLotGameObject($"CityParkingLot_{parkingCount++:D2}", parkingRoot, plan, assets, rng);
                }
            }

            // Pass 1: Curated Civic Parks & Sports Grounds right beside roads (max 3 parks + 2 sports grounds, no patchy clutter)
            Vector2[] recreationSeeds =
            {
                new Vector2(-42f, 52f),
                new Vector2(44f, 54f),
                new Vector2(-44f, -66f),
                new Vector2(44f, -66f),
                new Vector2(0f, 62f)
            };

            for (int i = 0; i < recreationSeeds.Length; i++)
            {
                Vector2 seed = recreationSeeds[i];
                bool makeSports = (i % 2 == 0) && sportsCount < 2;
                if (!makeSports && parkCount >= 3)
                {
                    continue;
                }

                float halfW = makeSports ? 7.8f : 7.6f;
                float halfD = makeSports ? 5.6f : 6.6f;

                if (!TryFindOpenLotNear(seed, halfW, halfD, 14f, roadClearances, placed, 2.4f, out Vector2 lotCenter))
                {
                    continue;
                }

                if (GetDistanceToNearestRoadEdge(lotCenter, roadClearances) > 22f)
                {
                    continue;
                }

                BuildingFootprint fp = new BuildingFootprint
                {
                    center = lotCenter,
                    halfSize = new Vector2(halfW, halfD),
                    height = 0f,
                    matIndex = i,
                    hasUpperTier = false,
                    lotType = makeSports ? UrbanLotType.SportsGround : UrbanLotType.ParkPlaza,
                    yawDegrees = GetCardinalYawTowardRoad(lotCenter, roadClearances)
                };
                placed.Add(fp);

                if (makeSports)
                {
                    CreateSportsGroundGameObject($"SportsGround_{sportsCount++:D2}", groundsRoot, fp, assets);
                }
                else
                {
                    CreateParkPlazaGameObject($"ParkPlaza_{parkCount++:D2}", parksRoot, fp, assets, rng);
                }
            }

            // Pass 2: Road-Frontage Skyline Only — zero landlocked buildings/houses far from roads
            List<Vector2> candidateCenters = new List<Vector2>(280);
            for (float x = -132f; x <= 132f; x += 15.0f)
            {
                for (float z = -92f; z <= 88f; z += 15.0f)
                {
                    float jx = x + (float)(rng.NextDouble() * 2.4 - 1.2);
                    float jz = z + (float)(rng.NextDouble() * 2.4 - 1.2);
                    candidateCenters.Add(new Vector2(jx, jz));
                }
            }

            // Sort closer-to-center candidates first so downtown road-frontage towers get prime spots
            candidateCenters.Sort((a, b) => a.sqrMagnitude.CompareTo(b.sqrMagnitude));

            const int maxTowers = 30;
            const int maxShops = 10;

            for (int i = 0; i < candidateCenters.Count; i++)
            {
                if (towerCount >= maxTowers && shopCount >= maxShops)
                {
                    break;
                }

                Vector2 center = candidateCenters[i];

                // Strict road frontage check: only place buildings/shops directly accessible from a road
                float roadEdgeDist = GetDistanceToNearestRoadEdge(center, roadClearances);
                if (roadEdgeDist > 12.5f)
                {
                    continue;
                }

                float distFromCore = Vector2.Distance(center, new Vector2(0f, 4f));
                double roll = rng.NextDouble();

                UrbanLotType chosenType;
                if (shopCount < maxShops && roll < 0.24)
                {
                    chosenType = UrbanLotType.RetailShop;
                }
                else if (towerCount < maxTowers)
                {
                    chosenType = UrbanLotType.TallTower;
                }
                else
                {
                    continue;
                }

                float halfW;
                float halfD;
                if (chosenType == UrbanLotType.TallTower)
                {
                    halfW = (float)(4.8 + rng.NextDouble() * 3.0);
                    halfD = (float)(4.8 + rng.NextDouble() * 3.0);
                }
                else
                {
                    halfW = (float)(3.8 + rng.NextDouble() * 2.0);
                    halfD = (float)(3.6 + rng.NextDouble() * 1.8);
                }

                if (!CanPlaceBuilding(center, halfW, halfD, roadClearances, placed, 2.4f))
                {
                    if (chosenType == UrbanLotType.TallTower && shopCount < maxShops)
                    {
                        halfW = 3.6f;
                        halfD = 3.4f;
                        if (!CanPlaceBuilding(center, halfW, halfD, roadClearances, placed, 2.0f))
                        {
                            continue;
                        }
                        chosenType = UrbanLotType.RetailShop;
                    }
                    else
                    {
                        continue;
                    }
                }

                float yaw = GetCardinalYawTowardRoad(center, roadClearances);
                int matIdx = rng.Next(assets.buildingFacades.Length);

                if (chosenType == UrbanLotType.TallTower)
                {
                    float minH = distFromCore < 60f ? 16.0f : 12.0f;
                    float maxH = distFromCore < 60f ? 33.5f : 24.0f;
                    float height = (float)(minH + rng.NextDouble() * (maxH - minH));
                    bool hasUpper = height > 17.0f && rng.NextDouble() > 0.30;

                    BuildingFootprint fp = new BuildingFootprint
                    {
                        center = center,
                        halfSize = new Vector2(halfW, halfD),
                        height = height,
                        matIndex = matIdx,
                        hasUpperTier = hasUpper,
                        lotType = UrbanLotType.TallTower,
                        yawDegrees = yaw
                    };
                    placed.Add(fp);
                    CreateBuildingGameObject($"Tower_{towerCount++:D3}", towersRoot, fp, assets);

                    // Connected parking lots are curated in Pass 0 (3-4 large lots) so zero disconnected mini-lots spawn.
                }
                else if (chosenType == UrbanLotType.RetailShop)
                {
                    float shopH = rng.NextDouble() < 0.55
                        ? (float)(4.4 + rng.NextDouble() * 1.1)   // 1-story shop / cafe
                        : (float)(6.6 + rng.NextDouble() * 1.4);  // 2-story corner shop
                    BuildingFootprint fp = new BuildingFootprint
                    {
                        center = center,
                        halfSize = new Vector2(halfW, halfD),
                        height = shopH,
                        matIndex = matIdx,
                        hasUpperTier = false,
                        lotType = UrbanLotType.RetailShop,
                        yawDegrees = yaw
                    };
                    placed.Add(fp);
                    CreateRetailShopGameObject($"Shop_{shopCount++:D3}", shopsRoot, fp, assets, rng);
                }
                else if (chosenType == UrbanLotType.SportsGround)
                {
                    BuildingFootprint fp = new BuildingFootprint
                    {
                        center = center,
                        halfSize = new Vector2(halfW, halfD),
                        height = 0f,
                        matIndex = sportsCount,
                        hasUpperTier = false,
                        lotType = UrbanLotType.SportsGround,
                        yawDegrees = yaw
                    };
                    placed.Add(fp);
                    CreateSportsGroundGameObject($"SportsGround_{sportsCount++:D2}", groundsRoot, fp, assets);
                }
                else
                {
                    BuildingFootprint fp = new BuildingFootprint
                    {
                        center = center,
                        halfSize = new Vector2(halfW, halfD),
                        height = 0f,
                        matIndex = parkCount,
                        hasUpperTier = false,
                        lotType = UrbanLotType.ParkPlaza,
                        yawDegrees = yaw
                    };
                    placed.Add(fp);
                    CreateParkPlazaGameObject($"ParkPlaza_{parkCount++:D2}", parksRoot, fp, assets, rng);
                }
            }

            // Pass 3: Urban Landscape Infill — fill gaps between buildings, shops & parks with rocks, hedges, planters & benches
            PlaceUrbanInfillDetails(roadClearances, placed, buildingsRoot, assets, rng);
        }

        private static bool TryFindOpenLotNear(
            Vector2 seed,
            float halfW,
            float halfD,
            float searchRadius,
            List<ClearanceSample> roadClearances,
            List<BuildingFootprint> placed,
            float margin,
            out Vector2 foundCenter)
        {
            if (CanPlaceBuilding(seed, halfW, halfD, roadClearances, placed, margin))
            {
                foundCenter = seed;
                return true;
            }

            for (float r = 4f; r <= searchRadius; r += 4f)
            {
                for (int a = 0; a < 8; a++)
                {
                    float rad = a * 45f * Mathf.Deg2Rad;
                    Vector2 probe = seed + new Vector2(Mathf.Cos(rad) * r, Mathf.Sin(rad) * r);
                    if (CanPlaceBuilding(probe, halfW, halfD, roadClearances, placed, margin))
                    {
                        foundCenter = probe;
                        return true;
                    }
                }
            }

            foundCenter = seed;
            return false;
        }

        private static float GetCardinalYawTowardRoad(Vector2 center, List<ClearanceSample> roadClearances)
        {
            if (roadClearances == null || roadClearances.Count == 0)
            {
                return 0f;
            }

            float bestDistSq = float.MaxValue;
            Vector2 bestDelta = Vector2.up;
            for (int i = 0; i < roadClearances.Count; i++)
            {
                Vector2 d = roadClearances[i].pos - center;
                float sq = d.sqrMagnitude;
                if (sq < bestDistSq)
                {
                    bestDistSq = sq;
                    bestDelta = d;
                }
            }

            if (Mathf.Abs(bestDelta.x) > Mathf.Abs(bestDelta.y))
            {
                return bestDelta.x >= 0f ? 90f : 270f;
            }
            return bestDelta.y >= 0f ? 0f : 180f;
        }

        private static void GetOrientedLocalDimensions(BuildingFootprint fp, out float localW, out float localD)
        {
            bool rotated90 = Mathf.Abs(Mathf.Repeat(fp.yawDegrees, 180f) - 90f) < 1f;
            localW = (rotated90 ? fp.halfSize.y : fp.halfSize.x) * 2f;
            localD = (rotated90 ? fp.halfSize.x : fp.halfSize.y) * 2f;
        }

        private static List<ClearanceSample> BuildRoadClearanceSamples(RoadGraph graph)
        {
            List<ClearanceSample> samples = new List<ClearanceSample>(1024);

            if (graph.corridors != null)
            {
                for (int c = 0; c < graph.corridors.Count; c++)
                {
                    CorridorSegmentData cor = graph.corridors[c];
                    if (cor == null || cor.controlPoints == null || cor.controlPoints.Length < 2)
                    {
                        continue;
                    }

                    // Sample full corridor centerline densely (halfWidth + 2.25 curb/sidewalk + 1.5 building margin)
                    float clearR = cor.roadWidth * 0.5f + CurbWidth + SidewalkWidth + 1.5f;
                    const int count = 64;
                    for (int s = 0; s < count; s++)
                    {
                        float t = (float)s / (count - 1);
                        Vector3 p = RoadSplineUtility.EvaluatePosition(cor.controlPoints, t);
                        samples.Add(new ClearanceSample
                        {
                            pos = new Vector2(p.x, p.z),
                            minClearRadius = clearR
                        });
                    }
                }
            }

            if (graph.intersections != null)
            {
                for (int i = 0; i < graph.intersections.Count; i++)
                {
                    IntersectionNode node = graph.intersections[i];
                    if (node == null)
                    {
                        continue;
                    }

                    float clearR = node.intersectionType == IntersectionType.Roundabout
                        ? 19.75f + 1.5f
                        : node.clearanceRadius + 4.5f;

                    samples.Add(new ClearanceSample
                    {
                        pos = new Vector2(node.centerPosition.x, node.centerPosition.z),
                        minClearRadius = clearR
                    });
                }
            }

            if (graph.gates != null)
            {
                for (int i = 0; i < graph.gates.Count; i++)
                {
                    BoundaryGate gate = graph.gates[i];
                    if (gate == null)
                    {
                        continue;
                    }

                    samples.Add(new ClearanceSample
                    {
                        pos = new Vector2(gate.centerPosition.x, gate.centerPosition.z),
                        minClearRadius = 11.0f
                    });
                }
            }

            return samples;
        }

        private static bool CanPlaceBuilding(
            Vector2 center,
            float halfW,
            float halfD,
            List<ClearanceSample> roadClearances,
            List<BuildingFootprint> placed,
            float lotMargin)
        {
            // Keep strictly inside expanded city district bounds
            if (center.x - halfW < -148f || center.x + halfW > 148f ||
                center.y - halfD < -108f || center.y + halfD > 102f)
            {
                return false;
            }

            // Road / intersection / gate clearance (building AABB + 1.5m already baked into minClearRadius)
            for (int i = 0; i < roadClearances.Count; i++)
            {
                ClearanceSample s = roadClearances[i];
                float dx = Mathf.Max(0f, Mathf.Abs(s.pos.x - center.x) - halfW);
                float dz = Mathf.Max(0f, Mathf.Abs(s.pos.y - center.y) - halfD);
                if (dx * dx + dz * dz < s.minClearRadius * s.minClearRadius)
                {
                    return false;
                }
            }

            // Neighbor lot spacing
            for (int i = 0; i < placed.Count; i++)
            {
                BuildingFootprint b = placed[i];
                if (Mathf.Abs(b.center.x - center.x) < (b.halfSize.x + halfW + lotMargin) &&
                    Mathf.Abs(b.center.y - center.y) < (b.halfSize.y + halfD + lotMargin))
                {
                    return false;
                }
            }

            return true;
        }

        private static void CreateBuildingGameObject(
            string objName,
            Transform parent,
            BuildingFootprint fp,
            SmartCityAssetBundle assets)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(fp.center.x, GroundY, fp.center.y);
            root.transform.rotation = Quaternion.Euler(0f, fp.yawDegrees, 0f);

            GetOrientedLocalDimensions(fp, out float fullW, out float fullD);
            float baseHeight = fp.hasUpperTier ? fp.height * 0.72f : fp.height;
            Material facadeMat = assets.buildingFacades[fp.matIndex % assets.buildingFacades.Length];

            // Concrete plinth base
            CreateVisualPrimitive("PlinthBase", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.25f, 0f),
                new Vector3(fullW + 0.5f, 0.50f, fullD + 0.5f),
                assets.curb);

            CreateVisualPrimitive("MainMass", PrimitiveType.Cube, root.transform,
                new Vector3(0f, baseHeight * 0.5f, 0f),
                new Vector3(fullW, baseHeight, fullD),
                facadeMat);

            // Ground-floor warm illuminated lobby glass facing the road (+Z)
            CreateVisualPrimitive("LobbyGlass", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 1.65f, fullD * 0.5f + 0.03f),
                new Vector3(fullW * 0.68f, 2.55f, 0.08f),
                assets.shopGlass, false);

            // Stylized window strips on mid/high-rise towers
            int bandCount = Mathf.Clamp(Mathf.FloorToInt((baseHeight - 3.6f) / 3.8f), 1, 6);
            for (int b = 0; b < bandCount; b++)
            {
                float bandY = 4.2f + b * 3.8f;
                if (bandY + 1.2f < baseHeight)
                {
                    CreateVisualPrimitive($"WindowBand_{b}", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, bandY, 0f),
                        new Vector3(fullW + 0.08f, 1.05f, fullD + 0.08f),
                        assets.buildingWindow, false);
                }
            }

            // Ground-floor lobby entrance canopy facing the road (+Z)
            CreateVisualPrimitive("LobbyCanopy", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 3.15f, fullD * 0.5f + 0.70f),
                new Vector3(Mathf.Min(5.0f, fullW * 0.58f), 0.18f, 1.45f),
                assets.buildingTrim);

            // Roof cornice trim
            CreateVisualPrimitive("RoofTrim", PrimitiveType.Cube, root.transform,
                new Vector3(0f, baseHeight + 0.20f, 0f),
                new Vector3(fullW + 0.25f, 0.40f, fullD + 0.25f),
                assets.buildingTrim);

            if (fp.hasUpperTier)
            {
                float upperH = fp.height - baseHeight;
                float upperW = fullW * 0.68f;
                float upperD = fullD * 0.68f;

                CreateVisualPrimitive("UpperTier", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, baseHeight + upperH * 0.5f, 0f),
                    new Vector3(upperW, upperH, upperD),
                    facadeMat);

                CreateVisualPrimitive("UpperWindowBand", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, baseHeight + upperH * 0.55f, 0f),
                    new Vector3(upperW + 0.08f, Mathf.Min(1.2f, upperH * 0.30f), upperD + 0.08f),
                    assets.buildingWindow, false);

                CreateVisualPrimitive("PenthouseCap", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, fp.height + 0.25f, 0f),
                    new Vector3(upperW * 0.65f, 0.50f, upperD * 0.65f),
                    assets.buildingTrim);

                // Rooftop antenna spire on tall towers
                if (fp.height > 23.0f)
                {
                    CreateVisualPrimitive("RoofSpire", PrimitiveType.Cylinder, root.transform,
                        new Vector3(0f, fp.height + 2.4f, 0f),
                        new Vector3(0.14f, 2.0f, 0.14f),
                        assets.buildingTrim);
                }
            }
            else
            {
                // Rooftop HVAC mechanical units on mid-rise buildings
                CreateVisualPrimitive("HvacUnit_A", PrimitiveType.Cube, root.transform,
                    new Vector3(-fullW * 0.18f, baseHeight + 0.85f, -fullD * 0.14f),
                    new Vector3(1.9f, 0.95f, 1.4f),
                    assets.curb);
                CreateVisualPrimitive("HvacUnit_B", PrimitiveType.Cube, root.transform,
                    new Vector3(fullW * 0.16f, baseHeight + 0.72f, fullD * 0.15f),
                    new Vector3(1.3f, 0.70f, 1.1f),
                    assets.buildingTrim);
            }
        }

        private static void CreateRetailShopGameObject(
            string objName,
            Transform parent,
            BuildingFootprint fp,
            SmartCityAssetBundle assets,
            System.Random rng)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(fp.center.x, GroundY, fp.center.y);
            root.transform.rotation = Quaternion.Euler(0f, fp.yawDegrees, 0f);

            GetOrientedLocalDimensions(fp, out float fullW, out float fullD);
            float bodyW = fullW * 0.90f;
            float bodyD = fullD * 0.76f;
            float bodyZ = -fullD * 0.10f; // Leave front patio/sidewalk strip toward +Z
            float shopH = fp.height;
            Material facadeMat = assets.buildingFacades[(fp.matIndex + 1) % assets.buildingFacades.Length];
            Material awningMat = assets.shopAwnings[rng.Next(assets.shopAwnings.Length)];

            // Paved forecourt / patio pad
            CreateVisualPrimitive("ShopForecourt", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.08f, 0f),
                new Vector3(fullW, 0.16f, fullD),
                assets.sidewalk, false);

            // Main 1-2 story shop structure
            CreateVisualPrimitive("ShopBody", PrimitiveType.Cube, root.transform,
                new Vector3(0f, shopH * 0.5f + 0.14f, bodyZ),
                new Vector3(bodyW, shopH, bodyD),
                facadeMat);

            float frontFaceZ = bodyZ + bodyD * 0.5f;

            // Warm glowing storefront display window & doorway frame
            CreateVisualPrimitive("DisplayWindow", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 1.55f, frontFaceZ + 0.03f),
                new Vector3(bodyW * 0.80f, 2.25f, 0.08f),
                assets.shopGlass, false);
            CreateVisualPrimitive("ShopDoorFrame", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 1.30f, frontFaceZ + 0.06f),
                new Vector3(1.25f, 2.25f, 0.08f),
                assets.buildingTrim, false);

            // Colorful cantilevered storefront awning
            GameObject awning = CreateVisualPrimitive("StoreAwning", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 2.95f, frontFaceZ + 0.65f),
                new Vector3(bodyW * 0.88f, 0.16f, 1.45f),
                awningMat);
            awning.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);

            // Fascia signboard above the awning
            CreateVisualPrimitive("SignBoardBack", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 3.65f, frontFaceZ + 0.08f),
                new Vector3(bodyW * 0.72f, 0.68f, 0.14f),
                assets.buildingTrim);
            CreateVisualPrimitive("SignBoardAccent", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 3.65f, frontFaceZ + 0.16f),
                new Vector3(bodyW * 0.62f, 0.42f, 0.04f),
                awningMat, false);

            // Second-floor windows if 2-story shop
            if (shopH > 6.0f)
            {
                CreateVisualPrimitive("UpperShopWindows", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 5.45f, bodyZ),
                    new Vector3(bodyW + 0.08f, 1.10f, bodyD + 0.08f),
                    assets.buildingWindow, false);
            }

            // Roof parapet + rooftop AC condenser
            CreateVisualPrimitive("ShopParapet", PrimitiveType.Cube, root.transform,
                new Vector3(0f, shopH + 0.28f, bodyZ),
                new Vector3(bodyW + 0.22f, 0.30f, bodyD + 0.22f),
                assets.buildingTrim);
            CreateVisualPrimitive("ShopAC", PrimitiveType.Cube, root.transform,
                new Vector3(bodyW * 0.22f, shopH + 0.68f, bodyZ - bodyD * 0.15f),
                new Vector3(1.1f, 0.55f, 0.85f),
                assets.curb);

            // Outdoor cafe umbrella tables + planters on the front patio
            float patioZ = frontFaceZ + 1.05f;
            if (patioZ < fullD * 0.5f - 0.55f)
            {
                int tableCount = fullW >= 8.5f ? 2 : 1;
                for (int t = 0; t < tableCount; t++)
                {
                    float tx = tableCount == 2 ? (t == 0 ? -fullW * 0.24f : fullW * 0.24f) : 0f;
                    CreateVisualPrimitive($"CafeTableTop_{t}", PrimitiveType.Cylinder, root.transform,
                        new Vector3(tx, 0.88f, patioZ), new Vector3(0.95f, 0.05f, 0.95f), assets.curb, false);
                    CreateVisualPrimitive($"CafeUmbrellaPole_{t}", PrimitiveType.Cylinder, root.transform,
                        new Vector3(tx, 1.35f, patioZ), new Vector3(0.07f, 1.20f, 0.07f), assets.streetFurniture, false);
                    CreateVisualPrimitive($"CafeUmbrellaCanopy_{t}", PrimitiveType.Cylinder, root.transform,
                        new Vector3(tx, 2.48f, patioZ), new Vector3(1.85f, 0.12f, 1.85f), awningMat);
                }
            }

            // Corner decorative planter
            Vector3 planterWorld = root.transform.TransformPoint(new Vector3(-fullW * 0.38f, 0.16f, fullD * 0.38f));
            InstantiateProp(assets.planterPrefab, root.transform, "ShopPlanter", planterWorld, root.transform.rotation, Vector3.one * 0.82f);
        }

        private struct PlannedParkingLot
        {
            public BuildingFootprint footprint;
            public LaneSegment connectedLane;
            public float laneEntryDistance;
            public Vector3 lanePoint;
            public Vector3 laneTangent;
            public Vector3 outwardNormal;
            public Vector3 roadEdgePoint;
            public Vector3 lotMouthPoint;
            public float apronSpan;
            public float lotHalfW;
            public float lotHalfD;
            public Vector3[] apronCurvePoints;
            public List<Vector3> entryCurvePoints;
            public List<Vector3> exitCurvePoints;
        }

        private struct DrivewayCutoutInfo
        {
            public Vector3 roadEdgePoint;
            public Vector3 lotMouthPoint;
            public Vector3 roadTangent;
            public Vector3 outwardNormal;
            public float drivewayHalfW;
            public float filletRadius;
            public float apronSpan;
        }

        private static readonly List<DrivewayCutoutInfo> ActiveDrivewayCutouts = new List<DrivewayCutoutInfo>(8);

        private static bool IsInsideDrivewayCutout(Vector3 pos, float extraU, float maxOutward)
        {
            for (int k = 0; k < ActiveDrivewayCutouts.Count; k++)
            {
                DrivewayCutoutInfo cut = ActiveDrivewayCutouts[k];
                Vector3 d = pos - cut.roadEdgePoint;
                d.y = 0f;
                float u = Vector3.Dot(d, cut.roadTangent);
                float v = Vector3.Dot(d, cut.outwardNormal);
                if (Mathf.Abs(u) < (cut.drivewayHalfW + cut.filletRadius + extraU) && v > -1.8f && v < maxOutward)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool IsNearAnyDriveway(Vector3 pos, float clearanceRadius)
        {
            for (int k = 0; k < ActiveDrivewayCutouts.Count; k++)
            {
                DrivewayCutoutInfo cut = ActiveDrivewayCutouts[k];
                Vector3 d = pos - cut.roadEdgePoint;
                d.y = 0f;
                float u = Vector3.Dot(d, cut.roadTangent);
                float v = Vector3.Dot(d, cut.outwardNormal);
                if (Mathf.Abs(u) < (cut.drivewayHalfW + cut.filletRadius + clearanceRadius) &&
                    v > -2.5f && v < (cut.apronSpan + 3.0f))
                {
                    return true;
                }
            }
            return false;
        }

        private static List<PlannedParkingLot> PlanConnectedParkingLots(
            RoadGraph graph,
            List<ClearanceSample> roadClearances)
        {
            List<PlannedParkingLot> planned = new List<PlannedParkingLot>(4);
            if (graph == null || graph.lanes == null)
            {
                return planned;
            }

            const int targetLotCount = 4;
            const float lotHalfW = 7.6f;
            const float lotHalfD = 6.8f;
            const float minSpacingBetweenLots = 42f;

            List<BuildingFootprint> plannedFootprints = new List<BuildingFootprint>(4);
            HashSet<string> usedCorridors = new HashSet<string>();

            List<LaneSegment> candidateLanes = new List<LaneSegment>(graph.lanes.Count);
            for (int i = 0; i < graph.lanes.Count; i++)
            {
                LaneSegment l = graph.lanes[i];
                if (l != null && !l.isRoundaboutArc && l.TotalLength >= 32f)
                {
                    // Under Indian LHT, only outer left curb lanes connect directly to roadside parking lots
                    bool isLeftCurbLane = l.isOneWay
                        ? (l.laneCountInDirection == 1 || l.laneIndex == 0)
                        : (l.laneIndex == l.laneCountInDirection - 1);
                    if (isLeftCurbLane)
                    {
                        candidateLanes.Add(l);
                    }
                }
            }
            candidateLanes.Sort((a, b) => b.TotalLength.CompareTo(a.TotalLength));

            float[] sampleFractions = { 0.50f, 0.36f, 0.64f };
            float[] extraSetbacks = { 3.2f, 4.6f };

            for (int i = 0; i < candidateLanes.Count && planned.Count < targetLotCount; i++)
            {
                LaneSegment lane = candidateLanes[i];
                if (!string.IsNullOrEmpty(lane.corridorId) && usedCorridors.Contains(lane.corridorId))
                {
                    continue;
                }

                float distToRoadEdge = lane.laneWidth * 0.5f + 0.05f;

                bool placedOnLane = false;
                for (int f = 0; f < sampleFractions.Length && !placedOnLane; f++)
                {
                    float s = Mathf.Clamp(lane.TotalLength * sampleFractions[f], 14f, lane.TotalLength - 16f);
                    lane.SampleAtDistance(s, out Vector3 lanePt, out Vector3 laneTan);
                    laneTan.y = 0f;
                    if (laneTan.sqrMagnitude < 1e-5f) continue;
                    laneTan.Normalize();
                    // Outward left normal for Indian LHT roadside parking lots
                    Vector3 leftOut = new Vector3(-laneTan.z, 0f, laneTan.x);

                    for (int sb = 0; sb < extraSetbacks.Length && !placedOnLane; sb++)
                    {
                        float totalOffset = distToRoadEdge + CurbWidth + SidewalkWidth + extraSetbacks[sb] + lotHalfD;
                        Vector3 lotCenter3 = lanePt + leftOut * totalOffset;
                        Vector2 lotCenter2 = new Vector2(lotCenter3.x, lotCenter3.z);

                        if (Mathf.Abs(lotCenter2.x) > 125f || Mathf.Abs(lotCenter2.y) > 85f)
                        {
                            continue;
                        }

                        bool tooCloseToOtherLot = false;
                        for (int p = 0; p < planned.Count; p++)
                        {
                            if (Vector2.Distance(planned[p].footprint.center, lotCenter2) < minSpacingBetweenLots)
                            {
                                tooCloseToOtherLot = true;
                                break;
                            }
                        }
                        if (tooCloseToOtherLot) continue;

                        // Exact 90-degree road-perpendicular orientation (FDOT 214.3.3 — no cardinal snapping!)
                        float exactYaw = Mathf.Atan2(-leftOut.x, -leftOut.z) * Mathf.Rad2Deg;
                        float rad = exactYaw * Mathf.Deg2Rad;
                        float cAbs = Mathf.Abs(Mathf.Cos(rad));
                        float sAbs = Mathf.Abs(Mathf.Sin(rad));
                        float worldHalfX = cAbs * lotHalfW + sAbs * lotHalfD;
                        float worldHalfZ = sAbs * lotHalfW + cAbs * lotHalfD;

                        if (!CanPlaceBuilding(lotCenter2, worldHalfX, worldHalfZ, roadClearances, plannedFootprints, 2.4f))
                        {
                            continue;
                        }

                        Vector3 lotForward = -leftOut;
                        Vector3 lotMouth = new Vector3(lotCenter2.x, AsphaltY, lotCenter2.y) + lotForward * lotHalfD;
                        Vector3 roadEdge = new Vector3(lanePt.x + leftOut.x * distToRoadEdge, AsphaltY, lanePt.z + leftOut.z * distToRoadEdge);
                        float apronSpan = Vector3.Dot(lotMouth - roadEdge, leftOut);
                        if (apronSpan < 3.0f || apronSpan > 16f)
                        {
                            continue;
                        }

                        // Straight perpendicular driveway centerline from road edge to lot front curb outer face
                        const int apronSegs = 8;
                        Vector3[] apronPts = new Vector3[apronSegs + 1];
                        for (int k = 0; k <= apronSegs; k++)
                        {
                            float t = k / (float)apronSegs;
                            apronPts[k] = Vector3.Lerp(roadEdge, lotMouth, t);
                            apronPts[k].y = AsphaltY;
                        }

                        // Smooth cubic Bezier vehicle entry curve from road lane -> driveway mouth
                        float entryStartS = Mathf.Max(2f, s - 4.5f);
                        lane.SampleAtDistance(entryStartS, out Vector3 entryLaneStart, out Vector3 entryLaneTan);
                        entryLaneStart.y = AsphaltY;
                        entryLaneTan.y = 0f; entryLaneTan.Normalize();
                        float entryHandle = Mathf.Clamp(Vector3.Distance(entryLaneStart, lotMouth) * 0.42f, 2.5f, 7.0f);
                        Vector3 ep1 = entryLaneStart + entryLaneTan * entryHandle;
                        Vector3 ep2 = lotMouth + lotForward * (entryHandle * 0.85f);
                        List<Vector3> entryCurve = new List<Vector3>(11);
                        for (int k = 1; k <= 10; k++)
                        {
                            Vector3 pt = RoadSplineUtility.EvaluateCubicBezier(entryLaneStart, ep1, ep2, lotMouth, k / 10f);
                            pt.y = AsphaltY;
                            entryCurve.Add(pt);
                        }

                        // Smooth cubic Bezier vehicle exit curve from driveway mouth -> road lane
                        float exitEndS = Mathf.Min(lane.TotalLength - 5f, s + 5.0f);
                        lane.SampleAtDistance(exitEndS, out Vector3 exitLaneEnd, out Vector3 exitLaneTan);
                        exitLaneEnd.y = AsphaltY;
                        exitLaneTan.y = 0f; exitLaneTan.Normalize();
                        float exitHandle = Mathf.Clamp(Vector3.Distance(lotMouth, exitLaneEnd) * 0.42f, 2.5f, 7.0f);
                        Vector3 xp1 = lotMouth + lotForward * (exitHandle * 0.85f);
                        Vector3 xp2 = exitLaneEnd - exitLaneTan * exitHandle;
                        List<Vector3> exitCurve = new List<Vector3>(11);
                        for (int k = 1; k <= 10; k++)
                        {
                            Vector3 pt = RoadSplineUtility.EvaluateCubicBezier(lotMouth, xp1, xp2, exitLaneEnd, k / 10f);
                            pt.y = AsphaltY;
                            exitCurve.Add(pt);
                        }

                        BuildingFootprint fp = new BuildingFootprint
                        {
                            center = lotCenter2,
                            halfSize = new Vector2(worldHalfX, worldHalfZ),
                            height = 0f,
                            matIndex = planned.Count,
                            hasUpperTier = false,
                            lotType = UrbanLotType.ParkingLot,
                            yawDegrees = exactYaw
                        };

                        plannedFootprints.Add(fp);
                        planned.Add(new PlannedParkingLot
                        {
                            footprint = fp,
                            connectedLane = lane,
                            laneEntryDistance = s,
                            lanePoint = new Vector3(lanePt.x, AsphaltY, lanePt.z),
                            laneTangent = laneTan,
                            outwardNormal = leftOut,
                            roadEdgePoint = roadEdge,
                            lotMouthPoint = lotMouth,
                            apronSpan = apronSpan,
                            lotHalfW = lotHalfW,
                            lotHalfD = lotHalfD,
                            apronCurvePoints = apronPts,
                            entryCurvePoints = entryCurve,
                            exitCurvePoints = exitCurve
                        });
                        if (!string.IsNullOrEmpty(lane.corridorId))
                        {
                            usedCorridors.Add(lane.corridorId);
                        }
                        placedOnLane = true;
                    }
                }
            }

            return planned;
        }

        private static void AddOrientedUpQuad(
            MeshBuilderBuffer buf,
            Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3,
            Vector2 uv0, Vector2 uv1, Vector2 uv2, Vector2 uv3)
        {
            if (Vector3.Cross(p1 - p0, p2 - p0).y >= 0f)
            {
                buf.AddQuad(p0, p1, p2, p3, uv0, uv1, uv2, uv3, Vector3.up);
            }
            else
            {
                buf.AddQuad(p0, p3, p2, p1, uv0, uv3, uv2, uv1, Vector3.up);
            }
        }

        private static void AddOrientedWallQuad(
            MeshBuilderBuffer buf,
            Vector3 b0, Vector3 b1, Vector3 t1, Vector3 t0,
            Vector3 desiredNormal)
        {
            Vector3 n = Vector3.Cross(b1 - b0, t1 - b0);
            if (n.sqrMagnitude < 1e-8f)
            {
                return;
            }
            n.Normalize();
            if (Vector3.Dot(n, desiredNormal) >= 0f)
            {
                buf.AddQuad(b0, b1, t1, t0, Vector2.zero, Vector2.right, Vector2.one, Vector2.up, n);
            }
            else
            {
                buf.AddQuad(b1, b0, t0, t1, Vector2.right, Vector2.zero, Vector2.up, Vector2.one, -n);
            }
        }

        private static void BuildConnectedParkingDrivewayMeshes(
            List<PlannedParkingLot> plannedLots,
            MeshBuilderBuffer asphaltBuf,
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf,
            MeshBuilderBuffer markWhiteBuf)
        {
            if (plannedLots == null || plannedLots.Count == 0)
            {
                return;
            }

            const float W = 2.15f;
            const float R = 1.85f;
            const int arcSteps = 8;
            const float sidewalkUvScale = 0.5f;

            for (int i = 0; i < plannedLots.Count; i++)
            {
                PlannedParkingLot plan = plannedLots[i];
                if (plan.apronSpan < 2.5f)
                {
                    continue;
                }

                Vector3 origin = plan.roadEdgePoint;
                Vector3 uAxis = plan.laneTangent;
                Vector3 vAxis = plan.outwardNormal;
                float vEnd = plan.apronSpan;
                float yAsphalt = AsphaltY + 0.001f;

                Vector3 Pt(float u, float v, float y) =>
                    new Vector3(origin.x + uAxis.x * u + vAxis.x * v, y, origin.z + uAxis.z * u + vAxis.z * v);

                // 1. Seamless flush asphalt deck (road overlap + quarter-circle flared mouth + straight throat)
                AddOrientedUpQuad(asphaltBuf,
                    Pt(-(W + R), -0.35f, yAsphalt), Pt(-(W + R), 0f, yAsphalt),
                    Pt(+(W + R), 0f, yAsphalt), Pt(+(W + R), -0.35f, yAsphalt),
                    new Vector2(0f, 0f), new Vector2(0f, 0.2f), new Vector2(1f, 0.2f), new Vector2(1f, 0f));

                for (int k = 0; k < arcSteps; k++)
                {
                    float th0 = (k / (float)arcSteps) * (Mathf.PI * 0.5f);
                    float th1 = ((k + 1) / (float)arcSteps) * (Mathf.PI * 0.5f);
                    float v0 = R * (1f - Mathf.Cos(th0));
                    float v1 = R * (1f - Mathf.Cos(th1));
                    float u0 = W + R * (1f - Mathf.Sin(th0));
                    float u1 = W + R * (1f - Mathf.Sin(th1));
                    AddOrientedUpQuad(asphaltBuf,
                        Pt(-u0, v0, yAsphalt), Pt(-u1, v1, yAsphalt),
                        Pt(+u1, v1, yAsphalt), Pt(+u0, v0, yAsphalt),
                        new Vector2(0f, v0 * 0.25f), new Vector2(0f, v1 * 0.25f),
                        new Vector2(1f, v1 * 0.25f), new Vector2(1f, v0 * 0.25f));
                }

                AddOrientedUpQuad(asphaltBuf,
                    Pt(-W, R, yAsphalt), Pt(-W, vEnd + 0.35f, yAsphalt),
                    Pt(+W, vEnd + 0.35f, yAsphalt), Pt(+W, R, yAsphalt),
                    new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f));

                // 2. Quarter-circle curb returns + straight driveway curbs + gap-free sidewalk corner fills
                float rOut = R - CurbWidth;
                float sideOuterV = Mathf.Min(vEnd, CurbWidth + SidewalkWidth);

                for (int sideIdx = 0; sideIdx < 2; sideIdx++)
                {
                    float s = sideIdx == 0 ? -1f : 1f;

                    // 2a. Quarter-circle curb return from (s*(W+R), 0) to (s*W, R)
                    Vector3[] cInTop = new Vector3[arcSteps + 1];
                    Vector3[] cInBot = new Vector3[arcSteps + 1];
                    Vector3[] cOutTop = new Vector3[arcSteps + 1];
                    Vector3[] cOutSw = new Vector3[arcSteps + 1];
                    Vector3[] swOuterTop = new Vector3[arcSteps + 1];
                    Vector3[] swOuterBot = new Vector3[arcSteps + 1];
                    Vector2[] swInUv = new Vector2[arcSteps + 1];
                    Vector2[] swOutUv = new Vector2[arcSteps + 1];

                    for (int k = 0; k <= arcSteps; k++)
                    {
                        float frac = k / (float)arcSteps;
                        float th = frac * (Mathf.PI * 0.5f);
                        float sinT = Mathf.Sin(th);
                        float cosT = Mathf.Cos(th);

                        float uIn = s * (W + R - R * sinT);
                        float vIn = R - R * cosT;
                        float uOut = s * (W + R - rOut * sinT);
                        float vOut = R - rOut * cosT;

                        cInTop[k] = Pt(uIn, vIn, CurbHeight);
                        cInBot[k] = Pt(uIn, vIn, AsphaltY);
                        cOutTop[k] = Pt(uOut, vOut, CurbHeight);
                        cOutSw[k] = Pt(uOut, vOut, SidewalkHeight);

                        float uSwOut = s * Mathf.Lerp(W + R, W + CurbWidth, frac);
                        swOuterTop[k] = Pt(uSwOut, sideOuterV, SidewalkHeight);
                        swOuterBot[k] = Pt(uSwOut, sideOuterV, GroundY);
                        swInUv[k] = new Vector2(uOut * sidewalkUvScale, vOut * sidewalkUvScale);
                        swOutUv[k] = new Vector2(uSwOut * sidewalkUvScale, sideOuterV * sidewalkUvScale);
                    }

                    for (int k = 0; k < arcSteps; k++)
                    {
                        Vector3 midInward = ((cInTop[k] + cInTop[k + 1]) * 0.5f) - ((cOutTop[k] + cOutTop[k + 1]) * 0.5f);
                        midInward.y = 0f;
                        // Curb top
                        AddOrientedUpQuad(curbBuf,
                            cInTop[k], cInTop[k + 1], cOutTop[k + 1], cOutTop[k],
                            Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
                        // Curb inner vertical face (facing driveway asphalt)
                        AddOrientedWallQuad(curbBuf, cInBot[k], cInBot[k + 1], cInTop[k + 1], cInTop[k], midInward);
                        // Gap-free sidewalk corner fill quad
                        AddOrientedUpQuad(sidewalkBuf,
                            cOutSw[k], cOutSw[k + 1], swOuterTop[k + 1], swOuterTop[k],
                            swInUv[k], swInUv[k + 1], swOutUv[k + 1], swOutUv[k]);
                        // Outer sidewalk drop wall down to GroundY
                        AddOrientedWallQuad(sidewalkBuf, swOuterBot[k], swOuterBot[k + 1], swOuterTop[k + 1], swOuterTop[k], vAxis);
                    }

                    // 2b. Straight driveway curb from v = R to v = vEnd (strictly flush at lot front curb)
                    if (vEnd > R + 0.05f)
                    {
                        float uIn = s * W;
                        float uOut = s * (W + CurbWidth);
                        Vector3 inDir = -uAxis * s;
                        Vector3 outDir = uAxis * s;

                        Vector3 sIn0T = Pt(uIn, R, CurbHeight);
                        Vector3 sIn1T = Pt(uIn, vEnd, CurbHeight);
                        Vector3 sOut0T = Pt(uOut, R, CurbHeight);
                        Vector3 sOut1T = Pt(uOut, vEnd, CurbHeight);
                        Vector3 sIn0B = Pt(uIn, R, AsphaltY);
                        Vector3 sIn1B = Pt(uIn, vEnd, AsphaltY);
                        Vector3 sOut0B = Pt(uOut, R, GroundY);
                        Vector3 sOut1B = Pt(uOut, vEnd, GroundY);

                        AddOrientedUpQuad(curbBuf, sIn0T, sIn1T, sOut1T, sOut0T,
                            Vector2.zero, Vector2.up, Vector2.one, Vector2.right);
                        AddOrientedWallQuad(curbBuf, sIn0B, sIn1B, sIn1T, sIn0T, inDir);
                        AddOrientedWallQuad(curbBuf, sOut0B, sOut1B, sOut1T, sOut0T, outDir);
                    }
                }

                // 3. Straight dashed white center guide line along the driveway throat
                if (vEnd > 1.4f)
                {
                    Vector3[] centerPts = { Pt(0f, 0.6f, MarkingY), Pt(0f, vEnd - 0.6f, MarkingY) };
                    AppendDashedLine(markWhiteBuf, centerPts, 0f, 0.11f, 0.9f, 0.9f, MarkingY);
                }
            }
        }

        private static void CreatePlannedParkingLotGameObject(
            string objName,
            Transform parent,
            PlannedParkingLot plan,
            SmartCityAssetBundle assets,
            System.Random rng)
        {
            BuildingFootprint fp = plan.footprint;
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            // Anchor parking lot flush at AsphaltY (0.00) so there is zero awkward step from road to lot
            root.transform.position = new Vector3(fp.center.x, AsphaltY, fp.center.y);
            root.transform.rotation = Quaternion.Euler(0f, fp.yawDegrees, 0f);

            float fullW = plan.lotHalfW > 0.1f ? plan.lotHalfW * 2f : 15.2f;
            float fullD = plan.lotHalfD > 0.1f ? plan.lotHalfD * 2f : 13.6f;

            // Dark parking tarmac pad flush with road level (top at AsphaltY + 0.002f)
            CreateVisualPrimitive("ParkingTarmac", PrimitiveType.Cube, root.transform,
                new Vector3(0f, -0.024f, 0f),
                new Vector3(fullW, 0.052f, fullD),
                assets.parkingAsphalt, false);

            // Raised concrete perimeter curbs matching road CurbHeight (0.15 m), leaving a 4.3 m driveway opening on +Z
            const float curbH = CurbHeight;
            const float curbT = CurbWidth;
            CreateVisualPrimitive("Curb_Back", PrimitiveType.Cube, root.transform,
                new Vector3(0f, curbH * 0.5f, -fullD * 0.5f + curbT * 0.5f), new Vector3(fullW, curbH, curbT), assets.curb);
            CreateVisualPrimitive("Curb_Left", PrimitiveType.Cube, root.transform,
                new Vector3(-fullW * 0.5f + curbT * 0.5f, curbH * 0.5f, 0f), new Vector3(curbT, curbH, fullD), assets.curb);
            CreateVisualPrimitive("Curb_Right", PrimitiveType.Cube, root.transform,
                new Vector3(fullW * 0.5f - curbT * 0.5f, curbH * 0.5f, 0f), new Vector3(curbT, curbH, fullD), assets.curb);

            float mouthHalfW = 2.15f;
            float frontWingW = Mathf.Max(1.0f, fullW * 0.5f - mouthHalfW);
            CreateVisualPrimitive("Curb_FrontL", PrimitiveType.Cube, root.transform,
                new Vector3(-fullW * 0.5f + frontWingW * 0.5f, curbH * 0.5f, fullD * 0.5f - curbT * 0.5f),
                new Vector3(frontWingW, curbH, curbT), assets.curb);
            CreateVisualPrimitive("Curb_FrontR", PrimitiveType.Cube, root.transform,
                new Vector3(fullW * 0.5f - frontWingW * 0.5f, curbH * 0.5f, fullD * 0.5f - curbT * 0.5f),
                new Vector3(frontWingW, curbH, curbT), assets.curb);

            // Blue 'P' parking sign at the entrance corner
            float signX = -mouthHalfW - 0.65f;
            float signZ = fullD * 0.5f - 0.55f;
            CreateVisualPrimitive("SignPost_P", PrimitiveType.Cylinder, root.transform,
                new Vector3(signX, 1.25f, signZ), new Vector3(0.09f, 1.25f, 0.09f), assets.streetFurniture);
            CreateVisualPrimitive("SignBoard_P", PrimitiveType.Cube, root.transform,
                new Vector3(signX, 2.35f, signZ), new Vector3(0.90f, 0.90f, 0.08f), assets.shopAwnings[3]);
            CreateVisualPrimitive("SignBar_P", PrimitiveType.Cube, root.transform,
                new Vector3(signX, 2.35f, signZ + 0.05f), new Vector3(0.44f, 0.50f, 0.02f), assets.markWhite, false);

            // Parking lot lamps & corner greenery
            Vector3 lampWorld1 = root.transform.TransformPoint(new Vector3(fullW * 0.5f - 0.7f, 0.0f, -fullD * 0.5f + 0.7f));
            InstantiateProp(assets.streetLightPrefab, root.transform, "LotLamp_R", lampWorld1, root.transform.rotation * Quaternion.Euler(0f, 135f, 0f), Vector3.one * 0.85f);
            Vector3 lampWorld2 = root.transform.TransformPoint(new Vector3(-fullW * 0.5f + 0.7f, 0.0f, -fullD * 0.5f + 0.7f));
            InstantiateProp(assets.streetLightPrefab, root.transform, "LotLamp_L", lampWorld2, root.transform.rotation * Quaternion.Euler(0f, -135f, 0f), Vector3.one * 0.85f);

            // Striped stalls along the left (-X) and right (+X) sides with a wide central driving aisle
            float stallDepth = Mathf.Min(4.1f, fullW * 0.30f);
            float stallPitch = 2.55f;
            int stallsPerSide = Mathf.Clamp(Mathf.FloorToInt((fullD - 2.2f) / stallPitch), 4, 5);
            float rowStartZ = -((stallsPerSide - 1) * stallPitch) * 0.5f - 0.30f;
            int carIdx = 0;
            int totalStalls = stallsPerSide * 2;
            int visitedStalls = 0;
            List<ParkingStallSlot> openStalls = new List<ParkingStallSlot>(totalStalls);

            for (int side = -1; side <= 1; side += 2)
            {
                float stallCenterX = side * (fullW * 0.5f - curbT - stallDepth * 0.5f - 0.15f);
                for (int s = 0; s <= stallsPerSide; s++)
                {
                    float lineZ = rowStartZ - stallPitch * 0.5f + s * stallPitch;
                    CreateVisualPrimitive($"StallLine_{(side < 0 ? "L" : "R")}_{s}", PrimitiveType.Cube, root.transform,
                        new Vector3(stallCenterX, MarkingY, lineZ),
                        new Vector3(stallDepth, 0.015f, 0.11f),
                        assets.markWhite, false);
                }

                for (int s = 0; s < stallsPerSide; s++)
                {
                    visitedStalls++;
                    float stallZ = rowStartZ + s * stallPitch;
                    int remainingAfterThis = totalStalls - visitedStalls;
                    bool mustLeaveOpen = (openStalls.Count + remainingAfterThis) < 4;

                    // ~38% static occupancy so plenty of stalls stay open for live traffic
                    if (mustLeaveOpen || rng.NextDouble() > 0.38)
                    {
                        Vector3 stallWorld = root.transform.TransformPoint(new Vector3(stallCenterX, 0.0f, stallZ));
                        stallWorld.y = AsphaltY;
                        Vector3 aisleWorld = root.transform.TransformPoint(new Vector3(0f, 0.0f, stallZ));
                        aisleWorld.y = AsphaltY;
                        Quaternion stallRot = root.transform.rotation * Quaternion.Euler(0f, side < 0 ? -90f : 90f, 0f);

                        openStalls.Add(new ParkingStallSlot
                        {
                            worldPosition = stallWorld,
                            worldRotation = stallRot,
                            aisleApproachPosition = aisleWorld
                        });
                        continue;
                    }

                    float carZ = stallZ + (float)(rng.NextDouble() * 0.14 - 0.07);
                    float carYaw = (side < 0 ? 90f : -90f) + (float)(rng.NextDouble() * 6.0 - 3.0);
                    Material carMat = assets.parkedCarColors[rng.Next(assets.parkedCarColors.Length)];
                    CreateStaticParkedCar($"ParkedCar_{carIdx++:D2}", root.transform,
                        new Vector3(stallCenterX, 0.002f, carZ), carYaw, carMat, assets);
                }
            }

            ParkingLotZone zone = root.AddComponent<ParkingLotZone>();
            zone.lotId = objName;
            zone.connectedLaneId = plan.connectedLane.laneId;
            zone.laneEntryDistance = plan.laneEntryDistance;
            zone.roadConnectionPoint = plan.lanePoint;
            zone.drivewayEntrancePoint = plan.lotMouthPoint;
            Vector3 aisleCenter = root.transform.TransformPoint(new Vector3(0f, 0.0f, 0f));
            aisleCenter.y = AsphaltY;
            zone.aisleCenterPoint = aisleCenter;
            zone.entryCurvePoints = plan.entryCurvePoints ?? new List<Vector3>();
            zone.exitCurvePoints = plan.exitCurvePoints ?? new List<Vector3>();
            zone.openStalls = openStalls;
        }

        private static float GetDistanceToNearestRoadEdge(Vector2 point, List<ClearanceSample> roadClearances)
        {
            float best = float.PositiveInfinity;
            for (int i = 0; i < roadClearances.Count; i++)
            {
                ClearanceSample s = roadClearances[i];
                float edgeDist = Vector2.Distance(point, s.pos) - s.minClearRadius;
                if (edgeDist < best)
                {
                    best = edgeDist;
                }
            }
            return best;
        }

        private static void PlaceUrbanInfillDetails(
            List<ClearanceSample> roadClearances,
            List<BuildingFootprint> placed,
            Transform buildingsRoot,
            SmartCityAssetBundle assets,
            System.Random rng)
        {
            // Calm, natural parkland groves & occasional smooth boulders (zero patchy concrete squares or box clutter)
            Transform infillRoot = CreateContainer("UrbanLandscapeInfill", buildingsRoot);
            int groveCount = 0;

            for (float x = -132f; x <= 132f; x += 11.5f)
            {
                for (float z = -92f; z <= 86f; z += 11.5f)
                {
                    float jx = x + (float)(rng.NextDouble() * 4.0 - 2.0);
                    float jz = z + (float)(rng.NextDouble() * 4.0 - 2.0);
                    Vector2 pos = new Vector2(jx, jz);

                    if (!CanPlaceBuilding(pos, 2.2f, 2.2f, roadClearances, placed, 1.8f))
                    {
                        continue;
                    }

                    double roll = rng.NextDouble();
                    if (roll > 0.52)
                    {
                        continue;
                    }

                    Vector3 worldPos = new Vector3(pos.x, GroundY, pos.y);
                    float yaw = (float)(rng.NextDouble() * 360.0);

                    // Standalone small bush cluster scattered naturally in open green spaces
                    if (roll > 0.30)
                    {
                        if (assets.bushPrefab != null)
                        {
                            float bScale = (float)(0.74 + rng.NextDouble() * 0.36);
                            InstantiateProp(assets.bushPrefab, infillRoot, $"OpenBush_{groveCount++:D3}", worldPos, Quaternion.Euler(0f, yaw, 0f), Vector3.one * bScale);
                            if (rng.NextDouble() < 0.45)
                            {
                                Vector3 pairPos = worldPos + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0.85f, 0f, 0.45f);
                                pairPos.y = GroundY;
                                InstantiateProp(assets.bushPrefab, infillRoot, $"OpenBushPair_{groveCount:D3}", pairPos, Quaternion.Euler(0f, yaw + 55f, 0f), Vector3.one * (bScale * 0.78f));
                            }
                        }
                        continue;
                    }

                    GameObject grove = new GameObject($"GreenGrove_{groveCount++:D3}");
                    grove.transform.SetParent(infillRoot, false);
                    grove.transform.position = worldPos;
                    grove.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

                    // Primary tree
                    float treeScale = (float)(0.80 + rng.NextDouble() * 0.38);
                    InstantiateProp(assets.treePrefab, grove.transform, "GroveTree_0", worldPos, Quaternion.identity, Vector3.one * treeScale);

                    // Optional companion tree to form natural organic clusters
                    if (rng.NextDouble() < 0.55)
                    {
                        Vector3 offset = grove.transform.TransformPoint(new Vector3(2.2f, 0f, 1.3f));
                        offset.y = GroundY;
                        InstantiateProp(assets.treePrefab, grove.transform, "GroveTree_1", offset, Quaternion.identity, Vector3.one * (treeScale * 0.78f));
                    }

                    // Natural bush & occasional boulder accent beside ~45% of groves
                    if (rng.NextDouble() < 0.45)
                    {
                        Vector3 bushOffset = grove.transform.TransformPoint(new Vector3(-1.15f, 0f, 0.55f));
                        bushOffset.y = GroundY;
                        InstantiateProp(assets.bushPrefab, grove.transform, "GroveBush_0", bushOffset, Quaternion.Euler(0f, yaw + 30f, 0f), Vector3.one * 0.92f);
                        if (rng.NextDouble() < 0.65)
                        {
                            CreateVisualPrimitive("Boulder_A", PrimitiveType.Sphere, grove.transform,
                                new Vector3(-1.45f, 0.24f, 1.15f), new Vector3(0.95f, 0.52f, 0.80f), assets.curb, true);
                        }
                    }
                }
            }
        }

        private static void CreateStaticParkedCar(
            string name,
            Transform parent,
            Vector3 localPos,
            float localYaw,
            Material bodyMat,
            SmartCityAssetBundle assets)
        {
            GameObject car = new GameObject(name);
            car.transform.SetParent(parent, false);
            car.transform.localPosition = localPos;
            car.transform.localRotation = Quaternion.Euler(0f, localYaw, 0f);

            // Compact 3.6 x 1.65 m static parked car (zero colliders)
            CreateVisualPrimitive("Chassis", PrimitiveType.Cube, car.transform,
                new Vector3(0f, 0.48f, 0f), new Vector3(1.62f, 0.56f, 3.55f), bodyMat);
            CreateVisualPrimitive("Cabin", PrimitiveType.Cube, car.transform,
                new Vector3(0f, 0.96f, -0.10f), new Vector3(1.38f, 0.46f, 1.92f), assets.vehicleGlass);
            CreateVisualPrimitive("Roof", PrimitiveType.Cube, car.transform,
                new Vector3(0f, 1.21f, -0.10f), new Vector3(1.32f, 0.08f, 1.65f), bodyMat);

            // 4 wheels
            Vector3[] wheelOffsets =
            {
                new Vector3(-0.78f, 0.25f, 1.05f),
                new Vector3(0.78f, 0.25f, 1.05f),
                new Vector3(-0.78f, 0.25f, -1.05f),
                new Vector3(0.78f, 0.25f, -1.05f)
            };
            for (int w = 0; w < wheelOffsets.Length; w++)
            {
                GameObject wheel = CreateVisualPrimitive($"Wheel_{w}", PrimitiveType.Cylinder, car.transform,
                    wheelOffsets[w], new Vector3(0.50f, 0.11f, 0.50f), assets.vehicleWheel, false);
                wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
        }

        private static void CreateSportsGroundGameObject(
            string objName,
            Transform parent,
            BuildingFootprint fp,
            SmartCityAssetBundle assets)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(fp.center.x, GroundY, fp.center.y);
            root.transform.rotation = Quaternion.Euler(0f, fp.yawDegrees, 0f);

            GetOrientedLocalDimensions(fp, out float fullW, out float fullD);
            float courtW = fullW - 1.4f;
            float courtD = fullD - 1.4f;

            // Outer concrete apron + terracotta sport court surface
            CreateVisualPrimitive("CourtApron", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.07f, 0f), new Vector3(fullW, 0.14f, fullD), assets.curb, false);
            CreateVisualPrimitive("CourtSurface", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.14f, 0f), new Vector3(courtW, 0.06f, courtD), assets.courtSurface, false);

            // Crisp white basketball court lines (outer border, half-court, center circle)
            const float lineY = 0.18f;
            const float lineT = 0.12f;
            float innerW = courtW - 1.0f;
            float innerD = courtD - 1.0f;
            CreateVisualPrimitive("Line_Top", PrimitiveType.Cube, root.transform,
                new Vector3(0f, lineY, innerD * 0.5f), new Vector3(innerW, 0.02f, lineT), assets.markWhite, false);
            CreateVisualPrimitive("Line_Bot", PrimitiveType.Cube, root.transform,
                new Vector3(0f, lineY, -innerD * 0.5f), new Vector3(innerW, 0.02f, lineT), assets.markWhite, false);
            CreateVisualPrimitive("Line_Left", PrimitiveType.Cube, root.transform,
                new Vector3(-innerW * 0.5f, lineY, 0f), new Vector3(lineT, 0.02f, innerD), assets.markWhite, false);
            CreateVisualPrimitive("Line_Right", PrimitiveType.Cube, root.transform,
                new Vector3(innerW * 0.5f, lineY, 0f), new Vector3(lineT, 0.02f, innerD), assets.markWhite, false);
            CreateVisualPrimitive("Line_Center", PrimitiveType.Cube, root.transform,
                new Vector3(0f, lineY, 0f), new Vector3(lineT, 0.02f, innerD), assets.markWhite, false);
            CreateVisualPrimitive("CenterCircle", PrimitiveType.Cylinder, root.transform,
                new Vector3(0f, lineY, 0f), new Vector3(2.2f, 0.015f, 2.2f), assets.markWhite, false);
            CreateVisualPrimitive("CenterCircleInner", PrimitiveType.Cylinder, root.transform,
                new Vector3(0f, lineY + 0.006f, 0f), new Vector3(1.92f, 0.015f, 1.92f), assets.courtSurface, false);

            // Two basketball hoop stanchions at opposite ends (-X and +X)
            for (int side = -1; side <= 1; side += 2)
            {
                float postX = side * (innerW * 0.5f + 0.35f);
                float boardX = side * (innerW * 0.5f - 0.15f);
                float rimX = side * (innerW * 0.5f - 0.52f);

                CreateVisualPrimitive($"HoopPost_{side}", PrimitiveType.Cylinder, root.transform,
                    new Vector3(postX, 1.75f, 0f), new Vector3(0.14f, 1.65f, 0.14f), assets.signalPole);
                CreateVisualPrimitive($"HoopArm_{side}", PrimitiveType.Cube, root.transform,
                    new Vector3((postX + boardX) * 0.5f, 3.15f, 0f), new Vector3(0.60f, 0.12f, 0.12f), assets.signalPole);
                CreateVisualPrimitive($"Backboard_{side}", PrimitiveType.Cube, root.transform,
                    new Vector3(boardX, 3.30f, 0f), new Vector3(0.08f, 1.15f, 1.75f), assets.markWhite);
                CreateVisualPrimitive($"HoopRim_{side}", PrimitiveType.Cylinder, root.transform,
                    new Vector3(rimX, 2.95f, 0f), new Vector3(0.55f, 0.05f, 0.55f), assets.shopAwnings[0], false);
            }

            // Sideline spectator benches + corner shade trees
            Vector3 benchL = root.transform.TransformPoint(new Vector3(-2.4f, 0.14f, fullD * 0.5f - 0.45f));
            Vector3 benchR = root.transform.TransformPoint(new Vector3(2.4f, 0.14f, fullD * 0.5f - 0.45f));
            InstantiateProp(assets.streetBenchPrefab, root.transform, "CourtBench_L", benchL, root.transform.rotation, Vector3.one);
            InstantiateProp(assets.streetBenchPrefab, root.transform, "CourtBench_R", benchR, root.transform.rotation, Vector3.one);

            Vector3[] treeCorners =
            {
                new Vector3(-fullW * 0.46f, 0.14f, -fullD * 0.45f),
                new Vector3(fullW * 0.46f, 0.14f, -fullD * 0.45f)
            };
            for (int t = 0; t < treeCorners.Length; t++)
            {
                Vector3 worldTree = root.transform.TransformPoint(treeCorners[t]);
                InstantiateProp(assets.treePrefab, root.transform, $"CourtTree_{t}", worldTree, Quaternion.Euler(0f, t * 70f, 0f), Vector3.one * 0.85f);
                Vector3 bushLocal = treeCorners[t] + new Vector3(t == 0 ? 1.45f : -1.45f, 0f, 0.25f);
                InstantiateProp(assets.bushPrefab, root.transform, $"CourtBush_{t}", root.transform.TransformPoint(bushLocal), Quaternion.Euler(0f, t * 95f, 0f), Vector3.one * 0.82f);
            }
        }

        private static void CreateParkPlazaGameObject(
            string objName,
            Transform parent,
            BuildingFootprint fp,
            SmartCityAssetBundle assets,
            System.Random rng)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(fp.center.x, GroundY, fp.center.y);
            root.transform.rotation = Quaternion.Euler(0f, fp.yawDegrees, 0f);

            GetOrientedLocalDimensions(fp, out float fullW, out float fullD);

            // Stone border + lush green turf lawn
            CreateVisualPrimitive("ParkBorder", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.07f, 0f), new Vector3(fullW, 0.14f, fullD), assets.curb, false);
            CreateVisualPrimitive("ParkLawn", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.14f, 0f), new Vector3(fullW - 0.6f, 0.06f, fullD - 0.6f), assets.parkTurf, false);

            // Crisscrossing paved footpaths + central circular plaza
            CreateVisualPrimitive("Path_NS", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.18f, 0f), new Vector3(1.55f, 0.04f, fullD - 0.5f), assets.sidewalk, false);
            CreateVisualPrimitive("Path_EW", PrimitiveType.Cube, root.transform,
                new Vector3(0f, 0.18f, 0f), new Vector3(fullW - 0.5f, 0.04f, 1.55f), assets.sidewalk, false);
            CreateVisualPrimitive("CenterPad", PrimitiveType.Cylinder, root.transform,
                new Vector3(0f, 0.18f, 0f), new Vector3(3.8f, 0.04f, 3.8f), assets.sidewalk, false);

            // Centerpiece: alternate between a charming Park Gazebo and a decorative Shimmering Pond
            if (fp.matIndex % 2 == 0)
            {
                // Park Gazebo Pavilion
                CreateVisualPrimitive("GazeboFloor", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 0.30f, 0f), new Vector3(3.1f, 0.12f, 3.1f), assets.curb);
                for (int p = 0; p < 4; p++)
                {
                    float ang = (p * 90f + 45f) * Mathf.Deg2Rad;
                    CreateVisualPrimitive($"GazeboPost_{p}", PrimitiveType.Cylinder, root.transform,
                        new Vector3(Mathf.Cos(ang) * 1.15f, 1.45f, Mathf.Sin(ang) * 1.15f),
                        new Vector3(0.14f, 1.15f, 0.14f), assets.trunk);
                }
                CreateVisualPrimitive("GazeboRoofLower", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 2.75f, 0f), new Vector3(3.5f, 0.20f, 3.5f), assets.shopAwnings[1]);
                CreateVisualPrimitive("GazeboRoofCap", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 3.05f, 0f), new Vector3(2.1f, 0.22f, 2.1f), assets.buildingTrim);
            }
            else
            {
                // Decorative Park Pond
                CreateVisualPrimitive("PondRim", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 0.26f, 0f), new Vector3(3.5f, 0.14f, 3.5f), assets.curb);
                CreateVisualPrimitive("PondWater", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 0.30f, 0f), new Vector3(3.05f, 0.08f, 3.05f), assets.waterSurface, false);
                CreateVisualPrimitive("PondFeatureRock", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 0.42f, 0f), new Vector3(0.85f, 0.55f, 0.85f), assets.buildingTrim);
            }

            // 4 corner tree groves + inward-facing benches + park lamp
            Vector3[] treeLocals =
            {
                new Vector3(-fullW * 0.32f, 0.17f, -fullD * 0.32f),
                new Vector3(fullW * 0.32f, 0.17f, -fullD * 0.32f),
                new Vector3(-fullW * 0.32f, 0.17f, fullD * 0.32f),
                new Vector3(fullW * 0.32f, 0.17f, fullD * 0.32f)
            };
            for (int t = 0; t < treeLocals.Length; t++)
            {
                float tScale = 0.78f + (float)(rng.NextDouble() * 0.30);
                Vector3 worldTree = root.transform.TransformPoint(treeLocals[t]);
                InstantiateProp(assets.treePrefab, root.transform, $"ParkTree_{t}", worldTree, Quaternion.Euler(0f, t * 83f, 0f), Vector3.one * tScale);

                Vector3 bushLocal = new Vector3(treeLocals[t].x * 0.68f, 0.17f, treeLocals[t].z * 1.15f);
                float bScale = 0.76f + (float)(rng.NextDouble() * 0.24);
                InstantiateProp(assets.bushPrefab, root.transform, $"ParkBush_{t}", root.transform.TransformPoint(bushLocal), Quaternion.Euler(0f, t * 61f, 0f), Vector3.one * bScale);
            }

            Vector3 bench1 = root.transform.TransformPoint(new Vector3(-2.3f, 0.18f, 0.95f));
            Vector3 bench2 = root.transform.TransformPoint(new Vector3(2.3f, 0.18f, -0.95f));
            InstantiateProp(assets.streetBenchPrefab, root.transform, "ParkBench_0", bench1, root.transform.rotation * Quaternion.Euler(0f, 180f, 0f), Vector3.one * 0.92f);
            InstantiateProp(assets.streetBenchPrefab, root.transform, "ParkBench_1", bench2, root.transform.rotation, Vector3.one * 0.92f);

            Vector3 lampWorld = root.transform.TransformPoint(new Vector3(1.25f, 0.18f, 1.25f));
            InstantiateProp(assets.streetLightPrefab, root.transform, "ParkLamp", lampWorld, root.transform.rotation * Quaternion.Euler(0f, -45f, 0f), Vector3.one * 0.80f);
        }

        private static GameObject CreateVisualPrimitive(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material mat,
            bool castShadows = true)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            MaterialAndPrefabFactory.StripCollider(go);

            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        private static void InstantiateProp(
            GameObject prefab,
            Transform parent,
            string instanceName,
            Vector3 position,
            Quaternion rotation,
            Vector3 scale)
        {
            if (prefab == null)
            {
                return;
            }

            GameObject go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (go == null)
            {
                go = UnityEngine.Object.Instantiate(prefab, parent);
            }

            go.name = instanceName;
            go.transform.position = position;
            go.transform.rotation = rotation;
            go.transform.localScale = scale;
        }

        private static void AddFlatGroundQuad(MeshBuilderBuffer buf, float minX, float maxX, float minZ, float maxZ, float y)
        {
            Vector3 v0 = new Vector3(minX, y, minZ);
            Vector3 v1 = new Vector3(minX, y, maxZ);
            Vector3 v2 = new Vector3(maxX, y, maxZ);
            Vector3 v3 = new Vector3(maxX, y, minZ);
            buf.AddQuad(v0, v1, v2, v3,
                new Vector2(0f, 0f), new Vector2(0f, 10f), new Vector2(10f, 10f), new Vector2(10f, 0f),
                Vector3.up);
        }

        private static Vector3[] ExtendEndpointsForAsphalt(Vector3[] pts, float extendStart, float extendEnd)
        {
            Vector3[] copy = new Vector3[pts.Length];
            Array.Copy(pts, copy, pts.Length);

            if (extendStart > 0f && copy.Length >= 2)
            {
                Vector3 dStart = FlatNormalized(copy[0] - copy[1]);
                copy[0] += dStart * extendStart;
            }

            if (extendEnd > 0f && copy.Length >= 2)
            {
                int last = copy.Length - 1;
                Vector3 dEnd = FlatNormalized(copy[last] - copy[last - 1]);
                copy[last] += dEnd * extendEnd;
            }

            return copy;
        }

        private static void AppendHorizontalRibbon(
            MeshBuilderBuffer buf,
            Vector3[] pts,
            float leftRightOffsetMin,
            float leftRightOffsetMax,
            float y,
            float uvScale,
            bool respectDrivewayCutouts = false)
        {
            if (pts == null || pts.Length < 2)
            {
                return;
            }

            float accDist = 0f;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector3 p0 = pts[i];
                Vector3 p1 = pts[i + 1];
                float segLen = Vector3.Distance(p0, p1);
                if (segLen < 1e-4f)
                {
                    continue;
                }

                Vector3 t0 = GetPointTangent(pts, i);
                Vector3 t1 = GetPointTangent(pts, i + 1);
                Vector3 r0 = new Vector3(t0.z, 0f, -t0.x);
                Vector3 r1 = new Vector3(t1.z, 0f, -t1.x);

                Vector3 a0 = p0 + r0 * leftRightOffsetMin;
                Vector3 b0 = p0 + r0 * leftRightOffsetMax;
                Vector3 a1 = p1 + r1 * leftRightOffsetMin;
                Vector3 b1 = p1 + r1 * leftRightOffsetMax;
                a0.y = y; b0.y = y; a1.y = y; b1.y = y;

                if (respectDrivewayCutouts && ActiveDrivewayCutouts.Count > 0)
                {
                    Vector3 mid = (a0 + b0 + a1 + b1) * 0.25f;
                    if (IsInsideDrivewayCutout(mid, -0.05f, 1.8f))
                    {
                        accDist += segLen;
                        continue;
                    }
                }

                float v0 = accDist * uvScale;
                float v1 = (accDist + segLen) * uvScale;
                float u0 = leftRightOffsetMin * uvScale;
                float u1 = leftRightOffsetMax * uvScale;

                buf.AddQuad(a0, a1, b1, b0,
                    new Vector2(u0, v0), new Vector2(u0, v1), new Vector2(u1, v1), new Vector2(u1, v0),
                    Vector3.up);

                accDist += segLen;
            }
        }

        private static void AppendCurbAndSidewalkStrip(
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf,
            Vector3[] centerPts,
            float halfRoadWidth,
            bool rightSide,
            bool respectDrivewayCutouts = true)
        {
            float sign = rightSide ? 1f : -1f;
            Vector3[] edgePts = new Vector3[centerPts.Length];
            for (int i = 0; i < centerPts.Length; i++)
            {
                Vector3 tan = GetPointTangent(centerPts, i);
                Vector3 right = new Vector3(tan.z, 0f, -tan.x);
                edgePts[i] = centerPts[i] + right * (sign * halfRoadWidth);
            }

            AppendCurbAndSidewalkStripFromEdge(curbBuf, sidewalkBuf, edgePts, outwardIsRight: rightSide, respectDrivewayCutouts: respectDrivewayCutouts);
        }

        private static void AppendCurbAndSidewalkStripFromEdge(
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer sidewalkBuf,
            Vector3[] roadEdgePts,
            bool outwardIsRight,
            bool respectDrivewayCutouts = true)
        {
            if (roadEdgePts == null || roadEdgePts.Length < 2)
            {
                return;
            }

            float dirSign = outwardIsRight ? 1f : -1f;
            float accDist = 0f;

            for (int i = 0; i < roadEdgePts.Length - 1; i++)
            {
                Vector3 p0 = roadEdgePts[i];
                Vector3 p1 = roadEdgePts[i + 1];
                float segLen = Vector3.Distance(p0, p1);
                if (segLen < 1e-4f)
                {
                    continue;
                }

                if (respectDrivewayCutouts && ActiveDrivewayCutouts.Count > 0)
                {
                    Vector3 mid = (p0 + p1) * 0.5f;
                    if (IsInsideDrivewayCutout(mid, -0.05f, 1.8f))
                    {
                        accDist += segLen;
                        continue;
                    }
                }

                Vector3 t0 = GetPointTangent(roadEdgePts, i);
                Vector3 t1 = GetPointTangent(roadEdgePts, i + 1);
                Vector3 out0 = new Vector3(t0.z, 0f, -t0.x) * dirSign;
                Vector3 out1 = new Vector3(t1.z, 0f, -t1.x) * dirSign;

                // Vertical curb face facing the road
                Vector3 cb0 = new Vector3(p0.x, AsphaltY, p0.z);
                Vector3 cb1 = new Vector3(p1.x, AsphaltY, p1.z);
                Vector3 ct0 = new Vector3(p0.x, CurbHeight, p0.z);
                Vector3 ct1 = new Vector3(p1.x, CurbHeight, p1.z);
                Vector3 wallNormal = (-out0 - out1).normalized;
                curbBuf.AddQuad(cb0, ct0, ct1, cb1,
                    new Vector2(0f, accDist), new Vector2(0.15f, accDist), new Vector2(0.15f, accDist + segLen), new Vector2(0f, accDist + segLen),
                    wallNormal);

                // Curb top strip
                Vector3 co0 = new Vector3(p0.x + out0.x * CurbWidth, CurbHeight, p0.z + out0.z * CurbWidth);
                Vector3 co1 = new Vector3(p1.x + out1.x * CurbWidth, CurbHeight, p1.z + out1.z * CurbWidth);
                curbBuf.AddQuad(ct0, co0, co1, ct1,
                    new Vector2(0f, accDist), new Vector2(0.25f, accDist), new Vector2(0.25f, accDist + segLen), new Vector2(0f, accDist + segLen),
                    Vector3.up);

                // Sidewalk top strip (tiled 1.0 UV = 2.0 m paver tiles)
                Vector3 si0 = new Vector3(co0.x, SidewalkHeight, co0.z);
                Vector3 si1 = new Vector3(co1.x, SidewalkHeight, co1.z);
                Vector3 so0 = new Vector3(p0.x + out0.x * (CurbWidth + SidewalkWidth), SidewalkHeight, p0.z + out0.z * (CurbWidth + SidewalkWidth));
                Vector3 so1 = new Vector3(p1.x + out1.x * (CurbWidth + SidewalkWidth), SidewalkHeight, p1.z + out1.z * (CurbWidth + SidewalkWidth));
                float v0 = accDist * 0.5f;
                float v1 = (accDist + segLen) * 0.5f;
                sidewalkBuf.AddQuad(si0, so0, so1, si1,
                    new Vector2(0f, v0), new Vector2(1f, v0), new Vector2(1f, v1), new Vector2(0f, v1),
                    Vector3.up);

                // Sidewalk outer drop wall down to GroundY
                Vector3 sb0 = new Vector3(so0.x, GroundY, so0.z);
                Vector3 sb1 = new Vector3(so1.x, GroundY, so1.z);
                sidewalkBuf.AddQuad(so0, sb0, sb1, so1,
                    new Vector2(0f, v0), new Vector2(0.1f, v0), new Vector2(0.1f, v1), new Vector2(0f, v1),
                    (out0 + out1).normalized);

                accDist += segLen;
            }
        }

        private static void AppendDashedLine(
            MeshBuilderBuffer buf,
            Vector3[] pts,
            float lateralOffset,
            float width,
            float dashLen,
            float gapLen,
            float y)
        {
            if (pts == null || pts.Length < 2)
            {
                return;
            }

            float[] cumLens = new float[pts.Length];
            Vector3[] tans = new Vector3[pts.Length];
            RoadSplineUtility.BuildArcLengthTableFromPolyline(pts, cumLens, tans);
            float total = RoadSplineUtility.TotalLength(cumLens);
            if (total < dashLen)
            {
                return;
            }

            float halfW = width * 0.5f;
            float stride = dashLen + gapLen;
            for (float start = 1.5f; start + 1.0f < total - 1.5f; start += stride)
            {
                float end = Mathf.Min(start + dashLen, total - 1.0f);
                RoadSplineUtility.SampleAtDistance(pts, cumLens, start, out Vector3 p0, out Vector3 t0, tans);
                RoadSplineUtility.SampleAtDistance(pts, cumLens, end, out Vector3 p1, out Vector3 t1, tans);
                t0 = FlatNormalized(t0);
                t1 = FlatNormalized(t1);
                Vector3 r0 = new Vector3(t0.z, 0f, -t0.x);
                Vector3 r1 = new Vector3(t1.z, 0f, -t1.x);

                Vector3 c0 = p0 + r0 * lateralOffset;
                Vector3 c1 = p1 + r1 * lateralOffset;
                Vector3 a0 = c0 - r0 * halfW;
                Vector3 b0 = c0 + r0 * halfW;
                Vector3 a1 = c1 - r1 * halfW;
                Vector3 b1 = c1 + r1 * halfW;
                a0.y = y; b0.y = y; a1.y = y; b1.y = y;

                buf.AddQuad(a0, a1, b1, b0, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
            }
        }

        private static void AppendAnnulus(
            MeshBuilderBuffer buf,
            Vector3 center,
            float rInner,
            float rOuter,
            float y,
            int segments)
        {
            AppendAnnulusArc(buf, center, rInner, rOuter, 0f, Mathf.PI * 2f, y, segments);
        }

        private static void AppendAnnulusArc(
            MeshBuilderBuffer buf,
            Vector3 center,
            float rInner,
            float rOuter,
            float startAng,
            float endAng,
            float y,
            int segments)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = Mathf.Lerp(startAng, endAng, (float)i / segments);
                float a1 = Mathf.Lerp(startAng, endAng, (float)(i + 1) / segments);

                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));

                Vector3 in0 = new Vector3(center.x + d0.x * rInner, y, center.z + d0.z * rInner);
                Vector3 out0 = new Vector3(center.x + d0.x * rOuter, y, center.z + d0.z * rOuter);
                Vector3 out1 = new Vector3(center.x + d1.x * rOuter, y, center.z + d1.z * rOuter);
                Vector3 in1 = new Vector3(center.x + d1.x * rInner, y, center.z + d1.z * rInner);

                buf.AddQuad(in0, out0, out1, in1,
                    new Vector2(0f, (float)i / segments),
                    new Vector2(1f, (float)i / segments),
                    new Vector2(1f, (float)(i + 1) / segments),
                    new Vector2(0f, (float)(i + 1) / segments),
                    Vector3.up);
            }
        }

        private static void AppendCylindricalWall(
            MeshBuilderBuffer buf,
            Vector3 center,
            float radius,
            float yBottom,
            float yTop,
            int segments,
            bool outwardNormal)
        {
            for (int i = 0; i < segments; i++)
            {
                float a0 = (float)i / segments * Mathf.PI * 2f;
                float a1 = (float)(i + 1) / segments * Mathf.PI * 2f;
                Vector3 d0 = new Vector3(Mathf.Cos(a0), 0f, Mathf.Sin(a0));
                Vector3 d1 = new Vector3(Mathf.Cos(a1), 0f, Mathf.Sin(a1));

                Vector3 b0 = new Vector3(center.x + d0.x * radius, yBottom, center.z + d0.z * radius);
                Vector3 t0 = new Vector3(center.x + d0.x * radius, yTop, center.z + d0.z * radius);
                Vector3 t1 = new Vector3(center.x + d1.x * radius, yTop, center.z + d1.z * radius);
                Vector3 b1 = new Vector3(center.x + d1.x * radius, yBottom, center.z + d1.z * radius);
                Vector3 n = ((d0 + d1) * 0.5f).normalized * (outwardNormal ? 1f : -1f);

                buf.AddQuad(b0, t0, t1, b1, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, n);
            }
        }

        private static void AddCenteredOrientedQuad(
            MeshBuilderBuffer buf,
            Vector3 center,
            Vector3 fwd,
            Vector3 right,
            float width,
            float length,
            float y)
        {
            float hw = width * 0.5f;
            float hl = length * 0.5f;

            Vector3 v0 = center - right * hw - fwd * hl;
            Vector3 v1 = center - right * hw + fwd * hl;
            Vector3 v2 = center + right * hw + fwd * hl;
            Vector3 v3 = center + right * hw - fwd * hl;
            v0.y = y; v1.y = y; v2.y = y; v3.y = y;

            buf.AddQuad(v0, v1, v2, v3, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
        }

        private static Vector3 GetPointTangent(Vector3[] pts, int index)
        {
            if (pts.Length < 2)
            {
                return Vector3.forward;
            }

            Vector3 dir;
            if (index == 0)
            {
                dir = pts[1] - pts[0];
            }
            else if (index == pts.Length - 1)
            {
                dir = pts[pts.Length - 1] - pts[pts.Length - 2];
            }
            else
            {
                dir = pts[index + 1] - pts[index - 1];
            }

            return FlatNormalized(dir);
        }

        private static Vector3 FlatNormalized(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-8f ? v.normalized : Vector3.forward;
        }

        private static Vector3 ComputeLineIntersectionXZ(Vector3 p1, Vector3 d1, Vector3 p2, Vector3 d2)
        {
            float det = d1.x * (-d2.z) - d1.z * (-d2.x);
            if (Mathf.Abs(det) < 0.08f)
            {
                return (p1 + p2) * 0.5f;
            }

            Vector3 rhs = p2 - p1;
            float t = (rhs.x * (-d2.z) - rhs.z * (-d2.x)) / det;
            return p1 + d1 * t;
        }

        private static bool IsNearAnyIntersection(RoadGraph graph, Vector3 pos, float extraMargin)
        {
            if (graph.intersections == null)
            {
                return false;
            }

            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null)
                {
                    continue;
                }

                float dx = pos.x - node.centerPosition.x;
                float dz = pos.z - node.centerPosition.z;
                float r = node.clearanceRadius + extraMargin;
                if (dx * dx + dz * dz < r * r)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsInsideAnyRoadClearance(RoadGraph graph, Vector3 pos, float extraPadding, string ignoreCorridorId)
        {
            if (graph.corridors == null)
            {
                return false;
            }

            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.corridorId == ignoreCorridorId || cor.trimmedCenterlinePoints == null)
                {
                    continue;
                }

                float r = cor.roadWidth * 0.5f + extraPadding;
                for (int i = 0; i < cor.trimmedCenterlinePoints.Length; i++)
                {
                    Vector3 p = cor.trimmedCenterlinePoints[i];
                    float dx = pos.x - p.x;
                    float dz = pos.z - p.z;
                    if (dx * dx + dz * dz < r * r)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static Mesh RegisterMesh(MeshBuilderBuffer buf, List<Mesh> list)
        {
            Mesh m = buf.ToMesh();
            list.Add(m);
            return m;
        }

        private static void PersistMeshesAsset(List<Mesh> meshes, string assetPath)
        {
            if (meshes == null || meshes.Count == 0 || string.IsNullOrEmpty(assetPath))
            {
                return;
            }

            if (AssetDatabase.LoadMainAssetAtPath(assetPath) != null)
            {
                AssetDatabase.DeleteAsset(assetPath);
            }

            AssetDatabase.CreateAsset(meshes[0], assetPath);
            for (int i = 1; i < meshes.Count; i++)
            {
                AssetDatabase.AddObjectToAsset(meshes[i], assetPath);
            }

            AssetDatabase.SaveAssets();
        }

        private static void CreateMeshObject(
            string objName,
            Transform parent,
            Mesh mesh,
            Material material,
            bool castShadows)
        {
            GameObject go = new GameObject(objName);
            go.transform.SetParent(parent, false);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = mesh;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = material;
            mr.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            mr.receiveShadows = true;
        }

        private static Transform CreateContainer(string name, Transform parent)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void ClearChildren(Transform root)
        {
            for (int i = root.childCount - 1; i >= 0; i--)
            {
                UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
            }
        }
    }
}
