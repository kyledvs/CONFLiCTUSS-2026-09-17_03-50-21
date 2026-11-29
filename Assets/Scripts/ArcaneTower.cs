using UnityEngine;

namespace Conflictuss.Networking
{
    [RequireComponent(typeof(MinimapAffiliation))]
    public sealed class ArcaneTower : Mirror.NetworkBehaviour
    {
        [SerializeField] private ArcaneProjectile projectilePrefab;
        [SerializeField] private float range = 30f;
        [SerializeField] private float fireInterval = 1.2f;
        [SerializeField] private float spawnOffset = 2.2f;
        private MinimapAffiliation affiliation;
        private float nextShot;
        private readonly Collider[] candidates = new Collider[128];

        private void Awake()
        {
            affiliation = GetComponent<MinimapAffiliation>();
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            var owner = GetComponentInParent<BaseTeam>();
            if (owner != null && affiliation != null) affiliation.SetTeam(owner.TeamId);
        }

        [Mirror.ServerCallback]
private void Update()
        {
            if (Time.time < nextShot || projectilePrefab == null) return;
            nextShot = Time.time + fireInterval;
            int count = Physics.OverlapSphereNonAlloc(transform.position, range, candidates, ~0, QueryTriggerInteraction.Ignore);
            Transform target = null;
            float nearest = range * range;
            for (int i = 0; i < count; i++)
            {
                var player = candidates[i].GetComponentInParent<NetworkBallController>();
                var npc = candidates[i].GetComponentInParent<ArcaneTargetHealth>();
                Transform candidate = player != null && player.CurrentHealth > 0 ? player.transform : npc != null && npc.CurrentHealth > 0 ? npc.transform : null;
                if (candidate == null || MinimapAffiliation.IsFriendlyTo(candidate, affiliation != null ? affiliation.TeamId : -1)) continue;
                float distance = (candidate.position - transform.position).sqrMagnitude;
if (distance < nearest) { nearest = distance; target = candidate; }
            }
            if (target == null) return;
            Vector3 aim = (target.position - transform.position).normalized;
            Vector3 direction = (aim * 0.25f + Random.onUnitSphere + Vector3.up * 0.5f).normalized;
            var bolt = Instantiate(projectilePrefab, transform.position + direction * spawnOffset, Quaternion.LookRotation(direction));
            bolt.Initialize(target, affiliation != null ? affiliation.TeamId : -1);
            Mirror.NetworkServer.Spawn(bolt.gameObject);
}
    }
}
