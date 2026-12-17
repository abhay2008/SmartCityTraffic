using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.TrafficAI
{
    public enum PedestrianSignalAspect
    {
        DontWalk = 0,
        Walk = 1,
        FlashingDontWalk = 2
    }

    /// <summary>
    /// Demand-actuated, traffic-aware pedestrian crosswalk implementing MUTCD Section 4I.06.
    /// Tracks waiting pedestrians near the crossing sidewalk, coordinates with SignalController
    /// via IPedestrianSignalClient for conflict-free all-red pedestrian phases and concurrent
    /// non-conflicting walk windows, drives Green/Red pedestrian signal posts + curb light bars,
    /// and provides look-both-ways safety checks.
    /// </summary>
    [DisallowMultipleComponent]
    [NoAutoStaticsCleanup]
    public class PedestrianCrosswalk : MonoBehaviour, IPedestrianSignalClient
    {
        private static readonly int ColorProp = Shader.PropertyToID("_Color");
        private static readonly int EmissionColorProp = Shader.PropertyToID("_EmissionColor");

        private static readonly Color WalkOnColor = new Color(0.08f, 0.96f, 0.44f, 1.0f);
        private static readonly Color DontWalkOnColor = new Color(1.00f, 0.20f, 0.14f, 1.0f);
        private static readonly Color FlashingOnColor = new Color(1.00f, 0.56f, 0.10f, 1.0f);
        private static readonly Color LensOffColor = new Color(0.11f, 0.13f, 0.15f, 1.0f);

        private static readonly List<PedestrianCrosswalk> AllActiveCrosswalks = new List<PedestrianCrosswalk>(32);

        [Header("Crosswalk Identity & Signal Link")]
        public string crosswalkId;
        public IntersectionNode intersectionNode;
        public SignalController signalController;
        public string corridorId;
        public bool isSignalized = true;

        [Header("Crosswalk Geometry")]
        public Vector3 curbPointA;
        public Vector3 curbPointB;
        public Vector3 center;
        public float crossingLength = 7.0f;
        public float crosswalkWidth = 2.6f;

        [Header("Curbside Pedestrian Signal Visuals")]
        public Renderer walkLensA;
        public Renderer dontWalkLensA;
        public Renderer beaconA;
        public Renderer curbBarA;
        public Renderer walkLensB;
        public Renderer dontWalkLensB;
        public Renderer beaconB;
        public Renderer curbBarB;

        [Header("MUTCD & Traffic-Priority Timing")]
        public float designWalkingSpeedMps = 1.10f; // MUTCD 3.5 ft/s (~1.07 m/s)
        public float minClearanceSeconds = 3.0f;
        public float maxClearanceSeconds = 6.0f;
        public float pedPriorityWalkHoldSeconds = 6.5f;
        public float maxPedestrianWaitSeconds = 13.0f;
        public float emissionIntensity = 2.4f;

        private PedestrianSignalAspect _currentAspect = PedestrianSignalAspect.DontWalk;
        private bool _lastFlashLit;
        private bool _visualsInitialized;
        private int _activePedestriansInside;
        private int _waitingPedestriansCount;
        private float _waitElapsedSeconds;
        private float _pedPriorityTimer;
        private float _pedPriorityCooldown;
        private MaterialPropertyBlock _mpb;
        private SignalController _registeredSignalController;

        public static IReadOnlyList<PedestrianCrosswalk> ActiveCrosswalks => AllActiveCrosswalks;
        public PedestrianSignalAspect CurrentAspect => _currentAspect;
        public int ActivePedestriansInside => _activePedestriansInside;
        public int WaitingPedestriansCount => _waitingPedestriansCount;
        public bool HasPedestriansCrossing => _activePedestriansInside > 0;
        public bool HasActiveCrossing => _activePedestriansInside > 0;
        public bool HasWaitingPedestrians => _waitingPedestriansCount > 0;
        public bool IsVehicleYieldRequired =>
            _activePedestriansInside > 0 ||
            (_currentAspect == PedestrianSignalAspect.Walk && _waitingPedestriansCount > 0 && IsSafeToStepIntoCrosswalk());

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearStaticRegistries()
        {
            AllActiveCrosswalks.Clear();
        }

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            if (!AllActiveCrosswalks.Contains(this))
            {
                AllActiveCrosswalks.Add(this);
            }
            EnsurePedestrianClientRegistered();
        }

        private void OnEnable()
        {
            EnsurePedestrianClientRegistered();
        }

        private void Start()
        {
            EnsurePedestrianClientRegistered();
            UpdateSignalState(forceVisuals: true);
        }

        private void OnDisable()
        {
            UnregisterPedestrianClient();
        }

        private void OnDestroy()
        {
            UnregisterPedestrianClient();
            AllActiveCrosswalks.Remove(this);
        }

        private void EnsurePedestrianClientRegistered()
        {
            SignalController target = isSignalized ? signalController : null;
            if (_registeredSignalController == target)
            {
                return;
            }

            UnregisterPedestrianClient();
            if (target != null)
            {
                target.RegisterPedestrianClient(this);
                _registeredSignalController = target;
            }
        }

        private void UnregisterPedestrianClient()
        {
            if (_registeredSignalController != null)
            {
                _registeredSignalController.UnregisterPedestrianClient(this);
                _registeredSignalController = null;
            }
        }

        public bool ConflictsWithPhase(SignalPhase phase)
        {
            if (phase == null || string.IsNullOrEmpty(corridorId))
            {
                return false;
            }

            if (phase.servedIncomingLanes != null)
            {
                for (int i = 0; i < phase.servedIncomingLanes.Count; i++)
                {
                    LaneSegment lane = phase.servedIncomingLanes[i];
                    if (lane != null && string.Equals(lane.corridorId, corridorId, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            if (phase.allowedConnectors != null)
            {
                for (int i = 0; i < phase.allowedConnectors.Count; i++)
                {
                    JunctionConnector connector = phase.allowedConnectors[i];
                    if (connector == null)
                    {
                        continue;
                    }

                    if (connector.incomingLane != null &&
                        string.Equals(connector.incomingLane.corridorId, corridorId, StringComparison.Ordinal))
                    {
                        return true;
                    }

                    if (connector.outgoingLane != null &&
                        string.Equals(connector.outgoingLane.corridorId, corridorId, StringComparison.Ordinal))
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        public bool CanPedestrianStartCrossingNow()
        {
            if (_currentAspect != PedestrianSignalAspect.Walk)
            {
                return false;
            }

            if (isSignalized && signalController != null)
            {
                if (_waitingPedestriansCount <= 0)
                {
                    return false;
                }

                if (signalController.PedestrianPhaseActive)
                {
                    return signalController.PedestrianWalkPermitted;
                }

                return IsConcurrentWalkWindowOpen();
            }

            return true;
        }

        private bool IsConcurrentWalkWindowOpen()
        {
            if (!isSignalized || signalController == null || signalController.PedestrianPhaseActive)
            {
                return false;
            }

            if (signalController.CurrentAspect != SignalAspect.Green)
            {
                return false;
            }

            SignalPhase phase = signalController.ActivePhase;
            if (phase == null || ConflictsWithPhase(phase))
            {
                return false;
            }

            float clearanceTime = Mathf.Clamp(
                crossingLength / Mathf.Max(1.05f, designWalkingSpeedMps),
                Mathf.Max(4.0f, minClearanceSeconds),
                Mathf.Max(6.5f, maxClearanceSeconds));
            PhaseStatusSnapshot snapshot = signalController.GetStatusSnapshot();
            return snapshot.remainingOrTargetSeconds > clearanceTime;
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (_waitingPedestriansCount > 0 && _currentAspect != PedestrianSignalAspect.Walk)
            {
                _waitElapsedSeconds += dt;
            }
            else if (_waitingPedestriansCount == 0)
            {
                _waitElapsedSeconds = 0f;
            }

            if (_pedPriorityTimer > 0f)
            {
                _pedPriorityTimer = Mathf.Max(0f, _pedPriorityTimer - dt);
                if (_pedPriorityTimer <= 0f)
                {
                    _pedPriorityCooldown = (!isSignalized && intersectionNode != null && intersectionNode.roundaboutRing != null)
                        ? 11.5f
                        : 7.5f;
                }
            }
            else if (_pedPriorityCooldown > 0f)
            {
                _pedPriorityCooldown = Mathf.Max(0f, _pedPriorityCooldown - dt);
            }

            UpdateSignalState(forceVisuals: false);
        }

        private void LateUpdate()
        {
            UpdateSignalState(forceVisuals: false);
        }

        public void RegisterWaitingPedestrian()
        {
            if (!AllActiveCrosswalks.Contains(this))
            {
                AllActiveCrosswalks.Add(this);
            }
            _waitingPedestriansCount++;
        }

        public void UnregisterWaitingPedestrian()
        {
            _waitingPedestriansCount = Mathf.Max(0, _waitingPedestriansCount - 1);
            if (_waitingPedestriansCount == 0)
            {
                _waitElapsedSeconds = 0f;
            }
        }

        public void NotifyPedestrianEntered()
        {
            if (!AllActiveCrosswalks.Contains(this))
            {
                AllActiveCrosswalks.Add(this);
            }
            _activePedestriansInside++;
        }

        public void NotifyPedestrianExited()
        {
            _activePedestriansInside = Mathf.Max(0, _activePedestriansInside - 1);
        }

        public const float StoppedVehicleSpeedThresholdMps = 0.35f;
        public const float MinSafeApproachEdgeGapMeters = 7.0f;
        public const float MinSafeTimeGapSeconds = 2.4f;
        public const float VehicleComfortDecelMps2 = 2.8f;

        /// <summary>
        /// Look-both-ways safety check for pedestrians before stepping off the curb.
        /// Pedestrians only cross when:
        /// 1. No vehicle is occupying or straddling the crosswalk box, AND
        /// 2. Every approaching vehicle on conflicting lanes/connectors is either stopped
        ///    (Speed &lt;= 0.35 m/s) outside the crosswalk OR beyond the required safe distance limit
        ///    (max(7.0 m, braking distance + 2.5 m, Speed * 2.4 s)).
        /// </summary>
        public bool IsSafeToStepIntoCrosswalk()
        {
            IReadOnlyList<VehicleAgent> vehicles = VehicleAgent.ActiveAgents;
            if (vehicles == null || vehicles.Count == 0)
            {
                return true;
            }

            Vector3 cwDir = curbPointB - curbPointA;
            cwDir.y = 0f;
            float cwLen = cwDir.magnitude;
            if (cwLen < 0.5f)
            {
                return true;
            }
            cwDir /= cwLen;
            Vector3 cwNormal = new Vector3(cwDir.z, 0f, -cwDir.x);
            float halfLen = cwLen * 0.5f + 1.0f;
            const float maxLookaheadSq = 42.0f * 42.0f;

            for (int i = 0; i < vehicles.Count; i++)
            {
                VehicleAgent v = vehicles[i];
                if (v == null || v.IsCompleted)
                {
                    continue;
                }

                Vector3 rel = v.transform.position - center;
                rel.y = 0f;
                float distSq = rel.sqrMagnitude;
                if (distSq > maxLookaheadSq)
                {
                    continue;
                }

                float alongCw = Mathf.Abs(Vector3.Dot(rel, cwDir));
                float absPerp = Mathf.Abs(Vector3.Dot(rel, cwNormal));
                float halfOverlapPerp = crosswalkWidth * 0.5f + v.Length * 0.5f;
                float edgeGap = absPerp - halfOverlapPerp;
                bool isStopped = v.Speed <= StoppedVehicleSpeedThresholdMps;

                // 1. Vehicle is literally occupying or straddling the crosswalk right now.
                // Stopped vehicles yielded cleanly before the crosswalk (edgeGap > 0.35 m) must NOT block pedestrians,
                // preventing mutual vehicle-yield / pedestrian-wait deadlocks.
                float occupiedEdgeThreshold = isStopped ? 0.35f : 1.35f;
                if (alongCw <= halfLen + v.Width * 0.5f + 0.8f && edgeGap <= occupiedEdgeThreshold)
                {
                    return false;
                }

                // 2. If the vehicle is stopped outside the crosswalk, it is safe to cross
                if (isStopped)
                {
                    continue;
                }

                // 3. Turning or roundabout vehicles about to exit onto this crosswalk's corridor
                if (!string.IsNullOrEmpty(corridorId) && distSq <= 16.0f * 16.0f)
                {
                    JunctionConnector activeConn = v.CurrentConnector;
                    if (activeConn != null && activeConn.outgoingLane != null &&
                        string.Equals(activeConn.outgoingLane.corridorId, corridorId, StringComparison.Ordinal))
                    {
                        return false;
                    }

                    if (v.CurrentLane != null && v.CurrentLane.isRoundaboutArc)
                    {
                        JunctionConnector nextConn = v.UpcomingConnector;
                        if (nextConn != null && nextConn.outgoingLane != null &&
                            string.Equals(nextConn.outgoingLane.corridorId, corridorId, StringComparison.Ordinal))
                        {
                            return false;
                        }
                    }
                }

                // 4. Moving vehicle approaching along a conflicting path toward the crosswalk
                Vector3 vFwd = v.transform.forward;
                vFwd.y = 0f;
                if (vFwd.sqrMagnitude > 1e-5f)
                {
                    vFwd.Normalize();
                    Vector3 vRight = new Vector3(vFwd.z, 0f, -vFwd.x);
                    float carToCwFwd = Vector3.Dot(-rel, vFwd);
                    float carToCwLat = Mathf.Abs(Vector3.Dot(-rel, vRight));

                    // Crosswalk is ahead of the car and within its forward sweep
                    if (carToCwFwd > 0.0f && carToCwLat <= halfLen + v.Width * 0.5f + 1.2f)
                    {
                        float brakingDist = v.Speed * 0.6f + (v.Speed * v.Speed) / (2.0f * VehicleComfortDecelMps2) + 2.5f;
                        float timeGapDist = v.Speed * MinSafeTimeGapSeconds;
                        float requiredEdgeGap = Mathf.Max(MinSafeApproachEdgeGapMeters, Mathf.Max(brakingDist, timeGapDist));
                        if (edgeGap <= requiredEdgeGap)
                        {
                            return false;
                        }
                    }
                }
            }

            return true;
        }

        /// <summary>
        /// Counts vehicles approaching or queued near this crosswalk to arbitrate
        /// pedestrian vs. vehicle priority dynamically.
        /// </summary>
        private int CountNearbyConflictingVehicles()
        {
            int count = 0;
            IReadOnlyList<VehicleAgent> vehicles = VehicleAgent.ActiveAgents;
            if (vehicles == null)
            {
                return 0;
            }

            for (int i = 0; i < vehicles.Count; i++)
            {
                VehicleAgent v = vehicles[i];
                if (v == null || v.IsCompleted)
                {
                    continue;
                }

                Vector3 rel = v.transform.position - center;
                rel.y = 0f;
                if (rel.sqrMagnitude > 324.0f) // 18 m radius
                {
                    continue;
                }

                // Check if vehicle is heading toward this crosswalk
                Vector3 vFwd = v.transform.forward;
                vFwd.y = 0f;
                if (vFwd.sqrMagnitude > 1e-5f)
                {
                    vFwd.Normalize();
                    if (Vector3.Dot(vFwd, -rel.normalized) > 0.35f)
                    {
                        count++;
                    }
                }
            }

            return count;
        }

        public void UpdateSignalState(bool forceVisuals = false)
        {
            EnsurePedestrianClientRegistered();
            PedestrianSignalAspect nextAspect = EvaluateSignalAspect();
            bool flashLit = nextAspect == PedestrianSignalAspect.FlashingDontWalk &&
                            (Mathf.FloorToInt(Time.time * 5.0f) % 2 == 0);

            if (!forceVisuals && _visualsInitialized && nextAspect == _currentAspect &&
                (nextAspect != PedestrianSignalAspect.FlashingDontWalk || flashLit == _lastFlashLit))
            {
                return;
            }

            _currentAspect = nextAspect;
            _lastFlashLit = flashLit;
            _visualsInitialized = true;
            ApplyVisuals(nextAspect, flashLit);
        }

        private PedestrianSignalAspect EvaluateSignalAspect()
        {
            // Actuated crossing: if nobody is waiting near the sidewalk and nobody is crossing,
            // keep the pedestrian light Solid Red so vehicle flow is never unnecessarily blocked.
            if (_waitingPedestriansCount == 0 && _activePedestriansInside == 0 && _pedPriorityTimer <= 0f)
            {
                return PedestrianSignalAspect.DontWalk;
            }

            // If a pedestrian priority grant is actively counting down:
            if (_pedPriorityTimer > 0f)
            {
                return _pedPriorityTimer > 2.2f
                    ? PedestrianSignalAspect.Walk
                    : PedestrianSignalAspect.FlashingDontWalk;
            }

            // Unsignalized crosswalk (e.g. RB_1): alternate cleanly between traffic drain windows and pedestrian waves
            if (!isSignalized || signalController == null)
            {
                if (_activePedestriansInside > 0)
                {
                    return PedestrianSignalAspect.FlashingDontWalk;
                }

                if (_pedPriorityCooldown > 0f)
                {
                    return PedestrianSignalAspect.DontWalk;
                }

                // If this unsignalized crosswalk sits on a roundabout arm and the ring is busy, let
                // circulating/exiting cars drain first (while still capping pedestrian wait at maxPedestrianWaitSeconds).
                if (intersectionNode != null && intersectionNode.roundaboutRing != null &&
                    intersectionNode.roundaboutRing.GetCirculatingOccupancy() >= 0.42f &&
                    _waitElapsedSeconds < maxPedestrianWaitSeconds)
                {
                    return PedestrianSignalAspect.DontWalk;
                }

                int nearbyVehicles = CountNearbyConflictingVehicles();
                bool grantPedPriority = nearbyVehicles == 0 ||
                                        (nearbyVehicles <= 1 && _waitElapsedSeconds >= 3.0f) ||
                                        _waitElapsedSeconds >= 9.0f;
                if (grantPedPriority && IsSafeToStepIntoCrosswalk())
                {
                    _pedPriorityTimer = pedPriorityWalkHoldSeconds;
                    _waitElapsedSeconds = 0f;
                    return PedestrianSignalAspect.Walk;
                }

                return PedestrianSignalAspect.DontWalk;
            }

            // Exclusive All-Red Pedestrian Phase: ALL vehicle lights at this junction are SOLID RED.
            if (signalController.PedestrianPhaseActive)
            {
                if (signalController.PedestrianWalkPermitted && _waitingPedestriansCount > 0)
                {
                    return PedestrianSignalAspect.Walk;
                }

                return _activePedestriansInside > 0
                    ? PedestrianSignalAspect.FlashingDontWalk
                    : PedestrianSignalAspect.DontWalk;
            }

            // Concurrent Walk alongside a vehicle green phase ONLY when NO movement in that phase
            // enters or exits this crosswalk's corridor (zero straight/left/right turning conflict).
            if (IsConcurrentWalkWindowOpen())
            {
                return (_waitingPedestriansCount > 0 || _activePedestriansInside > 0)
                    ? PedestrianSignalAspect.Walk
                    : PedestrianSignalAspect.DontWalk;
            }

            return _activePedestriansInside > 0
                ? PedestrianSignalAspect.FlashingDontWalk
                : PedestrianSignalAspect.DontWalk;
        }

        private void ApplyVisuals(PedestrianSignalAspect aspect, bool flashLit)
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            bool walkLit = aspect == PedestrianSignalAspect.Walk;
            bool dontWalkLit = aspect == PedestrianSignalAspect.DontWalk ||
                               (aspect == PedestrianSignalAspect.FlashingDontWalk && flashLit);

            Color walkColor = walkLit ? WalkOnColor : LensOffColor;
            Color dontWalkColor = aspect == PedestrianSignalAspect.FlashingDontWalk
                ? (flashLit ? FlashingOnColor : LensOffColor)
                : (dontWalkLit ? DontWalkOnColor : LensOffColor);

            Color beaconColor = walkLit
                ? WalkOnColor
                : (aspect == PedestrianSignalAspect.FlashingDontWalk
                    ? (flashLit ? FlashingOnColor : LensOffColor)
                    : DontWalkOnColor);

            SetLens(walkLensA, walkColor, walkLit);
            SetLens(walkLensB, walkColor, walkLit);
            SetLens(dontWalkLensA, dontWalkColor, dontWalkLit);
            SetLens(dontWalkLensB, dontWalkColor, dontWalkLit);
            SetLens(beaconA, beaconColor, walkLit || dontWalkLit);
            SetLens(beaconB, beaconColor, walkLit || dontWalkLit);
            SetLens(curbBarA, beaconColor, walkLit || dontWalkLit);
            SetLens(curbBarB, beaconColor, walkLit || dontWalkLit);
        }

        private void SetLens(Renderer r, Color color, bool lit)
        {
            if (r == null)
            {
                return;
            }

            r.GetPropertyBlock(_mpb);
            _mpb.SetColor(ColorProp, color);
            _mpb.SetColor(EmissionColorProp, lit ? color * emissionIntensity : Color.black);
            r.SetPropertyBlock(_mpb);
        }
    }
}
