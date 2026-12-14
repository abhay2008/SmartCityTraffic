using UnityEngine;

namespace SmartCityTraffic.CameraControl
{
    /// <summary>
    /// Seamless 3D Perspective / 2D Top-Down Orthographic Command Map camera (toggle with Tab).
    /// </summary>
    public class DualViewCameraController : MonoBehaviour
    {
        public bool Is2DMode { get; private set; } = true;
        public float PanSpeed = 220f;
        public float ZoomSpeed = 450f;

        private UnityEngine.Camera _cam;
        private Vector3 _focusPos = Vector3.zero;
        private float _orthoSize = 680f;
        private float _3dHeight = 240f;
        private float _3dYaw = 0f;

        private void Awake()
        {
            _cam = GetComponent<UnityEngine.Camera>();
            ApplyMode();
        }

        private void Update()
        {
            if (Input.GetKeyDown(KeyCode.Tab)) ToggleMode();

            float h = Input.GetAxis("Horizontal");
            float v = Input.GetAxis("Vertical");
            float scroll = Input.GetAxis("Mouse ScrollWheel");

            Vector3 move = (Quaternion.Euler(0, _3dYaw, 0) * new Vector3(h, 0, v)) * (PanSpeed * Time.unscaledDeltaTime);
            _focusPos += move;

            if (Is2DMode)
            {
                _orthoSize = Mathf.Clamp(_orthoSize - scroll * ZoomSpeed, 120f, 1500f);
                _cam.orthographicSize = _orthoSize;
                transform.position = new Vector3(_focusPos.x, 900f, _focusPos.z);
                transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            }
            else
            {
                if (Input.GetMouseButton(1)) _3dYaw += Input.GetAxis("Mouse X") * 3.5f;
                _3dHeight = Mathf.Clamp(_3dHeight - scroll * ZoomSpeed * 0.6f, 25f, 650f);
                Vector3 offset = Quaternion.Euler(45f, _3dYaw, 0f) * new Vector3(0f, 0f, -_3dHeight * 1.4f);
                transform.position = _focusPos + offset;
                transform.LookAt(_focusPos);
            }
        }

        public void ToggleMode()
        {
            Is2DMode = !Is2DMode;
            ApplyMode();
        }

        public void FocusOn(Vector3 worldPos, bool switchTo3D = true)
        {
            _focusPos = new Vector3(worldPos.x, 0f, worldPos.z);
            if (switchTo3D) { Is2DMode = false; _3dHeight = 110f; ApplyMode(); }
        }

        private void ApplyMode()
        {
            if (_cam == null) return;
            _cam.orthographic = Is2DMode;
            _cam.farClipPlane = 4000f;
            if (Is2DMode) _cam.orthographicSize = _orthoSize;
        }
    }
}
