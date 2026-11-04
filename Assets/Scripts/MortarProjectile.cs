using UnityEngine;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Visual mortar projectile that travels along a deterministic parabolic ballistic arc.
    /// Does NOT require NetworkTransform or continuous network synchronization:
    /// All clients compute the exact same arc locally from startPos, targetPos, and flightDuration.
    /// </summary>
    public class MortarProjectile : MonoBehaviour
    {
        [Header("Visual Components")]
        [SerializeField] private TrailRenderer trailRenderer;
        [SerializeField] private Light shellLight;

        private Vector3 startPosition;
        private Vector3 targetPosition;
        private float flightDuration = 2.0f;
        private float arcHeight = 22f;
        private GameObject explosionPrefab;

        private float elapsedTime = 0f;
        private bool isLaunched = false;

        public void Launch(Vector3 start, Vector3 target, float duration, float height, GameObject explosionEffectPrefab = null)
        {
            startPosition = start;
            targetPosition = target;
            flightDuration = Mathf.Max(0.1f, duration);
            arcHeight = height;
            explosionPrefab = explosionEffectPrefab;

            transform.position = start;
            elapsedTime = 0f;
            isLaunched = true;

            // Orient towards initial trajectory
            Vector3 initialTangent = (targetPosition - startPosition) + Vector3.up * (4f * arcHeight);
            if (initialTangent.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.LookRotation(initialTangent.normalized);
            }
        }

        private void Update()
        {
            if (!isLaunched) return;

            elapsedTime += Time.deltaTime;
            float t = Mathf.Clamp01(elapsedTime / flightDuration);

            // 1. Linear interpolation on XZ (and Y base)
            Vector3 currentPos = Vector3.Lerp(startPosition, targetPosition, t);

            // 2. Parabolic arc elevation: 4 * h * t * (1 - t) reaches peak h at t = 0.5
            float arcOffset = 4f * arcHeight * t * (1f - t);
            currentPos.y += arcOffset;
            transform.position = currentPos;

            // 3. Align rotation along tangent velocity vector
            Vector3 tangent = (targetPosition - startPosition) + Vector3.up * (4f * arcHeight * (1f - 2f * t));
            if (tangent.sqrMagnitude > 0.001f)
            {
                transform.rotation = Quaternion.LookRotation(tangent.normalized);
            }

            // 4. Detonate on arrival
            if (t >= 1f)
            {
                OnImpact();
            }
        }

        private void OnImpact()
        {
            isLaunched = false;

            if (explosionPrefab != null)
            {
                Instantiate(explosionPrefab, targetPosition, Quaternion.identity);
            }

            Destroy(gameObject);
        }
    }
}
