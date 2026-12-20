using System.Collections;
using UnityEngine;
using UnityEngine.AI;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Server-side wave spawner (a plain scene object, not networked). Spawns two melee, two ranged and one
    /// lightbearer per lane for every living team at match start and then every wave interval.
    /// </summary>
    public sealed class CreepWaveSpawner : MonoBehaviour
    {
        private enum Lane { Left, Middle, Right }

        [Header("Scene references")]
        [SerializeField] private Transform fortCentre;
        [Tooltip("Ancient of team 1, 2, 3, 4 in that order.")]
        [SerializeField] private Transform[] ancients = new Transform[4];

        [Header("Creep prefabs (registered with the NetworkManager)")]
        [SerializeField] private GameObject meleePrefab;
        [SerializeField] private GameObject rangedPrefab;
        [SerializeField] private GameObject lightbearerPrefab;

        [Header("Timing")]
        [SerializeField, Min(5f)] private float waveInterval = 120f;
        [SerializeField, Min(0f)] private float spawnStagger = 0.6f;

        // Teams in the order the walkway layouts are rotated around the fort (red -> purple -> blue -> green).
        private static readonly int[] Cycle = { 3, 2, 1, 4 };
        // Fort-side walkway checkpoints of the red-to-purple lane, relative to the fort centre.
        private static readonly Vector2 FortXZ = new Vector2(0.5f, 99.9f);
        private static readonly Vector2[] RedToPurple =
        {
            new Vector2(-105f, 48f), new Vector2(-94f, 63.5f), new Vector2(-83f, 75f), new Vector2(-83f, 100f),
            new Vector2(-83f, 125f), new Vector2(-94f, 136.5f), new Vector2(-105f, 152f)
        };

        private float nextWaveTime;
        private bool running;
        private bool wasMatchFinished;

        private void Update()
        {
            if (!Mirror.NetworkServer.active)
            {
                running = false;
                wasMatchFinished = false;
                return;
            }

            var state = TeamMatchState.Instance;
            bool finished = state != null && state.IsMatchFinished;
            if (finished)
            {
                running = false;
                wasMatchFinished = true;
                return;
            }
            if (!running || wasMatchFinished)
            {
                running = true;
                wasMatchFinished = false;
                nextWaveTime = Time.time;
            }
            if (Time.time < nextWaveTime) return;
            nextWaveTime = Time.time + waveInterval;
            StartCoroutine(SpawnWave());
        }

        private IEnumerator SpawnWave()
        {
            for (int slot = 0; slot < 5; slot++)
            {
                for (int team = 1; team <= 4; team++)
                    foreach (Lane lane in new[] { Lane.Left, Lane.Middle, Lane.Right })
                        SpawnCreep(team, lane, slot);
                if (spawnStagger > 0f) yield return new WaitForSeconds(spawnStagger);
                if (!Mirror.NetworkServer.active || (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished))
                    yield break;
            }
        }

        // Slots 0-1 melee, 2-3 ranged, 4 lightbearer.
        private void SpawnCreep(int team, Lane lane, int slot)
        {
            var state = TeamMatchState.Instance;
            int enemy = EnemyTeam(team, lane);
            if (state != null && (state.IsTeamEliminated(team) || state.IsTeamEliminated(enemy))) return;
            Transform ancient = ancients[team - 1];
            Transform enemyAncient = ancients[enemy - 1];
            GameObject prefab = slot < 2 ? meleePrefab : slot < 4 ? rangedPrefab : lightbearerPrefab;
            if (prefab == null || ancient == null || enemyAncient == null || fortCentre == null) return;

            Vector3 start = ToNavMesh(ancient.position, 25f);
            Vector3 offset = new Vector3((slot - 2) * 1.2f, 0f, ((int)lane - 1) * 1.2f);
            Vector3 spawnPosition = ToNavMesh(start + offset, 2f);
            Vector3[] route = BuildRoute(team, lane);
            Quaternion facing = Quaternion.LookRotation(Flat(route[0] - spawnPosition, Vector3.forward));

            GameObject creep = Instantiate(prefab, spawnPosition, facing);
            creep.GetComponent<CreepController>().Configure(team, enemy, route, ToNavMesh(enemyAncient.position, 25f));
            Mirror.NetworkServer.Spawn(creep);
        }

        private static int EnemyTeam(int team, Lane lane)
        {
            int index = System.Array.IndexOf(Cycle, team);
            int offset = lane == Lane.Left ? 1 : lane == Lane.Right ? 3 : 2;
            return Cycle[(index + offset) % 4];
        }

        private Vector3[] BuildRoute(int team, Lane lane)
        {
            Vector3 centre = fortCentre.position;
            int index = System.Array.IndexOf(Cycle, team);
            if (lane == Lane.Middle)
            {
                Vector3 toBase = ancients[team - 1].position - centre;
                var diagonal = new Vector3(Mathf.Sign(toBase.x), 0f, Mathf.Sign(toBase.z)).normalized;
                return new[]
                {
                    ToNavMesh(centre + diagonal * 60f + Vector3.up * 4.55f, 4f),
                    ToNavMesh(centre + diagonal * 28f + Vector3.up * 9.75f, 4f),
                    ToNavMesh(centre - diagonal * 28f + Vector3.up * 9.75f, 4f),
                    ToNavMesh(centre - diagonal * 60f + Vector3.up * 4.55f, 4f)
                };
            }

            // Left lane runs along the walkway towards the next base in the cycle, right lane towards the previous one.
            int pair = lane == Lane.Left ? index : (index + 3) % 4;
            Quaternion turn = Quaternion.AngleAxis(90f * pair, Vector3.up);
            var points = new Vector3[RedToPurple.Length];
            for (int i = 0; i < points.Length; i++)
            {
                Vector2 relative = RedToPurple[i] - FortXZ;
                Vector3 world = centre + turn * new Vector3(relative.x, 0f, relative.y);
                world.y = 0f;
                points[lane == Lane.Left ? i : points.Length - 1 - i] = ToNavMesh(world, 4f);
            }
            return points;
        }

        private static Vector3 ToNavMesh(Vector3 position, float radius)
        {
            return NavMesh.SamplePosition(position, out NavMeshHit hit, radius, NavMesh.AllAreas) ? hit.position : position;
        }

        private static Vector3 Flat(Vector3 vector, Vector3 fallback)
        {
            vector.y = 0f;
            return vector.sqrMagnitude > 0.001f ? vector : fallback;
        }
    }
}
