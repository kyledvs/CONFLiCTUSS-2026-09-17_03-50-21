using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class ArcaneTargetHealth : Mirror.NetworkBehaviour
    {
        [SerializeField] private int maxHealth = 10;
        [SerializeField, Min(0)] private int armour = 2;
        [SerializeField] private bool eliminatesTeamOnDeath;
        [Mirror.SyncVar] private int currentHealth = 10;
        public int MaxHealth => maxHealth;
        public int Armour => armour;
        public int CurrentHealth => currentHealth;
        private void Awake() { currentHealth = maxHealth; }
        public override void OnStartServer()
        {
            base.OnStartServer();
            currentHealth = maxHealth;

            var owner = GetComponentInParent<BaseTeam>();
            var affiliation = GetComponent<MinimapAffiliation>();
            if (owner != null && affiliation != null) affiliation.SetTeam(owner.TeamId);
        }
        [Mirror.Server]
        public void TakeDamage(int damage)
        {
            if (currentHealth <= 0) return;
            currentHealth = Mathf.Max(0, currentHealth - Mathf.Max(0, damage - Mathf.Max(0, armour)));
            if (currentHealth != 0) return;

            if (eliminatesTeamOnDeath)
            {
                var owner = GetComponentInParent<BaseTeam>();
                var matchManager = Mirror.NetworkManager.singleton as TeamSpawnNetworkManager;
                if (owner != null && matchManager != null && matchManager.EliminateTeam(owner.TeamId))
                {
                    return;
                }
            }

            Mirror.NetworkServer.Destroy(gameObject);
        }
    }
}
