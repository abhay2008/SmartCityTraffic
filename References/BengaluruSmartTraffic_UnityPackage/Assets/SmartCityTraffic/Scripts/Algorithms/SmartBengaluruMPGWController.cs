using System.Collections.Generic;
using UnityEngine;

namespace SmartCityTraffic.Algorithms
{
    /// <summary>
    /// BATCS-MP-GW: Research-backed SOTA Smart City Signal Control for Bengaluru CBD.
    /// Combines:
    /// 1. IRC:106 PCU-Weighted Finite-Storage Max-Pressure (Varaiya 2013 + Spillback Gating)
    /// 2. Phase-Switching Loss Hysteresis (Sustainability 2025 MP-PSL) with Gap-Out
    /// 3. Real-Distance Platoon Feed-Forward Green Wave Coordination (BATCS-inspired)
    /// 4. Non-Linear Anti-Starvation Penalty (MaxWait^1.45)
    /// 5. Emergency Vehicle Preemption (EVP) & BMTC Bus Transit Signal Priority (TSP)
    /// </summary>
    public class SmartBengaluruMPGWController : ITrafficSignalController
    {
        public string AlgorithmName => "Smart Bengaluru BATCS-MP-GW (Max-Pressure + Green Wave)";

        public float MinGreenS = 8f;
        public float MaxGreenS = 45f;
        public float PhaseSwitchHysteresis = 1.12f;
        public float SpillbackCriticalOccupancy = 0.88f;
        public float GreenWavePlatoonWeight = 0.80f;
        public float StarvationCoeff = 0.045f;
        public float StarvationExponent = 1.45f;
        public float BusPriorityBonusPcu = 4.5f;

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

            // 1. Emergency Vehicle Preemption (EVP) overrides immediately once minimum safety elapsed (4s)
            if (phaseElapsedS >= 4f)
            {
                for (int p = 0; p < phases.Count; p++)
                {
                    foreach (var a in phases[p])
                    {
                        if (a.HasEmergencyVehicle)
                        {
                            decisionReason = $"EVP Ambulance Preemption -> Phase {p}";
                            return p;
                        }
                    }
                }
            }

            if (phaseElapsedS < MinGreenS)
            {
                decisionReason = $"Min green safety ({MinGreenS - phaseElapsedS:F1}s)";
                return currentPhaseIndex;
            }

            float curQueue = 0f;
            foreach (var a in phases[currentPhaseIndex]) curQueue += a.QueuePcu;

            int bestPhase = currentPhaseIndex;
            float bestPressure = float.NegativeInfinity;
            bool spillbackThrottled = false;
            bool greenWaveTriggered = false;

            for (int p = 0; p < phases.Count; p++)
            {
                float phasePressure = 0f;
                foreach (var a in phases[p])
                {
                    float upOcc = a.LinkCapacityPcu > 0.1f ? Mathf.Clamp01(a.QueuePcu / a.LinkCapacityPcu) : 0f;
                    float downOcc = 1f - Mathf.Clamp01(a.DownstreamFreeRatio);

                    // Finite-storage spillback gating: heavily throttle if downstream link >88% full
                    float spillFactor = downOcc > SpillbackCriticalOccupancy
                        ? 0.25f
                        : (1f - 0.45f * downOcc);
                    if (downOcc > SpillbackCriticalOccupancy) spillbackThrottled = true;

                    // Upstream platoon Green Wave lookahead bonus
                    float gwBonus = a.IncomingPlatoonPcu * GreenWavePlatoonWeight;
                    if (gwBonus > 0.5f) greenWaveTriggered = true;

                    // Non-linear anti-starvation guard
                    float starve = a.QueuePcu > 0.4f
                        ? StarvationCoeff * Mathf.Pow(a.MaxWaitTimeS, StarvationExponent)
                        : 0f;

                    // BMTC Bus Transit Signal Priority (TSP)
                    float busBonus = a.HasBusPriority ? BusPriorityBonusPcu : 0f;

                    float effectiveDemand = (a.QueuePcu * (1f + 0.6f * upOcc) + gwBonus + starve + busBonus) * spillFactor;
                    phasePressure += effectiveDemand * Mathf.Max(0.2f, a.SaturationFlowPcuPerS);
                }

                // Phase-switching loss hysteresis ONLY when active phase still has meaningful queue
                if (p == currentPhaseIndex && curQueue >= 1.2f && phaseElapsedS < MaxGreenS)
                {
                    phasePressure *= PhaseSwitchHysteresis;
                }

                if (phasePressure > bestPressure)
                {
                    bestPressure = phasePressure;
                    bestPhase = p;
                }
            }

            // Hard Max-Green fairness cap if another phase has waiting demand
            if (phaseElapsedS >= MaxGreenS && bestPhase == currentPhaseIndex)
            {
                int altPhase = -1;
                float altDemand = 0.6f;
                for (int p = 0; p < phases.Count; p++)
                {
                    if (p == currentPhaseIndex) continue;
                    float d = 0f;
                    foreach (var a in phases[p]) d += a.QueuePcu + 0.1f * a.MaxWaitTimeS;
                    if (d > altDemand) { altDemand = d; altPhase = p; }
                }
                if (altPhase >= 0)
                {
                    decisionReason = $"Max green ({MaxGreenS:F0}s) fairness switch";
                    return altPhase;
                }
            }

            if (bestPhase != currentPhaseIndex)
            {
                decisionReason = curQueue < 1.2f
                    ? "Gap-out + Max-Pressure switch"
                    : (greenWaveTriggered ? "Green Wave platoon priority" : (spillbackThrottled ? "Spillback-gated Max-Pressure" : "Higher Max-Pressure"));
            }
            else
            {
                decisionReason = greenWaveTriggered ? "Extending for incoming Green Wave" : "Holding Max-Pressure phase";
            }

            return bestPhase;
        }
    }
}
