using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class BaseTeam : MonoBehaviour
    {
        [SerializeField] private CornerTeam team = CornerTeam.TopRight;
        public CornerTeam Team => team;
        public int TeamId => (int)team;
    }
}
