using UnityEngine;
using Mirror;

namespace Conflictuss.Networking
{
    [RequireComponent(typeof(NetworkIdentity))]
    public sealed class TeamMatchState : NetworkBehaviour
    {
        public static TeamMatchState Instance { get; private set; }

        [SyncVar] private int eliminatedTeamsMask;
        [SyncVar] private int winningTeamId;
        [SyncVar] private bool victoryOverlayDismissed;
        private int localTeamId = -1;

        public int WinningTeamId => winningTeamId;
        public bool IsMatchFinished => winningTeamId != 0;
        public bool HasVisibleVictory => winningTeamId != 0 && !victoryOverlayDismissed;

        public int EliminatedTeamCount
        {
            get
            {
                int count = 0;
                for (int teamId = 1; teamId <= TeamSpawnNetworkManager.TeamCount; teamId++)
                    if (IsTeamEliminated(teamId)) count++;
                return count;
            }
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogError("Multiple TeamMatchState objects exist in the scene.", this);
                return;
            }
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            eliminatedTeamsMask = 0;
            winningTeamId = 0;
            victoryOverlayDismissed = false;
        }

        public bool IsTeamEliminated(int teamId)
        {
            return teamId >= 1 && teamId <= TeamSpawnNetworkManager.TeamCount &&
                (eliminatedTeamsMask & (1 << (teamId - 1))) != 0;
        }

        [Server]
        public bool RecordTeamElimination(int teamId)
        {
            if (IsMatchFinished || teamId < 1 || teamId > TeamSpawnNetworkManager.TeamCount || IsTeamEliminated(teamId)) return false;
            eliminatedTeamsMask |= 1 << (teamId - 1);
            RpcOnTeamEliminated(teamId);
            return true;
        }

        [Server]
        public void DeclareWinner(int teamId)
        {
            if (winningTeamId != 0 || IsTeamEliminated(teamId)) return;
            winningTeamId = teamId;
            victoryOverlayDismissed = false;
            RpcShowWinner(teamId);
        }

        [Server]
        public void DismissVictoryOverlay()
        {
            if (!HasVisibleVictory) return;
            victoryOverlayDismissed = true;
            RpcHideMatchStatus();
        }

        [Server]
        public void ResetForMatch()
        {
            eliminatedTeamsMask = 0;
            winningTeamId = 0;
            victoryOverlayDismissed = false;
            RpcResetMatch();
        }

        public void HandleLocalPlayerSpawned(NetworkBallController player)
        {
            var affiliation = player.GetComponent<MinimapAffiliation>();
            localTeamId = affiliation != null ? affiliation.TeamId : -1;
            if (IsTeamEliminated(localTeamId)) ShowLocalElimination();
            if (HasVisibleVictory && NetworkCanvasUI.Instance != null)
                NetworkCanvasUI.Instance.ShowMatchWinner(GetTeamName(winningTeamId));
        }

        [ClientRpc]
        private void RpcOnTeamEliminated(int teamId)
        {
            if (localTeamId == teamId) ShowLocalElimination();
        }

        [ClientRpc]
        private void RpcShowWinner(int teamId)
        {
            if (NetworkCanvasUI.Instance != null)
                NetworkCanvasUI.Instance.ShowMatchWinner(GetTeamName(teamId));
        }

        [ClientRpc]
        private void RpcHideMatchStatus()
        {
            if (NetworkCanvasUI.Instance != null) NetworkCanvasUI.Instance.HideMatchStatus();
        }

        [ClientRpc]
        private void RpcResetMatch()
        {
            localTeamId = -1;
            if (NetworkCanvasUI.Instance != null) NetworkCanvasUI.Instance.ResetMatchStatus();
        }

        private void ShowLocalElimination()
        {
            if (SmoothCameraFollow.Instance != null) SmoothCameraFollow.Instance.SetSpectatorOverview();
            if (NetworkCanvasUI.Instance != null) NetworkCanvasUI.Instance.ShowTeamEliminated();
        }

        public static string GetTeamName(int teamId)
        {
            foreach (BaseTeam team in FindObjectsByType<BaseTeam>(FindObjectsInactive.Include))
                if (team.TeamId == teamId) return team.Team.ToString();
            return "Team " + teamId;
        }
    }
}
