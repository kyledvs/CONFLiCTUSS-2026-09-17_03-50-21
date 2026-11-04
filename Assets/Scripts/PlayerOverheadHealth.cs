using UnityEngine;
using UnityEngine.UI;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Displays a billboarded overhead health bar and HP readout above the player ball.
    /// Uncouples from the ball's rolling physics rotation and faces the active camera.
    /// </summary>
    public class PlayerOverheadHealth : MonoBehaviour
    {
        [Header("Positioning")]
        [Tooltip("Height offset above the ball's world position.")]
        [SerializeField] private float heightOffset = 1.15f;

        [Header("UI References")]
        [SerializeField] private Image fillImage;
        [SerializeField] private Text hpText;

        [Header("Mortar Channeling UI")]
        [SerializeField] private GameObject channelContainer;
        [SerializeField] private Image channelFillImage;
        [SerializeField] private Text channelText;

        [Header("Bar Colors")]
        [SerializeField] private Color fullHealthColor = new Color(0.2f, 0.85f, 0.35f, 1f); // Vibrant green
        [SerializeField] private Color midHealthColor = new Color(0.95f, 0.75f, 0.15f, 1f); // Amber yellow
        [SerializeField] private Color lowHealthColor = new Color(0.9f, 0.25f, 0.25f, 1f);  // Bright red

        private NetworkBallController controller;
        private Transform parentTransform;

        private float channelDuration = 0f;
        private float channelElapsed = 0f;
        private bool isChanneling = false;

        private void Awake()
        {
            controller = GetComponentInParent<NetworkBallController>();
            if (transform.parent != null)
            {
                parentTransform = transform.parent;
            }
        }

        private void OnEnable()
        {
            if (controller == null)
            {
                controller = GetComponentInParent<NetworkBallController>();
            }

            if (controller != null)
            {
                controller.OnHealthChangedEvent += HandleHealthChanged;
                controller.OnMortarChannelChanged += HandleMortarChannelChanged;
                HandleHealthChanged(controller.CurrentHealth, controller.MaxHealth);
            }
        }

        private void Start()
        {
            if (controller != null)
            {
                HandleHealthChanged(controller.CurrentHealth, controller.MaxHealth);
            }
            EnsureChannelUiCreated();
        }

        private void OnDisable()
        {
            if (controller != null)
            {
                controller.OnHealthChangedEvent -= HandleHealthChanged;
                controller.OnMortarChannelChanged -= HandleMortarChannelChanged;
            }
        }

        private void HandleMortarChannelChanged(bool active, float duration)
        {
            isChanneling = active;
            channelDuration = duration;
            channelElapsed = 0f;

            EnsureChannelUiCreated();

            if (channelContainer != null)
            {
                channelContainer.SetActive(active);
            }

            if (channelFillImage != null)
            {
                channelFillImage.fillAmount = 0f;
            }
        }

        private void EnsureChannelUiCreated()
        {
            if (channelContainer != null) return;

            // Dynamically construct a sleek overhead channeling bar if not manually assigned in prefab
            Canvas canvas = GetComponentInChildren<Canvas>();
            Transform targetParent = canvas != null ? canvas.transform : transform;

            channelContainer = new GameObject("MortarChannelBar");
            channelContainer.transform.SetParent(targetParent, false);

            RectTransform rect = channelContainer.AddComponent<RectTransform>();
            rect.sizeDelta = new Vector2(140f, 16f);
            rect.anchoredPosition = new Vector2(0f, -22f);

            // Channel Bar Background
            Image bg = channelContainer.AddComponent<Image>();
            bg.color = new Color(0.12f, 0.12f, 0.15f, 0.9f);

            // Channel Bar Fill
            GameObject fillObj = new GameObject("Fill");
            fillObj.transform.SetParent(channelContainer.transform, false);
            RectTransform fillRect = fillObj.AddComponent<RectTransform>();
            fillRect.anchorMin = Vector2.zero;
            fillRect.anchorMax = Vector2.one;
            fillRect.sizeDelta = Vector2.zero;
            fillRect.offsetMin = new Vector2(2f, 2f);
            fillRect.offsetMax = new Vector2(-2f, -2f);

            channelFillImage = fillObj.AddComponent<Image>();
            channelFillImage.color = new Color(1f, 0.75f, 0.15f, 1f); // Golden amber
            channelFillImage.type = Image.Type.Filled;
            channelFillImage.fillMethod = Image.FillMethod.Horizontal;
            channelFillImage.fillOrigin = 0;
            channelFillImage.fillAmount = 0f;

            // Channel Label Text
            GameObject textObj = new GameObject("ChannelText");
            textObj.transform.SetParent(channelContainer.transform, false);
            RectTransform textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.sizeDelta = Vector2.zero;

            channelText = textObj.AddComponent<Text>();
            if (hpText != null && hpText.font != null)
            {
                channelText.font = hpText.font;
            }
            channelText.fontSize = 10;
            channelText.alignment = TextAnchor.MiddleCenter;
            channelText.color = Color.white;
            channelText.text = "CHARGING MORTAR...";

            channelContainer.SetActive(false);
        }

        public void HandleHealthChanged(int current, int max)
        {
            float ratio = max > 0 ? Mathf.Clamp01((float)current / max) : 0f;

            if (fillImage != null)
            {
                fillImage.fillAmount = ratio;
                if (ratio > 0.5f)
                {
                    fillImage.color = Color.Lerp(midHealthColor, fullHealthColor, (ratio - 0.5f) * 2f);
                }
                else
                {
                    fillImage.color = Color.Lerp(lowHealthColor, midHealthColor, ratio * 2f);
                }
            }

            if (hpText != null)
            {
                hpText.text = $"{current} HP";
            }
        }

        private void LateUpdate()
        {
            if (parentTransform != null)
            {
                // Uncouple from ball rolling physics, follow world position
                transform.position = parentTransform.position + Vector3.up * heightOffset;
            }

            // Animate Mortar channeling bar
            if (isChanneling)
            {
                channelElapsed += Time.deltaTime;
                float ratio = channelDuration > 0f ? Mathf.Clamp01(channelElapsed / channelDuration) : 1f;

                if (channelFillImage != null)
                {
                    channelFillImage.fillAmount = ratio;
                }

                if (channelText != null)
                {
                    float remaining = Mathf.Max(0f, channelDuration - channelElapsed);
                    channelText.text = $"CHARGING MORTAR ({remaining:F1}s)";
                }

                if (channelElapsed >= channelDuration)
                {
                    isChanneling = false;
                    if (channelContainer != null)
                    {
                        channelContainer.SetActive(false);
                    }
                }
            }

            // Billboard towards active main camera
            Camera cam = Camera.main;
            if (cam != null)
            {
                transform.rotation = cam.transform.rotation;
            }
        }
    }
}
