using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;

namespace SmartCityTraffic.TrafficAI
{
    public enum PedestrianMood
    {
        Happy = 0,
        Neutral = 1,
        Angry = 2
    }

    /// <summary>
    /// Purely kinematic pedestrian walker implementing:
    /// - Tactical Layer (Zeng et al., 2017): POI-to-POI routing, curb-side waiting detection,
    ///   pedestrian signal compliance (Green WALK / Red DON'T WALK), and look-both-ways gap check.
    /// - Operational Layer (Helbing &amp; Molnar, 1995): Social Force Model (driving force + exponential
    ///   pedestrian-pedestrian repulsion + vehicle avoidance) with zero Rigidbodies/Colliders.
    /// </summary>
    [DisallowMultipleComponent]
    [NoAutoStaticsCleanup]
    public class PedestrianAgent : MonoBehaviour
    {
        private static readonly int ColorProp = Shader.PropertyToID("_Color");
        private static readonly List<PedestrianAgent> AllActivePedestrians = new List<PedestrianAgent>(96);

        // Helbing Social Force Model + Hard Non-Overlap parameters
        private const float RelaxationTimeTau = 0.40f;
        private const float PedRepulsionStrengthA = 3.2f;
        private const float PedRepulsionRangeB = 0.42f;
        private const float PersonalRadius = 0.38f;
        private const float HardSeparationDist = 0.80f;
        private const float CrossingHardSeparationDist = 0.44f;
        private const float UnstuckHardSeparationDist = 0.42f;
        private const float MaxSocialAccel = 8.0f;
        private const float MaxSidewalkLateralDev = 0.68f;

        private static readonly Color[] ShirtPalette =
        {
            new Color(0.86f, 0.28f, 0.26f, 1f), // Crimson
            new Color(0.22f, 0.56f, 0.88f, 1f), // Sky Blue
            new Color(0.92f, 0.72f, 0.18f, 1f), // Mustard Yellow
            new Color(0.24f, 0.74f, 0.54f, 1f), // Mint Teal
            new Color(0.84f, 0.46f, 0.18f, 1f), // Terracotta Orange
            new Color(0.62f, 0.38f, 0.82f, 1f), // Lavender Purple
            new Color(0.90f, 0.92f, 0.95f, 1f), // Crisp White
            new Color(0.26f, 0.36f, 0.52f, 1f), // Slate Navy
            new Color(0.88f, 0.40f, 0.62f, 1f)  // Coral Pink
        };

        [Header("Visual Rig References")]
        public Renderer torsoRenderer;
        public Renderer faceRenderer;
        public Material faceHappyMaterial;
        public Material faceNeutralMaterial;
        public Material faceAngryMaterial;
        public Transform leftLegPivot;
        public Transform rightLegPivot;
        public Transform leftArmPivot;
        public Transform rightArmPivot;

        private PedestrianNetwork _network;
        private System.Random _rng;
        private int _pedestrianId;
        private float _baseDesiredSpeed = 1.35f;
        private float _lateralOffset;
        private float _stridePhase;
        private float _dwellTimer;
        private Vector3 _velocity;

        private int _currentNodeId = -1;
        private int _homePoiNodeId = -1;
        private int _lastDestinationNodeId = -1;
        private bool _headingHome;
        private readonly List<int> _path = new List<int>(64);
        private int _pathStepIndex;

        private bool _isCrossing;
        private bool _isWaitingAtSignal;
        private bool _isIndoors;
        private Renderer[] _allRenderers;
        private PedestrianCrosswalk _activeCrosswalk;
        private PedestrianCrosswalk _waitingCrosswalk;
        private MaterialPropertyBlock _mpb;
        private PedestrianMood _currentMood = PedestrianMood.Neutral;
        private float _currentCrossingWaitSeconds;
        private float _moodDecayTimerSeconds;
        private float _stuckTimer;
        private float _unstuckBoostTimer;
        private float _bestDistToTarget = float.PositiveInfinity;

        public static IReadOnlyList<PedestrianAgent> ActivePedestrians => AllActivePedestrians;
        public PedestrianMood CurrentMood => _currentMood;
        public int PedestrianId => _pedestrianId;
        public bool IsCrossing => _isCrossing;
        public bool IsWaitingAtSignal => _isWaitingAtSignal;
        public bool IsIndoors => _isIndoors;
        public Vector3 Velocity => _velocity;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearStaticRegistries()
        {
            AllActivePedestrians.Clear();
        }

        private void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            if (!AllActivePedestrians.Contains(this))
            {
                AllActivePedestrians.Add(this);
            }
        }

        private void OnEnable()
        {
            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }
            if (!AllActivePedestrians.Contains(this))
            {
                AllActivePedestrians.Add(this);
            }
        }

        private void OnDestroy()
        {
            ClearWaitingCrosswalk();
            ExitActiveCrosswalk();
            AllActivePedestrians.Remove(this);
        }

        public void Initialize(int id, PedestrianNetwork network, int startNodeId, int seed)
        {
            if (!AllActivePedestrians.Contains(this))
            {
                AllActivePedestrians.Add(this);
            }
            _pedestrianId = id;
            _network = network;
            _rng = new System.Random(seed);
            _currentNodeId = startNodeId;
            _homePoiNodeId = (_network != null && startNodeId >= 0 && startNodeId < _network.nodes.Count && _network.nodes[startNodeId].isPoi)
                ? startNodeId
                : -1;
            _lastDestinationNodeId = startNodeId;
            _headingHome = false;
            _baseDesiredSpeed = 1.25f + (float)_rng.NextDouble() * 0.35f; // 1.25 - 1.60 m/s purposeful walk
            _lateralOffset = ((float)_rng.NextDouble() - 0.5f) * 0.72f;
            _stridePhase = (float)_rng.NextDouble() * Mathf.PI * 2f;
            _velocity = Vector3.zero;
            _isCrossing = false;
            _isWaitingAtSignal = false;
            _isIndoors = false;
            _allRenderers = GetComponentsInChildren<Renderer>(true);
            SetVisualsVisible(true);
            _activeCrosswalk = null;
            _waitingCrosswalk = null;
            _currentCrossingWaitSeconds = 0f;
            _moodDecayTimerSeconds = 0f;
            _stuckTimer = 0f;
            _unstuckBoostTimer = 0f;
            _bestDistToTarget = float.PositiveInfinity;
            SetMood(PedestrianMood.Neutral, force: true);

            ApplyRandomShirtColor(id);

            if (_network != null && startNodeId >= 0 && startNodeId < _network.nodes.Count)
            {
                Vector3 startPos = _network.nodes[startNodeId].position;
                startPos.x += ((float)_rng.NextDouble() - 0.5f) * 0.35f;
                startPos.z += ((float)_rng.NextDouble() - 0.5f) * 0.35f;
                transform.position = startPos;
            }

            _dwellTimer = (float)_rng.NextDouble() * 1.5f;
            PickNextDestination();
        }

        private void ApplyRandomShirtColor(int id)
        {
            if (torsoRenderer == null)
            {
                return;
            }

            if (_mpb == null)
            {
                _mpb = new MaterialPropertyBlock();
            }

            Color c = ShirtPalette[Mathf.Abs(id) % ShirtPalette.Length];
            torsoRenderer.GetPropertyBlock(_mpb);
            _mpb.SetColor(ColorProp, c);
            torsoRenderer.SetPropertyBlock(_mpb);
        }

        private bool EnsureRuntimeDependencies()
        {
            if (_network == null)
            {
                _network = Object.FindAnyObjectByType<PedestrianNetwork>();
            }

            if (_network == null || _network.nodes == null || _network.nodes.Count < 2)
            {
                return false;
            }

            if (_rng == null)
            {
                _rng = new System.Random(108 + _pedestrianId * 31 + Mathf.Abs(name.GetHashCode()));
            }

            if (_currentNodeId < 0 || _currentNodeId >= _network.nodes.Count)
            {
                int bestNode = 0;
                float bestDistSq = float.MaxValue;
                Vector3 pos = transform.position;
                for (int i = 0; i < _network.nodes.Count; i++)
                {
                    Vector3 diff = _network.nodes[i].position - pos;
                    diff.y = 0f;
                    float dSq = diff.sqrMagnitude;
                    if (dSq < bestDistSq)
                    {
                        bestDistSq = dSq;
                        bestNode = i;
                    }
                }
                _currentNodeId = bestNode;
            }

            return true;
        }

        public void StepAgent(float dt)
        {
            if (dt <= 0f || !EnsureRuntimeDependencies())
            {
                return;
            }

            // 0. Decay post-crossing facial expression back to Neutral after ~60 seconds
            if (!_isWaitingAtSignal && !_isCrossing && _moodDecayTimerSeconds > 0f)
            {
                _moodDecayTimerSeconds -= dt;
                if (_moodDecayTimerSeconds <= 0f)
                {
                    _moodDecayTimerSeconds = 0f;
                    SetMood(PedestrianMood.Neutral);
                }
            }

            // 1. Dwell at POI or inside building before choosing next trip
            if (_dwellTimer > 0f)
            {
                ClearWaitingCrosswalk();
                _dwellTimer -= dt;
                _velocity = Vector3.MoveTowards(_velocity, Vector3.zero, 4.0f * dt);
                if (!_isIndoors)
                {
                    ResolveHardPedestrianOverlap(false, transform.position, Vector3.forward, Vector3.right, 0f);
                    ResolveHardVehicleClearance();
                    UpdateStrideAnimation(dt);
                }
                if (_dwellTimer <= 0f)
                {
                    if (_isIndoors)
                    {
                        _isIndoors = false;
                        SetVisualsVisible(true);
                        if (_currentNodeId >= 0 && _currentNodeId < _network.nodes.Count)
                        {
                            Vector3 outDir = _network.nodes[_currentNodeId].doorwayOutwardDir;
                            outDir.y = 0f;
                            if (outDir.sqrMagnitude > 1e-4f)
                            {
                                transform.rotation = Quaternion.LookRotation(outDir.normalized, Vector3.up);
                            }
                        }
                    }
                    if (_path.Count < 2 || _pathStepIndex >= _path.Count)
                    {
                        PickNextDestination();
                    }
                }
                return;
            }

            if (_path.Count < 2 || _pathStepIndex >= _path.Count)
            {
                ClearWaitingCrosswalk();
                PickNextDestination();
                if (_path.Count < 2)
                {
                    return;
                }
            }

            int fromNodeId = _path[Mathf.Max(0, _pathStepIndex - 1)];
            int toNodeId = _path[_pathStepIndex];
            PedestrianEdge edge = _network.GetEdgeBetween(fromNodeId, toNodeId);
            PedestrianCrosswalk crosswalk = (edge != null && edge.isCrosswalk)
                ? _network.GetCrosswalk(edge.crosswalkIndex)
                : null;

            Vector3 fromPos = _network.nodes[fromNodeId].position;
            Vector3 toPos = _network.nodes[toNodeId].position;

            Vector3 segDir = toPos - fromPos;
            segDir.y = 0f;
            float segLen = segDir.magnitude;
            segDir = segLen > 1e-4f ? segDir / segLen : Vector3.forward;
            Vector3 segRight = new Vector3(segDir.z, 0f, -segDir.x);

            // 2. Smart Crosswalk Decision (Tactical Layer + Look-Both-Ways Brain!)
            if (crosswalk != null && !_isCrossing)
            {
                // Register as waiting near the crosswalk curb so the actuated signal detects us
                SetWaitingCrosswalk(crosswalk);

                // Refresh crosswalk aspect immediately so the visible light and logic stay in lockstep
                crosswalk.UpdateSignalState(forceVisuals: false);
                bool lightIsGreen = crosswalk.CurrentAspect == PedestrianSignalAspect.Walk &&
                                    crosswalk.CanPedestrianStartCrossingNow();
                Vector3 relCurbCheck = transform.position - fromPos;
                relCurbCheck.y = 0f;
                float fwdFromCurb = Vector3.Dot(relCurbCheck, segDir);
                float latFromCurbCheck = Mathf.Abs(Vector3.Dot(relCurbCheck, segRight));
                bool atCurbEdge = fwdFromCurb >= -1.25f && latFromCurbCheck <= 1.15f;
                bool roadIsSafe = lightIsGreen && atCurbEdge && crosswalk.IsSafeToStepIntoCrosswalk();

                if (!roadIsSafe)
                {
                    // Stand safely back on the sidewalk behind the curb edge while waiting for Green + clear road.
                    // When light is already Green, walk smoothly up to the curb edge instead of sitting 5m back!
                    _isWaitingAtSignal = true;
                    _currentCrossingWaitSeconds += dt;
                    _moodDecayTimerSeconds = 0f;
                    if (_currentCrossingWaitSeconds >= 8.0f)
                    {
                        SetMood(PedestrianMood.Angry);
                    }
                    else if (_currentCrossingWaitSeconds >= 3.5f)
                    {
                        SetMood(PedestrianMood.Neutral);
                    }
                    int queueCol = _pedestrianId % 2;
                    int queueRow = (_pedestrianId / 2) % 6;
                    float backDist = lightIsGreen
                        ? 0.60f
                        : (0.85f + queueRow * 0.82f);
                    float latSpread = (queueCol == 0 ? -0.34f : 0.34f) + (_lateralOffset * 0.12f);
                    Vector3 waitSpot = fromPos - segDir * backDist + segRight * latSpread;
                    waitSpot.y = fromPos.y;
                    Vector3 toWait = waitSpot - transform.position;
                    toWait.y = 0f;
                    float distToWait = toWait.magnitude;

                    if (distToWait > 0.25f)
                    {
                        Vector3 waitRepulsion = ComputePedestrianRepulsion(transform.position, segDir) * 0.25f;
                        float moveSpeed = lightIsGreen ? _baseDesiredSpeed : Mathf.Min(1.05f, distToWait * 1.6f);
                        Vector3 desiredVel = (toWait / distToWait) * moveSpeed;
                        _velocity = Vector3.MoveTowards(_velocity, desiredVel, 5.0f * dt) + waitRepulsion * dt;
                    }
                    else
                    {
                        // Settled in waiting slot: damp smoothly to zero so waiting crowds don't jitter
                        _velocity = Vector3.MoveTowards(_velocity, Vector3.zero, 8.0f * dt);
                    }
                    _velocity.y = 0f;
                    float maxWaitSpeed = lightIsGreen ? _baseDesiredSpeed * 1.15f : 1.15f;
                    if (_velocity.sqrMagnitude > maxWaitSpeed * maxWaitSpeed)
                    {
                        _velocity = _velocity.normalized * maxWaitSpeed;
                    }

                    Vector3 nextWaitPos = transform.position + _velocity * dt;
                    // Never allow waiting crowd pressure to push someone forward off the curb or laterally into adjacent traffic!
                    Vector3 relFrom = nextWaitPos - fromPos;
                    relFrom.y = 0f;
                    float fwdIntoRoad = Vector3.Dot(relFrom, segDir);
                    if (fwdIntoRoad > -0.45f)
                    {
                        nextWaitPos -= segDir * (fwdIntoRoad + 0.45f);
                    }
                    float latFromCurb = Vector3.Dot(nextWaitPos - fromPos, segRight);
                    if (Mathf.Abs(latFromCurb) > 0.52f)
                    {
                        nextWaitPos -= segRight * (latFromCurb - Mathf.Sign(latFromCurb) * 0.52f);
                    }
                    nextWaitPos.y = Mathf.MoveTowards(nextWaitPos.y, fromPos.y, 2.2f * dt);
                    transform.position = nextWaitPos;
                    ResolveHardPedestrianOverlap(false, fromPos - segDir * backDist, segDir, segRight, 0.35f, clampBackOfCurb: true, curbAnchor: fromPos);
                    ResolveHardVehicleClearance();

                    // Face across the crosswalk toward the opposite pedestrian light
                    Quaternion waitRot = Quaternion.LookRotation(segDir, Vector3.up);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, waitRot, 320f * dt);
                    UpdateStrideAnimation(dt);
                    return;
                }

                // Signal is GREEN, pedestrian is at the curb edge, and road is clear -> step off the curb and cross!
                if (_currentCrossingWaitSeconds < 3.5f)
                {
                    SetMood(PedestrianMood.Happy);
                }
                else if (_currentCrossingWaitSeconds < 8.0f)
                {
                    SetMood(PedestrianMood.Neutral);
                }
                else
                {
                    SetMood(PedestrianMood.Angry);
                }
                _currentCrossingWaitSeconds = 0f;
                _moodDecayTimerSeconds = 0f;

                ClearWaitingCrosswalk();
                _isWaitingAtSignal = false;
                EnterCrosswalk(crosswalk);
            }
            else if (crosswalk != null && _isCrossing)
            {
                // Safety abort: if the light turned Red or Flashing before this pedestrian actually stepped off the curb,
                // stop safely on the sidewalk instead of entering the intersection on Red!
                crosswalk.UpdateSignalState(forceVisuals: false);
                Vector3 relCurb = transform.position - fromPos;
                relCurb.y = 0f;
                float fwdFromCurb = Vector3.Dot(relCurb, segDir);
                if (fwdFromCurb < 0.05f && crosswalk.CurrentAspect != PedestrianSignalAspect.Walk)
                {
                    ExitActiveCrosswalk();
                    SetWaitingCrosswalk(crosswalk);
                    _isWaitingAtSignal = true;
                    _velocity = Vector3.MoveTowards(_velocity, Vector3.zero, 8.0f * dt);
                    UpdateStrideAnimation(dt);
                    return;
                }
            }
            else
            {
                ClearWaitingCrosswalk();
                if (crosswalk == null && _isCrossing)
                {
                    ExitActiveCrosswalk();
                }
            }

            _isWaitingAtSignal = false;

            // 3. Target waypoint: split opposing crosswalk streams into two directional lanes (keep-left)
            // so opposing walkers pass side-by-side (~1.16 m apart) instead of colliding head-on in the zebra.
            Vector3 targetPos = _isCrossing
                ? toPos + segRight * (-0.58f + _lateralOffset * 0.25f)
                : toPos + segRight * (_lateralOffset * 0.70f);
            float targetY = _isCrossing ? 0.02f : toPos.y;

            Vector3 pos = transform.position;
            Vector3 toTarget = targetPos - pos;
            toTarget.y = 0f;
            float distToTarget = toTarget.magnitude;

            float arrivalThreshold = 0.45f;
            if (distToTarget <= arrivalThreshold)
            {
                _currentNodeId = toNodeId;
                _pathStepIndex++;
                _stuckTimer = 0f;
                _bestDistToTarget = float.PositiveInfinity;

                if (_isCrossing)
                {
                    ExitActiveCrosswalk();
                }

                if (_pathStepIndex >= _path.Count)
                {
                    PedestrianNode arrivedNode = _network.nodes[_currentNodeId];
                    if (arrivedNode.isBuildingDoorway)
                    {
                        _isIndoors = true;
                        _velocity = Vector3.zero;
                        SetVisualsVisible(false);
                        _dwellTimer = 4.5f + (float)_rng.NextDouble() * 5.0f;
                    }
                    else
                    {
                        _dwellTimer = arrivedNode.isPoi
                            ? 3.0f + (float)_rng.NextDouble() * 5.0f
                            : 0.4f + (float)_rng.NextDouble() * 1.4f;
                    }
                    _path.Clear();
                    return;
                }

                return;
            }

            // Forward-progress stuck detector (immune to lateral/back-and-forth jitter)
            if (_unstuckBoostTimer > 0f)
            {
                _unstuckBoostTimer = Mathf.Max(0f, _unstuckBoostTimer - dt);
            }
            if (distToTarget <= _bestDistToTarget - 0.25f)
            {
                _bestDistToTarget = distToTarget;
                _stuckTimer = 0f;
            }
            else
            {
                if (float.IsPositiveInfinity(_bestDistToTarget))
                {
                    _bestDistToTarget = distToTarget;
                }
                _stuckTimer += dt;
                if (_stuckTimer >= 0.9f)
                {
                    _unstuckBoostTimer = 2.0f;
                    _stuckTimer = 0f;
                    _bestDistToTarget = distToTarget;
                }
            }
            bool isUnsticking = _unstuckBoostTimer > 0f;

            // 4. Operational Layer: Helbing & Molnar (1995) Social Force Model + Sidestepping
            float speedBoost = 1.0f;
            if (_isCrossing && _activeCrosswalk != null && _activeCrosswalk.CurrentAspect != PedestrianSignalAspect.Walk)
            {
                speedBoost = 1.45f;
            }
            else if (isUnsticking)
            {
                speedBoost = 1.20f;
            }

            float vDesired = _baseDesiredSpeed * speedBoost;
            Vector3 eDir = toTarget / Mathf.Max(1e-4f, distToTarget);

            // Driving force F_0 = (v_0 * e - v) / tau
            Vector3 drivingForce = (eDir * vDesired - _velocity) / RelaxationTimeTau;

            // Repulsive + predictive sidestepping pedestrian-pedestrian social force
            float pedRepulsionScale = isUnsticking ? 0.15f : (_isCrossing ? 0.55f : 1.0f);
            Vector3 pedSocialForce = ComputePedestrianRepulsion(pos, eDir) * pedRepulsionScale;
            if (_isCrossing)
            {
                // Inside a crosswalk, pedestrian repulsion may only nudge laterally—never push walkers backwards!
                float pedBack = Vector3.Dot(pedSocialForce, eDir);
                if (pedBack < 0f)
                {
                    pedSocialForce -= eDir * pedBack;
                }
            }

            // Always steer cleanly around any vehicle (stopped or moving) near the walkway or crosswalk
            Vector3 socialForce = pedSocialForce + ComputeVehicleAvoidance(pos, eDir);

            Vector3 totalAccel = drivingForce + socialForce;
            totalAccel.y = 0f;
            if (totalAccel.sqrMagnitude > MaxSocialAccel * MaxSocialAccel)
            {
                totalAccel = totalAccel.normalized * MaxSocialAccel;
            }

            _velocity += totalAccel * dt;
            _velocity.y = 0f;
            // Crossing pedestrians must keep moving briskly across the zebra rather than stalling in front of yielded cars
            if (_isCrossing)
            {
                float fwdCrossSpeed = Vector3.Dot(_velocity, eDir);
                float minCrossSpeed = 1.05f;
                if (fwdCrossSpeed < minCrossSpeed)
                {
                    _velocity += eDir * (minCrossSpeed - fwdCrossSpeed) * Mathf.Clamp01(dt * 8.0f);
                }
            }
            float maxSpeed = vDesired * 1.30f;
            if (_velocity.sqrMagnitude > maxSpeed * maxSpeed)
            {
                _velocity = _velocity.normalized * maxSpeed;
            }

            Vector3 nextPos = pos + _velocity * dt;

            // Strict sidewalk lateral clamping when not crossing so pedestrians NEVER drift off pavers onto road asphalt
            if (!_isCrossing && segLen > 0.25f)
            {
                nextPos = ClampToSidewalkCorridor(nextPos, fromPos, segDir, segRight, segLen, MaxSidewalkLateralDev);
            }

            nextPos.y = Mathf.MoveTowards(pos.y, targetY, 2.2f * dt);
            transform.position = nextPos;

            // Hard kinematic non-penetration pass so pedestrians never clip through each other
            ResolveHardPedestrianOverlap(!_isCrossing && segLen > 0.25f, fromPos, segDir, segRight, segLen);
            ResolveHardVehicleClearance();

            if (_velocity.sqrMagnitude > 0.04f)
            {
                Quaternion lookRot = Quaternion.LookRotation(_velocity.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, lookRot, 420f * dt);
            }

            UpdateStrideAnimation(dt);
        }

        private Vector3 ComputePedestrianRepulsion(Vector3 myPos, Vector3 walkDir)
        {
            Vector3 force = Vector3.zero;
            const float checkRadiusSq = 3.0f * 3.0f;
            Vector3 walkRight = new Vector3(walkDir.z, 0f, -walkDir.x);

            for (int i = 0; i < AllActivePedestrians.Count; i++)
            {
                PedestrianAgent other = AllActivePedestrians[i];
                if (other == null || other == this || other._isIndoors)
                {
                    continue;
                }

                Vector3 diff = myPos - other.transform.position;
                diff.y = 0f;
                float distSq = diff.sqrMagnitude;
                if (distSq > checkRadiusSq)
                {
                    continue;
                }

                float dist = Mathf.Sqrt(Mathf.Max(1e-6f, distSq));
                Vector3 n = dist > 1e-4f
                    ? diff / dist
                    : (((_pedestrianId & 1) == 0) ? walkRight : -walkRight);
                float rSum = PersonalRadius * 2.0f;

                // Let walkers glide cleanly past curb-waiting queues instead of bouncing back on narrow sidewalks
                float weight = (other._isWaitingAtSignal && !_isWaitingAtSignal) ? 0.35f : 1.0f;

                // Exponential social repulsion: A * exp((r_ab - d) / B) * n
                float mag = PedRepulsionStrengthA * Mathf.Exp((rSum - dist) / PedRepulsionRangeB);
                if (dist < rSum)
                {
                    mag += (rSum - dist) * 20.0f;
                }
                force += n * (Mathf.Min(mag, 8.5f) * weight);

                // Predictive lateral sidestepping when approaching another pedestrian ahead (keeps left in LHT)
                Vector3 toOther = -diff;
                float fwdAhead = Vector3.Dot(toOther, walkDir);
                if (fwdAhead > 0.05f && fwdAhead < 2.6f)
                {
                    float lat = Vector3.Dot(toOther, walkRight);
                    if (Mathf.Abs(lat) < 0.85f)
                    {
                        // Pass on the left (-walkRight) when nearly head-on, otherwise step away from other's side
                        float sideSign = Mathf.Abs(lat) < 0.14f ? -1f : (lat > 0f ? -1f : 1f);
                        float prox = 1.0f - Mathf.Clamp01(fwdAhead / 2.6f);
                        force += walkRight * (sideSign * prox * 4.2f * weight);
                    }
                }
            }

            return force;
        }

        private static Vector3 ClampToSidewalkCorridor(
            Vector3 pos,
            Vector3 segStart,
            Vector3 segDir,
            Vector3 segRight,
            float segLen,
            float maxLateral)
        {
            Vector3 rel = pos - segStart;
            rel.y = 0f;
            float along = Mathf.Clamp(Vector3.Dot(rel, segDir), -0.65f, segLen + 0.65f);
            float lat = Mathf.Clamp(Vector3.Dot(rel, segRight), -maxLateral, maxLateral);
            Vector3 clamped = segStart + segDir * along + segRight * lat;
            clamped.y = pos.y;
            return clamped;
        }

        private void ResolveHardPedestrianOverlap(
            bool clampToCorridor,
            Vector3 segStart,
            Vector3 segDir,
            Vector3 segRight,
            float segLen,
            bool clampBackOfCurb = false,
            Vector3 curbAnchor = default)
        {
            Vector3 myPos = transform.position;
            Vector3 correction = Vector3.zero;
            int overlaps = 0;
            float sepDist = _unstuckBoostTimer > 0f
                ? UnstuckHardSeparationDist
                : (_isCrossing ? CrossingHardSeparationDist : HardSeparationDist);
            float sepDistSq = sepDist * sepDist;

            for (int i = 0; i < AllActivePedestrians.Count; i++)
            {
                PedestrianAgent other = AllActivePedestrians[i];
                if (other == null || other == this || other._isIndoors)
                {
                    continue;
                }

                Vector3 diff = myPos - other.transform.position;
                diff.y = 0f;
                float distSq = diff.sqrMagnitude;
                if (distSq >= sepDistSq)
                {
                    continue;
                }

                float dist = Mathf.Sqrt(distSq);
                Vector3 pushDir;
                if (dist > 1e-4f)
                {
                    pushDir = diff / dist;
                }
                else
                {
                    float ang = (_pedestrianId * 1.6180339f) * Mathf.PI * 2f;
                    pushDir = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                }

                float pen = (sepDist - dist) * 0.55f;
                correction += pushDir * pen;
                overlaps++;
            }

            if (overlaps == 0)
            {
                return;
            }

            if (_isCrossing)
            {
                // Never let hard crowd separation push a crossing pedestrian backwards into the road
                float backCorr = Vector3.Dot(correction, segDir);
                if (backCorr < 0f)
                {
                    correction -= segDir * backCorr;
                }
            }

            if (correction.sqrMagnitude > 0.35f * 0.35f)
            {
                correction = correction.normalized * 0.35f;
            }

            myPos += correction;

            if (clampToCorridor)
            {
                myPos = ClampToSidewalkCorridor(myPos, segStart, segDir, segRight, segLen, MaxSidewalkLateralDev + 0.04f);
            }
            else if (clampBackOfCurb)
            {
                Vector3 relCurb = myPos - curbAnchor;
                relCurb.y = 0f;
                float fwdIntoRoad = Vector3.Dot(relCurb, segDir);
                if (fwdIntoRoad > -0.45f)
                {
                    myPos -= segDir * (fwdIntoRoad + 0.45f);
                }
                float latFromCurb = Vector3.Dot(myPos - curbAnchor, segRight);
                if (Mathf.Abs(latFromCurb) > 0.56f)
                {
                    myPos -= segRight * (latFromCurb - Mathf.Sign(latFromCurb) * 0.56f);
                }
            }

            transform.position = myPos;
        }

        private void ResolveHardVehicleClearance()
        {
            IReadOnlyList<VehicleAgent> vehicles = VehicleAgent.ActiveAgents;
            if (vehicles == null || vehicles.Count == 0)
            {
                return;
            }

            Vector3 myPos = transform.position;
            bool modified = false;

            for (int i = 0; i < vehicles.Count; i++)
            {
                VehicleAgent v = vehicles[i];
                if (v == null || v.IsCompleted)
                {
                    continue;
                }

                Vector3 vPos = v.transform.position;
                Vector3 delta = myPos - vPos;
                delta.y = 0f;
                if (delta.sqrMagnitude > 30.0f)
                {
                    continue;
                }

                Vector3 vFwd = v.transform.forward;
                vFwd.y = 0f;
                if (vFwd.sqrMagnitude < 1e-5f)
                {
                    continue;
                }
                vFwd.Normalize();
                Vector3 vRight = new Vector3(vFwd.z, 0f, -vFwd.x);

                float fwd = Vector3.Dot(delta, vFwd);
                float lat = Vector3.Dot(delta, vRight);
                float hullPad = (_isCrossing && v.Speed <= 0.65f) ? 0.22f : 0.38f;
                float halfLen = v.Length * 0.5f + hullPad;
                float halfWid = v.Width * 0.5f + hullPad;

                if (Mathf.Abs(fwd) < halfLen && Mathf.Abs(lat) < halfWid)
                {
                    float penLat = halfWid - Mathf.Abs(lat);
                    float penFwd = halfLen - Mathf.Abs(fwd);
                    Vector3 pushNormal;
                    if (penLat <= penFwd)
                    {
                        float sign = lat >= 0f ? 1f : -1f;
                        pushNormal = vRight * sign;
                        myPos += pushNormal * (penLat + 0.08f);
                    }
                    else
                    {
                        float sign = fwd >= 0f ? 1f : -1f;
                        pushNormal = vFwd * sign;
                        myPos += pushNormal * (penFwd + 0.08f);
                    }

                    // Cancel inward velocity component so pedestrians slide cleanly around hulls instead of vibrating
                    float inwardSpeed = Vector3.Dot(_velocity, pushNormal);
                    if (inwardSpeed < 0f)
                    {
                        _velocity -= pushNormal * inwardSpeed;
                    }
                    modified = true;
                }
            }

            if (modified)
            {
                transform.position = myPos;
            }
        }

        private Vector3 ComputeVehicleAvoidance(Vector3 myPos, Vector3 walkDir)
        {
            Vector3 force = Vector3.zero;
            IReadOnlyList<VehicleAgent> vehicles = VehicleAgent.ActiveAgents;
            if (vehicles == null || vehicles.Count == 0)
            {
                return force;
            }

            const float checkRadiusSq = 7.5f * 7.5f;

            for (int i = 0; i < vehicles.Count; i++)
            {
                VehicleAgent v = vehicles[i];
                if (v == null || v.IsCompleted)
                {
                    continue;
                }

                Vector3 diff = myPos - v.transform.position;
                diff.y = 0f;
                float distSq = diff.sqrMagnitude;
                if (distSq > checkRadiusSq || distSq < 1e-5f)
                {
                    continue;
                }

                Vector3 vFwd = v.transform.forward;
                vFwd.y = 0f;
                if (vFwd.sqrMagnitude < 1e-5f)
                {
                    continue;
                }
                vFwd.Normalize();
                Vector3 vRight = new Vector3(vFwd.z, 0f, -vFwd.x);

                float fwd = Vector3.Dot(diff, vFwd);
                float lat = Vector3.Dot(diff, vRight);
                float halfLen = v.Length * 0.5f + 0.55f;
                float halfWid = v.Width * 0.5f + 0.55f;

                // Signed clearance from the expanded OBB around the vehicle
                float dx = Mathf.Max(0f, Mathf.Abs(fwd) - halfLen);
                float dz = Mathf.Max(0f, Mathf.Abs(lat) - halfWid);
                float obbDist = Mathf.Sqrt(dx * dx + dz * dz);

                if (obbDist > 1.85f)
                {
                    continue;
                }

                // 1. Stopped or slow vehicle blocking our walkway/crosswalk: steer smoothly around the closer bumper!
                if (v.Speed <= 0.65f)
                {
                    // When already crossing a zebra in front of a stopped/yielded car, never push the pedestrian backwards!
                    if (_isCrossing)
                    {
                        if (obbDist < 0.35f)
                        {
                            Vector3 outward = (Mathf.Abs(lat) / halfWid >= Mathf.Abs(fwd) / halfLen)
                                ? vRight * (lat >= 0f ? 1f : -1f)
                                : vFwd * (fwd >= 0f ? 1f : -1f);
                            Vector3 avoid = outward * 3.5f;
                            float backProj = Vector3.Dot(avoid, walkDir);
                            if (backProj < 0f)
                            {
                                avoid -= walkDir * backProj;
                            }
                            force += avoid;
                        }
                        continue;
                    }

                    float headingToward = Vector3.Dot(walkDir, -diff.normalized);
                    if (obbDist < 0.45f || headingToward > 0.15f)
                    {
                        float prox = 1.0f - Mathf.Clamp01(obbDist / 1.85f);
                        Vector3 outward;
                        if (Mathf.Abs(lat) / halfWid >= Mathf.Abs(fwd) / halfLen)
                        {
                            outward = vRight * (lat >= 0f ? 1f : -1f);
                            float bumperSign = fwd >= 0f ? 1f : -1f;
                            Vector3 tangent = vFwd * bumperSign;
                            force += (outward * 5.0f + tangent * 6.5f) * (0.45f + prox * 1.15f);
                        }
                        else
                        {
                            outward = vFwd * (fwd >= 0f ? 1f : -1f);
                            float sideSign = lat >= 0f ? 1f : -1f;
                            Vector3 tangent = vRight * sideSign;
                            force += (outward * 5.0f + tangent * 6.5f) * (0.45f + prox * 1.15f);
                        }
                    }
                    continue;
                }

                // 2. Moving vehicle approaching this pedestrian: hurry cleanly out of its path
                float dist = Mathf.Sqrt(distSq);
                if (Vector3.Dot(vFwd, diff / dist) < 0.25f)
                {
                    continue;
                }

                float safeDist = Mathf.Max(v.Length, v.Width) * 0.58f + PersonalRadius;
                if (dist < safeDist + 1.8f)
                {
                    Vector3 pushDir = (walkDir * 1.15f + (diff / dist) * 0.35f).normalized;
                    float strength = Mathf.Clamp01((safeDist + 1.8f - dist) / 2.0f) * 6.0f;
                    force += pushDir * strength;
                }
            }

            return force;
        }

        private void UpdateStrideAnimation(float dt)
        {
            float speed = new Vector3(_velocity.x, 0f, _velocity.z).magnitude;
            float speedNorm = Mathf.Clamp01(speed / Mathf.Max(0.5f, _baseDesiredSpeed));

            if (speedNorm > 0.08f)
            {
                _stridePhase += dt * (4.8f + speed * 2.4f);
            }

            float swingAngle = Mathf.Sin(_stridePhase) * 34f * speedNorm;
            if (leftLegPivot != null)
            {
                leftLegPivot.localRotation = Quaternion.Euler(swingAngle, 0f, 0f);
            }
            if (rightLegPivot != null)
            {
                rightLegPivot.localRotation = Quaternion.Euler(-swingAngle, 0f, 0f);
            }
            if (leftArmPivot != null)
            {
                leftArmPivot.localRotation = Quaternion.Euler(-swingAngle * 0.72f, 0f, 0f);
            }
            if (rightArmPivot != null)
            {
                rightArmPivot.localRotation = Quaternion.Euler(swingAngle * 0.72f, 0f, 0f);
            }
        }

        private void SetWaitingCrosswalk(PedestrianCrosswalk cw)
        {
            if (_waitingCrosswalk == cw)
            {
                return;
            }

            ClearWaitingCrosswalk();
            _waitingCrosswalk = cw;
            if (_waitingCrosswalk != null)
            {
                _waitingCrosswalk.RegisterWaitingPedestrian();
            }
        }

        private void ClearWaitingCrosswalk()
        {
            if (_waitingCrosswalk != null)
            {
                _waitingCrosswalk.UnregisterWaitingPedestrian();
                _waitingCrosswalk = null;
            }
        }

        private void EnterCrosswalk(PedestrianCrosswalk crosswalk)
        {
            if (_activeCrosswalk == crosswalk && _isCrossing)
            {
                return;
            }

            ExitActiveCrosswalk();
            _activeCrosswalk = crosswalk;
            _isCrossing = true;
            if (_activeCrosswalk != null)
            {
                _activeCrosswalk.NotifyPedestrianEntered();
            }
        }

        private void ExitActiveCrosswalk()
        {
            bool wasCrossing = _isCrossing;
            if (_isCrossing && _activeCrosswalk != null)
            {
                _activeCrosswalk.NotifyPedestrianExited();
            }

            _isCrossing = false;
            _activeCrosswalk = null;

            if (wasCrossing && _currentMood != PedestrianMood.Neutral)
            {
                _moodDecayTimerSeconds = 60.0f;
            }
        }

        private void SetMood(PedestrianMood mood, bool force = false)
        {
            if (!force && _currentMood == mood)
            {
                return;
            }

            _currentMood = mood;
            if (faceRenderer == null)
            {
                return;
            }

            Material targetMat;
            switch (mood)
            {
                case PedestrianMood.Happy:
                    targetMat = faceHappyMaterial != null ? faceHappyMaterial : faceNeutralMaterial;
                    break;
                case PedestrianMood.Angry:
                    targetMat = faceAngryMaterial != null ? faceAngryMaterial : faceNeutralMaterial;
                    break;
                default:
                    targetMat = faceNeutralMaterial;
                    break;
            }

            if (targetMat != null)
            {
                faceRenderer.sharedMaterial = targetMat;
            }
        }

        private void SetVisualsVisible(bool visible)
        {
            if (_allRenderers == null || _allRenderers.Length == 0)
            {
                _allRenderers = GetComponentsInChildren<Renderer>(true);
            }
            if (_allRenderers == null)
            {
                return;
            }
            for (int i = 0; i < _allRenderers.Length; i++)
            {
                if (_allRenderers[i] != null)
                {
                    _allRenderers[i].enabled = visible;
                }
            }
        }

        private void PickNextDestination()
        {
            if (!EnsureRuntimeDependencies())
            {
                return;
            }

            Vector3 currPos = _network.nodes[_currentNodeId].position;
            List<int> pois = _network.poiNodeIndices;

            // Assign a persistent Home building/POI if not yet set
            if (_homePoiNodeId < 0 && pois != null && pois.Count > 0)
            {
                _homePoiNodeId = pois[_rng.Next(pois.Count)];
            }

            // Purposeful commuter loop: alternate between Home and meaningful distant POIs (buildings, parks, shops)
            if (_headingHome && _homePoiNodeId >= 0 && _homePoiNodeId != _currentNodeId)
            {
                _headingHome = false;
                if (_network.TryFindPath(_currentNodeId, _homePoiNodeId, _path) && _path.Count >= 2)
                {
                    _lastDestinationNodeId = _homePoiNodeId;
                    _pathStepIndex = 1;
                    return;
                }
            }

            if (pois != null && pois.Count > 1)
            {
                // Prefer distant POIs (>= 25m first, then >= 12m) so pedestrians make realistic multi-block trips
                float[] minDistances = { 25.0f, 12.0f, 0.0f };
                for (int tier = 0; tier < minDistances.Length; tier++)
                {
                    float minDistSq = minDistances[tier] * minDistances[tier];
                    for (int attempt = 0; attempt < 16; attempt++)
                    {
                        int goalId = pois[_rng.Next(pois.Count)];
                        if (goalId == _currentNodeId || (tier < 2 && goalId == _lastDestinationNodeId))
                        {
                            continue;
                        }

                        Vector3 diff = _network.nodes[goalId].position - currPos;
                        diff.y = 0f;
                        if (diff.sqrMagnitude < minDistSq)
                        {
                            continue;
                        }

                        if (_network.TryFindPath(_currentNodeId, goalId, _path) && _path.Count >= 2)
                        {
                            _lastDestinationNodeId = goalId;
                            _headingHome = (_homePoiNodeId >= 0 && goalId != _homePoiNodeId && _rng.NextDouble() < 0.45);
                            _pathStepIndex = 1;
                            return;
                        }
                    }
                }
            }

            // Fallback only if graph has no reachable POIs
            for (int attempt = 0; attempt < 10; attempt++)
            {
                int goalId = _rng.Next(_network.nodes.Count);
                if (goalId == _currentNodeId)
                {
                    continue;
                }
                if (_network.TryFindPath(_currentNodeId, goalId, _path) && _path.Count >= 2)
                {
                    _lastDestinationNodeId = goalId;
                    _pathStepIndex = 1;
                    return;
                }
            }

            List<int> neighbors = _network.nodes[_currentNodeId].neighborNodeIds;
            if (neighbors != null && neighbors.Count > 0)
            {
                _path.Clear();
                _path.Add(_currentNodeId);
                _path.Add(neighbors[_rng.Next(neighbors.Count)]);
                _pathStepIndex = 1;
            }
        }
    }
}
