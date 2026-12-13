using System;
using System.Collections.Generic;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.Algorithms
{
    public sealed class FixedTimeController : ITrafficController
    {
        private float[] _scoreBuffer = Array.Empty<float>();

        public ControlMode Mode => ControlMode.FixedTime;
        public string DisplayName => "Fixed-Time";

        public void Initialize(SignalController controller)
        {
            EnsureScoreBuffer(controller);
        }

        public ControllerDecision Evaluate(
            SignalController controller,
            float dt,
            IReadOnlyList<NeighborMessage> incomingMessages)
        {
            if (controller == null || controller.phases == null || controller.phases.Count == 0)
            {
                return default;
            }

            EnsureScoreBuffer(controller);
            int phaseCount = controller.phases.Count;
            int activeIdx = Mathf.Clamp(controller.ActivePhaseIndex, 0, phaseCount - 1);
            SignalPhase currentPhase = controller.phases[activeIdx];

            float minGreen = Mathf.Max(0.1f, currentPhase.minGreen);
            float maxGreen = Mathf.Max(minGreen, currentPhase.maxGreen);
            float targetDuration = Mathf.Clamp(currentPhase.fixedGreenDuration, minGreen, maxGreen);

            for (int i = 0; i < phaseCount; i++)
            {
                _scoreBuffer[i] = i == activeIdx ? 1.0f : 0.0f;
            }

            float remaining = Mathf.Max(0f, targetDuration - controller.PhaseElapsed);
            bool shouldSwitch = phaseCount > 1 && controller.PhaseElapsed >= targetDuration - 1e-5f;
            int nextPhaseIndex = phaseCount > 1 ? (activeIdx + 1) % phaseCount : activeIdx;

            return new ControllerDecision
            {
                nextPhaseIndex = nextPhaseIndex,
                shouldSwitch = shouldSwitch,
                reason = shouldSwitch
                    ? $"Fixed-Time cycle complete ({targetDuration:F1}s)"
                    : $"Fixed-Time hold ({controller.PhaseElapsed:F1}/{targetDuration:F1}s)",
                activePhaseScore = _scoreBuffer[activeIdx],
                phaseScores = _scoreBuffer,
                isExtending = false,
                targetOrRemainingSeconds = remaining
            };
        }

        public IReadOnlyList<NeighborMessage> ProduceOutgoingMessages(SignalController controller, float simTime)
        {
            return Array.Empty<NeighborMessage>();
        }

        public void ResetControllerState()
        {
            if (_scoreBuffer != null && _scoreBuffer.Length > 0)
            {
                Array.Clear(_scoreBuffer, 0, _scoreBuffer.Length);
            }
        }

        private void EnsureScoreBuffer(SignalController controller)
        {
            int count = controller != null && controller.phases != null ? controller.phases.Count : 0;
            if (_scoreBuffer.Length != count)
            {
                _scoreBuffer = count > 0 ? new float[count] : Array.Empty<float>();
            }
        }
    }
}
