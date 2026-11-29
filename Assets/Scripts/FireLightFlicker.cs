using UnityEngine;

[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public sealed class FireLightFlicker : MonoBehaviour
{
    [SerializeField, Range(0f, 0.5f)] private float _variation = 0.18f;
    [SerializeField, Min(1f)] private float _updatesPerSecond = 15f;
    [SerializeField, Min(0.1f)] private float _speed = 7f;
    private Light _light;
    private float _baseIntensity;
    private float _phase;
    private float _nextUpdate;

    private void Awake()
    {
        _light = GetComponent<Light>();
        _baseIntensity = _light.intensity;
        _phase = Random.value * 1000f;
    }

    private void OnEnable()
    {
        _nextUpdate = Time.time + Random.value / _updatesPerSecond;
    }

    private void Update()
    {
        if (Time.time < _nextUpdate) return;
        _nextUpdate = Time.time + 1f / _updatesPerSecond;
        float noise = Mathf.Clamp01(Mathf.PerlinNoise(_phase, Time.time * _speed));
        _light.intensity = _baseIntensity * (1f + (noise * 2f - 1f) * _variation);
    }

    private void OnDisable()
    {
        if (_light != null) _light.intensity = _baseIntensity;
    }
}
