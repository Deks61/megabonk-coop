using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Utility;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OmniBonk.Scripts
{
    public enum SpectateMode
    {
        FollowAlly,
        GhostFreeFly
    }

    public class CameraState
    {
        public Vector3 cameraLocalPosition;
        public Quaternion cameraLocalRotation;
        public Vector3 cameraWorldPosition;
        public Quaternion cameraWorldRotation;
        public Vector3 rigPosition;
        public Quaternion rigRotation;
        public PlayerCamera.ECameraState cameraState;
        public float currentZ;
        public float defaultZ;
        public bool cameraIsChildOfRig;
    }

    public class CameraSwitcher : MonoBehaviour
    {
        private CameraState? originalCameraState;

        private float cameraDistance = 10f;
        private float cameraRadius = 0.3f;
        private float currentZ = 10f;
        private float smoothSpeed = 30f;
        private float positionSmoothSpeed = 0.03f;

        private Transform targetTransform = null;
        private uint targetConnectionId = 0;
        private string targetPlayerName = "";
        private int targetIndex = -1;
        private bool isSpectating = false;
        public SpectateMode Mode { get; private set; } = SpectateMode.FollowAlly;

        private Vector3 ghostPosition = Vector3.zero;
        private float ghostDeathOriginY = 0f;

        private float yaw = 0f;
        private float pitch = 10f;

        private Vector3 lastPlayerRotation = Vector3.zero;
        private bool hasLastPlayerRotation = false;

        private Vector3 smoothedTargetPosition = Vector3.zero;

        private GameObject deathMessageUI;
        private GameObject spectatorInfoUI;
        private GameObject crosshairUI;
        private TextMeshProUGUI deathMessageText;
        private TextMeshProUGUI spectatorNameText;
        private TextMeshProUGUI spectatorHintText;

        public bool IsSpectating => isSpectating;
        public bool IsFollowingTarget => isSpectating && Mode == SpectateMode.FollowAlly;
        public bool IsGhostFreeFly => isSpectating && Mode == SpectateMode.GhostFreeFly;

        private IPlayerManagerService playerManager;
        private ISynchronizationService synchronizationService;
        private bool isUIInitialized = false;
        private Coroutine verifyReviveCameraCoroutine;

        private bool wasLeftClickPressed = false;
        private bool wasRightClickPressed = false;

        private void Awake()
        {
            playerManager = Plugin.Services.GetService<IPlayerManagerService>();
            synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        }

        private void CreateUI()
        {
            var canvasParent = UiManager.Instance.encounterWindows.transform;

            deathMessageUI = new GameObject("DeathMessage");
            deathMessageUI.transform.SetParent(canvasParent, false);

            var deathRect = deathMessageUI.AddComponent<RectTransform>();
            deathRect.anchorMin = new Vector2(0.5f, 1f);
            deathRect.anchorMax = new Vector2(0.5f, 1f);
            deathRect.pivot = new Vector2(0.5f, 1f);
            deathRect.anchoredPosition = new Vector2(0, -50);
            deathRect.sizeDelta = new Vector2(800, 100);

            deathMessageText = deathMessageUI.AddComponent<TextMeshProUGUI>();
            deathMessageText.text = "You are dead!";
            deathMessageText.fontSize = 72;
            deathMessageText.fontStyle = FontStyles.Bold;
            deathMessageText.color = Color.red;
            deathMessageText.alignment = TextAlignmentOptions.Center;
            deathMessageUI.SetActive(false);

            spectatorInfoUI = new GameObject("SpectatorInfo");
            spectatorInfoUI.transform.SetParent(canvasParent, false);

            var spectatorRect = spectatorInfoUI.AddComponent<RectTransform>();
            spectatorRect.anchorMin = new Vector2(0.5f, 0f);
            spectatorRect.anchorMax = new Vector2(0.5f, 0f);
            spectatorRect.pivot = new Vector2(0.5f, 0f);
            spectatorRect.anchoredPosition = Vector2.zero;
            spectatorRect.sizeDelta = new Vector2(800, 120);

            GameObject nameTextObj = new GameObject("PlayerName");
            nameTextObj.transform.SetParent(spectatorInfoUI.transform, false);

            var nameRect = nameTextObj.AddComponent<RectTransform>();
            nameRect.anchorMin = new Vector2(0, 1f);
            nameRect.anchorMax = new Vector2(1f, 1f);
            nameRect.pivot = new Vector2(0.5f, 1f);
            nameRect.anchoredPosition = new Vector2(0, -20);
            nameRect.sizeDelta = new Vector2(0, 50);

            spectatorNameText = nameTextObj.AddComponent<TextMeshProUGUI>();
            spectatorNameText.fontSize = 36;
            spectatorNameText.fontStyle = FontStyles.Bold;
            spectatorNameText.color = Color.white;
            spectatorNameText.alignment = TextAlignmentOptions.Center;

            GameObject hintTextObj = new GameObject("Hint");
            hintTextObj.transform.SetParent(spectatorInfoUI.transform, false);

            var hintRect = hintTextObj.AddComponent<RectTransform>();
            hintRect.anchorMin = new Vector2(0, 1f);
            hintRect.anchorMax = new Vector2(1f, 1f);
            hintRect.pivot = new Vector2(0.5f, 1f);
            hintRect.anchoredPosition = new Vector2(0, -75);
            hintRect.sizeDelta = new Vector2(0, 30);

            spectatorHintText = hintTextObj.AddComponent<TextMeshProUGUI>();
            spectatorHintText.text = "WASD: Free-Fly | LMB/RMB: Switch Ally | MMB/G: Ping";
            spectatorHintText.fontSize = 22;
            spectatorHintText.color = new Color(1f, 1f, 1f, 0.75f);
            spectatorHintText.alignment = TextAlignmentOptions.Center;

            spectatorInfoUI.SetActive(false);

            crosshairUI = new GameObject("SpectatorCrosshair");
            crosshairUI.transform.SetParent(canvasParent, false);

            var crosshairRect = crosshairUI.AddComponent<RectTransform>();
            crosshairRect.anchorMin = new Vector2(0.5f, 0.5f);
            crosshairRect.anchorMax = new Vector2(0.5f, 0.5f);
            crosshairRect.pivot = new Vector2(0.5f, 0.5f);
            crosshairRect.anchoredPosition = Vector2.zero;
            crosshairRect.sizeDelta = new Vector2(6f, 6f);

            var crosshairImg = crosshairUI.AddComponent<Image>();
            crosshairImg.color = new Color(1f, 1f, 1f, 0.9f);
            crosshairImg.raycastTarget = false;
            crosshairUI.SetActive(false);
        }

        private void UpdateUI()
        {
            if (!isUIInitialized)
            {
                if (UiManager.Instance?.encounterWindows == null)
                {
                    return;
                }

                CreateUI();
                isUIInitialized = true;
            }

            if (isSpectating)
            {
                deathMessageUI.SetActive(true);
                spectatorInfoUI.SetActive(true);
                if (crosshairUI != null)
                {
                    crosshairUI.SetActive(!IsSpectatorInputBlocked(allowWhenDead: true));
                }

                if (Mode == SpectateMode.GhostFreeFly)
                {
                    spectatorNameText.text = "Ghost Free-Fly";
                    spectatorHintText.text = "WASD: Fly | Space/Ctrl: Up/Down | Shift: Boost | LMB/RMB: Ally | MMB/G: Ping";
                }
                else
                {
                    int totalPlayers = GetEligibleSpectateTargets().Count;
                    var displayIndex = totalPlayers > 0 ? Mathf.Clamp(targetIndex + 1, 1, totalPlayers) : 0;
                    spectatorNameText.text = $"Spectating: {targetPlayerName} ({displayIndex}/{totalPlayers})";
                    spectatorHintText.text = "LMB/RMB: Switch Ally | WASD: Detach to Free-Fly | MMB/G: Ping";
                }
            }
            else
            {
                deathMessageUI.SetActive(false);
                spectatorInfoUI.SetActive(false);
                if (crosshairUI != null)
                {
                    crosshairUI.SetActive(false);
                }
            }
        }

        public static bool IsSpectatorInputBlocked(bool allowWhenDead = true)
        {
            var uiManager = UiManager.Instance;
            if (uiManager != null)
            {
                if (uiManager.pause != null && uiManager.pause.IsPaused())
                {
                    return true;
                }

                if (uiManager.deathScreen != null && uiManager.deathScreen.gameObject.activeInHierarchy)
                {
                    return true;
                }
            }

            if (MyTime.paused)
            {
                return true;
            }

            if (Scripts.Modal.LobbyPanel.Current != null)
            {
                return true;
            }

            if (Plugin.Instance != null && Plugin.Instance.HasActiveBlockingModal())
            {
                return true;
            }

            var isDead = GameManager.Instance?.player?.IsDead() ?? false;
            if (!allowWhenDead || !isDead)
            {
                var ew = uiManager != null ? uiManager.encounterWindows : null;
                if (ew != null && ew.encounterInProgress)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsKeyHeld(KeyCode keyCode)
        {
            return BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)keyCode);
        }

        private void AddRotation(float deltaYaw, float deltaPitch)
        {
            yaw += deltaYaw;
            pitch += deltaPitch;
            pitch = Mathf.Clamp(pitch, -80f, 80f);
        }

        public void UpdateFromPlayerRotation(Vector3 playerRotation)
        {
            if (!hasLastPlayerRotation)
            {
                lastPlayerRotation = playerRotation;
                hasLastPlayerRotation = true;
                return;
            }

            float deltaYaw = playerRotation.y - lastPlayerRotation.y;
            float deltaPitch = playerRotation.x - lastPlayerRotation.x;

            if (deltaYaw > 180f) deltaYaw -= 360f;
            if (deltaYaw < -180f) deltaYaw += 360f;
            if (deltaPitch > 180f) deltaPitch -= 360f;
            if (deltaPitch < -180f) deltaPitch += 360f;

            AddRotation(deltaYaw, deltaPitch);

            lastPlayerRotation = playerRotation;
        }

        private List<NetPlayer.NetPlayer> GetEligibleSpectateTargets()
        {
            var result = new List<NetPlayer.NetPlayer>();
            if (playerManager == null)
            {
                return result;
            }

            foreach (var np in playerManager.GetAllSpawnedNetPlayers())
            {
                if (np == null || np.Model == null || !np.Model.activeInHierarchy)
                {
                    continue;
                }

                var model = playerManager.GetPlayer(np.ConnectionId);
                if (model == null || model.Hp == 0)
                {
                    continue;
                }

                result.Add(np);
            }

            return result;
        }

        private void NextPlayer()
        {
            var eligible = GetEligibleSpectateTargets();
            if (eligible.Count == 0) return;

            targetIndex++;
            if (targetIndex >= eligible.Count || targetIndex < 0)
            {
                targetIndex = 0;
            }

            SwitchToTarget(eligible[targetIndex].ConnectionId);
        }

        private void PreviousPlayer()
        {
            var eligible = GetEligibleSpectateTargets();
            if (eligible.Count == 0) return;

            targetIndex--;
            if (targetIndex < 0 || targetIndex >= eligible.Count)
            {
                targetIndex = eligible.Count - 1;
            }

            SwitchToTarget(eligible[targetIndex].ConnectionId);
        }

        public void SwitchToGhostMode(Vector3 deathOrigin)
        {
            var wasSpectating = isSpectating;

            SaveOriginalCamera();

            var playerCam = GameManager.Instance?.playerCamera;
            if (playerCam != null && playerCam.enabled)
            {
                playerCam.enabled = false;
            }

            isSpectating = true;
            Mode = SpectateMode.GhostFreeFly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            smoothedTargetPosition = Vector3.zero;
            hasLastPlayerRotation = false;

            ghostDeathOriginY = deathOrigin.y;
            ghostPosition = deathOrigin + Vector3.up * 3.5f;

            if (!wasSpectating)
            {
                if (playerCam?.camera != null)
                {
                    var cameraEuler = playerCam.camera.transform.eulerAngles;
                    yaw = cameraEuler.y;
                    pitch = cameraEuler.x;
                    if (pitch > 180f) pitch -= 360f;
                    pitch = Mathf.Clamp(pitch, -80f, 80f);
                }
                else
                {
                    yaw = 0f;
                    pitch = 10f;
                }
            }

            UpdateUI();
        }

        public void SwitchToTarget(uint targetId)
        {
            var eligible = GetEligibleSpectateTargets();
            var target = eligible.FirstOrDefault(p => p.ConnectionId == targetId);

            // FIX P2-1: resolve the target before disabling the camera; it may already be gone.
            if (target == null || target.Model == null || !target.Model.activeInHierarchy) // Unity's overloaded == also catches a destroyed object
            {
                Plugin.Log.LogWarning($"Cannot spectate player {targetId}: their NetPlayer is missing, inactive, or dead.");
                return;
            }

            var wasSpectating = isSpectating;
            SaveOriginalCamera();

            var playerCam = GameManager.Instance?.playerCamera;
            if (playerCam != null && playerCam.enabled)
            {
                playerCam.enabled = false;
            }

            targetIndex = eligible.IndexOf(target);
            targetConnectionId = target.ConnectionId;

            var playerModel = playerManager.GetAllPlayersExceptLocal().FirstOrDefault(p => p.ConnectionId == target.ConnectionId);
            if (playerModel != null)
            {
                targetPlayerName = playerModel.Name;
            }

            targetTransform = target.Model.transform;
            isSpectating = true;
            Mode = SpectateMode.FollowAlly;

            if (!wasSpectating)
            {
                if (GameManager.Instance?.playerCamera?.camera != null)
                {
                    var cameraEuler = GameManager.Instance.playerCamera.camera.transform.eulerAngles;
                    yaw = cameraEuler.y;
                    pitch = cameraEuler.x;
                    if (pitch > 180f) pitch -= 360f;
                    pitch = Mathf.Clamp(pitch, -80f, 80f);
                }
                else
                {
                    yaw = 0f;
                    pitch = 10f;
                }
            }

            hasLastPlayerRotation = false;
            currentZ = cameraDistance;
            smoothedTargetPosition = Vector3.zero;

            UpdateUI();
        }

        public void ResetToLocalPlayer()
        {
            isSpectating = false;
            Mode = SpectateMode.FollowAlly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            ghostPosition = Vector3.zero;
            hasLastPlayerRotation = false;

            lastPlayerRotation = Vector3.zero;
            wasLeftClickPressed = false;
            wasRightClickPressed = false;

            var hadSavedCamera = originalCameraState != null;
            RestoreOriginalCamera();
            Patches.Unity.MinimapCameraPatches.RestoreToLocalPlayer();

            var playerCam = GameManager.Instance?.playerCamera;
            if (playerCam != null)
            {
                playerCam.enabled = true;
                try
                {
                    if (GameManager.Instance?.player != null)
                    {
                        playerCam.MovePositionOnly();
                    }
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogWarning($"[revive-cam] MovePositionOnly threw during reset: {ex.Message}");
                }
            }

            if (hadSavedCamera && GameManager.Instance?.player != null && playerCam?.camera != null)
            {
                var player = GameManager.Instance.player;
                var camTrans = playerCam.camera.transform;
                var rigTrans = playerCam.transform;
                var sameTransform = camTrans == rigTrans;
                var parentName = camTrans.parent != null ? camTrans.parent.name : "<none>";
                var playerPos = player.transform.position;
                var camWorldPos = camTrans.position;
                var distToPlayer = Vector3.Distance(camWorldPos, playerPos);

                Plugin.Log.LogInfo(
                    $"[revive-cam] sameTransform={sameTransform}, parentName={parentName}, " +
                    $"camLocalPos={camTrans.localPosition}, camWorldPos={camWorldPos}, rigPos={rigTrans.position}, " +
                    $"playerPos={playerPos}, distToPlayer={distToPlayer:F2}, cameraState={playerCam.cameraState}, enabled={playerCam.enabled}.");

                if (!player.IsDead() && (synchronizationService?.HasNetplaySessionStarted() ?? false))
                {
                    if (verifyReviveCameraCoroutine != null)
                    {
                        CoroutineRunner.Instance.Stop(verifyReviveCameraCoroutine);
                    }
                    verifyReviveCameraCoroutine = CoroutineRunner.Instance.Run(VerifyReviveCameraAfterDelay());
                }
            }

            Reset();
        }

        private System.Collections.IEnumerator VerifyReviveCameraAfterDelay()
        {
            yield return new WaitForSecondsRealtime(1f);
            verifyReviveCameraCoroutine = null;

            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                yield break;
            }

            var player = GameManager.Instance?.player;
            var playerCam = GameManager.Instance?.playerCamera;
            if (player == null || player.IsDead() || playerCam == null || playerCam.camera == null || isSpectating)
            {
                yield break;
            }

            var camDistToPlayer = Vector3.Distance(playerCam.camera.transform.position, player.transform.position);
            Plugin.Log.LogInfo(
                $"[revive-cam] 1s check: camDistToPlayer={camDistToPlayer:F2}, cameraState={playerCam.cameraState}, enabled={playerCam.enabled}.");
        }

        public Transform GetCurrentTarget()
        {
            return targetTransform;
        }

        private void Reset()
        {
            isSpectating = false;
            Mode = SpectateMode.FollowAlly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            ghostPosition = Vector3.zero;
            lastPlayerRotation = Vector3.zero;
            hasLastPlayerRotation = false;
            smoothedTargetPosition = Vector3.zero;
            currentZ = cameraDistance;
            wasLeftClickPressed = false;
            wasRightClickPressed = false;
            deathMessageText = null;
            spectatorNameText = null;
            spectatorHintText = null;
            isUIInitialized = false;
            if (deathMessageUI != null) Destroy(deathMessageUI);
            if (spectatorInfoUI != null) Destroy(spectatorInfoUI);
            if (crosshairUI != null) Destroy(crosshairUI);
            deathMessageUI = null;
            spectatorInfoUI = null;
            crosshairUI = null;
        }

        public void StopFollowing()
        {
            isSpectating = false;
            Mode = SpectateMode.FollowAlly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            lastPlayerRotation = Vector3.zero;
            hasLastPlayerRotation = false;

            UpdateUI();
        }

        /// <summary>Camera collision distance, approximating the game's own function.</summary>
        private float GetSafeDistance(Vector3 targetPosition, Vector3 cameraDirection, float desiredDistance)
        {
            Ray ray = new(targetPosition, cameraDirection);
            int layerMask = ~GameManager.Instance.whatIsPlayer;

            RaycastHit[] hits = Il2CppFindHelper.RuntimeSphereCastAll(
                ray,
                cameraRadius,
                desiredDistance,
                layerMask
            );

            float closestDistance = desiredDistance;

            foreach (var hit in hits)
            {
                if (hit.collider == null) continue;

                GameObject obj = hit.collider.gameObject;

                if (obj.CompareTag("MainCamera")) continue;
                if (obj.CompareTag("Player")) continue;
                if (obj.CompareTag("CameraFade")) continue;
                if (obj.CompareTag("CameraIgnore")) continue;
                if (obj.CompareTag("Ignore")) continue;
                if (obj.CompareTag("Interactable")) continue;
                if (obj.GetComponentInChildren<Enemy>() != null) continue;
                if (hit.collider.isTrigger) continue;

                // e.g. the shield pickup.
                if (targetTransform != null && obj.transform.IsChildOf(targetTransform))
                {
                    continue;
                }

                if (hit.distance < closestDistance)
                {
                    closestDistance = hit.distance;
                }
            }

            return closestDistance;
        }

        private void RecoverFromDestroyedTarget()
        {
            var remaining = GetEligibleSpectateTargets();
            if (remaining.Count > 0)
            {
                Plugin.Log.LogWarning("Spectated player is gone; switching the spectator camera to another ally.");
                SwitchToTarget(remaining[0].ConnectionId);
                if (targetTransform != null)
                {
                    return;
                }
            }

            Plugin.Log.LogInfo("No eligible ally left to follow; detaching to Ghost Free-Fly.");
            var camPos = GameManager.Instance?.playerCamera?.camera?.transform.position
                ?? (smoothedTargetPosition != Vector3.zero ? smoothedTargetPosition : ghostPosition);
            Mode = SpectateMode.GhostFreeFly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            ghostPosition = camPos;
            UpdateUI();
        }

        private float ComputeSoftFloorY(Vector3 pos)
        {
            var probeOrigin = new Vector3(pos.x, pos.y + 2f, pos.z);
            if (Physics.Raycast(probeOrigin, Vector3.down, out var hit, 120f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            {
                return hit.point.y + 0.8f;
            }

            return Mathf.Max(ghostDeathOriginY - 25f, -50f);
        }

        public void Update()
        {
            if (!isSpectating) return;

            if (IsSpectatorInputBlocked(allowWhenDead: true))
            {
                hasLastPlayerRotation = false;
                wasLeftClickPressed = false;
                wasRightClickPressed = false;
                if (crosshairUI != null && crosshairUI.activeSelf)
                {
                    crosshairUI.SetActive(false);
                }
                return;
            }

            if (crosshairUI != null && !crosshairUI.activeSelf)
            {
                crosshairUI.SetActive(true);
            }

            if (Mode == SpectateMode.FollowAlly)
            {
                // FIX P2-1: the spectated peer can be destroyed or die with no notification.
                var targetModel = targetConnectionId != 0 ? playerManager?.GetPlayer(targetConnectionId) : null;
                if (targetTransform == null || !targetTransform.gameObject.activeInHierarchy || targetModel == null || targetModel.Hp == 0)
                {
                    RecoverFromDestroyedTarget();
                    return;
                }

                // WASD detaches smoothly back into Ghost Free-Fly at the current camera position.
                if (IsKeyHeld(KeyCode.W) || IsKeyHeld(KeyCode.A) || IsKeyHeld(KeyCode.S) || IsKeyHeld(KeyCode.D))
                {
                    var camPos = GameManager.Instance?.playerCamera?.camera?.transform.position;
                    ghostPosition = camPos.HasValue
                        ? camPos.Value
                        : (smoothedTargetPosition != Vector3.zero ? smoothedTargetPosition : targetTransform.position + Vector3.up * 3.5f);
                    Mode = SpectateMode.GhostFreeFly;
                    targetTransform = null;
                    targetConnectionId = 0;
                    targetPlayerName = "";
                    targetIndex = -1;
                    UpdateUI();
                }
            }

            if (Mode == SpectateMode.GhostFreeFly)
            {
                var moveDir = Vector3.zero;
                var rotation = Quaternion.Euler(pitch, yaw, 0f);

                if (IsKeyHeld(KeyCode.W)) moveDir += rotation * Vector3.forward;
                if (IsKeyHeld(KeyCode.S)) moveDir += rotation * Vector3.back;
                if (IsKeyHeld(KeyCode.D)) moveDir += rotation * Vector3.right;
                if (IsKeyHeld(KeyCode.A)) moveDir += rotation * Vector3.left;
                if (IsKeyHeld(KeyCode.Space)) moveDir += Vector3.up;
                if (IsKeyHeld(KeyCode.LeftControl)) moveDir += Vector3.down;

                if (moveDir.sqrMagnitude > 0.001f)
                {
                    moveDir.Normalize();
                    var baseSpeed = ModConfig.GhostFlySpeed != null ? ModConfig.GhostFlySpeed.Value : 28f;
                    var mult = IsKeyHeld(KeyCode.LeftShift) && ModConfig.GhostFastMultiplier != null
                        ? ModConfig.GhostFastMultiplier.Value
                        : 1f;
                    ghostPosition += moveDir * (baseSpeed * mult * Time.unscaledDeltaTime);
                    var minY = ComputeSoftFloorY(ghostPosition);
                    if (ghostPosition.y < minY)
                    {
                        ghostPosition.y = minY;
                    }
                }
            }

            bool isLeftClickPressed = IsKeyHeld(KeyCode.Mouse0);
            bool isRightClickPressed = IsKeyHeld(KeyCode.Mouse1);

            if (isLeftClickPressed && !wasLeftClickPressed)
            {
                PreviousPlayer();
            }
            else if (isRightClickPressed && !wasRightClickPressed)
            {
                NextPlayer();
            }

            wasLeftClickPressed = isLeftClickPressed;
            wasRightClickPressed = isRightClickPressed;
        }

        public void LateUpdate()
        {
            if (!isSpectating)
            {
                return;
            }

            if (GameManager.Instance?.playerCamera?.camera == null)
            {
                return;
            }

            var cameraTransform = GameManager.Instance.playerCamera.camera.transform;

            if (Mode == SpectateMode.GhostFreeFly)
            {
                cameraTransform.position = ghostPosition;
                cameraTransform.rotation = Quaternion.Euler(pitch, yaw, 0f);
                Patches.Unity.MinimapCameraPatches.FollowWorldPosition(ghostPosition);
                return;
            }

            if (targetTransform == null)
            {
                return;
            }

            Vector3 rawTargetPosition = targetTransform.position;
            rawTargetPosition.y += Plugin.PLAYER_FEET_OFFSET_Y + 2.5f;

            if (smoothedTargetPosition == Vector3.zero)
            {
                smoothedTargetPosition = rawTargetPosition;
            }
            else
            {
                float t = Mathf.Clamp01(Time.unscaledDeltaTime / positionSmoothSpeed);
                smoothedTargetPosition = Vector3.Lerp(smoothedTargetPosition, rawTargetPosition, t);
            }

            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 cameraDirection = rotation * Vector3.back;

            float safeDistance = GetSafeDistance(smoothedTargetPosition, cameraDirection, cameraDistance);

            float speed = Mathf.Clamp01(Time.unscaledDeltaTime * smoothSpeed);
            currentZ = Mathf.Lerp(currentZ, safeDistance, speed);

            Vector3 finalPosition = smoothedTargetPosition + cameraDirection * currentZ;

            cameraTransform.position = finalPosition;

            cameraTransform.LookAt(smoothedTargetPosition);

            Patches.Unity.MinimapCameraPatches.FollowSpectateTarget(targetTransform);
        }

        private void SaveOriginalCamera()
        {
            if (originalCameraState != null) return;

            var cam = GameManager.Instance?.playerCamera;
            if (cam == null || cam.camera == null) return;

            var camTransform = cam.camera.transform;
            var rigTransform = cam.transform;
            var savedState = cam.cameraState == PlayerCamera.ECameraState.Death
                ? PlayerCamera.ECameraState.Player3rd
                : cam.cameraState;

            originalCameraState = new CameraState
            {
                cameraLocalPosition = camTransform.localPosition,
                cameraLocalRotation = camTransform.localRotation,
                cameraWorldPosition = camTransform.position,
                cameraWorldRotation = camTransform.rotation,
                rigPosition = rigTransform.position,
                rigRotation = rigTransform.rotation,
                cameraState = savedState,
                currentZ = cam.currentZ,
                defaultZ = cam.defaultZ,
                cameraIsChildOfRig = camTransform != rigTransform,
            };
        }

        private void RestoreOriginalCamera()
        {
            if (originalCameraState == null) return;

            var state = originalCameraState;
            originalCameraState = null;

            var cam = GameManager.Instance?.playerCamera;
            if (cam == null || cam.camera == null) return;

            try
            {
                if (cam.deathCamera != null && cam.deathCamera.enabled)
                {
                    cam.HideDeathCamera();
                }
            }
            catch (System.Exception ex)
            {
                Plugin.Log.LogWarning($"[revive-cam] HideDeathCamera threw during restore: {ex.Message}");
            }

            var targetState = state.cameraState == PlayerCamera.ECameraState.Player1st
                ? PlayerCamera.ECameraState.Player1st
                : PlayerCamera.ECameraState.Player3rd;
            if (cam.cameraState != targetState)
            {
                try
                {
                    cam.SetCameraState(targetState);
                }
                catch (System.Exception ex)
                {
                    Plugin.Log.LogWarning($"[revive-cam] SetCameraState({targetState}) threw: {ex.Message}");
                }
            }

            if (state.cameraIsChildOfRig && cam.camera.transform != cam.transform)
            {
                cam.camera.transform.localPosition = state.cameraLocalPosition;
                cam.camera.transform.localRotation = state.cameraLocalRotation;
            }
            else if (GameManager.Instance?.player == null)
            {
                cam.camera.transform.position = state.cameraWorldPosition;
                cam.camera.transform.rotation = state.cameraWorldRotation;
            }

            var player = GameManager.Instance?.player;
            if (player != null)
            {
                Vector3 anchorPos;
                try
                {
                    anchorPos = cam.GetPlayerHeadPosition();
                }
                catch
                {
                    anchorPos = player.transform.position + new Vector3(0f, 2f, 0f);
                }

                cam.transform.position = anchorPos;
                if (cam.camera.transform == cam.transform)
                {
                    cam.transform.rotation = state.rigRotation;
                }
            }

            if (state.defaultZ > 0f)
            {
                cam.currentZ = state.defaultZ;
            }
            else if (state.currentZ > 0f)
            {
                cam.currentZ = state.currentZ;
            }

            cam.UpdateZoom();
        }
    }
}
