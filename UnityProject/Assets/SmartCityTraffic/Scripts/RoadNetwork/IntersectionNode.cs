using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [DisallowMultipleComponent]
    public class IntersectionNode : MonoBehaviour
    {
        [Header("Identity & Geometry")]
        public string nodeId;
        public string displayName;
        public bool isLandmark;
        public IntersectionType intersectionType;
        public Vector3 centerPosition;
        public float clearanceRadius = 12.5f;
        public bool isSignalized = true;

        [Header("Connected Lanes & Connectors")]
        public List<LaneSegment> incomingLanes = new List<LaneSegment>();
        public List<LaneSegment> outgoingLanes = new List<LaneSegment>();
        public List<JunctionConnector> connectors = new List<JunctionConnector>();
        public RoundaboutRing roundaboutRing;

        [Header("Live Neighbor Messages (Networked Smart Mode)")]
        [SerializeField] private List<NeighborMessage> latestIncomingMessages = new List<NeighborMessage>();
        [SerializeField] private List<NeighborMessage> latestOutgoingMessages = new List<NeighborMessage>();

        public IReadOnlyList<NeighborMessage> LatestIncomingMessages => latestIncomingMessages;
        public IReadOnlyList<NeighborMessage> LatestOutgoingMessages => latestOutgoingMessages;

        public void GetConnectorsFrom(LaneSegment incomingLane, List<JunctionConnector> results)
        {
            results.Clear();
            if (incomingLane == null)
            {
                return;
            }

            for (int i = 0; i < connectors.Count; i++)
            {
                JunctionConnector c = connectors[i];
                if (c != null && c.incomingLane == incomingLane)
                {
                    results.Add(c);
                }
            }
        }

        public void GetConnectorsTo(LaneSegment outgoingLane, List<JunctionConnector> results)
        {
            results.Clear();
            if (outgoingLane == null)
            {
                return;
            }

            for (int i = 0; i < connectors.Count; i++)
            {
                JunctionConnector c = connectors[i];
                if (c != null && c.outgoingLane == outgoingLane)
                {
                    results.Add(c);
                }
            }
        }

        public void SetNeighborMessages(IReadOnlyList<NeighborMessage> incoming, IReadOnlyList<NeighborMessage> outgoing)
        {
            latestIncomingMessages.Clear();
            if (incoming != null)
            {
                for (int i = 0; i < incoming.Count; i++)
                {
                    latestIncomingMessages.Add(incoming[i]);
                }
            }

            latestOutgoingMessages.Clear();
            if (outgoing != null)
            {
                for (int i = 0; i < outgoing.Count; i++)
                {
                    latestOutgoingMessages.Add(outgoing[i]);
                }
            }
        }

        public void ClearNeighborMessages()
        {
            latestIncomingMessages.Clear();
            latestOutgoingMessages.Clear();
        }
    }
}
