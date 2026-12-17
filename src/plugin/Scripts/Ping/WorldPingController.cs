using System;
using System.Collections.Generic;
using System.Reflection;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Camera;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Utility;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Services;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace OmniBonk.Scripts.Ping
{
    public class WorldPingController : MonoBehaviour
    {
        private sealed class ActivePingEntry
        {
            public uint SenderId;
            public uint PingSequence;
            public WorldPingKind Kind;
            public WorldPingTargetSource TargetSource;
            public uint? TargetNetplayId;
            public string Label = string.Empty;
            public string SenderName = string.Empty;
            public bool IsFromGhost;
            public Vector3 WorldPosition;
            public Transform TargetTransform;
            public Enemy TrackedEnemy;
            public OpenChest TrackedOpenChest;
            public Color Color;
            public GameObject RootObj;
            public Transform RingTransform;
            public GameObject BadgeObj;
            public RectTransform BadgeRect;
            public TextMeshProUGUI BadgeText;
        }

        private readonly WorldPingQuotaTracker quotaTracker = new();
        private readonly Dictionary<(uint SenderId, uint PingSequence), ActivePingEntry> activePings = new();
        private readonly List<(uint SenderId, uint PingSequence)> removeBuffer = new();

        private ISynchronizationService synchronizationService;
        private IPlayerManagerService playerManagerService;
        private ISpawnedObjectManagerService spawnedObjectManagerService;
        private IChestManagerService chestManagerService;
        private IEnemyManagerService enemyManagerService;
        private ITeamRunStatsTrackerService teamRunStatsTrackerService;
        private INetTransport netTransport;

        private bool wasPrimaryPressed;
        private bool wasSecondaryPressed;
        private Material cachedBeaconMaterial;
        private Material cachedRingMaterial;
        private TMP_FontAsset cachedFont;
        private Material cachedFontMaterial;

        private void Awake()
        {
            synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
            playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();
            spawnedObjectManagerService = Plugin.Services.GetService<ISpawnedObjectManagerService>();
            chestManagerService = Plugin.Services.GetService<IChestManagerService>();
            enemyManagerService = Plugin.Services.GetService<IEnemyManagerService>();
            teamRunStatsTrackerService = Plugin.Services.GetService<ITeamRunStatsTrackerService>();
            netTransport = Plugin.Services.GetService<INetTransport>();

            EventManager.SubscribeWorldPingPlacedEvents(OnWorldPingReceived);
        }

        private void OnDestroy()
        {
            EventManager.UnsubscribeWorldPingPlacedEvents(OnWorldPingReceived);
            ClearAllPings();
        }

        public void ResetPings()
        {
            ClearAllPings();
            wasPrimaryPressed = false;
            wasSecondaryPressed = false;
        }

        public void ClearAllPings()
        {
            quotaTracker.Clear();

            if (activePings.Count == 0)
            {
                return;
            }

            var minimapCam = ResolveMinimapCamera();
            foreach (var entry in activePings.Values)
            {
                DestroyEntryObjects(entry, minimapCam);
            }

            activePings.Clear();
            removeBuffer.Clear();
        }

        public void RestoreMinimapArrows()
        {
            if (activePings.Count == 0)
            {
                return;
            }

            var minimapCam = ResolveMinimapCamera();
            if (minimapCam == null || minimapCam.arrowDict == null)
            {
                return;
            }

            foreach (var entry in activePings.Values)
            {
                if (entry.RootObj != null && !minimapCam.arrowDict.ContainsKey(entry.RootObj.transform))
                {
                    minimapCam.AddArrow(entry.RootObj.transform, entry.Color);
                }
            }
        }

        private void Update()
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                if (activePings.Count > 0)
                {
                    ClearAllPings();
                }

                wasPrimaryPressed = false;
                wasSecondaryPressed = false;
                return;
            }

            var now = (double)Time.unscaledTime;

            var expired = quotaTracker.PruneExpired(now);
            if (expired.Count > 0)
            {
                var minimapCam = ResolveMinimapCamera();
                foreach (var key in expired)
                {
                    RemoveEntry(key, minimapCam);
                }
            }

            HandlePingInput(now);
            UpdateActivePings();
            RestoreMinimapArrows();
        }

        private void HandlePingInput(double now)
        {
            if (CameraSwitcher.IsSpectatorInputBlocked(allowWhenDead: true))
            {
                wasPrimaryPressed = false;
                wasSecondaryPressed = false;
                return;
            }

            var primaryKey = ModConfig.ParseKeyCode(ModConfig.PingKeyPrimary, KeyCode.Mouse2);
            var secondaryKey = ModConfig.ParseKeyCode(ModConfig.PingKeySecondary, KeyCode.G);

            var primaryHeld = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)primaryKey);
            var secondaryHeld = BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt((BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)secondaryKey);

            var triggered = (primaryHeld && !wasPrimaryPressed) || (secondaryHeld && !wasSecondaryPressed);

            wasPrimaryPressed = primaryHeld;
            wasSecondaryPressed = secondaryHeld;

            if (!triggered)
            {
                return;
            }

            TryPlaceLocalPing(now);
        }

        private void TryPlaceLocalPing(double now)
        {
            var cam = GameManager.Instance?.playerCamera?.camera;
            var localPlayer = playerManagerService?.GetLocalPlayer();
            if (cam == null || localPlayer == null)
            {
                return;
            }

            if (!quotaTracker.CanSendPing(localPlayer.ConnectionId, now))
            {
                return;
            }

            var resolution = WorldPingTargetResolver.ResolveFromScreenCenter(
                cam,
                spawnedObjectManagerService,
                chestManagerService,
                enemyManagerService);

            if (!quotaTracker.TryRecordLocalPing(
                localPlayer.ConnectionId,
                resolution.Kind,
                now,
                out var assignedSequence,
                out var evictedSequences))
            {
                return;
            }

            var minimapCam = ResolveMinimapCamera();
            foreach (var evictedSeq in evictedSequences)
            {
                RemoveEntry((localPlayer.ConnectionId, evictedSeq), minimapCam);
            }

            var isFromGhost = Plugin.Instance?.CameraSwitcher != null && Plugin.Instance.CameraSwitcher.IsSpectating;
            var msg = new WorldPingPlaced
            {
                SenderId = localPlayer.ConnectionId,
                PingSequence = assignedSequence,
                Kind = resolution.Kind,
                TargetSource = resolution.TargetSource,
                Position = Quantizer.Quantize(resolution.WorldPosition),
                TargetNetplayId = resolution.TargetNetplayId,
                Label = resolution.Label ?? string.Empty,
                IsFromGhost = isFromGhost
            };

            SpawnPingVisual(msg, resolution.WorldPosition);
            PlayPingSfx();

            if ((synchronizationService.IsServerMode() ?? false) && msg.Kind != WorldPingKind.Location)
            {
                teamRunStatsTrackerService?.RecordHelpfulPing(msg.SenderId);
            }

            try
            {
                if (synchronizationService.IsServerMode() == true)
                {
                    netTransport?.SendToAllClients(msg, NetDelivery.ReliableOrdered);
                }
                else
                {
                    netTransport?.SendToHost(msg, NetDelivery.ReliableOrdered);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"[ping] Failed to send WorldPingPlaced: {ex.Message}");
            }
        }

        private void OnWorldPingReceived(WorldPingPlaced msg)
        {
            if (msg == null || synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            var localPlayer = playerManagerService?.GetLocalPlayer();
            if (localPlayer != null && localPlayer.ConnectionId == msg.SenderId)
            {
                return;
            }

            var now = (double)Time.unscaledTime;
            if (!quotaTracker.TryAcceptPing(
                msg.SenderId,
                msg.PingSequence,
                msg.Kind,
                now,
                out var evictedSequences,
                enforceCooldown: false))
            {
                return;
            }

            var minimapCam = ResolveMinimapCamera();
            foreach (var evictedSeq in evictedSequences)
            {
                RemoveEntry((msg.SenderId, evictedSeq), minimapCam);
            }

            if ((synchronizationService.IsServerMode() ?? false) && msg.Kind != WorldPingKind.Location)
            {
                teamRunStatsTrackerService?.RecordHelpfulPing(msg.SenderId);
            }

            SpawnPingVisual(msg, Quantizer.Dequantize(msg.Position));
            PlayPingSfx();
        }

        private void SpawnPingVisual(WorldPingPlaced msg, Vector3 fallbackWorldPos)
        {
            var key = (msg.SenderId, msg.PingSequence);
            var minimapCam = ResolveMinimapCamera();
            RemoveEntry(key, minimapCam);

            var targetTransform = ResolveTargetTransform(msg, out var trackedEnemy, out var trackedOpenChest);
            var worldPos = targetTransform != null ? targetTransform.position : fallbackWorldPos;
            var color = GetPingColor(msg.Kind, msg.SenderId);
            var senderName = ResolveSenderName(msg.SenderId);

            var rootObj = new GameObject($"WorldPing_{msg.SenderId}_{msg.PingSequence}");
            DontDestroyOnLoad(rootObj);
            rootObj.transform.position = worldPos;

            CreateBeaconVisual(rootObj.transform, color);
            var ringTransform = CreateGroundRing(rootObj.transform, color);

            var entry = new ActivePingEntry
            {
                SenderId = msg.SenderId,
                PingSequence = msg.PingSequence,
                Kind = msg.Kind,
                TargetSource = msg.TargetSource,
                TargetNetplayId = msg.TargetNetplayId,
                Label = string.IsNullOrWhiteSpace(msg.Label) ? GetKindLabel(msg.Kind) : msg.Label,
                SenderName = senderName,
                IsFromGhost = msg.IsFromGhost,
                WorldPosition = worldPos,
                TargetTransform = targetTransform,
                TrackedEnemy = trackedEnemy,
                TrackedOpenChest = trackedOpenChest,
                Color = color,
                RootObj = rootObj,
                RingTransform = ringTransform
            };

            TryCreateBadge(entry);
            activePings[key] = entry;

            if (minimapCam != null)
            {
                minimapCam.AddArrow(rootObj.transform, color);
            }
        }

        private Transform ResolveTargetTransform(
            WorldPingPlaced msg,
            out Enemy trackedEnemy,
            out OpenChest trackedOpenChest)
        {
            trackedEnemy = null;
            trackedOpenChest = null;

            if (!msg.TargetNetplayId.HasValue)
            {
                return null;
            }

            var id = msg.TargetNetplayId.Value;
            switch (msg.TargetSource)
            {
                case WorldPingTargetSource.Enemy:
                    var enemy = enemyManagerService?.GetEnemyById(id);
                    if (enemy != null && !enemy.IsDead() && enemy.gameObject.activeInHierarchy)
                    {
                        trackedEnemy = enemy;
                        return enemy.transform;
                    }
                    return null;

                case WorldPingTargetSource.ChestManager:
                    var chestObj = chestManagerService?.GetChest(id);
                    var chestGo = ResolveChestGameObject(chestObj);
                    if (chestGo != null && chestGo.activeInHierarchy)
                    {
                        trackedOpenChest = chestGo.GetComponent<OpenChest>();
                        return chestGo.transform;
                    }
                    return null;

                case WorldPingTargetSource.SpawnedObject:
                    var spawnedGo = spawnedObjectManagerService?.GetSpawnedObject(id);
                    if (spawnedGo != null && spawnedGo.activeInHierarchy)
                    {
                        return spawnedGo.transform;
                    }
                    return null;

                default:
                    return null;
            }
        }

        private void UpdateActivePings()
        {
            if (activePings.Count == 0)
            {
                return;
            }

            var cam = GameManager.Instance?.playerCamera?.camera;
            var hideBadges = cam == null || CameraSwitcher.IsSpectatorInputBlocked(allowWhenDead: true);
            var referencePos = GetDistanceReferencePosition(cam);
            var pulse = 1f + 0.14f * Mathf.Sin(Time.unscaledTime * 5f);

            removeBuffer.Clear();

            foreach (var kvp in activePings)
            {
                var entry = kvp.Value;

                if (entry.TargetSource == WorldPingTargetSource.Enemy && entry.TrackedEnemy != null)
                {
                    if (entry.TrackedEnemy.IsDead() || !entry.TrackedEnemy.gameObject.activeInHierarchy)
                    {
                        removeBuffer.Add(kvp.Key);
                        continue;
                    }
                }

                if (entry.TargetSource == WorldPingTargetSource.ChestManager && entry.TrackedOpenChest != null)
                {
                    if (entry.TrackedOpenChest.pickedup || !entry.TrackedOpenChest.gameObject.activeInHierarchy)
                    {
                        removeBuffer.Add(kvp.Key);
                        continue;
                    }
                }

                if (entry.TargetTransform != null)
                {
                    entry.WorldPosition = entry.TargetTransform.position;
                    if (entry.RootObj != null)
                    {
                        entry.RootObj.transform.position = entry.WorldPosition;
                    }
                }
                else if (entry.TargetSource == WorldPingTargetSource.SpawnedObject && entry.TargetNetplayId.HasValue)
                {
                    // If a spawned chest/interactable was destroyed after being pinged, remove the stale ping.
                    var stillExists = spawnedObjectManagerService?.GetSpawnedObject(entry.TargetNetplayId.Value);
                    if (stillExists == null && (entry.Kind == WorldPingKind.Chest || entry.Kind == WorldPingKind.FreeChest || entry.Kind == WorldPingKind.CoffinReviver))
                    {
                        removeBuffer.Add(kvp.Key);
                        continue;
                    }
                }

                if (entry.RingTransform != null)
                {
                    entry.RingTransform.localScale = new Vector3(pulse, pulse, pulse);
                }

                if (entry.BadgeObj == null)
                {
                    TryCreateBadge(entry);
                }

                if (entry.BadgeObj == null || entry.BadgeRect == null)
                {
                    continue;
                }

                if (hideBadges)
                {
                    entry.BadgeObj.SetActive(false);
                    continue;
                }

                UpdateBadgeScreenPosition(entry, cam, referencePos);
            }

            if (removeBuffer.Count > 0)
            {
                var minimapCam = ResolveMinimapCamera();
                foreach (var key in removeBuffer)
                {
                    RemoveEntry(key, minimapCam);
                }
                removeBuffer.Clear();
            }
        }

        private void UpdateBadgeScreenPosition(ActivePingEntry entry, Camera cam, Vector3 referencePos)
        {
            var worldAnchor = entry.WorldPosition + Vector3.up * 2.6f;
            var screenPos = cam.WorldToScreenPoint(worldAnchor);

            if (screenPos.z < 0f)
            {
                screenPos.x = Screen.width - screenPos.x;
                screenPos.y = Screen.height - screenPos.y;
            }

            const float marginX = 90f;
            const float marginY = 44f;
            var clampedX = Mathf.Clamp(screenPos.x, marginX, Mathf.Max(marginX, Screen.width - marginX));
            var clampedY = Mathf.Clamp(screenPos.y, marginY, Mathf.Max(marginY, Screen.height - marginY));

            entry.BadgeRect.position = new Vector3(clampedX, clampedY, 0f);
            entry.BadgeObj.SetActive(true);

            var dist = Mathf.RoundToInt(Vector3.Distance(referencePos, entry.WorldPosition));
            var prefix = entry.IsFromGhost ? "[ПРИЗРАК] " : string.Empty;
            if (entry.BadgeText != null)
            {
                entry.BadgeText.text = $"{prefix}{entry.Label} ({dist}m)\n<size=14><color=#CBD5E1>{entry.SenderName}</color></size>";
            }
        }

        private static Vector3 GetDistanceReferencePosition(Camera cam)
        {
            if (Plugin.Instance?.CameraSwitcher != null && Plugin.Instance.CameraSwitcher.IsSpectating && cam != null)
            {
                return cam.transform.position;
            }

            var player = GameManager.Instance?.player;
            if (player != null)
            {
                return player.transform.position;
            }

            return cam != null ? cam.transform.position : Vector3.zero;
        }

        private void CreateBeaconVisual(Transform parent, Color color)
        {
            var beacon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beacon.name = "PingBeacon";
            var collider = beacon.GetComponent<Collider>();
            if (collider != null)
            {
                Destroy(collider);
            }

            beacon.transform.SetParent(parent, false);
            beacon.transform.localPosition = new Vector3(0f, 14f, 0f);
            beacon.transform.localScale = new Vector3(0.16f, 14f, 0.16f);

            var renderer = beacon.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                var mat = GetOrCreateUnlitMaterial(ref cachedBeaconMaterial, new Color(color.r, color.g, color.b, 0.52f));
                if (mat != null)
                {
                    renderer.material = new Material(mat) { color = new Color(color.r, color.g, color.b, 0.52f) };
                }
                else if (renderer.material != null)
                {
                    renderer.material.color = new Color(color.r, color.g, color.b, 0.52f);
                }
            }
        }

        private Transform CreateGroundRing(Transform parent, Color color)
        {
            var ringObj = new GameObject("PingRing");
            ringObj.transform.SetParent(parent, false);
            ringObj.transform.localPosition = new Vector3(0f, 0.25f, 0f);

            var lr = ringObj.AddComponent<LineRenderer>();
            lr.useWorldSpace = false;
            lr.loop = true;
            const int segments = 24;
            lr.positionCount = segments;
            lr.startWidth = 0.16f;
            lr.endWidth = 0.16f;
            lr.startColor = color;
            lr.endColor = color;

            var mat = GetOrCreateUnlitMaterial(ref cachedRingMaterial, color);
            if (mat != null)
            {
                lr.material = new Material(mat) { color = color };
            }

            const float radius = 1.35f;
            for (var i = 0; i < segments; i++)
            {
                var angle = (i / (float)segments) * Mathf.PI * 2f;
                lr.SetPosition(i, new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
            }

            return ringObj.transform;
        }

        private Material GetOrCreateUnlitMaterial(ref Material cache, Color color)
        {
            if (cache == null)
            {
                var shader = Shader.Find("Sprites/Default")
                    ?? Shader.Find("Unlit/Color")
                    ?? Shader.Find("Universal Render Pipeline/Unlit")
                    ?? Shader.Find("Standard");

                if (shader != null)
                {
                    cache = new Material(shader);
                }
            }

            if (cache != null)
            {
                cache.color = color;
            }

            return cache;
        }

        private void TryCreateBadge(ActivePingEntry entry)
        {
            var canvasParent = UiManager.Instance?.encounterWindows?.transform?.parent;
            if (canvasParent == null)
            {
                return;
            }

            EnsureCachedFont();

            var badgeObj = new GameObject($"WorldPingBadge_{entry.SenderId}_{entry.PingSequence}");
            badgeObj.transform.SetParent(canvasParent, false);
            DontDestroyOnLoad(badgeObj);

            var rect = badgeObj.AddComponent<RectTransform>();
            rect.anchorMin = new Vector2(0.5f, 0.5f);
            rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.sizeDelta = new Vector2(210f, 46f);

            var bg = badgeObj.AddComponent<Image>();
            bg.color = new Color(0.05f, 0.07f, 0.11f, 0.82f);
            bg.raycastTarget = false;

            var accentObj = new GameObject("AccentBar");
            accentObj.transform.SetParent(badgeObj.transform, false);
            var accentRect = accentObj.AddComponent<RectTransform>();
            accentRect.anchorMin = new Vector2(0f, 0f);
            accentRect.anchorMax = new Vector2(0f, 1f);
            accentRect.pivot = new Vector2(0f, 0.5f);
            accentRect.anchoredPosition = Vector2.zero;
            accentRect.sizeDelta = new Vector2(5f, 0f);
            var accentImg = accentObj.AddComponent<Image>();
            accentImg.color = entry.Color;
            accentImg.raycastTarget = false;

            var textObj = new GameObject("Label");
            textObj.transform.SetParent(badgeObj.transform, false);
            var textRect = textObj.AddComponent<RectTransform>();
            textRect.anchorMin = Vector2.zero;
            textRect.anchorMax = Vector2.one;
            textRect.offsetMin = new Vector2(8f, 2f);
            textRect.offsetMax = new Vector2(-6f, -2f);

            var tmp = textObj.AddComponent<TextMeshProUGUI>();
            if (cachedFont != null)
            {
                tmp.font = cachedFont;
                tmp.fontSharedMaterial = cachedFontMaterial;
            }
            tmp.fontSize = 16f;
            tmp.fontStyle = FontStyles.Bold;
            tmp.color = Color.white;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.enableWordWrapping = false;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
            tmp.raycastTarget = false;

            entry.BadgeObj = badgeObj;
            entry.BadgeRect = rect;
            entry.BadgeText = tmp;
        }

        private void EnsureCachedFont()
        {
            if (cachedFont != null)
            {
                return;
            }

            var uiRoot = UiManager.Instance?.encounterWindows?.transform?.parent?.gameObject;
            if (uiRoot == null)
            {
                return;
            }

            var sample = uiRoot.GetComponentInChildren<TextMeshProUGUI>(true);
            if (sample != null && sample.font != null)
            {
                cachedFont = sample.font;
                cachedFontMaterial = sample.fontSharedMaterial;
            }
        }

        private void RemoveEntry((uint SenderId, uint PingSequence) key, MinimapCamera minimapCam)
        {
            if (!activePings.TryGetValue(key, out var entry))
            {
                return;
            }

            activePings.Remove(key);
            DestroyEntryObjects(entry, minimapCam);
        }

        private static void DestroyEntryObjects(ActivePingEntry entry, MinimapCamera minimapCam)
        {
            if (entry == null)
            {
                return;
            }

            if (entry.RootObj != null)
            {
                // INVARIANT: RemoveArrow MUST be called before destroying the anchor Transform.
                if (minimapCam != null)
                {
                    try
                    {
                        minimapCam.RemoveArrow(entry.RootObj.transform);
                    }
                    catch
                    {
                        // Ignore during scene teardown.
                    }
                }

                Destroy(entry.RootObj);
                entry.RootObj = null;
            }

            if (entry.BadgeObj != null)
            {
                Destroy(entry.BadgeObj);
                entry.BadgeObj = null;
            }
        }

        private static MinimapCamera ResolveMinimapCamera()
        {
            var camObj = GameManager.Instance?.player?.minimapCamera;
            return camObj != null ? camObj.GetComponent<MinimapCamera>() : null;
        }

        private string ResolveSenderName(uint senderId)
        {
            var p = playerManagerService?.GetPlayer(senderId);
            if (p != null && !string.IsNullOrWhiteSpace(p.Name))
            {
                return p.Name;
            }

            return $"Player {senderId}";
        }

        private static Color GetPingColor(WorldPingKind kind, uint senderId)
        {
            switch (kind)
            {
                case WorldPingKind.Boss:
                    return new Color(1f, 0.25f, 0.25f, 1f);
                case WorldPingKind.BossSpawner:
                    return new Color(1f, 0.45f, 0.15f, 1f);
                case WorldPingKind.CoffinReviver:
                    return new Color(0.25f, 1f, 0.55f, 1f);
                case WorldPingKind.Chest:
                case WorldPingKind.FreeChest:
                    return new Color(1f, 0.84f, 0.15f, 1f);
                case WorldPingKind.Shrine:
                    return new Color(0.3f, 0.85f, 1f, 1f);
                case WorldPingKind.VendorOrUtility:
                    return new Color(0.85f, 0.5f, 1f, 1f);
                case WorldPingKind.Enemy:
                    return new Color(1f, 0.5f, 0.35f, 1f);
                default:
                    if (Plugin.Instance?.NetPlayersDisplayer != null)
                    {
                        var playerColor = Plugin.Instance.NetPlayersDisplayer.GetPlayerColor(senderId);
                        return new Color(playerColor.r, playerColor.g, playerColor.b, 1f);
                    }
                    return new Color(0.4f, 0.9f, 1f, 1f);
            }
        }

        private static string GetKindLabel(WorldPingKind kind)
        {
            return kind switch
            {
                WorldPingKind.Chest => "Сундук",
                WorldPingKind.FreeChest => "Бесплатный сундук",
                WorldPingKind.Shrine => "Алтарь",
                WorldPingKind.BossSpawner => "Портал босса",
                WorldPingKind.Boss => "Босс",
                WorldPingKind.CoffinReviver => "Возрождение",
                WorldPingKind.VendorOrUtility => "Услуга",
                WorldPingKind.Enemy => "Враг",
                _ => "Точка"
            };
        }

        private static void PlayPingSfx()
        {
            try
            {
                var audio = AudioManager.Instance;
                if (audio?.uiSelect?.sounds != null && audio.uiSelect.sounds.Length > 0)
                {
                    audio.PlaySfx(audio.uiSelect.sounds[0]);
                }
            }
            catch
            {
                // AudioManager may be unavailable during teardown.
            }
        }
        private static GameObject ResolveChestGameObject(UnityEngine.Object chestObj)
        {
            if (chestObj == null)
            {
                return null;
            }

            var direct = chestObj as GameObject ?? (chestObj as Component)?.gameObject;
            if (direct != null)
            {
                return direct;
            }

            try
            {
                var pointerProp = chestObj.GetType().GetProperty("Pointer", BindingFlags.Instance | BindingFlags.Public);
                if (pointerProp?.GetValue(chestObj) is IntPtr ptr && ptr != IntPtr.Zero)
                {
                    var gameObjectCtor = typeof(GameObject).GetConstructor([typeof(IntPtr)]);
                    var rewrapped = gameObjectCtor?.Invoke([ptr]) as GameObject;
                    if (rewrapped != null && rewrapped.TryGetComponent<Transform>(out _))
                    {
                        return rewrapped;
                    }

                    var compCtor = typeof(Component).GetConstructor([typeof(IntPtr)]);
                    var comp = compCtor?.Invoke([ptr]) as Component;
                    if (comp != null)
                    {
                        return comp.gameObject;
                    }
                }
            }
            catch
            {
            }

            return null;
        }
    }
}
