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
        [SerializeField] private float knockbackForce = 3.5f;
        [SerializeField] private int damage = 5;

        [Header("Visuals")]
        [SerializeField] private TrailRenderer trail;

        [SyncVar] private uint shooterNetId;
        private int shooterTeam = -1;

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
        public void Initialize(uint ownerNetId, Vector3 direction, int teamId)
        {
            shooterNetId = ownerNetId;
            shooterTeam = teamId;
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
            if (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished)
            {
                DestroySelf();
                return;
            }

            // 1. Ignore shooter
            var otherIdentity = other.GetComponentInParent<NetworkIdentity>();
            if (otherIdentity != null && otherIdentity.netId == shooterNetId)
            {
                return;
            }

            // Ignore collisions with other projectiles
            if (other.GetComponentInParent<NetworkBullet>() != null)
            {
                return;
            }

            var hitbox = other.GetComponentInParent<TowerHitbox>();
            Transform target = hitbox != null && hitbox.Tower != null ? hitbox.Tower.transform : other.transform;
            if (MinimapAffiliation.IsFriendlyTo(target, shooterTeam)) return;

            hasHit = true;

            // 2. Check if we hit another player ball
            var targetBall = other.GetComponentInParent<NetworkBallController>();
            if (targetBall != null && otherIdentity != null && otherIdentity.netId != shooterNetId)
            {
                targetBall.TakeDamage(damage, transform.forward, knockbackForce, shooterNetId);
                Debug.Log($"[NetworkBullet] Hit {otherIdentity.name}! Damage: {damage}, Knockback: {knockbackForce}");
            }
            else
            {
                var tower = other.GetComponentInParent<ArcaneTower>();
                if (tower == null && hitbox != null) tower = hitbox.Tower;
                var unit = other.GetComponentInParent<ArcaneTargetHealth>();
                if (tower != null) tower.TakeDamage(damage, shooterNetId);
                else if (unit != null) unit.TakeDamage(damage);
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
