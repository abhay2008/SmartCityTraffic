using System.Collections.Generic;

namespace SmartCityTraffic.Algorithms
{
    /// <summary>
    /// Static round-robin baseline (representative of legacy fixed-timer Bengaluru signals).
    /// </summary>
    public class FixedTimeController : ITrafficSignalController
    {
        public string AlgorithmName => "Fixed-Time Baseline (30s/phase)";
        public float FixedGreenDurationS = 30f;

        public int SelectNextPhase(
            int currentPhaseIndex,
            float phaseElapsedS,
            IReadOnlyList<IReadOnlyList<ApproachSensorState>> phases,
            out string decisionReason)
        {
            if (phases == null || phases.Count <= 1)
            {
                decisionReason = "Single phase";
                return 0;
            }
            if (phaseElapsedS >= FixedGreenDurationS)
            {
                decisionReason = $"Fixed {FixedGreenDurationS:F0}s elapsed";
                return (currentPhaseIndex + 1) % phases.Count;
            }
            decisionReason = $"Holding fixed green ({FixedGreenDurationS - phaseElapsedS:F0}s rem)";
            return currentPhaseIndex;
        }
    }
}
