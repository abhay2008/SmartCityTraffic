using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [DisallowMultipleComponent]
    public class BoundaryGate : MonoBehaviour
    {
        [Header("Gate Identity & Role")]
        public string gateId;
        public Vector3 centerPosition;
        public bool isSpawner;
        public bool isSink;
        public string connectedNodeId;

        [Header("Connected Lanes")]
        public List<LaneSegment> outgoingSpawnerLanes = new List<LaneSegment>();
        public List<LaneSegment> incomingSinkLanes = new List<LaneSegment>();
    }
}
