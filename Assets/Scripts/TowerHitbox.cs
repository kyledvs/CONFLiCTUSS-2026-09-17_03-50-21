using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class TowerHitbox : MonoBehaviour
    {
        [SerializeField] private ArcaneTower tower;
        public ArcaneTower Tower => tower;
    }
}
