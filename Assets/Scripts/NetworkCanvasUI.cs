using System;
using UnityEngine;
using UnityEngine.UI;
using Mirror;

namespace Conflictuss.Networking
{
    /// <summary>
    /// uGUI-based Network Manager HUD that integrates with Unity 6's New Input System.
    /// Uses native UI Buttons and InputSystemUIInputModule for reliable mouse/pointer clicks in Game View.
    /// </summary>
    public class NetworkCanvasUI : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private NetworkManager manager;
        [SerializeField] private GameObject offlinePanel;
        [SerializeField] private GameObject onlinePanel;

        [Header("Offline Controls")]
        [SerializeField] private Button hostButton;
        [SerializeField] private Button clientButton;
        [SerializeField] private Button serverButton;
        [SerializeField] private InputField addressInput;

        [Header("Online Controls")]
        [SerializeField] private Text statusText;
        [SerializeField] private Button stopButton;

        private void Awake()
        {
            if (manager == null)
            {
                manager = NetworkManager.singleton != null 
                    ? NetworkManager.singleton 
                    : FindAnyObjectByType<NetworkManager>();
            }

            if (hostButton != null) hostButton.onClick.AddListener(OnHostClicked);
            if (clientButton != null) clientButton.onClick.AddListener(OnClientClicked);
            if (serverButton != null) serverButton.onClick.AddListener(OnServerClicked);
            if (stopButton != null) stopButton.onClick.AddListener(OnStopClicked);
            if (addressInput != null && manager != null)
            {
                addressInput.text = manager.networkAddress;
                addressInput.onValueChanged.AddListener(val => manager.networkAddress = val);
            }
        }

        private void Update()
        {
            if (manager == null)
            {
                manager = NetworkManager.singleton;
                if (manager == null) return;
            }

            bool isActive = NetworkServer.active || NetworkClient.active;

            if (offlinePanel != null) offlinePanel.SetActive(!isActive);
            if (onlinePanel != null) onlinePanel.SetActive(isActive);

            if (isActive && statusText != null)
            {
                if (NetworkServer.active && NetworkClient.active)
                {
                    statusText.text = $"<b>Host Active</b>\nConnections: {NetworkServer.connections.Count}\nLocal Ball: {(NetworkClient.localPlayer != null ? "Spawned" : "Spawning...")}";
                }
                else if (NetworkServer.active)
                {
                    statusText.text = $"<b>Server Active</b>\nConnections: {NetworkServer.connections.Count}";
                }
                else if (NetworkClient.isConnected)
                {
                    statusText.text = $"<b>Client Connected</b>\nto {manager.networkAddress}\nLocal Ball: {(NetworkClient.localPlayer != null ? "Spawned" : "Spawning...")}";
                }
                else if (NetworkClient.active)
                {
                    statusText.text = $"Connecting to {manager.networkAddress}...";
                }
            }
        }

        private void OnHostClicked()
        {
            Debug.Log("[NetworkCanvasUI] Host button clicked!");
            if (manager != null) manager.StartHost();
        }

        private void OnClientClicked()
        {
            Debug.Log("[NetworkCanvasUI] Client button clicked!");
            if (manager != null) manager.StartClient();
        }

        private void OnServerClicked()
        {
            Debug.Log("[NetworkCanvasUI] Server button clicked!");
            if (manager != null) manager.StartServer();
        }

        private void OnStopClicked()
        {
            Debug.Log("[NetworkCanvasUI] Stop button clicked!");
            if (manager == null) return;

            if (NetworkServer.active && NetworkClient.isConnected)
            {
                manager.StopHost();
            }
            else if (NetworkClient.isConnected)
            {
                manager.StopClient();
            }
            else if (NetworkServer.active)
            {
                manager.StopServer();
            }
        }
    }
}
