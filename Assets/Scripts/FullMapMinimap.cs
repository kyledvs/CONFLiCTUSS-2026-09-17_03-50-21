using System.Collections.Generic;
using UnityEngine;

namespace Conflictuss.Networking
{
    public sealed class FullMapMinimap : MonoBehaviour
    {
        [Header("Scene References")]
        [SerializeField] private GameObject displayRoot;
        [SerializeField] private UnityEngine.UI.RawImage mapImage;
        [SerializeField] private RectTransform markerRoot;
        [SerializeField] private Camera mapCamera;

        [Header("Display")]
        [SerializeField] private int textureResolution = 512;
        [SerializeField] private float rosterRefreshInterval = 0.25f;
        [SerializeField] private float playerDotSize = 11f;
        [SerializeField] private float unitDotSize = 5f;
        [SerializeField] private Color localPlayerColor = new Color(0.15f, 1f, 0f, 1f);
        [SerializeField] private Color friendlyPlayerColor = new Color(0.25f, 1f, 0.15f, 1f);
        [SerializeField] private Color friendlyUnitColor = new Color(0.55f, 0.85f, 0.55f, 1f);
        [SerializeField] private Color enemyPlayerColor = new Color(1f, 0.03f, 0.03f, 1f);
        [SerializeField] private Color enemyUnitColor = new Color(1f, 0.55f, 0.55f, 1f);

        private sealed class Marker
        {
            public Mirror.NetworkIdentity Identity;
            public NetworkBallController Player;
            public ArcaneTargetHealth Unit;
            public ArcaneTower Tower;
            public MinimapAffiliation Affiliation;
            public UnityEngine.UI.Image Image;
        }

        private readonly Dictionary<uint, Marker> markers = new Dictionary<uint, Marker>();
        private readonly List<uint> removedIds = new List<uint>();
        private RenderTexture mapTexture;
        private Texture2D dotTexture;
        private Sprite dotSprite;
        private float nextRosterRefresh;
        private bool visible;

        public int MarkerCount => markers.Count;
        public bool IsVisible => visible;

        private void Awake()
        {
            mapTexture = new RenderTexture(textureResolution, textureResolution, 16, RenderTextureFormat.ARGB32);
            mapTexture.name = "FullMapMinimapTexture";
            mapTexture.Create();
            mapCamera.targetTexture = mapTexture;
            mapImage.texture = mapTexture;
            mapCamera.enabled = false;
            displayRoot.SetActive(false);

            const int diameter = 32;
            dotTexture = new Texture2D(diameter, diameter, TextureFormat.RGBA32, false);
            dotTexture.name = "MinimapDot";
            dotTexture.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < diameter; y++)
                for (int x = 0; x < diameter; x++)
                {
                    float distance = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * diameter * 0.5f);
                    dotTexture.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(diameter * 0.5f - distance)));
                }
            dotTexture.Apply();
            dotSprite = Sprite.Create(dotTexture, new Rect(0, 0, diameter, diameter), Vector2.one * 0.5f);
        }

        private void LateUpdate()
        {
            var localIdentity = Mirror.NetworkClient.localPlayer;
            bool shouldShow = Mirror.NetworkClient.active && localIdentity != null;
            if (shouldShow != visible)
            {
                visible = shouldShow;
                displayRoot.SetActive(visible);
                mapCamera.enabled = visible;
                nextRosterRefresh = 0f;
            }
            if (!visible) return;

            if (Time.unscaledTime >= nextRosterRefresh)
            {
                RefreshRoster();
                nextRosterRefresh = Time.unscaledTime + rosterRefreshInterval;
            }

            markers.TryGetValue(localIdentity.netId, out var localMarker);
            int localTeam = localMarker != null && localMarker.Affiliation != null ? localMarker.Affiliation.TeamId : -1;
            // Draw units first, other players next, and the local player last.
            foreach (var marker in markers.Values)
                UpdateMarker(marker, localIdentity, localTeam);
            foreach (var marker in markers.Values)
                if (marker.Player != null) marker.Image.transform.SetAsLastSibling();
            if (localMarker != null) localMarker.Image.transform.SetAsLastSibling();
        }

        private void RefreshRoster()
        {
            foreach (var pair in Mirror.NetworkClient.spawned)
            {
                if (pair.Value == null || markers.ContainsKey(pair.Key)) continue;
                var player = pair.Value.GetComponent<NetworkBallController>();
                var unit = pair.Value.GetComponent<ArcaneTargetHealth>();
                var affiliation = pair.Value.GetComponent<MinimapAffiliation>();
                if (player == null && unit == null && affiliation == null) continue;

                var dot = new GameObject(player != null ? "PlayerDot" : "UnitDot", typeof(RectTransform), typeof(UnityEngine.UI.Image));
                var rect = (RectTransform)dot.transform;
                rect.SetParent(markerRoot, false);
                rect.anchorMin = rect.anchorMax = Vector2.zero;
                rect.pivot = Vector2.one * 0.5f;
                rect.sizeDelta = Vector2.one * (player != null ? playerDotSize : unitDotSize);
                var image = dot.GetComponent<UnityEngine.UI.Image>();
                image.sprite = dotSprite;
                image.raycastTarget = false;
                markers.Add(pair.Key, new Marker { Identity = pair.Value, Player = player, Unit = unit, Tower = pair.Value.GetComponent<ArcaneTower>(), Affiliation = affiliation, Image = image });
            }

            removedIds.Clear();
            foreach (var pair in markers)
                if (pair.Value.Identity == null || !Mirror.NetworkClient.spawned.ContainsKey(pair.Key)) removedIds.Add(pair.Key);
            foreach (uint id in removedIds)
            {
                Destroy(markers[id].Image.gameObject);
                markers.Remove(id);
            }
        }

        private void UpdateMarker(Marker marker, Mirror.NetworkIdentity localIdentity, int localTeam)
        {
            if (marker.Identity == null) { marker.Image.enabled = false; return; }
            Vector3 viewport = mapCamera.WorldToViewportPoint(marker.Identity.transform.position);
            bool alive = (marker.Player == null || marker.Player.CurrentHealth > 0) && (marker.Unit == null || marker.Unit.CurrentHealth > 0) && (marker.Tower == null || !marker.Tower.IsDestroyed);
            marker.Image.enabled = alive && marker.Identity.gameObject.activeInHierarchy && viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f && viewport.y >= 0f && viewport.y <= 1f;
            if (!marker.Image.enabled) return;

            bool isLocal = marker.Identity == localIdentity;
            bool friendly = marker.Affiliation != null &&
                ((localTeam >= 0 && marker.Affiliation.TeamId == localTeam) ||
                 (marker.Player == null && marker.Affiliation.TeamId < 0 && marker.Affiliation.FriendlyUnit));
            marker.Image.color = isLocal ? localPlayerColor : marker.Player != null ?
                (friendly ? friendlyPlayerColor : enemyPlayerColor) : (friendly ? friendlyUnitColor : enemyUnitColor);
            var size = markerRoot.rect.size;
            var rect = marker.Image.rectTransform;
            float radius = rect.sizeDelta.x * 0.5f;
            rect.anchoredPosition = new Vector2(Mathf.Clamp(viewport.x * size.x, radius, size.x - radius), Mathf.Clamp(viewport.y * size.y, radius, size.y - radius));
        }

        private void OnDestroy()
        {
            if (mapCamera != null) mapCamera.targetTexture = null;
            if (mapTexture != null) { mapTexture.Release(); Destroy(mapTexture); }
            if (dotSprite != null) Destroy(dotSprite);
            if (dotTexture != null) Destroy(dotTexture);
        }
    }
}
