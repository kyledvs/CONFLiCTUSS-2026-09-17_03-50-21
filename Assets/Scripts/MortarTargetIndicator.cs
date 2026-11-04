using UnityEngine;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Displays a visual ground reticle / strike area ring where the mortar will land.
    /// Pulses during the 3-second channel phase and marks the blast zone until detonation.
    /// </summary>
    public class MortarTargetIndicator : MonoBehaviour
    {
        [Header("Ring Dimensions")]
        [SerializeField] private float radius = 6.0f;
        [SerializeField] private int segmentCount = 48;
        [SerializeField] private float groundYOffset = 0.08f;

        [Header("Visual References")]
        [SerializeField] private LineRenderer outerRing;
        [SerializeField] private LineRenderer innerReticle;
        [SerializeField] private Light blastWarningLight;

        [Header("Colors")]
        [SerializeField] private Color warningColor = new Color(1f, 0.45f, 0.1f, 0.85f);
        [SerializeField] private Color criticalColor = new Color(1f, 0.15f, 0.15f, 1f);

        private float totalDuration = 5.0f;
        private float channelDuration = 3.0f;
        private float elapsedTime = 0f;
        private bool isTracking = false;

        public void Setup(Vector3 groundPos, float blastRadius, float channelTime, float flightTime)
        {
            transform.position = groundPos + Vector3.up * groundYOffset;
            radius = blastRadius;
            channelDuration = channelTime;
            totalDuration = channelTime + flightTime + 0.2f;
            elapsedTime = 0f;
            isTracking = true;

            BuildRings();
        }

        private void Awake()
        {
            if (outerRing == null)
            {
                outerRing = GetComponent<LineRenderer>();
            }
            if (outerRing == null)
            {
                outerRing = gameObject.AddComponent<LineRenderer>();
            }
        }

        private void BuildRings()
        {
            if (outerRing != null)
            {
                outerRing.useWorldSpace = false;
                outerRing.loop = true;
                outerRing.positionCount = segmentCount;
                outerRing.startWidth = 0.14f;
                outerRing.endWidth = 0.14f;

                Vector3[] points = new Vector3[segmentCount];
                float angleStep = 360f / segmentCount;
                for (int i = 0; i < segmentCount; i++)
                {
                    float rad = i * angleStep * Mathf.Deg2Rad;
                    points[i] = new Vector3(Mathf.Sin(rad) * radius, 0f, Mathf.Cos(rad) * radius);
                }
                outerRing.SetPositions(points);
            }

            // Create inner contracting countdown ring if not already created
            if (innerReticle == null)
            {
                GameObject innerObj = new GameObject("InnerCountdownRing");
                innerObj.transform.SetParent(transform, false);
                innerObj.transform.localPosition = Vector3.zero;
                innerReticle = innerObj.AddComponent<LineRenderer>();
                innerReticle.material = outerRing != null ? outerRing.material : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                innerReticle.useWorldSpace = false;
                innerReticle.loop = true;
                innerReticle.positionCount = segmentCount;
                innerReticle.startWidth = 0.08f;
                innerReticle.endWidth = 0.08f;
            }

            if (blastWarningLight == null)
            {
                GameObject lightObj = new GameObject("WarningLight");
                lightObj.transform.SetParent(transform, false);
                lightObj.transform.localPosition = Vector3.up * 0.4f;
                blastWarningLight = lightObj.AddComponent<Light>();
                blastWarningLight.type = LightType.Point;
                blastWarningLight.range = radius * 1.5f;
                blastWarningLight.intensity = 2f;
                blastWarningLight.color = warningColor;
            }
        }

        private void Update()
        {
            if (!isTracking) return;

            elapsedTime += Time.deltaTime;

            // Ratio of channel progress (0 to 1 during first 3 seconds)
            float channelRatio = Mathf.Clamp01(elapsedTime / channelDuration);

            // Shift color from warning orange to critical red
            Color currentColor = Color.Lerp(warningColor, criticalColor, channelRatio);

            if (outerRing != null)
            {
                outerRing.startColor = currentColor;
                outerRing.endColor = currentColor;
            }

            // Inner ring expands/contracts as visual countdown indicator
            if (innerReticle != null)
            {
                innerReticle.startColor = currentColor;
                innerReticle.endColor = currentColor;

                // Inner circle contracts from outer radius to center during channel
                float innerR = Mathf.Lerp(radius, 0.2f, channelRatio);
                float angleStep = 360f / segmentCount;
                for (int i = 0; i < segmentCount; i++)
                {
                    float rad = i * angleStep * Mathf.Deg2Rad;
                    innerReticle.SetPosition(i, new Vector3(Mathf.Sin(rad) * innerR, 0f, Mathf.Cos(rad) * innerR));
                }
            }

            if (blastWarningLight != null)
            {
                float pulse = 1.5f + Mathf.PingPong(elapsedTime * (1f + channelRatio * 5f), 1.5f);
                blastWarningLight.intensity = pulse;
                blastWarningLight.color = currentColor;
            }

            if (elapsedTime >= totalDuration)
            {
                Destroy(gameObject);
            }
        }

        public void Dismiss()
        {
            isTracking = false;
            Destroy(gameObject);
        }
    }
}
