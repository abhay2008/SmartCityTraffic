using SmartCityTraffic.Core;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;
using UnityEngine;

namespace SmartCityTraffic.TrafficAI
{
    /// <summary>
    /// Left-Hand Traffic (LHT) vehicle agent with IDM-inspired car-following,
    /// IRC:106 PCU reporting to virtual junction loop detectors, and platoon Green Wave emission.
    /// </summary>
    public class LHTVehicleAgent : MonoBehaviour
    {
        public VehicleSpec Spec;
        public DirectedLinkRuntime CurrentLink;
        public float CurrentSpeed { get; private set; }
        public float WaitTimeOnLink { get; private set; }

        private int _wpIndex = 1;
        private float _scenarioSpeedScale = 1f;

        public void Initialize(VehicleSpec spec, DirectedLinkRuntime startLink)
        {
            Spec = spec;
            CurrentLink = startLink;
            _wpIndex = 1;
            CurrentSpeed = spec.MaxSpeedMps * 0.5f;
            if (startLink.WaypointsLHT.Count > 0)
                transform.position = startLink.WaypointsLHT[0] + Vector3.up * (spec.HeightM * 0.5f);
        }

        private void Update()
        {
            if (CurrentLink == null || CurrentLink.WaypointsLHT.Count < 2)
            {
                Destroy(gameObject);
                return;
            }

            var coord = NetworkCoordinator.Instance;
            _scenarioSpeedScale = (coord != null && coord.ActiveScenario == BengaluruScenario.RainSlowdown) ? 0.65f : 1f;

            Vector3 target = CurrentLink.WaypointsLHT[_wpIndex] + Vector3.up * (Spec.HeightM * 0.5f);
            Vector3 toTarget = target - transform.position;
            float distToWp = toTarget.magnitude;

            bool isLastSegment = _wpIndex >= CurrentLink.WaypointsLHT.Count - 1;
            bool mustStop = false;

            // Check signal at downstream junction when approaching stop line (within 14m)
            if (isLastSegment && distToWp < 14f && distToWp > 2.5f)
            {
                if (BengaluruRoadNetwork.Instance.JunctionsByNodeId.TryGetValue(CurrentLink.ToNodeId, out var jc))
                {
                    if (!jc.IsLinkGreen(CurrentLink.LinkId))
                        mustStop = true;
                }
                if (coord != null && coord.IsLinkBlocked(CurrentLink.LinkId))
                    mustStop = true;
            }

            // Simple forward raycast for safe LHT car-following
            if (!mustStop && Physics.Raycast(transform.position, transform.forward, out RaycastHit hit, Spec.LengthM + 4.5f))
            {
                if (hit.collider.GetComponent<LHTVehicleAgent>() != null)
                    mustStop = true;
            }

            float desiredSpeed = mustStop ? 0f : Mathf.Min(Spec.MaxSpeedMps, CurrentLink.SpeedLimitMps) * _scenarioSpeedScale;
            float accel = desiredSpeed > CurrentSpeed ? Spec.AccelMps2 : -Spec.AccelMps2 * 2.4f;
            CurrentSpeed = Mathf.Clamp(CurrentSpeed + accel * Time.deltaTime, 0f, desiredSpeed > 0 ? desiredSpeed : CurrentSpeed);

            if (CurrentSpeed < 0.8f)
            {
                WaitTimeOnLink += Time.deltaTime;
                if (coord != null) coord.CumulativeDelayPcuS += Spec.PcuWeight * Time.deltaTime;
            }

            if (distToWp > 0.25f)
            {
                Vector3 dir = toTarget.normalized;
                transform.position += dir * (CurrentSpeed * Time.deltaTime);
                transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(dir, Vector3.up), 10f * Time.deltaTime);
            }

            if (distToWp <= 1.2f)
            {
                if (!isLastSegment)
                {
                    _wpIndex++;
                }
                else
                {
                    AdvanceToNextLink();
                }
            }
        }

        private void AdvanceToNextLink()
        {
            var net = BengaluruRoadNetwork.Instance;
            var coord = NetworkCoordinator.Instance;

            if (!net.OutgoingLinks.TryGetValue(CurrentLink.ToNodeId, out var outs) || outs.Count == 0)
            {
                if (coord != null) coord.TotalThroughputPcu += Spec.PcuWeight;
                Destroy(gameObject);
                return;
            }

            var nextLink = outs[Random.Range(0, outs.Count)];
            if (coord != null)
            {
                coord.TotalThroughputPcu += Spec.PcuWeight * 0.25f;
                // Broadcast platoon ETA packet to downstream signalized junction (Green Wave)
                if (net.JunctionsByNodeId.ContainsKey(nextLink.ToNodeId))
                {
                    coord.BroadcastPlatoon(CurrentLink.ToNodeId, nextLink.ToNodeId, nextLink.LinkId,
                        Spec.PcuWeight, nextLink.LengthM, nextLink.SpeedLimitMps);
                }
            }

            CurrentLink = nextLink;
            _wpIndex = 1;
            WaitTimeOnLink = 0f;
        }
    }
}
