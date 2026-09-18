using UnityEngine;
using Mirror;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Network-synchronized projectile.
    /// Simulated across server and clients with hit detection and physics knockback.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(NetworkIdentity))]
    public class NetworkBullet : NetworkBehaviour
    {
        [Header("Bullet Speed & Dynamics")]
        [SerializeField] private float speed = 30f;
        [SerializeField] private float lifetime = 3.5f;
        [SerializeField] private float knockbackForce = 14f;

        [Header("Visuals")]
        [SerializeField] private TrailRenderer trail;

        [SyncVar] private uint shooterNetId;

        private Rigidbody rb;
        private bool hasHit = false;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            rb.useGravity = false;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            if (trail == null)
            {
                trail = GetComponentInChildren<TrailRenderer>();
            }
        }

        [Server]
        public void Initialize(uint ownerNetId, Vector3 direction)
        {
            shooterNetId = ownerNetId;
            transform.forward = direction.normalized;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            Invoke(nameof(DestroySelf), lifetime);
        }

        private void Start()
        {
            if (rb != null)
            {
                rb.linearVelocity = transform.forward * speed;
            }
        }

        private void FixedUpdate()
        {
            // Maintain constant linear velocity
            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = transform.forward * speed;
            }
        }

        [ServerCallback]
        private void OnTriggerEnter(Collider other)
        {
            if (hasHit) return;

            // 1. Ignore shooter
            var otherIdentity = other.GetComponentInParent<NetworkIdentity>();
            if (otherIdentity != null && otherIdentity.netId == shooterNetId)
            {
                return;
            }

            hasHit = true;

            // 2. Check if we hit another player ball
            var targetRb = other.GetComponentInParent<Rigidbody>();
            if (targetRb != null && otherIdentity != null && otherIdentity.netId != shooterNetId)
            {
                // Apply physics knockback impulse
                Vector3 impulse = transform.forward * knockbackForce + Vector3.up * 1.5f;
                targetRb.AddForce(impulse, ForceMode.Impulse);
                Debug.Log($"[NetworkBullet] Hit {otherIdentity.name}! Knockback applied.");
            }

            // 3. Destroy for everyone on the server
            DestroySelf();
        }

        [Server]
        private void DestroySelf()
        {
            CancelInvoke(nameof(DestroySelf));
            NetworkServer.Destroy(gameObject);
        }
    }
}
