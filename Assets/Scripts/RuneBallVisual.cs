using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class RuneBallVisual : MonoBehaviour
    {
        [SerializeField] private MeshRenderer[] runeRenderers;
        [SerializeField] private Light[] runeLights;
        [SerializeField] private MeshRenderer haloRenderer;
        [SerializeField] private float emissionIntensity = 3f;
        private MaterialPropertyBlock block;

        private void Awake()
        {
            block = new MaterialPropertyBlock();
        }

        public void SetColor(Color color)
        {
            if (block == null) block = new MaterialPropertyBlock();
            foreach (var renderer in runeRenderers)
            {
                if (renderer == null) continue;
                renderer.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                block.SetColor("_EmissionColor", color * emissionIntensity);
                renderer.SetPropertyBlock(block);
            }
            if (haloRenderer != null)
            {
                haloRenderer.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                haloRenderer.SetPropertyBlock(block);
            }
            foreach (var light in runeLights)
                if (light != null) light.color = color;
        }
    }
}
