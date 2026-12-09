using UnityEngine;
using UnityEngine.InputSystem;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Smoothly follows a target Transform with full 3D orbital control:
    /// - Middle mouse drag rotates (yaw) and tilts (pitch) the camera view.
    /// - Mouse scroll wheel zooms in and out.
    /// - Uses LateUpdate with SmoothDamp and angle interpolation for jitter-free tracking.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class SmoothCameraFollow : MonoBehaviour
    {
        public static SmoothCameraFollow Instance { get; private set; }

        [Header("Target Tracking")]
        [Tooltip("The transform to follow (auto-assigned by the local player on spawn).")]
        [SerializeField] private Transform target;

        [Tooltip("Target point offset to look at relative to the target.")]
        [SerializeField] private Vector3 lookAtOffset = new Vector3(0f, 0.5f, 0f);

        [Header("Legacy Offset / Initial Calibration")]
        [Tooltip("Initial offset relative to the target's world position. Used on startup to calibrate initial yaw, pitch, and distance.")]
        [SerializeField] private Vector3 offset = new Vector3(0f, 6f, -9f);

        [Header("Orbit & Tilt (Middle Mouse Drag)")]
        [Tooltip("Horizontal rotation sensitivity (degrees per pixel).")]
        [SerializeField] private float orbitSensitivity = 0.25f;

        [Tooltip("Vertical tilt sensitivity (degrees per pixel).")]
        [SerializeField] private float tiltSensitivity = 0.2f;

        [Tooltip("Minimum vertical pitch angle in degrees (prevents clipping through floor).")]
        [SerializeField] private float minPitch = 10f;

        [Tooltip("Maximum vertical pitch angle in degrees (prevents flipping upside down).")]
        [SerializeField] private float maxPitch = 80f;

        [Tooltip("Invert horizontal orbit rotation direction.")]
        [SerializeField] private bool invertYaw = false;

        [Tooltip("Invert vertical tilt direction (default: dragging up tilts camera to steeper top-down angle, dragging down levels toward horizon).")]
        [SerializeField] private bool invertPitch = false;

        [Tooltip("Speed at which camera yaw and pitch interpolate toward target angles.")]
        [SerializeField] private float orbitSmoothSpeed = 20f;

        [Tooltip("Lock and hide cursor while holding middle mouse for unlimited continuous rotation.")]
        [SerializeField] private bool lockCursorWhileOrbiting = true;

        [Header("Zoom (Mouse Scroll Wheel)")]
        [Tooltip("Zoom sensitivity when scrolling.")]
        [SerializeField] private float zoomSensitivity = 1.5f;

        [Tooltip("Minimum camera distance from the target.")]
        [SerializeField] private float minDistance = 3.5f;

        [Tooltip("Maximum camera distance from the target.")]
        [SerializeField] private float maxDistance = 25f;

        [Tooltip("Speed at which camera distance interpolates toward target distance.")]
        [SerializeField] private float zoomSmoothSpeed = 15f;

        [Header("Smoothing")]
        [Tooltip("Time in seconds to smoothly reach the target position.")]
        [Range(0.01f, 1f)]
        [SerializeField] private float smoothTime = 0.12f;

        [Tooltip("Speed at which camera rotates to face target.")]
        [SerializeField] private float rotationSpeed = 15f;

        // Current orbital state
        private float targetYaw = 0f;
        private float targetPitch = 32f;
        private float targetDistance = 10.5f;

        private float currentYaw = 0f;
        private float currentPitch = 32f;
        private float currentDistance = 10.5f;

        private Vector3 currentVelocity = Vector3.zero;
        private bool isOrbiting = false;
        private bool stationarySpectatorView;

        // Default reset snapshot
        private float defaultYaw;
        private float defaultPitch;
        private float defaultDistance;

        public Transform Target => target;
        public float CurrentYaw => currentYaw;
        public float CurrentPitch => currentPitch;
        public float CurrentDistance => currentDistance;
        public bool IsOrbiting => isOrbiting;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;

            // Calibrate initial orbit values from offset and lookAtOffset
            Vector3 diff = offset - lookAtOffset;
            float dist = diff.magnitude;
            if (dist > 0.01f)
            {
                defaultDistance = Mathf.Clamp(dist, minDistance, maxDistance);
                float pitchAngle = Mathf.Rad2Deg * Mathf.Asin(Mathf.Clamp(diff.y / dist, -1f, 1f));
                defaultPitch = Mathf.Clamp(pitchAngle, minPitch, maxPitch);
                defaultYaw = Mathf.Rad2Deg * Mathf.Atan2(diff.x, -diff.z);
            }
            else
            {
                defaultDistance = 10f;
                defaultPitch = 30f;
                defaultYaw = 0f;
            }

            targetYaw = currentYaw = defaultYaw;
            targetPitch = currentPitch = defaultPitch;
            targetDistance = currentDistance = defaultDistance;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
            UnlockCursorIfNeeded();
        }

        private void OnDisable()
        {
            UnlockCursorIfNeeded();
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus)
            {
                UnlockCursorIfNeeded();
            }
        }

        private void UnlockCursorIfNeeded()
        {
            if (isOrbiting && lockCursorWhileOrbiting)
            {
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
                isOrbiting = false;
            }
        }

        /// <summary>
        /// Locks camera onto the specified player transform.
        /// </summary>
        public void SetTarget(Transform newTarget, bool snapImmediately = false)
        {
            stationarySpectatorView = false;
            target = newTarget;
            if (target != null && snapImmediately)
            {
                Vector3 lookTarget = target.position + lookAtOffset;
                Quaternion orbitRotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
                Vector3 cameraOffset = orbitRotation * new Vector3(0f, 0f, -currentDistance);

                transform.position = lookTarget + cameraOffset;
                transform.rotation = Quaternion.LookRotation(lookTarget - transform.position);
                currentVelocity = Vector3.zero;
            }
        }

        /// <summary>
        /// Clears the followed target.
        /// </summary>
        public void ClearTarget()
        {
            target = null;
        }

        public void SetSpectatorOverview()
        {
            target = null;
            stationarySpectatorView = true;
            UnlockCursorIfNeeded();

            Camera camera = GetComponent<Camera>();
            BaseTeam[] teams = FindObjectsByType<BaseTeam>(FindObjectsInactive.Include);
            Vector3 center = new Vector3(0f, 0f, 100f);
            float halfWidth = 135f;
            float halfDepth = 135f;
            if (teams.Length > 0)
            {
                Bounds bounds = new Bounds(teams[0].transform.position, Vector3.zero);
                foreach (BaseTeam team in teams) bounds.Encapsulate(team.transform.position);
                center = bounds.center;
                halfWidth = bounds.extents.x + 30f;
                halfDepth = bounds.extents.z + 30f;
            }

            float aspect = camera.aspect > 0f ? camera.aspect : 1f;
            float requiredHalfHeight = Mathf.Max(halfDepth, halfWidth / aspect);
            float distance = requiredHalfHeight / Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            transform.position = center + Vector3.up * distance;
            transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            currentVelocity = Vector3.zero;
        }

        /// <summary>
        /// Resets the camera orientation and distance back to default calibration.
        /// </summary>
        public void ResetView()
        {
            targetYaw = defaultYaw;
            targetPitch = defaultPitch;
            targetDistance = defaultDistance;
        }

        private void HandleInput()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            // 1. Orbit & Tilt with Middle Mouse Button drag
            if (mouse.middleButton.isPressed)
            {
                if (!isOrbiting)
                {
                    isOrbiting = true;
                    if (lockCursorWhileOrbiting)
                    {
                        Cursor.lockState = CursorLockMode.Locked;
                        Cursor.visible = false;
                    }
                }

                Vector2 delta = mouse.delta.ReadValue();
                if (delta.sqrMagnitude > 0.0001f)
                {
                    float yawDelta = delta.x * orbitSensitivity * (invertYaw ? -1f : 1f);
                    float pitchDelta = delta.y * tiltSensitivity * (invertPitch ? -1f : 1f);

                    targetYaw += yawDelta;
                    targetPitch = Mathf.Clamp(targetPitch + pitchDelta, minPitch, maxPitch);
                }
            }
            else if (isOrbiting)
            {
                isOrbiting = false;
                if (lockCursorWhileOrbiting)
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = true;
                }
            }

            // 2. Zoom with Mouse Scroll Wheel
            float scrollY = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scrollY) > 0.01f)
            {
                // Normalize Windows mouse wheel (~120 per notch) while supporting trackpads
                float scrollDelta = scrollY;
                if (Mathf.Abs(scrollDelta) >= 60f)
                {
                    scrollDelta = Mathf.Sign(scrollDelta) * (Mathf.Abs(scrollDelta) / 120f);
                }

                targetDistance = Mathf.Clamp(targetDistance - (scrollDelta * zoomSensitivity), minDistance, maxDistance);
            }
        }

        private void LateUpdate()
        {
            if (stationarySpectatorView) return;
            HandleInput();

            if (target == null) return;

            // Smoothly interpolate current angles and distance toward targets
            currentYaw = Mathf.Lerp(currentYaw, targetYaw, orbitSmoothSpeed * Time.deltaTime);
            currentPitch = Mathf.Lerp(currentPitch, targetPitch, orbitSmoothSpeed * Time.deltaTime);
            currentDistance = Mathf.Lerp(currentDistance, targetDistance, zoomSmoothSpeed * Time.deltaTime);

            Vector3 lookTarget = target.position + lookAtOffset;
            Quaternion orbitRotation = Quaternion.Euler(currentPitch, currentYaw, 0f);
            Vector3 desiredPosition = lookTarget + (orbitRotation * new Vector3(0f, 0f, -currentDistance));

            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref currentVelocity, smoothTime);

            Vector3 lookDirection = lookTarget - transform.position;
            if (lookDirection.sqrMagnitude > 0.001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(lookDirection);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
            }
        }
    }
}

