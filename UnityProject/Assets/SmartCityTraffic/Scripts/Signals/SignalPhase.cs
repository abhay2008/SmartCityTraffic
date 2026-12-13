using System;
using System.Collections.Generic;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    [Serializable]
    public class SignalPhase
    {
        public string phaseId;
        public string phaseName;
        public List<JunctionConnector> allowedConnectors = new List<JunctionConnector>();
        public List<LaneSegment> servedIncomingLanes = new List<LaneSegment>();
        public float fixedGreenDuration = 16.0f;
        public float minGreen = 5.0f;
        public float maxGreen = 28.0f;

        public bool ContainsConnector(JunctionConnector connector)
        {
            if (connector == null || allowedConnectors == null)
            {
                return false;
            }

            for (int i = 0; i < allowedConnectors.Count; i++)
            {
                if (allowedConnectors[i] == connector)
                {
                    return true;
                }
            }

            return false;
        }

        public bool ServesLane(LaneSegment lane)
        {
            if (lane == null || servedIncomingLanes == null)
            {
                return false;
            }

            for (int i = 0; i < servedIncomingLanes.Count; i++)
            {
                if (servedIncomingLanes[i] == lane)
                {
                    return true;
                }
            }

            return false;
        }

        public void RebuildServedIncomingLanes()
        {
            if (servedIncomingLanes == null)
            {
                servedIncomingLanes = new List<LaneSegment>();
            }
            else
            {
                servedIncomingLanes.Clear();
            }

            if (allowedConnectors == null)
            {
                return;
            }

            for (int i = 0; i < allowedConnectors.Count; i++)
            {
                JunctionConnector c = allowedConnectors[i];
                if (c != null && c.incomingLane != null && !servedIncomingLanes.Contains(c.incomingLane))
                {
                    servedIncomingLanes.Add(c.incomingLane);
                }
            }
        }
    }
}
