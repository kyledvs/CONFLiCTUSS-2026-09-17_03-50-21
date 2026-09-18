using UnityEngine;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Smoothly follows a target Transform (such as the local network player ball).
    /// Uses LateUpdate with SmoothDamp/Lerp to ensure jitter-free tracking behind physics updates.
    /// </summary>
    [RequireComponent(typeof(Camera))]
    public class SmoothCameraFollow : MonoBehaviour
    {
        public static SmoothCameraFollow Instance { get; private set; }

        [Header("Target Tracking")]
        [Tooltip("The transform to follow (auto-assigned by the local player on spawn).")]
        [SerializeField] private Transform target;

        [Header("Offset & Positioning")]
        [Tooltip("Offset relative to the target's world position.")]
        [SerializeField] private Vector3 offset = new Vector3(0f, 6f, -9f);

        [Tooltip("Target point offset to look at relative to the target.")]
        [SerializeField] private Vector3 lookAtOffset = new Vector3(0f, 0.5f, 0f);

        [Header("Smoothing")]
        [Tooltip("Time in seconds to smoothly reach the target position.")]
        [Range(0.01f, 1f)]
        [SerializeField] private float smoothTime = 0.15f;

        [Tooltip("Speed at which camera rotates to face target.")]
        [SerializeField] private float rotationSpeed = 10f;

        private Vector3 currentVelocity = Vector3.zero;

        public Transform Target => target;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this)
            {
                Instance = null;
            }
        }

        /// <summary>
        /// Locks camera onto the specified player transform.
        /// </summary>
        public void SetTarget(Transform newTarget, bool snapImmediately = false)
        {
            target = newTarget;
            if (target != null && snapImmediately)
            {
                transform.position = target.position + offset;
                transform.LookAt(target.position + lookAtOffset);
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

        private void LateUpdate()
        {
            if (target == null) return;

            Vector3 desiredPosition = target.position + offset;
            transform.position = Vector3.SmoothDamp(transform.position, desiredPosition, ref currentVelocity, smoothTime);

            Vector3 lookTarget = target.position + lookAtOffset;
            Vector3 lookDirection = lookTarget - transform.position;
            if (lookDirection.sqrMagnitude > 0.001f)
            {
                Quaternion targetRotation = Quaternion.LookRotation(lookDirection);
                transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, rotationSpeed * Time.deltaTime);
            }
        }
    }
}
