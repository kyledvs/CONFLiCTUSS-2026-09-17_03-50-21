using UnityEngine;
using UnityEngine.AI;

namespace Conflictuss.Networking
{
    public enum CreepRole { Melee, Ranged, Lightbearer }

    /// <summary>
    /// Server-authoritative lane creep. The server walks the lane waypoints with a NavMeshAgent, stops to fight
    /// hostile units in range and then resumes marching. Clients only receive the synced transform and team tint.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent), typeof(MinimapAffiliation), typeof(ArcaneTargetHealth))]
    public sealed class CreepController : Mirror.NetworkBehaviour
    {
        public static readonly System.Collections.Generic.List<CreepController> Active = new System.Collections.Generic.List<CreepController>();

        [SerializeField] private CreepRole role = CreepRole.Melee;
        [SerializeField, Min(0)] private int damage = 5;
        [SerializeField, Min(0.1f)] private float attackRange = 1.8f;
        [SerializeField, Min(0.1f)] private float attackInterval = 1.2f;
        [SerializeField, Min(1f)] private float aggroRange = 9f;
        [SerializeField, Min(0.1f)] private float waypointTolerance = 2.5f;
        [SerializeField] private Renderer[] tintRenderers;
        [SerializeField] private Transform bobbingVisual;
        [SerializeField] private Light teamLight;

        private static readonly Color[] TeamColours =
        {
            Color.white,
            new Color(0.15f, 0.45f, 1f),
            new Color(0.65f, 0.2f, 1f),
            new Color(1f, 0.15f, 0.12f),
            new Color(0.2f, 1f, 0.3f)
        };

        private static readonly Collider[] Candidates = new Collider[48];
        private NavMeshAgent agent;
        private MinimapAffiliation affiliation;
        private Vector3[] waypoints;
        private Vector3 finalTarget;
        private int waypointIndex;
        private int targetTeam;
        private Transform target;
        private Collider targetCollider;
        private float nextAttackTime;
        private float nextScanTime;
        private float bobOffset;
        private Vector3 bobBasePosition;

        public CreepRole Role => role;

        private void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            affiliation = GetComponent<MinimapAffiliation>();
            bobOffset = Random.value * 6.28f;
            if (bobbingVisual != null) bobBasePosition = bobbingVisual.localPosition;
        }

        private void OnEnable() => Active.Add(this);
        private void OnDisable() => Active.Remove(this);

        /// <summary>Server only. Call before NetworkServer.Spawn so the team is synced with the spawn message.</summary>
        public void Configure(int team, int enemyTeam, Vector3[] lanePoints, Vector3 enemyAncientPoint)
        {
            affiliation.SetTeam(team);
            targetTeam = enemyTeam;
            waypoints = lanePoints;
            finalTarget = enemyAncientPoint;
            waypointIndex = 0;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            agent.enabled = true;
            if (waypoints != null && agent.isOnNavMesh) agent.SetDestination(CurrentGoal());
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            if (!isServer) agent.enabled = false;
            ApplyTeamLook();
        }

        private void ApplyTeamLook()
        {
            int team = affiliation.TeamId;
            Color colour = TeamColours[Mathf.Clamp(team, 0, TeamColours.Length - 1)];
            if (tintRenderers != null)
            {
                var block = new MaterialPropertyBlock();
                block.SetColor("_BaseColor", colour);
                block.SetColor("_Color", colour);
                block.SetColor("_EmissionColor", colour * 1.5f);
                foreach (var tinted in tintRenderers)
                    if (tinted != null) tinted.SetPropertyBlock(block);
            }
            if (teamLight != null) teamLight.color = colour;
        }

        private void Update()
        {
            if (bobbingVisual != null)
                bobbingVisual.localPosition = bobBasePosition + Vector3.up * (Mathf.Sin(Time.time * 2f + bobOffset) * 0.12f);
            if (!isServer) return;
            ServerTick();
        }

        [Mirror.Server]
        private void ServerTick()
        {
            if (TeamMatchState.Instance != null &&
                (TeamMatchState.Instance.IsMatchFinished || TeamMatchState.Instance.IsTeamEliminated(targetTeam)))
            {
                Mirror.NetworkServer.Destroy(gameObject);
                return;
            }
            if (!agent.isOnNavMesh || waypoints == null) return;

            if (role != CreepRole.Lightbearer)
            {
                if (target != null && (targetCollider == null || !IsValidTarget(target))) target = null;
                if (Time.time >= nextScanTime)
                {
                    nextScanTime = Time.time + 0.25f;
                    target = FindTarget();
                }
            }

            if (target != null) Fight();
            else March();
        }

        private void March()
        {
            agent.isStopped = false;
            Vector3 goal = CurrentGoal();
            if (waypointIndex < waypoints.Length && FlatDistance(transform.position, goal) <= waypointTolerance)
            {
                waypointIndex++;
                goal = CurrentGoal();
            }
            if ((agent.destination - goal).sqrMagnitude > 0.25f) agent.SetDestination(goal);
        }

        private Vector3 CurrentGoal() => waypointIndex < waypoints.Length ? waypoints[waypointIndex] : finalTarget;

        private void Fight()
        {
            Vector3 aim = targetCollider.bounds.ClosestPoint(transform.position);
            float distance = FlatDistance(transform.position, aim);
            Vector3 toward = aim - transform.position;
            toward.y = 0f;
            if (toward.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(toward), 540f * Time.deltaTime);

            if (distance > attackRange)
            {
                agent.isStopped = false;
                agent.SetDestination(aim);
                return;
            }
            agent.isStopped = true;
            if (Time.time < nextAttackTime) return;
            nextAttackTime = Time.time + attackInterval;
            DealDamage(target, toward.normalized);
        }

        private void DealDamage(Transform victim, Vector3 direction)
        {
            uint attacker = netId;
            var player = victim.GetComponentInParent<NetworkBallController>();
            if (player != null) { player.TakeDamage(damage, direction, 0f, attacker); return; }
            var npc = victim.GetComponentInParent<ArcaneTargetHealth>();
            if (npc != null) { npc.TakeDamage(damage); return; }
            var tower = victim.GetComponentInParent<ArcaneTower>();
            if (tower == null) tower = victim.GetComponentInParent<TowerHitbox>()?.Tower;
            if (tower != null) tower.TakeDamage(damage, attacker);
        }

        private Transform FindTarget()
        {
            Transform found = ScanForTarget(out Collider foundCollider);
            targetCollider = foundCollider;
            return found;
        }

        private Transform ScanForTarget(out Collider bestCollider)
        {
            int team = affiliation.TeamId;
            int count = Physics.OverlapSphereNonAlloc(transform.position, aggroRange, Candidates, ~0, QueryTriggerInteraction.Ignore);
            Transform best = null;
            bestCollider = null;
            float bestScore = float.MaxValue;
            for (int i = 0; i < count; i++)
            {
                Transform candidate = ResolveTarget(Candidates[i]);
                if (candidate == null || MinimapAffiliation.IsFriendlyTo(candidate, team)) continue;
                float score = FlatDistance(transform.position, Candidates[i].bounds.ClosestPoint(transform.position));
                // Other creeps are preferred over players and structures, like in Dota.
                if (candidate.GetComponentInParent<CreepController>() == null) score += aggroRange;
                if (score < bestScore) { bestScore = score; best = candidate; bestCollider = Candidates[i]; }
            }
            return best;
        }

        private static Transform ResolveTarget(Collider collider)
        {
            if (collider == null) return null;
            var player = collider.GetComponentInParent<NetworkBallController>();
            if (player != null) return player.CurrentHealth > 0 ? player.transform : null;
            var npc = collider.GetComponentInParent<ArcaneTargetHealth>();
            if (npc != null) return npc.CurrentHealth > 0 ? npc.transform : null;
            var tower = collider.GetComponentInParent<ArcaneTower>();
            if (tower == null) tower = collider.GetComponentInParent<TowerHitbox>()?.Tower;
            return tower != null && !tower.IsDestroyed ? tower.transform : null;
        }

        private bool IsValidTarget(Transform candidate)
        {
            if (candidate == null) return false;
            if (FlatDistance(transform.position, candidate.position) > aggroRange * 2f) return false;
            var player = candidate.GetComponentInParent<NetworkBallController>();
            if (player != null) return player.CurrentHealth > 0;
            var npc = candidate.GetComponentInParent<ArcaneTargetHealth>();
            if (npc != null) return npc.CurrentHealth > 0;
            var tower = candidate.GetComponentInParent<ArcaneTower>();
            return tower != null && !tower.IsDestroyed;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = 0f;
            b.y = 0f;
            return Vector3.Distance(a, b);
        }
    }
}
