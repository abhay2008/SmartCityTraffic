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
    public class VehicleAgent : MonoBehaviour, IPriorityRoadVehicle
    {
        // Urban IDM Constants (SPEC 6.4)
        public const float IdmTimeHeadway = 1.1f;
        public const float IdmMaxAccel = 2.4f;
        public const float IdmComfortDecel = 2.8f;
        public const float IdmMinGap = 1.8f;
        public const float IdmMaxDecel = -6.5f;
        public const float StopBarOffsetMeters = 0.4f;
        public const float TurnSignalApproachMeters = 22.0f;
        public const float SpillbackOccupancyThreshold = 0.90f;
        public const float SpillbackMinGapMargin = 1.5f;
        public const float MaxSubStepSeconds = 0.02f;

        // Pure Pursuit & Ackermann Steering Constants
        private const float MaxLateralComfortAccel = 3.2f;
        private const float MinLookaheadMeters = 3.0f;
        private const float MaxLookaheadMeters = 11.0f;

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
        [SerializeField] private float pcuWeight = 1.0f;
        [SerializeField] private bool isEmergencyPriority;
        [SerializeField] private bool isBusPriority;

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

        private RoutePlan _route;
        private SimulationMetricsManager _metricsManager;
        private VehicleVisuals _visuals;
        private bool _isInitialized;
        private bool _isCompleted;
        private bool _hasSmoothedPose;
        private Quaternion _smoothedRotation = Quaternion.identity;
        private Vector3 _smoothedPosition;
        private float _lateralLaneOffset;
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
        public LaneSegment CurrentLane => currentLane;
        public JunctionConnector UpcomingConnector => GetUpcomingConnector();

        public VehicleArchetype Archetype => archetype;
        public float PcuWeight => pcuWeight > 0f ? pcuWeight : 1.0f;
        public bool IsEmergencyPriority => isEmergencyPriority;
        public bool IsBusPriority => isBusPriority;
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
            isEmergencyPriority = false;
            isBusPriority = false;

            switch (vehicleArchetype)
            {
                case VehicleArchetype.TwoWheeler:
                    length = 2.0f;
                    width = 0.80f;
                    height = 1.15f;
                    maxCruiseSpeed = 15.5f;
                    archetypeSpeedMultiplier = 1.06f;
                    pcuWeight = 0.50f;
                    break;
                case VehicleArchetype.AutoRickshaw:
                    length = 2.7f;
                    width = 1.35f;
                    height = 1.70f;
                    maxCruiseSpeed = 12.0f;
                    archetypeSpeedMultiplier = 0.86f;
                    pcuWeight = 0.75f;
                    break;
                case VehicleArchetype.CompactCar:
                    length = 3.8f;
                    width = 1.75f;
                    height = 1.45f;
                    maxCruiseSpeed = 15.0f;
                    archetypeSpeedMultiplier = 1.02f;
                    pcuWeight = 1.00f;
                    break;
                case VehicleArchetype.VanBus:
                    length = 6.2f;
                    width = 2.15f;
                    height = 2.45f;
                    maxCruiseSpeed = 12.5f;
                    archetypeSpeedMultiplier = 0.88f;
                    pcuWeight = 2.50f;
                    isBusPriority = true;
                    break;
                case VehicleArchetype.BmtcBus:
                    length = 9.0f;
                    width = 2.45f;
                    height = 3.00f;
                    maxCruiseSpeed = 11.8f;
                    archetypeSpeedMultiplier = 0.84f;
                    pcuWeight = 2.50f;
                    isBusPriority = true;
                    break;
                case VehicleArchetype.Ambulance:
                    length = 5.6f;
                    width = 2.05f;
                    height = 2.45f;
                    maxCruiseSpeed = 17.5f;
                    archetypeSpeedMultiplier = 1.22f;
                    pcuWeight = 1.25f;
                    isEmergencyPriority = true;
                    break;
                default: // Sedan
                    length = 4.5f;
                    width = 1.85f;
                    height = 1.50f;
                    maxCruiseSpeed = 14.5f;
                    archetypeSpeedMultiplier = 1.00f;
                    pcuWeight = 1.00f;
                    break;
            }
        }

        public void Initialize(
            int id,
            VehicleArchetype vehicleArchetype,
            RoutePlan routePlan,
            SimulationMetricsManager metricsManager,
            float initialSpeed = -1f,
            int paintIndex = -1)
        {
            vehicleId = id;
            ConfigureArchetype(vehicleArchetype);
            _route = routePlan;
            _metricsManager = metricsManager;
            _visuals = GetComponent<VehicleVisuals>();
            _isCompleted = false;
            _hasSmoothedPose = false;
            waitSeconds = 0f;
            roundaboutWaitSeconds = 0f;
            localSimTime = 0f;
            acceleration = 0f;
            _visitedJunctionIds.Clear();
            _visitedCorridorIds.Clear();

            // Deterministic, LHT-safe micro-offset inside the lane (negative = toward left kerb)
            float hash01 = Mathf.Abs(Mathf.Sin(id * 12.9898f + 78.233f) * 43758.5453f) % 1.0f;
            if (vehicleArchetype == VehicleArchetype.TwoWheeler)
            {
                _lateralLaneOffset = Mathf.Lerp(-0.42f, -0.08f, hash01);
            }
            else if (vehicleArchetype == VehicleArchetype.AutoRickshaw)
            {
                _lateralLaneOffset = Mathf.Lerp(-0.24f, 0.08f, hash01);
            }
            else if (vehicleArchetype == VehicleArchetype.BmtcBus || vehicleArchetype == VehicleArchetype.VanBus)
            {
                _lateralLaneOffset = -0.06f;
            }
            else
            {
                _lateralLaneOffset = Mathf.Lerp(-0.12f, 0.12f, hash01);
            }

            if (_visuals != null)
            {
                _visuals.EnsureInitialized();
                _visuals.ConfigureArchetypeStyle(vehicleArchetype, paintIndex);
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

            routeLaneIndex = 0;
            currentConnector = null;
            currentLane = _route.lanes[0];
            distanceAlongLane = Mathf.Min(currentLane.TotalLength * 0.25f, length * 0.5f + 0.6f);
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
            UpdateTransformAndVisuals(0f);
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

            JunctionConnector upcomingConnector = GetUpcomingConnector();
            float targetDesiredSpeed = ComputeDesiredSpeed(upcomingConnector);
            desiredSpeed = targetDesiredSpeed;

            EvaluateObstacles(dt, upcomingConnector, out float minGap, out float leaderSpeed);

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

            acceleration = Mathf.Clamp(IdmMaxAccel * (freeTerm - interactionTerm), IdmMaxDecel, IdmMaxAccel);
            speed = Mathf.Clamp(speed + acceleration * dt, 0f, targetDesiredSpeed);

            if (speed <= 1.5f)
            {
                waitSeconds += dt;
                if (_metricsManager != null)
                {
                    _metricsManager.RecordDelayPcuSeconds(PcuWeight * dt);
                }
            }

            AdvanceAlongRoute(speed * dt);

            if (!_isCompleted)
            {
                UpdateTransformAndVisuals(dt);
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

            // Curvature-aware cornering speed cap (v_curve = sqrt(a_lat / kappa))
            float curveCap = ComputeCurvatureSpeedCap(upcomingConnector);
            baseLimit = Mathf.Min(baseLimit, curveCap);

            float scenarioScale = (_metricsManager != null && _metricsManager.ActiveScenario == SimulationScenario.RainSlowdown && !isEmergencyPriority)
                ? 0.65f
                : 1.0f;
            return Mathf.Max(2.0f, Mathf.Min(maxCruiseSpeed, baseLimit * archetypeSpeedMultiplier) * scenarioScale);
        }

        private float ComputeCurvatureSpeedCap(JunctionConnector upcomingConnector)
        {
            SampleAlongActivePath(0f, upcomingConnector, out _, out Vector3 tanNow);
            SampleAlongActivePath(10.0f, upcomingConnector, out _, out Vector3 tanAhead);
            tanNow.y = 0f;
            tanAhead.y = 0f;
            if (tanNow.sqrMagnitude < 1e-6f || tanAhead.sqrMagnitude < 1e-6f)
            {
                return maxCruiseSpeed;
            }

            float angleRad = Vector3.Angle(tanNow.normalized, tanAhead.normalized) * Mathf.Deg2Rad;
            if (angleRad < 0.06f)
            {
                return maxCruiseSpeed;
            }

            float curvature = angleRad / 10.0f;
            return Mathf.Clamp(Mathf.Sqrt(MaxLateralComfortAccel / Mathf.Max(0.005f, curvature)), 5.5f, maxCruiseSpeed);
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

                if (other.DistanceAlongLane > distanceAlongLane)
                {
                    float gap = (other.DistanceAlongLane - 0.5f * other.Length) -
                                (distanceAlongLane + 0.5f * length);
                    ConsiderObstacle(gap, other.Speed, ref minGap, ref leaderSpeed);
                }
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

                    // Circulating roundabout traffic has right-of-way over entering vehicles.
                    if (isCirculatingRoundabout && otherConn.isRoundaboutEntry)
                    {
                        continue;
                    }

                    IReadOnlyList<VehicleAgent> otherVehicles = GetVehiclesOnConnector(otherConn);
                    if (otherVehicles.Count == 0)
                    {
                        continue;
                    }

                    if (otherConn.outgoingLane == upcomingConnector.outgoingLane ||
                        ConflictMatrix.DoConnectorsConflict(upcomingConnector, otherConn))
                    {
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
                    if (sStop >= -0.35f)
                    {
                        stopForSignal = true;
                    }
                }
                else if (aspect == SignalAspect.Amber)
                {
                    // Exception: already past stop bar, or moving > 8 m/s and unable to stop safely within < 2.5 m / stopping distance
                    float safeStopDist = (speed * speed) / (2.0f * 5.0f);
                    bool unableToStopSafely = speed > 8.0f && (sStop < 2.5f || sStop < safeStopDist);
                    if (sStop >= 0f && !unableToStopSafely)
                    {
                        stopForSignal = true;
                    }
                }

                if (stopForSignal)
                {
                    ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                }

                // Road Incident Check & Junction Box Spillback Check: do not enter blocked or full downstream link
                if (sStop >= -0.35f && nextLane != null)
                {
                    if (nextLane.isBlockedByIncident)
                    {
                        ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                    }
                    else
                    {
                        float entryGap = GetLaneEntryGap(nextLane, out float rearSpeed);
                        if (nextLane.GetOccupancy() >= SpillbackOccupancyThreshold ||
                            (entryGap < length + SpillbackMinGapMargin && rearSpeed <= 3.5f))
                        {
                            ConsiderObstacle(Mathf.Max(0.02f, sStop), 0f, ref minGap, ref leaderSpeed);
                            if (_metricsManager != null && sStop <= 6.0f && speed <= 1.0f)
                            {
                                _metricsManager.ReportSpillbackHold(this);
                            }
                        }
                    }
                }
            }

            // 6. Roundabout Yield-on-Entry
            if (upcomingConnector.isRoundaboutEntry &&
                upcomingConnector.intersectionNode != null &&
                upcomingConnector.intersectionNode.roundaboutRing != null)
            {
                RoundaboutRing ring = upcomingConnector.intersectionNode.roundaboutRing;
                if (sStop >= -0.35f && sStop <= 26.0f)
                {
                    bool canEnter = ring.EvaluateEntryGap(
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
                        if (otherRemaining < myRemaining)
                        {
                            float gap = (myRemaining - otherRemaining) - 0.5f * (length + other.length);
                            ConsiderObstacle(Mathf.Max(0.05f, gap), other.speed, ref minGap, ref leaderSpeed);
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

        private void SampleAlongActivePath(
            float forwardOffset,
            JunctionConnector upcomingConnector,
            out Vector3 position,
            out Vector3 tangent)
        {
            position = transform.position;
            tangent = transform.forward;

            if (currentLane != null)
            {
                float d = distanceAlongLane + forwardOffset;
                float laneLen = currentLane.TotalLength;
                if (d <= laneLen || upcomingConnector == null)
                {
                    currentLane.SampleAtDistance(Mathf.Clamp(d, 0f, laneLen), out position, out tangent);
                    return;
                }

                float connDist = d - laneLen;
                float connLen = upcomingConnector.TotalLength;
                if (connDist <= connLen || upcomingConnector.outgoingLane == null)
                {
                    upcomingConnector.SampleAtDistance(Mathf.Clamp(connDist, 0f, connLen), out position, out tangent);
                    return;
                }

                float nextDist = connDist - connLen;
                LaneSegment nextLane = upcomingConnector.outgoingLane;
                nextLane.SampleAtDistance(Mathf.Clamp(nextDist, 0f, nextLane.TotalLength), out position, out tangent);
                return;
            }

            if (currentConnector != null)
            {
                float d = distanceAlongConnector + forwardOffset;
                float connLen = currentConnector.TotalLength;
                if (d <= connLen || currentConnector.outgoingLane == null)
                {
                    currentConnector.SampleAtDistance(Mathf.Clamp(d, 0f, connLen), out position, out tangent);
                    return;
                }

                float outDist = d - connLen;
                LaneSegment outLane = currentConnector.outgoingLane;
                outLane.SampleAtDistance(Mathf.Clamp(outDist, 0f, outLane.TotalLength), out position, out tangent);
            }
        }

        private void UpdateTransformAndVisuals(float dt)
        {
            JunctionConnector upcoming = GetUpcomingConnector();
            SampleAlongActivePath(0f, upcoming, out Vector3 basePos, out Vector3 localTan);
            localTan.y = 0f;
            Vector3 normalizedTan = localTan.sqrMagnitude > 1e-6f ? localTan.normalized : transform.forward;

            // Subtle LHT-safe lateral offset within the lane (attenuated inside tight junctions)
            Vector3 rightVec = new Vector3(normalizedTan.z, 0f, -normalizedTan.x);
            float lateralScale = currentConnector != null ? 0.35f : 1.0f;
            Vector3 targetPos = basePos + rightVec * (_lateralLaneOffset * lateralScale);

            // Pure Pursuit lookahead steering across lane -> connector -> next lane boundaries
            float lookahead = Mathf.Clamp(speed * 0.45f, MinLookaheadMeters, MaxLookaheadMeters);
            SampleAlongActivePath(lookahead, upcoming, out Vector3 lookaheadBasePos, out Vector3 lookaheadTan);
            lookaheadTan.y = 0f;
            Vector3 lookaheadRight = lookaheadTan.sqrMagnitude > 1e-6f
                ? new Vector3(lookaheadTan.normalized.z, 0f, -lookaheadTan.normalized.x)
                : rightVec;
            Vector3 lookaheadPos = lookaheadBasePos + lookaheadRight * (_lateralLaneOffset * lateralScale);

            Vector3 pursuitDir = lookaheadPos - targetPos;
            pursuitDir.y = 0f;
            Vector3 desiredHeading = pursuitDir.sqrMagnitude > 0.04f ? pursuitDir.normalized : normalizedTan;

            // Blend smoothly toward local tangent at crawl speeds so queued cars sit neatly at stop bars
            float pursuitWeight = Mathf.Clamp01(speed / 2.2f);
            Vector3 finalHeading = Vector3.Slerp(normalizedTan, desiredHeading, pursuitWeight);
            finalHeading.y = 0f;
            Quaternion targetRot = finalHeading.sqrMagnitude > 1e-6f
                ? Quaternion.LookRotation(finalHeading.normalized, Vector3.up)
                : transform.rotation;

            if (!_hasSmoothedPose || dt <= 0f)
            {
                _smoothedPosition = targetPos;
                _smoothedRotation = targetRot;
                _hasSmoothedPose = true;
            }
            else
            {
                // Smooth lateral blend + Ackermann yaw-rate clamping for fluid cornering
                float posLerp = 1.0f - Mathf.Exp(-18.0f * dt);
                _smoothedPosition = Vector3.Lerp(_smoothedPosition, targetPos, posLerp);

                float wheelbase = Mathf.Max(1.6f, length * 0.58f);
                float maxYawRateDeg = Mathf.Clamp((Mathf.Max(speed, 2.5f) / wheelbase) * 1.45f, 1.4f, 5.2f) * Mathf.Rad2Deg;
                _smoothedRotation = Quaternion.RotateTowards(_smoothedRotation, targetRot, maxYawRateDeg * dt);
            }

            transform.SetPositionAndRotation(_smoothedPosition, _smoothedRotation);

            if (_visuals != null)
            {
                bool leftSignal = false;
                bool rightSignal = false;

                if (currentConnector != null)
                {
                    leftSignal = currentConnector.turnType == TurnType.Left;
                    rightSignal = currentConnector.turnType == TurnType.Right;
                }
                else if (currentLane != null && upcoming != null)
                {
                    float distToStopLine = currentLane.TotalLength - distanceAlongLane - 0.5f * length;
                    if (distToStopLine <= TurnSignalApproachMeters)
                    {
                        leftSignal = upcoming.turnType == TurnType.Left;
                        rightSignal = upcoming.turnType == TurnType.Right;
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

        private void UnregisterFromAllRoadStructures()
        {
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
