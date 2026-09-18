using UnityEngine;
using Mirror;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Floats around the player ball strictly on the horizontal (XZ) plane.
    /// Never tilts up or down (pitch/roll remain 0).
    /// Maintains upright horizontal orientation even when the parent ball is rolling and spinning with physics.
    /// </summary>
    public class FlatAimPointer : MonoBehaviour
    {
        [Header("Orbit & Elevation")]
        [Tooltip("Distance from the ball's center to the pointer.")]
        [SerializeField] private float orbitDistance = 0.85f;

        [Tooltip("Elevation offset above the ball's center.")]
        [SerializeField] private float heightOffset = 0.1f;

        [Header("Smoothing")]
        [SerializeField] private float rotationSmoothSpeed = 25f;

        [Header("Laser Sight")]
        [SerializeField] private LineRenderer laserSight;
        [SerializeField] private float laserLength = 12f;

        [Header("Visuals")]
        [SerializeField] private MeshRenderer[] pointerRenderers;

        private Transform parentBall;
        private Vector3 currentAimDirection = Vector3.forward;
        private float currentAimAngle = 0f;

        public Vector3 CurrentAimDirection => currentAimDirection;
        public float CurrentAimAngle => currentAimAngle;

        private void Awake()
        {
            parentBall = transform.parent;
            // Detach parent rotation coupling during updates
            if (pointerRenderers == null || pointerRenderers.Length == 0)
            {
                pointerRenderers = GetComponentsInChildren<MeshRenderer>();
            }
        }

        /// <summary>
        /// Updates the pointer's flat aim direction (Y is always forced to 0).
        /// </summary>
        public void SetAimDirection(Vector3 flatDirection, bool instant = false)
        {
            flatDirection.y = 0f; // strictly flat axis!
            if (flatDirection.sqrMagnitude > 0.0001f)
            {
                currentAimDirection = flatDirection.normalized;
                currentAimAngle = Mathf.Atan2(currentAimDirection.x, currentAimDirection.z) * Mathf.Rad2Deg;
            }
        }

        /// <summary>
        /// Updates the pointer's flat aim angle (in degrees).
        /// </summary>
        public void SetAimAngle(float angle)
        {
            currentAimAngle = angle;
            float rad = angle * Mathf.Deg2Rad;
            currentAimDirection = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }

        public void SetColor(Color color)
        {
            if (pointerRenderers == null) return;
            MaterialPropertyBlock block = new MaterialPropertyBlock();
            foreach (var r in pointerRenderers)
            {
                if (r == null) continue;
                r.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                block.SetColor("_Color", color);
                block.SetColor("_EmissionColor", color * 1.5f);
                r.SetPropertyBlock(block);
            }

            if (laserSight != null)
            {
                laserSight.startColor = new Color(color.r, color.g, color.b, 0.6f);
                laserSight.endColor = new Color(color.r, color.g, color.b, 0f);
            }
        }

        private void LateUpdate()
        {
            if (parentBall == null) return;

            // 1. Calculate desired world position: orbit around ball on flat plane + height offset
            Vector3 desiredPos = parentBall.position + currentAimDirection * orbitDistance + Vector3.up * heightOffset;
            transform.position = desiredPos;

            // 2. Set world rotation strictly on Y axis (never pitch up or down!)
            Quaternion desiredRotation = Quaternion.Euler(0f, currentAimAngle, 0f);
            transform.rotation = Quaternion.Slerp(transform.rotation, desiredRotation, rotationSmoothSpeed * Time.deltaTime);

            // 3. Update laser sight beam
            if (laserSight != null && laserSight.enabled)
            {
                laserSight.SetPosition(0, transform.position + transform.forward * 0.2f);
                laserSight.SetPosition(1, transform.position + transform.forward * laserLength);
            }
        }
    }
}
