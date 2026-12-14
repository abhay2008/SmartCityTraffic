using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Networking;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.CameraSystem
{
    [Serializable]
    public class MapOverlayConfig
    {
        public string googleMapsApiKey = "";
        public string defaultMapProvider = "OSM_FALLBACK";
        public int tileZoom = 16;
        public string tileCacheSubfolder = "TileCache";
    }

    /// <summary>
    /// Geo-aligned Slippy Map & Google Maps Static/Tile Overlay positioned meter-for-meter
    /// beneath the Central Bengaluru road network. Caches downloaded tiles on the EVM SSD
    /// next to the UnityProject folder (Application.dataPath/../..).
    /// </summary>
    [DisallowMultipleComponent]
    public class BengaluruMapOverlay : MonoBehaviour
    {
        [Header("Overlay Controls")]
        public MapOverlayProvider activeProvider = MapOverlayProvider.OsmFallback;
        [Range(0f, 1f)] public float overlayOpacity = 0.85f;
        public int tileZoom = 16;
        [Tooltip("Tile grid radius around center (3 = 7x7 tiles covering ~3.8km x 3.8km).")]
        public int tileRadius = 3;
        public float groundY = -0.10f;

        [Header("API Key (Loaded from config.json on EVM SSD if empty)")]
        public string googleMapsApiKey = "";

        [Header("Diagnostics (Runtime)")]
        public int loadedTileCount;
        public int failedTileCount;
        public string lastTileError = "";
        public string resolvedCacheRoot = "";

        private GameObject _tileRoot;
        private string _cacheRoot;
        private string _projectRootOnSsd;
        private readonly List<Texture2D> _ownedTextures = new List<Texture2D>(64);
        private readonly List<Material> _ownedMaterials = new List<Material>(64);

        public MapOverlayProvider ActiveProvider => activeProvider;
        public float OverlayOpacity => overlayOpacity;

        private void Start()
        {
            Application.runInBackground = true;
            ResolveSsdPathsAndConfig();
            RebuildOverlay();
        }

        private void OnDestroy()
        {
            CleanupTileAssets();
        }

        public void ResolveSsdPathsAndConfig()
        {
            // Application.dataPath = <EVM_SSD>/SmartCityTraffic/UnityProject/Assets
            DirectoryInfo assetsDir = new DirectoryInfo(Application.dataPath);
            DirectoryInfo unityProjDir = assetsDir.Parent;
            DirectoryInfo smartCityRoot = unityProjDir?.Parent ?? unityProjDir;
            _projectRootOnSsd = smartCityRoot != null ? smartCityRoot.FullName : Application.persistentDataPath;

            string cfgPath = Path.Combine(_projectRootOnSsd, "config.json");
            if (File.Exists(cfgPath))
            {
                try
                {
                    var cfg = JsonUtility.FromJson<MapOverlayConfig>(File.ReadAllText(cfgPath));
                    if (cfg != null)
                    {
                        if (string.IsNullOrEmpty(googleMapsApiKey))
                        {
                            googleMapsApiKey = cfg.googleMapsApiKey;
                        }
                        if (cfg.tileZoom >= 14 && cfg.tileZoom <= 18)
                        {
                            tileZoom = cfg.tileZoom;
                        }
                        _cacheRoot = Path.Combine(
                            _projectRootOnSsd,
                            string.IsNullOrEmpty(cfg.tileCacheSubfolder) ? "TileCache" : cfg.tileCacheSubfolder);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[BengaluruMapOverlay] Could not parse config.json: {ex.Message}");
                }
            }

            if (string.IsNullOrEmpty(_cacheRoot))
            {
                _cacheRoot = Path.Combine(_projectRootOnSsd, "TileCache");
            }

            Directory.CreateDirectory(_cacheRoot);
            resolvedCacheRoot = _cacheRoot;
        }

        public void SetProvider(MapOverlayProvider provider)
        {
            if (string.IsNullOrEmpty(_cacheRoot))
            {
                ResolveSsdPathsAndConfig();
            }

            if ((provider == MapOverlayProvider.GoogleRoadmap || provider == MapOverlayProvider.GoogleSatellite) &&
                string.IsNullOrWhiteSpace(googleMapsApiKey))
            {
                Debug.LogWarning("[BengaluruMapOverlay] No Google Maps API key set in config.json; falling back to OSM tiles.");
                provider = MapOverlayProvider.OsmFallback;
            }

            activeProvider = provider;
            RebuildOverlay();
        }

        public void SetOpacity(float alpha)
        {
            overlayOpacity = Mathf.Clamp01(alpha);
            if (_tileRoot == null)
            {
                return;
            }

            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                Material m = _ownedMaterials[i];
                if (m != null && m.HasProperty("_Color"))
                {
                    Color c = m.color;
                    c.a = overlayOpacity;
                    m.color = c;
                }
            }
        }

        public void RebuildOverlay()
        {
            StopAllCoroutines();
            CleanupTileAssets();

            if (_tileRoot != null)
            {
                if (Application.isPlaying) Destroy(_tileRoot);
                else DestroyImmediate(_tileRoot);
                _tileRoot = null;
            }

            loadedTileCount = 0;
            failedTileCount = 0;
            lastTileError = "";
            if (activeProvider == MapOverlayProvider.Off)
            {
                return;
            }

            if (string.IsNullOrEmpty(_cacheRoot))
            {
                ResolveSsdPathsAndConfig();
            }

            _tileRoot = new GameObject("MapOverlayTiles");
            _tileRoot.transform.SetParent(transform, false);

            var (cx, cy) = BengaluruGeoProjection.LatLonToTile(
                BengaluruGeoProjection.CenterLat,
                BengaluruGeoProjection.CenterLon,
                tileZoom);

            for (int dx = -tileRadius; dx <= tileRadius; dx++)
            {
                for (int dy = -tileRadius; dy <= tileRadius; dy++)
                {
                    int tx = cx + dx;
                    int ty = cy + dy;
                    if (Application.isPlaying)
                    {
                        StartCoroutine(LoadTileQuadCoroutine(tx, ty, tileZoom, activeProvider));
                    }
                    else
                    {
                        TryLoadCachedTileImmediate(tx, ty, tileZoom, activeProvider);
                    }
                }
            }
        }

        private void TryLoadCachedTileImmediate(int tx, int ty, int z, MapOverlayProvider provider)
        {
            string cacheFile = Path.Combine(_cacheRoot, $"{provider}_{z}_{tx}_{ty}.png");
            if (!File.Exists(cacheFile))
            {
                return;
            }

            byte[] bytes = File.ReadAllBytes(cacheFile);
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (tex.LoadImage(bytes))
            {
                CreateTileQuad(tx, ty, z, tex);
            }
            else
            {
                DestroyImmediate(tex);
            }
        }

        private IEnumerator LoadTileQuadCoroutine(int tx, int ty, int z, MapOverlayProvider provider)
        {
            var (latNW, lonNW) = BengaluruGeoProjection.TileToLatLon(tx, ty, z);
            var (latSE, lonSE) = BengaluruGeoProjection.TileToLatLon(tx + 1, ty + 1, z);

            string cacheFile = Path.Combine(_cacheRoot, $"{provider}_{z}_{tx}_{ty}.png");
            Texture2D tex = null;

            if (File.Exists(cacheFile))
            {
                byte[] bytes = File.ReadAllBytes(cacheFile);
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                if (!tex.LoadImage(bytes))
                {
                    Destroy(tex);
                    tex = null;
                }
            }
            else
            {
                string url = BuildTileUrl(provider, tx, ty, z, (latNW + latSE) * 0.5, (lonNW + lonSE) * 0.5);
                using (UnityWebRequest req = UnityWebRequest.Get(url))
                {
                    req.timeout = 10;
                    req.SetRequestHeader("User-Agent", "SmartCityBengaluruUnitySim/1.0");
                    yield return req.SendWebRequest();
                    byte[] rawBytes = req.result == UnityWebRequest.Result.Success ? req.downloadHandler?.data : null;
                    if (req.result != UnityWebRequest.Result.Success)
                    {
                        lastTileError = $"primary {req.responseCode} {req.error}";
                    }

                    // If OSM rate-limits, seamlessly fall back to CartoDB Positron raster tile
                    if ((rawBytes == null || rawBytes.Length == 0) && provider == MapOverlayProvider.OsmFallback)
                    {
                        string fallbackUrl = $"https://a.basemaps.cartocdn.com/light_all/{z}/{tx}/{ty}.png";
                        using (UnityWebRequest fbReq = UnityWebRequest.Get(fallbackUrl))
                        {
                            fbReq.timeout = 10;
                            fbReq.SetRequestHeader("User-Agent", "SmartCityBengaluruUnitySim/1.0");
                            yield return fbReq.SendWebRequest();
                            if (fbReq.result == UnityWebRequest.Result.Success)
                            {
                                rawBytes = fbReq.downloadHandler?.data;
                            }
                            else
                            {
                                lastTileError = $"fb {fbReq.responseCode} {fbReq.error}";
                            }
                        }
                    }

                    if (rawBytes != null && rawBytes.Length > 0)
                    {
                        tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                        if (tex.LoadImage(rawBytes))
                        {
                            try
                            {
                                File.WriteAllBytes(cacheFile, rawBytes);
                            }
                            catch (Exception ex)
                            {
                                lastTileError = $"write {ex.Message}";
                            }
                        }
                        else
                        {
                            Destroy(tex);
                            tex = null;
                            failedTileCount++;
                            lastTileError = "LoadImage returned false";
                        }
                    }
                    else
                    {
                        failedTileCount++;
                        yield break;
                    }
                }
            }

            if (tex == null || _tileRoot == null)
            {
                yield break;
            }

            CreateTileQuad(tx, ty, z, tex);
        }

        private void CreateTileQuad(int tx, int ty, int z, Texture2D tex)
        {
            var (latNW, lonNW) = BengaluruGeoProjection.TileToLatLon(tx, ty, z);
            var (latSE, lonSE) = BengaluruGeoProjection.TileToLatLon(tx + 1, ty + 1, z);

            Vector3 nw = BengaluruGeoProjection.LatLonToUnity(latNW, lonNW, groundY);
            Vector3 se = BengaluruGeoProjection.LatLonToUnity(latSE, lonSE, groundY);
            Vector3 center = (nw + se) * 0.5f;
            float widthM = Mathf.Abs(se.x - nw.x);
            float heightM = Mathf.Abs(nw.z - se.z);

            tex.wrapMode = TextureWrapMode.Clamp;
            _ownedTextures.Add(tex);

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = $"Tile_{z}_{tx}_{ty}";
            quad.transform.SetParent(_tileRoot.transform, false);
            quad.transform.position = center;
            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(widthM, heightM, 1f);

            Collider col = quad.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }

            Shader sh = Shader.Find("Sprites/Default") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
            Material mat = new Material(sh);
            mat.mainTexture = tex;
            mat.color = new Color(1f, 1f, 1f, overlayOpacity);
            _ownedMaterials.Add(mat);

            quad.GetComponent<Renderer>().sharedMaterial = mat;
            loadedTileCount++;
        }

        private void CleanupTileAssets()
        {
            for (int i = 0; i < _ownedMaterials.Count; i++)
            {
                if (_ownedMaterials[i] != null)
                {
                    if (Application.isPlaying) Destroy(_ownedMaterials[i]);
                    else DestroyImmediate(_ownedMaterials[i]);
                }
            }
            _ownedMaterials.Clear();

            for (int i = 0; i < _ownedTextures.Count; i++)
            {
                if (_ownedTextures[i] != null)
                {
                    if (Application.isPlaying) Destroy(_ownedTextures[i]);
                    else DestroyImmediate(_ownedTextures[i]);
                }
            }
            _ownedTextures.Clear();
        }

        private string BuildTileUrl(MapOverlayProvider provider, int tx, int ty, int z, double centerLat, double centerLon)
        {
            switch (provider)
            {
                case MapOverlayProvider.GoogleRoadmap:
                    return $"https://maps.googleapis.com/maps/api/staticmap?center={centerLat:F6},{centerLon:F6}&zoom={z}&size=512x512&maptype=roadmap&key={googleMapsApiKey}";
                case MapOverlayProvider.GoogleSatellite:
                    return $"https://maps.googleapis.com/maps/api/staticmap?center={centerLat:F6},{centerLon:F6}&zoom={z}&size=512x512&maptype=hybrid&key={googleMapsApiKey}";
                case MapOverlayProvider.CartoDark:
                    return $"https://a.basemaps.cartocdn.com/dark_all/{z}/{tx}/{ty}.png";
                default:
                    return $"https://tile.openstreetmap.org/{z}/{tx}/{ty}.png";
            }
        }
    }
}
