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
        public Material trunk;
        public Material streetFurniture;
        public Material lightLamp;
        public Material signOneWay;
        public Material signYield;

        public GameObject compactCarPrefab;
        public GameObject sedanPrefab;
        public GameObject vanBusPrefab;
        public GameObject signalGantryPrefab;
        public GameObject streetLightPrefab;
        public GameObject roadSignOneWayPrefab;
        public GameObject roadSignYieldPrefab;
        public GameObject treePrefab;
        public GameObject streetBenchPrefab;
        public GameObject planterPrefab;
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
            Texture2D oneWayTex = CreateOrUpdateOneWaySignTexture(MaterialsFolder + "/Tex_Sign_OneWay.asset");
            Texture2D yieldTex = CreateOrUpdateYieldSignTexture(MaterialsFolder + "/Tex_Sign_Yield.asset");

            SmartCityAssetBundle bundle = new SmartCityAssetBundle
            {
                ground = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Ground.mat", standardShader, Hex("#39423B"), 0.05f, 0.0f),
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
                    CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Building_D.mat", standardShader, Hex("#7D6B5D"), 0.18f, 0.02f)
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
                foliage = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Foliage.mat", standardShader, Hex("#346E3D"), 0.12f, 0.0f),
                trunk = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Trunk.mat", standardShader, Hex("#5C4432"), 0.08f, 0.0f),
                streetFurniture = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_StreetFurniture.mat", standardShader, Hex("#4C545E"), 0.36f, 0.35f),
                lightLamp = CreateOrUpdateEmissiveStandardMaterial(MaterialsFolder + "/Mat_LightLamp.mat", standardShader, Hex("#FFF5D4"), 0.65f, 0.0f, Hex("#FFE49C") * 1.35f),
                signOneWay = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Sign_OneWay.mat", standardShader, Color.white, 0.25f, 0.05f, oneWayTex),
                signYield = CreateOrUpdateStandardMaterial(MaterialsFolder + "/Mat_Sign_Yield.mat", standardShader, Color.white, 0.25f, 0.05f, yieldTex)
            };

            bundle.compactCarPrefab = BuildVehiclePrefab(PrefabsFolder + "/CompactCar.prefab", VehicleArchetype.CompactCar, 3.8f, 1.75f, 1.45f, bundle);
            bundle.sedanPrefab = BuildVehiclePrefab(PrefabsFolder + "/Sedan.prefab", VehicleArchetype.Sedan, 4.5f, 1.85f, 1.50f, bundle);
            bundle.vanBusPrefab = BuildVehiclePrefab(PrefabsFolder + "/VanBus.prefab", VehicleArchetype.VanBus, 6.2f, 2.15f, 2.45f, bundle);
            bundle.signalGantryPrefab = BuildSignalGantryPrefab(PrefabsFolder + "/SignalGantry.prefab", bundle);
            bundle.streetLightPrefab = BuildStreetLightPrefab(PrefabsFolder + "/StreetLight.prefab", bundle);
            bundle.roadSignOneWayPrefab = BuildOneWaySignPrefab(PrefabsFolder + "/RoadSign_OneWay.prefab", bundle);
            bundle.roadSignYieldPrefab = BuildYieldSignPrefab(PrefabsFolder + "/RoadSign_Yield.prefab", bundle);
            bundle.treePrefab = BuildTreePrefab(PrefabsFolder + "/Tree.prefab", bundle);
            bundle.streetBenchPrefab = BuildBenchPrefab(PrefabsFolder + "/StreetBench.prefab", bundle);
            bundle.planterPrefab = BuildPlanterPrefab(PrefabsFolder + "/Planter.prefab", bundle);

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

        private static Texture2D CreateOrUpdateOneWaySignTexture(string assetPath)
        {
            const int w = 128;
            const int h = 64;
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

            Color32 bg = new Color32(28, 34, 42, 255);
            Color32 fg = new Color32(244, 246, 250, 255);
            Color32 accent = new Color32(55, 195, 245, 255);
            Color32[] pixels = new Color32[w * h];

            for (int y = 0; y < h; y++)
            {
                for (int x = 0; x < w; x++)
                {
                    bool border = x < 4 || x >= w - 4 || y < 4 || y >= h - 4;
                    bool innerBorder = x >= 6 && x < w - 6 && y >= 6 && y < h - 6 &&
                                       (x < 8 || x >= w - 8 || y < 8 || y >= h - 8);
                    Color32 c = border ? fg : (innerBorder ? accent : bg);

                    // Arrow pointing right
                    bool shaft = x >= 22 && x <= 78 && y >= 25 && y <= 38;
                    int dx = x - 76;
                    bool head = dx >= 0 && dx <= 30 && Mathf.Abs(y - 31.5f) <= (30 - dx) * 0.72f;
                    if (shaft || head)
                    {
                        c = fg;
                    }

                    pixels[y * w + x] = c;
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

        private static Texture2D CreateOrUpdateYieldSignTexture(string assetPath)
        {
            const int size = 128;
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

            Color32 red = new Color32(215, 38, 38, 255);
            Color32 white = new Color32(246, 246, 248, 255);
            Color32[] pixels = new Color32[size * size];

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Inverted triangle centered on X=64, bottom vertex at y=10, top edge at y=114
                    float ny = (y - 10f) / 104f;
                    float halfW = ny * 54f;
                    bool inOuter = ny >= 0f && ny <= 1f && Mathf.Abs(x - 64f) <= halfW;
                    float nyInner = (y - 26f) / 76f;
                    float halfInner = nyInner * 38f;
                    bool inInner = nyInner >= 0f && nyInner <= 1f && Mathf.Abs(x - 64f) <= halfInner;

                    pixels[y * size + x] = inInner ? white : (inOuter ? red : white);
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
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeIndirectEmission;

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

        private static GameObject BuildYieldSignPrefab(string prefabPath, SmartCityAssetBundle bundle)
        {
            GameObject root = new GameObject("RoadSign_Yield");
            try
            {
                CreateVisualPrimitive("Post", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 1.30f, 0f), new Vector3(0.09f, 1.30f, 0.09f), bundle.streetFurniture);
                CreateVisualPrimitive("SignPlate", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 2.45f, 0f), new Vector3(0.88f, 0.88f, 0.05f), bundle.signYield, false);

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
                CreateVisualPrimitive("Trunk", PrimitiveType.Cylinder, root.transform,
                    new Vector3(0f, 1.25f, 0f), new Vector3(0.38f, 1.25f, 0.38f), bundle.trunk);
                CreateVisualPrimitive("Canopy_Low", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 3.0f, 0f), new Vector3(2.8f, 2.3f, 2.8f), bundle.foliage);
                CreateVisualPrimitive("Canopy_Top", PrimitiveType.Sphere, root.transform,
                    new Vector3(0.18f, 4.1f, -0.12f), new Vector3(2.0f, 1.8f, 2.0f), bundle.foliage);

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
                CreateVisualPrimitive("Box", PrimitiveType.Cube, root.transform,
                    new Vector3(0f, 0.26f, 0f), new Vector3(1.1f, 0.52f, 1.1f), bundle.curb);
                CreateVisualPrimitive("Shrub", PrimitiveType.Sphere, root.transform,
                    new Vector3(0f, 0.76f, 0f), new Vector3(0.95f, 0.72f, 0.95f), bundle.foliage);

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
