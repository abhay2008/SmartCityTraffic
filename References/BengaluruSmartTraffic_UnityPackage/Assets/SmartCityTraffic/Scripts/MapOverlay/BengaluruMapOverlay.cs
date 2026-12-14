using System;
using System.Collections;
using System.IO;
using SmartCityTraffic.Core;
using UnityEngine;
using UnityEngine.Networking;

namespace SmartCityTraffic.MapOverlay
{
    public enum MapOverlayProvider
    {
        Off,
        OsmFallback,
        CartoDark,
        GoogleRoadmap,
        GoogleSatellite
    }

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
    public class BengaluruMapOverlay : MonoBehaviour
    {
        [Header("Overlay Controls")]
        public MapOverlayProvider activeProvider = MapOverlayProvider.OsmFallback;
        [Range(0f, 1f)] public float overlayOpacity = 0.85f;
        public int tileZoom = 16;
        [Tooltip("Tile grid radius around center (3 = 7x7 tiles covering ~3km x 3km).")]
        public int tileRadius = 3;
        public float groundY = -0.15f;

        [Header("API Key (Loaded from config.json on EVM SSD if empty)")]
        public string googleMapsApiKey = "";

        private GameObject _tileRoot;
        private string _cacheRoot;
        private string _projectRootOnSsd;

        private void Start()
        {
            ResolveSsdPathsAndConfig();
            RebuildOverlay();
        }

        private void ResolveSsdPathsAndConfig()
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
                        if (string.IsNullOrEmpty(googleMapsApiKey)) googleMapsApiKey = cfg.googleMapsApiKey;
                        if (cfg.tileZoom >= 14 && cfg.tileZoom <= 18) tileZoom = cfg.tileZoom;
                        _cacheRoot = Path.Combine(_projectRootOnSsd, string.IsNullOrEmpty(cfg.tileCacheSubfolder) ? "TileCache" : cfg.tileCacheSubfolder);
                    }
                }
                catch (Exception ex)
                {
                    Debug.LogWarning($"[BengaluruMapOverlay] Could not parse config.json: {ex.Message}");
                }
            }

            if (string.IsNullOrEmpty(_cacheRoot))
                _cacheRoot = Path.Combine(_projectRootOnSsd, "TileCache");

            Directory.CreateDirectory(_cacheRoot);
        }

        public void SetProvider(MapOverlayProvider provider)
        {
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
            if (_tileRoot == null) return;
            foreach (var r in _tileRoot.GetComponentsInChildren<Renderer>())
            {
                if (r.material != null && r.material.HasProperty("_Color"))
                {
                    Color c = r.material.color;
                    c.a = overlayOpacity;
                    r.material.color = c;
                }
            }
        }

        public void RebuildOverlay()
        {
            StopAllCoroutines();
            if (_tileRoot != null) Destroy(_tileRoot);
            if (activeProvider == MapOverlayProvider.Off) return;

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
                    StartCoroutine(LoadTileQuad(tx, ty, tileZoom, activeProvider));
                }
            }
        }

        private IEnumerator LoadTileQuad(int tx, int ty, int z, MapOverlayProvider provider)
        {
            // Compute exact real-world meter bounds of this tile
            var (latNW, lonNW) = BengaluruGeoProjection.TileToLatLon(tx, ty, z);
            var (latSE, lonSE) = BengaluruGeoProjection.TileToLatLon(tx + 1, ty + 1, z);

            Vector3 nw = BengaluruGeoProjection.LatLonToUnity(latNW, lonNW, groundY);
            Vector3 se = BengaluruGeoProjection.LatLonToUnity(latSE, lonSE, groundY);
            Vector3 center = (nw + se) * 0.5f;
            float widthM = Mathf.Abs(se.x - nw.x);
            float heightM = Mathf.Abs(nw.z - se.z);

            string cacheFile = Path.Combine(_cacheRoot, $"{provider}_{z}_{tx}_{ty}.png");
            Texture2D tex = null;

            if (File.Exists(cacheFile))
            {
                byte[] bytes = File.ReadAllBytes(cacheFile);
                tex = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                tex.LoadImage(bytes);
            }
            else
            {
                string url = BuildTileUrl(provider, tx, ty, z, (latNW + latSE) * 0.5, (lonNW + lonSE) * 0.5);
                using (UnityWebRequest req = UnityWebRequestTexture.GetTexture(url))
                {
                    req.SetRequestHeader("User-Agent", "SmartCityBengaluruUnitySim/1.0");
                    yield return req.SendWebRequest();
                    if (req.result == UnityWebRequest.Result.Success)
                    {
                        tex = DownloadHandlerTexture.GetContent(req);
                        try { File.WriteAllBytes(cacheFile, tex.EncodeToPNG()); } catch { }
                    }
                    else
                    {
                        yield break;
                    }
                }
            }

            if (tex == null || _tileRoot == null) yield break;
            tex.wrapMode = TextureWrapMode.Clamp;

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = $"Tile_{z}_{tx}_{ty}";
            quad.transform.SetParent(_tileRoot.transform, false);
            quad.transform.position = center;
            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(widthM, heightM, 1f);
            Destroy(quad.GetComponent<Collider>());

            Shader sh = Shader.Find("Universal Render Pipeline/Unlit") ?? Shader.Find("Unlit/Transparent") ?? Shader.Find("Standard");
            Material mat = new Material(sh);
            mat.mainTexture = tex;
            mat.color = new Color(1f, 1f, 1f, overlayOpacity);
            quad.GetComponent<Renderer>().material = mat;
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
