namespace SmartCityTraffic.RoadNetwork
{
    /// <summary>
    /// Minimal vehicle telemetry interface consumed by RoadNetwork components
    /// (LaneSegment, LoopDetector, RoundaboutRing) without depending on TrafficAI.
    /// </summary>
    public interface IRoadVehicle
    {
        int VehicleId { get; }
        float DistanceAlongLane { get; }
        float Speed { get; }
        float Length { get; }
        float WaitSeconds { get; }
        bool IsStopped { get; }
        LaneSegment CurrentLane { get; }
    }

    /// <summary>
    /// Optional extended vehicle interface exposing the vehicle's upcoming junction connector
    /// so signal controllers can evaluate movement-specific demand and head-of-lane blockage
    /// on shared lanes without introducing a RoadNetwork -> TrafficAI dependency.
    /// </summary>
    public interface IRoutedRoadVehicle : IRoadVehicle
    {
        JunctionConnector UpcomingConnector { get; }
    }

    /// <summary>
    /// Optional IRC:106 PCU and priority vehicle telemetry interface (Ambulance EVP / BMTC Bus TSP).
    /// </summary>
    public interface IPriorityRoadVehicle : IRoutedRoadVehicle
    {
        float PcuWeight { get; }
        bool IsEmergencyPriority { get; }
        bool IsBusPriority { get; }
    }

    /// <summary>
    /// Safe fallback helpers for IRC:106 PCU and priority extraction so legacy test mocks
    /// implementing only IRoadVehicle / IRoutedRoadVehicle remain 100% compatible.
    /// </summary>
    public static class RoadVehicleExtensions
    {
        public static float GetPcuWeight(IRoadVehicle vehicle)
        {
            if (vehicle == null)
            {
                return 0f;
            }

            if (vehicle is IPriorityRoadVehicle pv)
            {
                return pv.PcuWeight > 0f ? pv.PcuWeight : 1.0f;
            }

            float len = vehicle.Length;
            if (len < 2.4f) return 0.50f;   // Two-wheeler
            if (len < 3.4f) return 0.75f;   // Auto-rickshaw
            if (len < 6.5f) return 1.00f;   // Car / Cab / Sedan
            return 2.50f;                   // BMTC Bus / Heavy vehicle
        }

        public static bool IsEmergency(IRoadVehicle vehicle)
        {
            return vehicle is IPriorityRoadVehicle pv && pv.IsEmergencyPriority;
        }

        public static bool IsBus(IRoadVehicle vehicle)
        {
            return vehicle is IPriorityRoadVehicle pv && pv.IsBusPriority;
        }
    }
}
