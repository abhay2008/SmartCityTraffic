using System;
using UnityEngine;
using UnityEngine.EventSystems;
using SmartCityTraffic.RoadNetwork;
using SmartCityTraffic.TrafficAI;

namespace SmartCityTraffic.CameraSystem
{
    [DisallowMultipleComponent]
    public class CityCameraController : MonoBehaviour
    {
        public const float DefaultPerspectiveFov = 48.0f;
        public const float DefaultMapOrthoSize = 144.0f;
        public const float BengaluruMapOrthoSize = 1320.0f;
        public const float MinMapOrthoSize = 25.0f;
        public const float MaxMapOrthoSize = 1950.0f;
        public static readonly Vector3 DefaultMapPosition = new Vector3(6.5f, 140.0f, 10.0f);
        public static readonly Vector3 BengaluruMapPosition = new Vector3(50.0f, 900.0f, -260.0f);
        public static readonly Vector3 DefaultMapEuler = new Vector3(90.0f, 0.0f, 0.0f);

        public static readonly Vector3 DefaultOverviewPivot = new Vector3(0.0f, 0.0f, 4.0f);
        public static readonly Vector3 BengaluruOverviewPivot = new Vector3(0.0f, 0.0f, -150.0f);
        public const float DefaultOverviewYaw = 0.0f;
        public const float DefaultOverviewPitch = 46.0f;
        public const float DefaultOverviewDistance = 148.0f;
        public const float BengaluruOverviewDistance = 960.0f;
        public const float DefaultJunctionFocusDistance = 52.0f;
        public const float DefaultJunctionFocusPitch = 44.0f;

        [Header("Scene References")]
        public Camera targetCamera;
        public RoadGraph roadGraph;

        [Header("3D Perspective Settings")]
        public float minDistance = 16.0f;
        public float maxDistance = 1800.0f;
        public float minPitch = 16.0f;
        public float maxPitch = 82.0f;
        public float orbitSensitivity = 0.28f;
        public float panSensitivity3D = 0.12f;
        public float keyboardPanSpeed3D = 68.0f;
        public float zoomSensitivity3D = 24.0f;
        public float followDistance = 28.0f;
        public float followPitch = 28.0f;

        [Header("2D Orthographic Map Settings")]
        public float keyboardPanSpeed2D = 90.0f;
        public float zoomSensitivity2D = 28.0f;
        public Vector2 mapPanMinXZ = new Vector2(-2200.0f, -2200.0f);
        public Vector2 mapPanMaxXZ = new Vector2(2200.0f, 2200.0f);

        [Header("Smoothing")]
        public float smoothSpeed = 14.0f;

        [Header("Runtime State (Read-Only)")]
        [SerializeField] private bool is2DMapMode;
        [SerializeField] private bool incidentClickMode;
        [SerializeField] private string selectedJunctionId = string.Empty;
        [SerializeField] private VehicleAgent followedVehicle;

        private Vector3 _pivot3D = DefaultOverviewPivot;
        private float _yaw3D = DefaultOverviewYaw;
        private float _pitch3D = DefaultOverviewPitch;
        private float _distance3D = DefaultOverviewDistance;

        private Vector3 _targetPivot3D = DefaultOverviewPivot;
        private float _targetYaw3D = DefaultOverviewYaw;
        private float _targetPitch3D = DefaultOverviewPitch;
        private float _targetDistance3D = DefaultOverviewDistance;

        private Vector3 _mapPosition = DefaultMapPosition;
        private Vector3 _targetMapPosition = DefaultMapPosition;
        private float _mapOrthoSize = DefaultMapOrthoSize;
        private float _targetMapOrthoSize = DefaultMapOrthoSize;

        private Vector3 _lastMousePosition;
        private bool _isDraggingOrbit;
        private bool _isDraggingPan;
        private bool _initialized;
        private readonly RaycastHit[] _raycastHits = new RaycastHit[32];

        public bool Is2DMapMode => is2DMapMode;
        public bool IncidentClickMode => incidentClickMode;
        public string SelectedJunctionId => selectedJunctionId;
        public VehicleAgent FollowedVehicle => followedVehicle;
        public Vector3 Pivot3D => _pivot3D;
        public float Distance3D => _distance3D;
        public float MapOrthoSize => _mapOrthoSize;

        public event Action<bool> OnViewModeChanged;
        public event Action<string> OnJunctionSelected;
        public event Action<VehicleAgent> OnVehicleFollowChanged;
        public event Action<LaneSegment> OnLaneIncidentToggled;

        private bool IsBengaluruMode => roadGraph != null && roadGraph.topologyMode == CityTopologyMode.BengaluruCBD;
        public float EffectiveDefaultMapOrthoSize => IsBengaluruMode ? BengaluruMapOrthoSize : DefaultMapOrthoSize;
        private Vector3 EffectiveDefaultMapPos => IsBengaluruMode ? BengaluruMapPosition : DefaultMapPosition;
        private Vector3 EffectiveOverviewPivot => IsBengaluruMode ? BengaluruOverviewPivot : DefaultOverviewPivot;
        private float EffectiveOverviewDist => IsBengaluruMode ? BengaluruOverviewDistance : DefaultOverviewDistance;

        public void SetIncidentClickMode(bool enabled)
        {
            incidentClickMode = enabled;
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        private void Start()
        {
            EnsureInitialized();
            ApplyCameraTransformImmediate();
        }

        private void Update()
        {
            EnsureInitialized();

            if (Input.GetKeyDown(KeyCode.Tab))
            {
                ToggleViewMode();
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (followedVehicle != null)
                {
                    ClearVehicleFollow();
                }
            }

            HandleKeyboardPan();
            HandleMouseControls();
            HandleLeftClickPick();
        }

        private void LateUpdate()
        {
            EnsureInitialized();

            float dt = Time.unscaledDeltaTime;
            float t = dt > 0f ? 1f - Mathf.Exp(-Mathf.Max(1f, smoothSpeed) * dt) : 1f;

            if (is2DMapMode)
            {
                _mapPosition = Vector3.Lerp(_mapPosition, _targetMapPosition, t);
                _mapOrthoSize = Mathf.Lerp(_mapOrthoSize, _targetMapOrthoSize, t);

                if (targetCamera != null)
                {
                    targetCamera.orthographic = true;
                    targetCamera.orthographicSize = _mapOrthoSize;
                    targetCamera.transform.SetPositionAndRotation(_mapPosition, Quaternion.Euler(DefaultMapEuler));
                }
            }
            else
            {
                if (followedVehicle != null)
                {
                    if (followedVehicle.IsCompleted || !followedVehicle.gameObject.activeInHierarchy)
                    {
                        ClearVehicleFollow();
                    }
                    else
                    {
                        Vector3 vehPos = followedVehicle.transform.position;
                        _targetPivot3D = new Vector3(vehPos.x, 1.2f, vehPos.z);
                    }
                }

                _pivot3D = Vector3.Lerp(_pivot3D, _targetPivot3D, t);
                _yaw3D = Mathf.LerpAngle(_yaw3D, _targetYaw3D, t);
                _pitch3D = Mathf.Lerp(_pitch3D, _targetPitch3D, t);
                _distance3D = Mathf.Lerp(_distance3D, _targetDistance3D, t);

                if (targetCamera != null)
                {
                    targetCamera.orthographic = false;
                    targetCamera.fieldOfView = DefaultPerspectiveFov;
                    Quaternion rot = Quaternion.Euler(_pitch3D, _yaw3D, 0f);
                    Vector3 camPos = _pivot3D - (rot * Vector3.forward) * _distance3D;
                    camPos.y = Mathf.Max(2.5f, camPos.y);
                    targetCamera.transform.SetPositionAndRotation(camPos, rot);
                }
            }
        }

        public void EnsureInitialized()
        {
            if (targetCamera == null)
            {
                targetCamera = GetComponent<Camera>();
                if (targetCamera == null)
                {
                    targetCamera = Camera.main;
                }
            }

            if (roadGraph == null)
            {
                roadGraph = UnityEngine.Object.FindAnyObjectByType<RoadGraph>();
            }

            if (!_initialized)
            {
                _pivot3D = EffectiveOverviewPivot;
                _targetPivot3D = EffectiveOverviewPivot;
                _yaw3D = DefaultOverviewYaw;
                _targetYaw3D = DefaultOverviewYaw;
                _pitch3D = DefaultOverviewPitch;
                _targetPitch3D = DefaultOverviewPitch;
                _distance3D = EffectiveOverviewDist;
                _targetDistance3D = EffectiveOverviewDist;
                _mapPosition = EffectiveDefaultMapPos;
                _targetMapPosition = EffectiveDefaultMapPos;
                _mapOrthoSize = EffectiveDefaultMapOrthoSize;
                _targetMapOrthoSize = EffectiveDefaultMapOrthoSize;
                _initialized = true;
            }
        }

        public void SetCameraComponent(Camera cam)
        {
            targetCamera = cam;
        }

        public void ToggleViewMode()
        {
            SetViewMode(!is2DMapMode);
        }

        public void SetViewMode(bool map2D)
        {
            EnsureInitialized();
            is2DMapMode = map2D;

            if (map2D)
            {
                ClearVehicleFollow();
                _mapPosition = EffectiveDefaultMapPos;
                _targetMapPosition = EffectiveDefaultMapPos;
                _mapOrthoSize = EffectiveDefaultMapOrthoSize;
                _targetMapOrthoSize = EffectiveDefaultMapOrthoSize;
            }

            ApplyCameraTransformImmediate();
            OnViewModeChanged?.Invoke(is2DMapMode);
        }

        public void ResetOverview()
        {
            EnsureInitialized();
            ClearVehicleFollow();
            selectedJunctionId = string.Empty;

            if (is2DMapMode)
            {
                _targetMapPosition = EffectiveDefaultMapPos;
                _targetMapOrthoSize = EffectiveDefaultMapOrthoSize;
                _mapPosition = _targetMapPosition;
                _mapOrthoSize = _targetMapOrthoSize;
            }
            else
            {
                _targetPivot3D = EffectiveOverviewPivot;
                _targetYaw3D = DefaultOverviewYaw;
                _targetPitch3D = DefaultOverviewPitch;
                _targetDistance3D = EffectiveOverviewDist;
            }

            ApplyCameraTransformImmediate();
        }

        public bool FocusJunction(string nodeId)
        {
            return FocusJunction(nodeId, immediate: false);
        }

        public bool FocusJunction(string nodeId, bool immediate)
        {
            EnsureInitialized();
            if (!TryGetJunctionCenter(nodeId, out Vector3 center))
            {
                return false;
            }

            ClearVehicleFollow();
            selectedJunctionId = nodeId;

            if (is2DMapMode)
            {
                _targetMapPosition = new Vector3(center.x, DefaultMapPosition.y, center.z);
                _targetMapOrthoSize = Mathf.Clamp(42.0f, MinMapOrthoSize, MaxMapOrthoSize);
                if (immediate)
                {
                    _mapPosition = _targetMapPosition;
                    _mapOrthoSize = _targetMapOrthoSize;
                    ApplyCameraTransformImmediate();
                }
            }
            else
            {
                _targetPivot3D = new Vector3(center.x, 0.5f, center.z);
                _targetDistance3D = DefaultJunctionFocusDistance;
                _targetPitch3D = DefaultJunctionFocusPitch;
                _targetYaw3D = GetPresetYawForJunction(nodeId);

                if (immediate)
                {
                    SnapToTarget();
                }
            }

            OnJunctionSelected?.Invoke(selectedJunctionId);
            return true;
        }

        public void FollowVehicle(VehicleAgent vehicle)
        {
            EnsureInitialized();
            if (vehicle == null || vehicle.IsCompleted)
            {
                ClearVehicleFollow();
                return;
            }

            if (is2DMapMode)
            {
                SetViewMode(false);
            }

            followedVehicle = vehicle;
            Vector3 pos = vehicle.transform.position;
            _targetPivot3D = new Vector3(pos.x, 1.2f, pos.z);
            _targetDistance3D = Mathf.Clamp(followDistance, minDistance, maxDistance);
            _targetPitch3D = Mathf.Clamp(followPitch, minPitch, maxPitch);
            OnVehicleFollowChanged?.Invoke(followedVehicle);
        }

        public void ClearVehicleFollow()
        {
            if (followedVehicle != null)
            {
                followedVehicle = null;
                OnVehicleFollowChanged?.Invoke(null);
            }
        }

        public void SnapToTarget()
        {
            _pivot3D = _targetPivot3D;
            _yaw3D = _targetYaw3D;
            _pitch3D = _targetPitch3D;
            _distance3D = _targetDistance3D;
            _mapPosition = _targetMapPosition;
            _mapOrthoSize = _targetMapOrthoSize;
            ApplyCameraTransformImmediate();
        }

        public void ApplyCameraTransformImmediate()
        {
            EnsureInitialized();
            if (targetCamera == null)
            {
                return;
            }

            if (is2DMapMode)
            {
                targetCamera.orthographic = true;
                targetCamera.orthographicSize = _mapOrthoSize;
                targetCamera.nearClipPlane = 0.3f;
                targetCamera.farClipPlane = 2400.0f;
                targetCamera.transform.SetPositionAndRotation(_mapPosition, Quaternion.Euler(DefaultMapEuler));
            }
            else
            {
                targetCamera.orthographic = false;
                targetCamera.fieldOfView = DefaultPerspectiveFov;
                targetCamera.nearClipPlane = 0.3f;
                targetCamera.farClipPlane = 3200.0f;
                Quaternion rot = Quaternion.Euler(_pitch3D, _yaw3D, 0f);
                Vector3 camPos = _pivot3D - (rot * Vector3.forward) * _distance3D;
                camPos.y = Mathf.Max(2.5f, camPos.y);
                targetCamera.transform.SetPositionAndRotation(camPos, rot);
            }
        }

        public bool TryGetJunctionCenter(string nodeId, out Vector3 center)
        {
            if (string.IsNullOrEmpty(nodeId))
            {
                center = Vector3.zero;
                return false;
            }

            if (roadGraph != null)
            {
                IntersectionNode node = roadGraph.GetIntersection(nodeId);
                if (node != null)
                {
                    center = node.centerPosition;
                    return true;
                }

                for (int i = 0; i < roadGraph.intersections.Count; i++)
                {
                    IntersectionNode n = roadGraph.intersections[i];
                    if (n != null && !string.IsNullOrEmpty(n.displayName) &&
                        string.Equals(n.displayName, nodeId, StringComparison.OrdinalIgnoreCase))
                    {
                        center = n.centerPosition;
                        return true;
                    }
                }
            }

            return TryGetFallbackJunctionCenter(nodeId, out center);
        }

        private static bool TryGetFallbackJunctionCenter(string nodeId, out Vector3 center)
        {
            switch (nodeId)
            {
                case "J4_A":
                    center = new Vector3(-76f, 0f, -18f);
                    return true;
                case "J4_B":
                    center = new Vector3(-6f, 0f, -8f);
                    return true;
                case "J4_C":
                    center = new Vector3(74f, 0f, -20f);
                    return true;
                case "JT_1":
                    center = new Vector3(-64f, 0f, 44f);
                    return true;
                case "JT_2":
                    center = new Vector3(6f, 0f, -68f);
                    return true;
                case "RB_1":
                    center = new Vector3(20f, 0f, 48f);
                    return true;
                default:
                    center = Vector3.zero;
                    return false;
            }
        }

        private void HandleKeyboardPan()
        {
            float horiz = 0f;
            float vert = 0f;
            if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) horiz -= 1f;
            if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) horiz += 1f;
            if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) vert -= 1f;
            if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) vert += 1f;

            if (Mathf.Approximately(horiz, 0f) && Mathf.Approximately(vert, 0f))
            {
                return;
            }

            float dt = Time.unscaledDeltaTime;
            if (dt <= 0f)
            {
                return;
            }

            if (is2DMapMode)
            {
                float scale = _targetMapOrthoSize / DefaultMapOrthoSize;
                Vector3 delta = new Vector3(horiz, 0f, vert).normalized * (keyboardPanSpeed2D * scale * dt);
                _targetMapPosition = ClampMapPosition(_targetMapPosition + delta);
            }
            else
            {
                if (followedVehicle != null)
                {
                    ClearVehicleFollow();
                }

                Quaternion yawRot = Quaternion.Euler(0f, _yaw3D, 0f);
                Vector3 right = yawRot * Vector3.right;
                Vector3 forward = yawRot * Vector3.forward;
                float scale = Mathf.Max(0.4f, _targetDistance3D / 90f);
                Vector3 move = (right * horiz + forward * vert).normalized * (keyboardPanSpeed3D * scale * dt);
                _targetPivot3D = Clamp3DPivot(_targetPivot3D + move);
            }
        }

        private void HandleMouseControls()
        {
            bool pointerOverUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();

            if (!pointerOverUi)
            {
                float scroll = Input.mouseScrollDelta.y;
                if (Mathf.Abs(scroll) > 1e-4f)
                {
                    if (is2DMapMode)
                    {
                        _targetMapOrthoSize = Mathf.Clamp(
                            _targetMapOrthoSize - scroll * zoomSensitivity2D,
                            MinMapOrthoSize,
                            MaxMapOrthoSize);
                    }
                    else
                    {
                        _targetDistance3D = Mathf.Clamp(
                            _targetDistance3D - scroll * zoomSensitivity3D,
                            minDistance,
                            maxDistance);
                    }
                }
            }

            if (Input.GetMouseButtonDown(1) && !pointerOverUi)
            {
                _isDraggingOrbit = true;
                _lastMousePosition = Input.mousePosition;
            }
            else if (Input.GetMouseButtonUp(1))
            {
                _isDraggingOrbit = false;
            }

            if (Input.GetMouseButtonDown(2) && !pointerOverUi)
            {
                _isDraggingPan = true;
                _lastMousePosition = Input.mousePosition;
            }
            else if (Input.GetMouseButtonUp(2))
            {
                _isDraggingPan = false;
            }

            if (_isDraggingOrbit || _isDraggingPan)
            {
                Vector3 delta = Input.mousePosition - _lastMousePosition;
                _lastMousePosition = Input.mousePosition;

                if (is2DMapMode)
                {
                    float scale = _targetMapOrthoSize / DefaultMapOrthoSize;
                    Vector3 pan = new Vector3(-delta.x, 0f, -delta.y) * (panSensitivity3D * 1.6f * scale);
                    _targetMapPosition = ClampMapPosition(_targetMapPosition + pan);
                }
                else
                {
                    if (_isDraggingOrbit)
                    {
                        _targetYaw3D += delta.x * orbitSensitivity;
                        _targetPitch3D = Mathf.Clamp(_targetPitch3D - delta.y * orbitSensitivity, minPitch, maxPitch);
                    }

                    if (_isDraggingPan)
                    {
                        if (followedVehicle != null)
                        {
                            ClearVehicleFollow();
                        }

                        Quaternion yawRot = Quaternion.Euler(0f, _yaw3D, 0f);
                        Vector3 right = yawRot * Vector3.right;
                        Vector3 forward = yawRot * Vector3.forward;
                        float scale = Mathf.Max(0.4f, _targetDistance3D / 80f);
                        Vector3 pan = (-right * delta.x - forward * delta.y) * (panSensitivity3D * scale);
                        _targetPivot3D = Clamp3DPivot(_targetPivot3D + pan);
                    }
                }
            }
        }

        private void HandleLeftClickPick()
        {
            if (!Input.GetMouseButtonDown(0) || targetCamera == null)
            {
                return;
            }

            if (EventSystem.current != null && EventSystem.current.IsPointerOverGameObject())
            {
                return;
            }

            Ray ray = targetCamera.ScreenPointToRay(Input.mousePosition);
            if (incidentClickMode && roadGraph != null && roadGraph.lanes != null)
            {
                Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
                if (groundPlane.Raycast(ray, out float enter))
                {
                    Vector3 clickWorld = ray.GetPoint(enter);
                    LaneSegment nearest = null;
                    float bestDistSqr = 36f * 36f;
                    for (int i = 0; i < roadGraph.lanes.Count; i++)
                    {
                        LaneSegment l = roadGraph.lanes[i];
                        if (l == null || l.isRoundaboutArc) continue;
                        Vector3 mid = l.SamplePosition(l.TotalLength * 0.5f);
                        float dSqr = (mid - clickWorld).sqrMagnitude;
                        if (dSqr < bestDistSqr)
                        {
                            bestDistSqr = dSqr;
                            nearest = l;
                        }
                    }

                    if (nearest != null)
                    {
                        nearest.isBlockedByIncident = !nearest.isBlockedByIncident;
                        OnLaneIncidentToggled?.Invoke(nearest);
                        return;
                    }
                }
            }

            int hitCount = Physics.RaycastNonAlloc(ray, _raycastHits, 3200.0f);
            if (hitCount <= 0)
            {
                return;
            }

            // Sort hits by distance ascending (alloc-free insertion sort)
            for (int i = 1; i < hitCount; i++)
            {
                RaycastHit key = _raycastHits[i];
                int j = i - 1;
                while (j >= 0 && _raycastHits[j].distance > key.distance)
                {
                    _raycastHits[j + 1] = _raycastHits[j];
                    j--;
                }
                _raycastHits[j + 1] = key;
            }

            JunctionPicker closestPicker = null;
            float closestPickerDist = float.MaxValue;
            VehicleAgent closestVehicle = null;
            float closestVehicleDist = float.MaxValue;

            for (int i = 0; i < hitCount; i++)
            {
                Collider col = _raycastHits[i].collider;
                if (col == null)
                {
                    continue;
                }

                if (closestPicker == null)
                {
                    JunctionPicker picker = col.GetComponentInParent<JunctionPicker>();
                    if (picker != null)
                    {
                        picker.EnsureNodeResolved();
                        if (!string.IsNullOrEmpty(picker.nodeId))
                        {
                            closestPicker = picker;
                            closestPickerDist = _raycastHits[i].distance;
                        }
                    }
                }

                if (closestVehicle == null)
                {
                    VehicleAgent agent = col.GetComponentInParent<VehicleAgent>();
                    if (agent != null && !agent.IsCompleted)
                    {
                        closestVehicle = agent;
                        closestVehicleDist = _raycastHits[i].distance;
                    }
                }

                if (closestPicker != null && closestVehicle != null)
                {
                    break;
                }
            }

            if (is2DMapMode)
            {
                if (closestPicker != null)
                {
                    selectedJunctionId = closestPicker.nodeId;
                    OnJunctionSelected?.Invoke(selectedJunctionId);
                }
                return;
            }

            if (closestVehicle != null && (closestPicker == null || closestVehicleDist <= closestPickerDist))
            {
                FollowVehicle(closestVehicle);
                return;
            }

            if (closestPicker != null)
            {
                FocusJunction(closestPicker.nodeId);
            }
        }

        private static float GetPresetYawForJunction(string nodeId)
        {
            return nodeId switch
            {
                "J4_A" => 22f,
                "J4_B" => -18f,
                "J4_C" => -28f,
                "JT_1" => 32f,
                "JT_2" => 12f,
                "RB_1" => -24f,
                _ => DefaultOverviewYaw
            };
        }

        private Vector3 ClampMapPosition(Vector3 pos)
        {
            pos.x = Mathf.Clamp(pos.x, mapPanMinXZ.x, mapPanMaxXZ.x);
            pos.y = DefaultMapPosition.y;
            pos.z = Mathf.Clamp(pos.z, mapPanMinXZ.y, mapPanMaxXZ.y);
            return pos;
        }

        private Vector3 Clamp3DPivot(Vector3 pivot)
        {
            float limX = IsBengaluruMode ? 2200f : 165f;
            float limZMin = IsBengaluruMode ? -2200f : -105f;
            float limZMax = IsBengaluruMode ? 1400f : 115f;
            pivot.x = Mathf.Clamp(pivot.x, -limX, limX);
            pivot.y = Mathf.Clamp(pivot.y, 0f, 15f);
            pivot.z = Mathf.Clamp(pivot.z, limZMin, limZMax);
            return pivot;
        }
    }
}
