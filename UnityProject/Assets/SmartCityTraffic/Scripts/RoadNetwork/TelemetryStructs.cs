using System;

namespace SmartCityTraffic.RoadNetwork
{
    [Serializable]
    public struct DetectorTelemetry
    {
        public string laneId;
        public int queueCount;
        public int totalVehicleCount;
        public float queuePcu;
        public float totalPcu;
        public float occupancy;
        public float arrivalRateVehPerSec;
        public float timeSinceLastDetection;
        public float maxWaitSeconds;
        public float cumulativeWaitSeconds;
        public int platoonCount;
        public float platoonPcu;
        public float platoonEtaSeconds;
        public bool hasEmergencyVehicle;
        public bool hasBusPriority;
    }

    [Serializable]
    public struct NeighborMessage
    {
        public string senderNodeId;
        public string targetNodeId;
        public NeighborMessageType messageType;
        public float timestamp;
        public string targetApproachOrLaneId;
        public int platoonSize;
        public float platoonPcu;
        public float platoonEtaSeconds;
        public float downstreamOccupancy;
        public float backpressureValue;
        public float roundaboutThrottleFactor;
        public string summary;
    }

    [Serializable]
    public struct PhaseStatusSnapshot
    {
        public string nodeId;
        public int activePhaseIndex;
        public string activePhaseId;
        public string activePhaseName;
        public SignalAspect activeAspect;
        public float phaseElapsedSeconds;
        public float remainingOrTargetSeconds;
        public bool isExtending;
        public float activeDemandScore;
        public ControlMode controlMode;
    }

    [Serializable]
    public struct SimulationMetricsSnapshot
    {
        public int activeVehicleCount;
        public int completedVehicleCount;
        public int totalSpawnedCount;
        public float throughputVehiclesPerMinute;
        public float throughputPcuPerMinute;
        public float averageWaitSeconds;
        public float averageDelayPerPcuSeconds;
        public float maxWaitSeconds;
        public float averageSpeedMps;
        public float simulatedTimeSeconds;
        public int spillbackEvents;
        public ControlMode activeControlMode;
        public SimulationScenario activeScenario;
    }
}
