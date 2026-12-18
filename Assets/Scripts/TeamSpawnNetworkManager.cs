using System.Collections.Generic;
using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class TeamSpawnNetworkManager : Mirror.NetworkManager
    {
        public const int TeamCount = 4;
        public const int PlayersPerTeam = 4;
        public const int PlayerLimit = TeamCount * PlayersPerTeam;

        [Header("Team Spawns")]
        [Tooltip("Team 1 slots 1-4, then Team 2, Team 3 and Team 4.")]
        [SerializeField] private Transform[] teamSpawns = new Transform[PlayerLimit];

        private readonly Dictionary<int, int> assignedSlots = new Dictionary<int, int>();
        private readonly HashSet<Mirror.NetworkIdentity> destroyedSceneObjects = new HashSet<Mirror.NetworkIdentity>();
        public int AssignedPlayerCount => assignedSlots.Count;

        public override void OnStartServer()
        {
            assignedSlots.Clear();
            destroyedSceneObjects.Clear();
            maxConnections = PlayerLimit;
            base.OnStartServer();
        }

        public Transform GetPlayerStartPosition(Mirror.NetworkConnectionToClient connection)
        {
            return connection != null && assignedSlots.TryGetValue(connection.connectionId, out int index)
                ? teamSpawns[index] : null;
        }

        public override void OnServerAddPlayer(Mirror.NetworkConnectionToClient conn)
        {
            if (conn.identity != null || assignedSlots.ContainsKey(conn.connectionId)) return;
            TeamMatchState matchState = TeamMatchState.Instance;
            if (matchState != null && matchState.IsMatchFinished)
            {
                if (!conn.isReady)
                {
                    Debug.LogWarning("Cannot join the match lobby before the connection is ready.", this);
                    return;
                }
                conn.Send(new Mirror.ObjectSpawnStartedMessage());
                Mirror.NetworkServer.RebuildObservers(matchState.netIdentity, true);
                conn.Send(new Mirror.ObjectSpawnFinishedMessage());
                return;
            }
            if (teamSpawns == null || teamSpawns.Length != PlayerLimit || playerPrefab == null)
            {
                Debug.LogError("Team spawn configuration requires a player prefab and sixteen spawn points.", this);
                conn.Disconnect();
                return;
            }
            foreach (Transform point in teamSpawns)
            {
                if (point != null) continue;
                Debug.LogError("A team spawn point is missing.", this);
                conn.Disconnect();
                return;
            }

            int bestTeam = -1;
            int lowestCount = PlayersPerTeam;
            for (int team = 0; team < TeamCount; team++)
            {
                if (matchState != null && matchState.IsTeamEliminated(team + 1)) continue;
                int count = 0;
                foreach (int slot in assignedSlots.Values)
                    if (slot / PlayersPerTeam == team) count++;
                if (count < lowestCount) { lowestCount = count; bestTeam = team; }
            }
            if (bestTeam < 0) { conn.Disconnect(); return; }

            int index = bestTeam * PlayersPerTeam;
            while (assignedSlots.ContainsValue(index)) index++;
            assignedSlots.Add(conn.connectionId, index);
            SpawnAssignedPlayer(conn, index);
        }

        private void SpawnAssignedPlayer(Mirror.NetworkConnectionToClient conn, int index)
        {
            Transform spawn = teamSpawns[index];
            GameObject player = Instantiate(playerPrefab, spawn.position, spawn.rotation);
            player.name = $"{playerPrefab.name} [Team={index / PlayersPerTeam + 1}, Slot={index % PlayersPerTeam + 1}, connId={conn.connectionId}]";
            var affiliation = player.GetComponent<MinimapAffiliation>();
            if (affiliation != null) affiliation.SetTeam(index / PlayersPerTeam + 1);
            if (!Mirror.NetworkServer.AddPlayerForConnection(conn, player))
            {
                assignedSlots.Remove(conn.connectionId);
                Destroy(player);
            }
        }

        public override void OnServerDisconnect(Mirror.NetworkConnectionToClient conn)
        {
            assignedSlots.Remove(conn.connectionId);
            base.OnServerDisconnect(conn);
        }

        [Mirror.Server]
        public void TrackDestroyedSceneObject(Mirror.NetworkIdentity identity)
        {
            if (identity != null && identity.sceneId != 0) destroyedSceneObjects.Add(identity);
        }

        public bool EliminateTeam(int teamId)
        {
            if (!Mirror.NetworkServer.active)
            {
                Debug.LogWarning("A team can only be eliminated on the server.", this);
                return false;
            }
            TeamMatchState matchState = TeamMatchState.Instance;
            if (matchState == null)
            {
                Debug.LogError("Cannot eliminate a team because TeamMatchState is missing.", this);
                return false;
            }
            if (!matchState.RecordTeamElimination(teamId)) return matchState.IsTeamEliminated(teamId);

            var teamObjects = new List<Mirror.NetworkIdentity>();
            foreach (Mirror.NetworkIdentity identity in Mirror.NetworkServer.spawned.Values)
            {
                if (identity == null) continue;
                var affiliation = identity.GetComponent<MinimapAffiliation>();
                if (affiliation != null && affiliation.TeamId == teamId) teamObjects.Add(identity);
            }

            foreach (Mirror.NetworkIdentity identity in teamObjects)
            {
                if (identity == null) continue;
                var player = identity.GetComponent<NetworkBallController>();
                var connection = identity.connectionToClient;
                if (player != null && connection != null)
                    Mirror.NetworkServer.RemovePlayerForConnection(connection, Mirror.RemovePlayerOptions.Destroy);
                else
                {
                    TrackDestroyedSceneObject(identity);
                    Mirror.NetworkServer.Destroy(identity.gameObject);
                }
            }

            if (TeamCount - matchState.EliminatedTeamCount == 1)
            {
                for (int team = 1; team <= TeamCount; team++)
                {
                    if (!matchState.IsTeamEliminated(team))
                    {
                        matchState.DeclareWinner(team);
                        break;
                    }
                }
            }
            return true;
        }

        [Mirror.Server]
        public void StartRematch()
        {
            TeamMatchState matchState = TeamMatchState.Instance;
            if (matchState == null || !matchState.IsMatchFinished)
            {
                Debug.LogWarning("A rematch can only start after a match has finished.", this);
                return;
            }
            if (teamSpawns == null || teamSpawns.Length != PlayerLimit || playerPrefab == null)
            {
                Debug.LogError("Cannot start a rematch without the player prefab and sixteen spawn points.", this);
                return;
            }
            foreach (Transform point in teamSpawns)
            {
                if (point == null)
                {
                    Debug.LogError("Cannot start a rematch with a missing spawn point.", this);
                    return;
                }
            }
            foreach (var identity in destroyedSceneObjects)
            {
                if (identity == null || (identity.transform.parent != null && !identity.transform.parent.gameObject.activeInHierarchy))
                {
                    Debug.LogError("Cannot restore a destroyed scene object for the rematch.", this);
                    return;
                }
            }

            var connections = new List<Mirror.NetworkConnectionToClient>(Mirror.NetworkServer.connections.Values);
            connections.Sort((a, b) => a.connectionId.CompareTo(b.connectionId));
            foreach (var connection in connections)
            {
                if (connection.identity != null)
                    Mirror.NetworkServer.RemovePlayerForConnection(connection, Mirror.RemovePlayerOptions.Destroy);
            }
            var remaining = new List<Mirror.NetworkIdentity>(Mirror.NetworkServer.spawned.Values);
            foreach (var identity in remaining)
            {
                if (identity == null) continue;
                if (identity.GetComponent<NetworkBullet>() != null || identity.GetComponent<ArcaneProjectile>() != null)
                    Mirror.NetworkServer.Destroy(identity.gameObject);
                else
                {
                    var tower = identity.GetComponent<ArcaneTower>();
                    if (tower != null) tower.ResetForMatch();
                    var target = identity.GetComponent<ArcaneTargetHealth>();
                    if (target != null) target.ResetForMatch();
                }
            }

            foreach (var identity in destroyedSceneObjects)
            {
                identity.gameObject.SetActive(true);
                Mirror.NetworkServer.Spawn(identity.gameObject);
            }
            destroyedSceneObjects.Clear();
            matchState.ResetForMatch();
            foreach (var connection in connections)
            {
                if (connection.isAuthenticated && connection.isReady &&
                    assignedSlots.TryGetValue(connection.connectionId, out int slot))
                    SpawnAssignedPlayer(connection, slot);
            }
            foreach (var connection in connections)
            {
                if (connection.isAuthenticated && connection.isReady && connection.identity == null)
                    OnServerAddPlayer(connection);
            }
        }

        public override void OnStopServer()
        {
            assignedSlots.Clear();
            destroyedSceneObjects.Clear();
            base.OnStopServer();
        }
    }
}
