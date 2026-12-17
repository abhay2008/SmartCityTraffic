using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using SmartCityTraffic.TrafficAI;

namespace SmartCityTraffic.Editor
{
    public sealed class SmartCityAssetBundle
    {
        public Material ground;
        public Material asphalt;
        public Material markWhite;
        public Material markYellow;
        public Material sidewalk;
        public Material curb;
        public Material grass;
        public Material[] buildingFacades;
        public Material buildingTrim;
        public Material buildingWindow;
        public Material vehicleBody;
        public Material vehicleGlass;
        public Material vehicleWheel;
        public Material vehicleEmissive;
        public Material signalPole;
        public Material signalLens;
        public Material stopLineBar;
        public Material foliage;
        public Material foliageLight;
        public Material foliageDark;
        public Material trunk;
        public Material streetFurniture;
        public Material lightLamp;
        public Material signOneWay;
        public Material signYield;
        public Material[] shopAwnings;
        public Material shopGlass;
        public Material parkingAsphalt;
        public Material parkTurf;
        public Material courtSurface;
        public Material waterSurface;
        public Material[] parkedCarColors;
        public Material pedestrianSkin;
        public Material pedestrianPants;
        public Material pedestrianShirt;
        public Material pedestrianFaceHappy;
        public Material pedestrianFaceNeutral;
        public Material pedestrianFaceAngry;
        public Material buildingFootpath;

        public GameObject compactCarPrefab;
        public GameObject sedanPrefab;
        public GameObject vanBusPrefab;
        public GameObject signalGantryPrefab;
        public GameObject streetLightPrefab;
        public GameObject roadSignOneWayPrefab;
        public GameObject roadSignYieldPrefab;
        public GameObject treePrefab;
        public GameObject bushPrefab;
        public GameObject streetBenchPrefab;
        public GameObject planterPrefab;
        public GameObject pedestrianPrefab;
        public GameObject pedestrianSignalPostPrefab;
    }

    public static class MaterialAndPrefabFactory
    {
        public const string RootAssetFolder = "Assets/SmartCityTraffic";
        public const string MaterialsFolder = RootAssetFolder + "/Materials";
        public const string PrefabsFolder = RootAssetFolder + "/Prefabs";
        public const string ScenesFolder = RootAssetFolder + "/Scenes";

        private static readonly int EmissionColorProp = Shader.PropertyToID("_EmissionColor");
        private static readonly int GlossinessProp = Shader.PropertyToID("_Glossiness");
        private static readonly int MetallicProp = Shader.PropertyToID("_Metallic");

        public static void EnsureRequiredFolders()
        {
            EnsureFolder("Assets", "SmartCityTraffic");
            EnsureFolder(RootAssetFolder, "Materials");
            EnsureFolder(RootAssetFolder, "Prefabs");
            EnsureFolder(RootAssetFolder, "Scenes");
        }

        public static SmartCityAssetBundle EnsureAllAssets()
        {
            EnsureRequiredFolders();

            Shader standardShader = Shader.Find("Standard");
            Shader unlitShader = Shader.Find("Unlit/Color");
            if (standardShader == null)
            {
                standardShader = Shader.Find("Diffuse");
            }
            if (unlitShader == null)
            {
                unlitShader = standardShader;
            }

            Texture2D sidewalkTex = CreateOrUpdateSidewalkTexture(MaterialsFolder + "/Tex_SidewalkPaver.asset");
            Texture2D buildingPathTex = CreateOrUpdateBuildingFootpathTexture(MaterialsFolder + "/Tex_BuildingFootpath.asset");
            Texture2D barkTex = CreateOrUpdateBarkTexture(MaterialsFolder + "/Tex_Bark.asset");
            Texture2D foliageTex = CreateOrUpdateFoliageTexture(MaterialsFolder + "/Tex_Foliage.asset");
            Texture2D oneWayTex = CreateOrUpdateOneWaySignTexture(MaterialsFolder + "/Tex_Sign_OneWay.asset");
            Texture2D yieldTex = CreateOrUpdateYieldSignTexture(MaterialsFolder + "/Tex_Sign_Yield.asset");
            Texture2D pedFaceHappyTex = CreateOrUpdatePedestrianFaceTexture(MaterialsFolder + "/Tex_PedFace_Happy.asset", 0);
            Texture2D pedFaceNeutralTex = CreateOrUpdatePedestrianFaceTexture(MaterialsFolder + "/Tex_PedFace_Neutral.asset", 1);
            Texture2D pedFaceAngryTex = CreateOrUpdatePedestrianFaceTexture(MaterialsFolder + "/Tex_PedFace_Angry.asset", 2);

            SmartCityAssetBundle bundle = new SmartCityAssetBundle
            {
                ground = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Ground.mat", standardShader, Hex("#4C6B4E"), 0.05f, 0.0f),
                asphalt = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Asphalt.mat", standardShader, Hex("#24282E"), 0.15f, 0.0f),
                markWhite = CreateOrUpdateUnlitMaterial(MaterialsFolder + "/Mat_Mark_White.mat", unlitShader, Hex("#F2F4F7")),
                markYellow = CreateOrUpdateUnlitMaterial(MaterialsFolder + "/Mat_Mark_Yellow.mat", unlitShader, Hex("#F5B727")),
                sidewalk = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Sidewalk.mat", standardShader, Hex("#7C8288"), 0.12f, 0.0f, sidewalkTex),
                curb = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Curb.mat", standardShader, Hex("#9AA0A6"), 0.18f, 0.0f),
                grass = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Grass.mat", standardShader, Hex("#417A48"), 0.08f, 0.0f),
                buildingFacades = new[]
                {
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_A.mat", standardShader, Hex("#5F6975"), 0.22f, 0.05f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_B.mat", standardShader, Hex("#767168"), 0.18f, 0.02f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_C.mat", standardShader, Hex("#4B5B6B"), 0.28f, 0.08f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_D.mat", standardShader, Hex("#7D6B5D"), 0.18f, 0.02f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_E.mat", standardShader, Hex("#8A7E72"), 0.16f, 0.02f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_F.mat", standardShader, Hex("#596E78"), 0.24f, 0.06f)
                },
                buildingTrim = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_Trim.mat", standardShader, Hex("#333942"), 0.32f, 0.15f),
                buildingWindow = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_Building_Window.mat", standardShader, Hex("#263A4E"), 0.78f, 0.35f, Hex("#16283B")),
                vehicleBody = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Vehicle_Body.mat", standardShader, Color.white, 0.58f, 0.16f),
                vehicleGlass = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Vehicle_Glass.mat", standardShader, Hex("#1C2530"), 0.85f, 0.25f),
                vehicleWheel = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Vehicle_Wheel.mat", standardShader, Hex("#191C21"), 0.22f, 0.05f),
                vehicleEmissive = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_Vehicle_Emissive.mat", standardShader, Color.white, 0.60f, 0.10f, Color.black),
                signalPole = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Signal_Pole.mat", standardShader, Hex("#2C3138"), 0.42f, 0.52f),
                signalLens = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_Signal_Lens.mat", standardShader, Color.white, 0.75f, 0.10f, Color.black),
                stopLineBar = CreateOrUpdateUnlitMaterial(MaterialsFolder + "/Mat_StopLineBar.mat", unlitShader, Hex("#F5B727")),
                foliage = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Foliage.mat", standardShader, Hex("#377340"), 0.10f, 0.0f, foliageTex),
                foliageLight = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Foliage_Light.mat", standardShader, Hex("#4C8B4E"), 0.10f, 0.0f, foliageTex),
                foliageDark = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Foliage_Dark.mat", standardShader, Hex("#265830"), 0.08f, 0.0f, foliageTex),
                trunk = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Trunk.mat", standardShader, Hex("#5C4432"), 0.08f, 0.0f, barkTex),
                streetFurniture = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_StreetFurniture.mat", standardShader, Hex("#4C545E"), 0.36f, 0.35f),
                lightLamp = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_LightLamp.mat", standardShader, Hex("#FFF5D4"), 0.65f, 0.0f, Hex("#FFE49C") * 1.35f),
                signOneWay = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Sign_OneWay.mat", standardShader, Color.white, 0.25f, 0.05f, oneWayTex),
                signYield = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Sign_Yield.mat", standardShader, Color.white, 0.25f, 0.05f, yieldTex),
                shopAwnings = new[]
                {
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Awning_Crimson.mat", standardShader, Hex("#B83B3B"), 0.20f, 0.0f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Awning_Teal.mat", standardShader, Hex("#287D7B"), 0.20f, 0.0f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Awning_Ochre.mat", standardShader, Hex("#C98A2C"), 0.20f, 0.0f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Awning_Cobalt.mat", standardShader, Hex("#325A8A"), 0.20f, 0.0f)
                },
                shopGlass = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_Shop_Glass.mat", standardShader, Hex("#D6B984"), 0.80f, 0.10f, Hex("#7A5E2B") * 0.55f),
                parkingAsphalt = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Parking_Asphalt.mat", standardShader, Hex("#1D2126"), 0.14f, 0.0f),
                parkTurf = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Park_Turf.mat", standardShader, Hex("#4A8C4E"), 0.06f, 0.0f),
                courtSurface = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Court_Surface.mat", standardShader, Hex("#B35C3E"), 0.18f, 0.0f),
                waterSurface = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_Water_Surface.mat", standardShader, Hex("#3B8EA5"), 0.90f, 0.15f, Hex("#1B4E63") * 0.45f),
                parkedCarColors = new[]
                {
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_ParkedCar_Silver.mat", standardShader, Hex("#C4CCD4"), 0.65f, 0.28f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_ParkedCar_Navy.mat", standardShader, Hex("#2E4A70"), 0.62f, 0.22f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_ParkedCar_Red.mat", standardShader, Hex("#B03636"), 0.62f, 0.20f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_ParkedCar_White.mat", standardShader, Hex("#E8ECF0"), 0.58f, 0.12f),
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_ParkedCar_Teal.mat", standardShader, Hex("#387878"), 0.62f, 0.20f)
                },
                pedestrianSkin = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Pedestrian_Skin.mat", standardShader, Hex("#E0B490"), 0.15f, 0.0f),
                pedestrianPants = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Pedestrian_Pants.mat", standardShader, Hex("#2E3642"), 0.12f, 0.0f),
                pedestrianShirt = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Pedestrian_Shirt.mat", standardShader, Color.white, 0.18f, 0.0f),
                pedestrianFaceHappy = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_PedFace_Happy.mat", standardShader, Color.white, 0.15f, 0.0f, pedFaceHappyTex),
                pedestrianFaceNeutral = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_PedFace_Neutral.mat", standardShader, Color.white, 0.15f, 0.0f, pedFaceNeutralTex),
                pedestrianFaceAngry = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_PedFace_Angry.mat", standardShader, Color.white, 0.15f, 0.0f, pedFaceAngryTex),
                buildingFootpath = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_Footpath.mat", standardShader, Hex("#7B6E5D"), 0.06f, 0.0f, buildingPathTex)
            };

            bundle.compactCarPrefab = BuildVehiclePrefab(PrefabsFolder + "/CompactCar.prefab", VehicleArchetype.CompactCar, 3.8f, 1.75f, 1.45f, bundle);
            bundle.sedanPrefab = BuildVehiclePrefab(PrefabsFolder + "/Sedan.prefab", VehicleArchetype.Sedan, 4.5f, 1.85f, 1.50f, bundle);
            bundle.vanBusPrefab = BuildVehiclePrefab(PrefabsFolder + "/VanBus.prefab", VehicleArchetype.VanBus, 6.2f, 2.15f, 2.45f, bundle);
            bundle.signalGantryPrefab = BuildSignalGantryPrefab(PrefabsFolder + "/SignalGantry.prefab", bundle);
            bundle.streetLightPrefab = BuildStreetLightPrefab(PrefabsFolder + "/StreetLight.prefab", bundle);
            bundle.roadSignOneWayPrefab = BuildOneWaySignPrefab(PrefabsFolder + "/RoadSign_OneWay.prefab", bundle);
            bundle.roadSignYieldPrefab = BuildYieldSignPrefab(PrefabsFolder + "/RoadSign_Yield.prefab", bundle);
            bundle.treePrefab = BuildTreePrefab(PrefabsFolder + "/Tree.prefab", bundle);
            bundle.bushPrefab = BuildBushPrefab(PrefabsFolder + "/Bush.prefab", bundle);
            bundle.streetBenchPrefab = BuildBenchPrefab(PrefabsFolder + "/StreetBench.prefab", bundle);
            bundle.planterPrefab = BuildPlanterPrefab(PrefabsFolder + "/Planter.prefab", bundle);
            bundle.pedestrianPrefab = BuildPedestrianPrefab(PrefabsFolder + "/Pedestrian.prefab", bundle);
            bundle.pedestrianSignalPostPrefab = BuildPedestrianSignalPostPrefab(PrefabsFolder + "/PedestrianSignalPost.prefab", bundle);

            AssetDatabase.SaveAssets();
            return bundle;
        }

        private static void EnsureFolder(string parent, string childName)
        {
            string fullPath = parent + "/" + childName;
            if (!AssetDatabase.IsValidFolder(fullPath))
            {
                AssetDatabase.CreateFolder(parent, childName);
            }
        }

        private static Color Hex(string html)
        {
            if (ColorUtility.TryParseHtmlString(html, out Color c))
            {
                return c;
            }
            return Color.magenta;
        }

        private static Texture2D CreateOrUpdateSidewalkTexture(string assetPath)
        {
            const int size = 128;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            bool isNew = tex == null;
            if (isNew)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
                {
                    name = "Tex_SidewalkPaver"
                };
            }
            else if (tex.width != size || tex.height != size)
            {
                tex.Reinitialize(size, size);
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.anisoLevel = 4;

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    bool grout = (x % 32) < 2 || (y % 32) < 2;
                    int tileX = x / 32;
                    int tileY = y / 32;
                    int hash = ((tileX * 73856093) ^ (tileY * 19349663) ^ (x * 83492791) ^ (y * 297121507)) & 255;
                    int tileBias = (((tileX * 37 + tileY * 17) & 7) - 3) * 2;
                    byte v = grout
                        ? (byte)158
                        : (byte)Mathf.Clamp(212 + tileBias + ((hash & 15) - 7), 180, 238);
                    pixels[y * size + x] = new Color32(v, v, (byte)Mathf.Clamp(v + 3, 0, 255), 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);

            if (isNew)
            {
                AssetDatabase.CreateAsset(tex, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(tex);
            }

            return tex;
        }

        private static Texture2D CreateOrUpdateBuildingFootpathTexture(string assetPath)
        {
            const int size = 128;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            bool isNew = tex == null;
            if (isNew)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
                {
                    name = "Tex_BuildingFootpath"
                };
            }
            else if (tex.width != size || tex.height != size)
            {
                tex.Reinitialize(size, size);
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.anisoLevel = 4;

            // Subtle natural dark/light-brown packed earth & stone grain (blends softly with grass)
            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int hash = ((x * 73856093) ^ (y * 19349663) ^ ((x >> 2) * 83492791) ^ ((y >> 2) * 297121507)) & 255;
                    int fine = ((x * 29 + y * 53) ^ (hash >> 1)) & 15;
                    int delta = ((hash & 31) - 16) / 2 + (fine - 8) / 2;
                    byte r = (byte)Mathf.Clamp(186 + delta, 152, 212);
                    byte g = (byte)Mathf.Clamp(168 + delta, 136, 196);
                    byte b = (byte)Mathf.Clamp(144 + delta, 114, 172);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);

            if (isNew)
            {
                AssetDatabase.CreateAsset(tex, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(tex);
            }

            return tex;
        }

        private static Texture2D CreateOrUpdateBarkTexture(string assetPath)
        {
            const int size = 64;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            bool isNew = tex == null;
            if (isNew)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Tex_Bark" };
            }
            else if (tex.width != size || tex.height != size)
            {
                tex.Reinitialize(size, size);
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int ridge = ((x * 5 + (y >> 2)) % 9) < 2 ? -18 : 8;
                    int noise = (((x * 374761393) ^ (y * 668265263)) & 31) - 16;
                    byte v = (byte)Mathf.Clamp(212 + ridge + (noise / 2), 160, 245);
                    pixels[y * size + x] = new Color32(v, (byte)Mathf.Clamp(v - 6, 0, 255), (byte)Mathf.Clamp(v - 14, 0, 255), 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            if (isNew) AssetDatabase.CreateAsset(tex, assetPath);
            else EditorUtility.SetDirty(tex);
            return tex;
        }

        private static Texture2D CreateOrUpdateFoliageTexture(string assetPath)
        {
            const int size = 64;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            bool isNew = tex == null;
            if (isNew)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { name = "Tex_Foliage" };
            }
            else if (tex.width != size || tex.height != size)
            {
                tex.Reinitialize(size, size);
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Repeat;

            Color32[] pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    int cx = x >> 2;
                    int cy = y >> 2;
                    int cluster = (((cx * 73856093) ^ (cy * 19349663)) & 31) - 16;
                    int fine = (((x * 83492791) ^ (y * 297121507)) & 15) - 8;
                    int delta = cluster + fine;
                    byte r = (byte)Mathf.Clamp(216 + delta, 175, 252);
                    byte g = (byte)Mathf.Clamp(228 + delta, 185, 255);
                    byte b = (byte)Mathf.Clamp(210 + delta, 168, 248);
                    pixels[y * size + x] = new Color32(r, g, b, 255);
                }
            }

            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            if (isNew) AssetDatabase.CreateAsset(tex, assetPath);
            else EditorUtility.SetDirty(tex);
            return tex;
        }

        private static void DrawBitmapText(
            Color32[] pixels,
            int texW,
            int texH,
            string text,
            int centerX,
            int centerY,
            int scale,
            Color32 color)
        {
            if (string.IsNullOrEmpty(text) || scale <= 0)
            {
                return;
            }

            int charW = 5 * scale;
            int charH = 7 * scale;
            int spacing = scale;
            int totalW = text.Length * charW + (text.Length - 1) * spacing;
            int startX = centerX - totalW / 2;
            int startY = centerY - charH / 2;

            for (int i = 0; i < text.Length; i++)
            {
                string[] glyph = GetBitmapGlyph5x7(char.ToUpperInvariant(text[i]));
                if (glyph == null)
                {
                    continue;
                }

                int gx = startX + i * (charW + spacing);
                for (int row = 0; row < 7; row++)
                {
                    string line = glyph[row];
                    int pyBase = startY + (6 - row) * scale;
                    for (int col = 0; col < 5; col++)
                    {
                        if (line[col] != '#')
                        {
                            continue;
                        }

                        int pxBase = gx + col * scale;
                        for (int dy = 0; dy < scale; dy++)
                        {
                            int py = pyBase + dy;
                            if (py < 0 || py >= texH) continue;
                            int rowOffset = py * texW;
                            for (int dx = 0; dx < scale; dx++)
                            {
                                int px = pxBase + dx;
                                if (px >= 0 && px < texW)
                                {
                                    pixels[rowOffset + px] = color;
                                }
                            }
                        }
                    }
                }
            }
        }

        private static string[] GetBitmapGlyph5x7(char c)
        {
            switch (c)
            {
                case 'A': return new[] { ".###.", "#...#", "#...#", "#####", "#...#", "#...#", "#...#" };
                case 'E': return new[] { "#####", "#....", "#....", "####.", "#....", "#....", "#####" };
                case 'G': return new[] { ".####", "#....", "#....", "#.###", "#...#", "#...#", ".####" };
                case 'I': return new[] { "#####", "..#..", "..#..", "..#..", "..#..", "..#..", "#####" };
                case 'N': return new[] { "#...#", "##..#", "#.#.#", "#..##", "#...#", "#...#", "#...#" };
                case 'O': return new[] { ".###.", "#...#", "#...#", "#...#", "#...#", "#...#", ".###." };
                case 'V': return new[] { "#...#", "#...#", "#...#", "#...#", "#...#", ".#.#.", "..#.." };
                case 'W': return new[] { "#...#", "#...#", "#...#", "#.#.#", "#.#.#", "##.##", "#...#" };
                case 'Y': return new[] { "#...#", "#...#", ".#.#.", "..#..", "..#..", "..#..", "..#.." };
                case ' ': return new[] { ".....", ".....", ".....", ".....", ".....", ".....", "....." };
                default: return null;
            }
        }

        private static Texture2D CreateOrUpdateOneWaySignTexture(string assetPath)
        {
            const int w = 256;
            const int h = 128;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            bool isNew = tex == null;
            if (isNew)
            {
                tex = new Texture2D(w, h, TextureFormat.RGBA32, true)
                {
                    name = "Tex_Sign_OneWay"
                };
            }
            else if (tex.width != w || tex.height != h)
            {
                tex.Reinitialize(w, h);
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color32 bg = new Color32(22, 28, 36, 255);
            Color32 fg = new Color32(246, 248, 252, 255);
            Color32 accent = new Color32(48, 178, 232, 255);
            Color32[] pixels = new Color32[w * h];

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool border = x < 6 || x >= w - 6 || y < 6 || y >= h - 6;
                    bool innerBorder = x >= 10 && x < w - 10 && y >= 10 && y < h - 10 &&
                                       (x < 13 || x >= w - 13 || y < 13 || y >= h - 13);
                    Color32 c = border ? fg : (innerBorder ? accent : bg);

                    // Crisp bold arrow in lower half pointing right
                    bool shaft = x >= 34 && x <= 162 && y >= 30 && y <= 50;
                    int dx = x - 158;
                    bool head = dx >= 0 && dx <= 52 && Mathf.Abs(y - 40f) <= (52 - dx) * 0.62f;
                    if (shaft || head)
                    {
                        c = fg;
                    }

                    pixels[y * w + x] = c;
                }
            }

            DrawBitmapText(pixels, w, h, "ONE WAY", w / 2, 88, 4, fg);

            tex.SetPixels32(pixels);
            tex.Apply(true, false);

            if (isNew)
            {
                AssetDatabase.CreateAsset(tex, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(tex);
            }

            return tex;
        }

        private static Texture2D CreateOrUpdateYieldSignTexture(string assetPath)
        {
            const int size = 256;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            bool isNew = tex == null;
            if (isNew)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
                {
                    name = "Tex_Sign_Yield"
                };
            }
            else if (tex.width != size || tex.height != size)
            {
                tex.Reinitialize(size, size);
            }

            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;

            Color32 red = new Color32(214, 32, 32, 255);
            Color32 white = new Color32(248, 248, 250, 255);
            Color32 black = new Color32(20, 22, 26, 255);
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float ny = (y - 12f) / 232f;
                    float halfW = ny * 116f;
                    bool inOuter = ny >= 0f && ny <= 1f && Mathf.Abs(x - 128f) <= halfW;
                    float nyInner = (y - 54f) / 164f;
                    float halfInner = nyInner * 82f;
                    bool inInner = nyInner >= 0f && nyInner <= 1f && Mathf.Abs(x - 128f) <= halfInner;

                    pixels[y * size + x] = inInner ? white : (inOuter ? red : red);
                }
            }

            // Bold Indian IRC:67 "GIVE WAY" lettering centered inside the white inner triangle
            DrawBitmapText(pixels, size, size, "GIVE", 128, 186, 4, black);
            DrawBitmapText(pixels, size, size, "WAY", 128, 146, 4, black);

            tex.SetPixels32(pixels);
            tex.Apply(true, false);

            if (isNew)
            {
                AssetDatabase.CreateAsset(tex, assetPath);
            }
            else
            {
                EditorUtility.SetDirty(tex);
            }

            return tex;
        }

        private static Material CreateOrUpdateStandardMaterial(
            string path,
            Shader shader,
            Color albedo,
            float smoothness,
            float metallic,
            Texture2D mainTex = null)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.color = albedo;
            mat.mainTexture = mainTex;
            mat.SetFloat(GlossinessProp, smoothness);
            mat.SetFloat(MetallicProp, metallic);
            mat.DisableKeyword("_EMISSION");
            mat.SetColor(EmissionColorProp, Color.black);
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.EmissiveIsBlack;

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static Material CreateOrUpdateEmissiveStandardMaterial(
            string path,
            Shader shader,
            Color albedo,
            float smoothness,
            float metallic,
            Color emissionColor)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.color = albedo;
            mat.mainTexture = null;
            mat.SetFloat(GlossinessProp, smoothness);
            mat.SetFloat(MetallicProp, metallic);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor(EmissionColorProp, emissionColor);
#if UNITY_6000_7_OR_NEWER
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;
#else
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
#endif

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static Material CreateOrUpdateUnlitMaterial(string path, Shader shader, Color color)
        {
            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            bool isNew = mat == null;
            if (isNew)
            {
                mat = new Material(shader);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
            }

            mat.color = color;

            if (isNew)
            {
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                EditorUtility.SetDirty(mat);
            }

            return mat;
        }

        private static GameObject BuildVehiclePrefab(
            string prefabPath,
            VehicleArchetype archetype,
            float length,
            float width,
            float height,
            SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject(archetype.ToString());
            try
            {
                BoxCollider collider = root.AddComponent<BoxCollider>();
                collider.center = new Vector3(0f, height * 0.5f, 0f);
                collider.size = new Vector3(width, height, length);

                float wheelRadius = archetype == VehicleArchetype.VanBus ? 0.36f : 0.30f;
                float tireWidth = archetype == VehicleArchetype.VanBus ? 0.26f : 0.22f;
                float chassisBottom = wheelRadius * 0.55f;

                List<Renderer> bodyRenderers = new List<Renderer>(3);

                if (archetype == VehicleArchetype.VanBus)
                {
                    float lowerH = height * 0.44f;
                    GameObject lowerBody = CreateVisualPrimitive(
                        "Body_Lower", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, chassisBottom + lowerH * 0.5f, 0f),
                        new Vector3(width, lowerH, length),
                        bundle.vehicleBody);
                    bodyRenderers.Add(lowerBody.GetComponent<Renderer>());

                    float upperH = height * 0.34f;
                    CreateVisualPrimitive(
                        "Cabin_Glass", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, chassisBottom + lowerH + upperH * 0.5f, -0.05f),
                        new Vector3(width * 0.94f, upperH, length * 0.90f),
                        bundle.vehicleGlass);

                    float roofH = height * 0.10f;
                    GameObject roofCap = CreateVisualPrimitive(
                        "Body_Roof", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, chassisBottom + lowerH + upperH + roofH * 0.5f, -0.04f),
                        new Vector3(width * 0.95f, roofH, length * 0.92f),
                        bundle.vehicleBody);
                    bodyRenderers.Add(roofCap.GetComponent<Renderer>());
                }
                else
                {
                    float bodyH = height * 0.44f;
                    GameObject chassis = CreateVisualPrimitive(
                        "Body_Chassis", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, chassisBottom + bodyH * 0.5f, 0f),
                        new Vector3(width, bodyH, length),
                        bundle.vehicleBody);
                    bodyRenderers.Add(chassis.GetComponent<Renderer>());

                    float cabinLen = archetype == VehicleArchetype.CompactCar ? length * 0.56f : length * 0.52f;
                    float cabinZ = archetype == VehicleArchetype.CompactCar ? -length * 0.06f : -length * 0.04f;
                    float cabinH = height * 0.36f;

                    CreateVisualPrimitive(
                        "Cabin_Glass", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, chassisBottom + bodyH + cabinH * 0.46f, cabinZ),
                        new Vector3(width * 0.84f, cabinH, cabinLen),
                        bundle.vehicleGlass);

                    GameObject roof = CreateVisualPrimitive(
                        "Body_Roof", PrimitiveType.Cube, root.transform,
                        new Vector3(0f, chassisBottom + bodyH + cabinH * 0.92f, cabinZ),
                        new Vector3(width * 0.80f, height * 0.07f, cabinLen * 0.86f),
                        bundle.vehicleBody);
                    bodyRenderers.Add(roof.GetComponent<Renderer>());
                }

                // 4 wheels resting cleanly at Y = 0
                float wheelX = width * 0.46f;
                float wheelZ = length * 0.31f;
                CreateWheel("Wheel_FL", root.transform, new Vector3(-wheelX, wheelRadius, wheelZ), wheelRadius, tireWidth, bundle.vehicleWheel);
                CreateWheel("Wheel_FR", root.transform, new Vector3(wheelX, wheelRadius, wheelZ), wheelRadius, tireWidth, bundle.vehicleWheel);
                CreateWheel("Wheel_RL", root.transform, new Vector3(-wheelX, wheelRadius, -wheelZ), wheelRadius, tireWidth, bundle.vehicleWheel);
                CreateWheel("Wheel_RR", root.transform, new Vector3(wheelX, wheelRadius, -wheelZ), wheelRadius, tireWidth, bundle.vehicleWheel);

                float lightY = chassisBottom + height * 0.24f;
                float frontZ = length * 0.505f;
                float rearZ = -length * 0.505f;

                Renderer headL = CreateVisualPrimitive("Headlight_L", PrimitiveType.Cube, root.transform,
                    new Vector3(-width * 0.31f, lightY, frontZ), new Vector3(0.28f, 0.13f, 0.05f), bundle.vehicleEmissive).GetComponent<Renderer>();
                Renderer headR = CreateVisualPrimitive("Headlight_R", PrimitiveType.Cube, root.transform,
                    new Vector3(width * 0.31f, lightY, frontZ), new Vector3(0.28f, 0.13f, 0.05f), bundle.vehicleEmissive).GetComponent<Renderer>();

                Renderer brakeL = CreateVisualPrimitive("BrakeLight_L", PrimitiveType.Cube, root.transform,
                    new Vector3(-width * 0.29f, lightY, rearZ), new Vector3(0.30f, 0.14f, 0.05f), bundle.vehicleEmissive).GetComponent<Renderer>();
                Renderer brakeR = CreateVisualPrimitive("BrakeLight_R", PrimitiveType.Cube, root.transform,
                    new Vector3(width * 0.29f, lightY, rearZ), new Vector3(0.30f, 0.14f, 0.05f), bundle.vehicleEmissive).GetComponent<Renderer>();

                Renderer leftSigF = CreateVisualPrimitive("LeftSignal_F", PrimitiveType.Cube, root.transform,
                    new Vector3(-width * 0.46f, lightY, length * 0.485f), new Vector3(0.13f, 0.13f, 0.10f), bundle.vehicleEmissive).GetComponent<Renderer>();
                Renderer leftSigR = CreateVisualPrimitive("LeftSignal_R", PrimitiveType.Cube, root.transform,
                    new Vector3(-width * 0.46f, lightY, -length * 0.485f), new Vector3(0.13f, 0.13f, 0.10f), bundle.vehicleEmissive).GetComponent<Renderer>();

                Renderer rightSigF = CreateVisualPrimitive("RightSignal_F", PrimitiveType.Cube, root.transform,
                    new Vector3(width * 0.46f, lightY, length * 0.485f), new Vector3(0.13f, 0.13f, 0.10f), bundle.vehicleEmissive).GetComponent<Renderer>();
                Renderer rightSigR = CreateVisualPrimitive("RightSignal_R", PrimitiveType.Cube, root.transform,
                    new Vector3(width * 0.46f, lightY, -length * 0.485f), new Vector3(0.13f, 0.13f, 0.10f), bundle.vehicleEmissive).GetComponent<Renderer>();

                VehicleVisuals visuals = root.AddComponent<VehicleVisuals>();
                visuals.bodyRenderers = bodyRenderers.ToArray();
                visuals.headlightRenderers = new[] { headL, headR };
                visuals.brakeLightRenderers = new[] { brakeL, brakeR };
                visuals.leftSignalRenderers = new[] { leftSigF, leftSigR };
                visuals.rightSignalRenderers = new[] { rightSigF, rightSigR };

                VehicleAgent agent = root.AddComponent<VehicleAgent>();
                agent.ConfigureArchetype(archetype);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildSignalGantryPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("SignalGantry");
            try
            {
                // Vertical mast on right-hand curb (local origin at base)
                CreateVisualPrimitive("MastBase", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 0.20f, 0f), new Vector3(0.46f, 0.20f, 0.46f), bundle.signalPole);
                CreateVisualPrimitive("MastPole", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 3.0f, 0f), new Vector3(0.24f, 3.0f, 0.24f), bundle.signalPole);

                // Cantilevered arm extending toward -X (over incoming lanes when +Z faces junction)
                GameObject armPivot = new GameObject("CantileverArm");
                armPivot.transform.SetParent(root.transform, false);
                armPivot.transform.localPosition = new Vector3(0f, 5.75f, 0f);

                CreateVisualPrimitive("ArmBeam", PrimitiveType.Cube, armPivot.transform,
                    new Vector3(-2.4f, 0f, 0f), new Vector3(5.0f, 0.20f, 0.20f), bundle.signalPole);

                // Signal Head Housing facing approaching traffic (-Z)
                GameObject head = new GameObject("SignalHead");
                head.transform.SetParent(armPivot.transform, false);
                head.transform.localPosition = new Vector3(-3.3f, -0.45f, 0f);

                CreateVisualPrimitive("Housing", PrimitiveType.Cube, head.transform,
                    Vector3.zero, new Vector3(0.56f, 1.38f, 0.40f), bundle.signalPole);

                Renderer redLens = CreateVisualPrimitive("RedLens", PrimitiveType.Sphere, head.transform,
                    new Vector3(0f, 0.42f, -0.20f), new Vector3(0.32f, 0.32f, 0.16f), bundle.signalLens, false).GetComponent<Renderer>();
                Renderer amberLens = CreateVisualPrimitive("AmberLens", PrimitiveType.Sphere, head.transform,
                    new Vector3(0f, 0.0f, -0.20f), new Vector3(0.32f, 0.32f, 0.16f), bundle.signalLens, false).GetComponent<Renderer>();
                Renderer greenLens = CreateVisualPrimitive("GreenLens", PrimitiveType.Sphere, head.transform,
                    new Vector3(0f, -0.42f, -0.20f), new Vector3(0.32f, 0.32f, 0.16f), bundle.signalLens, false).GetComponent<Renderer>();

                // Overhead beacon visible from steep 3D overview angles
                Renderer beacon = CreateVisualPrimitive("OverheadBeacon", PrimitiveType.Sphere, armPivot.transform,
                    new Vector3(-3.3f, 0.55f, 0f), new Vector3(0.62f, 0.62f, 0.62f), bundle.signalLens, false).GetComponent<Renderer>();

                SignalHardwareVisuals hw = root.AddComponent<SignalHardwareVisuals>();
                hw.redLensRenderer = redLens;
                hw.amberLensRenderer = amberLens;
                hw.greenLensRenderer = greenLens;
                hw.overheadBeaconRenderer = beacon;

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildStreetLightPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("StreetLight");
            try
            {
                CreateVisualPrimitive("Pole", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 3.3f, 0f), new Vector3(0.16f, 3.3f, 0.16f), bundle.signalPole);
                CreateVisualPrimitive("Arm", PrimitiveType.Cube, root.transform,
                    new Vector3(-0.75f, 6.45f, 0f), new Vector3(1.65f, 0.12f, 0.12f), bundle.signalPole);
                CreateVisualPrimitive("LuminaireHousing", PrimitiveType.Cube, root.transform,
                    new Vector3(-1.45f, 6.38f, 0f), new Vector3(0.55f, 0.14f, 0.28f), bundle.signalPole);
                CreateVisualPrimitive("LuminaireGlow", PrimitiveType.Cube, root.transform,
                    new Vector3(-1.45f, 6.30f, 0f), new Vector3(0.45f, 0.05f, 0.22f), bundle.lightLamp, false);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildOneWaySignPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("RoadSign_OneWay");
            try
            {
                CreateVisualPrimitive("Post", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 1.35f, 0f), new Vector3(0.09f, 1.35f, 0.09f), bundle.streetFurniture);
                CreateVisualPrimitive("PlateBack", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 2.55f, 0f), new Vector3(1.15f, 0.56f, 0.05f), bundle.signalPole);
                CreateVisualPrimitive("PlateFace", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 2.55f, -0.028f), new Vector3(1.10f, 0.52f, 0.01f), bundle.signOneWay, false);
                CreateVisualPrimitive("PlateFaceBack", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 2.55f, 0.028f), new Vector3(1.10f, 0.52f, 0.01f), bundle.signOneWay, false);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static Mesh GetOrCreateInvertedTriangleSignMesh()
        {
            string meshPath = MaterialsFolder + "/Mesh_Sign_YieldTriangle.asset";
            Mesh mesh = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            bool isNew = mesh == null;
            if (isNew)
            {
                mesh = new Mesh { name = "Mesh_Sign_YieldTriangle" };
            }
            else
            {
                mesh.Clear();
            }

            const float hw = 0.48f;
            const float topY = 0.44f;
            const float botY = -0.44f;
            const float hz = 0.02f;

            Vector3 fTL = new Vector3(-hw, topY, -hz);
            Vector3 fTR = new Vector3(hw, topY, -hz);
            Vector3 fB  = new Vector3(0f, botY, -hz);
            Vector3 bTL = new Vector3(-hw, topY, hz);
            Vector3 bTR = new Vector3(hw, topY, hz);
            Vector3 bB  = new Vector3(0f, botY, hz);

            Vector2 uvTL = new Vector2(0.047f, 0.953f);
            Vector2 uvTR = new Vector2(0.953f, 0.953f);
            Vector2 uvB  = new Vector2(0.500f, 0.047f);
            Vector2 uvEdge = new Vector2(0.05f, 0.95f);

            Vector3[] verts =
            {
                fTL, fTR, fB,
                bTR, bTL, bB,
                fTL, bTL, bTR, fTR,
                fTR, bTR, bB, fB,
                fB, bB, bTL, fTL
            };
            Vector2[] uvs =
            {
                uvTL, uvTR, uvB,
                uvTL, uvTR, uvB,
                uvEdge, uvEdge, uvEdge, uvEdge,
                uvEdge, uvEdge, uvEdge, uvEdge,
                uvEdge, uvEdge, uvEdge, uvEdge
            };
            int[] tris =
            {
                0, 1, 2,
                3, 4, 5,
                6, 7, 8, 6, 8, 9,
                10, 11, 12, 10, 12, 13,
                14, 15, 16, 14, 16, 17
            };

            mesh.vertices = verts;
            mesh.uv = uvs;
            mesh.triangles = tris;
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            if (isNew)
            {
                AssetDatabase.CreateAsset(mesh, meshPath);
            }
            else
            {
                EditorUtility.SetDirty(mesh);
            }

            return mesh;
        }

        private static GameObject BuildYieldSignPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("RoadSign_Yield");
            try
            {
                CreateVisualPrimitive("Post", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 1.30f, 0f), new Vector3(0.09f, 1.30f, 0.09f), bundle.streetFurniture);

                GameObject plate = new GameObject("SignPlate");
                plate.transform.SetParent(root.transform, false);
                plate.transform.localPosition = new Vector3(0f, 2.48f, 0f);
                MeshFilter mf = plate.AddComponent<MeshFilter>();
                mf.sharedMesh = GetOrCreateInvertedTriangleSignMesh();
                MeshRenderer mr = plate.AddComponent<MeshRenderer>();
                mr.sharedMaterial = bundle.signYield;
                mr.shadowCastingMode = ShadowCastingMode.Off;

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildTreePrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("Tree");
            try
            {
                // Flared root base, tapered trunk, and subtle fork branches
                CreateVisualPrimitive("Trunk_Base", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 0.32f, 0f), new Vector3(0.46f, 0.32f, 0.44f), bundle.trunk);
                CreateVisualPrimitive("Trunk", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 1.45f, 0f), new Vector3(0.32f, 1.25f, 0.31f), bundle.trunk);

                GameObject branchL = CreateVisualPrimitive("Branch_L", PrimitiveType.Cylinder, root.transform,
                    new Vector3(-0.34f, 2.38f, 0.14f), new Vector3(0.16f, 0.52f, 0.16f), bundle.trunk);
                branchL.transform.localRotation = Quaternion.Euler(14f, 0f, 28f);

                GameObject branchR = CreateVisualPrimitive("Branch_R", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0.32f, 2.48f, -0.18f), new Vector3(0.15f, 0.48f, 0.15f), bundle.trunk);
                branchR.transform.localRotation = Quaternion.Euler(-16f, 0f, -24f);

                // Organic 5-lobe multi-shade canopy (natural, airy, lightweight)
                Material darkLeaf = bundle.foliageDark != null ? bundle.foliageDark : bundle.foliage;
                Material midLeaf = bundle.foliage;
                Material lightLeaf = bundle.foliageLight != null ? bundle.foliageLight : bundle.foliage;

                CreateVisualPrimitive("Canopy_Base", PrimitiveType.Sphere, root.transform,
                    new Vector3(-0.18f, 2.95f, 0.12f), new Vector3(2.45f, 1.65f, 2.30f), darkLeaf);
                CreateVisualPrimitive("Canopy_MidL", PrimitiveType.Sphere, root.transform,
                    new Vector3(-0.72f, 3.38f, 0.42f), new Vector3(1.95f, 1.55f, 1.85f), midLeaf);
                CreateVisualPrimitive("Canopy_MidR", PrimitiveType.Sphere, root.transform,
                    new Vector3(0.76f, 3.30f, -0.34f), new Vector3(2.05f, 1.58f, 1.92f), midLeaf);
                CreateVisualPrimitive("Canopy_Upper", PrimitiveType.Sphere, root.transform,
                    new Vector3(0.14f, 4.18f, 0.24f), new Vector3(1.85f, 1.48f, 1.78f), lightLeaf);
                CreateVisualPrimitive("Canopy_Crown", PrimitiveType.Sphere, root.transform,
                    new Vector3(-0.22f, 4.56f, -0.18f), new Vector3(1.38f, 1.15f, 1.32f), lightLeaf);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildBushPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("Bush");
            try
            {
                Material darkLeaf = bundle.foliageDark != null ? bundle.foliageDark : bundle.foliage;
                Material midLeaf = bundle.foliage;
                Material lightLeaf = bundle.foliageLight != null ? bundle.foliageLight : bundle.foliage;

                // Compact 4-puff natural shrub (~0.95 m wide, ~0.58 m tall)
                CreateVisualPrimitive("Bush_Base", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 0.24f, 0f), new Vector3(0.86f, 0.54f, 0.80f), darkLeaf);
                CreateVisualPrimitive("Bush_LobeL", PrimitiveType.Sphere, root.transform,
                    new Vector3(-0.26f, 0.28f, 0.14f), new Vector3(0.58f, 0.46f, 0.56f), midLeaf);
                CreateVisualPrimitive("Bush_LobeR", PrimitiveType.Sphere, root.transform,
                    new Vector3(0.28f, 0.25f, -0.14f), new Vector3(0.56f, 0.42f, 0.54f), midLeaf);
                CreateVisualPrimitive("Bush_Top", PrimitiveType.Sphere, root.transform,
                    new Vector3(0.04f, 0.40f, 0.05f), new Vector3(0.52f, 0.36f, 0.48f), lightLeaf);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildBenchPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("StreetBench");
            try
            {
                CreateVisualPrimitive("Seat", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 0.44f, 0f), new Vector3(1.65f, 0.10f, 0.52f), bundle.trunk);
                CreateVisualPrimitive("Backrest", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 0.78f, 0.21f), new Vector3(1.65f, 0.36f, 0.08f), bundle.trunk);
                CreateVisualPrimitive("Leg_L", PrimitiveType.Cube, root.transform,
                    new Vector3(-0.68f, 0.22f, 0f), new Vector3(0.10f, 0.44f, 0.48f), bundle.streetFurniture);
                CreateVisualPrimitive("Leg_R", PrimitiveType.Cube, root.transform,
                    new Vector3(0.68f, 0.22f, 0f), new Vector3(0.10f, 0.44f, 0.48f), bundle.streetFurniture);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildPlanterPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("Planter");
            try
            {
                Material lightLeaf = bundle.foliageLight != null ? bundle.foliageLight : bundle.foliage;
                CreateVisualPrimitive("Box", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 0.26f, 0f), new Vector3(1.1f, 0.52f, 1.1f), bundle.curb);
                CreateVisualPrimitive("Shrub_Base", PrimitiveType.Sphere, root.transform,
                    new Vector3(-0.08f, 0.72f, 0.04f), new Vector3(0.84f, 0.62f, 0.80f), bundle.foliage);
                CreateVisualPrimitive("Shrub_Top", PrimitiveType.Sphere, root.transform,
                    new Vector3(0.14f, 0.82f, -0.06f), new Vector3(0.64f, 0.52f, 0.62f), lightLeaf);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }


        private static Texture2D CreateOrUpdatePedestrianFaceTexture(string assetPath, int moodIndex)
        {
            const int size = 128;
            Texture2D tex = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
            if (tex == null)
            {
                tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Bilinear;
                AssetDatabase.CreateAsset(tex, assetPath);
            }
            else if (tex.width != size || tex.height != size)
            {
                tex.Reinitialize(size, size);
            }

            Color skin = Hex("#E0B490");
            Color angryForehead = Hex("#D68F76");
            Color eyeCol = Hex("#1F242C");
            Color cheekCol = Hex("#E88B84");
            Color mouthCol = Hex("#2A1D1B");

            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    Color c = skin;
                    if (moodIndex == 2 && y > 84)
                    {
                        float t = Mathf.Clamp01((y - 84f) / 40f) * 0.45f;
                        c = Color.Lerp(skin, angryForehead, t);
                    }
                    pixels[y * size + x] = c;
                }
            }

            // Crisp dark eyes
            void FillCircle(float cx, float cy, float r, Color col, float alpha = 1f)
            {
                int minX = Mathf.Max(0, Mathf.FloorToInt(cx - r - 1));
                int maxX = Mathf.Min(size - 1, Mathf.CeilToInt(cx + r + 1));
                int minY = Mathf.Max(0, Mathf.FloorToInt(cy - r - 1));
                int maxY = Mathf.Min(size - 1, Mathf.CeilToInt(cy + r + 1));
                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        float d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                        if (d <= r)
                        {
                            float a = Mathf.Clamp01((r - d) * 1.4f) * alpha;
                            pixels[y * size + x] = Color.Lerp(pixels[y * size + x], col, a);
                        }
                    }
                }
            }

            void DrawSegment(float x0, float y0, float x1, float y1, float halfThick, Color col)
            {
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(x0, x1) - halfThick - 2));
                int maxX = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(x0, x1) + halfThick + 2));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(y0, y1) - halfThick - 2));
                int maxY = Mathf.Min(size - 1, Mathf.CeilToInt(Mathf.Max(y0, y1) + halfThick + 2));
                float dx = x1 - x0;
                float dy = y1 - y0;
                float lenSq = Mathf.Max(1e-4f, dx * dx + dy * dy);
                for (int y = minY; y <= maxY; y++)
                {
                    for (int x = minX; x <= maxX; x++)
                    {
                        float t = Mathf.Clamp01(((x - x0) * dx + (y - y0) * dy) / lenSq);
                        float px = x0 + t * dx;
                        float py = y0 + t * dy;
                        float d = Mathf.Sqrt((x - px) * (x - px) + (y - py) * (y - py));
                        if (d <= halfThick)
                        {
                            float a = Mathf.Clamp01((halfThick - d) * 1.3f);
                            pixels[y * size + x] = Color.Lerp(pixels[y * size + x], col, a);
                        }
                    }
                }
            }

            FillCircle(42f, 76f, 7.5f, eyeCol);
            FillCircle(86f, 76f, 7.5f, eyeCol);
            // Tiny specular eye highlights
            FillCircle(44.5f, 79f, 2.2f, Color.white, 0.85f);
            FillCircle(88.5f, 79f, 2.2f, Color.white, 0.85f);

            if (moodIndex == 0)
            {
                // Happy / Smile: rosy cheeks, gentle raised brows, cheerful curved smile
                FillCircle(28f, 56f, 10f, cheekCol, 0.42f);
                FillCircle(100f, 56f, 10f, cheekCol, 0.42f);
                DrawSegment(30f, 94f, 42f, 98f, 3.0f, eyeCol);
                DrawSegment(42f, 98f, 54f, 95f, 3.0f, eyeCol);
                DrawSegment(74f, 95f, 86f, 98f, 3.0f, eyeCol);
                DrawSegment(86f, 98f, 98f, 94f, 3.0f, eyeCol);

                // Smile arc
                for (int i = 0; i < 14; i++)
                {
                    float a0 = Mathf.Lerp(Mathf.PI * 1.15f, Mathf.PI * 1.85f, i / 14f);
                    float a1 = Mathf.Lerp(Mathf.PI * 1.15f, Mathf.PI * 1.85f, (i + 1) / 14f);
                    DrawSegment(
                        64f + Mathf.Cos(a0) * 24f, 52f + Mathf.Sin(a0) * 18f,
                        64f + Mathf.Cos(a1) * 24f, 52f + Mathf.Sin(a1) * 18f,
                        3.6f, mouthCol);
                }
            }
            else if (moodIndex == 1)
            {
                // Neutral: flat brows + calm horizontal mouth
                DrawSegment(31f, 94f, 53f, 94f, 3.0f, eyeCol);
                DrawSegment(75f, 94f, 97f, 94f, 3.0f, eyeCol);
                DrawSegment(46f, 42f, 82f, 42f, 3.4f, mouthCol);
            }
            else
            {
                // Bit Angry: furrowed inward-angled brows + downturned frown
                DrawSegment(28f, 98f, 55f, 86f, 3.8f, eyeCol);
                DrawSegment(100f, 98f, 73f, 86f, 3.8f, eyeCol);

                for (int i = 0; i < 12; i++)
                {
                    float a0 = Mathf.Lerp(Mathf.PI * 0.18f, Mathf.PI * 0.82f, i / 12f);
                    float a1 = Mathf.Lerp(Mathf.PI * 0.18f, Mathf.PI * 0.82f, (i + 1) / 12f);
                    DrawSegment(
                        64f + Mathf.Cos(a0) * 22f, 30f + Mathf.Sin(a0) * 16f,
                        64f + Mathf.Cos(a1) * 22f, 30f + Mathf.Sin(a1) * 16f,
                        3.8f, mouthCol);
                }
            }

            tex.SetPixels(pixels);
            tex.Apply(false, false);
            EditorUtility.SetDirty(tex);
            return tex;
        }

        private static GameObject BuildPedestrianPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("Pedestrian");
            try
            {
                // Simplistic stylized low-poly figure (~1.72 m tall, zero colliders / Rigidbodies)
                CreateVisualPrimitive("Head", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 1.54f, 0f), new Vector3(0.26f, 0.27f, 0.24f), bundle.pedestrianSkin);

                GameObject facePlate = CreateVisualPrimitive("FacePlate", PrimitiveType.Quad, root.transform,
                    new Vector3(0f, 1.54f, 0.124f), new Vector3(0.24f, 0.25f, 1f), bundle.pedestrianFaceNeutral, false);
                facePlate.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
                Renderer faceRenderer = facePlate.GetComponent<Renderer>();

                Renderer torso = CreateVisualPrimitive("Torso", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 1.08f, 0f), new Vector3(0.40f, 0.56f, 0.24f), bundle.pedestrianShirt).GetComponent<Renderer>();

                GameObject leftArmPivot = new GameObject("LeftArmPivot");
                leftArmPivot.transform.SetParent(root.transform, false);
                leftArmPivot.transform.localPosition = new Vector3(-0.26f, 1.32f, 0f);
                CreateVisualPrimitive("LeftArm", PrimitiveType.Cube, leftArmPivot.transform,
                    new Vector3(0f, -0.22f, 0f), new Vector3(0.11f, 0.48f, 0.11f), bundle.pedestrianSkin);

                GameObject rightArmPivot = new GameObject("RightArmPivot");
                rightArmPivot.transform.SetParent(root.transform, false);
                rightArmPivot.transform.localPosition = new Vector3(0.26f, 1.32f, 0f);
                CreateVisualPrimitive("RightArm", PrimitiveType.Cube, rightArmPivot.transform,
                    new Vector3(0f, -0.22f, 0f), new Vector3(0.11f, 0.48f, 0.11f), bundle.pedestrianSkin);

                GameObject leftLegPivot = new GameObject("LeftLegPivot");
                leftLegPivot.transform.SetParent(root.transform, false);
                leftLegPivot.transform.localPosition = new Vector3(-0.11f, 0.78f, 0f);
                CreateVisualPrimitive("LeftLeg", PrimitiveType.Cube, leftLegPivot.transform,
                    new Vector3(0f, -0.38f, 0f), new Vector3(0.14f, 0.76f, 0.15f), bundle.pedestrianPants);

                GameObject rightLegPivot = new GameObject("RightLegPivot");
                rightLegPivot.transform.SetParent(root.transform, false);
                rightLegPivot.transform.localPosition = new Vector3(0.11f, 0.78f, 0f);
                CreateVisualPrimitive("RightLeg", PrimitiveType.Cube, rightLegPivot.transform,
                    new Vector3(0f, -0.38f, 0f), new Vector3(0.14f, 0.76f, 0.15f), bundle.pedestrianPants);

                PedestrianAgent agent = root.AddComponent<PedestrianAgent>();
                agent.torsoRenderer = torso;
                agent.faceRenderer = faceRenderer;
                agent.faceHappyMaterial = bundle.pedestrianFaceHappy;
                agent.faceNeutralMaterial = bundle.pedestrianFaceNeutral;
                agent.faceAngryMaterial = bundle.pedestrianFaceAngry;
                agent.leftLegPivot = leftLegPivot.transform;
                agent.rightLegPivot = rightLegPivot.transform;
                agent.leftArmPivot = leftArmPivot.transform;
                agent.rightArmPivot = rightArmPivot.transform;

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static GameObject BuildPedestrianSignalPostPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("PedestrianSignalPost");
            try
            {
                CreateVisualPrimitive("PostBase", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 0.12f, 0f), new Vector3(0.24f, 0.12f, 0.24f), bundle.signalPole);
                CreateVisualPrimitive("PostPole", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 1.25f, 0f), new Vector3(0.11f, 1.25f, 0.11f), bundle.signalPole);
                CreateVisualPrimitive("Housing", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 2.20f, 0f), new Vector3(0.32f, 0.64f, 0.22f), bundle.signalPole);

                // Glowing dual-aspect lenses (+Z faces across the crosswalk) + top overview beacon
                CreateVisualPrimitive("DontWalkLens", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 2.34f, 0.11f), new Vector3(0.19f, 0.19f, 0.14f), bundle.signalLens, false);
                CreateVisualPrimitive("WalkLens", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 2.06f, 0.11f), new Vector3(0.19f, 0.19f, 0.14f), bundle.signalLens, false);
                CreateVisualPrimitive("TopBeacon", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 2.66f, 0f), new Vector3(0.34f, 0.34f, 0.34f), bundle.signalLens, false);

                return PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        private static void CreateWheel(
            string name,
            Transform parent,
            Vector3 localPos,
            float radius,
            float tireWidth,
            Material material)
        {
            GameObject wheel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wheel.name = name;
            wheel.transform.SetParent(parent, false);
            wheel.transform.localPosition = localPos;
            wheel.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            wheel.transform.localScale = new Vector3(radius * 2f, tireWidth * 0.5f, radius * 2f);
            StripCollider(wheel);

            Renderer r = wheel.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.On;
        }

        private static GameObject CreateVisualPrimitive(
            string name,
            PrimitiveType type,
            Transform parent,
            Vector3 localPos,
            Vector3 localScale,
            Material material,
            bool castShadows = true)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
            StripCollider(go);

            Renderer r = go.GetComponent<Renderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        public static void StripCollider(GameObject go)
        {
            if (go == null)
            {
                return;
            }

            Collider c = go.GetComponent<Collider>();
            if (c != null)
            {
                Object.DestroyImmediate(c);
            }
        }
    }
}
