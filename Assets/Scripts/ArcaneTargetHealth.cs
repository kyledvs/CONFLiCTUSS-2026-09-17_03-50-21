using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class ArcaneTargetHealth : Mirror.NetworkBehaviour
    {
        [SerializeField] private int maxHealth = 10;
        [Mirror.SyncVar] private int currentHealth = 10;
        public int CurrentHealth => currentHealth;
        public override void OnStartServer() { currentHealth = maxHealth; }
        [Mirror.Server]
        public void TakeDamage(int damage)
        {
            currentHealth = Mathf.Max(0, currentHealth - damage);
            if (currentHealth == 0) Mirror.NetworkServer.Destroy(gameObject);
        }
    }
}
