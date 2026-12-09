using System.Collections;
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
        private bool winnerCheckScheduled;
        public int AssignedPlayerCount => assignedSlots.Count;

        public override void OnStartServer()
        {
            assignedSlots.Clear();
            winnerCheckScheduled = false;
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
                conn.Disconnect();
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
            Transform spawn = teamSpawns[index];
            GameObject player = Instantiate(playerPrefab, spawn.position, spawn.rotation);
            player.name = $"{playerPrefab.name} [Team={bestTeam + 1}, Slot={index % PlayersPerTeam + 1}, connId={conn.connectionId}]";
            var affiliation = player.GetComponent<MinimapAffiliation>();
            if (affiliation != null) affiliation.SetTeam(bestTeam + 1);
            if (!Mirror.NetworkServer.AddPlayerForConnection(conn, player))
            {
                assignedSlots.Remove(conn.connectionId);
                Destroy(player);
            }
        }

        public override void OnServerDisconnect(Mirror.NetworkConnectionToClient conn)
        {
            bool hadAssignment = assignedSlots.TryGetValue(conn.connectionId, out int slot);
            assignedSlots.Remove(conn.connectionId);

            TeamMatchState matchState = TeamMatchState.Instance;
            int disconnectedTeam = hadAssignment ? slot / PlayersPerTeam + 1 : -1;
            if (matchState != null && matchState.HasVisibleVictory && disconnectedTeam == matchState.WinningTeamId)
            {
                bool winnerStillConnected = false;
                foreach (int assignedSlot in assignedSlots.Values)
                {
                    if (assignedSlot / PlayersPerTeam + 1 == disconnectedTeam)
                    {
                        winnerStillConnected = true;
                        break;
                    }
                }
                if (!winnerStillConnected) matchState.DismissVictoryOverlay();
            }

            base.OnServerDisconnect(conn);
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
                    Mirror.NetworkServer.Destroy(identity.gameObject);
            }

            if (!winnerCheckScheduled)
            {
                winnerCheckScheduled = true;
                StartCoroutine(CheckForWinnerAtFrameEnd());
            }
            return true;
        }

        private IEnumerator CheckForWinnerAtFrameEnd()
        {
            yield return null;
            winnerCheckScheduled = false;
            TeamMatchState matchState = TeamMatchState.Instance;
            if (!Mirror.NetworkServer.active || matchState == null || matchState.IsMatchFinished ||
                TeamCount - matchState.EliminatedTeamCount != 1) yield break;

            for (int team = 1; team <= TeamCount; team++)
            {
                if (!matchState.IsTeamEliminated(team))
                {
                    matchState.DeclareWinner(team);
                    yield break;
                }
            }
        }

        public override void OnStopServer()
        {
            assignedSlots.Clear();
            base.OnStopServer();
        }
    }
}
