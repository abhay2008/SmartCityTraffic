using System;
using UnityEngine;

namespace SmartCityTraffic.Core
{
    /// <summary>
    /// Exact local tangent-plane (ENU meters) and Web Mercator Slippy Tile projection
    /// anchored at Central Bengaluru CBD (Anil Kumble Circle / MG Road / Cubbon Park).
    /// 1 Unity unit = 1 real-world meter (X = East, Z = North).
    /// </summary>
    public static class BengaluruGeoProjection
    {
        public const double CenterLat = 12.9742;
        public const double CenterLon = 77.6035;
        private const double EarthRadiusM = 6378137.0;

        public static Vector3 LatLonToUnity(double lat, double lon, float y = 0f)
        {
            double dLat = (lat - CenterLat) * Math.PI / 180.0;
            double dLon = (lon - CenterLon) * Math.PI / 180.0;
            double x = dLon * EarthRadiusM * Math.Cos(CenterLat * Math.PI / 180.0);
            double z = dLat * EarthRadiusM;
            return new Vector3((float)x, y, (float)z);
        }

        public static (double lat, double lon) UnityToLatLon(Vector3 pos)
        {
            double lat = CenterLat + (pos.z / EarthRadiusM) * (180.0 / Math.PI);
            double lon = CenterLon + (pos.x / (EarthRadiusM * Math.Cos(CenterLat * Math.PI / 180.0))) * (180.0 / Math.PI);
            return (lat, lon);
        }

        public static (int tx, int ty) LatLonToTile(double lat, double lon, int zoom)
        {
            double latRad = lat * Math.PI / 180.0;
            int n = 1 << zoom;
            int tx = (int)Math.Floor((lon + 180.0) / 360.0 * n);
            int ty = (int)Math.Floor((1.0 - Math.Log(Math.Tan(latRad) + 1.0 / Math.Cos(latRad)) / Math.PI) / 2.0 * n);
            return (tx, ty);
        }

        public static (double lat, double lon) TileToLatLon(int tx, int ty, int zoom)
        {
            int n = 1 << zoom;
            double lon = tx / (double)n * 360.0 - 180.0;
            double nRad = Math.PI - 2.0 * Math.PI * ty / n;
            double lat = 180.0 / Math.PI * Math.Atan(0.5 * (Math.Exp(nRad) - Math.Exp(-nRad)));
            return (lat, lon);
        }
    }
}
