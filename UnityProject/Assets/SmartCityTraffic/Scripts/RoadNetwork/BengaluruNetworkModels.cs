using System;
using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [Serializable]
    public class BengaluruPointXZ
    {
        public float x;
        public float z;

        public Vector3 ToVector3(float y = 0f) => new Vector3(x, y, z);
    }

    [Serializable]
    public class BengaluruMetaData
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
    public class BengaluruNodeData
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
    public class BengaluruRoadData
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
        public List<BengaluruPointXZ> points = new List<BengaluruPointXZ>();
    }

    [Serializable]
    public class BengaluruParkData
    {
        public string name;
        public List<BengaluruPointXZ> points = new List<BengaluruPointXZ>();
    }

    [Serializable]
    public class BengaluruNetworkData
    {
        public BengaluruMetaData meta;
        public List<BengaluruNodeData> nodes = new List<BengaluruNodeData>();
        public List<BengaluruRoadData> roads = new List<BengaluruRoadData>();
        public List<BengaluruParkData> parks = new List<BengaluruParkData>();
    }
}
