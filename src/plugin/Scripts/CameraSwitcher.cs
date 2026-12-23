using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Utility;
using Il2CppInterop.Runtime.Attributes;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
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
        public Transform? cameraParent;
    }

    internal static class CameraSwitcherCoroutines
    {
        public static System.Collections.IEnumerator VerifyReviveCameraAfterDelay(
            ISynchronizationService? synchronizationService,
            Func<bool> isSpectating,
            Action onFinished)
        {
            yield return new WaitForSecondsRealtime(1f);
            onFinished?.Invoke();

            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                yield break;
            }

            var player = GameManager.Instance?.player;
            var playerCam = GameManager.Instance?.playerCamera;
            if (player == null || player.IsDead() || playerCam == null || playerCam.camera == null || isSpectating())
            {
                yield break;
            }

            var camDistToPlayer = Vector3.Distance(playerCam.camera.transform.position, player.transform.position);
            Plugin.Log.LogInfo(
                $"[revive-cam] 1s check: camDistToPlayer={camDistToPlayer:F2}, cameraState={playerCam.cameraState}, enabled={playerCam.enabled}.");
        }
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
        private int lastCameraInputFrame = -1;
        private int lastDirectMouseFrame = -1;
        private int lastEligibleCount = -1;
        private int lastDisplayIndex = -1;
        private bool hasLoggedSpectatorEntry = false;
        private bool hasLoggedInputSource = false;
        private bool hasLoggedGhostDetach = false;

        private static Func<string, float>? unityGetAxisRaw;
        private static bool unityGetAxisRawResolved = false;
        private static MethodInfo? physicsRaycastAll;
        private static bool physicsRaycastAllResolved = false;

        private Vector3 smoothedTargetPosition = Vector3.zero;

        private GameObject deathMessageUI;
        private GameObject spectatorInfoUI;
        private GameObject buybackInfoUI;
        private GameObject crosshairUI;
        private TextMeshProUGUI deathMessageText;
        private TextMeshProUGUI spectatorNameText;
        private TextMeshProUGUI spectatorHintText;
        private TextMeshProUGUI buybackInfoText;

        public bool IsSpectating => isSpectating;
        public static bool IsLocalSpectating => Plugin.Instance?.CameraSwitcher?.isSpectating ?? false;
        public static bool IsLocalPlayerDeadOrSpectating() => (GameManager.Instance?.player?.IsDead() is true) || IsLocalSpectating;
        public bool IsFollowingTarget => isSpectating && Mode == SpectateMode.FollowAlly;
        public bool IsGhostFreeFly => isSpectating && Mode == SpectateMode.GhostFreeFly;

        private IPlayerManagerService playerManager;
        private ISynchronizationService synchronizationService;
        private bool isUIInitialized = false;
        private Coroutine verifyReviveCameraCoroutine;

        private bool wasLeftClickPressed = false;
        private bool wasRightClickPressed = false;
        private bool wasBuybackKeyHeld = false;
        private float nextBuybackRefreshTime = 0f;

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
            deathRect.sizeDelta = new Vector2(900, 100);

            deathMessageText = deathMessageUI.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(deathMessageText);
            deathMessageText.text = "Вы погибли!";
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
            spectatorRect.sizeDelta = new Vector2(1150, 120);

            GameObject nameTextObj = new GameObject("PlayerName");
            nameTextObj.transform.SetParent(spectatorInfoUI.transform, false);

            var nameRect = nameTextObj.AddComponent<RectTransform>();
            nameRect.anchorMin = new Vector2(0, 1f);
            nameRect.anchorMax = new Vector2(1f, 1f);
            nameRect.pivot = new Vector2(0.5f, 1f);
            nameRect.anchoredPosition = new Vector2(0, -20);
            nameRect.sizeDelta = new Vector2(0, 50);

            spectatorNameText = nameTextObj.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(spectatorNameText);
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
            UiFontHelper.ApplyGameFont(spectatorHintText);
            spectatorHintText.text = "WASD: свободный полёт | ЛКМ/ПКМ: сменить союзника | СКМ/G: пинг";
            spectatorHintText.fontSize = 20;
            spectatorHintText.color = new Color(1f, 1f, 1f, 0.75f);
            spectatorHintText.alignment = TextAlignmentOptions.Center;

            spectatorInfoUI.SetActive(false);

            buybackInfoUI = new GameObject("BuybackInfo");
            buybackInfoUI.transform.SetParent(canvasParent, false);

            var buybackRect = buybackInfoUI.AddComponent<RectTransform>();
            buybackRect.anchorMin = new Vector2(0.5f, 0f);
            buybackRect.anchorMax = new Vector2(0.5f, 0f);
            buybackRect.pivot = new Vector2(0.5f, 0f);
            buybackRect.anchoredPosition = new Vector2(0f, 130f);
            buybackRect.sizeDelta = new Vector2(1150f, 44f);

            buybackInfoText = buybackInfoUI.AddComponent<TextMeshProUGUI>();
            UiFontHelper.ApplyGameFont(buybackInfoText);
            buybackInfoText.fontSize = 26f;
            buybackInfoText.fontStyle = FontStyles.Bold;
            buybackInfoText.color = Color.white;
            buybackInfoText.alignment = TextAlignmentOptions.Center;
            buybackInfoText.raycastTarget = false;
            buybackInfoUI.SetActive(false);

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
                if (buybackInfoUI != null)
                {
                    buybackInfoUI.SetActive(true);
                    UpdateBuybackDisplay();
                }
                if (crosshairUI != null)
                {
                    crosshairUI.SetActive(!IsSpectatorInputBlocked(allowWhenDead: true));
                }

                if (Mode == SpectateMode.GhostFreeFly)
                {
                    lastEligibleCount = GetEligibleSpectateTargets().Count;
                    lastDisplayIndex = -1;
                    spectatorNameText.text = "Свободный полёт";
                    spectatorHintText.text = "WASD: полёт | Пробел/Ctrl: вверх/вниз | Shift: ускорение | ЛКМ/ПКМ: союзник | СКМ/G: пинг";
                }
                else
                {
                    var eligible = GetEligibleSpectateTargets();
                    int totalPlayers = eligible.Count;
                    if (targetConnectionId != 0)
                    {
                        int liveIndex = FindTargetIndex(eligible, targetConnectionId);
                        if (liveIndex >= 0)
                        {
                            targetIndex = liveIndex;
                        }
                    }

                    var displayIndex = totalPlayers > 0 ? Mathf.Clamp(targetIndex + 1, 1, totalPlayers) : 0;
                    lastEligibleCount = totalPlayers;
                    lastDisplayIndex = displayIndex;
                    spectatorNameText.text = $"Наблюдение: {targetPlayerName} ({displayIndex}/{totalPlayers})";
                    spectatorHintText.text = "ЛКМ/ПКМ: сменить союзника | WASD: свободный полёт | СКМ/G: пинг";
                }
            }
            else
            {
                deathMessageUI.SetActive(false);
                spectatorInfoUI.SetActive(false);
                if (buybackInfoUI != null)
                {
                    buybackInfoUI.SetActive(false);
                }
                if (crosshairUI != null)
                {
                    crosshairUI.SetActive(false);
                }
            }
        }

        [HideFromIl2Cpp]
        public static bool IsDeathScreenVisible(DeathScreen? deathScreen)
        {
            if (deathScreen == null)
            {
                return false;
            }

            if (deathScreen.canvasGroup != null && deathScreen.canvasGroup.gameObject.activeInHierarchy)
            {
                return true;
            }

            if (deathScreen.deadUiWindow != null && deathScreen.deadUiWindow.activeInHierarchy)
            {
                return true;
            }

            if (deathScreen.blocksUi != null && deathScreen.blocksUi.gameObject.activeInHierarchy)
            {
                return true;
            }

            if (deathScreen.victoryScreen != null && deathScreen.victoryScreen.activeInHierarchy)
            {
                return true;
            }

            if (deathScreen.statsWindow != null && deathScreen.statsWindow.activeInHierarchy)
            {
                return true;
            }

            return false;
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

                if (IsDeathScreenVisible(uiManager.deathScreen))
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

        private static float GetMouseAxisRaw(string axisName, string rewiredFallback)
        {
            if (!unityGetAxisRawResolved)
            {
                unityGetAxisRawResolved = true;
                try
                {
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        var inputType = asm.GetType("UnityEngine.Input", throwOnError: false);
                        if (inputType == null)
                        {
                            continue;
                        }

                        var method = inputType.GetMethod(
                            "GetAxisRaw",
                            BindingFlags.Public | BindingFlags.Static,
                            null,
                            new[] { typeof(string) },
                            null);
                        if (method != null && method.ReturnType == typeof(float))
                        {
                            unityGetAxisRaw = (Func<string, float>)Delegate.CreateDelegate(typeof(Func<string, float>), method);
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[spectator-cam] Failed to bind UnityEngine.Input.GetAxisRaw: {ex.Message}");
                }
            }

            if (unityGetAxisRaw != null)
            {
                try
                {
                    return unityGetAxisRaw(axisName);
                }
                catch
                {
                    unityGetAxisRaw = null;
                }
            }

            try
            {
                return string.IsNullOrEmpty(rewiredFallback) ? 0f : MyInputManager.GetAxis(rewiredFallback);
            }
            catch
            {
                return 0f;
            }
        }

        [HideFromIl2Cpp]
        private void ApplyDirectMouseLook()
        {
            if (Cursor.lockState != CursorLockMode.Locked)
            {
                return;
            }

            float baseSens = 2f;
            float invertX = 1f;
            float invertY = 1f;
            try
            {
                var ctrl = SaveManager.Instance?.config?.cfControlSettings;
                if (ctrl != null)
                {
                    if (ctrl.sensitivity > 0.01f)
                    {
                        baseSens = ctrl.sensitivity > 10f ? ctrl.sensitivity * 0.05f : ctrl.sensitivity * 2f;
                    }

                    if (ctrl.inverted_horizontal_axis != 0) invertX = -1f;
                    if (ctrl.inverted_vertical_axis != 0) invertY = -1f;
                }
            }
            catch
            {
                // Keep default spectator sensitivity if settings cannot be read.
            }

            float mouseX = GetMouseAxisRaw("Mouse X", MyInputManager.LookHorizontal);
            float mouseY = GetMouseAxisRaw("Mouse Y", MyInputManager.LookVertical);
            if (Mathf.Abs(mouseX) > 0.0001f || Mathf.Abs(mouseY) > 0.0001f)
            {
                AddRotation(mouseX * baseSens * invertX, -mouseY * baseSens * invertY);
                lastDirectMouseFrame = Time.frameCount;
                if (!hasLoggedInputSource)
                {
                    hasLoggedInputSource = true;
                    Plugin.Log.LogInfo(
                        $"[spectator-cam] Input source=DirectMouseLook (blocked={IsSpectatorInputBlocked(allowWhenDead: true)}, cursorLock={Cursor.lockState}, lastCameraInputFrame={lastCameraInputFrame}, frame={Time.frameCount}).");
                }
            }
        }

        public void UpdateFromPlayerRotation(Vector3 playerRotation)
        {
            int frame = Time.frameCount;
            lastCameraInputFrame = frame;

            if (!hasLastPlayerRotation || lastDirectMouseFrame == frame)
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
            if (!hasLoggedInputSource && (Mathf.Abs(deltaYaw) > 0.0001f || Mathf.Abs(deltaPitch) > 0.0001f))
            {
                hasLoggedInputSource = true;
                Plugin.Log.LogInfo(
                    $"[spectator-cam] Input source=CameraInput_Prefix (blocked={IsSpectatorInputBlocked(allowWhenDead: true)}, cursorLock={Cursor.lockState}, frame={frame}).");
            }

            lastPlayerRotation = playerRotation;
        }

        [HideFromIl2Cpp]
        private static int FindTargetIndex(List<NetPlayer.NetPlayer> eligible, uint connectionId)
        {
            for (int i = 0; i < eligible.Count; i++)
            {
                if (eligible[i].ConnectionId == connectionId)
                {
                    return i;
                }
            }

            return -1;
        }

        [HideFromIl2Cpp]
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

        public static void EnterSpectatorOnDeath(Vector3 deathOrigin)
        {
            var switcher = Plugin.Instance?.CameraSwitcher;
            if (switcher == null || switcher.isSpectating)
            {
                return;
            }

            var eligible = switcher.GetEligibleSpectateTargets();
            if (eligible.Count > 0)
            {
                switcher.SwitchToNextAlivePlayer();
                if (switcher.isSpectating)
                {
                    return;
                }
            }

            switcher.SwitchToGhostMode(deathOrigin);
        }

        [HideFromIl2Cpp]
        public void SwitchToNextAlivePlayer()
        {
            NextPlayer();
        }

        [HideFromIl2Cpp]
        private void LogSpectatorEntryDiagnostics(PlayerCamera? playerCam)
        {
            if (hasLoggedSpectatorEntry)
            {
                return;
            }

            hasLoggedSpectatorEntry = true;
            var deathScreenVisible = IsDeathScreenVisible(UiManager.Instance?.deathScreen);
            var blocked = IsSpectatorInputBlocked(allowWhenDead: true);
            var camState = playerCam != null ? playerCam.cameraState.ToString() : "<null>";
            var activeWin = WindowManager.activeWindow != null ? WindowManager.activeWindow.name : "<none>";
            Plugin.Log.LogInfo(
                $"[spectator-cam] Entered spectator mode={Mode}, IsSpectatorInputBlocked={blocked}, deathScreenVisible={deathScreenVisible}, Cursor.lockState={Cursor.lockState}, Cursor.visible={Cursor.visible}, cameraState={camState}, activeWindow={activeWin}.");
        }

        [HideFromIl2Cpp]
        private static void PrepareCameraForSpectator(PlayerCamera? playerCam)
        {
            if (playerCam != null)
            {
                if (playerCam.cameraState == PlayerCamera.ECameraState.Death)
                {
                    try
                    {
                        playerCam.SetCameraState(PlayerCamera.ECameraState.Player3rd);
                    }
                    catch (Exception ex)
                    {
                        Plugin.Log.LogWarning($"[spectator-cam] SetCameraState(Player3rd) threw: {ex.Message}");
                    }

                    if (playerCam.cameraState == PlayerCamera.ECameraState.Death)
                    {
                        playerCam.cameraState = PlayerCamera.ECameraState.Player3rd;
                    }
                }

                if (playerCam.enabled)
                {
                    playerCam.enabled = false;
                }

                try
                {
                    playerCam.HideDeathCamera();
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[spectator-cam] HideDeathCamera threw: {ex.Message}");
                }

                try
                {
                    if (playerCam.deathCamera != null)
                    {
                        playerCam.deathCamera.enabled = false;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[spectator-cam] Disabling deathCamera threw: {ex.Message}");
                }

                if (playerCam.camera != null)
                {
                    var camTransform = playerCam.camera.transform;
                    if (camTransform.parent != null)
                    {
                        camTransform.SetParent(null, worldPositionStays: true);
                    }
                }
            }

            if (!IsSpectatorInputBlocked(allowWhenDead: true) && WindowManager.activeWindow == null)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        public void SwitchToGhostMode(Vector3 deathOrigin)
        {
            var wasSpectating = isSpectating;

            SaveOriginalCamera();

            var playerCam = GameManager.Instance?.playerCamera;
            PrepareCameraForSpectator(playerCam);

            isSpectating = true;
            Mode = SpectateMode.GhostFreeFly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            smoothedTargetPosition = Vector3.zero;
            hasLastPlayerRotation = false;
            lastCameraInputFrame = -1;
            lastDirectMouseFrame = -1;

            ghostDeathOriginY = deathOrigin.y;
            ghostPosition = deathOrigin + Vector3.up * 3.5f;

            if (!wasSpectating)
            {
                hasLoggedSpectatorEntry = false;
                hasLoggedInputSource = false;
                hasLoggedGhostDetach = false;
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

                LogSpectatorEntryDiagnostics(playerCam);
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
            PrepareCameraForSpectator(playerCam);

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
                ghostDeathOriginY = target.Model.transform.position.y;
                hasLoggedSpectatorEntry = false;
                hasLoggedInputSource = false;
                hasLoggedGhostDetach = false;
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

                LogSpectatorEntryDiagnostics(playerCam);
            }

            hasLastPlayerRotation = false;
            lastCameraInputFrame = -1;
            lastDirectMouseFrame = -1;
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
            hasLoggedGhostDetach = false;

            lastPlayerRotation = Vector3.zero;
            wasLeftClickPressed = false;
            wasRightClickPressed = false;
            wasBuybackKeyHeld = false;
            nextBuybackRefreshTime = 0f;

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
                    verifyReviveCameraCoroutine = CoroutineRunner.Instance.Run(
                        CameraSwitcherCoroutines.VerifyReviveCameraAfterDelay(
                            synchronizationService,
                            () => isSpectating,
                            () => verifyReviveCameraCoroutine = null));
                }
            }

            Reset();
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
            lastCameraInputFrame = -1;
            lastDirectMouseFrame = -1;
            lastEligibleCount = -1;
            lastDisplayIndex = -1;
            hasLoggedSpectatorEntry = false;
            hasLoggedInputSource = false;
            hasLoggedGhostDetach = false;
            smoothedTargetPosition = Vector3.zero;
            currentZ = cameraDistance;
            wasLeftClickPressed = false;
            wasRightClickPressed = false;
            wasBuybackKeyHeld = false;
            nextBuybackRefreshTime = 0f;
            deathMessageText = null;
            spectatorNameText = null;
            spectatorHintText = null;
            buybackInfoText = null;
            isUIInitialized = false;
            if (deathMessageUI != null) Destroy(deathMessageUI);
            if (spectatorInfoUI != null) Destroy(spectatorInfoUI);
            if (buybackInfoUI != null) Destroy(buybackInfoUI);
            if (crosshairUI != null) Destroy(crosshairUI);
            deathMessageUI = null;
            spectatorInfoUI = null;
            buybackInfoUI = null;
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
            hasLoggedGhostDetach = false;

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
            ghostDeathOriginY = targetTransform != null ? targetTransform.position.y : camPos.y - 3.5f;
            Mode = SpectateMode.GhostFreeFly;
            targetTransform = null;
            targetConnectionId = 0;
            targetPlayerName = "";
            targetIndex = -1;
            ghostPosition = camPos;
            LogGhostDetachIfNeeded();
            UpdateUI();
        }

        [HideFromIl2Cpp]
        private void LogGhostDetachIfNeeded()
        {
            if (hasLoggedGhostDetach)
            {
                return;
            }

            hasLoggedGhostDetach = true;
            var gm = GameManager.Instance;
            int groundMask = gm != null ? gm.whatIsGround.value : 0;
            Plugin.Log.LogInfo(
                $"[spectator-cam] Detached to GhostFreeFly pos={ghostPosition} pitch={pitch:F1} yaw={yaw:F1} originY={ghostDeathOriginY:F2} groundMask=0x{groundMask:X}");
        }

        [HideFromIl2Cpp]
        private static bool IsIgnoredFloorCollider(Collider? collider)
        {
            if (collider == null || collider.isTrigger)
            {
                return true;
            }

            var obj = collider.gameObject;
            if (obj == null)
            {
                return true;
            }

            if (obj.CompareTag("MainCamera")
                || obj.CompareTag("CameraFade")
                || obj.CompareTag("CameraIgnore")
                || obj.CompareTag("Ignore")
                || obj.CompareTag("Player")
                || obj.CompareTag("Interactable")
                || string.Equals(obj.tag, "Enemy", StringComparison.Ordinal))
            {
                return true;
            }

            if (obj.GetComponentInChildren<Enemy>() != null)
            {
                return true;
            }

            return false;
        }

        [HideFromIl2Cpp]
        private static bool TryFindHighestGroundHit(Vector3 probeOrigin, float maxDistance, float maxHitY, int groundMask, out float bestHitY)
        {
            bestHitY = float.NegativeInfinity;

            if (!physicsRaycastAllResolved)
            {
                physicsRaycastAllResolved = true;
                physicsRaycastAll = typeof(Physics).GetMethod(
                    "RaycastAll",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(Vector3), typeof(Vector3), typeof(float), typeof(int), typeof(QueryTriggerInteraction) },
                    null);
                if (physicsRaycastAll == null)
                {
                    Plugin.Log.LogWarning("[spectator-cam] Could not resolve Physics.RaycastAll; falling back to Physics.Raycast.");
                }
            }

            if (physicsRaycastAll != null)
            {
                try
                {
                    var result = physicsRaycastAll.Invoke(
                        null,
                        new object[] { probeOrigin, Vector3.down, maxDistance, groundMask, QueryTriggerInteraction.Ignore });

                    if (result is Il2CppArrayBase<RaycastHit> il2CppHits)
                    {
                        for (int i = 0; i < il2CppHits.Length; i++)
                        {
                            var hit = il2CppHits[i];
                            if (hit.normal.y <= 0.5f || hit.point.y > maxHitY) continue;
                            if (IsIgnoredFloorCollider(hit.collider)) continue;
                            if (hit.point.y > bestHitY) bestHitY = hit.point.y;
                        }
                        return bestHitY > float.NegativeInfinity;
                    }

                    if (result is RaycastHit[] managedHits)
                    {
                        for (int i = 0; i < managedHits.Length; i++)
                        {
                            var hit = managedHits[i];
                            if (hit.normal.y <= 0.5f || hit.point.y > maxHitY) continue;
                            if (IsIgnoredFloorCollider(hit.collider)) continue;
                            if (hit.point.y > bestHitY) bestHitY = hit.point.y;
                        }
                        return bestHitY > float.NegativeInfinity;
                    }
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"[spectator-cam] Physics.RaycastAll failed; falling back to Physics.Raycast: {ex.Message}");
                    physicsRaycastAll = null;
                }
            }

            if (Physics.Raycast(probeOrigin, Vector3.down, out var singleHit, maxDistance, groundMask, QueryTriggerInteraction.Ignore)
                && singleHit.normal.y > 0.5f
                && singleHit.point.y <= maxHitY
                && !IsIgnoredFloorCollider(singleHit.collider))
            {
                bestHitY = singleHit.point.y;
                return true;
            }

            return false;
        }

        [HideFromIl2Cpp]
        private float ComputeSoftFloorY(Vector3 pos, float prevY)
        {
            var gm = GameManager.Instance;
            int groundMask = gm != null ? gm.whatIsGround.value : 0;
            if (groundMask != 0)
            {
                float referenceY = pos.y < prevY ? prevY : pos.y;
                float probeY = pos.y < prevY ? prevY + 0.05f : pos.y + 0.15f;
                float maxDistance = 120f + Mathf.Max(0f, probeY - pos.y);
                var probeOrigin = new Vector3(pos.x, probeY, pos.z);
                if (TryFindHighestGroundHit(probeOrigin, maxDistance, referenceY + 0.05f, groundMask, out var bestHitY))
                {
                    // Never launch the camera upward above its pre-move height.
                    return Mathf.Min(bestHitY + 0.8f, prevY);
                }
            }

            float fallbackMinY = ghostDeathOriginY < -25f
                ? ghostDeathOriginY - 25f
                : Mathf.Max(ghostDeathOriginY - 25f, -50f);
            return fallbackMinY <= prevY ? fallbackMinY : float.NegativeInfinity;
        }

        [HideFromIl2Cpp]
        private void UpdateBuybackDisplay()
        {
            if (buybackInfoUI == null || buybackInfoText == null || synchronizationService == null)
            {
                return;
            }

            var info = synchronizationService.GetLocalBuybackInfo();
            var key = ModConfig.ParseKeyCode(ModConfig.BuybackKey, KeyCode.B);

            if (!info.HasLivingAlly)
            {
                buybackInfoText.text = "Выкуп недоступен (нет живых союзников)";
                buybackInfoText.color = new Color(0.75f, 0.75f, 0.75f, 0.85f);
            }
            else if (info.IsPending)
            {
                buybackInfoText.text = $"Выкуп... ({info.Cost} золота)";
                buybackInfoText.color = new Color(1f, 0.85f, 0.35f, 0.95f);
            }
            else if (info.CanBuyback)
            {
                buybackInfoText.text = $"[{key}] Выкупиться за {info.Cost} золота (у вас: {info.CurrentGold})";
                buybackInfoText.color = new Color(0.45f, 1f, 0.55f, 1f);
            }
            else
            {
                int missing = Mathf.Max(0, info.Cost - info.CurrentGold);
                buybackInfoText.text = $"Выкуп: {info.Cost} золота (не хватает {missing})";
                buybackInfoText.color = new Color(0.95f, 0.5f, 0.35f, 0.9f);
            }
        }

        [HideFromIl2Cpp]
        private void PollBuybackInput()
        {
            if (Time.unscaledTime >= nextBuybackRefreshTime)
            {
                nextBuybackRefreshTime = Time.unscaledTime + 0.25f;
                UpdateBuybackDisplay();
            }

            var buybackKey = ModConfig.ParseKeyCode(ModConfig.BuybackKey, KeyCode.B);
            bool isBuybackKeyHeld = buybackKey != KeyCode.None && IsKeyHeld(buybackKey);

            if (isBuybackKeyHeld && !wasBuybackKeyHeld && !Patches.CustomMusicPatchState.IsTypingInTextInput())
            {
                if (synchronizationService != null && synchronizationService.TryRequestLocalBuyback())
                {
                    nextBuybackRefreshTime = Time.unscaledTime + 0.25f;
                    UpdateBuybackDisplay();
                }
            }

            wasBuybackKeyHeld = isBuybackKeyHeld;
        }

        public void Update()
        {
            if (!isSpectating) return;

            if (IsSpectatorInputBlocked(allowWhenDead: true))
            {
                hasLastPlayerRotation = false;
                lastCameraInputFrame = -1;
                lastDirectMouseFrame = -1;
                wasLeftClickPressed = false;
                wasRightClickPressed = false;
                wasBuybackKeyHeld = false;
                if (crosshairUI != null && crosshairUI.activeSelf)
                {
                    crosshairUI.SetActive(false);
                }
                return;
            }

            PollBuybackInput();

            if (lastCameraInputFrame != Time.frameCount)
            {
                ApplyDirectMouseLook();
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

                var eligible = GetEligibleSpectateTargets();
                int liveIndex = FindTargetIndex(eligible, targetConnectionId);
                if (liveIndex >= 0)
                {
                    targetIndex = liveIndex;
                }

                if (eligible.Count != lastEligibleCount || (liveIndex >= 0 && liveIndex + 1 != lastDisplayIndex))
                {
                    UpdateUI();
                }

                // WASD detaches smoothly back into Ghost Free-Fly at the current camera position.
                if (IsKeyHeld(KeyCode.W) || IsKeyHeld(KeyCode.A) || IsKeyHeld(KeyCode.S) || IsKeyHeld(KeyCode.D))
                {
                    var camPos = GameManager.Instance?.playerCamera?.camera?.transform.position;
                    ghostPosition = camPos.HasValue
                        ? camPos.Value
                        : (smoothedTargetPosition != Vector3.zero ? smoothedTargetPosition : targetTransform.position + Vector3.up * 3.5f);
                    ghostDeathOriginY = targetTransform != null ? targetTransform.position.y : ghostPosition.y - 3.5f;
                    Mode = SpectateMode.GhostFreeFly;
                    targetTransform = null;
                    targetConnectionId = 0;
                    targetPlayerName = "";
                    targetIndex = -1;
                    LogGhostDetachIfNeeded();
                    UpdateUI();
                }
            }

            if (Mode == SpectateMode.GhostFreeFly)
            {
                var moveDir = Vector3.zero;
                var lookRotation = Quaternion.Euler(pitch, yaw, 0f);
                var flatRotation = Quaternion.Euler(0f, yaw, 0f);

                if (IsKeyHeld(KeyCode.W)) moveDir += lookRotation * Vector3.forward;
                if (IsKeyHeld(KeyCode.S)) moveDir += lookRotation * Vector3.back;
                if (IsKeyHeld(KeyCode.D)) moveDir += flatRotation * Vector3.right;
                if (IsKeyHeld(KeyCode.A)) moveDir += flatRotation * Vector3.left;
                if (IsKeyHeld(KeyCode.Space)) moveDir += Vector3.up;
                if (IsKeyHeld(KeyCode.LeftControl)) moveDir += Vector3.down;

                if (moveDir.sqrMagnitude > 0.001f)
                {
                    moveDir.Normalize();
                    var prevY = ghostPosition.y;
                    var baseSpeed = ModConfig.GhostFlySpeed != null ? ModConfig.GhostFlySpeed.Value : 28f;
                    var mult = IsKeyHeld(KeyCode.LeftShift) && ModConfig.GhostFastMultiplier != null
                        ? ModConfig.GhostFastMultiplier.Value
                        : 1f;
                    ghostPosition += moveDir * (baseSpeed * mult * Time.unscaledDeltaTime);
                    if (moveDir.y <= 0f)
                    {
                        var minY = ComputeSoftFloorY(ghostPosition, prevY);
                        if (minY <= prevY && ghostPosition.y < minY)
                        {
                            ghostPosition.y = minY;
                        }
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
                cameraParent = camTransform.parent,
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

            var camTransform = cam.camera.transform;
            if (state.cameraParent != null && camTransform != state.cameraParent && camTransform.parent != state.cameraParent)
            {
                camTransform.SetParent(state.cameraParent, worldPositionStays: false);
            }

            if (state.cameraIsChildOfRig && camTransform != cam.transform)
            {
                camTransform.localPosition = state.cameraLocalPosition;
                camTransform.localRotation = state.cameraLocalRotation;
            }
            else if (GameManager.Instance?.player == null)
            {
                camTransform.position = state.cameraWorldPosition;
                camTransform.rotation = state.cameraWorldRotation;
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
