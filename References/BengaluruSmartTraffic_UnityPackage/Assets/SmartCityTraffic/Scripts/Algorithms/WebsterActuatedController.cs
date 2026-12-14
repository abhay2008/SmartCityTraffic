using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.Algorithms
{
    /// <summary>
    /// Local Vehicle-Actuated controller with gap-out and non-linear anti-starvation.
    /// Does not use downstream spillback or upstream platoon Green Wave coordination.
    /// </summary>
    public class WebsterActuatedController : ITrafficSignalController
    {
        public string AlgorithmName => "Local Actuated + Webster Adaptive";
        public float MinGreenS = 8f;
        public float MaxGreenS = 45f;

        public int SelectNextPhase(
            int currentPhaseIndex,
            float phaseElapsedS,
            IReadOnlyList<IReadOnlyList<ApproachSensorState>> phases,
            out string decisionReason)
        {
            if (phases == null || phases.Count <= 1) { decisionReason = "Single phase"; return 0; }
            if (phaseElapsedS < MinGreenS)
            {
                decisionReason = $"Min green ({MinGreenS - phaseElapsedS:F1}s)";
                return currentPhaseIndex;
            }

            float curQ = 0f;
            foreach (var a in phases[currentPhaseIndex]) curQ += a.QueuePcu;

            int bestP = currentPhaseIndex;
            float bestScore = -1f;
            for (int p = 0; p < phases.Count; p++)
            {
                float score = 0f;
                foreach (var a in phases[p])
                {
                    score += a.QueuePcu + 0.04f * Mathf.Pow(a.MaxWaitTimeS, 1.35f);
                }
                if (p == currentPhaseIndex) score *= 1.08f;
                if (score > bestScore)
                {
                    bestScore = score;
                    bestP = p;
                }
            }

            if ((curQ < 0.8f && bestP != currentPhaseIndex) ||
                phaseElapsedS >= MaxGreenS ||
                (bestP != currentPhaseIndex && bestScore > 1.35f * (curQ + 1f)))
            {
                decisionReason = curQ < 0.8f ? "Gap-out (lane cleared)" : "Higher local demand";
                return bestP;
            }

            decisionReason = "Extending local green";
            return currentPhaseIndex;
        }
    }
}
