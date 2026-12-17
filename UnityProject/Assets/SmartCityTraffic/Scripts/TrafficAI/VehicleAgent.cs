using System;
using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.Signals;

namespace SmartCityTraffic.TrafficAI
{
    [DisallowMultipleComponent]
    [NoAutoStaticsCleanup]
    public class VehicleAgent : MonoBehaviour, IRoutedRoadVehicle
    {
        // Urban IDM Constants (SPEC 6.4)
        public const float IdmTimeHeadway = 0.92f;
        public const float IdmMaxAccel = 3.1f;
        public const float IdmComfortDecel = 2.8f;
        public const float IdmMinGap = 1.45f;
        public const float IdmMaxDecel = -6.5f;
        public const float StopBarOffsetMeters = 1.15f;
        public const float TurnSignalApproachMeters = 22.0f;
        public const float SpillbackOccupancyThreshold = 0.85f;
        public const float SpillbackMinGapMargin = 1.8f;
        public const float MaxSubStepSeconds = 0.02f;

        private static readonly List<VehicleAgent> AllActiveAgents = new List<VehicleAgent>(160);
        private static readonly Dictionary<JunctionConnector, List<VehicleAgent>> ConnectorVehicleMap =
            new Dictionary<JunctionConnector, List<VehicleAgent>>(64);

        [Header("Vehicle Identity & Archetype")]
        [SerializeField] private int vehicleId;
        [SerializeField] private VehicleArchetype archetype = VehicleArchetype.Sedan;
        [SerializeField] private float length = 4.5f;
        [SerializeField] private float width = 1.85f;
        [SerializeField] private float height = 1.50f;
        [SerializeField] private float maxCruiseSpeed = 15.0f;
        [SerializeField] private float archetypeSpeedMultiplier = 1.0f;

        [Header("Execution Mode")]
        [SerializeField] private bool drivenExternally;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private LaneSegment currentLane;
        [SerializeField] private JunctionConnector currentConnector;
        [SerializeField] private float distanceAlongLane;
        [SerializeField] private float distanceAlongConnector;
        [SerializeField] private float speed;
        [SerializeField] private float acceleration;
        [SerializeField] private float desiredSpeed;
        [SerializeField] private float waitSeconds;
        [SerializeField] private float roundaboutWaitSeconds;
        [SerializeField] private float localSimTime;
        [SerializeField] private int routeLaneIndex;

        private enum ParkingState
        {
            None,
            EnteringDriveway,
            DrivingToAisle,
            DrivingToStall,
            Parked,
            ReversingToAisle,
            ExitingDriveway,
            MergingToRoad,
            Recovering
        }

        private RoutePlan _route;
        private SimulationMetricsManager _metricsManager;
        private VehicleVisuals _visuals;
        private bool _isInitialized;
        private bool _isCompleted;
        private ParkingState _parkingState = ParkingState.None;
        private ParkingLotZone _activeParkingLot;
        private int _reservedStallIndex = -1;
        private ParkingStallSlot _reservedStall;
        private int _parkingCurveIndex;
        private float _parkingDwellTimer;
        private bool _hasParkedThisTrip;
        private string _lastCheckedLotId;
        private float _parkingStuckTimer;
        private float _connectorStallSeconds;
        private float _courtesyYieldSeconds;
        private float _deadlockStallSeconds;
        private float _lastObstacleGap = float.PositiveInfinity;
        private float _recoverTimer;
        private Vector3 _recoverTarget;
        private ParkingState _recoverResumeState;
        private bool _recoverReverse;
        private int _recoverAttempts;
        private readonly List<string> _visitedJunctionIds = new List<string>(16);
        private readonly List<string> _visitedCorridorIds = new List<string>(16);

        public int VehicleId => vehicleId;
        public float DistanceAlongLane => distanceAlongLane;
        public float Speed => speed;
        public float Length => length;
        public float Width => width;
        public float Height => height;
        public float WaitSeconds => waitSeconds;
        public bool IsStopped => speed <= 0.25f;
        public bool IsParked => _parkingState == ParkingState.Parked;
        public LaneSegment CurrentLane => currentLane;
        public JunctionConnector UpcomingConnector => GetUpcomingConnector();

        public VehicleArchetype Archetype => archetype;
        public JunctionConnector CurrentConnector => currentConnector;
        public float DistanceAlongConnector => distanceAlongConnector;
        public float Acceleration => acceleration;
        public float DesiredSpeed => desiredSpeed;
        public float RoundaboutWaitSeconds => roundaboutWaitSeconds;
        public RoutePlan Route => _route;
        public bool IsCompleted => _isCompleted;
        public IReadOnlyList<string> VisitedJunctionIds => _visitedJunctionIds;
        public IReadOnlyList<string> VisitedCorridorIds => _visitedCorridorIds;

        public bool DrivenExternally
        {
            get => drivenExternally;
            set => drivenExternally = value;
        }

        public static IReadOnlyList<VehicleAgent> ActiveAgents => AllActiveAgents;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearStaticRegistries()
        {
            AllActiveAgents.Clear();
            ConnectorVehicleMap.Clear();
        }

        public static IReadOnlyList<VehicleAgent> GetVehiclesOnConnector(JunctionConnector connector)
        {
            if (connector != null && ConnectorVehicleMap.TryGetValue(connector, out List<VehicleAgent> list))
            {
                return list;
            }

            return Array.Empty<VehicleAgent>();
        }

        public void ConfigureArchetype(VehicleArchetype vehicleArchetype)
        {
            archetype = vehicleArchetype;
            switch (vehicleArchetype)
            {
                case VehicleArchetype.CompactCar:
                    length = 3.8f;
                    width = 1.75f;
                    height = 1.45f;
                    maxCruiseSpeed = 15.0f;
                    archetypeSpeedMultiplier = 1.02f;
                    break;
                case VehicleArchetype.VanBus:
                    length = 6.2f;
                    width = 2.15f;
                    height = 2.45f;
                    maxCruiseSpeed = 12.5f;
                    archetypeSpeedMultiplier = 0.88f;
                    break;
                default: // Sedan
                    length = 4.5f;
                    width = 1.85f;
                    height = 1.50f;
                    maxCruiseSpeed = 14.5f;
                    archetypeSpeedMultiplier = 1.00f;
                    break;
            }
        }

        public void Initialize(
            int id,
            VehicleArchetype vehicleArchetype,
            RoutePlan routePlan,
            SimulationMetricsManager metricsManager,
            float initialSpeed = -1f,
            int paintIndex = -1,
            float initialDistance = -1f)
        {
            vehicleId = id;
            ConfigureArchetype(vehicleArchetype);
            _route = routePlan;
            _metricsManager = metricsManager;
            _visuals = GetComponent<VehicleVisuals>();
            _isCompleted = false;
            waitSeconds = 0f;
            roundaboutWaitSeconds = 0f;
            localSimTime = 0f;
            acceleration = 0f;
            _visitedJunctionIds.Clear();
            _visitedCorridorIds.Clear();

            if (_visuals != null)
            {
                _visuals.EnsureInitialized();
                if (paintIndex >= 0)
                {
                    _visuals.ApplyPaintColor(paintIndex);
                }
            }

            if (!AllActiveAgents.Contains(this))
            {
                AllActiveAgents.Add(this);
            }

            if (_route == null || !_route.IsValid)
            {
                _isInitialized = false;
                return;
            }

            _parkingState = ParkingState.None;
            _activeParkingLot = null;
            _reservedStallIndex = -1;
            _parkingCurveIndex = 0;
            _parkingDwellTimer = 0f;
            _hasParkedThisTrip = false;
            _lastCheckedLotId = null;
            _parkingStuckTimer = 0f;
            _connectorStallSeconds = 0f;
            _courtesyYieldSeconds = 0f;
            _deadlockStallSeconds = 0f;
            _lastObstacleGap = float.PositiveInfinity;
            _recoverTimer = 0f;
            _recoverAttempts = 0;

            routeLaneIndex = 0;
            currentConnector = null;
            currentLane = _route.lanes[0];
            distanceAlongLane = initialDistance >= 0f
                ? Mathf.Clamp(initialDistance, 0f, Mathf.Max(0f, currentLane.TotalLength - 0.5f))
                : Mathf.Min(currentLane.TotalLength * 0.25f, length * 0.5f + 0.6f);
            distanceAlongConnector = 0f;

            float startLimit = currentLane.speedLimit > 0.1f ? currentLane.speedLimit : 13.9f;
            desiredSpeed = Mathf.Min(maxCruiseSpeed, startLimit * archetypeSpeedMultiplier);
            speed = initialSpeed >= 0f
                ? Mathf.Clamp(initialSpeed, 0f, desiredSpeed)
                : Mathf.Clamp(desiredSpeed * 0.72f, 2.0f, desiredSpeed);

            currentLane.RegisterVehicle(this);
            RecordCorridorVisit(currentLane.corridorId);

            if (_metricsManager != null)
            {
                _metricsManager.RegisterSpawnedVehicle(this);
            }

            _isInitialized = true;
            UpdateTransformAndVisuals(0f, immediate: true);
        }

        public void ResetWaitTracking(bool resetRoundaboutWait = true)
        {
            waitSeconds = 0f;
            if (resetRoundaboutWait)
            {
                roundaboutWaitSeconds = 0f;
            }
        }

        private void Awake()
        {
            _visuals = GetComponent<VehicleVisuals>();
        }

        private void OnDestroy()
        {
            UnregisterFromAllRoadStructures();
            AllActiveAgents.Remove(this);
            if (!_isCompleted && _metricsManager != null)
            {
                _metricsManager.UnregisterVehicleWithoutCompletion(this);
            }
        }

        private void FixedUpdate()
        {
            if (!drivenExternally && _isInitialized && !_isCompleted)
            {
                StepAgent(Time.fixedDeltaTime);
            }
        }

        public void StepAgent(float dt)
        {
            if (!_isInitialized || _isCompleted || dt <= 0f)
            {
                return;
            }

            float remaining = dt;
            while (remaining > 1e-6f && !_isCompleted)
            {
                float subDt = Mathf.Min(remaining, MaxSubStepSeconds);
                StepSingleSubstep(subDt);
                remaining -= subDt;
            }
        }

        private void StepSingleSubstep(float dt)
        {
            localSimTime += dt;

            if (_parkingState != ParkingState.None)
            {
                StepParkingBehavior(dt);
                return;
            }

            if (currentLane != null && currentConnector == null && !_hasParkedThisTrip && archetype != VehicleArchetype.VanBus)
            {
                TryInitiateParking();
                if (_parkingState != ParkingState.None)
                {
                    StepParkingBehavior(dt);
                    return;
                }
            }

            JunctionConnector upcomingConnector = GetUpcomingConnector();
            float targetDesiredSpeed = ComputeDesiredSpeed(upcomingConnector);
            desiredSpeed = targetDesiredSpeed;

            EvaluateObstacles(dt, upcomingConnector, out float minGap, out float leaderSpeed);
            _lastObstacleGap = minGap;

            // Urban IDM acceleration
            float vRatio = speed / Mathf.Max(0.5f, targetDesiredSpeed);
            float vRatio4 = vRatio * vRatio * vRatio * vRatio;
            float freeTerm = 1.0f - vRatio4;

            float interactionTerm = 0f;
            if (!float.IsPositiveInfinity(minGap))
            {
                float deltaV = speed - leaderSpeed;
                float sqrtAb = Mathf.Sqrt(IdmMaxAccel * IdmComfortDecel);
                float sStar = IdmMinGap + Mathf.Max(0f, speed * IdmTimeHeadway + (speed * deltaV) / (2.0f * sqrtAb));
                float effectiveGap = Mathf.Max(0.05f, minGap);
                float ratio = sStar / effectiveGap;
                interactionTerm = ratio * ratio;
            }

            // Pure kinematic emergency braking when a vehicle or pedestrian is immediately ahead
            float minDecel = (!float.IsPositiveInfinity(minGap) && minGap < 2.2f) ? -18.0f : IdmMaxDecel;
            acceleration = Mathf.Clamp(IdmMaxAccel * (freeTerm - interactionTerm), minDecel, IdmMaxAccel);
            if (!float.IsPositiveInfinity(minGap) && leaderSpeed <= 0.05f && minGap <= 2.4f && speed < 2.2f)
            {
                // Crisp urban stop-braking avoids prolonged IDM asymptotic creep before crosswalks & stop bars
                acceleration = Mathf.Min(acceleration, -4.8f);
            }
            speed = Mathf.Clamp(speed + acceleration * dt, 0f, targetDesiredSpeed);

            float moveDist = speed * dt;
            if (!float.IsPositiveInfinity(minGap))
            {
                const float hardBumperBuffer = 0.35f;
                if (minGap <= hardBumperBuffer)
                {
                    // Hard kinematic bumper stop: never step into a vehicle or pedestrian directly ahead
                    speed = Mathf.Min(speed, Mathf.Max(0f, leaderSpeed));
                    moveDist = 0f;
                }
                else if (moveDist > minGap - hardBumperBuffer)
                {
                    moveDist = Mathf.Max(0f, minGap - hardBumperBuffer);
                    speed = Mathf.Min(speed, moveDist / Mathf.Max(1e-4f, dt));
                }
            }

            if (speed <= 1.5f)
            {
                waitSeconds += dt;
            }

            bool inJunctionOrRing = currentConnector != null || (currentLane != null && currentLane.isRoundaboutArc);
            if (inJunctionOrRing && speed <= 0.35f)
            {
                _connectorStallSeconds += dt;
            }
            else
            {
                _connectorStallSeconds = 0f;
            }

            // Circular-gridlock & wedged-connector safety valve so 4x traffic can never lock at 0 m/s
            bool waitingAtRedSignal = currentLane != null &&
                                      upcomingConnector != null &&
                                      upcomingConnector.isSignalized &&
                                      upcomingConnector.EffectiveAspect == SignalAspect.Red;
            if (speed <= 0.15f && !waitingAtRedSignal)
            {
                _deadlockStallSeconds += dt;
                bool wedgedInConnector = currentConnector != null && _deadlockStallSeconds >= 12.0f;
                bool circularLaneDeadlock = currentLane != null && _deadlockStallSeconds >= 32.0f;
                if (wedgedInConnector || circularLaneDeadlock)
                {
                    DespawnDeadlockedVehicle();
                    return;
                }
            }
            else
            {
                _deadlockStallSeconds = 0f;
            }

            AdvanceAlongRoute(moveDist);

            if (!_isCompleted)
            {
                UpdateTransformAndVisuals(dt, immediate: false);
            }
        }

        private JunctionConnector GetUpcomingConnector()
        {
            if (_route == null || _route.connectors == null)
            {
                return null;
            }

            if (currentLane != null && routeLaneIndex >= 0 && routeLaneIndex < _route.connectors.Count)
            {
                return _route.connectors[routeLaneIndex];
            }

            return null;
        }

        private float ComputeDesiredSpeed(JunctionConnector upcomingConnector)
        {
            float baseLimit;
            if (currentConnector != null)
            {
                baseLimit = currentConnector.speedLimit > 0.1f ? currentConnector.speedLimit : 9.0f;
                if (currentConnector.turnType != TurnType.Straight)
                {
                    float turnCap = archetype == VehicleArchetype.VanBus ? 7.2f : 8.8f;
                    baseLimit = Mathf.Min(baseLimit, turnCap);
                }
            }
            else if (currentLane != null)
            {
                baseLimit = currentLane.speedLimit > 0.1f ? currentLane.speedLimit : 13.9f;
                if (upcomingConnector != null)
                {
                    float remaining = Mathf.Max(0f, currentLane.TotalLength - distanceAlongLane);
                    if (remaining < 18.0f)
                    {
                        float connLimit = upcomingConnector.speedLimit > 0.1f ? upcomingConnector.speedLimit : 9.0f;
                        baseLimit = Mathf.Lerp(connLimit, baseLimit, Mathf.Clamp01(remaining / 18.0f));
                    }
                }
            }
            else
            {
                baseLimit = 13.9f;
            }

            return Mathf.Max(2.0f, Mathf.Min(maxCruiseSpeed, baseLimit * archetypeSpeedMultiplier));
        }

        private void EvaluateObstacles(
            float dt,
            JunctionConnector upcomingConnector,
            out float minGap,
            out float leaderSpeed)
        {
            minGap = float.PositiveInfinity;
            leaderSpeed = desiredSpeed;

            if (currentLane != null)
            {
                EvaluateLaneObstacles(dt, upcomingConnector, ref minGap, ref leaderSpeed);
            }
            else if (currentConnector != null)
            {
                EvaluateConnectorObstacles(ref minGap, ref leaderSpeed);
            }

            // Pure kinematic 2D forward-corridor separation check (no Rigidbodies)
            EvaluateSpatialProximityObstacles(ref minGap, ref leaderSpeed);

            // Yield to pedestrians actively crossing in crosswalks ahead
            EvaluatePedestrianObstacles(ref minGap, ref leaderSpeed);
        }

        private void EvaluatePedestrianObstacles(ref float minGap, ref float leaderSpeed)
        {
            Vector3 myPos = transform.position;
            Vector3 myFwd = transform.forward;
            myFwd.y = 0f;
            if (myFwd.sqrMagnitude < 1e-6f)
            {
                return;
            }
            myFwd.Normalize();
            Vector3 myRight = new Vector3(myFwd.z, 0f, -myFwd.x);

            // 1. Direct zero-hit protection for EVERY pedestrian ahead (straight OR multi-point curved future path)
            IReadOnlyList<PedestrianAgent> peds = PedestrianAgent.ActivePedestrians;
            if (peds != null && peds.Count > 0)
            {
                const float maxCheckDistSq = 484.0f; // 22 m lookahead
                float crossingHalfWidthPad = 0.5f * width + 0.90f;
                float strictBodyHalfWidthPad = 0.5f * width + 0.18f;
                float waitingCurbPad = 0.5f * width + 0.06f;

                SampleFuturePathPoint(4.5f, out Vector3 p1Pos, out Vector3 p1Fwd);
                SampleFuturePathPoint(9.5f, out Vector3 p2Pos, out Vector3 p2Fwd);
                SampleFuturePathPoint(14.5f, out Vector3 p3Pos, out Vector3 p3Fwd);
                Vector3 p1Right = new Vector3(p1Fwd.z, 0f, -p1Fwd.x);
                Vector3 p2Right = new Vector3(p2Fwd.z, 0f, -p2Fwd.x);
                Vector3 p3Right = new Vector3(p3Fwd.z, 0f, -p3Fwd.x);

                for (int i = 0; i < peds.Count; i++)
                {
                    PedestrianAgent ped = peds[i];
                    if (ped == null || ped.IsIndoors)
                    {
                        continue;
                    }

                    Vector3 pedPos = ped.transform.position;
                    Vector3 delta = pedPos - myPos;
                    delta.y = 0f;
                    float distSq = delta.sqrMagnitude;
                    if (distSq > maxCheckDistSq)
                    {
                        continue;
                    }

                    float fwdProj = Vector3.Dot(delta, myFwd);
                    float signedLat = Vector3.Dot(delta, myRight);
                    float latProj = Mathf.Abs(signedLat);
                    float activePad = ped.IsCrossing
                        ? crossingHalfWidthPad
                        : (ped.IsWaitingAtSignal ? waitingCurbPad : strictBodyHalfWidthPad);
                    if (ped.IsCrossing && latProj > 0.5f * width + 0.55f)
                    {
                        float latMoveAway = Vector3.Dot(ped.Velocity, myRight) * Mathf.Sign(signedLat);
                        if (latMoveAway > 0.25f)
                        {
                            activePad = 0.5f * width + 0.55f;
                        }
                    }
                    float pedMargin = ped.IsCrossing ? 1.20f : 0.80f;

                    bool inDirectPath = fwdProj > -0.25f && latProj <= activePad;
                    float bestGap = inDirectPath
                        ? (fwdProj - 0.5f * length - pedMargin)
                        : float.PositiveInfinity;

                    if (!inDirectPath && !ped.IsWaitingAtSignal)
                    {
                        if (TryCheckProbe(pedPos, p1Pos, p1Fwd, p1Right, 4.5f, activePad, pedMargin, out float g1))
                            bestGap = Mathf.Min(bestGap, g1);
                        if (TryCheckProbe(pedPos, p2Pos, p2Fwd, p2Right, 9.5f, activePad, pedMargin, out float g2))
                            bestGap = Mathf.Min(bestGap, g2);
                        if (TryCheckProbe(pedPos, p3Pos, p3Fwd, p3Right, 14.5f, activePad, pedMargin, out float g3))
                            bestGap = Mathf.Min(bestGap, g3);
                    }

                    if (!float.IsPositiveInfinity(bestGap))
                    {
                        ConsiderObstacle(Mathf.Max(0.01f, bestGap), 0f, ref minGap, ref leaderSpeed);
                    }
                }
            }

            // 2. Yield cleanly before any crosswalk that currently has pedestrian priority / active walkers
            IReadOnlyList<PedestrianCrosswalk> crosswalks = PedestrianCrosswalk.ActiveCrosswalks;
            if (crosswalks != null && crosswalks.Count > 0)
            {
                const float maxCwDistSq = 256.0f; // 16 m lookahead
                for (int i = 0; i < crosswalks.Count; i++)
                {
                    PedestrianCrosswalk cw = crosswalks[i];
                    if (cw == null || !cw.IsVehicleYieldRequired)
                    {
                        continue;
                    }

                    // If already inside an intersection connector or circulating on the roundabout ring, only yield
                    // to actively crossing pedestrians (never freeze the ring for someone waiting on the curb)
                    bool insideJunctionOrRing = currentConnector != null || (currentLane != null && currentLane.isRoundaboutArc);
                    if (insideJunctionOrRing && !cw.HasPedestriansCrossing)
                    {
                        continue;
                    }

                    Vector3 rel = cw.center - myPos;
                    rel.y = 0f;
                    if (rel.sqrMagnitude > maxCwDistSq)
                    {
                        continue;
                    }

                    Vector3 cwDir = cw.curbPointB - cw.curbPointA;
                    cwDir.y = 0f;
                    float cwLen = cwDir.magnitude;
                    if (cwLen < 0.5f)
                    {
                        continue;
                    }
                    cwDir /= cwLen;

                    // Vehicle must be crossing roughly perpendicular to the crosswalk (not driving parallel beside it)
                    if (Mathf.Abs(Vector3.Dot(myFwd, cwDir)) > 0.78f)
                    {
                        continue;
                    }

                    float fwdProj = Vector3.Dot(rel, myFwd);
                    float stopDist = fwdProj - 0.5f * length - cw.crosswalkWidth * 0.5f - 1.10f;
                    if (stopDist < -0.35f)
                    {
                        // Already inside or past the crosswalk; finish clearing instead of stopping on top of it
                        continue;
                    }

                    Vector3 noseAtCw = myPos + myFwd * fwdProj - cw.center;
                    noseAtCw.y = 0f;
                    if (Mathf.Abs(Vector3.Dot(noseAtCw, cwDir)) <= cwLen * 0.5f + 0.6f)
                    {
                        ConsiderObstacle(Mathf.Max(0.02f, stopDist), 0f, ref minGap, ref leaderSpeed);
                    }
                }
            }
        }

        private bool TryCheckProbe(
            Vector3 pedPos,
            Vector3 probePos,
            Vector3 probeFwd,
            Vector3 probeRight,
            float probeArcDist,
            float activePad,
            float pedMargin,
            out float gap)
        {
            Vector3 pDelta = pedPos - probePos;
            pDelta.y = 0f;
            float pFwd = Vector3.Dot(pDelta, probeFwd);
            float pLat = Mathf.Abs(Vector3.Dot(pDelta, probeRight));
            if (pFwd >= -2.6f && pFwd <= 3.2f && pLat <= activePad)
            {
                gap = probeArcDist + pFwd - 0.5f * length - pedMargin;
                return true;
            }
            gap = float.PositiveInfinity;
            return false;
        }

        private void SampleFuturePathPoint(float lookaheadMeters, out Vector3 samplePos, out Vector3 sampleFwd)
        {
            samplePos = transform.position + transform.forward * lookaheadMeters;
            sampleFwd = transform.forward;
            sampleFwd.y = 0f;
            sampleFwd = sampleFwd.sqrMagnitude > 1e-5f ? sampleFwd.normalized : Vector3.forward;

            if (currentLane != null)
            {
                float remLane = Mathf.Max(0f, currentLane.TotalLength - distanceAlongLane);
                JunctionConnector nextConn = GetUpcomingConnector();
                if (lookaheadMeters <= remLane || nextConn == null)
                {
                    currentLane.SampleAtDistance(Mathf.Min(currentLane.TotalLength, distanceAlongLane + lookaheadMeters), out samplePos, out sampleFwd);
                }
                else
                {
                    float remAfterLane = lookaheadMeters - remLane;
                    if (remAfterLane <= nextConn.TotalLength || nextConn.outgoingLane == null)
                    {
                        nextConn.SampleAtDistance(Mathf.Min(nextConn.TotalLength, remAfterLane), out samplePos, out sampleFwd);
                    }
                    else
                    {
                        float remAfterConn = remAfterLane - nextConn.TotalLength;
                        nextConn.outgoingLane.SampleAtDistance(Mathf.Min(nextConn.outgoingLane.TotalLength, remAfterConn), out samplePos, out sampleFwd);
                    }
                }
            }
            else if (currentConnector != null)
            {
                float remConn = Mathf.Max(0f, currentConnector.TotalLength - distanceAlongConnector);
                if (lookaheadMeters <= remConn || currentConnector.outgoingLane == null)
                {
                    currentConnector.SampleAtDistance(Mathf.Min(currentConnector.TotalLength, distanceAlongConnector + lookaheadMeters), out samplePos, out sampleFwd);
                }
                else
                {
                    currentConnector.outgoingLane.SampleAtDistance(Mathf.Min(currentConnector.outgoingLane.TotalLength, lookaheadMeters - remConn), out samplePos, out sampleFwd);
                }
            }

            sampleFwd.y = 0f;
            if (sampleFwd.sqrMagnitude > 1e-5f)
            {
                sampleFwd.Normalize();
            }
        }

        private static bool IsOnRoundaboutRing(VehicleAgent v)
        {
            return (v.currentLane != null && v.currentLane.isRoundaboutArc) ||
                   (v.currentConnector != null && v.currentConnector.isRoundaboutConnector && !v.currentConnector.isRoundaboutEntry);
        }

        private static bool IsEnteringRoundabout(VehicleAgent v)
        {
            return v.currentConnector != null && v.currentConnector.isRoundaboutEntry;
        }

        private bool HasConnectorClearancePriority(VehicleAgent other)
        {
            // Indian LHT roundabout right-of-way: circulating/exiting ring traffic always has priority over entering traffic
            bool myOnRing = IsOnRoundaboutRing(this);
            bool otherOnRing = IsOnRoundaboutRing(other);
            if (myOnRing && IsEnteringRoundabout(other))
            {
                return true;
            }
            if (IsEnteringRoundabout(this) && otherOnRing)
            {
                return false;
            }
            if (myOnRing && otherOnRing)
            {
                bool myExiting = currentConnector != null && currentConnector.isRoundaboutExit;
                bool otherExiting = other.currentConnector != null && other.currentConnector.isRoundaboutExit;
                if (myExiting != otherExiting)
                {
                    return myExiting;
                }
            }

            if (currentConnector != null && other.currentConnector == null)
            {
                return true;
            }
            if (currentConnector == null && other.currentConnector != null)
            {
                return false;
            }
            if (currentConnector != null && other.currentConnector != null)
            {
                float myRem = currentConnector.TotalLength - distanceAlongConnector;
                float otherRem = other.currentConnector.TotalLength - other.distanceAlongConnector;
                if (Mathf.Abs(myRem - otherRem) > 0.50f)
                {
                    return myRem < otherRem;
                }
            }
            return vehicleId < other.vehicleId;
        }

        private void EvaluateSpatialProximityObstacles(ref float minGap, ref float leaderSpeed)
        {
            const float maxCheckDistSq = 64.0f; // 8 m tight close-range anti-overlap check
            Vector3 myPos = transform.position;
            Vector3 myFwd = transform.forward;
            myFwd.y = 0f;
            if (myFwd.sqrMagnitude < 1e-6f)
            {
                return;
            }
            myFwd.Normalize();
            Vector3 myRight = new Vector3(myFwd.z, 0f, -myFwd.x);

            for (int i = 0; i < AllActiveAgents.Count; i++)
            {
                VehicleAgent other = AllActiveAgents[i];
                if (other == null || other == this || other._isCompleted || !other._isInitialized)
                {
                    continue;
                }

                if (_parkingState == ParkingState.None && other._parkingState != ParkingState.None)
                {
                    // Main-road traffic ignores cars parked/maneuvering inside a lot or waiting at the driveway mouth
                    bool intrudingOnRoad = other._parkingState == ParkingState.EnteringDriveway ||
                                           (other._parkingState == ParkingState.MergingToRoad && other._parkingCurveIndex > 0);
                    if (!intrudingOnRoad)
                    {
                        continue;
                    }
                }

                Vector3 delta = other.transform.position - myPos;
                delta.y = 0f;
                float distSq = delta.sqrMagnitude;
                if (distSq > maxCheckDistSq)
                {
                    continue;
                }

                float forwardProj = Vector3.Dot(delta, myFwd);
                float lateralProj = Mathf.Abs(Vector3.Dot(delta, myRight));

                Vector3 otherFwd = other.transform.forward;
                otherFwd.y = 0f;
                if (otherFwd.sqrMagnitude > 1e-6f)
                {
                    otherFwd.Normalize();
                }
                else
                {
                    otherFwd = myFwd;
                }

                float headingDot = Vector3.Dot(myFwd, otherFwd);
                float cosH = Mathf.Abs(headingDot);
                float sinH = Mathf.Sqrt(Mathf.Max(0f, 1.0f - cosH * cosH));

                float otherHalfLen = 0.5f * (other.length * cosH + other.width * sinH);
                float otherHalfWid = 0.5f * (other.width * cosH + other.length * sinH);
                float combinedHalfWidth = 0.5f * width + otherHalfWid;

                // If two cars somehow arrived at nearly the exact same spot, use the same strict total order
                if (Mathf.Abs(forwardProj) <= 0.15f)
                {
                    if (lateralProj < combinedHalfWidth && !HasConnectorClearancePriority(other))
                    {
                        ConsiderObstacle(0f, 0f, ref minGap, ref leaderSpeed);
                    }
                    continue;
                }

                if (forwardProj < 0f)
                {
                    continue;
                }

                // Ignore safely separated oncoming traffic in opposite lanes
                if (headingDot < -0.50f && lateralProj > combinedHalfWidth - 0.18f)
                {
                    continue;
                }

                // Ignore parallel vehicles cruising cleanly in an adjacent lane
                if (headingDot > 0.85f && currentLane != null && other.currentLane != null && currentLane != other.currentLane)
                {
                    if (lateralProj > combinedHalfWidth - 0.15f)
                    {
                        continue;
                    }
                }

                if (lateralProj > combinedHalfWidth + 0.08f)
                {
                    continue;
                }

                float spatialGap = forwardProj - 0.5f * length - otherHalfLen;

                // Symmetric crossing deadlock prevention & intra-junction wedge recovery
                Vector3 otherRight = new Vector3(otherFwd.z, 0f, -otherFwd.x);
                float otherFwdProj = Vector3.Dot(-delta, otherFwd);
                float otherLatProj = Mathf.Abs(Vector3.Dot(-delta, otherRight));
                float myHalfWidInOther = 0.5f * (width * cosH + length * sinH);
                bool mutualAhead = otherFwdProj > 0.10f && otherLatProj < (0.5f * other.width + myHalfWidInOther + 0.12f);
                bool bothStalled = speed <= 0.40f && other.speed <= 0.40f;
                bool myInJunctionOrRing = currentConnector != null || (currentLane != null && currentLane.isRoundaboutArc);
                bool differentSegment = (currentConnector != null && other.currentConnector != currentConnector) ||
                                        (currentLane != null && other.currentLane != currentLane);
                bool stalledInJunctionOrRing = myInJunctionOrRing &&
                                               _connectorStallSeconds >= 1.1f &&
                                               differentSegment &&
                                               bothStalled;

                if ((mutualAhead && headingDot < 0.75f) || stalledInJunctionOrRing)
                {
                    bool directlyBlockingNose = lateralProj < (0.5f * width + 0.20f) && spatialGap < 0.8f;
                    bool allowPriorityRelease = !directlyBlockingNose || stalledInJunctionOrRing;
                    if (allowPriorityRelease && HasConnectorClearancePriority(other))
                    {
                        continue;
                    }
                }

                float projectedLeaderSpeed = Mathf.Max(0f, other.speed * Mathf.Max(0f, headingDot));
                ConsiderObstacle(spatialGap, projectedLeaderSpeed, ref minGap, ref leaderSpeed);
            }
        }

        private void EvaluateLaneObstacles(
            float dt,
            JunctionConnector upcomingConnector,
            ref float minGap,
            ref float leaderSpeed)
        {
            // 1. Physical leader(s) ahead on the same LaneSegment
            IReadOnlyList<IRoadVehicle> laneVehicles = currentLane.Vehicles;
            for (int i = 0; i < laneVehicles.Count; i++)
            {
                IRoadVehicle other = laneVehicles[i];
                if (other == null || ReferenceEquals(other, this))
                {
                    continue;
                }

                bool isAhead = other.DistanceAlongLane > distanceAlongLane ||
                               (Mathf.Abs(other.DistanceAlongLane - distanceAlongLane) <= 0.05f && other.VehicleId < vehicleId);
                if (isAhead)
                {
                    float gap = (other.DistanceAlongLane - 0.5f * other.Length) -
                                (distanceAlongLane + 0.5f * length);
                    ConsiderObstacle(gap, other.Speed, ref minGap, ref leaderSpeed);
                }
            }

            // 1b. Parking Lot Courtesy Yielding: yield upstream of a driveway mouth when a car
            // is requesting exit onto this lane or turning into the parking lot (with anti-deadlock timeout)
            if (ParkingLotZone.TryFindActiveCourtesyLotOnLane(
                    currentLane.laneId,
                    vehicleId,
                    distanceAlongLane,
                    0.5f * length,
                    15.0f,
                    out _,
                    out float courtesyStopGap))
            {
                if (_courtesyYieldSeconds < 6.5f)
                {
                    ConsiderObstacle(Mathf.Max(0.02f, courtesyStopGap), 0f, ref minGap, ref leaderSpeed);
                    if (courtesyStopGap <= 6.0f && speed <= 1.5f)
                    {
                        _courtesyYieldSeconds += dt;
                    }
                }
            }
            else
            {
                _courtesyYieldSeconds = 0f;
            }

            if (upcomingConnector == null)
            {
                return;
            }

            float distToLaneEnd = (currentLane.TotalLength - distanceAlongLane) - 0.5f * length;
            float sStop = distToLaneEnd - StopBarOffsetMeters;

            // 2. Leader(s) already inside upcoming JunctionConnector
            IReadOnlyList<VehicleAgent> connVehicles = GetVehiclesOnConnector(upcomingConnector);
            for (int i = 0; i < connVehicles.Count; i++)
            {
                VehicleAgent other = connVehicles[i];
                if (other == null || other == this)
                {
                    continue;
                }

                float gap = distToLaneEnd + (other.distanceAlongConnector - 0.5f * other.length);
                ConsiderObstacle(gap, other.speed, ref minGap, ref leaderSpeed);
            }

            // 3. Leader(s) at the start of next LaneSegment
            LaneSegment nextLane = upcomingConnector.outgoingLane;
            if (nextLane != null)
            {
                IReadOnlyList<IRoadVehicle> nextVehicles = nextLane.Vehicles;
                for (int i = 0; i < nextVehicles.Count; i++)
                {
                    IRoadVehicle other = nextVehicles[i];
                    if (other == null || ReferenceEquals(other, this))
                    {
                        continue;
                    }

                    float gap = distToLaneEnd + upcomingConnector.TotalLength +
                                (other.DistanceAlongLane - 0.5f * other.Length);
                    ConsiderObstacle(gap, other.Speed, ref minGap, ref leaderSpeed);
                }
            }

            // 4. Conflicting or merging vehicles still clearing inside the intersection box
            bool hasConflictingVehicleInBox = false;
            if (upcomingConnector.intersectionNode != null && sStop >= -0.35f && sStop <= 12.0f)
            {
                bool isCirculatingRoundabout = upcomingConnector.isRoundaboutConnector && !upcomingConnector.isRoundaboutEntry;
                List<JunctionConnector> nodeConns = upcomingConnector.intersectionNode.connectors;
                for (int i = 0; i < nodeConns.Count; i++)
                {
                    JunctionConnector otherConn = nodeConns[i];
                    if (otherConn == null || otherConn == upcomingConnector)
                    {
                        continue;
                    }

                    IReadOnlyList<VehicleAgent> otherVehicles = GetVehiclesOnConnector(otherConn);
                    if (otherVehicles.Count == 0)
                    {
                        continue;
                    }

                    // Circulating roundabout traffic has right-of-way over entering vehicles,
                    // unless an entering vehicle is already deeply committed (>65%) into the shared merge.
                    if (isCirculatingRoundabout && otherConn.isRoundaboutEntry)
                    {
                        bool deeplyCommitted = false;
                        if (otherConn.outgoingLane == upcomingConnector.outgoingLane)
                        {
                            for (int vIdx = 0; vIdx < otherVehicles.Count; vIdx++)
                            {
                                VehicleAgent other = otherVehicles[vIdx];
                                if (other != null && other.distanceAlongConnector > otherConn.TotalLength * 0.65f)
                                {
                                    deeplyCommitted = true;
                                    break;
                                }
                            }
                        }

                        if (!deeplyCommitted)
                        {
                            continue;
                        }
                    }

                    if (otherConn.outgoingLane == upcomingConnector.outgoingLane ||
                        ConflictMatrix.DoConnectorsConflict(upcomingConnector, otherConn))
                    {
                        hasConflictingVehicleInBox = true;
                        ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                        break;
                    }
                }
            }

            // 5. Signalized Stop-Bar & Junction Box Spillback Check
            if (upcomingConnector.isSignalized)
            {
                SignalAspect aspect = upcomingConnector.EffectiveAspect;
                bool stopForSignal = false;

                if (aspect == SignalAspect.Red)
                {
                    // Stop cleanly behind the stop bar if not already committed over the crosswalk
                    float redSafeStop = (speed * speed) / (2.0f * 6.5f);
                    if (sStop >= 0.0f || (sStop >= -0.20f && speed <= 2.2f))
                    {
                        stopForSignal = true;
                    }
                    else if (sStop >= -0.35f && redSafeStop <= 1.2f)
                    {
                        stopForSignal = true;
                    }
                }
                else if (aspect == SignalAspect.Amber)
                {
                    // Exception: already past stop bar, or moving > 7 m/s and unable to stop safely before the crosswalk
                    // (never rush through on Amber if a conflicting vehicle is still inside the box)
                    float safeStopDist = (speed * speed) / (2.0f * 5.0f);
                    bool unableToStopSafely = !hasConflictingVehicleInBox && speed > 7.0f && (sStop < 2.5f || sStop < safeStopDist);
                    if (sStop >= 0.25f && !unableToStopSafely)
                    {
                        stopForSignal = true;
                    }
                }

                if (stopForSignal)
                {
                    ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                }

                // Junction Box Spillback Check: do not enter if downstream lane occupancy >= 90%
                // or entry gap < Length + 1.5 m with a slow/stopped rear-most vehicle (<= 3.0 m/s).
                if (sStop >= -0.35f && nextLane != null)
                {
                    float entryGap = GetLaneEntryGap(nextLane, out float rearSpeed);
                    if (nextLane.GetOccupancy() >= SpillbackOccupancyThreshold ||
                        (entryGap < length + SpillbackMinGapMargin && rearSpeed <= 3.0f))
                    {
                        ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                    }
                }
            }

            // 6. Roundabout Yield-on-Entry & Target-Arc Spillback Protection
            if (upcomingConnector.isRoundaboutEntry &&
                upcomingConnector.intersectionNode != null &&
                upcomingConnector.intersectionNode.roundaboutRing != null)
            {
                RoundaboutRing ring = upcomingConnector.intersectionNode.roundaboutRing;
                if (sStop >= -0.35f && sStop <= 12.5f)
                {
                    bool arcHasRoom = true;
                    if (nextLane != null)
                    {
                        float arcEntryGap = GetLaneEntryGap(nextLane, out float rearSpeed);
                        if (nextLane.GetOccupancy() >= 0.65f ||
                            (arcEntryGap < length + 2.2f && rearSpeed <= 4.0f))
                        {
                            arcHasRoom = false;
                        }
                    }

                    // Also refuse entry if our immediate roundabout exit corridor is already backed up
                    if (arcHasRoom && _route != null && routeLaneIndex + 1 < _route.connectors.Count)
                    {
                        JunctionConnector afterArcConn = _route.connectors[routeLaneIndex + 1];
                        if (afterArcConn != null && afterArcConn.isRoundaboutExit && afterArcConn.outgoingLane != null)
                        {
                            LaneSegment exitLane = afterArcConn.outgoingLane;
                            float exitGap = GetLaneEntryGap(exitLane, out float exitRearSpeed);
                            if (exitLane.GetOccupancy() >= 0.88f ||
                                (exitGap < length + 1.5f && exitRearSpeed <= 2.5f))
                            {
                                arcHasRoom = false;
                            }
                        }
                    }

                    bool canEnter = arcHasRoom && ring.EvaluateEntryGap(
                        upcomingConnector.EndPoint,
                        float.NaN,
                        roundaboutWaitSeconds,
                        out _,
                        out _);

                    if (!canEnter)
                    {
                        ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                        if (sStop <= 6.5f && speed <= 1.8f)
                        {
                            roundaboutWaitSeconds += dt;
                        }
                    }
                }
            }
        }

        private void EvaluateConnectorObstacles(ref float minGap, ref float leaderSpeed)
        {
            // 1. Leader(s) ahead inside the same JunctionConnector
            IReadOnlyList<VehicleAgent> sameConnVehicles = GetVehiclesOnConnector(currentConnector);
            for (int i = 0; i < sameConnVehicles.Count; i++)
            {
                VehicleAgent other = sameConnVehicles[i];
                if (other == null || other == this)
                {
                    continue;
                }

                if (other.distanceAlongConnector > distanceAlongConnector)
                {
                    float gap = (other.distanceAlongConnector - 0.5f * other.length) -
                                (distanceAlongConnector + 0.5f * length);
                    ConsiderObstacle(gap, other.speed, ref minGap, ref leaderSpeed);
                }
            }

            // 2. Vehicles on merging connectors sharing the same outgoingLane
            if (currentConnector.intersectionNode != null && currentConnector.outgoingLane != null)
            {
                float myRemaining = currentConnector.TotalLength - distanceAlongConnector;
                List<JunctionConnector> nodeConns = currentConnector.intersectionNode.connectors;
                for (int i = 0; i < nodeConns.Count; i++)
                {
                    JunctionConnector otherConn = nodeConns[i];
                    if (otherConn == null || otherConn == currentConnector ||
                        otherConn.outgoingLane != currentConnector.outgoingLane)
                    {
                        continue;
                    }

                    IReadOnlyList<VehicleAgent> otherVehicles = GetVehiclesOnConnector(otherConn);
                    for (int vIdx = 0; vIdx < otherVehicles.Count; vIdx++)
                    {
                        VehicleAgent other = otherVehicles[vIdx];
                        if (other == null || other == this)
                        {
                            continue;
                        }

                        float otherRemaining = otherConn.TotalLength - other.distanceAlongConnector;
                        bool otherAheadInMerge = otherRemaining < myRemaining - 0.05f ||
                                                 (Mathf.Abs(otherRemaining - myRemaining) <= 0.05f && other.vehicleId < vehicleId);
                        if (otherAheadInMerge)
                        {
                            float gap = (myRemaining - otherRemaining) - 0.5f * (length + other.length);
                            ConsiderObstacle(Mathf.Max(0.0f, gap), other.speed, ref minGap, ref leaderSpeed);
                        }
                    }
                }
            }

            // 3. Vehicles at the start of the outgoing LaneSegment
            LaneSegment outLane = currentConnector.outgoingLane;
            if (outLane != null)
            {
                float distToConnEnd = (currentConnector.TotalLength - distanceAlongConnector) - 0.5f * length;
                IReadOnlyList<IRoadVehicle> outVehicles = outLane.Vehicles;
                for (int i = 0; i < outVehicles.Count; i++)
                {
                    IRoadVehicle other = outVehicles[i];
                    if (other == null || ReferenceEquals(other, this))
                    {
                        continue;
                    }

                    float gap = distToConnEnd + (other.DistanceAlongLane - 0.5f * other.Length);
                    ConsiderObstacle(gap, other.Speed, ref minGap, ref leaderSpeed);
                }
            }
        }

        private static void ConsiderObstacle(float gap, float vLead, ref float minGap, ref float leaderSpeed)
        {
            if (gap < minGap || (Mathf.Abs(gap - minGap) < 0.05f && vLead < leaderSpeed))
            {
                minGap = gap;
                leaderSpeed = vLead;
            }
        }

        private static float GetLaneEntryGap(LaneSegment lane, out float rearSpeed)
        {
            rearSpeed = float.PositiveInfinity;
            IReadOnlyList<IRoadVehicle> vehicles = lane.Vehicles;
            if (vehicles.Count == 0)
            {
                return lane.TotalLength;
            }

            float minStart = lane.TotalLength;
            for (int i = 0; i < vehicles.Count; i++)
            {
                IRoadVehicle v = vehicles[i];
                if (v == null)
                {
                    continue;
                }

                float rearBumper = v.DistanceAlongLane - 0.5f * v.Length;
                if (rearBumper < minStart)
                {
                    minStart = rearBumper;
                    rearSpeed = v.Speed;
                }
            }

            return Mathf.Max(0f, minStart);
        }

        private void AdvanceAlongRoute(float deltaDistance)
        {
            float remainingMove = Mathf.Max(0f, deltaDistance);
            int guard = 0;

            while (remainingMove > 1e-6f && !_isCompleted && guard++ < 8)
            {
                if (currentLane != null)
                {
                    distanceAlongLane += remainingMove;
                    remainingMove = 0f;

                    float laneLen = currentLane.TotalLength;
                    if (distanceAlongLane >= laneLen)
                    {
                        float excess = distanceAlongLane - laneLen;
                        JunctionConnector nextConn = GetUpcomingConnector();

                        if (nextConn == null || nextConn.incomingLane != currentLane || nextConn.outgoingLane == null)
                        {
                            // Reached final sink lane end
                            CompleteTrip();
                            return;
                        }

                        // Transition LaneSegment -> JunctionConnector
                        currentLane.UnregisterVehicle(this);
                        currentLane = null;
                        distanceAlongLane = 0f;

                        currentConnector = nextConn;
                        distanceAlongConnector = 0f;
                        roundaboutWaitSeconds = 0f;
                        RegisterOnConnector(currentConnector);

                        if (currentConnector.intersectionNode != null)
                        {
                            RecordJunctionVisit(currentConnector.intersectionNode.nodeId);
                        }

                        remainingMove = excess;
                    }
                }
                else if (currentConnector != null)
                {
                    distanceAlongConnector += remainingMove;
                    remainingMove = 0f;

                    float connLen = currentConnector.TotalLength;
                    if (distanceAlongConnector >= connLen)
                    {
                        float excess = distanceAlongConnector - connLen;
                        LaneSegment nextLane = currentConnector.outgoingLane;

                        UnregisterFromConnector(currentConnector);
                        currentConnector = null;
                        distanceAlongConnector = 0f;

                        routeLaneIndex++;
                        if (nextLane == null || _route == null || routeLaneIndex >= _route.lanes.Count)
                        {
                            CompleteTrip();
                            return;
                        }

                        currentLane = nextLane;
                        distanceAlongLane = 0f;
                        currentLane.RegisterVehicle(this);
                        RecordCorridorVisit(currentLane.corridorId);

                        remainingMove = excess;
                    }
                }
                else
                {
                    CompleteTrip();
                    return;
                }
            }
        }

        private void CompleteTrip()
        {
            if (_isCompleted)
            {
                return;
            }

            _isCompleted = true;
            UnregisterFromAllRoadStructures();
            AllActiveAgents.Remove(this);

            if (_metricsManager != null)
            {
                _metricsManager.NotifyVehicleCompleted(this);
            }

            if (Application.isPlaying)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }

        private void DespawnDeadlockedVehicle()
        {
            if (_isCompleted)
            {
                return;
            }

            _isCompleted = true;
            UnregisterFromAllRoadStructures();
            AllActiveAgents.Remove(this);

            if (_metricsManager != null)
            {
                _metricsManager.UnregisterVehicleWithoutCompletion(this);
            }

            if (Application.isPlaying)
            {
                gameObject.SetActive(false);
                Destroy(gameObject);
            }
            else
            {
                DestroyImmediate(gameObject);
            }
        }

        private float ComputeAdaptiveTurnRate(float angleDiffDeg, bool obstacleNearby, bool isParkingManeuver)
        {
            float baseDegPerSec;
            switch (archetype)
            {
                case VehicleArchetype.CompactCar:
                    baseDegPerSec = isParkingManeuver ? 92f : 102f;
                    break;
                case VehicleArchetype.VanBus:
                    baseDegPerSec = isParkingManeuver ? 62f : 68f;
                    break;
                default:
                    baseDegPerSec = isParkingManeuver ? 78f : 88f;
                    break;
            }

            // Gentle speed-linked steering feel: calmer while cruising/creeping, never twitchy
            float speedScale = isParkingManeuver
                ? 1.0f
                : Mathf.Clamp(speed / 4.5f, 0.45f, 1.15f);

            // Unlock fast turning capability only when the turn angle is tight or an obstacle/vehicle is nearby
            float tightThreshold = isParkingManeuver ? 28f : 22f;
            float tightMaxAngle = isParkingManeuver ? 70f : 65f;
            float angleBoost = angleDiffDeg > tightThreshold
                ? Mathf.Lerp(1.0f, 2.6f, Mathf.InverseLerp(tightThreshold, tightMaxAngle, angleDiffDeg))
                : 1.0f;

            float obstacleBoost = obstacleNearby ? 2.15f : 1.0f;
            float turnMultiplier = Mathf.Max(angleBoost, obstacleBoost);
            return Mathf.Clamp(baseDegPerSec * speedScale * turnMultiplier, 28f, 260f);
        }

        private void UpdateTransformAndVisuals(float dt = 0f, bool immediate = false)
        {
            Vector3 pos = transform.position;
            Vector3 tan = transform.forward;

            if (currentLane != null)
            {
                currentLane.SampleAtDistance(distanceAlongLane, out pos, out tan);
            }
            else if (currentConnector != null)
            {
                currentConnector.SampleAtDistance(distanceAlongConnector, out pos, out tan);
            }

            tan.y = 0f;
            if (tan.sqrMagnitude > 1e-6f)
            {
                Quaternion targetRot = Quaternion.LookRotation(tan.normalized, Vector3.up);
                if (immediate || dt <= 0f)
                {
                    transform.SetPositionAndRotation(pos, targetRot);
                }
                else
                {
                    float angleDiff = Quaternion.Angle(transform.rotation, targetRot);
                    bool obstacleNearby = !float.IsPositiveInfinity(_lastObstacleGap) && _lastObstacleGap < 5.5f;
                    float maxDegPerSec = ComputeAdaptiveTurnRate(angleDiff, obstacleNearby, isParkingManeuver: false);
                    Quaternion smoothRot = Quaternion.RotateTowards(transform.rotation, targetRot, maxDegPerSec * dt);
                    transform.SetPositionAndRotation(pos, smoothRot);
                }
            }
            else
            {
                transform.position = pos;
            }

            if (_visuals != null)
            {
                bool leftSignal = false;
                bool rightSignal = false;

                if (currentConnector != null)
                {
                    leftSignal = currentConnector.turnType == TurnType.Left;
                    rightSignal = currentConnector.turnType == TurnType.Right;
                }
                else if (currentLane != null)
                {
                    JunctionConnector upcoming = GetUpcomingConnector();
                    if (upcoming != null)
                    {
                        float distToStopLine = currentLane.TotalLength - distanceAlongLane - 0.5f * length;
                        if (distToStopLine <= TurnSignalApproachMeters)
                        {
                            leftSignal = upcoming.turnType == TurnType.Left;
                            rightSignal = upcoming.turnType == TurnType.Right;
                        }
                    }
                }

                _visuals.UpdateVisuals(speed, acceleration, leftSignal, rightSignal, localSimTime);
            }
        }

        private void RecordJunctionVisit(string nodeId)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                return;
            }

            if (!_visitedJunctionIds.Contains(nodeId))
            {
                _visitedJunctionIds.Add(nodeId);
            }

            if (_metricsManager != null)
            {
                _metricsManager.NotifyJunctionTraversed(nodeId);
            }
        }

        private void RecordCorridorVisit(string corridorId)
        {
            if (string.IsNullOrEmpty(corridorId))
            {
                return;
            }

            if (!_visitedCorridorIds.Contains(corridorId))
            {
                _visitedCorridorIds.Add(corridorId);
            }

            if (_metricsManager != null)
            {
                _metricsManager.NotifyCorridorTraversed(corridorId);
            }
        }

        private void RegisterOnConnector(JunctionConnector connector)
        {
            if (connector == null)
            {
                return;
            }

            connector.RegisterVehicle(this);

            if (!ConnectorVehicleMap.TryGetValue(connector, out List<VehicleAgent> list))
            {
                list = new List<VehicleAgent>(4);
                ConnectorVehicleMap[connector] = list;
            }

            if (!list.Contains(this))
            {
                list.Add(this);
            }
        }

        private void UnregisterFromConnector(JunctionConnector connector)
        {
            if (connector == null)
            {
                return;
            }

            connector.UnregisterVehicle(this);

            if (ConnectorVehicleMap.TryGetValue(connector, out List<VehicleAgent> list))
            {
                list.Remove(this);
            }
        }

        private void TryInitiateParking()
        {
            if (!ParkingLotZone.TryFindAvailableLotOnLane(currentLane.laneId, distanceAlongLane, 4.5f, out ParkingLotZone lot))
            {
                return;
            }

            if (lot == null || lot.lotId == _lastCheckedLotId)
            {
                return;
            }

            _lastCheckedLotId = lot.lotId;

            // Do not clog severely jammed arterials by pulling into parking lots
            if (currentLane.GetOccupancy() >= 0.72f)
            {
                return;
            }

            // ~20% of passing sedans/compact cars decide to pull in when a stall is open
            int hash = (vehicleId * 37 + (lot.lotId != null ? lot.lotId.GetHashCode() : 0)) & 0x7FFFFFFF;
            if (hash % 100 >= 20)
            {
                return;
            }

            if (!lot.IsDrivewayFreeFor(vehicleId))
            {
                return;
            }

            // Ensure no other non-parked vehicle is currently occupying the driveway entrance or road mouth
            const float clearRadiusSq = 4.5f * 4.5f;
            for (int i = 0; i < AllActiveAgents.Count; i++)
            {
                VehicleAgent other = AllActiveAgents[i];
                if (other == null || other == this || other._isCompleted || !other._isInitialized || other._parkingState == ParkingState.Parked)
                {
                    continue;
                }

                Vector3 op = other.transform.position;
                Vector3 dMouth = op - lot.drivewayEntrancePoint;
                dMouth.y = 0f;
                if (dMouth.sqrMagnitude < clearRadiusSq)
                {
                    return;
                }

                Vector3 dRoad = op - lot.roadConnectionPoint;
                dRoad.y = 0f;
                if (dRoad.sqrMagnitude < clearRadiusSq)
                {
                    return;
                }
            }

            if (!lot.TryReserveStall(vehicleId, out int stallIdx, out ParkingStallSlot slot))
            {
                return;
            }

            if (!lot.TryAcquireDriveway(vehicleId))
            {
                lot.ReleaseStall(stallIdx, vehicleId);
                return;
            }

            // Signal entry courtesy request so trailing road cars yield cleanly while we turn in
            lot.SetEntryRequest(vehicleId);
            // Leave active road lane while retaining currentLane reference to rejoin cleanly on exit
            currentLane.UnregisterVehicle(this);
            _activeParkingLot = lot;
            _reservedStallIndex = stallIdx;
            _reservedStall = slot;
            _parkingCurveIndex = 0;
            _parkingDwellTimer = 6.0f + ((vehicleId * 17) % 9);
            _parkingStuckTimer = 0f;
            _recoverAttempts = 0;
            _parkingState = ParkingState.EnteringDriveway;
            waitSeconds = 0f;
        }

        private bool EvaluateParkingPathBlocked(Vector3 travelDir, out float speedScale)
        {
            speedScale = 1.0f;
            Vector3 myPos = transform.position;
            Vector3 travelRight = new Vector3(travelDir.z, 0f, -travelDir.x);

            for (int i = 0; i < AllActiveAgents.Count; i++)
            {
                VehicleAgent other = AllActiveAgents[i];
                if (other == null || other == this || other._isCompleted || !other._isInitialized || other._parkingState == ParkingState.Parked)
                {
                    continue;
                }

                Vector3 delta = other.transform.position - myPos;
                delta.y = 0f;
                if (delta.sqrMagnitude > 64.0f)
                {
                    continue;
                }

                float fwdProj = Vector3.Dot(delta, travelDir);
                if (fwdProj <= -0.15f)
                {
                    continue;
                }

                float latProj = Mathf.Abs(Vector3.Dot(delta, travelRight));
                Vector3 otherFwd = other.transform.forward;
                otherFwd.y = 0f;
                otherFwd = otherFwd.sqrMagnitude > 1e-6f ? otherFwd.normalized : travelDir;

                float cosH = Mathf.Abs(Vector3.Dot(travelDir, otherFwd));
                float sinH = Mathf.Sqrt(Mathf.Max(0f, 1.0f - cosH * cosH));
                float otherHalfLen = 0.5f * (other.length * cosH + other.width * sinH);
                float otherHalfWid = 0.5f * (other.width * cosH + other.length * sinH);

                if (latProj >= 0.5f * width + otherHalfWid + 0.18f)
                {
                    continue;
                }

                float gap = fwdProj - 0.5f * length - otherHalfLen;

                // Tie-breaker for nose-to-nose maneuvering cars when not directly nose-blocking
                if (gap < 0.8f && gap > 0.15f && other._parkingState != ParkingState.None && latProj > 0.5f * width)
                {
                    if (vehicleId < other.vehicleId)
                    {
                        continue;
                    }
                }

                if (gap <= 0.45f)
                {
                    speedScale = 0f;
                    return true;
                }

                if (gap < 3.0f)
                {
                    float s = Mathf.Clamp01((gap - 0.45f) / 2.55f);
                    if (s < speedScale)
                    {
                        speedScale = s;
                    }
                }
            }

            // Also yield to any pedestrian walking across the parking driveway or sidewalk ahead
            IReadOnlyList<PedestrianAgent> peds = PedestrianAgent.ActivePedestrians;
            if (peds != null)
            {
                float pedHalfW = 0.5f * width + 0.70f;
                for (int i = 0; i < peds.Count; i++)
                {
                    PedestrianAgent ped = peds[i];
                    if (ped == null || ped.IsIndoors)
                    {
                        continue;
                    }

                    Vector3 delta = ped.transform.position - myPos;
                    delta.y = 0f;
                    if (delta.sqrMagnitude > 49.0f)
                    {
                        continue;
                    }

                    float fwdProj = Vector3.Dot(delta, travelDir);
                    if (fwdProj <= -0.20f)
                    {
                        continue;
                    }

                    float latProj = Mathf.Abs(Vector3.Dot(delta, travelRight));
                    if (latProj > pedHalfW)
                    {
                        continue;
                    }

                    float pedGap = fwdProj - 0.5f * length - 0.85f;
                    if (pedGap <= 0.45f)
                    {
                        speedScale = 0f;
                        return true;
                    }

                    if (pedGap < 3.2f)
                    {
                        float s = Mathf.Clamp01((pedGap - 0.45f) / 2.75f);
                        if (s < speedScale)
                        {
                            speedScale = s;
                        }
                    }
                }
            }

            return false;
        }

        private bool MoveKinematicToward(Vector3 target, float moveSpeed, float dt, bool reverse, out bool blocked)
        {
            blocked = false;
            Vector3 pos = transform.position;
            Vector3 delta = target - pos;
            delta.y = 0f;
            float dist = delta.magnitude;

            if (dist > 1e-4f)
            {
                Vector3 travelDir = delta / dist;
                if (EvaluateParkingPathBlocked(travelDir, out float speedScale))
                {
                    blocked = true;
                    speed = 0f;
                    acceleration = -3.0f;
                    return false;
                }

                float effectiveSpeed = moveSpeed * speedScale;
                float step = Mathf.Min(dist, effectiveSpeed * dt);
                Vector3 nextPos = pos + travelDir * step;
                nextPos.y = Mathf.MoveTowards(pos.y, target.y, 1.5f * dt);
                transform.position = nextPos;

                if (dist > 0.06f && effectiveSpeed > 0.05f)
                {
                    Vector3 faceDir = reverse ? -travelDir : travelDir;
                    Quaternion targetRot = Quaternion.LookRotation(faceDir, Vector3.up);
                    float angleDiff = Quaternion.Angle(transform.rotation, targetRot);
                    bool obstacleNearby = speedScale < 0.85f;
                    float maxDegPerSec = ComputeAdaptiveTurnRate(angleDiff, obstacleNearby, isParkingManeuver: true);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, maxDegPerSec * dt);
                }

                speed = effectiveSpeed;
                acceleration = speedScale < 0.95f ? -1.5f : 0f;
                return dist <= 0.18f;
            }

            pos.y = Mathf.MoveTowards(pos.y, target.y, 1.5f * dt);
            transform.position = pos;
            speed = 0f;
            acceleration = 0f;
            return true;
        }

        private void StepParkingBehavior(float dt)
        {
            if (_activeParkingLot == null)
            {
                _parkingState = ParkingState.None;
                return;
            }

            bool leftSignal = false;
            bool rightSignal = false;
            bool blocked = false;
            bool checkStuck = false;

            switch (_parkingState)
            {
                case ParkingState.EnteringDriveway:
                    leftSignal = true;
                    checkStuck = true;
                    if (_activeParkingLot.entryCurvePoints != null && _activeParkingLot.entryCurvePoints.Count > 0)
                    {
                        Vector3 wp = _activeParkingLot.entryCurvePoints[_parkingCurveIndex];
                        if (MoveKinematicToward(wp, 4.6f, dt, false, out blocked))
                        {
                            _parkingCurveIndex++;
                            if (_parkingCurveIndex >= _activeParkingLot.entryCurvePoints.Count)
                            {
                                _parkingCurveIndex = 0;
                                _activeParkingLot.ReleaseDriveway(vehicleId);
                                _parkingState = ParkingState.DrivingToAisle;
                            }
                        }
                    }
                    else if (MoveKinematicToward(_activeParkingLot.drivewayEntrancePoint, 4.6f, dt, false, out blocked))
                    {
                        _activeParkingLot.ReleaseDriveway(vehicleId);
                        _parkingState = ParkingState.DrivingToAisle;
                    }
                    break;

                case ParkingState.DrivingToAisle:
                    leftSignal = true;
                    checkStuck = true;
                    if (MoveKinematicToward(_reservedStall.aisleApproachPosition, 3.8f, dt, false, out blocked))
                    {
                        _parkingState = ParkingState.DrivingToStall;
                    }
                    break;

                case ParkingState.DrivingToStall:
                    checkStuck = true;
                    if (MoveKinematicToward(_reservedStall.worldPosition, 2.9f, dt, false, out blocked))
                    {
                        transform.position = _reservedStall.worldPosition;
                        transform.rotation = _reservedStall.worldRotation;
                        speed = 0f;
                        acceleration = 0f;
                        _parkingStuckTimer = 0f;
                        _parkingState = ParkingState.Parked;
                    }
                    break;

                case ParkingState.Parked:
                    speed = 0f;
                    acceleration = 0f;
                    _parkingDwellTimer -= dt;
                    if (_parkingDwellTimer <= 0f)
                    {
                        _parkingStuckTimer = 0f;
                        _parkingState = ParkingState.ReversingToAisle;
                    }
                    break;

                case ParkingState.ReversingToAisle:
                    rightSignal = true;
                    checkStuck = true;
                    if (MoveKinematicToward(_reservedStall.aisleApproachPosition, 2.3f, dt, true, out blocked))
                    {
                        _parkingState = ParkingState.ExitingDriveway;
                    }
                    break;

                case ParkingState.ExitingDriveway:
                    rightSignal = true;
                    checkStuck = true;
                    if (!_activeParkingLot.IsDrivewayFreeFor(vehicleId))
                    {
                        speed = 0f;
                        acceleration = -2.0f;
                        checkStuck = false;
                        break;
                    }
                    if (MoveKinematicToward(_activeParkingLot.drivewayEntrancePoint, 3.6f, dt, false, out blocked))
                    {
                        if (_activeParkingLot.TryAcquireDriveway(vehicleId))
                        {
                            _parkingCurveIndex = 0;
                            _parkingState = ParkingState.MergingToRoad;
                        }
                        else
                        {
                            speed = 0f;
                            acceleration = -2.0f;
                        }
                    }
                    break;

                case ParkingState.MergingToRoad:
                {
                    rightSignal = true;
                    if (currentLane == null)
                    {
                        ReleaseActiveParkingStall();
                        _parkingState = ParkingState.None;
                        return;
                    }

                    float rejoinDist = Mathf.Clamp(
                        _activeParkingLot.laneEntryDistance + 5.0f,
                        2.0f,
                        Mathf.Max(2.0f, currentLane.TotalLength - 6.0f));

                    // Signal road-courtesy exit request so approaching road cars yield to let us merge out
                    _activeParkingLot.SetExitRequest(vehicleId);

                    // Yield at the driveway mouth until the target road lane has a safe gap or upstream car yields
                    if (_parkingCurveIndex == 0)
                    {
                        _parkingStuckTimer += dt;
                        float backWindow = _parkingStuckTimer >= 3.5f ? 3.8f : 5.5f;
                        float frontWindow = _parkingStuckTimer >= 3.5f ? 3.0f : 4.2f;
                        bool roadClear = true;
                        IReadOnlyList<IRoadVehicle> laneVehs = currentLane.Vehicles;
                        for (int i = 0; i < laneVehs.Count; i++)
                        {
                            IRoadVehicle other = laneVehs[i];
                            if (other == null || other.VehicleId == vehicleId)
                            {
                                continue;
                            }

                            float otherDist = other.DistanceAlongLane;
                            if (otherDist >= rejoinDist - backWindow && otherDist <= rejoinDist + frontWindow)
                            {
                                // If an upstream road car has courteously stopped/yielded behind the driveway mouth,
                                // accept the courtesy gap and merge smoothly in front of it!
                                bool upstreamYielding = otherDist <= rejoinDist - 2.2f && other.Speed <= 0.65f;
                                if (!upstreamYielding)
                                {
                                    roadClear = false;
                                    break;
                                }
                            }
                        }

                        if (!roadClear)
                        {
                            speed = 0f;
                            acceleration = -2.0f;
                            break;
                        }
                        _parkingStuckTimer = 0f;
                    }
                    else
                    {
                        checkStuck = true;
                    }

                    bool finishedMerge;
                    if (_activeParkingLot.exitCurvePoints != null && _activeParkingLot.exitCurvePoints.Count > 0)
                    {
                        Vector3 wp = _activeParkingLot.exitCurvePoints[_parkingCurveIndex];
                        finishedMerge = false;
                        if (MoveKinematicToward(wp, 4.4f, dt, false, out blocked))
                        {
                            _parkingCurveIndex++;
                            if (_parkingCurveIndex >= _activeParkingLot.exitCurvePoints.Count)
                            {
                                finishedMerge = true;
                            }
                        }
                    }
                    else
                    {
                        Vector3 rejoinWorld = currentLane.SamplePosition(rejoinDist);
                        finishedMerge = MoveKinematicToward(rejoinWorld, 4.4f, dt, false, out blocked);
                    }

                    if (finishedMerge)
                    {
                        ReleaseActiveParkingStall();
                        _hasParkedThisTrip = true;
                        _parkingState = ParkingState.None;
                        distanceAlongLane = rejoinDist;
                        speed = 3.8f;
                        acceleration = 1.0f;
                        currentLane.RegisterVehicle(this);
                        UpdateTransformAndVisuals(0f, immediate: true);
                        return;
                    }
                    break;
                }

                case ParkingState.Recovering:
                    leftSignal = true;
                    rightSignal = true;
                    _recoverTimer -= dt;
                    bool reachedRecover = MoveKinematicToward(_recoverTarget, 2.2f, dt, _recoverReverse, out _);
                    if (reachedRecover || _recoverTimer <= 0f)
                    {
                        _parkingStuckTimer = 0f;
                        _parkingState = _recoverResumeState;
                    }
                    break;
            }

            // Stuck/deadlock recovery: if blocked for >= 2.2s during maneuvering, gently adjust approach angle (capped at 2 attempts)
            if (checkStuck)
            {
                if (blocked || speed < 0.25f)
                {
                    _parkingStuckTimer += dt;
                    if (_parkingStuckTimer >= 2.2f)
                    {
                        _parkingStuckTimer = 0f;
                        _recoverAttempts++;
                        if (_recoverAttempts > 2)
                        {
                            // Avoid infinite oscillation inside lot: advance cleanly to next parking stage
                            _recoverAttempts = 0;
                            if (_parkingState == ParkingState.DrivingToAisle || _parkingState == ParkingState.DrivingToStall)
                            {
                                transform.position = _reservedStall.worldPosition;
                                transform.rotation = _reservedStall.worldRotation;
                                _parkingState = ParkingState.Parked;
                            }
                            else if (_parkingState == ParkingState.ReversingToAisle)
                            {
                                _parkingState = ParkingState.ExitingDriveway;
                            }
                            else if (_parkingState == ParkingState.EnteringDriveway)
                            {
                                _activeParkingLot.ReleaseDriveway(vehicleId);
                                _parkingState = ParkingState.DrivingToAisle;
                            }
                        }
                        else
                        {
                            _recoverResumeState = _parkingState;
                            _recoverReverse = (_parkingState != ParkingState.ReversingToAisle);
                            _recoverTimer = 1.0f;
                            float sideSign = ((vehicleId + _recoverAttempts) % 2 == 0) ? 1f : -1f;
                            Vector3 fwd = transform.forward;
                            fwd.y = 0f;
                            fwd = fwd.sqrMagnitude > 1e-6f ? fwd.normalized : Vector3.forward;
                            Vector3 right = new Vector3(fwd.z, 0f, -fwd.x);
                            Vector3 offset = (_recoverReverse ? -fwd : fwd) * 1.15f + right * (sideSign * 0.55f);
                            _recoverTarget = transform.position + offset;
                            _recoverTarget.y = transform.position.y;
                            _parkingState = ParkingState.Recovering;
                        }
                    }
                }
                else
                {
                    _parkingStuckTimer = 0f;
                }
            }

            if (_visuals != null)
            {
                _visuals.UpdateVisuals(speed, acceleration, leftSignal, rightSignal, localSimTime);
            }
        }

        private void ReleaseActiveParkingStall()
        {
            if (_activeParkingLot != null)
            {
                _activeParkingLot.ReleaseDriveway(vehicleId);
                if (_reservedStallIndex >= 0)
                {
                    _activeParkingLot.ReleaseStall(_reservedStallIndex, vehicleId);
                }
            }
            _activeParkingLot = null;
            _reservedStallIndex = -1;
            _parkingStuckTimer = 0f;
            _recoverTimer = 0f;
            _recoverAttempts = 0;
        }

        private void UnregisterFromAllRoadStructures()
        {
            ReleaseActiveParkingStall();
            _parkingState = ParkingState.None;

            if (currentLane != null)
            {
                currentLane.UnregisterVehicle(this);
                currentLane = null;
            }

            if (currentConnector != null)
            {
                UnregisterFromConnector(currentConnector);
                currentConnector = null;
            }
        }
    }
}
