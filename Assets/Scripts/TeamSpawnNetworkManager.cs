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
        public int AssignedPlayerCount => assignedSlots.Count;

        public override void OnStartServer()
        {
            assignedSlots.Clear();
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
            assignedSlots.Remove(conn.connectionId);
            base.OnServerDisconnect(conn);
        }

        public override void OnStopServer()
        {
            assignedSlots.Clear();
            base.OnStopServer();
        }
    }
}
