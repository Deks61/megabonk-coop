using Assets.Scripts.Actors.Player;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Messages;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Services;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;

namespace OmniBonk.Helpers
{
    /// <summary>
    /// Keeps the local player visually invisible, invulnerable, and untargetable by enemies
    /// for the full duration any upgrade/chest/reward UI is open, plus a 1s grace period on close.
    /// Singleplayer is untouched (gated on HasNetplaySessionStarted).
    /// </summary>
    internal static class RewardStealthHelper
    {
        private const float GRACE_SECONDS = 1.0f;

        private static readonly HashSet<string> activeWindows = [];
        private static readonly Dictionary<string, GameObject> trackedWindowObjects = [];
        private static readonly List<Renderer> hiddenRenderers = [];
        private static readonly List<string> staleKeysBuffer = [];
        private static readonly HashSet<uint> remoteStealthedPlayers = [];
        private static readonly object remoteStealthLock = new();

        private static bool isStealthed;
        private static bool inGracePeriod;
        private static Coroutine activeCoroutine;
        private static TextMeshProUGUI statusText;

        private static ISynchronizationService SyncService => Plugin.Services?.GetService<ISynchronizationService>();
        private static IPlayerManagerService PlayerManager => Plugin.Services?.GetService<IPlayerManagerService>();
        private static IEnemyManagerService EnemyManager => Plugin.Services?.GetService<IEnemyManagerService>();
        private static INetTransport NetTransport => Plugin.Services?.GetService<INetTransport>();

        internal static bool IsLocalPlayerStealthed => isStealthed;

        internal static bool IsPlayerStealthed(uint connectionId, IPlayerManagerService pm)
        {
            if (isStealthed && pm != null && pm.IsLocalConnectionId(connectionId))
            {
                return true;
            }

            lock (remoteStealthLock)
            {
                return remoteStealthedPlayers.Contains(connectionId);
            }
        }

        internal static bool HasAnyVisibleAlivePlayer(IPlayerManagerService pm)
        {
            if (pm == null)
            {
                return false;
            }

            foreach (var p in pm.GetAllPlayersAliveNonAlloc())
            {
                if (!IsPlayerStealthed(p.ConnectionId, pm))
                {
                    return true;
                }
            }

            return false;
        }

        internal static void SetRemotePlayerStealth(uint connectionId, bool stealthed)
        {
            if (PlayerManager?.IsLocalConnectionId(connectionId) == true)
            {
                return;
            }

            lock (remoteStealthLock)
            {
                if (stealthed)
                {
                    remoteStealthedPlayers.Add(connectionId);
                }
                else
                {
                    remoteStealthedPlayers.Remove(connectionId);
                }
            }

            if (SyncService?.IsServerMode() == true && stealthed)
            {
                RetargetEnemiesAwayFromPlayer(connectionId);
            }
        }

        internal static void ClearRemotePlayerStealth(uint connectionId)
        {
            lock (remoteStealthLock)
            {
                remoteStealthedPlayers.Remove(connectionId);
            }
        }

        internal static void ClearAllRemoteStealth()
        {
            lock (remoteStealthLock)
            {
                remoteStealthedPlayers.Clear();
            }
        }

        internal static void Enter(string key, GameObject windowObject, Transform uiParentForText)
        {
            var sync = SyncService;
            if (sync == null || !sync.HasNetplaySessionStarted())
            {
                return;
            }

            var player = GameManager.Instance?.player;
            if (player == null || player.IsDead())
            {
                return;
            }

            activeWindows.Add(key);
            if (windowObject != null)
            {
                trackedWindowObjects[key] = windowObject;
            }
            else
            {
                trackedWindowObjects.Remove(key);
            }

            if (activeCoroutine != null)
            {
                CoroutineRunner.Instance.Stop(activeCoroutine);
                activeCoroutine = null;
            }

            inGracePeriod = false;

            if (!isStealthed)
            {
                ApplyStealth(player, key);
            }

            UpdateStatusText("Невидим и неуязвим", Color.cyan, uiParentForText);
            activeCoroutine = CoroutineRunner.Instance.Run(WatchdogRoutine());
        }

        internal static void Exit(string key)
        {
            activeWindows.Remove(key);
            trackedWindowObjects.Remove(key);

            if (!isStealthed || activeWindows.Count > 0 || inGracePeriod)
            {
                return;
            }

            StartGraceExit();
        }

        internal static void ResetAll()
        {
            ForceClear(notifyPeers: false);
            ClearAllRemoteStealth();
        }

        internal static void ForceClear(bool notifyPeers = true)
        {
            if (activeCoroutine != null)
            {
                try
                {
                    CoroutineRunner.Instance.Stop(activeCoroutine);
                }
                catch
                {
                    // CoroutineRunner may be torn down on quit.
                }

                activeCoroutine = null;
            }

            activeWindows.Clear();
            trackedWindowObjects.Clear();

            var wasStealthed = isStealthed;
            RestoreVisibilityAndVulnerability(notifyPeers);
            if (wasStealthed)
            {
                Plugin.Log.LogInfo("[stealth] Local player stealth force-cleared.");
            }
        }

        private static void ApplyStealth(MyPlayer player, string key)
        {
            var transitioned = !isStealthed;
            isStealthed = true;
            Plugin.Instance.IS_MANUAL_INVINCIBLE = true;
            player.isTeleporting = true;

            HidePlayerRenderers(player);

            try
            {
                Plugin.Instance.NetPlayersDisplayer?.Hide();
            }
            catch
            {
                // Ignore HUD helper errors if UI isn't initialized yet.
            }

            if (transitioned)
            {
                NotifyLocalStealthChanged(true);
            }

            if (SyncService?.IsServerMode() == true && PlayerManager?.GetLocalPlayer() is { } localPlayer)
            {
                RetargetEnemiesAwayFromPlayer(localPlayer.ConnectionId);
            }

            Plugin.Log.LogInfo($"[stealth] Local player became invisible ({key}).");
        }

        private static void HidePlayerRenderers(MyPlayer player)
        {
            hiddenRenderers.Clear();
            var rendererObj = player.playerRenderer != null ? player.playerRenderer.gameObject : null;
            if (rendererObj == null)
            {
                return;
            }

            try
            {
                var renderers = Il2CppFindHelper.RuntimeGetComponentsInChildren<Renderer>(rendererObj, true);
                foreach (var r in renderers)
                {
                    if (r != null && r.enabled)
                    {
                        hiddenRenderers.Add(r);
                        r.enabled = false;
                    }
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[stealth] Failed to hide player renderers: {ex.Message}");
            }
        }

        private static void RestorePlayerRenderers()
        {
            foreach (var r in hiddenRenderers)
            {
                if (r != null)
                {
                    try
                    {
                        r.enabled = true;
                    }
                    catch
                    {
                        // Renderer destroyed across stage load.
                    }
                }
            }

            hiddenRenderers.Clear();
        }

        private static void RetargetEnemiesAwayFromPlayer(uint stealthedPlayerId)
        {
            try
            {
                var pm = PlayerManager;
                var em = EnemyManager;
                var transport = NetTransport;
                if (pm == null || em == null || transport == null)
                {
                    return;
                }

                var candidates = pm.GetAllPlayersAlive()
                    .Where(p => p.ConnectionId != stealthedPlayerId && !IsPlayerStealthed(p.ConnectionId, pm))
                    .Select(p => p.ConnectionId)
                    .ToList();

                if (candidates.Count == 0)
                {
                    return;
                }

                var updated = em.ReTargetEnemies(stealthedPlayerId, candidates);
                var updatedList = updated as IList<(uint, uint)> ?? updated.ToList();
                if (updatedList.Count == 0)
                {
                    return;
                }

                em.ApplyRetargetedEnemies(updatedList, pm.GetConnectionIdsAndRigidBodies());
                transport.SendToAllClients(new RetargetedEnemies
                {
                    Enemy_NewTargetids = updatedList
                }, NetDelivery.ReliableOrdered);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[stealth] Retargeting enemies failed: {ex.Message}");
            }
        }

        private static void StartGraceExit()
        {
            if (!isStealthed)
            {
                return;
            }

            if (activeCoroutine != null)
            {
                CoroutineRunner.Instance.Stop(activeCoroutine);
                activeCoroutine = null;
            }

            inGracePeriod = true;
            activeCoroutine = CoroutineRunner.Instance.Run(GraceExitRoutine());
        }

        private static IEnumerator WatchdogRoutine()
        {
            // Short settle window so frames right after Open/ShowLevelupScreen activate UI objects.
            yield return new WaitForSecondsRealtime(0.25f);

            while (isStealthed && !inGracePeriod)
            {
                var sync = SyncService;
                var player = GameManager.Instance?.player;
                if (sync == null || !sync.HasNetplaySessionStarted() || player == null || player.IsDead())
                {
                    activeCoroutine = null;
                    ForceClear();
                    yield break;
                }

                staleKeysBuffer.Clear();
                foreach (var kv in trackedWindowObjects)
                {
                    var go = kv.Value;
                    if (go == null || !go.activeInHierarchy)
                    {
                        staleKeysBuffer.Add(kv.Key);
                    }
                }

                foreach (var key in staleKeysBuffer)
                {
                    activeWindows.Remove(key);
                    trackedWindowObjects.Remove(key);
                }

                if (activeWindows.Count == 0)
                {
                    Plugin.Log.LogInfo("[stealth] Reward windows no longer active; transitioning to grace exit.");
                    activeCoroutine = null;
                    inGracePeriod = true;
                    activeCoroutine = CoroutineRunner.Instance.Run(GraceExitRoutine());
                    yield break;
                }

                yield return new WaitForSecondsRealtime(0.15f);
            }
        }

        private static IEnumerator GraceExitRoutine()
        {
            var uiParent = UiManager.Instance != null && UiManager.Instance.encounterWindows != null
                ? UiManager.Instance.encounterWindows.transform
                : null;

            float timer = GRACE_SECONDS;
            while (timer > 0f && isStealthed && activeWindows.Count == 0)
            {
                var sync = SyncService;
                var player = GameManager.Instance?.player;
                if (sync == null || !sync.HasNetplaySessionStarted() || player == null || player.IsDead())
                {
                    activeCoroutine = null;
                    ForceClear();
                    yield break;
                }

                UpdateStatusText($"Видим через {timer:F2}с", Color.white, uiParent);
                yield return null;
                timer -= Time.unscaledDeltaTime;
            }

            if (activeWindows.Count > 0 && isStealthed)
            {
                inGracePeriod = false;
                activeCoroutine = CoroutineRunner.Instance.Run(WatchdogRoutine());
                yield break;
            }

            activeCoroutine = null;
            var wasStealthed = isStealthed;
            RestoreVisibilityAndVulnerability();
            if (wasStealthed)
            {
                Plugin.Log.LogInfo("[stealth] Local player visible again.");
            }
        }

        private static void RestoreVisibilityAndVulnerability(bool notifyPeers = true)
        {
            var wasStealthed = isStealthed;
            RestorePlayerRenderers();

            isStealthed = false;
            inGracePeriod = false;

            if (Plugin.Instance != null)
            {
                Plugin.Instance.IS_MANUAL_INVINCIBLE = false;
                try
                {
                    Plugin.Instance.NetPlayersDisplayer?.Show();
                }
                catch
                {
                    // Ignore UI helper errors during teardown.
                }
            }

            var player = GameManager.Instance?.player;
            if (player != null)
            {
                player.isTeleporting = false;
            }

            HideStatusText();

            if (wasStealthed && notifyPeers)
            {
                NotifyLocalStealthChanged(false);
            }
        }

        private static void NotifyLocalStealthChanged(bool stealthed)
        {
            var sync = SyncService;
            if (sync == null || !sync.HasNetplaySessionStarted() || sync.IsLoadingNextLevel())
            {
                return;
            }

            var localPlayer = PlayerManager?.GetLocalPlayer();
            var transport = NetTransport;
            if (localPlayer == null || transport == null)
            {
                return;
            }

            var msg = new PlayerStealthChanged
            {
                OwnerId = localPlayer.ConnectionId,
                IsStealthed = stealthed
            };

            try
            {
                if (sync.IsServerMode() == true)
                {
                    transport.SendToAllClients(msg, NetDelivery.ReliableOrdered);
                }
                else
                {
                    transport.SendToHost(msg, NetDelivery.ReliableOrdered);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[stealth] Failed to send PlayerStealthChanged ({stealthed}): {ex.Message}");
            }
        }

        private static void UpdateStatusText(string text, Color color, Transform uiParentForText)
        {
            try
            {
                if (statusText == null)
                {
                    var go = new GameObject("RewardStealthInfoText");
                    UnityEngine.Object.DontDestroyOnLoad(go);
                    statusText = go.AddComponent<TextMeshProUGUI>();
                    UiFontHelper.ApplyGameFont(statusText);
                }

                if (statusText == null)
                {
                    return;
                }

                var parent = uiParentForText != null
                    ? uiParentForText
                    : (UiManager.Instance != null && UiManager.Instance.encounterWindows != null
                        ? UiManager.Instance.encounterWindows.transform
                        : null);

                if (parent != null && statusText.transform.parent != parent)
                {
                    statusText.transform.SetParent(parent, false);
                }

                statusText.enabled = true;
                statusText.rectTransform.anchorMin = new Vector2(0, 0);
                statusText.rectTransform.anchorMax = new Vector2(0, 0);
                statusText.rectTransform.pivot = new Vector2(0, 0);
                statusText.rectTransform.anchoredPosition = new Vector2(100, 100);
                statusText.alignment = TextAlignmentOptions.Left;
                statusText.fontSize = 36;
                statusText.color = color;
                statusText.text = text;
            }
            catch
            {
                // Cosmetic UI indicator must never disrupt reward windows.
            }
        }

        private static void HideStatusText()
        {
            if (statusText != null)
            {
                try
                {
                    statusText.enabled = false;
                    statusText.text = "";
                }
                catch
                {
                    statusText = null;
                }
            }
        }
    }
}
