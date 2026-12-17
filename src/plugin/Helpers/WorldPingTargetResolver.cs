using System;
using System.Collections.Generic;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using MonoMod.Utils;
using OmniBonk.Common.Models;
using OmniBonk.Scripts.Interactables;
using OmniBonk.Services;
using UnityEngine;

namespace OmniBonk.Helpers
{
    internal readonly struct WorldPingResolution
    {
        public WorldPingResolution(
            WorldPingKind kind,
            WorldPingTargetSource targetSource,
            Vector3 worldPosition,
            uint? targetNetplayId,
            string label)
        {
            Kind = kind;
            TargetSource = targetSource;
            WorldPosition = worldPosition;
            TargetNetplayId = targetNetplayId;
            Label = label;
        }

        public WorldPingKind Kind { get; }
        public WorldPingTargetSource TargetSource { get; }
        public Vector3 WorldPosition { get; }
        public uint? TargetNetplayId { get; }
        public string Label { get; }
    }

    internal static class WorldPingTargetResolver
    {
        private const float MaxPingDistance = 250f;
        private const float SphereCastRadius = 1.25f;
        private const float FallbackSkyDistance = 60f;

        internal static WorldPingResolution ResolveFromScreenCenter(
            Camera camera,
            ISpawnedObjectManagerService spawnedObjectManager,
            IChestManagerService chestManager,
            IEnemyManagerService enemyManager)
        {
            var ray = camera.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            var localPlayerTransform = GameManager.Instance?.player?.transform;
            var layerMask = Physics.DefaultRaycastLayers;

            var hasGeoHit = TryFindClosestGeometryHit(ray, localPlayerTransform, layerMask, out var geoHit);
            var maxCandidateDist = hasGeoHit ? geoHit.distance + 1.5f : MaxPingDistance;

            var hits = Il2CppFindHelper.RuntimeSphereCastAll(ray, SphereCastRadius, MaxPingDistance, layerMask);
            if (hits != null && hits.Length > 0)
            {
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));

                var bestPriority = int.MaxValue;
                WorldPingResolution? bestResolution = null;
                var bestDistance = float.MaxValue;

                foreach (var hit in hits)
                {
                    if (hit.collider == null)
                    {
                        continue;
                    }

                    if (hit.distance > maxCandidateDist)
                    {
                        continue;
                    }

                    var go = hit.collider.gameObject;
                    if (IsIgnoredObject(go, localPlayerTransform))
                    {
                        continue;
                    }

                    if (TryResolveComponent(
                        go,
                        hit.point,
                        spawnedObjectManager,
                        chestManager,
                        enemyManager,
                        out var priority,
                        out var resolved))
                    {
                        if (priority < bestPriority || (priority == bestPriority && hit.distance < bestDistance))
                        {
                            bestPriority = priority;
                            bestDistance = hit.distance;
                            bestResolution = resolved;
                        }
                    }
                }

                if (bestResolution.HasValue)
                {
                    return bestResolution.Value;
                }
            }

            if (hasGeoHit)
            {
                return new WorldPingResolution(
                    WorldPingKind.Location,
                    WorldPingTargetSource.None,
                    geoHit.point,
                    null,
                    "Точка");
            }

            return new WorldPingResolution(
                WorldPingKind.Location,
                WorldPingTargetSource.None,
                ray.GetPoint(FallbackSkyDistance),
                null,
                "Точка");
        }

        private static bool TryFindClosestGeometryHit(
            Ray ray,
            Transform localPlayerTransform,
            int layerMask,
            out RaycastHit closestHit)
        {
            if (Physics.Raycast(ray, out var hit, MaxPingDistance, layerMask, QueryTriggerInteraction.Ignore)
                && hit.collider != null
                && !IsIgnoredObject(hit.collider.gameObject, localPlayerTransform))
            {
                closestHit = hit;
                return true;
            }

            closestHit = default;
            return false;
        }

        private static bool IsIgnoredObject(GameObject go, Transform localPlayerTransform)
        {
            if (go == null)
            {
                return true;
            }

            if (go.CompareTag("Player")
                || go.CompareTag("MainCamera")
                || go.CompareTag("CameraFade")
                || go.CompareTag("CameraIgnore")
                || go.CompareTag("Ignore"))
            {
                return true;
            }

            if (localPlayerTransform != null && go.transform.IsChildOf(localPlayerTransform))
            {
                return true;
            }

            return false;
        }

        private static bool TryResolveComponent(
            GameObject go,
            Vector3 hitPoint,
            ISpawnedObjectManagerService spawnedObjectManager,
            IChestManagerService chestManager,
            IEnemyManagerService enemyManager,
            out int priority,
            out WorldPingResolution resolution)
        {
            // 1. InteractableReviver -> CoffinReviver (SpawnedObject)
            var reviver = go.GetComponentInParent<InteractableReviver>();
            if (reviver != null && reviver.CanInteract())
            {
                priority = 1;
                resolution = new WorldPingResolution(
                    WorldPingKind.CoffinReviver,
                    WorldPingTargetSource.SpawnedObject,
                    reviver.transform.position,
                    FindSpawnedObjectId(reviver, spawnedObjectManager),
                    reviver.GetFullName());
                return true;
            }

            // 2. Boss Enemy -> Boss (Enemy)
            var enemy = go.GetComponentInParent<Enemy>();
            if (enemy != null && !enemy.IsDead() && (BossDiagnostics.IsBoss(enemy) || enemy.IsStageBoss() || enemy.IsFinalBoss()))
            {
                priority = 2;
                resolution = new WorldPingResolution(
                    WorldPingKind.Boss,
                    WorldPingTargetSource.Enemy,
                    enemy.transform.position,
                    FindEnemyId(enemy, enemyManager),
                    GetEnemyLabel(enemy, isBoss: true));
                return true;
            }

            // 3. BossSpawner / BossSpawnerFinal -> BossSpawner (SpawnedObject)
            var bossSpawner = go.GetComponentInParent<InteractableBossSpawner>();
            if (bossSpawner != null)
            {
                priority = 3;
                resolution = new WorldPingResolution(
                    WorldPingKind.BossSpawner,
                    WorldPingTargetSource.SpawnedObject,
                    bossSpawner.transform.position,
                    FindSpawnedObjectId(bossSpawner, spawnedObjectManager),
                    "Портал босса");
                return true;
            }

            var finalBossSpawner = go.GetComponentInParent<InteractableBossSpawnerFinal>();
            if (finalBossSpawner != null)
            {
                priority = 3;
                resolution = new WorldPingResolution(
                    WorldPingKind.BossSpawner,
                    WorldPingTargetSource.SpawnedObject,
                    finalBossSpawner.transform.position,
                    FindSpawnedObjectId(finalBossSpawner, spawnedObjectManager),
                    "Финальный портал");
                return true;
            }

            // 4. OpenChest -> Chest/FreeChest (ChestManager)
            var openChest = go.GetComponentInParent<OpenChest>();
            if (openChest != null && !openChest.pickedup)
            {
                var isFree = openChest.chestType == EChest.Free || openChest.chestType == EChest.FreeCrypt;
                priority = 4;
                resolution = new WorldPingResolution(
                    isFree ? WorldPingKind.FreeChest : WorldPingKind.Chest,
                    WorldPingTargetSource.ChestManager,
                    openChest.transform.position,
                    FindChestId(openChest, chestManager),
                    isFree ? "Бесплатный сундук" : "Сундук");
                return true;
            }

            // 5. InteractableChest -> Chest/FreeChest (SpawnedObject)
            var interactableChest = go.GetComponentInParent<InteractableChest>();
            if (interactableChest != null && !interactableChest.opening)
            {
                var isFree = interactableChest.chestType == EChest.Free || interactableChest.chestType == EChest.FreeCrypt;
                priority = 5;
                resolution = new WorldPingResolution(
                    isFree ? WorldPingKind.FreeChest : WorldPingKind.Chest,
                    WorldPingTargetSource.SpawnedObject,
                    interactableChest.transform.position,
                    FindSpawnedObjectId(interactableChest, spawnedObjectManager),
                    isFree ? "Бесплатный сундук" : "Сундук");
                return true;
            }

            // 6. ChargeShrine / InteractableShrineChallenge / BossPylon / BossLamp -> Shrine (SpawnedObject)
            var chargeShrine = go.GetComponentInParent<ChargeShrine>();
            if (chargeShrine != null && !chargeShrine.completed)
            {
                priority = 6;
                resolution = new WorldPingResolution(
                    WorldPingKind.Shrine,
                    WorldPingTargetSource.SpawnedObject,
                    chargeShrine.transform.position,
                    FindSpawnedObjectId(chargeShrine, spawnedObjectManager),
                    chargeShrine.isGolden ? "Золотой алтарь" : "Алтарь");
                return true;
            }

            var challengeShrine = go.GetComponentInParent<InteractableShrineChallenge>();
            if (challengeShrine != null && !challengeShrine.done)
            {
                priority = 6;
                resolution = new WorldPingResolution(
                    WorldPingKind.Shrine,
                    WorldPingTargetSource.SpawnedObject,
                    challengeShrine.transform.position,
                    FindSpawnedObjectId(challengeShrine, spawnedObjectManager),
                    "Алтарь испытания");
                return true;
            }

            var bossPylon = go.GetComponentInParent<BossPylon>();
            if (bossPylon != null && !bossPylon.completed)
            {
                priority = 6;
                resolution = new WorldPingResolution(
                    WorldPingKind.Shrine,
                    WorldPingTargetSource.SpawnedObject,
                    bossPylon.transform.position,
                    FindSpawnedObjectId(bossPylon, spawnedObjectManager),
                    "Пилон босса");
                return true;
            }

            var bossLamp = go.GetComponentInParent<BossLamp>();
            if (bossLamp != null && !bossLamp.isTurnedOn)
            {
                priority = 6;
                resolution = new WorldPingResolution(
                    WorldPingKind.Shrine,
                    WorldPingTargetSource.SpawnedObject,
                    bossLamp.transform.position,
                    FindSpawnedObjectId(bossLamp, spawnedObjectManager),
                    "Фонарь босса");
                return true;
            }

            // 7. InteractableShadyGuy / InteractableMicrowave / InteractableSkeletonKingStatue -> VendorOrUtility (SpawnedObject)
            var shadyGuy = go.GetComponentInParent<InteractableShadyGuy>();
            if (shadyGuy != null && !shadyGuy.done)
            {
                priority = 7;
                resolution = new WorldPingResolution(
                    WorldPingKind.VendorOrUtility,
                    WorldPingTargetSource.SpawnedObject,
                    shadyGuy.transform.position,
                    FindSpawnedObjectId(shadyGuy, spawnedObjectManager),
                    "Торговец");
                return true;
            }

            var microwave = go.GetComponentInParent<InteractableMicrowave>();
            if (microwave != null && (microwave.usesLeft > 0 || microwave.hasItem))
            {
                priority = 7;
                resolution = new WorldPingResolution(
                    WorldPingKind.VendorOrUtility,
                    WorldPingTargetSource.SpawnedObject,
                    microwave.transform.position,
                    FindSpawnedObjectId(microwave, spawnedObjectManager),
                    "Микроволновка");
                return true;
            }

            var skeletonStatue = go.GetComponentInParent<InteractableSkeletonKingStatue>();
            if (skeletonStatue != null && !skeletonStatue.done)
            {
                priority = 7;
                resolution = new WorldPingResolution(
                    WorldPingKind.VendorOrUtility,
                    WorldPingTargetSource.SpawnedObject,
                    skeletonStatue.transform.position,
                    FindSpawnedObjectId(skeletonStatue, spawnedObjectManager),
                    "Статуя");
                return true;
            }

            // 8. Regular Enemy -> Enemy (Enemy)
            if (enemy != null && !enemy.IsDead())
            {
                priority = 8;
                resolution = new WorldPingResolution(
                    WorldPingKind.Enemy,
                    WorldPingTargetSource.Enemy,
                    enemy.transform.position,
                    FindEnemyId(enemy, enemyManager),
                    GetEnemyLabel(enemy, isBoss: false));
                return true;
            }

            priority = int.MaxValue;
            resolution = default;
            return false;
        }

        private static string GetEnemyLabel(Enemy enemy, bool isBoss)
        {
            if (enemy?.enemyData != null)
            {
                return enemy.enemyData.enemyName.ToString();
            }

            return isBoss ? "Босс" : "Враг";
        }

        private static uint? FindEnemyId(Enemy enemy, IEnemyManagerService enemyManager)
        {
            if (enemy == null || enemyManager == null)
            {
                return null;
            }

            var pair = enemyManager.GetEnemyByReference(enemy);
            return pair.Value != null ? pair.Key : null;
        }

        private static uint? FindChestId(OpenChest chest, IChestManagerService chestManager)
        {
            if (chest == null || chestManager == null)
            {
                return null;
            }

            var pair = chestManager.GetChestByReference(chest);
            return pair.Value != null ? pair.Key : null;
        }

        private static uint? FindSpawnedObjectId(Component component, ISpawnedObjectManagerService spawnedObjectManager)
        {
            if (component == null)
            {
                return null;
            }

            var current = component.transform;
            for (var depth = 0; depth < 6 && current != null; depth++)
            {
                var go = current.gameObject;
                var dynamicId = DynamicData.For(go).Get<uint?>("netplayId");
                if (dynamicId.HasValue)
                {
                    return dynamicId.Value;
                }

                if (spawnedObjectManager != null)
                {
                    var byRef = spawnedObjectManager.GetByReference(go);
                    if (byRef.HasValue)
                    {
                        return byRef.Value;
                    }
                }

                current = current.parent;
            }

            return null;
        }
    }
}
