using System.Collections.Generic;
using SmartCityTraffic.Algorithms;
using SmartCityTraffic.Core;
using UnityEngine;

namespace SmartCityTraffic.Signals
{
    public class ApproachRuntime
    {
        public string LinkId;
        public float LinkCapacityPcu = 12f;
        public float SatFlowPcuS = 0.83f;
        public float QueuePcu;
        public float MaxWaitS;
        public bool HasEmergency;
        public bool HasBus;
        public Renderer SignalRed;
        public Renderer SignalAmber;
        public Renderer SignalGreen;
        public Renderer MapBar2D;
    }

    /// <summary>
    /// Controls a single signalized Bengaluru CBD junction (LHT) with conflict-safe
    /// Amber (3s) + All-Red (1.5s) transitions and live-switchable signal algorithms.
    /// </summary>
    public class JunctionController : MonoBehaviour
    {
        public string JunctionId;
        public string JunctionName;
        public List<string> OutgoingLinkIds = new List<string>();
        public List<List<ApproachRuntime>> Phases = new List<List<ApproachRuntime>>();

        public int CurrentPhaseIndex { get; private set; }
        public SignalAspect CurrentAspect { get; private set; } = SignalAspect.Green;
        public float PhaseElapsedS { get; private set; }
        public string LastDecisionReason { get; private set; } = "Init";

        private const float AmberDurationS = 3.0f;
        private const float AllRedDurationS = 1.5f;

        private int _pendingPhase = -1;
        private float _transitionTimer;
        private float _decisionTick;

        private readonly FixedTimeController _fixedCtrl = new FixedTimeController();
        private readonly WebsterActuatedController _websterCtrl = new WebsterActuatedController();
        private readonly SmartBengaluruMPGWController _smartCtrl = new SmartBengaluruMPGWController();

        public bool IsLinkGreen(string linkId)
        {
            if (CurrentAspect != SignalAspect.Green || Phases.Count == 0) return false;
            foreach (var a in Phases[CurrentPhaseIndex])
                if (a.LinkId == linkId) return true;
            return false;
        }

        private void Update()
        {
            if (Phases.Count == 0) return;
            float dt = Time.deltaTime;

            if (_pendingPhase >= 0)
            {
                _transitionTimer -= dt;
                if (CurrentAspect == SignalAspect.Amber && _transitionTimer <= AllRedDurationS)
                {
                    CurrentAspect = SignalAspect.Red;
                    UpdateSignalVisuals();
                }
                if (_transitionTimer <= 0f)
                {
                    CurrentPhaseIndex = _pendingPhase;
                    _pendingPhase = -1;
                    CurrentAspect = SignalAspect.Green;
                    PhaseElapsedS = 0f;
                    UpdateSignalVisuals();
                }
                return;
            }

            PhaseElapsedS += dt;
            _decisionTick += dt;
            if (_decisionTick < 1.0f) return;
            _decisionTick = 0f;

            var coord = NetworkCoordinator.Instance;
            float downFree = coord != null ? coord.GetDownstreamFreeRatio(OutgoingLinkIds) : 1f;

            var sensorPhases = new List<IReadOnlyList<ApproachSensorState>>(Phases.Count);
            for (int p = 0; p < Phases.Count; p++)
            {
                var list = new List<ApproachSensorState>(Phases[p].Count);
                foreach (var a in Phases[p])
                {
                    float platoon = coord != null ? coord.QueryIncomingPlatoonPcu(JunctionId, a.LinkId) : 0f;
                    list.Add(new ApproachSensorState
                    {
                        LinkId = a.LinkId,
                        QueuePcu = a.QueuePcu,
                        LinkCapacityPcu = a.LinkCapacityPcu,
                        SaturationFlowPcuPerS = a.SatFlowPcuS,
                        MaxWaitTimeS = a.MaxWaitS,
                        DownstreamFreeRatio = downFree,
                        IncomingPlatoonPcu = platoon,
                        HasEmergencyVehicle = a.HasEmergency,
                        HasBusPriority = a.HasBus
                    });
                }
                sensorPhases.Add(list);
            }

            ITrafficSignalController ctrl = GetActiveController();
            int next = ctrl.SelectNextPhase(CurrentPhaseIndex, PhaseElapsedS, sensorPhases, out string reason);
            LastDecisionReason = reason;

            if (next != CurrentPhaseIndex && next >= 0 && next < Phases.Count)
            {
                _pendingPhase = next;
                _transitionTimer = AmberDurationS + AllRedDurationS;
                CurrentAspect = SignalAspect.Amber;
                UpdateSignalVisuals();
            }
        }

        private ITrafficSignalController GetActiveController()
        {
            var mode = NetworkCoordinator.Instance != null
                ? NetworkCoordinator.Instance.ActiveMode
                : ControlAlgorithmMode.SmartBengaluruMPGW;
            switch (mode)
            {
                case ControlAlgorithmMode.FixedTimeBaseline: return _fixedCtrl;
                case ControlAlgorithmMode.WebsterActuatedLocal: return _websterCtrl;
                default: return _smartCtrl;
            }
        }

        public void UpdateSignalVisuals()
        {
            for (int p = 0; p < Phases.Count; p++)
            {
                SignalAspect asp = (p == CurrentPhaseIndex) ? CurrentAspect : SignalAspect.Red;
                Color barColor = asp == SignalAspect.Green ? new Color(0.1f, 0.95f, 0.25f)
                    : (asp == SignalAspect.Amber ? new Color(1f, 0.72f, 0.05f) : new Color(0.95f, 0.12f, 0.12f));

                foreach (var a in Phases[p])
                {
                    SetLens(a.SignalRed, asp == SignalAspect.Red, new Color(1f, 0.1f, 0.1f));
                    SetLens(a.SignalAmber, asp == SignalAspect.Amber, new Color(1f, 0.75f, 0.05f));
                    SetLens(a.SignalGreen, asp == SignalAspect.Green, new Color(0.1f, 1f, 0.25f));
                    if (a.MapBar2D != null) a.MapBar2D.material.color = barColor;
                }
            }
        }

        private static void SetLens(Renderer r, bool on, Color litColor)
        {
            if (r == null) return;
            r.material.color = on ? litColor : new Color(0.12f, 0.12f, 0.12f);
            if (r.material.HasProperty("_EmissionColor"))
                r.material.SetColor("_EmissionColor", on ? litColor * 2.2f : Color.black);
        }
    }
}
