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
        [Tooltip("If true, WASD movement direction is oriented relative to the main camera view direction.")]
        [SerializeField] private bool cameraRelativeMovement = true;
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

        [Header("Mortar Ability (Right Click)")]
        [Tooltip("Maximum firing range from the ball.")]
        [SerializeField] private float mortarMaxRange = 100f;
        [Tooltip("Channel / preparation time in seconds before firing.")]
        [SerializeField] private float mortarChannelDuration = 3f;
        [Tooltip("Time the mortar projectile spends in the air.")]
        [SerializeField] private float mortarFlightDuration = 2.0f;
        [Tooltip("Peak arc height of the mortar flight in world units.")]
        [SerializeField] private float mortarArcHeight = 22f;
        [Tooltip("Radius of the mortar explosion on the ground.")]
        [SerializeField] private float mortarExplosionRadius = 6.0f;
        [Tooltip("Damage dealt to players caught in the blast.")]
        [SerializeField] private int mortarExplosionDamage = 4;
        [Tooltip("Knockback impulse applied to players caught in the blast.")]
        [SerializeField] private float mortarExplosionKnockback = 12f;
        [Tooltip("Cooldown after firing before mortar can be channeled again.")]
        [SerializeField] private float mortarCooldown = 3.5f;

        [Header("Mortar Prefabs & Visuals")]
        [SerializeField] private GameObject mortarProjectilePrefab;
        [SerializeField] private GameObject mortarTargetIndicatorPrefab;
        [SerializeField] private GameObject mortarExplosionPrefab;

        [Header("Health & Damage")]
        [Tooltip("Maximum health for this player.")]
        [SerializeField] private int maxHealth = 50;
        [SerializeField, Min(0)] private int armour = 2;
        [SyncVar] private int kills;
        [SyncVar(hook = nameof(OnHealthChanged))]
        private int currentHealth = 50;

        [Header("Coin")]
        [SerializeField, Min(0.1f)] private float passiveCoinInterval = 5f;
        [SerializeField, Min(0)] private int eliminationCoinReward = 20;
        [SyncVar] private int coins;
        private double nextCoinTime;

        [Header("Hit Feedback")]
        [Tooltip("Dull red color flashed when struck by a bullet.")]
        [SerializeField] private Color hitFlashColor = new Color(0.78f, 0.24f, 0.24f, 1f);
        [Tooltip("Duration of the hit flash in seconds.")]
        [SerializeField] private float hitFlashDuration = 0.14f;

        [Header("Visual Distinction")]
        [Tooltip("Renderer to tint based on local vs remote player.")]
        [SerializeField] private MeshRenderer ballRenderer;
        [SerializeField] private Color localPlayerColor = new Color(0.2f, 0.8f, 1f, 1f); // Vibrant Cyan
        [SerializeField] private Color remotePlayerColor = new Color(1f, 0.45f, 0.15f, 1f); // Vibrant Orange

        private Rigidbody rb;
        private RuneBallVisual runeVisual;
        private NetworkRigidbodyReliable netRb;
        private Coroutine flashCoroutine;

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
        private double serverNextFireTime;
        private double serverNextMortarTime;

        [SyncVar(hook = nameof(OnSyncAimAngleChanged))]
        private float syncAimAngle = 0f;

        // Server-side received input (for ServerAuthoritative mode)
        [SyncVar] private Vector2 serverReceivedInput;
        private bool serverJumpRequested;

        // Mortar Ability State
        private bool isChannelingMortar = false;
        private float nextMortarAvailableTime = 0f;
        private float mortarChannelStartTime = 0f;
        private Coroutine serverMortarRoutine;
        private MortarTargetIndicator activeTargetIndicator;
        private Vector3 channelLockedPosition;

        // Double-tap break detection state (local owner)
        [Header("Mortar Interrupt Settings")]
        [Tooltip("Maximum delay between two taps to register as a double tap.")]
        [SerializeField] private float doubleTapThreshold = 0.35f;

        private float lastWPressTime = -10f;
        private float lastAPressTime = -10f;
        private float lastSPressTime = -10f;
        private float lastDPressTime = -10f;
        private float lastNormalFirePressTime = -10f;

        public NetworkControlMode ControlMode => controlMode;
        public Vector3 CurrentAimDirection => currentAimDirection;
        public int MaxHealth => maxHealth;
        public int CurrentHealth => currentHealth;
        public int Armour => armour;
        public int Kills => kills;
        public int Coins => coins;
        public bool IsChannelingMortar => isChannelingMortar;
        public float MortarCooldownRemaining => Mathf.Max(0f, nextMortarAvailableTime - Time.time);

        public event Action<int, int> OnHealthChangedEvent;
        public event Action<bool, float> OnMortarChannelChanged;

        private void Awake()
        {
            rb = GetComponent<Rigidbody>();
            netRb = GetComponent<NetworkRigidbodyReliable>();
            runeVisual = GetComponent<RuneBallVisual>();

            if (ballRenderer == null)
            {
                ballRenderer = GetComponent<MeshRenderer>();
            }

            if (aimPointer == null)
            {
                aimPointer = GetComponentInChildren<FlatAimPointer>();
            }

#if UNITY_EDITOR
            if (mortarProjectilePrefab == null)
                mortarProjectilePrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/MortarProjectile.prefab");
            if (mortarTargetIndicatorPrefab == null)
                mortarTargetIndicatorPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/MortarTargetIndicator.prefab");
            if (mortarExplosionPrefab == null)
                mortarExplosionPrefab = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/MortarExplosion.prefab");
#endif
        }

        public override void OnStartServer()
        {
            base.OnStartServer();
            var affiliation = GetComponent<MinimapAffiliation>();
            if (affiliation != null && !(Mirror.NetworkManager.singleton is TeamSpawnNetworkManager))
                affiliation.SetTeam((int)CornerTeam.TopRight);
            currentHealth = maxHealth;
            coins = 0;
            nextCoinTime = Mirror.NetworkTime.time + Math.Max(0.1, passiveCoinInterval);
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

            OnHealthChangedEvent?.Invoke(currentHealth, maxHealth);
        }

        public override void OnStartLocalPlayer()
        {
            base.OnStartLocalPlayer();
            Debug.Log($"[NetworkBallController] OnStartLocalPlayer called for {gameObject.name}, netId={netId}");
            if (NetworkCanvasUI.Instance != null) NetworkCanvasUI.Instance.ResetMatchStatus();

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

            TeamMatchState.Instance?.HandleLocalPlayerSpawned(this);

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

        private void OnHealthChanged(int oldHealth, int newHealth)
        {
            OnHealthChangedEvent?.Invoke(newHealth, maxHealth);
        }

        public void TriggerHitFlash()
        {
            if (!gameObject.activeInHierarchy) return;

            if (flashCoroutine != null)
            {
                StopCoroutine(flashCoroutine);
            }
            flashCoroutine = StartCoroutine(HitFlashRoutine());
        }

        private System.Collections.IEnumerator HitFlashRoutine()
        {
            SetBallColor(hitFlashColor);
            yield return new WaitForSeconds(hitFlashDuration);
            Color normalColor = isOwned ? localPlayerColor : remotePlayerColor;
            SetBallColor(normalColor);
            flashCoroutine = null;
        }

        #region Damage & Combat

        /// <summary>
        /// Server-authoritative damage handler.
        /// Decrements health, applies physics knockback, flashes dull red, and manages elimination/respawn.
        /// </summary>
        [Server]
        public void TakeDamage(int damage, Vector3 hitDirection, float knockback, uint attackerNetId = 0)
        {
            if (currentHealth <= 0 || (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished)) return;

            int effectiveDamage = Mathf.Max(0, damage - Mathf.Max(0, armour));
            currentHealth = Mathf.Max(0, currentHealth - effectiveDamage);
            Debug.Log($"[NetworkBallController] Ball netId={netId} took {effectiveDamage} damage! Remaining HP: {currentHealth}/{maxHealth}");

            // Knockback breaks channeling on server
            if (knockback > 0.05f && isChannelingMortar)
            {
                CancelMortarChannel("Damaged / Knocked Back");
            }

            // In ServerAuthoritative mode, server simulates physics directly
            if (controlMode == NetworkControlMode.ServerAuthoritative)
            {
                ApplyKnockback(hitDirection, knockback);
            }

            // Notify all clients to trigger dull red hit flash & local owner knockback in ClientAuthoritative mode
            RpcOnDamaged(hitDirection, knockback, currentHealth);

            if (currentHealth <= 0)
            {
                if (attackerNetId != 0 && attackerNetId != netId &&
                    Mirror.NetworkServer.spawned.TryGetValue(attackerNetId, out var attackerIdentity))
                {
                    var killer = attackerIdentity.GetComponent<NetworkBallController>();
                    var killerTeam = attackerIdentity.GetComponent<MinimapAffiliation>();
                    if (killer != null && !MinimapAffiliation.IsFriendlyTo(transform, killerTeam != null ? killerTeam.TeamId : -1))
                    {
                        killer.kills++;
                        killer.RewardElimination();
                    }
                }
                OnDeath();
            }
        }

        [ClientRpc]
        private void RpcOnDamaged(Vector3 hitDirection, float knockback, int newHealth)
        {
            // Flash dull red on all observing clients
            TriggerHitFlash();

            // Client-Authoritative: Owning client applies physics knockback locally
            if (controlMode == NetworkControlMode.ClientAuthoritative && isOwned)
            {
                ApplyKnockback(hitDirection, knockback);
            }
        }

        private void ApplyKnockback(Vector3 direction, float force)
        {
            if (rb == null || rb.isKinematic) return;

            Vector3 flatDir = direction;
            flatDir.y = 0f;
            if (flatDir.sqrMagnitude > 0.001f)
            {
                flatDir.Normalize();
            }
            else
            {
                flatDir = transform.forward;
            }

            // Teeny bit knockback impulse with slight vertical pop for ground clearance
            Vector3 impulse = flatDir * force + Vector3.up * (force * 0.16f);
            rb.AddForce(impulse, ForceMode.Impulse);
        }

        [Server]
        private void OnDeath()
        {
            Debug.Log($"[NetworkBallController] Player {netId} eliminated! Respawning...");

            Transform spawn = null;
            if (Mirror.NetworkManager.singleton is TeamSpawnNetworkManager teamManager)
            {
                spawn = teamManager.GetPlayerStartPosition(connectionToClient);
            }
            else if (NetworkManager.singleton != null)
            {
                spawn = NetworkManager.singleton.GetStartPosition();
            }

            Vector3 respawnPos = spawn != null ? spawn.position : Vector3.up * 2f;
            Quaternion respawnRot = spawn != null ? spawn.rotation : Quaternion.identity;

            // Reset health to full
            currentHealth = maxHealth;

            // In ServerAuthoritative mode, reset server transform & physics
            if (controlMode == NetworkControlMode.ServerAuthoritative)
            {
                if (rb != null)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                transform.position = respawnPos;
                transform.rotation = respawnRot;
                if (netRb != null)
                {
                    netRb.ResetState();
                }
            }

            if (serverMortarRoutine != null)
            {
                StopCoroutine(serverMortarRoutine);
                serverMortarRoutine = null;
            }
            isChannelingMortar = false;

            RpcRespawn(respawnPos, respawnRot);
        }

        [ClientRpc]
        private void RpcRespawn(Vector3 newPos, Quaternion newRot)
        {
            if (flashCoroutine != null)
            {
                StopCoroutine(flashCoroutine);
                flashCoroutine = null;
            }

            isChannelingMortar = false;
            OnMortarChannelChanged?.Invoke(false, 0f);

            if (activeTargetIndicator != null)
            {
                activeTargetIndicator.Dismiss();
                activeTargetIndicator = null;
            }

            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            transform.position = newPos;
            transform.rotation = newRot;

            if (netRb != null)
            {
                netRb.ResetState();
            }

            Color normalColor = isOwned ? localPlayerColor : remotePlayerColor;
            SetBallColor(normalColor);

            if (isOwned && SmoothCameraFollow.Instance != null)
            {
                SmoothCameraFollow.Instance.SetTarget(transform, snapImmediately: true);
            }
        }

        #endregion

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
            if (runeVisual != null)
            {
                runeVisual.SetColor(color);
                return;
            }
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

        [Server]
        public void RewardElimination()
        {
            AddCoins(eliminationCoinReward);
        }

        [Server]
        private void AddCoins(int amount)
        {
            if (amount <= 0) return;
            coins = (int)Math.Min(int.MaxValue, (long)coins + amount);
        }

        private void Update()
        {
            if (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished) return;
            if (isServer && Mirror.NetworkTime.time >= nextCoinTime)
            {
                double interval = Math.Max(0.1, passiveCoinInterval);
                double ticks = Math.Floor((Mirror.NetworkTime.time - nextCoinTime) / interval) + 1;
                AddCoins((int)Math.Min(int.MaxValue, ticks));
                nextCoinTime += ticks * interval;
            }

            // Only the owning client samples hardware input
            if (!isOwned) return;

            ReadInput();
            UpdateAim();
            CheckShooting();
            CheckMortar();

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
                // If middle mouse is held to orbit/tilt camera, pause aim updating so crosshair doesn't drift
                if (mouse.middleButton.isPressed)
                {
                    return;
                }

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
            bool shootPressed = false;
            bool shootHeld = false;

            // Space to shoot (or mouse left button)
            if (keyboard != null)
            {
                if (keyboard.spaceKey.wasPressedThisFrame) shootPressed = true;
                if (keyboard.spaceKey.isPressed) shootHeld = true;
            }
            if (mouse != null)
            {
                if (mouse.leftButton.wasPressedThisFrame) shootPressed = true;
                if (mouse.leftButton.isPressed) shootHeld = true;
            }

            // If channeling mortar: normal fire does NOT fire immediately; double-tapping it breaks channeling!
            if (isChannelingMortar)
            {
                // Ignore key events within the first 0.15s after mortar initiation
                if (Time.time - mortarChannelStartTime < 0.15f)
                {
                    return;
                }

                if (shootPressed)
                {
                    float timeSinceLastPress = Time.time - lastNormalFirePressTime;
                    if (timeSinceLastPress > 0.05f && timeSinceLastPress <= doubleTapThreshold)
                    {
                        // Double-tapped normal fire while channeling -> break channel!
                        Debug.Log("[NetworkBallController] Double-tapped normal fire! Mortar channel broken.");
                        CmdBreakMortarChannel("Double-tapped Normal Fire");
                        lastNormalFirePressTime = -10f;
                    }
                    else
                    {
                        lastNormalFirePressTime = Time.time;
                    }
                }
                return;
            }

            // Normal firing when not channeling
            if ((shootPressed || shootHeld) && Time.time >= nextFireTime)
            {
                nextFireTime = Time.time + (1f / fireRate);
                CmdFireBullet(currentAimDirection);
            }
        }

        private void CheckMortar()
        {
            Mouse mouse = Mouse.current;
            if (mouse == null) return;

            // Right-click initiates mortar ability.
            if (mouse.rightButton.wasPressedThisFrame)
            {
                if (isChannelingMortar)
                {
                    // Only break if at least 0.2s has passed since initiation
                    if (Time.time - mortarChannelStartTime > 0.2f)
                    {
                        Debug.Log("[NetworkBallController] Right click pressed while channeling! Mortar channel broken.");
                        CmdBreakMortarChannel("Right Click Pressed During Channel");
                    }
                    return;
                }

                if (Time.time < nextMortarAvailableTime) return;

                Vector3 targetPoint = Vector3.zero;
                bool hitValid = false;

                Camera cam = Camera.main;
                if (cam != null)
                {
                    Ray ray = cam.ScreenPointToRay(mouse.position.ReadValue());
                    // 1. Raycast against ground / environment geometry
                    if (Physics.Raycast(ray, out RaycastHit hit, 500f, groundLayer))
                    {
                        targetPoint = hit.point;
                        hitValid = true;
                    }
                    else
                    {
                        // 2. Fallback: Raycast against horizontal plane at player level
                        Plane groundPlane = new Plane(Vector3.up, new Vector3(0f, transform.position.y, 0f));
                        if (groundPlane.Raycast(ray, out float enter) && enter > 0f)
                        {
                            targetPoint = ray.GetPoint(enter);
                            hitValid = true;
                        }
                    }
                }

                if (!hitValid) return;

                // Clamp target within mortarMaxRange (default 100) from player ball
                Vector3 offset = targetPoint - transform.position;
                Vector3 horizontalOffset = new Vector3(offset.x, 0f, offset.z);
                if (horizontalOffset.magnitude > mortarMaxRange)
                {
                    horizontalOffset = horizontalOffset.normalized * mortarMaxRange;
                    targetPoint = new Vector3(transform.position.x + horizontalOffset.x, targetPoint.y, transform.position.z + horizontalOffset.z);
                }

                nextMortarAvailableTime = Time.time + mortarChannelDuration + mortarCooldown;
                mortarChannelStartTime = Time.time;

                // Stop ball velocities immediately for snappy local feel
                if (rb != null && !rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }

                // Reset double tap timers so previous movement keys don't trigger immediate break
                lastWPressTime = -10f;
                lastAPressTime = -10f;
                lastSPressTime = -10f;
                lastDPressTime = -10f;
                lastNormalFirePressTime = -10f;

                Debug.Log($"[NetworkBallController] Initiating mortar to {targetPoint}!");
                CmdStartMortarChannel(targetPoint);
            }
        }

        private void CheckMovementDoubleTapBreak()
        {
            // Do not break within first 0.15s of channel initiation
            if (Time.time - mortarChannelStartTime < 0.15f) return;

            Keyboard keyboard = Keyboard.current;
            if (keyboard == null) return;

            bool doubleTapped = false;
            float now = Time.time;

            if (keyboard.wKey.wasPressedThisFrame || keyboard.upArrowKey.wasPressedThisFrame)
            {
                float diff = now - lastWPressTime;
                if (diff > 0.05f && diff <= doubleTapThreshold) doubleTapped = true;
                lastWPressTime = now;
            }
            if (keyboard.aKey.wasPressedThisFrame || keyboard.leftArrowKey.wasPressedThisFrame)
            {
                float diff = now - lastAPressTime;
                if (diff > 0.05f && diff <= doubleTapThreshold) doubleTapped = true;
                lastAPressTime = now;
            }
            if (keyboard.sKey.wasPressedThisFrame || keyboard.downArrowKey.wasPressedThisFrame)
            {
                float diff = now - lastSPressTime;
                if (diff > 0.05f && diff <= doubleTapThreshold) doubleTapped = true;
                lastSPressTime = now;
            }
            if (keyboard.dKey.wasPressedThisFrame || keyboard.rightArrowKey.wasPressedThisFrame)
            {
                float diff = now - lastDPressTime;
                if (diff > 0.05f && diff <= doubleTapThreshold) doubleTapped = true;
                lastDPressTime = now;
            }

            if (doubleTapped)
            {
                Debug.Log("[NetworkBallController] Movement double-tapped! Mortar channel broken.");
                CmdBreakMortarChannel("Double-tapped Movement");
            }
        }

        private void FixedUpdate()
        {
            if (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished)
            {
                if (rb != null && !rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                return;
            }
            CheckGrounded();

            // When channeling mortar, immediately zero ball velocity so it remains frozen in place
            if (isChannelingMortar)
            {
                if (rb != null && !rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                return;
            }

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
            // If channeling mortar: lock ball movement completely and check for double-tap interrupts
            if (isChannelingMortar)
            {
                currentInput = Vector2.zero;
                jumpRequested = false;
                CheckMovementDoubleTapBreak();
                return;
            }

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

            Vector2 clamped = Vector2.ClampMagnitude(input, 1f);

            if (cameraRelativeMovement && clamped.sqrMagnitude > 0.0001f)
            {
                Camera cam = Camera.main;
                if (cam != null)
                {
                    Vector3 camFwd = cam.transform.forward;
                    camFwd.y = 0f;
                    Vector3 camRight = cam.transform.right;
                    camRight.y = 0f;

                    if (camFwd.sqrMagnitude > 0.001f && camRight.sqrMagnitude > 0.001f)
                    {
                        camFwd.Normalize();
                        camRight.Normalize();
                        Vector3 worldMove = camRight * clamped.x + camFwd * clamped.y;
                        currentInput = new Vector2(worldMove.x, worldMove.z);
                    }
                    else
                    {
                        currentInput = clamped;
                    }
                }
                else
                {
                    currentInput = clamped;
                }
            }
            else
            {
                currentInput = clamped;
            }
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
            if (currentHealth <= 0 || isChannelingMortar ||
                (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished) ||
                NetworkTime.time < serverNextFireTime) return;
            if (fireRate <= 0f || float.IsNaN(aimDir.x) || float.IsInfinity(aimDir.x) ||
                float.IsNaN(aimDir.z) || float.IsInfinity(aimDir.z))
            {
                Debug.LogWarning("[NetworkBallController] Invalid fire rate or aim direction.", this);
                return;
            }
            if (bulletPrefab == null)
            {
                Debug.LogWarning("[NetworkBallController] Bullet prefab is not assigned!");
                return;
            }

            aimDir.y = 0f;
            if (aimDir.sqrMagnitude < 0.001f) aimDir = transform.forward;
            aimDir.Normalize();
            serverNextFireTime = NetworkTime.time + 1d / fireRate;

            // Spawn slightly in front of the ball
            Vector3 spawnPos = transform.position + aimDir * bulletSpawnOffset + Vector3.up * 0.1f;
            Quaternion spawnRot = Quaternion.LookRotation(aimDir, Vector3.up);

            GameObject bulletObj = Instantiate(bulletPrefab, spawnPos, spawnRot);
            NetworkBullet bullet = bulletObj.GetComponent<NetworkBullet>();
            if (bullet != null)
            {
                var affiliation = GetComponent<MinimapAffiliation>();
                bullet.Initialize(netId, aimDir, affiliation != null ? affiliation.TeamId : -1);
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

        [Command]
        private void CmdStartMortarChannel(Vector3 targetPoint)
        {
            if (currentHealth <= 0 || (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished) ||
                NetworkTime.time < serverNextMortarTime) return;
            if (float.IsNaN(targetPoint.x) || float.IsInfinity(targetPoint.x) ||
                float.IsNaN(targetPoint.y) || float.IsInfinity(targetPoint.y) ||
                float.IsNaN(targetPoint.z) || float.IsInfinity(targetPoint.z))
            {
                Debug.LogWarning("[NetworkBallController] Invalid mortar target.", this);
                return;
            }
            // If already actively running a mortar coroutine on server, ignore
            if (serverMortarRoutine != null) return;

            // Server-authoritative range clamp (default 100)
            Vector3 offset = targetPoint - transform.position;
            Vector3 horizontalOffset = new Vector3(offset.x, 0f, offset.z);
            if (horizontalOffset.magnitude > mortarMaxRange)
            {
                horizontalOffset = horizontalOffset.normalized * mortarMaxRange;
                targetPoint = new Vector3(transform.position.x + horizontalOffset.x, targetPoint.y, transform.position.z + horizontalOffset.z);
            }

            isChannelingMortar = true;
            serverNextMortarTime = NetworkTime.time + mortarChannelDuration + mortarCooldown;
            channelLockedPosition = transform.position;

            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            // Broadcast channel start to all clients (triggers indicator decal & charging effects)
            RpcOnMortarChannelStarted(transform.position, targetPoint, mortarChannelDuration);

            serverMortarRoutine = StartCoroutine(ServerMortarSequence(targetPoint));
        }

        [Server]
        private System.Collections.IEnumerator ServerMortarSequence(Vector3 targetPoint)
        {
            // 1. Channeling / "get ready" phase for 3 seconds
            yield return new WaitForSeconds(mortarChannelDuration);

            isChannelingMortar = false;

            // If player was eliminated while channeling, cancel the shot
            if (currentHealth <= 0)
            {
                serverMortarRoutine = null;
                yield break;
            }

            // 2. Launch mortar projectile along deterministic high arc
            Vector3 launchPos = transform.position + Vector3.up * 0.75f;
            RpcOnMortarFired(launchPos, targetPoint, mortarFlightDuration, mortarArcHeight);

            // 3. Flight time
            yield return new WaitForSeconds(mortarFlightDuration);

            // 4. Server-authoritative explosion, damage & knockback
            ServerExecuteMortarExplosion(targetPoint);

            serverMortarRoutine = null;
        }

        [Server]
        private void ServerExecuteMortarExplosion(Vector3 explosionPoint)
        {
            if (TeamMatchState.Instance != null && TeamMatchState.Instance.IsMatchFinished) return;
            // Broadcast explosion VFX to all clients
            RpcOnMortarExploded(explosionPoint, mortarExplosionRadius);

            // Deal damage and knockback to all player balls within blast radius
            Collider[] colliders = Physics.OverlapSphere(explosionPoint, mortarExplosionRadius);
            var damagedPlayers = new System.Collections.Generic.HashSet<NetworkBallController>();
            var damagedTowers = new System.Collections.Generic.HashSet<ArcaneTower>();
            var damagedUnits = new System.Collections.Generic.HashSet<ArcaneTargetHealth>();
            var affiliation = GetComponent<MinimapAffiliation>();
            int sourceTeam = affiliation != null ? affiliation.TeamId : -1;

            foreach (var col in colliders)
            {
                var tower = col.GetComponentInParent<ArcaneTower>();
                var hitbox = col.GetComponentInParent<TowerHitbox>();
                if (tower == null && hitbox != null) tower = hitbox.Tower;
                Transform target = tower != null ? tower.transform : col.transform;
                if (MinimapAffiliation.IsFriendlyTo(target, sourceTeam)) continue;
                if (tower != null && damagedTowers.Add(tower)) tower.TakeDamage(mortarExplosionDamage, netId);
                var unit = col.GetComponentInParent<ArcaneTargetHealth>();
                if (unit != null && damagedUnits.Add(unit)) unit.TakeDamage(mortarExplosionDamage);
                var targetBall = col.GetComponentInParent<NetworkBallController>();
                if (targetBall != null && targetBall != this && !damagedPlayers.Contains(targetBall))
                {
                    damagedPlayers.Add(targetBall);

                    Vector3 knockDir = targetBall.transform.position - explosionPoint;
                    knockDir.y = 0f;
                    if (knockDir.sqrMagnitude < 0.001f)
                    {
                        knockDir = Vector3.forward;
                    }
                    else
                    {
                        knockDir.Normalize();
                    }

                    targetBall.TakeDamage(mortarExplosionDamage, knockDir, mortarExplosionKnockback, netId);
                    Debug.Log($"[NetworkBallController] Mortar blast struck {targetBall.gameObject.name} (netId={targetBall.netId}) for {mortarExplosionDamage} damage!");
                }
            }
        }

        [Command]
        private void CmdBreakMortarChannel(string reason)
        {
            if (!isChannelingMortar) return;
            CancelMortarChannel(reason);
        }

        [Server]
        private void CancelMortarChannel(string reason)
        {
            if (!isChannelingMortar) return;

            Debug.Log($"[NetworkBallController] Player {netId} mortar channel CANCELLED! Reason: {reason}");
            isChannelingMortar = false;

            if (serverMortarRoutine != null)
            {
                StopCoroutine(serverMortarRoutine);
                serverMortarRoutine = null;
            }

            // Put mortar on a brief penalty cooldown so it cannot be immediately spammed
            nextMortarAvailableTime = Time.time + 1.0f;
            serverNextMortarTime = NetworkTime.time + 1.0;

            // Notify all clients to tear down ground reticle and overhead channeling bar
            RpcOnMortarChannelCancelled();
        }

        [ClientRpc]
        private void RpcOnMortarChannelCancelled()
        {
            isChannelingMortar = false;
            OnMortarChannelChanged?.Invoke(false, 0f);

            if (activeTargetIndicator != null)
            {
                activeTargetIndicator.Dismiss();
                activeTargetIndicator = null;
            }
        }

        [ClientRpc]
        private void RpcOnMortarChannelStarted(Vector3 ballAnchorPos, Vector3 targetPoint, float channelDuration)
        {
            isChannelingMortar = true;
            mortarChannelStartTime = Time.time;
            channelLockedPosition = ballAnchorPos;
            transform.position = ballAnchorPos;

            if (rb != null && !rb.isKinematic)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            OnMortarChannelChanged?.Invoke(true, channelDuration);

            // Clean up any lingering indicator
            if (activeTargetIndicator != null)
            {
                activeTargetIndicator.Dismiss();
                activeTargetIndicator = null;
            }

            // Spawn ground target indicator at the locked-in cursor point
            if (mortarTargetIndicatorPrefab != null)
            {
                GameObject indicatorObj = Instantiate(mortarTargetIndicatorPrefab, targetPoint, Quaternion.identity);
                activeTargetIndicator = indicatorObj.GetComponent<MortarTargetIndicator>();
                if (activeTargetIndicator != null)
                {
                    activeTargetIndicator.Setup(targetPoint, mortarExplosionRadius, channelDuration, mortarFlightDuration);
                }
            }
        }

        [ClientRpc]
        private void RpcOnMortarFired(Vector3 launchPos, Vector3 targetPoint, float flightDuration, float arcHeight)
        {
            isChannelingMortar = false;
            OnMortarChannelChanged?.Invoke(false, 0f);

            // Spawn visual mortar projectile that travels along the high arc locally
            if (mortarProjectilePrefab != null)
            {
                GameObject projObj = Instantiate(mortarProjectilePrefab, launchPos, Quaternion.identity);
                var proj = projObj.GetComponent<MortarProjectile>();
                if (proj != null)
                {
                    proj.Launch(launchPos, targetPoint, flightDuration, arcHeight, mortarExplosionPrefab);
                }
            }
        }

        [ClientRpc]
        private void RpcOnMortarExploded(Vector3 explosionPoint, float radius)
        {
            if (mortarExplosionPrefab != null)
            {
                Instantiate(mortarExplosionPrefab, explosionPoint, Quaternion.identity);
            }
        }

        #endregion
    }
}
