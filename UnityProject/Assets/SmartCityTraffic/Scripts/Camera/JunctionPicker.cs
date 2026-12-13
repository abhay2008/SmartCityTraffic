using UnityEngine;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.CameraSystem
{
    [DisallowMultipleComponent]
    public class JunctionPicker : MonoBehaviour
    {
        public string nodeId;
        public IntersectionNode node;

        private void Awake()
        {
            EnsureNodeResolved();
        }

        public void Configure(string junctionId, IntersectionNode intersectionNode)
        {
            nodeId = junctionId;
            node = intersectionNode;
            if (string.IsNullOrEmpty(nodeId) && node != null)
            {
                nodeId = node.nodeId;
            }
        }

        public void EnsureNodeResolved()
        {
            if (node == null)
            {
                node = GetComponentInParent<IntersectionNode>();
            }

            if (string.IsNullOrEmpty(nodeId) && node != null)
            {
                nodeId = node.nodeId;
            }
        }
    }
}
