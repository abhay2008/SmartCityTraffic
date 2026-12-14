using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.Core
{
    [Serializable]
    public class PointXZ
    {
        public float x;
        public float z;
        public Vector3 ToVector3(float y = 0f) => new Vector3(x, y, z);
    }

    [Serializable]
    public class NetworkMeta
    {
        public string city;
        public string driving_side;
        public double center_lat;
        public double center_lon;
        public float radius_m;
        public string source;
        public string coordinate_system;
    }

    [Serializable]
    public class NetworkNodeData
    {
        public string id;
        public long osm_id;
        public string name;
        public double lat;
        public double lon;
        public float x;
        public float z;
        public string type;
        public int in_degree;
        public int out_degree;
        public bool signalized;
        public bool landmark;
    }

    [Serializable]
    public class NetworkRoadData
    {
        public string id;
        public string name;
        public string highway;
        public bool oneway;
        public bool is_roundabout;
        public int lanes;
        public string from_node;
        public string to_node;
        public float length_m;
        public float speed_limit_kmh;
        public List<PointXZ> points = new List<PointXZ>();
    }

    [Serializable]
    public class NetworkParkData
    {
        public string name;
        public List<PointXZ> points = new List<PointXZ>();
    }

    [Serializable]
    public class BengaluruNetworkData
    {
        public NetworkMeta meta;
        public List<NetworkNodeData> nodes = new List<NetworkNodeData>();
        public List<NetworkRoadData> roads = new List<NetworkRoadData>();
        public List<NetworkParkData> parks = new List<NetworkParkData>();
    }
}
