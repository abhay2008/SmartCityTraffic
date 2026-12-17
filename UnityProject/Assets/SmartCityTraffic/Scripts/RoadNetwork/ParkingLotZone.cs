using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace SmartCityTraffic.RoadNetwork
{
    [Serializable]
    public struct ParkingStallSlot
    {
        public Vector3 worldPosition;
        public Quaternion worldRotation;
        public Vector3 aisleApproachPosition;
    }

    /// <summary>
    /// Lightweight kinematic parking lot descriptor & stall reservation manager.
    /// Populated at scene build time by ProceduralStreetscapeMeshBuilder and queried
    /// at runtime by VehicleAgent so cars can turn off the road, park, dwell, and rejoin traffic.
    /// </summary>
    [DisallowMultipleComponent]
    [NoAutoStaticsCleanup]
    public class ParkingLotZone : MonoBehaviour
    {
        private static readonly List<ParkingLotZone> ActiveLots = new List<ParkingLotZone>(32);

        [Header("Road Connection")]
        public string lotId;
        public string connectedLaneId;
        public float laneEntryDistance;
        public Vector3 roadConnectionPoint;
        public Vector3 drivewayEntrancePoint;
        public Vector3 aisleCenterPoint;

        [Header("Smooth Spline Driveway Paths")]
        public List<Vector3> entryCurvePoints = new List<Vector3>(16);
        public List<Vector3> exitCurvePoints = new List<Vector3>(16);

        [Header("Available Dynamic Stalls")]
        public List<ParkingStallSlot> openStalls = new List<ParkingStallSlot>(12);

        private readonly Dictionary<int, int> _stallOccupantVehicleId = new Dictionary<int, int>(8);
        private int _drivewayOccupantVehicleId = -1;
        private int _exitRequestVehicleId = -1;
        private int _entryRequestVehicleId = -1;

        public static IReadOnlyList<ParkingLotZone> AllActiveLots => ActiveLots;
        public bool HasActiveExitRequest => _exitRequestVehicleId >= 0;
        public bool HasActiveEntryRequest => _entryRequestVehicleId >= 0;
        public int ExitRequestVehicleId => _exitRequestVehicleId;
        public int EntryRequestVehicleId => _entryRequestVehicleId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearStaticRegistry()
        {
            ActiveLots.Clear();
        }

        private void Awake()
        {
            _stallOccupantVehicleId.Clear();
            _drivewayOccupantVehicleId = -1;
            _exitRequestVehicleId = -1;
            _entryRequestVehicleId = -1;
        }

        private void OnEnable()
        {
            _stallOccupantVehicleId.Clear();
            _drivewayOccupantVehicleId = -1;
            _exitRequestVehicleId = -1;
            _entryRequestVehicleId = -1;
            if (!ActiveLots.Contains(this))
            {
                ActiveLots.Add(this);
            }
        }

        private void OnDisable()
        {
            ActiveLots.Remove(this);
            _stallOccupantVehicleId.Clear();
            _drivewayOccupantVehicleId = -1;
            _exitRequestVehicleId = -1;
            _entryRequestVehicleId = -1;
        }

        public void SetExitRequest(int vehicleId)
        {
            _exitRequestVehicleId = vehicleId;
        }

        public void ClearExitRequest(int vehicleId)
        {
            if (_exitRequestVehicleId == vehicleId)
            {
                _exitRequestVehicleId = -1;
            }
        }

        public void SetEntryRequest(int vehicleId)
        {
            _entryRequestVehicleId = vehicleId;
        }

        public void ClearEntryRequest(int vehicleId)
        {
            if (_entryRequestVehicleId == vehicleId)
            {
                _entryRequestVehicleId = -1;
            }
        }

        public bool IsDrivewayFreeFor(int vehicleId)
        {
            return _drivewayOccupantVehicleId < 0 || _drivewayOccupantVehicleId == vehicleId;
        }

        public bool TryAcquireDriveway(int vehicleId)
        {
            if (_drivewayOccupantVehicleId < 0 || _drivewayOccupantVehicleId == vehicleId)
            {
                _drivewayOccupantVehicleId = vehicleId;
                return true;
            }
            return false;
        }

        public void ReleaseDriveway(int vehicleId)
        {
            if (_drivewayOccupantVehicleId == vehicleId)
            {
                _drivewayOccupantVehicleId = -1;
            }
            ClearExitRequest(vehicleId);
            ClearEntryRequest(vehicleId);
        }

        /// <summary>
        /// Checks if any parking lot ahead on the given lane currently has a vehicle requesting
        /// courtesy yield to exit onto or enter from the road.
        /// </summary>
        public static bool TryFindActiveCourtesyLotOnLane(
            string laneId,
            int queryingVehicleId,
            float currentDistanceAlongLane,
            float queryingVehicleHalfLength,
            float maxLookaheadMeters,
            out ParkingLotZone courtesyLot,
            out float yieldStopGap)
        {
            courtesyLot = null;
            yieldStopGap = float.PositiveInfinity;
            if (string.IsNullOrEmpty(laneId) || ActiveLots.Count == 0)
            {
                return false;
            }

            for (int i = 0; i < ActiveLots.Count; i++)
            {
                ParkingLotZone lot = ActiveLots[i];
                if (lot == null || !lot.isActiveAndEnabled)
                {
                    continue;
                }

                if (!string.Equals(lot.connectedLaneId, laneId, StringComparison.Ordinal))
                {
                    continue;
                }

                bool exitWaiting = lot._exitRequestVehicleId >= 0 && lot._exitRequestVehicleId != queryingVehicleId;
                bool entryActive = lot._entryRequestVehicleId >= 0 && lot._entryRequestVehicleId != queryingVehicleId;
                if (!exitWaiting && !entryActive)
                {
                    continue;
                }

                // Stop cleanly upstream of the driveway mouth so exiting/entering cars have full turning clearance
                float yieldAnchorDist = exitWaiting
                    ? lot.laneEntryDistance - 1.2f
                    : lot.laneEntryDistance - 2.6f;
                float stopGap = (yieldAnchorDist - currentDistanceAlongLane) - queryingVehicleHalfLength;
                if (stopGap >= -0.30f && stopGap <= maxLookaheadMeters && stopGap < yieldStopGap)
                {
                    yieldStopGap = stopGap;
                    courtesyLot = lot;
                }
            }

            return courtesyLot != null;
        }

        public bool HasFreeStall()
        {
            return openStalls != null && _stallOccupantVehicleId.Count < openStalls.Count;
        }

        public bool TryReserveStall(int vehicleId, out int stallIndex, out ParkingStallSlot slot)
        {
            stallIndex = -1;
            slot = default;
            if (openStalls == null || openStalls.Count == 0)
            {
                return false;
            }

            // Pick a free stall using a deterministic spread based on vehicleId
            int count = openStalls.Count;
            int start = Mathf.Abs(vehicleId) % count;
            for (int offset = 0; offset < count; offset++)
            {
                int idx = (start + offset) % count;
                if (!_stallOccupantVehicleId.ContainsKey(idx))
                {
                    _stallOccupantVehicleId[idx] = vehicleId;
                    stallIndex = idx;
                    slot = openStalls[idx];
                    return true;
                }
            }

            return false;
        }

        public void ReleaseStall(int stallIndex, int vehicleId)
        {
            if (_stallOccupantVehicleId.TryGetValue(stallIndex, out int occ) && occ == vehicleId)
            {
                _stallOccupantVehicleId.Remove(stallIndex);
            }
        }

        public static bool TryFindAvailableLotOnLane(
            string laneId,
            float currentDistanceAlongLane,
            float triggerWindowMeters,
            out ParkingLotZone foundLot)
        {
            foundLot = null;
            if (string.IsNullOrEmpty(laneId))
            {
                return false;
            }

            if (ActiveLots.Count == 0 && !Application.isPlaying)
            {
                ParkingLotZone[] sceneLots = UnityEngine.Object.FindObjectsByType<ParkingLotZone>();
                for (int i = 0; i < sceneLots.Length; i++)
                {
                    if (sceneLots[i] != null && !ActiveLots.Contains(sceneLots[i]))
                    {
                        ActiveLots.Add(sceneLots[i]);
                    }
                }
            }

            if (ActiveLots.Count == 0)
            {
                return false;
            }

            float bestDelta = float.MaxValue;
            for (int i = 0; i < ActiveLots.Count; i++)
            {
                ParkingLotZone lot = ActiveLots[i];
                if (lot == null || !lot.isActiveAndEnabled)
                {
                    continue;
                }

                if (!string.Equals(lot.connectedLaneId, laneId, StringComparison.Ordinal))
                {
                    continue;
                }

                if (!lot.HasFreeStall())
                {
                    continue;
                }

                float delta = lot.laneEntryDistance - currentDistanceAlongLane;
                if (delta >= -1.5f && delta <= triggerWindowMeters && delta < bestDelta)
                {
                    bestDelta = delta;
                    foundLot = lot;
                }
            }

            return foundLot != null;
        }
    }
}
