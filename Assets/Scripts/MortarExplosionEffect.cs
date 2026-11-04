using UnityEngine;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Local cosmetic explosion VFX for the mortar blast.
    /// Features a flash light, particle burst, expanding shockwave, and automatic cleanup.
    /// </summary>
    public class MortarExplosionEffect : MonoBehaviour
    {
        [Header("Explosion Tuning")]
        [SerializeField] private float lifetime = 2.2f;
        [SerializeField] private float lightFlashDuration = 0.35f;
        [SerializeField] private float maxLightIntensity = 15f;

        [Header("Components")]
        [SerializeField] private Light flashLight;
        [SerializeField] private ParticleSystem explosionParticles;

        private float elapsed = 0f;

        private void Awake()
        {
            if (flashLight == null)
            {
                flashLight = GetComponentInChildren<Light>();
            }
            if (explosionParticles == null)
            {
                explosionParticles = GetComponentInChildren<ParticleSystem>();
            }
        }

        private void Start()
        {
            if (flashLight != null)
            {
                flashLight.intensity = maxLightIntensity;
            }

            if (explosionParticles != null)
            {
                explosionParticles.Play();
            }

            Destroy(gameObject, lifetime);
        }

        private void Update()
        {
            elapsed += Time.deltaTime;

            if (flashLight != null && elapsed < lightFlashDuration)
            {
                float t = elapsed / lightFlashDuration;
                flashLight.intensity = Mathf.Lerp(maxLightIntensity, 0f, t);
            }
            else if (flashLight != null && flashLight.enabled)
            {
                flashLight.enabled = false;
            }
        }
    }
}
