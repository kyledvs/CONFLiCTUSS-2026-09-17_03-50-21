using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class ArcaneProjectile : Mirror.NetworkBehaviour
    {
        [SerializeField] private float launchDuration = 0.3f;
        [SerializeField] private float launchSpeed = 12f;
        [SerializeField] private float dartSpeed = 40f;
        [SerializeField] private float turnSpeed = 720f;
        [SerializeField] private float lifetime = 5f;
        [SerializeField] private float hitRadius = 0.3f;
        [SerializeField] private int damage = 6;
        private Transform target;
        private int firingTeam = -1;
        private float age;
        private readonly RaycastHit[] hits = new RaycastHit[32];

        [Mirror.Server]
        public void Initialize(Transform newTarget, int sourceTeam = -1) { target = newTarget; firingTeam = sourceTeam; }

        [Mirror.ServerCallback]
        private void FixedUpdate()
        {
            if (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished)
            {
                Mirror.NetworkServer.Destroy(gameObject);
                return;
            }
            age += Time.fixedDeltaTime;
            if (target == null || age >= lifetime || MinimapAffiliation.IsFriendlyTo(target, firingTeam)) { Mirror.NetworkServer.Destroy(gameObject); return; }
            if (age >= launchDuration)
{
                var delta = target.position - transform.position;
                if (delta.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(delta), turnSpeed * Time.fixedDeltaTime);
            }
            float speed = age < launchDuration ? launchSpeed : dartSpeed;
            Vector3 step = transform.forward * speed * Time.fixedDeltaTime;
            int count = Physics.SphereCastNonAlloc(transform.position, hitRadius, transform.forward, hits, step.magnitude, ~0, QueryTriggerInteraction.Ignore);
            Collider closest = null;
            float distance = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                var collider = hits[i].collider;
                var hitbox = collider.GetComponentInParent<TowerHitbox>();
                if (hitbox != null && hitbox.Tower != null && MinimapAffiliation.IsFriendlyTo(hitbox.Tower.transform, firingTeam)) continue;
                var owner = collider.GetComponentInParent<BaseTeam>();
                if (owner != null && owner.TeamId == firingTeam) continue;
                if (collider.GetComponentInParent<ArcaneProjectile>() != null || MinimapAffiliation.IsFriendlyTo(collider.transform, firingTeam)) continue;
                if (hits[i].distance < distance) { distance = hits[i].distance; closest = collider; }
}
            if (closest != null)
            {
                var player = closest.GetComponentInParent<NetworkBallController>();
                var npc = closest.GetComponentInParent<ArcaneTargetHealth>();
                if (player != null) player.TakeDamage(damage, transform.forward, 0f);
                else if (npc != null) npc.TakeDamage(damage);
                else
                {
                    var tower = closest.GetComponentInParent<ArcaneTower>();
                    var hitbox = closest.GetComponentInParent<TowerHitbox>();
                    if (tower == null && hitbox != null) tower = hitbox.Tower;
                    if (tower != null) tower.TakeDamage(damage);
                }
                Mirror.NetworkServer.Destroy(gameObject);
                return;
            }
            transform.position += step;
        }
    }
}
