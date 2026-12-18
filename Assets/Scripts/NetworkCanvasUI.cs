using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Networking;
using Mirror;
using Mirror.Discovery;

namespace Conflictuss.Networking
{
    public enum ActiveNetworkScope
    {
        None,
        LocalHost,
        RemoteHost,
        LocalDedicatedServer,
        RemoteDedicatedServer,
        Client
    }

    /// <summary>
    /// uGUI-based Network Manager HUD supporting:
    /// 1. Local Host / Machine (Loopback 127.0.0.1)
    /// 2. Local Network (LAN) hosting with automatic server discovery (NetworkDiscovery)
    /// 3. Over-the-Internet (WAN) hosting with Public IP detection and bottom-left HUD display
    /// 4. Dedicated Server hosting (Local LAN vs Remote WAN)
    /// 5. Discovered server browser with 1-click connect and instant localhost join.
    /// </summary>
    public class NetworkCanvasUI : MonoBehaviour
    {
        public static NetworkCanvasUI Instance { get; private set; }

        [Header("Core References")]
        [SerializeField] private NetworkManager manager;
        [SerializeField] private NetworkDiscovery networkDiscovery;
        [SerializeField] private GameObject offlinePanel;
        [SerializeField] private GameObject onlinePanel;

        [Header("Mode Tabs")]
        [SerializeField] private Button tabLocalButton;
        [SerializeField] private Button tabRemoteButton;
        [SerializeField] private GameObject localPanel;
        [SerializeField] private GameObject remotePanel;
        [SerializeField] private Image tabLocalHighlight;
        [SerializeField] private Image tabRemoteHighlight;
        [SerializeField] private Text tabLocalLabel;
        [SerializeField] private Text tabRemoteLabel;

        [Header("Local / LAN Controls")]
        [SerializeField] private Button hostLocalButton;
        [SerializeField] private Button dedicatedLocalButton;
        [SerializeField] private Button quickLocalhostButton;
        [SerializeField] private Button refreshLocalListButton;
        [SerializeField] private RectTransform serverListContent;
        [SerializeField] private GameObject serverListItemTemplate;
        [SerializeField] private Text noServersText;

        [Header("Internet / Remote Controls")]
        [SerializeField] private Button hostRemoteButton;
        [SerializeField] private Button dedicatedRemoteButton;
        [SerializeField] private InputField remoteAddressInput;
        [SerializeField] private Button joinRemoteButton;

        [Header("Common Controls")]
        [SerializeField] private Button quitButton;

        [Header("Online HUD (Bottom-Left)")]
        [SerializeField] private Text hudStatusText;
        [SerializeField] private Button hudCopyAddressButton;
        [SerializeField] private Text hudCopyButtonText;
        [SerializeField] private Button hudStopButton;

        // Runtime State
        private ActiveNetworkScope currentScope = ActiveNetworkScope.None;
        private string detectedLocalIp = "127.0.0.1";
        private string detectedPublicIp = "Detecting public IP...";
        private bool isFetchingPublicIp = false;
        private Coroutine publicIpCoroutine;
        private Coroutine copyFeedbackCoroutine;
        private GameObject matchStatusPanel;
        private Text matchStatusText;
        private Button rematchButton;
        private int displayedWinningTeam;

        public bool IsEliminatedSpectator { get; private set; }

        private class DiscoveredServerEntry
        {
            public ServerResponse response;
            public float lastSeenTime;
            public GameObject uiItem;
        }

        private readonly Dictionary<long, DiscoveredServerEntry> discoveredServers = new Dictionary<long, DiscoveredServerEntry>();
        private float lastPruneTime = 0f;

        private void Awake()
        {
            Instance = this;

            if (manager == null)
            {
                manager = NetworkManager.singleton != null 
                    ? NetworkManager.singleton 
                    : FindAnyObjectByType<NetworkManager>();
            }

            if (networkDiscovery == null && manager != null)
            {
                networkDiscovery = manager.GetComponent<NetworkDiscovery>();
                if (networkDiscovery == null)
                {
                    networkDiscovery = FindAnyObjectByType<NetworkDiscovery>();
                }
            }

            // Bind Discovery event
            if (networkDiscovery != null)
            {
                networkDiscovery.OnServerFound.AddListener(OnServerDiscovered);
            }

            // Tab Buttons
            if (tabLocalButton != null) tabLocalButton.onClick.AddListener(SelectLocalTab);
            if (tabRemoteButton != null) tabRemoteButton.onClick.AddListener(SelectRemoteTab);

            // Local Controls
            if (hostLocalButton != null) hostLocalButton.onClick.AddListener(OnHostLocalClicked);
            if (dedicatedLocalButton != null) dedicatedLocalButton.onClick.AddListener(OnDedicatedLocalClicked);
            if (quickLocalhostButton != null) quickLocalhostButton.onClick.AddListener(OnQuickLocalhostClicked);
            if (refreshLocalListButton != null) refreshLocalListButton.onClick.AddListener(OnRefreshLocalListClicked);

            // Remote Controls
            if (hostRemoteButton != null) hostRemoteButton.onClick.AddListener(OnHostRemoteClicked);
            if (dedicatedRemoteButton != null) dedicatedRemoteButton.onClick.AddListener(OnDedicatedRemoteClicked);
            if (joinRemoteButton != null) joinRemoteButton.onClick.AddListener(OnJoinRemoteClicked);

            // Common Controls
            if (quitButton != null) quitButton.onClick.AddListener(OnQuitClicked);
            if (hudStopButton != null) hudStopButton.onClick.AddListener(OnStopClicked);
            if (hudCopyAddressButton != null) hudCopyAddressButton.onClick.AddListener(OnCopyAddressClicked);

            // Setup template
            if (serverListItemTemplate != null)
            {
                serverListItemTemplate.SetActive(false);
            }

            // Initialize Address Input
            if (remoteAddressInput != null && manager != null)
            {
                if (string.IsNullOrEmpty(manager.networkAddress) || manager.networkAddress == "localhost")
                {
                    remoteAddressInput.text = "localhost";
                }
                else
                {
                    remoteAddressInput.text = manager.networkAddress;
                }

                remoteAddressInput.onValueChanged.AddListener(val =>
                {
                    manager.networkAddress = string.IsNullOrWhiteSpace(val) ? "localhost" : val.Trim();
                });
            }

            // Detect Local LAN IP
            detectedLocalIp = ResolveLocalLanIp();

            // Default to Local Tab
            SelectLocalTab();
        }

        private void OnDestroy()
        {
            if (networkDiscovery != null)
            {
                networkDiscovery.OnServerFound.RemoveListener(OnServerDiscovered);
            }
        }

        #region Tab Switching

        public void SelectLocalTab()
        {
            if (localPanel != null) localPanel.SetActive(true);
            if (remotePanel != null) remotePanel.SetActive(false);

            UpdateTabVisuals(isLocal: true);

            // Start discovery for LAN browser
            if (!NetworkServer.active && !NetworkClient.active)
            {
                StartLanDiscovery();
            }
        }

        public void SelectRemoteTab()
        {
            if (localPanel != null) localPanel.SetActive(false);
            if (remotePanel != null) remotePanel.SetActive(true);

            UpdateTabVisuals(isLocal: false);

            // Stop LAN discovery scan while on remote tab
            if (!NetworkServer.active && !NetworkClient.active && networkDiscovery != null)
            {
                networkDiscovery.StopDiscovery();
            }
        }

        private void UpdateTabVisuals(bool isLocal)
        {
            Color activeBg = new Color(0.11f, 0.23f, 0.36f, 1f);
            Color inactiveBg = new Color(0.05f, 0.07f, 0.11f, 0.85f);
            Color activeText = new Color(0.35f, 0.85f, 0.98f, 1f);
            Color inactiveText = new Color(0.45f, 0.55f, 0.70f, 1f);

            if (tabLocalHighlight != null) tabLocalHighlight.color = isLocal ? activeBg : inactiveBg;
            if (tabRemoteHighlight != null) tabRemoteHighlight.color = !isLocal ? activeBg : inactiveBg;

            if (tabLocalLabel != null) tabLocalLabel.color = isLocal ? activeText : inactiveText;
            if (tabRemoteLabel != null) tabRemoteLabel.color = !isLocal ? activeText : inactiveText;
        }

        #endregion

        #region Discovery Management

        private void StartLanDiscovery()
        {
            if (networkDiscovery == null) return;

            ClearDiscoveredServers();

            try
            {
                networkDiscovery.StartDiscovery();
                if (noServersText != null)
                {
                    noServersText.text = "Searching LAN for local matches...";
                    noServersText.gameObject.SetActive(true);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NetworkCanvasUI] Could not start LAN discovery: {ex.Message}");
            }
        }

        private void ClearDiscoveredServers()
        {
            foreach (var kvp in discoveredServers)
            {
                if (kvp.Value.uiItem != null && kvp.Value.uiItem != serverListItemTemplate)
                {
                    Destroy(kvp.Value.uiItem);
                }
            }
            discoveredServers.Clear();

            if (noServersText != null)
            {
                noServersText.text = "Searching LAN for local matches...";
                noServersText.gameObject.SetActive(true);
            }
        }

        public void OnServerDiscovered(ServerResponse info)
        {
            // Ignore own local advertise if we are hosting
            if (NetworkServer.active) return;

            if (discoveredServers.TryGetValue(info.serverId, out var entry))
            {
                entry.lastSeenTime = Time.time;
                entry.response = info;
            }
            else
            {
                entry = new DiscoveredServerEntry
                {
                    response = info,
                    lastSeenTime = Time.time,
                    uiItem = CreateServerListItem(info)
                };
                discoveredServers[info.serverId] = entry;
            }

            if (noServersText != null)
            {
                noServersText.gameObject.SetActive(discoveredServers.Count == 0);
            }
        }

        private GameObject CreateServerListItem(ServerResponse info)
        {
            if (serverListItemTemplate == null || serverListContent == null) return null;

            GameObject item = Instantiate(serverListItemTemplate, serverListContent);
            item.SetActive(true);

            string hostDisplay = info.EndPoint != null ? info.EndPoint.Address.ToString() : "Local Match";
            int port = info.uri != null ? info.uri.Port : GetTransportPort();

            Text label = item.GetComponentInChildren<Text>();
            if (label != null)
            {
                label.text = $"<b>{hostDisplay}</b>  <color=#50e3c2>:{port}</color>";
            }

            Button joinBtn = item.GetComponentInChildren<Button>();
            if (joinBtn != null)
            {
                joinBtn.onClick.AddListener(() => ConnectToDiscoveredServer(info));
            }

            return item;
        }

        private void ConnectToDiscoveredServer(ServerResponse info)
        {
            Debug.Log($"[NetworkCanvasUI] Connecting to discovered server {info.EndPoint} | URI: {info.uri}");

            if (networkDiscovery != null)
            {
                networkDiscovery.StopDiscovery();
            }

            currentScope = ActiveNetworkScope.Client;

            if (info.uri != null)
            {
                manager.StartClient(info.uri);
            }
            else if (info.EndPoint != null)
            {
                manager.networkAddress = info.EndPoint.Address.ToString();
                manager.StartClient();
            }
        }

        private void PruneStaleServers()
        {
            if (Time.time - lastPruneTime < 2.0f) return;
            lastPruneTime = Time.time;

            List<long> toRemove = null;
            foreach (var kvp in discoveredServers)
            {
                if (Time.time - kvp.Value.lastSeenTime > 8.0f)
                {
                    if (toRemove == null) toRemove = new List<long>();
                    toRemove.Add(kvp.Key);
                }
            }

            if (toRemove != null)
            {
                foreach (var id in toRemove)
                {
                    if (discoveredServers.TryGetValue(id, out var entry))
                    {
                        if (entry.uiItem != null && entry.uiItem != serverListItemTemplate)
                        {
                            Destroy(entry.uiItem);
                        }
                        discoveredServers.Remove(id);
                    }
                }

                if (noServersText != null)
                {
                    noServersText.gameObject.SetActive(discoveredServers.Count == 0);
                }
            }
        }

        #endregion

        #region Button Action Handlers

        public void OnHostLocalClicked()
        {
            Debug.Log("[NetworkCanvasUI] Starting Local Host (LAN)...");
            currentScope = ActiveNetworkScope.LocalHost;

            if (networkDiscovery != null) networkDiscovery.StopDiscovery();

            if (manager != null) manager.StartHost();

            if (networkDiscovery != null)
            {
                networkDiscovery.AdvertiseServer();
            }
        }

        public void OnDedicatedLocalClicked()
        {
            Debug.Log("[NetworkCanvasUI] Starting Local Dedicated Server...");
            currentScope = ActiveNetworkScope.LocalDedicatedServer;

            if (networkDiscovery != null) networkDiscovery.StopDiscovery();

            if (manager != null) manager.StartServer();

            if (networkDiscovery != null)
            {
                networkDiscovery.AdvertiseServer();
            }
        }

        public void OnQuickLocalhostClicked()
        {
            Debug.Log("[NetworkCanvasUI] Quick Joining Localhost (127.0.0.1)...");
            currentScope = ActiveNetworkScope.Client;

            if (networkDiscovery != null) networkDiscovery.StopDiscovery();

            if (manager != null)
            {
                manager.networkAddress = "127.0.0.1";
                manager.StartClient();
            }
        }

        public void OnRefreshLocalListClicked()
        {
            Debug.Log("[NetworkCanvasUI] Refreshing LAN server discovery scan...");
            StartLanDiscovery();
        }

        public void OnHostRemoteClicked()
        {
            Debug.Log("[NetworkCanvasUI] Starting Remote Host (Internet)...");
            currentScope = ActiveNetworkScope.RemoteHost;

            if (networkDiscovery != null) networkDiscovery.StopDiscovery();

            if (manager != null) manager.StartHost();

            // Advertise on LAN as well so same-network players can still join easily
            if (networkDiscovery != null) networkDiscovery.AdvertiseServer();

            // Fetch public IP for HUD display
            TriggerPublicIpFetch();
        }

        public void OnDedicatedRemoteClicked()
        {
            Debug.Log("[NetworkCanvasUI] Starting Remote Dedicated Server...");
            currentScope = ActiveNetworkScope.RemoteDedicatedServer;

            if (networkDiscovery != null) networkDiscovery.StopDiscovery();

            if (manager != null) manager.StartServer();

            if (networkDiscovery != null) networkDiscovery.AdvertiseServer();

            TriggerPublicIpFetch();
        }

        public void OnJoinRemoteClicked()
        {
            Debug.Log("[NetworkCanvasUI] Joining Remote Match...");
            currentScope = ActiveNetworkScope.Client;

            if (networkDiscovery != null) networkDiscovery.StopDiscovery();

            if (manager != null)
            {
                string target = remoteAddressInput != null ? remoteAddressInput.text.Trim() : "localhost";
                if (string.IsNullOrEmpty(target)) target = "localhost";
                manager.networkAddress = target;
                manager.StartClient();
            }
        }

        public void OnQuitClicked()
        {
            Debug.Log("[NetworkCanvasUI] Quit clicked!");
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        public void OnStopClicked()
        {
            Debug.Log("[NetworkCanvasUI] Stop / Disconnect clicked!");

            if (publicIpCoroutine != null)
            {
                StopCoroutine(publicIpCoroutine);
                publicIpCoroutine = null;
            }

            if (networkDiscovery != null)
            {
                networkDiscovery.StopDiscovery();
            }

            ClearDiscoveredServers();
            currentScope = ActiveNetworkScope.None;

            if (manager == null) return;

            if (NetworkServer.active && NetworkClient.isConnected)
            {
                if (IsEliminatedSpectator || (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished))
                    manager.StopClient();
                else manager.StopHost();
            }
            else if (NetworkClient.isConnected || NetworkClient.active)
            {
                manager.StopClient();
            }
            else if (NetworkServer.active)
            {
                manager.StopServer();
            }

            // Return to local discovery if Local Tab is selected
            if (localPanel != null && localPanel.activeSelf)
            {
                StartLanDiscovery();
            }
        }

        public void ShowTeamEliminated()
        {
            IsEliminatedSpectator = true;
            EnsureMatchStatusOverlay();
            rematchButton.gameObject.SetActive(false);
            matchStatusText.text = "YOUR TEAM HAS BEEN ELIMINATED\nSPECTATING THE REMAINING MATCH";
            matchStatusPanel.SetActive(true);
        }

        public void ShowMatchWinner(string teamName)
        {
            EnsureMatchStatusOverlay();
            matchStatusText.text = $"TEAM {teamName.ToUpperInvariant()} IS VICTORIOUS\nMATCH LOBBY" +
                (NetworkServer.active ? "" : "\nWAITING FOR HOST TO START REMATCH");
            rematchButton.gameObject.SetActive(NetworkServer.active);
            matchStatusPanel.SetActive(true);
        }

        public void HideMatchStatus()
        {
            if (matchStatusPanel != null) matchStatusPanel.SetActive(false);
        }

        public void ResetMatchStatus()
        {
            IsEliminatedSpectator = false;
            displayedWinningTeam = 0;
            if (rematchButton != null) rematchButton.gameObject.SetActive(false);
            HideMatchStatus();
        }

        private void OnStartRematchClicked()
        {
            if (NetworkServer.active && manager is TeamSpawnNetworkManager teamManager)
                teamManager.StartRematch();
            else
                Debug.LogWarning("[NetworkCanvasUI] Only the host can start a rematch.", this);
        }

        private void EnsureMatchStatusOverlay()
        {
            if (matchStatusPanel != null) return;

            matchStatusPanel = new GameObject("MatchStatusOverlay", typeof(RectTransform), typeof(Image));
            matchStatusPanel.transform.SetParent(transform, false);
            matchStatusPanel.transform.SetAsLastSibling();
            var panelRect = (RectTransform)matchStatusPanel.transform;
            panelRect.anchorMin = panelRect.anchorMax = new Vector2(0.5f, 0.5f);
            panelRect.anchoredPosition = Vector2.zero;
            panelRect.sizeDelta = new Vector2(920f, 250f);
            var background = matchStatusPanel.GetComponent<Image>();
            background.color = new Color(0.025f, 0.04f, 0.065f, 0.9f);
            background.raycastTarget = false;

            var textObject = new GameObject("Message", typeof(RectTransform), typeof(Text));
            textObject.transform.SetParent(matchStatusPanel.transform, false);
            var textRect = (RectTransform)textObject.transform;
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(28f, 70f);
            textRect.offsetMax = new Vector2(-28f, -18f);
            matchStatusText = textObject.GetComponent<Text>();
            if (hudStatusText != null) matchStatusText.font = hudStatusText.font;
            matchStatusText.fontSize = 34;
            matchStatusText.fontStyle = FontStyle.Bold;
            matchStatusText.alignment = TextAnchor.MiddleCenter;
            matchStatusText.horizontalOverflow = HorizontalWrapMode.Wrap;
            matchStatusText.verticalOverflow = VerticalWrapMode.Overflow;
            matchStatusText.color = Color.white;
            matchStatusText.raycastTarget = false;

            var buttonObject = new GameObject("StartRematch", typeof(RectTransform), typeof(Image), typeof(Button));
            buttonObject.transform.SetParent(matchStatusPanel.transform, false);
            var buttonRect = (RectTransform)buttonObject.transform;
            buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(0.5f, 0f);
            buttonRect.anchoredPosition = new Vector2(0f, 40f);
            buttonRect.sizeDelta = new Vector2(240f, 52f);
            var buttonImage = buttonObject.GetComponent<Image>();
            buttonImage.color = new Color(0.11f, 0.3f, 0.4f, 1f);
            rematchButton = buttonObject.GetComponent<Button>();
            rematchButton.targetGraphic = buttonImage;
            rematchButton.onClick.AddListener(OnStartRematchClicked);
            var buttonLabel = new GameObject("Label", typeof(RectTransform), typeof(Text));
            buttonLabel.transform.SetParent(buttonObject.transform, false);
            var labelRect = (RectTransform)buttonLabel.transform;
            labelRect.anchorMin = Vector2.zero;
            labelRect.anchorMax = Vector2.one;
            labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
            var label = buttonLabel.GetComponent<Text>();
            label.font = matchStatusText.font;
            label.fontSize = 22;
            label.alignment = TextAnchor.MiddleCenter;
            label.color = Color.white;
            label.text = "START REMATCH";
            label.raycastTarget = false;
            buttonObject.SetActive(false);
            matchStatusPanel.SetActive(false);
        }

        public void OnCopyAddressClicked()
        {
            ushort port = GetTransportPort();
            string copyTarget = "";

            if (currentScope == ActiveNetworkScope.RemoteHost || currentScope == ActiveNetworkScope.RemoteDedicatedServer)
            {
                copyTarget = !string.IsNullOrEmpty(detectedPublicIp) && !detectedPublicIp.Contains("Detecting")
                    ? $"{detectedPublicIp}:{port}"
                    : $"{detectedLocalIp}:{port}";
            }
            else if (currentScope == ActiveNetworkScope.LocalHost || currentScope == ActiveNetworkScope.LocalDedicatedServer)
            {
                copyTarget = $"{detectedLocalIp}:{port}";
            }
            else if (manager != null)
            {
                copyTarget = $"{manager.networkAddress}:{port}";
            }

            if (!string.IsNullOrEmpty(copyTarget))
            {
                GUIUtility.systemCopyBuffer = copyTarget;
                Debug.Log($"[NetworkCanvasUI] Copied address to clipboard: {copyTarget}");

                if (copyFeedbackCoroutine != null) StopCoroutine(copyFeedbackCoroutine);
                copyFeedbackCoroutine = StartCoroutine(CopyFeedbackCoroutine());
            }
        }

        private IEnumerator CopyFeedbackCoroutine()
        {
            if (hudCopyButtonText != null)
            {
                string original = hudCopyButtonText.text;
                hudCopyButtonText.text = "<color=#50e3c2>✓ Copied to Clipboard!</color>";
                yield return new WaitForSeconds(2.0f);
                hudCopyButtonText.text = original;
            }
        }

        #endregion

        #region Update & HUD Display

        private void Update()
        {
            if (manager == null)
            {
                manager = NetworkManager.singleton;
                if (manager == null) return;
            }

            if (!NetworkClient.active && (!NetworkServer.active || IsEliminatedSpectator)) ResetMatchStatus();

            bool isActive = NetworkServer.active || NetworkClient.active;

            if (offlinePanel != null) offlinePanel.SetActive(!isActive);
            if (onlinePanel != null) onlinePanel.SetActive(isActive);

            if (!isActive)
            {
                // Prune expired discovery entries while in offline menu
                if (localPanel != null && localPanel.activeSelf)
                {
                    PruneStaleServers();
                }
                return;
            }

            var matchState = TeamMatchState.Instance;
            if (matchState != null && matchState.HasVisibleVictory &&
                displayedWinningTeam != matchState.WinningTeamId)
            {
                displayedWinningTeam = matchState.WinningTeamId;
                ShowMatchWinner(TeamMatchState.GetTeamName(displayedWinningTeam));
            }
            else if (matchState != null && !matchState.IsMatchFinished && displayedWinningTeam != 0)
            {
                ResetMatchStatus();
            }

            // Update In-Game Bottom-Left HUD
            UpdateInGameHud();
        }

        private void UpdateInGameHud()
        {
            if (hudStatusText == null) return;

            ushort port = GetTransportPort();

            string healthDisplay = "";
            if (NetworkClient.localPlayer != null)
            {
                var ball = NetworkClient.localPlayer.GetComponent<NetworkBallController>();
                if (ball != null)
                {
                    healthDisplay = $"\n<b>Ball HP:</b> {ball.CurrentHealth} / {ball.MaxHealth}";
                }
            }

            // Configure HUD copy button visibility
            if (hudCopyAddressButton != null)
            {
                hudCopyAddressButton.gameObject.SetActive(NetworkServer.active || NetworkClient.isConnected);
            }

            if (NetworkServer.active && NetworkClient.active)
            {
                // Host Mode
                if (currentScope == ActiveNetworkScope.RemoteHost)
                {
                    hudStatusText.text = 
                        $"<b>MODE:</b> <color=#50e3c2>INTERNET HOST</color>\n" +
                        $"<b>Public IP:</b> <color=#ffdf5d>{detectedPublicIp}:{port}</color>\n" +
                        $"<b>LAN IP:</b> {detectedLocalIp}:{port}\n" +
                        $"<b>Players:</b> {NetworkServer.connections.Count}" +
                        healthDisplay;
                }
                else
                {
                    hudStatusText.text = 
                        $"<b>MODE:</b> <color=#50e3c2>LOCAL HOST (LAN)</color>\n" +
                        $"<b>LAN IP:</b> <color=#50e3c2>{detectedLocalIp}:{port}</color>\n" +
                        $"<b>Localhost:</b> 127.0.0.1:{port}\n" +
                        $"<b>Players:</b> {NetworkServer.connections.Count}" +
                        healthDisplay;
                }
            }
            else if (NetworkServer.active)
            {
                // Dedicated Server Mode
                if (currentScope == ActiveNetworkScope.RemoteDedicatedServer)
                {
                    hudStatusText.text = 
                        $"<b>MODE:</b> <color=#50e3c2>DEDICATED SERVER (INTERNET)</color>\n" +
                        $"<b>Public IP:</b> <color=#ffdf5d>{detectedPublicIp}:{port}</color>\n" +
                        $"<b>LAN IP:</b> {detectedLocalIp}:{port}\n" +
                        $"<b>Connections:</b> {NetworkServer.connections.Count}";
                }
                else
                {
                    hudStatusText.text = 
                        $"<b>MODE:</b> <color=#50e3c2>DEDICATED SERVER (LOCAL)</color>\n" +
                        $"<b>LAN IP:</b> <color=#50e3c2>{detectedLocalIp}:{port}</color>\n" +
                        $"<b>Localhost:</b> 127.0.0.1:{port}\n" +
                        $"<b>Connections:</b> {NetworkServer.connections.Count}";
                }
            }
            else if (NetworkClient.isConnected)
            {
                // Connected Client
                int pingMs = Mathf.RoundToInt((float)NetworkTime.rtt * 1000f);
                hudStatusText.text = 
                    $"<b>MODE:</b> <color=#50e3c2>CLIENT CONNECTED</color>\n" +
                    $"<b>Server:</b> {manager.networkAddress}:{port}\n" +
                    $"<b>Ping:</b> {pingMs} ms" +
                    healthDisplay;
            }
            else if (NetworkClient.active)
            {
                // Connecting Client
                hudStatusText.text = $"Connecting to {manager.networkAddress}:{port}...";
            }
        }

        #endregion

        #region Helpers & Network Info

        private ushort GetTransportPort()
        {
            if (Transport.active is kcp2k.KcpTransport kcp)
            {
                return kcp.Port;
            }
            return 7777;
        }

        private string ResolveLocalLanIp()
        {
            try
            {
                var ips = Dns.GetHostAddresses(Dns.GetHostName());
                foreach (var ip in ips)
                {
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(ip))
                    {
                        return ip.ToString();
                    }
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[NetworkCanvasUI] Could not resolve LAN IP: {ex.Message}");
            }
            return "127.0.0.1";
        }

        private void TriggerPublicIpFetch()
        {
            if (isFetchingPublicIp) return;
            if (publicIpCoroutine != null) StopCoroutine(publicIpCoroutine);
            publicIpCoroutine = StartCoroutine(FetchPublicIpCoroutine());
        }

        private IEnumerator FetchPublicIpCoroutine()
        {
            isFetchingPublicIp = true;
            detectedPublicIp = "Detecting public IP...";

            string[] ipServices = new string[]
            {
                "https://api.ipify.org",
                "https://icanhazip.com",
                "https://checkip.amazonaws.com"
            };

            foreach (var url in ipServices)
            {
                using (UnityWebRequest req = UnityWebRequest.Get(url))
                {
                    req.timeout = 4;
                    yield return req.SendWebRequest();

                    if (req.result == UnityWebRequest.Result.Success && !string.IsNullOrWhiteSpace(req.downloadHandler.text))
                    {
                        detectedPublicIp = req.downloadHandler.text.Trim();
                        isFetchingPublicIp = false;
                        yield break;
                    }
                }
            }

            detectedPublicIp = "(Public IP unavailable)";
            isFetchingPublicIp = false;
        }

        #endregion
    }
}

