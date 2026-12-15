namespace SmartCityTraffic.RoadNetwork
{
    public enum TurnType
    {
        Straight = 0,
        Left = 1,
        Right = 2
    }

    public enum SignalAspect
    {
        Red = 0,
        Amber = 1,
        Green = 2
    }

    public enum IntersectionType
    {
        FourWay = 0,
        TJunction = 1,
        Roundabout = 2
    }

    public enum ControlMode
    {
        FixedTime = 0,
        LocalAdaptive = 1,
        NetworkedSmart = 2
    }

    public enum VehicleArchetype
    {
        CompactCar = 0,
        Sedan = 1,
        VanBus = 2
    }

    public enum NeighborMessageType
    {
        PlatoonFeedForward = 0,
        BackpressureReport = 1,
        RoundaboutThrottle = 2
    }
}
