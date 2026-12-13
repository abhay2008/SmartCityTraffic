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
}
