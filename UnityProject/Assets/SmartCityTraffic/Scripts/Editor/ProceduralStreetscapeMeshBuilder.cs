using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Editor
{
    public static class ProceduralStreetscapeMeshBuilder
    {
        public const float CurbWidth = 0.25f;
        public const float SidewalkWidth = 2.00f;
        public const float CurbHeight = 0.15f;
        public const float SidewalkHeight = 0.14f;
        public const float GroundY = -0.05f;
        public const float AsphaltY = 0.00f;
        public const float MarkingY = 0.015f;

        [Serializable]
        private class OsmBuildingFile
        {
            public List<OsmBuildingRecord> buildings;
        }

        [Serializable]
        private class OsmBuildingRecord
        {
            public string id;
            public string name;
            public float height;
            public int style;
            public List<OsmPointXZ> points;
        }

        [Serializable]
        private class OsmPointXZ
        {
            public float x;
            public float z;
        }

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
            public Vector3 trailingCorner;
            public Vector3 leadingCorner;
        }

        private struct BuildingFootprint
        {
            public Vector2 center;
            public Vector2 halfSize;
            public float height;
            public int matIndex;
            public bool hasUpperTier;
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

            MeshBuilderBuffer groundBuf = new MeshBuilderBuffer("Mesh_DistrictGround");
            MeshBuilderBuffer asphaltBuf = new MeshBuilderBuffer("Mesh_AsphaltNetwork");
            MeshBuilderBuffer curbBuf = new MeshBuilderBuffer("Mesh_Curbs");
            MeshBuilderBuffer sidewalkBuf = new MeshBuilderBuffer("Mesh_Sidewalks");
            MeshBuilderBuffer grassBuf = new MeshBuilderBuffer("Mesh_RoundaboutGrass");
            MeshBuilderBuffer markWhiteBuf = new MeshBuilderBuffer("Mesh_Markings_White");
            MeshBuilderBuffer markYellowBuf = new MeshBuilderBuffer("Mesh_Markings_Yellow");

            bool isBengaluru = graph.topologyMode == CityTopologyMode.BengaluruCBD;
            if (isBengaluru)
            {
                AddFlatGroundQuad(groundBuf, -2200f, 2200f, -2100f, 1400f, -0.25f);
                BuildParksGeometry(graph, grassBuf, -0.04f);
            }
            else
            {
                AddFlatGroundQuad(groundBuf, -210f, 210f, -140f, 150f, GroundY);
            }

            // 2. Corridors: miter-smoothed asphalt, curbs, sidewalks, lane markings
            BuildCorridorGeometry(graph, asphaltBuf, curbBuf, sidewalkBuf, markWhiteBuf, markYellowBuf);

            // 3. Intersections, degree-2 bridges, and roundabouts (zero gaps/splits!)
            BuildIntersectionAndRoundaboutGeometry(graph, asphaltBuf, curbBuf, sidewalkBuf, grassBuf, markWhiteBuf);

            // 4. Real 3D OSM Bengaluru CBD Buildings (batched by facade style) OR compact district buildings
            List<Mesh> persistedMeshes = new List<Mesh>(14);
            Mesh groundMesh = RegisterMesh(groundBuf, persistedMeshes);
            Mesh asphaltMesh = RegisterMesh(asphaltBuf, persistedMeshes);
            Mesh curbMesh = RegisterMesh(curbBuf, persistedMeshes);
            Mesh sidewalkMesh = RegisterMesh(sidewalkBuf, persistedMeshes);
            Mesh grassMesh = RegisterMesh(grassBuf, persistedMeshes);
            Mesh whiteMarkMesh = RegisterMesh(markWhiteBuf, persistedMeshes);
            Mesh yellowMarkMesh = RegisterMesh(markYellowBuf, persistedMeshes);

            List<MeshBuilderBuffer> realBuildingFacadeBufs = null;
            MeshBuilderBuffer realBuildingRoofBuf = null;
            if (isBengaluru)
            {
                BuildRealBengaluruOsmBuildings(graph, assets, out realBuildingFacadeBufs, out realBuildingRoofBuf);
            }

            List<Mesh> realFacadeMeshes = new List<Mesh>(4);
            Mesh realRoofMesh = null;
            if (realBuildingFacadeBufs != null)
            {
                for (int i = 0; i < realBuildingFacadeBufs.Count; i++)
                {
                    if (realBuildingFacadeBufs[i].vertices.Count > 0)
                    {
                        realFacadeMeshes.Add(RegisterMesh(realBuildingFacadeBufs[i], persistedMeshes));
                    }
                    else
                    {
                        realFacadeMeshes.Add(null);
                    }
                }
            }
            if (realBuildingRoofBuf != null && realBuildingRoofBuf.vertices.Count > 0)
            {
                realRoofMesh = RegisterMesh(realBuildingRoofBuf, persistedMeshes);
            }

            PersistMeshesAsset(persistedMeshes, meshesAssetPath);

            CreateMeshObject("DistrictGround", root, groundMesh, assets.ground, false);
            CreateMeshObject("AsphaltRoadways", root, asphaltMesh, assets.asphalt, false);
            CreateMeshObject("RaisedCurbs", root, curbMesh, assets.curb, true);
            CreateMeshObject("Sidewalks", root, sidewalkMesh, assets.sidewalk, false);
            CreateMeshObject("RoundaboutIslandGrass", root, grassMesh, assets.grass, false);
            CreateMeshObject("RoadMarkings_White", root, whiteMarkMesh, assets.markWhite, false);
            CreateMeshObject("RoadMarkings_Yellow", root, yellowMarkMesh, assets.markYellow, false);

            Transform propsRoot = CreateContainer("StreetProps", root);
            Transform buildingsRoot = CreateContainer("UrbanBuildings", root);

            if (isBengaluru)
            {
                for (int i = 0; i < realFacadeMeshes.Count; i++)
                {
                    if (realFacadeMeshes[i] != null)
                    {
                        Material mat = assets.buildingFacades != null && assets.buildingFacades.Length > 0
                            ? assets.buildingFacades[i % assets.buildingFacades.Length]
                            : assets.curb;
                        CreateMeshObject($"BengaluruBuildings_Style{i}", buildingsRoot, realFacadeMeshes[i], mat, true);
                    }
                }
                if (realRoofMesh != null)
                {
                    CreateMeshObject("BengaluruBuildings_Roofs", buildingsRoot, realRoofMesh, assets.buildingTrim != null ? assets.buildingTrim : assets.curb, false);
                }
            }
            else
            {
                PlaceUrbanBuildings(graph, assets, buildingsRoot);
            }

            PlaceRoundaboutIslandProps(graph, assets, propsRoot);
            PlaceStreetLightsAndSignsAndFurniture(graph, assets, propsRoot);
        }

        private static void BuildRealBengaluruOsmBuildings(
            RoadGraph graph,
            SmartCityAssetBundle assets,
            out List<MeshBuilderBuffer> facadeBufs,
            out MeshBuilderBuffer roofBuf)
        {
            int styleCount = assets.buildingFacades != null && assets.buildingFacades.Length > 0
                ? Mathf.Min(assets.buildingFacades.Length, 4)
                : 4;
            facadeBufs = new List<MeshBuilderBuffer>(styleCount);
            for (int s = 0; s < styleCount; s++)
            {
                facadeBufs.Add(new MeshBuilderBuffer($"Mesh_BengaluruBuildings_Style{s}"));
            }
            roofBuf = new MeshBuilderBuffer("Mesh_BengaluruBuildings_Roofs");

            TextAsset buildingsAsset = Resources.Load<TextAsset>("Data/bengaluru_cbd_buildings");
            if (buildingsAsset == null)
            {
                Debug.LogWarning("[ProceduralStreetscapeMeshBuilder] Resources/Data/bengaluru_cbd_buildings.json not found. Run fetch_bengaluru_buildings.py to import real OSM 3D Bengaluru CBD buildings (random placeholder cubes disabled).");
                return;
            }

            OsmBuildingFile file = JsonUtility.FromJson<OsmBuildingFile>(buildingsAsset.text);
            if (file == null || file.buildings == null || file.buildings.Count == 0)
            {
                return;
            }

            List<ClearanceSample> roadClearances = BuildRoadClearanceSamples(graph);
            float baseY = -0.10f;
            int extrudedCount = 0;

            for (int i = 0; i < file.buildings.Count; i++)
            {
                OsmBuildingRecord rec = file.buildings[i];
                if (rec == null || rec.points == null || rec.points.Count < 3)
                {
                    continue;
                }

                List<Vector2> poly = new List<Vector2>(rec.points.Count);
                Vector2 centroid = Vector2.zero;
                for (int p = 0; p < rec.points.Count; p++)
                {
                    Vector2 pt = new Vector2(rec.points[p].x, rec.points[p].z);
                    if (poly.Count == 0 || (poly[poly.Count - 1] - pt).sqrMagnitude > 0.25f)
                    {
                        poly.Add(pt);
                        centroid += pt;
                    }
                }

                if (poly.Count >= 3 && (poly[0] - poly[poly.Count - 1]).sqrMagnitude < 0.25f)
                {
                    centroid -= poly[poly.Count - 1];
                    poly.RemoveAt(poly.Count - 1);
                }

                if (poly.Count < 3) continue;
                centroid /= poly.Count;

                // Ensure building footprint does not sit inside an active road carriageway
                bool overlapsRoad = false;
                for (int rc = 0; rc < roadClearances.Count; rc++)
                {
                    ClearanceSample s = roadClearances[rc];
                    float r = s.minClearRadius * 0.72f;
                    if ((s.pos - centroid).sqrMagnitude < r * r)
                    {
                        overlapsRoad = true;
                        break;
                    }
                }
                if (overlapsRoad) continue;

                // Ensure consistent CCW winding in XZ
                float signedArea = 0f;
                for (int p = 0; p < poly.Count; p++)
                {
                    Vector2 a = poly[p];
                    Vector2 b = poly[(p + 1) % poly.Count];
                    signedArea += a.x * b.y - b.x * a.y;
                }
                if (signedArea < 0f)
                {
                    poly.Reverse();
                }

                float height = Mathf.Clamp(rec.height > 1f ? rec.height : 12f, 5f, 110f);
                float topY = baseY + height;
                MeshBuilderBuffer wallBuf = facadeBufs[Mathf.Abs(rec.style) % styleCount];

                // Extrude exterior vertical walls
                for (int p = 0; p < poly.Count; p++)
                {
                    Vector2 a = poly[p];
                    Vector2 b = poly[(p + 1) % poly.Count];
                    float edgeLen = Vector2.Distance(a, b);
                    if (edgeLen < 0.2f) continue;

                    // Outward normal for CCW polygon in XZ: edge dir (dx, dz) -> outward right normal (dz, -dx)
                    Vector2 d = (b - a) / edgeLen;
                    Vector3 normal = new Vector3(d.y, 0f, -d.x);

                    Vector3 v0 = new Vector3(a.x, baseY, a.y);
                    Vector3 v1 = new Vector3(a.x, topY, a.y);
                    Vector3 v2 = new Vector3(b.x, topY, b.y);
                    Vector3 v3 = new Vector3(b.x, baseY, b.y);

                    float uSpan = edgeLen * 0.12f;
                    float vSpan = height * 0.12f;
                    wallBuf.AddQuad(v0, v1, v2, v3,
                        new Vector2(0f, 0f), new Vector2(0f, vSpan), new Vector2(uSpan, vSpan), new Vector2(uSpan, 0f),
                        normal);
                }

                // Triangulate real polygon roof
                TriangulatePolygonXZ(poly, roofBuf, topY);
                extrudedCount++;
            }

            Debug.Log($"[ProceduralStreetscapeMeshBuilder] Extruded {extrudedCount} real OpenStreetMap 3D Bengaluru CBD buildings.");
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

                IntersectionNode fromNode = graph.GetIntersection(cor.fromNodeId);
                IntersectionNode toNode = graph.GetIntersection(cor.toNodeId);

                float extStart = fromNode != null ? (fromNode.clearanceRadius > 0.2f ? 1.85f : 0.45f) : 0f;
                float extEnd = toNode != null ? (toNode.clearanceRadius > 0.2f ? 1.85f : 0.45f) : 0f;

                Vector3[] asphaltPts = ExtendEndpointsForAsphalt(basePts, extStart, extEnd);
                AppendHorizontalRibbon(asphaltBuf, asphaltPts, -halfW, halfW, AsphaltY, 0.25f);

                // Curbs and sidewalks along both edges of the trimmed corridor
                AppendCurbAndSidewalkStrip(curbBuf, sidewalkBuf, basePts, halfW, true);
                AppendCurbAndSidewalkStrip(curbBuf, sidewalkBuf, basePts, halfW, false);

                // Solid white edge lines
                float edgeCenter = halfW - 0.18f;
                AppendHorizontalRibbon(markWhiteBuf, basePts, edgeCenter - 0.07f, edgeCenter + 0.07f, MarkingY, 1f);
                AppendHorizontalRibbon(markWhiteBuf, basePts, -edgeCenter - 0.07f, -edgeCenter + 0.07f, MarkingY, 1f);

                if (!cor.isOneWay)
                {
                    AppendHorizontalRibbon(markYellowBuf, basePts, -0.20f, -0.08f, MarkingY, 1f);
                    AppendHorizontalRibbon(markYellowBuf, basePts, 0.08f, 0.20f, MarkingY, 1f);

                    if (cor.lanesPerDirection >= 2)
                    {
                        AppendDashedLine(markWhiteBuf, basePts, cor.laneWidth, 0.14f, 3.0f, 4.5f, MarkingY);
                        AppendDashedLine(markWhiteBuf, basePts, -cor.laneWidth, 0.14f, 3.0f, 4.5f, MarkingY);
                    }
                }
                else
                {
                    if (cor.lanesPerDirection >= 2)
                    {
                        for (int d = 1; d < cor.lanesPerDirection; d++)
                        {
                            float divOffset = (d - cor.lanesPerDirection * 0.5f) * cor.laneWidth;
                            AppendDashedLine(markWhiteBuf, basePts, divOffset, 0.14f, 3.0f, 4.5f, MarkingY);
                        }
                    }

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

            bool isBengaluru = graph.topologyMode == CityTopologyMode.BengaluruCBD;
            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null)
                {
                    continue;
                }

                if (node.intersectionType == IntersectionType.Roundabout && !isBengaluru)
                {
                    BuildRoundaboutGeometry(graph, node, asphaltBuf, curbBuf, sidewalkBuf, grassBuf, markWhiteBuf);
                    BuildApproachMarkings(node, markWhiteBuf);
                }
                else if (isBengaluru)
                {
                    List<JunctionArmInfo> arms = GatherJunctionArms(graph, node);
                    if (arms.Count == 2 && !node.isSignalized && node.intersectionType != IntersectionType.Roundabout)
                    {
                        // Seamless mitered bridge at degree-2 connector nodes (zero mid-road gaps!)
                        BuildDegree2AsphaltBridge(node, arms[0], arms[1], asphaltBuf);
                    }
                    else if (arms.Count >= 2)
                    {
                        BuildSignalizedIntersectionDeck(graph, node, asphaltBuf, curbBuf, sidewalkBuf);
                    }

                    if (node.roundaboutRing != null)
                    {
                        BuildCentralRoundaboutIslandOnly(node.roundaboutRing, curbBuf, grassBuf, sidewalkBuf, markWhiteBuf);
                    }

                    if (node.isSignalized || node.intersectionType == IntersectionType.Roundabout)
                    {
                        BuildApproachMarkings(node, markWhiteBuf);
                    }
                }
                else
                {
                    BuildSignalizedIntersectionDeck(graph, node, asphaltBuf, curbBuf, sidewalkBuf);
                    BuildApproachMarkings(node, markWhiteBuf);
                }
            }
        }

        private static void BuildDegree2AsphaltBridge(
            IntersectionNode node,
            JunctionArmInfo a,
            JunctionArmInfo b,
            MeshBuilderBuffer asphaltBuf)
        {
            // Fill the exact quad + center fan between the two incident road mouths so bends & width transitions never crack
            Vector3 c = new Vector3(node.centerPosition.x, AsphaltY - 0.002f, node.centerPosition.z);
            Vector3 a0 = new Vector3(a.trailingCorner.x, AsphaltY - 0.002f, a.trailingCorner.z);
            Vector3 a1 = new Vector3(a.leadingCorner.x, AsphaltY - 0.002f, a.leadingCorner.z);
            Vector3 b0 = new Vector3(b.trailingCorner.x, AsphaltY - 0.002f, b.trailingCorner.z);
            Vector3 b1 = new Vector3(b.leadingCorner.x, AsphaltY - 0.002f, b.leadingCorner.z);

            asphaltBuf.AddTriangle(c, a1, a0, Vector3.up);
            asphaltBuf.AddTriangle(c, b0, a1, Vector3.up);
            asphaltBuf.AddTriangle(c, b1, b0, Vector3.up);
            asphaltBuf.AddTriangle(c, a0, b1, Vector3.up);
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
            const float innerR = CityTopologyBuilder.RoundaboutCenterIslandRadius;
            const float outerR = CityTopologyBuilder.RoundaboutOuterApronRadius;
            const int segs = 64;

            AppendAnnulus(asphaltBuf, c, innerR - 0.1f, outerR + 0.15f, AsphaltY, segs);

            AppendAnnulus(curbBuf, c, 9.4f, innerR, CurbHeight + 0.01f, segs);
            AppendCylindricalWall(curbBuf, c, innerR, AsphaltY, CurbHeight + 0.01f, segs, outwardNormal: true);
            AppendAnnulus(grassBuf, c, 3.55f, 9.45f, 0.22f, segs);
            AppendAnnulus(sidewalkBuf, c, 0f, 3.65f, 0.24f, 32);

            AppendAnnulus(markWhiteBuf, c, innerR + 0.16f, innerR + 0.30f, MarkingY, segs);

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

                        AppendCurbAndSidewalkStripFromEdge(curbBuf, sidewalkBuf, arcPts, outwardIsRight: true);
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

                float angleSpan = b.angleRad - a.angleRad;
                while (angleSpan <= 0f)
                {
                    angleSpan += Mathf.PI * 2f;
                }

                Vector3 p0 = a.leadingCorner;
                Vector3 p2 = b.trailingCorner;
                Vector3[] cornerCurve;

                if (angleSpan > 2.45f)
                {
                    cornerCurve = new[] { p0, Vector3.Lerp(p0, p2, 0.5f), p2 };
                }
                else
                {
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

                AppendCurbAndSidewalkStripFromEdge(curbBuf, sidewalkBuf, cornerCurve, outwardIsRight: true);
            }

            Vector3 center = new Vector3(node.centerPosition.x, AsphaltY - 0.001f, node.centerPosition.z);
            for (int p = 0; p < perimeter.Count; p++)
            {
                Vector3 v1 = perimeter[p];
                Vector3 v2 = perimeter[(p + 1) % perimeter.Count];
                v1.y = AsphaltY - 0.001f;
                v2.y = AsphaltY - 0.001f;
                asphaltBuf.AddTriangle(center, v2, v1, Vector3.up);
            }

            // Guarantee full solid asphalt bridge from every arm mouth straight into junction center
            for (int k = 0; k < arms.Count; k++)
            {
                JunctionArmInfo a = arms[k];
                Vector3 m0 = new Vector3(a.trailingCorner.x, AsphaltY - 0.0015f, a.trailingCorner.z);
                Vector3 m1 = new Vector3(a.leadingCorner.x, AsphaltY - 0.0015f, a.leadingCorner.z);
                Vector3 c0 = center + a.rightDir * (a.halfRoadWidth * 0.7f);
                Vector3 c1 = center - a.rightDir * (a.halfRoadWidth * 0.7f);
                c0.y = AsphaltY - 0.0015f;
                c1.y = AsphaltY - 0.0015f;
                asphaltBuf.AddQuad(m0, c0, c1, m1, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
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

                if (lane.TotalLength >= 15.0f)
                {
                    lane.SampleAtDistance(lane.TotalLength - 10.5f, out Vector3 arrowPos, out Vector3 arrowTan);
                    arrowTan = FlatNormalized(arrowTan);
                    Vector3 arrowRight = new Vector3(arrowTan.z, 0f, -arrowTan.x);
                    DetermineLaneTurns(node, lane, out bool hasStraight, out bool hasLeft, out bool hasRight);
                    AddLaneTurnArrow(markWhiteBuf, arrowPos, arrowTan, arrowRight, hasStraight, hasLeft, hasRight, MarkingY);
                }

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
            }

            if (node.isSignalized && node.outgoingLanes != null)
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
                    Vector3 xwalkCenter = startPos - startTan * 1.15f;
                    float span = lane.laneWidth - 0.25f;
                    float startX = -span * 0.5f + 0.32f;
                    for (float x = startX; x <= span * 0.5f - 0.25f; x += 0.85f)
                    {
                        AddCenteredOrientedQuad(markWhiteBuf, xwalkCenter + right * x, startTan, right, 0.42f, 2.35f, MarkingY);
                    }
                }
            }
        }

        private static void PlaceOneWaySurfaceArrows(MeshBuilderBuffer markWhiteBuf, CorridorSegmentData cor)
        {
            if (cor.forwardLanes == null)
            {
                return;
            }

            float y = MarkingY + 0.001f;
            for (int l = 0; l < cor.forwardLanes.Count; l++)
            {
                LaneSegment lane = cor.forwardLanes[l];
                if (lane == null || lane.TotalLength < 12.0f)
                {
                    continue;
                }

                int arrowCount = Mathf.Clamp(Mathf.FloorToInt(lane.TotalLength / 18.0f), 2, 6);
                for (int k = 0; k < arrowCount; k++)
                {
                    float frac = (k + 0.5f) / arrowCount;
                    float dist = Mathf.Lerp(7.0f, Mathf.Max(7.0f, lane.TotalLength - 14.0f), frac);
                    lane.SampleAtDistance(dist, out Vector3 pos, out Vector3 tan);
                    tan = FlatNormalized(tan);
                    Vector3 right = new Vector3(tan.z, 0f, -tan.x);

                    AddArrowQuad(markWhiteBuf, pos, tan, right, -0.16f, 0.16f, -1.70f, 0.48f, y);
                    AddStraightArrowHead(markWhiteBuf, pos, tan, right, 1.70f, 0.20f, 0.48f, 0.64f, 0.16f, y);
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
                AddArrowQuad(buf, center, fwd, right, -0.14f, 0.14f, -1.60f, 0.45f, y);
                AddStraightArrowHead(buf, center, fwd, right, 1.65f, 0.25f, 0.45f, 0.58f, 0.14f, y);

                if (left) AddCombinedTurnBranch(buf, center, fwd, right, -1f, y);
                if (rightTurn) AddCombinedTurnBranch(buf, center, fwd, right, 1f, y);
                return;
            }

            AddArrowQuad(buf, center, fwd, right, -0.14f, 0.14f, -1.55f, -0.25f, y);
            if (left) AddPureTurnArm(buf, center, fwd, right, -1f, y);
            if (rightTurn) AddPureTurnArm(buf, center, fwd, right, 1f, y);
        }

        private static void AddPureTurnArm(MeshBuilderBuffer buf, Vector3 center, Vector3 fwd, Vector3 right, float sideSign, float y)
        {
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

            Vector3 tip = ArrowPt(center, fwd, right, sideSign * 1.28f, 0.45f, y);
            Vector3 topWing = ArrowPt(center, fwd, right, sideSign * 0.58f, 0.45f + 0.46f, y);
            Vector3 botWing = ArrowPt(center, fwd, right, sideSign * 0.58f, 0.45f - 0.46f, y);
            Vector3 topInner = ArrowPt(center, fwd, right, sideSign * 0.76f, 0.45f + 0.14f, y);
            Vector3 botInner = ArrowPt(center, fwd, right, sideSign * 0.76f, 0.45f - 0.14f, y);

            buf.AddTriangle(topWing, tip, topInner, Vector3.up);
            buf.AddTriangle(topInner, tip, botInner, Vector3.up);
            buf.AddTriangle(botInner, tip, botWing, Vector3.up);
        }

        private static void AddCombinedTurnBranch(MeshBuilderBuffer buf, Vector3 center, Vector3 fwd, Vector3 right, float sideSign, float y)
        {
            Vector2 b0 = new Vector2(0f, -0.50f);
            Vector2 b1 = new Vector2(sideSign * 0.34f, 0.00f);
            Vector2 b2 = new Vector2(sideSign * 0.82f, 0.35f);
            Vector2 tip2D = new Vector2(sideSign * 1.25f, 0.62f);

            Vector2 headDir = (tip2D - b2).normalized;
            Vector2 b3 = b2 + headDir * 0.06f;

            Vector2[] spine = { b0, b1, b2, b3 };
            AddMiteredRibbon2D(buf, center, fwd, right, spine, 0.12f, y);

            Vector2 upperPerp = new Vector2(-sideSign * Mathf.Abs(headDir.y), Mathf.Abs(headDir.x));
            Vector2 wingBackCenter = b3 - headDir * 0.14f;

            Vector3 tip = ArrowPt(center, fwd, right, tip2D.x, tip2D.y, y);
            Vector2 uw = wingBackCenter + upperPerp * 0.40f;
            Vector2 lw = wingBackCenter - upperPerp * 0.40f;
            Vector2 ui = b3 + upperPerp * 0.12f;
            Vector2 li = b3 - upperPerp * 0.12f;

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

        private static void AddArrowQuad(MeshBuilderBuffer buf, Vector3 center, Vector3 fwd, Vector3 right, float xMin, float xMax, float zMin, float zMax, float y)
        {
            Vector3 v0 = ArrowPt(center, fwd, right, xMin, zMin, y);
            Vector3 v1 = ArrowPt(center, fwd, right, xMin, zMax, y);
            Vector3 v2 = ArrowPt(center, fwd, right, xMax, zMax, y);
            Vector3 v3 = ArrowPt(center, fwd, right, xMax, zMin, y);
            buf.AddQuad(v0, v1, v2, v3, Vector2.zero, Vector2.up, Vector2.one, Vector2.right, Vector3.up);
        }

        private static void AddMiteredRibbon2D(MeshBuilderBuffer buf, Vector3 center, Vector3 fwd, Vector3 right, Vector2[] spine, float halfWidth, float y)
        {
            if (spine == null || spine.Length < 2) return;
            int count = spine.Length;
            Vector3[] leftPts = new Vector3[count];
            Vector3[] rightPts = new Vector3[count];

            for (int i = 0; i < count; i++)
            {
                Vector2 tIn = i > 0 ? (spine[i] - spine[i - 1]).normalized : (spine[1] - spine[0]).normalized;
                Vector2 tOut = i < count - 1 ? (spine[i + 1] - spine[i]).normalized : (spine[count - 1] - spine[count - 2]).normalized;
                Vector2 tAvg = (tIn + tOut);
                tAvg = tAvg.sqrMagnitude < 1e-6f ? tOut : tAvg.normalized;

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
            return new Vector3(center.x + right.x * xRight + fwd.x * zFwd, y, center.z + right.z * xRight + fwd.z * zFwd);
        }

        private static void DetermineLaneTurns(IntersectionNode node, LaneSegment lane, out bool hasStraight, out bool hasLeft, out bool hasRight)
        {
            hasStraight = false;
            hasLeft = false;
            hasRight = false;
            if (node == null || lane == null) return;

            for (int i = 0; i < lane.outgoingConnectors.Count; i++)
            {
                JunctionConnector c = lane.outgoingConnectors[i];
                if (c == null) continue;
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
            if (graph.corridors == null) return arms;

            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.trimmedCenterlinePoints == null || cor.trimmedCenterlinePoints.Length < 2) continue;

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

                if (!matches) continue;

                Vector3 right = new Vector3(outward.z, 0f, -outward.x);
                float halfW = cor.roadWidth * 0.5f;
                Vector3 toMouth = mouth - node.centerPosition;
                float angle = toMouth.sqrMagnitude > 0.01f
                    ? Mathf.Atan2(toMouth.z, toMouth.x)
                    : Mathf.Atan2(outward.z, outward.x);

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

        private static void BuildCentralRoundaboutIslandOnly(
            RoundaboutRing ring,
            MeshBuilderBuffer curbBuf,
            MeshBuilderBuffer grassBuf,
            MeshBuilderBuffer sidewalkBuf,
            MeshBuilderBuffer markWhiteBuf)
        {
            if (ring == null) return;
            Vector3 c = ring.centerPosition;
            float innerR = Mathf.Max(4.0f, ring.centerIslandRadius);
            float curbInner = Mathf.Max(2.0f, innerR - 0.7f);
            float plazaR = Mathf.Min(curbInner * 0.4f, 5.0f);
            const int segs = 48;

            AppendAnnulus(curbBuf, c, curbInner, innerR, CurbHeight + 0.01f, segs);
            AppendCylindricalWall(curbBuf, c, innerR, AsphaltY, CurbHeight + 0.01f, segs, outwardNormal: true);
            AppendAnnulus(grassBuf, c, plazaR - 0.05f, curbInner + 0.05f, 0.22f, segs);
            AppendAnnulus(sidewalkBuf, c, 0f, plazaR + 0.05f, 0.24f, 32);
            AppendAnnulus(markWhiteBuf, c, innerR + 0.16f, innerR + 0.30f, MarkingY, segs);
        }

        private static void BuildParksGeometry(RoadGraph graph, MeshBuilderBuffer grassBuf, float y)
        {
            if (graph == null || graph.parks == null) return;

            for (int i = 0; i < graph.parks.Count; i++)
            {
                ParkPolygonData park = graph.parks[i];
                if (park == null || park.points == null || park.points.Count < 3) continue;

                List<Vector2> poly = new List<Vector2>(park.points.Count);
                for (int p = 0; p < park.points.Count; p++)
                {
                    Vector2 pt = new Vector2(park.points[p].x, park.points[p].z);
                    if (poly.Count == 0 || (poly[poly.Count - 1] - pt).sqrMagnitude > 1.0f)
                    {
                        poly.Add(pt);
                    }
                }

                if (poly.Count >= 3 && (poly[0] - poly[poly.Count - 1]).sqrMagnitude < 1.0f)
                {
                    poly.RemoveAt(poly.Count - 1);
                }

                TriangulatePolygonXZ(poly, grassBuf, y);
            }
        }

        private static void TriangulatePolygonXZ(List<Vector2> pts, MeshBuilderBuffer buf, float y)
        {
            if (pts == null || pts.Count < 3) return;

            List<int> indices = new List<int>(pts.Count);
            float signedArea = 0f;
            for (int i = 0; i < pts.Count; i++)
            {
                Vector2 a = pts[i];
                Vector2 b = pts[(i + 1) % pts.Count];
                signedArea += a.x * b.y - b.x * a.y;
            }

            if (signedArea >= 0f)
            {
                for (int i = 0; i < pts.Count; i++) indices.Add(i);
            }
            else
            {
                for (int i = pts.Count - 1; i >= 0; i--) indices.Add(i);
            }

            int guard = 0;
            while (indices.Count > 2 && guard < pts.Count * pts.Count)
            {
                guard++;
                bool clipped = false;
                for (int i = 0; i < indices.Count; i++)
                {
                    int i0 = indices[(i - 1 + indices.Count) % indices.Count];
                    int i1 = indices[i];
                    int i2 = indices[(i + 1) % indices.Count];

                    Vector2 a = pts[i0];
                    Vector2 b = pts[i1];
                    Vector2 c = pts[i2];
                    float cross = (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);
                    if (cross <= 1e-4f) continue;

                    bool hasPointInside = false;
                    for (int k = 0; k < indices.Count; k++)
                    {
                        int ik = indices[k];
                        if (ik == i0 || ik == i1 || ik == i2) continue;
                        if (PointInTriangle2D(pts[ik], a, b, c))
                        {
                            hasPointInside = true;
                            break;
                        }
                    }

                    if (!hasPointInside)
                    {
                        buf.AddTriangle(
                            new Vector3(a.x, y, a.y),
                            new Vector3(c.x, y, c.y),
                            new Vector3(b.x, y, b.y),
                            Vector3.up);
                        indices.RemoveAt(i);
                        clipped = true;
                        break;
                    }
                }

                if (!clipped) break;
            }
        }

        private static bool PointInTriangle2D(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
        {
            float d1 = (p.x - b.x) * (a.y - b.y) - (a.x - b.x) * (p.y - b.y);
            float d2 = (p.x - c.x) * (b.y - c.y) - (b.x - c.x) * (p.y - c.y);
            float d3 = (p.x - a.x) * (c.y - a.y) - (c.x - a.x) * (p.y - a.y);
            bool hasNeg = (d1 < 0f) || (d2 < 0f) || (d3 < 0f);
            bool hasPos = (d1 > 0f) || (d2 > 0f) || (d3 > 0f);
            return !(hasNeg && hasPos);
        }

        private static bool IsPointInPolygonXZ(Vector2 pt, List<Vector3> polygon)
        {
            if (polygon == null || polygon.Count < 3) return false;
            bool inside = false;
            int n = polygon.Count;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = polygon[i].x, zi = polygon[i].z;
                float xj = polygon[j].x, zj = polygon[j].z;
                bool intersect = ((zi > pt.y) != (zj > pt.y)) &&
                                 (pt.x < (xj - xi) * (pt.y - zi) / ((zj - zi) + 1e-6f) + xi);
                if (intersect) inside = !inside;
            }
            return inside;
        }

        private static void PlaceRoundaboutIslandProps(RoadGraph graph, SmartCityAssetBundle assets, Transform propsRoot)
        {
            if (graph == null || graph.intersections == null) return;
            for (int n = 0; n < graph.intersections.Count; n++)
            {
                IntersectionNode rb = graph.intersections[n];
                if (rb == null || (rb.roundaboutRing == null && rb.intersectionType != IntersectionType.Roundabout)) continue;
                if (graph.topologyMode == CityTopologyMode.BengaluruCBD && rb.roundaboutRing == null) continue;

                Vector3 c = rb.roundaboutRing != null ? rb.roundaboutRing.centerPosition : rb.centerPosition;
                float innerR = rb.roundaboutRing != null ? rb.roundaboutRing.centerIslandRadius : CityTopologyBuilder.RoundaboutCenterIslandRadius;
                float treeRadius = Mathf.Clamp(innerR * 0.58f, 3.5f, 11.5f);
                float planterRadius = Mathf.Clamp(innerR * 0.43f, 2.5f, 8.5f);

                for (int i = 0; i < 4; i++)
                {
                    float ang = (i * 90f + 45f) * Mathf.Deg2Rad;
                    Vector3 treePos = new Vector3(c.x + treeRadius * Mathf.Cos(ang), 0.22f, c.z + treeRadius * Mathf.Sin(ang));
                    InstantiateProp(assets.treePrefab, propsRoot, $"{rb.nodeId}_Tree_{i}", treePos, Quaternion.Euler(0f, i * 73f, 0f), Vector3.one * 0.95f);

                    float pAng = (i * 90f) * Mathf.Deg2Rad;
                    Vector3 planterPos = new Vector3(c.x + planterRadius * Mathf.Cos(pAng), 0.22f, c.z + planterRadius * Mathf.Sin(pAng));
                    InstantiateProp(assets.planterPrefab, propsRoot, $"{rb.nodeId}_Planter_{i}", planterPos, Quaternion.Euler(0f, i * 90f, 0f), Vector3.one);
                }
            }
        }

        private static void PlaceStreetLightsAndSignsAndFurniture(RoadGraph graph, SmartCityAssetBundle assets, Transform propsRoot)
        {
            if (graph.corridors == null) return;
            int lightCounter = 0;
            int treeCounter = 0;
            int benchCounter = 0;

            bool isBengaluru = graph.topologyMode == CityTopologyMode.BengaluruCBD;
            bool isLht = graph.isLeftHandTraffic;
            float lightSpacing = isBengaluru ? 72.0f : 24.0f;

            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.trimmedCenterlinePoints == null || cor.trimmedCenterlinePoints.Length < 2) continue;

                float[] cumLens = new float[cor.trimmedCenterlinePoints.Length];
                Vector3[] tangents = new Vector3[cor.trimmedCenterlinePoints.Length];
                RoadSplineUtility.BuildArcLengthTableFromPolyline(cor.trimmedCenterlinePoints, cumLens, tangents);
                float totalLen = RoadSplineUtility.TotalLength(cumLens);
                if (totalLen < (isBengaluru ? 26.0f : 16.0f)) continue;

                float halfW = cor.roadWidth * 0.5f;
                float curbPropOffset = halfW + CurbWidth + 0.65f;
                float outerSidewalkOffset = halfW + CurbWidth + SidewalkWidth - 0.55f;

                int lightCount = Mathf.Max(1, Mathf.FloorToInt((totalLen - 14f) / lightSpacing));
                for (int i = 0; i < lightCount; i++)
                {
                    float dist = Mathf.Lerp(9.0f, totalLen - 9.0f, lightCount == 1 ? 0.5f : (float)i / (lightCount - 1));
                    RoadSplineUtility.SampleAtDistance(cor.trimmedCenterlinePoints, cumLens, dist, out Vector3 pos, out Vector3 tan, tangents);
                    tan = FlatNormalized(tan);
                    Vector3 right = new Vector3(tan.z, 0f, -tan.x);

                    bool rightSide = isLht ? ((i % 2 == 1) && !cor.isOneWay) : ((i % 2 == 0) || cor.isOneWay);
                    float sideSign = rightSide ? 1f : -1f;
                    Vector3 lightPos = pos + right * (sideSign * curbPropOffset);
                    lightPos.y = SidewalkHeight;

                    if (IsNearAnyIntersection(graph, lightPos, 4.0f)) continue;

                    Quaternion rot = Quaternion.LookRotation(rightSide ? tan : -tan, Vector3.up);
                    InstantiateProp(assets.streetLightPrefab, propsRoot, $"StreetLight_{lightCounter++:D3}", lightPos, rot, Vector3.one);

                    if (!isBengaluru)
                    {
                        if (i % 2 == 1 && totalLen > 32f)
                        {
                            Vector3 treePos = pos - right * (sideSign * outerSidewalkOffset);
                            treePos.y = SidewalkHeight;
                            if (!IsNearAnyIntersection(graph, treePos, 6.0f) && !IsInsideAnyRoadClearance(graph, treePos, 2.0f, cor.corridorId))
                            {
                                InstantiateProp(assets.treePrefab, propsRoot, $"SidewalkTree_{treeCounter++:D3}", treePos, Quaternion.Euler(0f, treeCounter * 47f, 0f), Vector3.one * 0.88f);
                            }
                        }
                        else if (i == 0 && totalLen > 35f)
                        {
                            Vector3 benchPos = pos - right * (sideSign * (halfW + CurbWidth + 1.45f));
                            benchPos.y = SidewalkHeight;
                            if (!IsNearAnyIntersection(graph, benchPos, 7.0f) && !IsInsideAnyRoadClearance(graph, benchPos, 2.0f, cor.corridorId))
                            {
                                Quaternion benchRot = Quaternion.LookRotation(rightSide ? -right : right, Vector3.up);
                                InstantiateProp(assets.streetBenchPrefab, propsRoot, $"Bench_{benchCounter++:D2}", benchPos, benchRot, Vector3.one);
                            }
                        }
                    }
                }

                if (cor.isOneWay && !cor.isRoundabout && totalLen >= (isBengaluru ? 38f : 18f))
                {
                    float[] signFracs = isBengaluru ? new[] { 0.30f } : new[] { 0.22f, 0.72f };
                    for (int s = 0; s < signFracs.Length; s++)
                    {
                        float d = totalLen * signFracs[s];
                        RoadSplineUtility.SampleAtDistance(cor.trimmedCenterlinePoints, cumLens, d, out Vector3 pos, out Vector3 tan, tangents);
                        tan = FlatNormalized(tan);
                        Vector3 right = new Vector3(tan.z, 0f, -tan.x);
                        float curbSide = isLht ? -1f : 1f;
                        Vector3 signPos = pos + right * (curbSide * (halfW + CurbWidth + 0.55f));
                        signPos.y = SidewalkHeight;
                        Quaternion signRot = Quaternion.LookRotation(-right, Vector3.up);
                        InstantiateProp(assets.roadSignOneWayPrefab, propsRoot, $"Sign_OneWay_{cor.corridorId}_{s}", signPos, signRot, Vector3.one);
                    }
                }
            }

            if (graph.intersections != null)
            {
                for (int n = 0; n < graph.intersections.Count; n++)
                {
                    IntersectionNode rbNode = graph.intersections[n];
                    if (rbNode == null || rbNode.incomingLanes == null ||
                        (rbNode.intersectionType != IntersectionType.Roundabout && rbNode.roundaboutRing == null)) continue;

                    for (int i = 0; i < rbNode.incomingLanes.Count; i++)
                    {
                        LaneSegment lane = rbNode.incomingLanes[i];
                        if (lane == null || lane.isRoundaboutArc || lane.TotalLength < 4f) continue;

                        Vector3 endPos = lane.EndPoint;
                        Vector3 endTan = FlatNormalized(lane.EndTangent);
                        Vector3 right = new Vector3(endTan.z, 0f, -endTan.x);
                        float curbSide = isLht ? -1f : 1f;
                        Vector3 signPos = endPos - endTan * 2.2f + right * (curbSide * (lane.laneWidth * 0.5f + CurbWidth + 0.55f));
                        signPos.y = SidewalkHeight;
                        Quaternion signRot = Quaternion.LookRotation(endTan, Vector3.up);
                        InstantiateProp(assets.roadSignYieldPrefab, propsRoot, $"Sign_Yield_{lane.laneId}", signPos, signRot, Vector3.one);
                    }
                }
            }

            if (isBengaluru && graph.parks != null && assets.treePrefab != null)
            {
                List<ClearanceSample> roadClear = BuildRoadClearanceSamples(graph);
                System.Random parkRng = new System.Random(2026);
                int parkTrees = 0;
                for (int p = 0; p < graph.parks.Count; p++)
                {
                    ParkPolygonData pk = graph.parks[p];
                    if (pk == null || pk.points == null || pk.points.Count < 3) continue;

                    float minX = float.MaxValue, maxX = float.MinValue, minZ = float.MaxValue, maxZ = float.MinValue;
                    for (int k = 0; k < pk.points.Count; k++)
                    {
                        minX = Mathf.Min(minX, pk.points[k].x);
                        maxX = Mathf.Max(maxX, pk.points[k].x);
                        minZ = Mathf.Min(minZ, pk.points[k].z);
                        maxZ = Mathf.Max(maxZ, pk.points[k].z);
                    }

                    for (int attempt = 0; attempt < 260 && parkTrees < 55; attempt++)
                    {
                        float rx = Mathf.Lerp(minX, maxX, (float)parkRng.NextDouble());
                        float rz = Mathf.Lerp(minZ, maxZ, (float)parkRng.NextDouble());
                        var pt = new Vector2(rx, rz);
                        if (!IsPointInPolygonXZ(pt, pk.points)) continue;

                        bool clear = true;
                        for (int rc = 0; rc < roadClear.Count; rc++)
                        {
                            if ((roadClear[rc].pos - pt).sqrMagnitude < (roadClear[rc].minClearRadius + 4f) * (roadClear[rc].minClearRadius + 4f))
                            {
                                clear = false;
                                break;
                            }
                        }
                        if (!clear) continue;

                        float scale = (float)(1.3 + parkRng.NextDouble() * 0.9);
                        InstantiateProp(assets.treePrefab, propsRoot, $"ParkTree_{parkTrees++:D2}", new Vector3(rx, 0f, rz), Quaternion.Euler(0f, parkTrees * 41f, 0f), Vector3.one * scale);
                    }
                }
            }
        }

        private static void PlaceUrbanBuildings(RoadGraph graph, SmartCityAssetBundle assets, Transform buildingsRoot)
        {
            List<ClearanceSample> roadClearances = BuildRoadClearanceSamples(graph);
            List<BuildingFootprint> placed = new List<BuildingFootprint>(64);
            System.Random rng = new System.Random(1337);

            List<Vector2> candidateCenters = new List<Vector2>(256);
            for (float x = -132f; x <= 132f; x += 14f)
            {
                for (float z = -80f; z <= 88f; z += 14f)
                {
                    float jx = x + (float)(rng.NextDouble() * 4.0 - 2.0);
                    float jz = z + (float)(rng.NextDouble() * 4.0 - 2.0);
                    candidateCenters.Add(new Vector2(jx, jz));
                }
            }

            int buildingIndex = 0;
            for (int i = 0; i < candidateCenters.Count; i++)
            {
                Vector2 center = candidateCenters[i];
                float halfW = (float)(4.2 + rng.NextDouble() * 4.6);
                float halfD = (float)(4.2 + rng.NextDouble() * 4.6);

                if (!CanPlaceBuilding(center, halfW, halfD, graph, roadClearances, placed)) continue;

                float height = (float)(9.0 + rng.NextDouble() * 24.0);
                int matIdx = rng.Next(assets.buildingFacades.Length);
                bool hasUpper = height > 19.0f && rng.NextDouble() > 0.40;

                BuildingFootprint fp = new BuildingFootprint
                {
                    center = center,
                    halfSize = new Vector2(halfW, halfD),
                    height = height,
                    matIndex = matIdx,
                    hasUpperTier = hasUpper
                };
                placed.Add(fp);

                CreateBuildingGameObject($"Building_{buildingIndex++:D3}", buildingsRoot, fp, assets);
            }
        }

        private static List<ClearanceSample> BuildRoadClearanceSamples(RoadGraph graph)
        {
            List<ClearanceSample> samples = new List<ClearanceSample>(1024);
            bool isBengaluru = graph.topologyMode == CityTopologyMode.BengaluruCBD;
            int perCorridorSamples = isBengaluru ? 18 : 64;

            if (graph.corridors != null)
            {
                for (int c = 0; c < graph.corridors.Count; c++)
                {
                    CorridorSegmentData cor = graph.corridors[c];
                    if (cor == null || cor.controlPoints == null || cor.controlPoints.Length < 2) continue;

                    float clearR = cor.roadWidth * 0.5f + CurbWidth + SidewalkWidth + 1.5f;
                    for (int s = 0; s < perCorridorSamples; s++)
                    {
                        float t = (float)s / (perCorridorSamples - 1);
                        Vector3 p;
                        if (isBengaluru)
                        {
                            float scaled = Mathf.Clamp01(t) * (cor.controlPoints.Length - 1);
                            int idx = Mathf.Min(cor.controlPoints.Length - 2, Mathf.FloorToInt(scaled));
                            p = Vector3.Lerp(cor.controlPoints[idx], cor.controlPoints[idx + 1], scaled - idx);
                        }
                        else
                        {
                            p = RoadSplineUtility.EvaluatePosition(cor.controlPoints, t);
                        }
                        samples.Add(new ClearanceSample { pos = new Vector2(p.x, p.z), minClearRadius = clearR });
                    }
                }
            }

            if (graph.intersections != null)
            {
                for (int i = 0; i < graph.intersections.Count; i++)
                {
                    IntersectionNode node = graph.intersections[i];
                    if (node == null) continue;

                    float clearR = node.intersectionType == IntersectionType.Roundabout
                        ? 19.75f + 1.5f
                        : node.clearanceRadius + 4.5f;

                    samples.Add(new ClearanceSample { pos = new Vector2(node.centerPosition.x, node.centerPosition.z), minClearRadius = clearR });
                }
            }

            if (graph.gates != null)
            {
                for (int i = 0; i < graph.gates.Count; i++)
                {
                    BoundaryGate gate = graph.gates[i];
                    if (gate == null) continue;
                    samples.Add(new ClearanceSample { pos = new Vector2(gate.centerPosition.x, gate.centerPosition.z), minClearRadius = 11.0f });
                }
            }

            return samples;
        }

        private static bool CanPlaceBuilding(Vector2 center, float halfW, float halfD, RoadGraph graph, List<ClearanceSample> roadClearances, List<BuildingFootprint> placed)
        {
            if (center.x - halfW < -136f || center.x + halfW > 136f || center.y - halfD < -82f || center.y + halfD > 92f)
                return false;

            for (int i = 0; i < roadClearances.Count; i++)
            {
                ClearanceSample s = roadClearances[i];
                float dx = Mathf.Max(0f, Mathf.Abs(s.pos.x - center.x) - halfW);
                float dz = Mathf.Max(0f, Mathf.Abs(s.pos.y - center.y) - halfD);
                if (dx * dx + dz * dz < s.minClearRadius * s.minClearRadius) return false;
            }

            const float buildingMargin = 2.6f;
            for (int i = 0; i < placed.Count; i++)
            {
                BuildingFootprint b = placed[i];
                if (Mathf.Abs(b.center.x - center.x) < (b.halfSize.x + halfW + buildingMargin) &&
                    Mathf.Abs(b.center.y - center.y) < (b.halfSize.y + halfD + buildingMargin))
                    return false;
            }

            return true;
        }

        private static void CreateBuildingGameObject(string objName, Transform parent, BuildingFootprint fp, SmartCityAssetBundle assets)
        {
            GameObject root = new GameObject(objName);
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(fp.center.x, GroundY, fp.center.y);

            float fullW = fp.halfSize.x * 2f;
            float fullD = fp.halfSize.y * 2f;
            float baseHeight = fp.hasUpperTier ? fp.height * 0.72f : fp.height;
            Material facadeMat = assets.buildingFacades[fp.matIndex % assets.buildingFacades.Length];

            CreateVisualPrimitive("MainMass", PrimitiveType.Cube, root.transform, new Vector3(0f, baseHeight * 0.5f, 0f), new Vector3(fullW, baseHeight, fullD), facadeMat);

            int bandCount = Mathf.Clamp(Mathf.FloorToInt((baseHeight - 3f) / 4.2f), 1, 5);
            for (int b = 0; b < bandCount; b++)
            {
                float bandY = 3.2f + b * 4.0f;
                if (bandY + 1.2f < baseHeight)
                {
                    CreateVisualPrimitive($"WindowBand_{b}", PrimitiveType.Cube, root.transform, new Vector3(0f, bandY, 0f), new Vector3(fullW + 0.08f, 1.05f, fullD + 0.08f), assets.buildingWindow, false);
                }
            }

            CreateVisualPrimitive("RoofTrim", PrimitiveType.Cube, root.transform, new Vector3(0f, baseHeight + 0.20f, 0f), new Vector3(fullW + 0.25f, 0.40f, fullD + 0.25f), assets.buildingTrim);

            if (fp.hasUpperTier)
            {
                float upperH = fp.height - baseHeight;
                float upperW = fullW * 0.68f;
                float upperD = fullD * 0.68f;

                CreateVisualPrimitive("UpperTier", PrimitiveType.Cube, root.transform, new Vector3(0f, baseHeight + upperH * 0.5f, 0f), new Vector3(upperW, upperH, upperD), facadeMat);
                CreateVisualPrimitive("PenthouseCap", PrimitiveType.Cube, root.transform, new Vector3(0f, fp.height + 0.25f, 0f), new Vector3(upperW * 0.65f, 0.50f, upperD * 0.65f), assets.buildingTrim);
            }
        }

        private static GameObject CreateVisualPrimitive(string name, PrimitiveType type, Transform parent, Vector3 localPos, Vector3 localScale, Material mat, bool castShadows = true)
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

        private static void InstantiateProp(GameObject prefab, Transform parent, string instanceName, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            if (prefab == null) return;
            GameObject go = PrefabUtility.InstantiatePrefab(prefab, parent) as GameObject;
            if (go == null) go = UnityEngine.Object.Instantiate(prefab, parent);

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
            float uvScale)
        {
            if (pts == null || pts.Length < 2) return;

            float accDist = 0f;
            for (int i = 0; i < pts.Length - 1; i++)
            {
                Vector3 p0 = pts[i];
                Vector3 p1 = pts[i + 1];
                float segLen = Vector3.Distance(p0, p1);
                if (segLen < 1e-4f) continue;

                Vector3 r0 = GetMiterRightVector(pts, i);
                Vector3 r1 = GetMiterRightVector(pts, i + 1);

                Vector3 a0 = p0 + r0 * leftRightOffsetMin;
                Vector3 b0 = p0 + r0 * leftRightOffsetMax;
                Vector3 a1 = p1 + r1 * leftRightOffsetMin;
                Vector3 b1 = p1 + r1 * leftRightOffsetMax;
                a0.y = y; b0.y = y; a1.y = y; b1.y = y;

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

        private static Vector3 GetMiterRightVector(Vector3[] pts, int index)
        {
            Vector3 tan = GetPointTangent(pts, index);
            Vector3 miterRight = new Vector3(tan.z, 0f, -tan.x);

            if (index > 0 && index < pts.Length - 1)
            {
                Vector3 segOut = FlatNormalized(pts[index + 1] - pts[index]);
                Vector3 segRight = new Vector3(segOut.z, 0f, -segOut.x);
                float cosHalf = Mathf.Max(0.72f, Vector3.Dot(miterRight, segRight));
                float scale = Mathf.Clamp(1f / cosHalf, 1f, 1.35f);
                return miterRight * scale;
            }

            return miterRight;
        }

        private static void AppendCurbAndSidewalkStrip(MeshBuilderBuffer curbBuf, MeshBuilderBuffer sidewalkBuf, Vector3[] centerPts, float halfRoadWidth, bool rightSide)
        {
            float sign = rightSide ? 1f : -1f;
            Vector3[] edgePts = new Vector3[centerPts.Length];
            for (int i = 0; i < centerPts.Length; i++)
            {
                Vector3 right = GetMiterRightVector(centerPts, i);
                edgePts[i] = centerPts[i] + right * (sign * halfRoadWidth);
            }

            AppendCurbAndSidewalkStripFromEdge(curbBuf, sidewalkBuf, edgePts, outwardIsRight: rightSide);
        }

        private static void AppendCurbAndSidewalkStripFromEdge(MeshBuilderBuffer curbBuf, MeshBuilderBuffer sidewalkBuf, Vector3[] roadEdgePts, bool outwardIsRight)
        {
            if (roadEdgePts == null || roadEdgePts.Length < 2) return;

            float dirSign = outwardIsRight ? 1f : -1f;
            float accDist = 0f;

            for (int i = 0; i < roadEdgePts.Length - 1; i++)
            {
                Vector3 p0 = roadEdgePts[i];
                Vector3 p1 = roadEdgePts[i + 1];
                float segLen = Vector3.Distance(p0, p1);
                if (segLen < 1e-4f) continue;

                Vector3 t0 = GetPointTangent(roadEdgePts, i);
                Vector3 t1 = GetPointTangent(roadEdgePts, i + 1);
                Vector3 out0 = new Vector3(t0.z, 0f, -t0.x) * dirSign;
                Vector3 out1 = new Vector3(t1.z, 0f, -t1.x) * dirSign;

                Vector3 cb0 = new Vector3(p0.x, AsphaltY, p0.z);
                Vector3 cb1 = new Vector3(p1.x, AsphaltY, p1.z);
                Vector3 ct0 = new Vector3(p0.x, CurbHeight, p0.z);
                Vector3 ct1 = new Vector3(p1.x, CurbHeight, p1.z);
                Vector3 wallNormal = (-out0 - out1).normalized;
                curbBuf.AddQuad(cb0, ct0, ct1, cb1,
                    new Vector2(0f, accDist), new Vector2(0.15f, accDist), new Vector2(0.15f, accDist + segLen), new Vector2(0f, accDist + segLen),
                    wallNormal);

                Vector3 co0 = new Vector3(p0.x + out0.x * CurbWidth, CurbHeight, p0.z + out0.z * CurbWidth);
                Vector3 co1 = new Vector3(p1.x + out1.x * CurbWidth, CurbHeight, p1.z + out1.z * CurbWidth);
                curbBuf.AddQuad(ct0, co0, co1, ct1,
                    new Vector2(0f, accDist), new Vector2(0.25f, accDist), new Vector2(0.25f, accDist + segLen), new Vector2(0f, accDist + segLen),
                    Vector3.up);

                Vector3 si0 = new Vector3(co0.x, SidewalkHeight, co0.z);
                Vector3 si1 = new Vector3(co1.x, SidewalkHeight, co1.z);
                Vector3 so0 = new Vector3(p0.x + out0.x * (CurbWidth + SidewalkWidth), SidewalkHeight, p0.z + out0.z * (CurbWidth + SidewalkWidth));
                Vector3 so1 = new Vector3(p1.x + out1.x * (CurbWidth + SidewalkWidth), SidewalkHeight, p1.z + out1.z * (CurbWidth + SidewalkWidth));
                float v0 = accDist * 0.5f;
                float v1 = (accDist + segLen) * 0.5f;
                sidewalkBuf.AddQuad(si0, so0, so1, si1,
                    new Vector2(0f, v0), new Vector2(1f, v0), new Vector2(1f, v1), new Vector2(0f, v1),
                    Vector3.up);

                Vector3 sb0 = new Vector3(so0.x, GroundY, so0.z);
                Vector3 sb1 = new Vector3(so1.x, GroundY, so1.z);
                sidewalkBuf.AddQuad(so0, sb0, sb1, so1,
                    new Vector2(0f, v0), new Vector2(0.1f, v0), new Vector2(0.1f, v1), new Vector2(0f, v1),
                    (out0 + out1).normalized);

                accDist += segLen;
            }
        }

        private static void AppendDashedLine(MeshBuilderBuffer buf, Vector3[] pts, float lateralOffset, float width, float dashLen, float gapLen, float y)
        {
            if (pts == null || pts.Length < 2) return;
            float[] cumLens = new float[pts.Length];
            Vector3[] tans = new Vector3[pts.Length];
            RoadSplineUtility.BuildArcLengthTableFromPolyline(pts, cumLens, tans);
            float total = RoadSplineUtility.TotalLength(cumLens);
            if (total < dashLen) return;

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

        private static void AppendAnnulus(MeshBuilderBuffer buf, Vector3 center, float rInner, float rOuter, float y, int segments)
        {
            AppendAnnulusArc(buf, center, rInner, rOuter, 0f, Mathf.PI * 2f, y, segments);
        }

        private static void AppendAnnulusArc(MeshBuilderBuffer buf, Vector3 center, float rInner, float rOuter, float startAng, float endAng, float y, int segments)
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

        private static void AppendCylindricalWall(MeshBuilderBuffer buf, Vector3 center, float radius, float yBottom, float yTop, int segments, bool outwardNormal)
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

        private static void AddCenteredOrientedQuad(MeshBuilderBuffer buf, Vector3 center, Vector3 fwd, Vector3 right, float width, float length, float y)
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
            if (pts.Length < 2) return Vector3.forward;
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
                Vector3 dIn = FlatNormalized(pts[index] - pts[index - 1]);
                Vector3 dOut = FlatNormalized(pts[index + 1] - pts[index]);
                dir = dIn + dOut;
                if (dir.sqrMagnitude < 1e-6f) dir = dOut;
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
            if (Mathf.Abs(det) < 0.08f) return (p1 + p2) * 0.5f;
            Vector3 rhs = p2 - p1;
            float t = (rhs.x * (-d2.z) - rhs.z * (-d2.x)) / det;
            return p1 + d1 * t;
        }

        private static bool IsNearAnyIntersection(RoadGraph graph, Vector3 pos, float extraMargin)
        {
            if (graph.intersections == null) return false;
            for (int i = 0; i < graph.intersections.Count; i++)
            {
                IntersectionNode node = graph.intersections[i];
                if (node == null) continue;
                float dx = pos.x - node.centerPosition.x;
                float dz = pos.z - node.centerPosition.z;
                float r = node.clearanceRadius + extraMargin;
                if (dx * dx + dz * dz < r * r) return true;
            }
            return false;
        }

        private static bool IsInsideAnyRoadClearance(RoadGraph graph, Vector3 pos, float extraPadding, string ignoreCorridorId)
        {
            if (graph.corridors == null) return false;
            for (int c = 0; c < graph.corridors.Count; c++)
            {
                CorridorSegmentData cor = graph.corridors[c];
                if (cor == null || cor.corridorId == ignoreCorridorId || cor.trimmedCenterlinePoints == null) continue;
                float r = cor.roadWidth * 0.5f + extraPadding;
                for (int i = 0; i < cor.trimmedCenterlinePoints.Length; i++)
                {
                    Vector3 p = cor.trimmedCenterlinePoints[i];
                    float dx = pos.x - p.x;
                    float dz = pos.z - p.z;
                    if (dx * dx + dz * dz < r * r) return true;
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
            if (meshes == null || meshes.Count == 0 || string.IsNullOrEmpty(assetPath)) return;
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

        private static void CreateMeshObject(string objName, Transform parent, Mesh mesh, Material material, bool castShadows)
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
