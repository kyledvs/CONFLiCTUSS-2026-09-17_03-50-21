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
        [Header("Health & Armour")]
        [SerializeField, Min(1)] private int maxHealth = 100;
        [SerializeField, Min(0)] private int armour = 2;
        [Mirror.SyncVar(hook = nameof(OnHealthChanged))] private int currentHealth = 100;
        [Header("Damage Visuals")]
        [Tooltip("The stone body belonging to this tower, hidden on destruction.")]
        [SerializeField] private GameObject structure;
        [SerializeField] private ParticleSystem damageSmoke;
        [SerializeField] private float lightSmokeRate = 3f;
        [SerializeField] private float heavySmokeRate = 14f;
        private MinimapAffiliation affiliation;
        private Renderer[] towerRenderers;
        private Collider[] towerColliders;
        private Light[] towerLights;
        private float nextShot;
        private Collider[] candidates = new Collider[128];

        public int MaxHealth => maxHealth;
        public int CurrentHealth => currentHealth;
        public int Armour => armour;
        public bool IsDestroyed => currentHealth <= 0;

        private void Awake()
        {
            affiliation = GetComponent<MinimapAffiliation>();
            towerRenderers = GetComponentsInChildren<Renderer>(true);
            towerColliders = GetComponentsInChildren<Collider>(true);
            towerLights = GetComponentsInChildren<Light>(true);
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            currentHealth = maxHealth;
            var owner = GetComponentInParent<BaseTeam>();
            if (owner != null && affiliation != null) affiliation.SetTeam(owner.TeamId);
            RefreshDamageVisuals();
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            RefreshDamageVisuals();
        }

        [Mirror.Server]
        public void TakeDamage(int damage, uint attackerNetId = 0)
        {
            if (IsDestroyed || (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished)) return;
            currentHealth = Mathf.Max(0, currentHealth - Mathf.Max(0, damage - Mathf.Max(0, armour)));
            if (IsDestroyed && attackerNetId != 0 && Mirror.NetworkServer.spawned.TryGetValue(attackerNetId, out var attackerIdentity))
            {
                var killer = attackerIdentity.GetComponent<NetworkBallController>();
                var killerTeam = attackerIdentity.GetComponent<MinimapAffiliation>();
                if (killer != null && !MinimapAffiliation.IsFriendlyTo(transform, killerTeam != null ? killerTeam.TeamId : -1))
                    killer.RewardElimination();
            }
            RefreshDamageVisuals();
        }

        private void OnHealthChanged(int oldHealth, int newHealth) => RefreshDamageVisuals();

        [Mirror.Server]
        public void ResetForMatch()
        {
            currentHealth = maxHealth;
            nextShot = 0f;
            RefreshDamageVisuals();
        }

        private void RefreshDamageVisuals()
        {
            bool alive = !IsDestroyed;
            if (structure != null) structure.SetActive(alive);
            foreach (var renderer in towerRenderers)
                if (renderer != null && !(renderer is ParticleSystemRenderer)) renderer.enabled = alive;
            foreach (var collider in towerColliders)
                if (collider != null) collider.enabled = alive;
            foreach (var light in towerLights)
                if (light != null) light.enabled = alive;
            if (damageSmoke == null) return;
            float fraction = (float)currentHealth / maxHealth;
            var emission = damageSmoke.emission;
            emission.rateOverTime = fraction <= 0.25f ? heavySmokeRate : lightSmokeRate;
            if (alive && fraction <= 0.5f)
            {
                if (!damageSmoke.isPlaying) damageSmoke.Play();
            }
            else damageSmoke.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        [Mirror.ServerCallback]
        private void Update()
        {
            if (IsDestroyed || (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished) ||
                Time.time < nextShot || projectilePrefab == null) return;
            nextShot = Time.time + fireInterval;
            int count;
            while (true)
            {
                count = Physics.OverlapSphereNonAlloc(transform.position, range, candidates, ~0, QueryTriggerInteraction.Ignore);
                if (count < candidates.Length) break;
                System.Array.Resize(ref candidates, candidates.Length * 2);
            }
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
            Vector3 direction = aim;
            var bolt = Instantiate(projectilePrefab, transform.position + direction * spawnOffset, Quaternion.LookRotation(direction));
            bolt.Initialize(target, affiliation != null ? affiliation.TeamId : -1);
            Mirror.NetworkServer.Spawn(bolt.gameObject);
        }
    }
}
