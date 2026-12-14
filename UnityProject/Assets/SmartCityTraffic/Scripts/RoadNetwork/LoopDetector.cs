using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [DisallowMultipleComponent]
    public class LoopDetector : MonoBehaviour
    {
        [Header("Target Lane & Zone Configuration")]
        public LaneSegment laneSegment;
        public float stopLineWindowMeters = 28.0f;
        public float upstreamWindowStartOffset = 45.0f;
        public float upstreamWindowEndOffset = 20.0f;
        public float emaWindowSeconds = 6.0f;
        public float maxArrivalRateVehPerSec = 1.5f;
        public float queuedSpeedThreshold = 1.5f;

        private DetectorTelemetry _telemetry;
        private bool _hasOverrideTelemetry;
        private DetectorTelemetry _overrideTelemetry;

        private float _emaArrivalRate;
        private float _timeSinceLastDetection = 10.0f;
        private HashSet<int> _prevUpstreamVehicleIds = new HashSet<int>();
        private HashSet<int> _currUpstreamVehicleIds = new HashSet<int>();

        public bool HasOverrideTelemetry => _hasOverrideTelemetry;

        public void ResetDetector()
        {
            _emaArrivalRate = 0f;
            _timeSinceLastDetection = 10.0f;
            _prevUpstreamVehicleIds.Clear();
            _currUpstreamVehicleIds.Clear();
            _hasOverrideTelemetry = false;
            _overrideTelemetry = default;
            _telemetry = new DetectorTelemetry
            {
                laneId = laneSegment != null ? laneSegment.laneId : string.Empty,
                timeSinceLastDetection = _timeSinceLastDetection,
                platoonEtaSeconds = 999f
            };
        }

        public void SetOverrideTelemetry(DetectorTelemetry? overrideTelemetry)
        {
            if (overrideTelemetry.HasValue)
            {
                _hasOverrideTelemetry = true;
                _overrideTelemetry = overrideTelemetry.Value;
                if (string.IsNullOrEmpty(_overrideTelemetry.laneId) && laneSegment != null)
                {
                    _overrideTelemetry.laneId = laneSegment.laneId;
                }
            }
            else
            {
                _hasOverrideTelemetry = false;
                _overrideTelemetry = default;
            }
        }

        public DetectorTelemetry GetTelemetry()
        {
            if (_hasOverrideTelemetry)
            {
                return _overrideTelemetry;
            }

            if (string.IsNullOrEmpty(_telemetry.laneId) && laneSegment != null)
            {
                _telemetry.laneId = laneSegment.laneId;
            }

            return _telemetry;
        }

        public void StepDetector(float dt)
        {
            if (_hasOverrideTelemetry || laneSegment == null)
            {
                return;
            }

            float length = laneSegment.TotalLength;
            float stopStart = Mathf.Max(0f, length - stopLineWindowMeters);
            float stopZoneLen = Mathf.Max(1.0f, length - stopStart);

            float upStart = Mathf.Max(0f, length - upstreamWindowStartOffset);
            float upEnd = Mathf.Max(0f, length - upstreamWindowEndOffset);

            IReadOnlyList<IRoadVehicle> vehicles = laneSegment.Vehicles;
            int totalCount = vehicles.Count;
            int queueCount = 0;
            float queuePcu = 0f;
            float totalPcu = 0f;
            float stopOccupiedMeters = 0f;
            float maxWait = 0f;
            float cumulativeWait = 0f;
            bool anyInStopZone = false;
            int newUpstreamArrivals = 0;
            int platoonCount = 0;
            float platoonPcu = 0f;
            float minPlatoonEta = 999f;
            bool hasEmergency = false;
            bool hasBus = false;

            _currUpstreamVehicleIds.Clear();

            for (int i = 0; i < totalCount; i++)
            {
                IRoadVehicle v = vehicles[i];
                if (v == null)
                {
                    continue;
                }

                float pcu = RoadVehicleExtensions.GetPcuWeight(v);
                totalPcu += pcu;
                if (RoadVehicleExtensions.IsEmergency(v))
                {
                    hasEmergency = true;
                }
                if (RoadVehicleExtensions.IsBus(v))
                {
                    hasBus = true;
                }

                float dist = v.DistanceAlongLane;

                if (dist >= stopStart && dist <= length + 0.5f)
                {
                    anyInStopZone = true;
                    stopOccupiedMeters += v.Length + 1.8f;

                    if (v.Speed <= queuedSpeedThreshold || v.IsStopped)
                    {
                        queueCount++;
                        queuePcu += pcu;
                        maxWait = Mathf.Max(maxWait, v.WaitSeconds);
                        cumulativeWait += v.WaitSeconds;
                    }
                }

                if (upEnd > upStart && dist >= upStart && dist <= upEnd)
                {
                    int id = v.VehicleId;
                    _currUpstreamVehicleIds.Add(id);
                    if (dt > 0f && !_prevUpstreamVehicleIds.Contains(id))
                    {
                        newUpstreamArrivals++;
                    }
                }

                if (dist < length - 8.0f && v.Speed > 1.0f)
                {
                    platoonCount++;
                    platoonPcu += pcu;
                    float eta = (length - dist) / Mathf.Max(v.Speed, 2.0f);
                    if (eta < minPlatoonEta)
                    {
                        minPlatoonEta = eta;
                    }
                }
            }

            HashSet<int> tmp = _prevUpstreamVehicleIds;
            _prevUpstreamVehicleIds = _currUpstreamVehicleIds;
            _currUpstreamVehicleIds = tmp;

            if (anyInStopZone)
            {
                _timeSinceLastDetection = 0f;
            }
            else if (dt > 0f)
            {
                _timeSinceLastDetection += dt;
            }

            if (dt > 0f)
            {
                float window = Mathf.Max(1.0f, emaWindowSeconds);
                float decay = Mathf.Exp(-dt / window);
                _emaArrivalRate = Mathf.Clamp(_emaArrivalRate * decay + newUpstreamArrivals / window, 0f, maxArrivalRateVehPerSec);
            }

            _telemetry = new DetectorTelemetry
            {
                laneId = laneSegment.laneId,
                queueCount = queueCount,
                totalVehicleCount = totalCount,
                queuePcu = queuePcu,
                totalPcu = totalPcu,
                occupancy = Mathf.Clamp01(stopOccupiedMeters / stopZoneLen),
                arrivalRateVehPerSec = _emaArrivalRate,
                timeSinceLastDetection = _timeSinceLastDetection,
                maxWaitSeconds = maxWait,
                cumulativeWaitSeconds = cumulativeWait,
                platoonCount = platoonCount,
                platoonPcu = platoonPcu,
                platoonEtaSeconds = platoonCount > 0 ? minPlatoonEta : 999f,
                hasEmergencyVehicle = hasEmergency,
                hasBusPriority = hasBus
            };
        }
    }
}
