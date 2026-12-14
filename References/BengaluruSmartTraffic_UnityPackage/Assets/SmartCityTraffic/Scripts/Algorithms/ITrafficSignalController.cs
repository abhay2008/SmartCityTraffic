using System.Collections.Generic;

namespace SmartCityTraffic.Algorithms
{
    public struct ApproachSensorState
    {
        public string LinkId;
        public float QueuePcu;              // IRC:106 PCU-weighted queued vehicles
        public float LinkCapacityPcu;       // Physical link storage in PCU
        public float SaturationFlowPcuPerS; // ~0.4167 * lanes
        public float MaxWaitTimeS;          // Longest waiting vehicle on approach
        public float DownstreamFreeRatio;   // 0 = downstream blocked (spillback), 1 = empty
        public float IncomingPlatoonPcu;    // Forecasted platoon arriving within Green Wave window
        public bool HasEmergencyVehicle;    // Ambulance EVP detected on approach
        public bool HasBusPriority;         // BMTC Bus TSP detected on approach
    }

    public struct PhaseEvaluation
    {
        public int PhaseIndex;
        public float Score;
        public string Reason;
    }

    public interface ITrafficSignalController
    {
        string AlgorithmName { get; }
        int SelectNextPhase(
            int currentPhaseIndex,
            float phaseElapsedS,
            IReadOnlyList<IReadOnlyList<ApproachSensorState>> phases,
            out string decisionReason);
    }
}
