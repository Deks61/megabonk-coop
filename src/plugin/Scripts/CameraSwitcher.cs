using Assets.Scripts.Actors.Enemies;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;
using TMPro;
using UnityEngine;

namespace OmniBonk.Scripts
{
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
        private string targetPlayerName = "";
        private int targetIndex = -1;
        private bool isFollowingTarget = false;

        private float yaw = 0f;
        private float pitch = 10f;

        private Vector3 lastPlayerRotation = Vector3.zero;

        private Vector3 smoothedTargetPosition = Vector3.zero;

        private GameObject deathMessageUI;
        private GameObject spectatorInfoUI;
        private TextMeshProUGUI deathMessageText;
        private TextMeshProUGUI spectatorNameText;
        private TextMeshProUGUI spectatorHintText;

        public bool IsFollowingTarget => isFollowingTarget;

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
            spectatorHintText.text = "Left Click: Previous | Right Click: Next";
            spectatorHintText.fontSize = 24;
            spectatorHintText.color = new Color(1f, 1f, 1f, 0.7f);
            spectatorHintText.alignment = TextAlignmentOptions.Center;

            spectatorInfoUI.SetActive(false);
        }

        private void UpdateUI()
        {
            if (!isUIInitialized)
            {
                CreateUI();
                isUIInitialized = true;
            }

            if (isFollowingTarget)
            {
                deathMessageUI.SetActive(true);
                spectatorInfoUI.SetActive(true);

                int totalPlayers = playerManager.GetAllSpawnedNetPlayers().Count();
                spectatorNameText.text = $"Spectating: {targetPlayerName} ({targetIndex + 1}/{totalPlayers})";
            }
            else
            {
                deathMessageUI.SetActive(false);
                spectatorInfoUI.SetActive(false);
            }
        }

        private void AddRotation(float deltaYaw, float deltaPitch)
        {
            yaw += deltaYaw;
            pitch += deltaPitch;
            pitch = Mathf.Clamp(pitch, -80f, 80f);
        }

        public void UpdateFromPlayerRotation(Vector3 playerRotation)
        {
            float deltaYaw = playerRotation.y - lastPlayerRotation.y;
            float deltaPitch = playerRotation.x - lastPlayerRotation.x;

            if (deltaYaw > 180f) deltaYaw -= 360f;
            if (deltaYaw < -180f) deltaYaw += 360f;
            if (deltaPitch > 180f) deltaPitch -= 360f;
            if (deltaPitch < -180f) deltaPitch += 360f;

            AddRotation(deltaYaw, deltaPitch);

            lastPlayerRotation = playerRotation;
        }

        private void NextPlayer()
        {
            var allNetPlayers = playerManager.GetAllSpawnedNetPlayers().ToList();
            if (allNetPlayers.Count == 0) return;

            targetIndex++;
            if (targetIndex >= allNetPlayers.Count)
            {
                targetIndex = 0;
            }

            SwitchToTarget(allNetPlayers[targetIndex].ConnectionId);
        }

        private void PreviousPlayer()
        {
            var allNetPlayers = playerManager.GetAllSpawnedNetPlayers().ToList();
            if (allNetPlayers.Count == 0) return;

            targetIndex--;
            if (targetIndex < 0)
            {
                targetIndex = allNetPlayers.Count - 1;
            }

            SwitchToTarget(allNetPlayers[targetIndex].ConnectionId);
        }

        public void SwitchToTarget(uint targetId)
        {
            var allNetPlayers = playerManager.GetAllSpawnedNetPlayers().ToList();
            var target = allNetPlayers.FirstOrDefault(p => p.ConnectionId == targetId);

            // FIX P2-1: resolve the target before disabling the camera; it may already be gone.
            if (target == null || target.Model == null) // Unity's overloaded == also catches a destroyed object
            {
                Plugin.Log.LogWarning($"Cannot spectate player {targetId}: their NetPlayer is missing or already destroyed.");
                return;
            }

            SaveOriginalCamera();

            var playerCam = GameManager.Instance?.playerCamera;
            if (playerCam != null && playerCam.enabled)
            {
                playerCam.enabled = false;
            }

            targetIndex = allNetPlayers.IndexOf(target);

            var playerModel = playerManager.GetAllPlayersExceptLocal().FirstOrDefault(p => p.ConnectionId == target.ConnectionId);
            if (playerModel != null)
            {
                targetPlayerName = playerModel.Name;
            }

            targetTransform = target.Model.transform;
            isFollowingTarget = true;

            if (GameManager.Instance?.playerCamera?.camera != null)
            {
                var cameraEuler = GameManager.Instance.playerCamera.camera.transform.eulerAngles;
                yaw = cameraEuler.y;
                pitch = cameraEuler.x;
                if (pitch > 180f) pitch -= 360f;
            }
            else
            {
                yaw = 0f;
                pitch = 10f;
            }

            currentZ = cameraDistance;
            smoothedTargetPosition = Vector3.zero;

            UpdateUI();
        }

        public void ResetToLocalPlayer()
        {
            isFollowingTarget = false;
            targetTransform = null;
            targetPlayerName = "";
            targetIndex = -1;

            lastPlayerRotation = Vector3.zero;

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
            if (player == null || player.IsDead() || playerCam == null || playerCam.camera == null || isFollowingTarget)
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
            isFollowingTarget = false;
            targetTransform = null;
            targetPlayerName = "";
            targetIndex = -1;
            lastPlayerRotation = Vector3.zero;
            smoothedTargetPosition = Vector3.zero;
            currentZ = cameraDistance;
            deathMessageText = null;
            spectatorNameText = null;
            spectatorHintText = null;
            isUIInitialized = false;
            Destroy(deathMessageUI);
            Destroy(spectatorInfoUI);
        }

        public void StopFollowing()
        {
            isFollowingTarget = false;
            targetTransform = null;
            targetPlayerName = "";
            targetIndex = -1;
            lastPlayerRotation = Vector3.zero;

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
            var remaining = playerManager.GetAllSpawnedNetPlayers()
                .Where(p => p != null && p.Model != null)
                .ToList();

            if (remaining.Count == 0)
            {
                Plugin.Log.LogWarning("Spectated player is gone and no other player is left to follow; returning the camera to the local player.");
                ResetToLocalPlayer();
                return;
            }

            Plugin.Log.LogWarning("Spectated player is gone; switching the spectator camera to another player.");
            SwitchToTarget(remaining[0].ConnectionId);

            // SwitchToTarget may bail too; avoid re-warning every frame.
            if (targetTransform == null)
            {
                ResetToLocalPlayer();
            }
        }

        public void Update()
        {
            if (!isFollowingTarget) return;

            // FIX P2-1: the spectated peer can be destroyed with no notification (two racing disconnect paths).
            if (targetTransform == null) // Unity's overloaded == also catches a destroyed object
            {
                RecoverFromDestroyedTarget();
                return;
            }

            bool isLeftClickPressed = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)KeyCode.Mouse0);
            bool isRightClickPressed = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)KeyCode.Mouse1);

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
            if (!isFollowingTarget || targetTransform == null)
            {
                return;
            }

            if (GameManager.Instance?.playerCamera?.camera == null)
            {
                return;
            }

            var cameraTransform = GameManager.Instance.playerCamera.camera.transform;

            Vector3 rawTargetPosition = targetTransform.position;
            rawTargetPosition.y += Plugin.PLAYER_FEET_OFFSET_Y + 2.5f;

            if (smoothedTargetPosition == Vector3.zero)
            {
                smoothedTargetPosition = rawTargetPosition;
            }
            else
            {
                float t = Mathf.Clamp01(Time.deltaTime / positionSmoothSpeed);
                smoothedTargetPosition = Vector3.Lerp(smoothedTargetPosition, rawTargetPosition, t);
            }

            Quaternion rotation = Quaternion.Euler(pitch, yaw, 0f);
            Vector3 cameraDirection = rotation * Vector3.back;

            float safeDistance = GetSafeDistance(smoothedTargetPosition, cameraDirection, cameraDistance);

            float speed = Mathf.Clamp01(Time.deltaTime * smoothSpeed);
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
