using System;
using UnityEngine;
using UnityEngine.InputSystem;
using Mirror;

namespace Conflictuss.Networking
{
    public enum NetworkControlMode
    {
        [Tooltip("Owner simulates physics locally; NetworkRigidbody replicates state to server/clients with snapshot interpolation.")]
        ClientAuthoritative,

        [Tooltip("Owner sends WASD input via [Command]; Server simulates physics and replicates state back with snapshot interpolation.")]
        ServerAuthoritative
    }

    public enum RollForceMode
    {
        [Tooltip("Applies linear force in movement direction.")]
        DirectForce,

        [Tooltip("Applies rotational torque around perpendicular axis for natural rolling.")]
        Torque,

        [Tooltip("Applies both linear force and torque for optimal responsiveness and visual spin.")]
        Combined
    }

    /// <summary>
    /// Network-synchronized rolling ball controller.
    /// Demonstrates both Client-Authoritative and Server-Authoritative network control architectures,
    /// alongside Mirror's snapshot interpolation on NetworkRigidbody.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    [RequireComponent(typeof(NetworkIdentity))]
    public class NetworkBallController : NetworkBehaviour
    {
        [Header("Network Architecture")]
        [Tooltip("Choose whether the client owner or the server drives physics simulation.")]
        [SerializeField] private NetworkControlMode controlMode = NetworkControlMode.ClientAuthoritative;

        [Header("Movement Settings")]
        [SerializeField] private RollForceMode forceMode = RollForceMode.Combined;
        [Tooltip("Linear acceleration force applied when rolling.")]
        [SerializeField] private float moveForce = 18f;
        [Tooltip("Angular torque applied when rolling.")]
        [SerializeField] private float rollTorque = 12f;
        [Tooltip("Maximum linear speed cap.")]
        [SerializeField] private float maxSpeed = 15f;
        [Tooltip("Vertical impulse applied on jump.")]
        [SerializeField] private float jumpForce = 6.5f;

        [Header("Ground Check")]
        [SerializeField] private float groundCheckDistance = 0.6f;
        [SerializeField] private LayerMask groundLayer = ~0;

        [Header("Combat & Aiming")]
        [Tooltip("The flat-axis aim pointer floating around the ball.")]
        [SerializeField] private FlatAimPointer aimPointer;
        [Tooltip("The bullet prefab to fire.")]
        [SerializeField] private GameObject bulletPrefab;
        [Tooltip("Shots per second.")]
        [SerializeField] private float fireRate = 4.5f;
        [SerializeField] private float bulletSpawnOffset = 0.95f;

        [Header("Visual Distinction")]
        [Tooltip("Renderer to tint based on local vs remote player.")]
        [SerializeField] private MeshRenderer ballRenderer;
        [SerializeField] private Color localPlayerColor = new Color(0.2f, 0.8f, 1f, 1f); // Vibrant Cyan
        [SerializeField] private Color remotePlayerColor = new Color(1f, 0.45f, 0.15f, 1f); // Vibrant Orange

        private Rigidbody rb;
        private NetworkRigidbodyReliable netRb;

        // Local input state
        private Vector2 currentInput;
        private bool jumpRequested;
        private bool isGrounded;

        // Aim state
        private Vector3 currentAimDirection = Vector3.forward;
        private float currentAimAngle = 0f;
        private float lastSentAimAngle = 0f;
        private float lastAimSendTime = 0f;
        private float nextFireTime = 0f;

        [SyncVar(hook = nameof(OnSyncAimAngleChanged))]
        private float syncAimAngle = 0f;

        // Server-side received input (for ServerAuthoritative mode)
        [SyncVar] private Vector2 serverReceivedInput;
        private bool serverJumpRequested;

        public NetworkControlMode ControlMode => controlMode;
        public Vector3 CurrentAimDirection => currentAimDirection;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            netRb = GetComponent<NetworkRigidbodyReliable>();

            if (ballRenderer == null)
            {
                ballRenderer = GetComponent<MeshRenderer>();
            }

            if (aimPointer == null)
            {
                aimPointer = GetComponentInChildren<FlatAimPointer>();
            }
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            Debug.Log($"[NetworkBallController] OnStartServer called for {gameObject.name}, netId={netId}");
        }

        public override void OnStartClient()
        {
            base.OnStartClient();
            Debug.Log($"[NetworkBallController] OnStartClient called for {gameObject.name}, netId={netId}, isOwned={isOwned}");

            // Remote players get remote color
            if (!isOwned)
            {
                SetBallColor(remotePlayerColor);
                if (aimPointer != null)
                {
                    aimPointer.SetColor(remotePlayerColor);
                    aimPointer.SetAimAngle(syncAimAngle);
                }
            }
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();
            Debug.Log($"[NetworkBallController] OnStartLocalPlayer called for {gameObject.name}, netId={netId}");

            // Lock camera onto this player immediately
            if (SmoothCameraFollow.Instance != null)
            {
                SmoothCameraFollow.Instance.SetTarget(transform, snapImmediately: true);
            }

            // Tint player mesh and pointer for clear visual differentiation
            SetBallColor(localPlayerColor);
            if (aimPointer != null)
            {
                aimPointer.SetColor(localPlayerColor);
            }

            // Configure NetworkRigidbody sync direction based on authority mode
            ApplyNetworkAuthorityMode();
        }

        private void OnSyncAimAngleChanged(float oldAngle, float newAngle)
        {
            if (!isOwned && aimPointer != null)
            {
                aimPointer.SetAimAngle(newAngle);
            }
        }

        public override void OnStopLocalPlayer()
        {
            base.OnStopLocalPlayer();

            if (SmoothCameraFollow.Instance != null && SmoothCameraFollow.Instance.Target == transform)
            {
                SmoothCameraFollow.Instance.ClearTarget();
            }
        }

        private void SetBallColor(Color color)
        {
            if (ballRenderer != null)
            {
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                ballRenderer.GetPropertyBlock(block);
                block.SetColor("_BaseColor", color);
                block.SetColor("_Color", color);
                ballRenderer.SetPropertyBlock(block);
            }
        }

        private void ApplyNetworkAuthorityMode()
        {
            if (netRb == null) return;

            if (controlMode == NetworkControlMode.ClientAuthoritative)
            {
                // Client-Authoritative: Owner sends transform updates up to server
                netRb.syncDirection = SyncDirection.ClientToServer;
            }
            else
            {
                // Server-Authoritative: Server simulates physics and sends down to clients
                netRb.syncDirection = SyncDirection.ServerToClient;
            }
        }

        private void Update()
        {
            // Only the owning client samples hardware input
            if (!isOwned) return;

            ReadInput();
            UpdateAim();
            CheckShooting();

            if (controlMode == NetworkControlMode.ServerAuthoritative)
            {
                // Send input commands to server
                CmdSendMovementInput(currentInput, jumpRequested);
                jumpRequested = false;
            }
        }

        private void UpdateAim()
        {
            Mouse mouse = Mouse.current;
            if (mouse != null)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Vector2 mousePos = mouse.position.ReadValue();
                    Ray ray = cam.ScreenPointToRay(mousePos);
                    Plane aimPlane = new Plane(Vector3.up, new Vector3(0f, transform.position.y, 0f));

                    if (aimPlane.Raycast(ray, out float enter) && enter > 0f)
                    {
                        Vector3 hitPoint = ray.GetPoint(enter);
                        Vector3 flatDir = hitPoint - transform.position;
                        flatDir.y = 0f; // strictly flat plane - never pointing up or down
                        if (flatDir.sqrMagnitude > 0.001f)
                        {
                            currentAimDirection = flatDir.normalized;
                            currentAimAngle = Mathf.Atan2(currentAimDirection.x, currentAimDirection.z) * Mathf.Rad2Deg;
                        }
                    }
                    else
                    {
                        // Fallback: camera forward flattened
                        Vector3 flatForward = ray.direction;
                        flatForward.y = 0f;
                        if (flatForward.sqrMagnitude > 0.001f)
                        {
                            currentAimDirection = flatForward.normalized;
                            currentAimAngle = Mathf.Atan2(currentAimDirection.x, currentAimDirection.z) * Mathf.Rad2Deg;
                        }
                    }
                }
            }

            if (aimPointer != null)
            {
                aimPointer.SetAimDirection(currentAimDirection);
            }

            // Sync aim angle to server if it changed by more than 1 degree, rate-limited
            if (Mathf.Abs(Mathf.DeltaAngle(lastSentAimAngle, currentAimAngle)) > 1.2f && (Time.time - lastAimSendTime) > 0.04f)
            {
                lastAimSendTime = Time.time;
                lastSentAimAngle = currentAimAngle;
                CmdUpdateAimAngle(currentAimAngle);
            }
        }

        private void CheckShooting()
        {
            Keyboard keyboard = Keyboard.current;
            Mouse mouse = Mouse.current;
            bool shootInput = false;

            // Space to shoot (or mouse left button)
            if (keyboard != null && (keyboard.spaceKey.wasPressedThisFrame || keyboard.spaceKey.isPressed))
            {
                shootInput = true;
            }
            if (mouse != null && (mouse.leftButton.wasPressedThisFrame || mouse.leftButton.isPressed))
            {
                shootInput = true;
            }

            if (shootInput && Time.time >= nextFireTime)
            {
                nextFireTime = Time.time + (1f / fireRate);
                CmdFireBullet(currentAimDirection);
            }
        }

        private void FixedUpdate()
        {
            CheckGrounded();

            if (controlMode == NetworkControlMode.ClientAuthoritative)
            {
                // Owner simulates physics locally; NetworkRigidbody handles network sync & interpolation
                if (isOwned)
                {
                    ApplyPhysics(currentInput, jumpRequested);
                    jumpRequested = false;
                }
            }
            else // ServerAuthoritative
            {
                // Server simulates physics using received input commands
                if (isServer)
                {
                    ApplyPhysics(serverReceivedInput, serverJumpRequested);
                    serverJumpRequested = false;
                }
            }
        }

        private void ReadInput()
        {
            Vector2 input = Vector2.zero;
            Keyboard keyboard = Keyboard.current;

            if (keyboard != null)
            {
                if (keyboard.wKey.isPressed || keyboard.upArrowKey.isPressed) input.y += 1f;
                if (keyboard.sKey.isPressed || keyboard.downArrowKey.isPressed) input.y -= 1f;
                if (keyboard.aKey.isPressed || keyboard.leftArrowKey.isPressed) input.x -= 1f;
                if (keyboard.dKey.isPressed || keyboard.rightArrowKey.isPressed) input.x += 1f;

                // Left Shift for optional jump
                if (keyboard.leftShiftKey.wasPressedThisFrame && isGrounded)
                {
                    jumpRequested = true;
                }
            }

            currentInput = Vector2.ClampMagnitude(input, 1f);
        }

        private void CheckGrounded()
        {
            Ray ray = new Ray(transform.position, Vector3.down);
            isGrounded = Physics.Raycast(ray, groundCheckDistance, groundLayer);
        }

        private void ApplyPhysics(Vector2 moveInput, bool jump)
        {
            if (rb == null || rb.isKinematic) return;

            // Compute direction in XZ plane
            Vector3 moveDirection = new Vector3(moveInput.x, 0f, moveInput.y);

            if (moveDirection.sqrMagnitude > 0.001f)
            {
                // 1. Direct Linear Force
                if (forceMode == RollForceMode.DirectForce || forceMode == RollForceMode.Combined)
                {
                    rb.AddForce(moveDirection * moveForce, ForceMode.Force);
                }

                // 2. Rotational Torque: Rolling forward requires torque around right vector (and vice-versa)
                if (forceMode == RollForceMode.Torque || forceMode == RollForceMode.Combined)
                {
                    Vector3 torqueAxis = new Vector3(moveDirection.z, 0f, -moveDirection.x);
                    rb.AddTorque(torqueAxis * rollTorque, ForceMode.Force);
                }
            }

            // Cap maximum horizontal velocity to avoid runaway acceleration
            Vector3 horizontalVelocity = new Vector3(rb.linearVelocity.x, 0f, rb.linearVelocity.z);
            if (horizontalVelocity.magnitude > maxSpeed)
            {
                Vector3 clamped = horizontalVelocity.normalized * maxSpeed;
                rb.linearVelocity = new Vector3(clamped.x, rb.linearVelocity.y, clamped.z);
            }

            // Jump
            if (jump && isGrounded)
            {
                rb.AddForce(Vector3.up * jumpForce, ForceMode.Impulse);
            }
        }

        #region Server Commands

        [Command]
        private void CmdUpdateAimAngle(float angle)
        {
            syncAimAngle = angle;
        }

        [Command]
        private void CmdFireBullet(Vector3 aimDir)
        {
            if (bulletPrefab == null)
            {
                Debug.LogWarning("[NetworkBallController] Bullet prefab is not assigned!");
                return;
            }

            aimDir.y = 0f;
            if (aimDir.sqrMagnitude < 0.001f) aimDir = transform.forward;
            aimDir.Normalize();

            // Spawn slightly in front of the ball
            Vector3 spawnPos = transform.position + aimDir * bulletSpawnOffset + Vector3.up * 0.1f;
            Quaternion spawnRot = Quaternion.LookRotation(aimDir, Vector3.up);

            GameObject bulletObj = Instantiate(bulletPrefab, spawnPos, spawnRot);
            NetworkBullet bullet = bulletObj.GetComponent<NetworkBullet>();
            if (bullet != null)
            {
                bullet.Initialize(netId, aimDir);
            }

            NetworkServer.Spawn(bulletObj);
        }

        [Command]
        private void CmdSendMovementInput(Vector2 input, bool jump)
        {
            serverReceivedInput = input;
            if (jump)
            {
                serverJumpRequested = true;
            }
        }

        #endregion
    }
}
