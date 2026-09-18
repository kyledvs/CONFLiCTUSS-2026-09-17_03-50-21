using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Mirror;

namespace Conflictuss.Networking
{
    /// <summary>
    /// Network hotkey handler compatible with Unity 6 New Input System.
    /// Provides instant keyboard shortcuts:
    ///   [H] - Start Host (Server + Client)
    ///   [C] - Start Client (Connects to localhost)
    ///   [S] - Start Server Only
    ///   [Escape] - Stop / Disconnect
    /// </summary>
    [RequireComponent(typeof(NetworkManager))]
    public class NetworkHudController : MonoBehaviour
    {
        private NetworkManager manager;

        [Header("Hotkeys (New Input System)")]
        [Tooltip("Press H to start Host, C to start Client, S to start Server, Esc to Stop.")]
        [SerializeField] private bool enableHotkeys = true;

        private void Awake()
        {
            manager = GetComponent<NetworkManager>();
        }

        private void Update()
        {
            if (!enableHotkeys) return;

            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            // When offline:
            if (!NetworkServer.active && !NetworkClient.active)
            {
                if (kb.hKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'H' pressed: Starting Host...");
                    manager.StartHost();
                }
                else if (kb.cKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'C' pressed: Starting Client...");
                    manager.StartClient();
                }
                else if (kb.sKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'S' pressed: Starting Server Only...");
                    manager.StartServer();
                }
            }
            else // When active:
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'Escape' pressed: Stopping Network...");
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
    }
}

