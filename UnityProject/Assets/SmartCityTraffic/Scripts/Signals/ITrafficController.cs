using System.Collections.Generic;
using SmartCityTraffic.RoadNetwork;

namespace SmartCityTraffic.Signals
{
    public struct ControllerDecision
    {
        public int nextPhaseIndex;
        public bool shouldSwitch;
        public string reason;
        public float activePhaseScore;
        public float[] phaseScores;
        public bool isExtending;
        public float targetOrRemainingSeconds;
    }

    public interface ITrafficController
    {
        ControlMode Mode { get; }
        string DisplayName { get; }

        void Initialize(SignalController controller);
        ControllerDecision Evaluate(SignalController controller, float dt, IReadOnlyList<NeighborMessage> incomingMessages);
        IReadOnlyList<NeighborMessage> ProduceOutgoingMessages(SignalController controller, float simTime);
        void ResetControllerState();
    }
}
