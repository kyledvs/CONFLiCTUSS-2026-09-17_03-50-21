using UnityEngine;

namespace Conflictuss.Networking
{
    public enum CornerTeam
    {
        TopRight = 1,
        TopLeft = 2,
        BottomLeft = 3,
        BottomRight = 4
    }

    /// <summary>Synchronized team ownership shared by combat and minimap markers.</summary>
    public sealed class MinimapAffiliation : Mirror.NetworkBehaviour
{
        [Header("Minimap Team")]
        [Tooltip("Matching non-negative teams are friendly. -1 means hostile to other players (free-for-all). Set on the server before spawning.")]
        [SerializeField, Mirror.SyncVar] private int teamId = -1;
        [Tooltip("For non-player units without a team, show as friendly to everyone.")]
        [SerializeField, Mirror.SyncVar] private bool friendlyUnit;

        public int TeamId => teamId;
        public bool FriendlyUnit => friendlyUnit;

        public static bool IsFriendlyTo(Transform target, int sourceTeam)
        {
            if (target == null) return false;
            var affiliation = target.GetComponentInParent<MinimapAffiliation>();
            if (affiliation != null &&
                ((sourceTeam >= 0 && affiliation.TeamId == sourceTeam) ||
                 (affiliation.TeamId < 0 && affiliation.FriendlyUnit)))
                return true;
            var owner = target.GetComponentInParent<BaseTeam>();
            return sourceTeam >= 0 && owner != null && owner.TeamId == sourceTeam;
        }

        [Mirror.Server]
public void SetTeam(int team, bool friendlyWithoutTeam = false)
        {
            teamId = team;
            friendlyUnit = friendlyWithoutTeam;
        }
    }
}
