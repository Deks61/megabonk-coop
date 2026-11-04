using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using HarmonyLib;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches.Projectiles
{
    /// <summary>
    /// OB-59: clients play only the host's flask explosions. <c>HitEnemy</c> (0x1804EFDC0) and <c>HitOther</c>
    /// (0x1804EFDE0) only call <c>ExplodeFlask</c> (0x1804EF5D0); a received copy would explode on every
    /// collision, at zero scale since it never runs <c>TryInit</c> (0x1804F0240).
    /// </summary>
    [HarmonyPatch(typeof(ProjectilePoisonFlask))]
    internal static class ProjectilePoisonFlaskPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IProjectileManagerService projectileManagerService = Plugin.Services.GetService<IProjectileManagerService>();
        private static readonly INetTransport transport = Plugin.Services.GetService<INetTransport>();

        /// <summary>UNVERIFIED: the particle length was not read; 10 s is a margin.</summary>
        private const float DetachedEffectLifetime = 10f;

        private static bool IsReceivedOnClient(ProjectileBase projectile)
            => synchronizationService.HasNetplaySessionStarted()
               && !(synchronizationService.IsServerMode() ?? false)
               && ProjectileBasePatches.IsReceived(projectile);

        /// <summary>Prefix-false on clients for received flasks: their explosions come from the host.</summary>
        [HarmonyPrefix]
        [HarmonyPatch("HitEnemy")]
        private static bool HitEnemy_Prefix(ProjectilePoisonFlask __instance, ref bool __result)
        {
            if (!IsReceivedOnClient(__instance))
            {
                return true;
            }

            Helpers.ExplosionDiagnostics.BlockedFlaskHit();
            __result = true;
            return false;
        }

        /// <summary>Prefix-false on clients for received flasks.</summary>
        [HarmonyPrefix]
        [HarmonyPatch("HitOther")]
        private static bool HitOther_Prefix(ProjectilePoisonFlask __instance)
        {
            if (!IsReceivedOnClient(__instance))
            {
                return true;
            }

            Helpers.ExplosionDiagnostics.BlockedFlaskHit();
            return false;
        }

        /// <summary>Reads the id before <c>ExplodeFlask</c>'s <c>ProjectileDone</c> drops it.</summary>
        [HarmonyPrefix]
        [HarmonyPatch("ExplodeFlask")]
        private static void ExplodeFlask_Prefix(ProjectilePoisonFlask __instance, out uint? __state)
        {
            __state = null;
            if (!synchronizationService.HasNetplaySessionStarted() || synchronizationService.IsServerMode() != true)
            {
                return;
            }

            var entry = projectileManagerService.GetProjectileByReference(__instance);
            if (entry.Value != null)
            {
                __state = entry.Key;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch("ExplodeFlask")]
        private static void ExplodeFlask_Postfix(ProjectilePoisonFlask __instance, uint? __state)
        {
            if (!__state.HasValue)
            {
                return;
            }

            var effect = __instance.effect;
            if (effect == null)
            {
                return;
            }

            var scale = effect.transform.localScale;
            Helpers.ExplosionDiagnostics.HostFlaskExploded();
            transport.SendToAllClients(
                new FlaskExploded
                {
                    ProjectileId = __state.Value,
                    Position = Helpers.Quantizer.Quantize(effect.transform.position),
                    ScaleX = scale.x,
                    ScaleY = scale.y,
                    ScaleZ = scale.z,
                },
                NetDelivery.ReliableUnordered);
        }

        /// <summary>Main thread.</summary>
        internal static void OnReceivedFlaskExploded(FlaskExploded exploded)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            var copy = projectileManagerService.GetReceivedProjectile(exploded.ProjectileId);
            var flask = copy != null ? copy.GetComponent<ProjectilePoisonFlask>() : null;
            var effect = flask != null ? flask.effect : null;
            if (effect == null)
            {
                Helpers.ExplosionDiagnostics.MissedFlask();
                return;
            }

            var effectObject = effect.gameObject;
            effect.transform.SetParent(null);
            effect.transform.position = Helpers.Quantizer.Dequantize(exploded.Position);
            effectObject.SetActive(false);
            effectObject.SetActive(true);
            effect.transform.localScale = new Vector3(exploded.ScaleX, exploded.ScaleY, exploded.ScaleZ);
            effect.Play();
            Object.Destroy(effectObject, DetachedEffectLifetime);

            flask.effect = null;
            copy.SetActive(false);
            Helpers.ExplosionDiagnostics.DrewFlask();
        }
    }
}
