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

            // Suppress hotkeys while typing in any UI InputField
            if (UnityEngine.EventSystems.EventSystem.current != null)
            {
                var selected = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
                if (selected != null && selected.GetComponent<UnityEngine.UI.InputField>() != null)
                {
                    return;
                }
            }

            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            // When offline:
            if (!NetworkServer.active && !NetworkClient.active)
            {
                if (kb.hKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'H' pressed: Starting Host...");
                    if (NetworkCanvasUI.Instance != null)
                        NetworkCanvasUI.Instance.OnHostLocalClicked();
                    else
                        manager.StartHost();
                }
                else if (kb.cKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'C' pressed: Starting Client (Localhost)...");
                    if (NetworkCanvasUI.Instance != null)
                        NetworkCanvasUI.Instance.OnQuickLocalhostClicked();
                    else
                        manager.StartClient();
                }
                else if (kb.sKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'S' pressed: Starting Server Only (Local)...");
                    if (NetworkCanvasUI.Instance != null)
                        NetworkCanvasUI.Instance.OnDedicatedLocalClicked();
                    else
                        manager.StartServer();
                }
            }
            else // When active:
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    Debug.Log("[NetworkHudController] 'Escape' pressed: Stopping Network...");
                    if (NetworkCanvasUI.Instance != null)
                    {
                        NetworkCanvasUI.Instance.OnStopClicked();
                    }
                    else
                    {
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
}

