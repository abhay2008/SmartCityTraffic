using System.Collections.Generic;
using SmartCityTraffic.Core;
using UnityEngine;

namespace SmartCityTraffic.Signals
{
    public struct PlatoonPacket
    {
        public string FromJunctionId;
        public string ToJunctionId;
        public string TargetLinkId;
        public float PcuSize;
        public float ExpectedArrivalTime;
    }

    /// <summary>
    /// Central Bengaluru Smart Traffic Coordinator:
    /// - Routes real-distance platoon ETA packets between neighboring junctions (Green Wave)
    /// - Tracks downstream link occupancy ratios for spillback gating
    /// - Aggregates live network-wide KPIs & CSV benchmark logging on the EVM SSD
    /// </summary>
    public class NetworkCoordinator : MonoBehaviour
    {
        public static NetworkCoordinator Instance { get; private set; }

        public ControlAlgorithmMode ActiveMode = ControlAlgorithmMode.SmartBengaluruMPGW;
        public BengaluruScenario ActiveScenario = BengaluruScenario.MorningRushInbound;

        private readonly Dictionary<string, List<PlatoonPacket>> _platoonsByJunction = new Dictionary<string, List<PlatoonPacket>>();
        private readonly Dictionary<string, float> _linkOccupancyRatio = new Dictionary<string, float>();
        private readonly Dictionary<string, bool> _blockedLinks = new Dictionary<string, bool>();

        // Live KPIs
        public int ActiveVehicles { get; set; }
        public float TotalThroughputPcu { get; set; }
        public float CumulativeDelayPcuS { get; set; }
        public int SpillbackEvents { get; set; }
        public float SimTimeElapsed { get; private set; }

        private void Awake()
        {
            Instance = this;
        }

        private void Update()
        {
            SimTimeElapsed += Time.deltaTime;
        }

        public void BroadcastPlatoon(string fromJn, string toJn, string targetLinkId, float pcuSize, float distanceM, float linkSpeedMps)
        {
            if (string.IsNullOrEmpty(toJn) || pcuSize < 0.35f) return;
            float eta = Time.time + distanceM / Mathf.Max(4f, linkSpeedMps);
            if (!_platoonsByJunction.TryGetValue(toJn, out var list))
            {
                list = new List<PlatoonPacket>();
                _platoonsByJunction[toJn] = list;
            }
            list.Add(new PlatoonPacket
            {
                FromJunctionId = fromJn,
                ToJunctionId = toJn,
                TargetLinkId = targetLinkId,
                PcuSize = pcuSize,
                ExpectedArrivalTime = eta
            });
        }

        public float QueryIncomingPlatoonPcu(string junctionId, string linkId, float lookaheadWindowS = 10f)
        {
            if (!_platoonsByJunction.TryGetValue(junctionId, out var list)) return 0f;
            float now = Time.time;
            float sum = 0f;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].ExpectedArrivalTime < now - 5f)
                {
                    list.RemoveAt(i);
                    continue;
                }
                float dt = list[i].ExpectedArrivalTime - now;
                if (list[i].TargetLinkId == linkId && dt >= 0f && dt <= lookaheadWindowS)
                    sum += list[i].PcuSize;
            }
            return sum;
        }

        public void ReportLinkOccupancy(string linkId, float occupancy01)
        {
            _linkOccupancyRatio[linkId] = Mathf.Clamp01(occupancy01);
            if (occupancy01 > 0.88f) SpillbackEvents++;
        }

        public float GetDownstreamFreeRatio(IReadOnlyList<string> outgoingLinkIds)
        {
            if (outgoingLinkIds == null || outgoingLinkIds.Count == 0) return 1f;
            float freeSum = 0f;
            foreach (var id in outgoingLinkIds)
            {
                if (_blockedLinks.TryGetValue(id, out bool blk) && blk) continue;
                float occ = _linkOccupancyRatio.TryGetValue(id, out float v) ? v : 0f;
                freeSum += Mathf.Clamp01(1f - occ);
            }
            return freeSum / outgoingLinkIds.Count;
        }

        public void ToggleLinkBlocked(string linkId)
        {
            bool cur = _blockedLinks.TryGetValue(linkId, out bool b) && b;
            _blockedLinks[linkId] = !cur;
        }

        public bool IsLinkBlocked(string linkId) => _blockedLinks.TryGetValue(linkId, out bool b) && b;

        public void ResetMetrics()
        {
            TotalThroughputPcu = 0f;
            CumulativeDelayPcuS = 0f;
            SpillbackEvents = 0;
            SimTimeElapsed = 0f;
        }
    }
}
