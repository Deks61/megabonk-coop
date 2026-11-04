using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches.Projectiles
{
    /// <summary>
    /// Every item projectile goes through <c>ItemProjectile.Set</c> (VA 0x1804D1CC0) and damages only in
    /// <c>CheckCollision</c> (VA 0x1804D0C90; <c>HitEnemy</c> is inlined there). No ownership check on
    /// <c>Set</c>: each item already runs on exactly one machine. <b>UNVERIFIED</b> in game.
    /// </summary>
    [HarmonyPatch(typeof(ItemProjectile))]
    internal static class ItemProjectileVisualPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IItemProjectileVisualService visualService = Plugin.Services.GetService<IItemProjectileVisualService>();

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ItemProjectile.Set))]
        public static void Set_Postfix(ItemProjectile __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted() || visualService.BuildingCopy)
            {
                return;
            }

            // A pooled object last used as a copy, now set up for real.
            visualService.ForgetCopy(__instance);
            visualService.OnLocalProjectileSet(__instance);
        }

        /// <summary>Prefix-false: a copy that touches an enemy ends without damaging it.</summary>
        [HarmonyPrefix]
        [HarmonyPatch("CheckCollision")]
        public static bool CheckCollision_Prefix(ItemProjectile __instance, Collider collider, ref bool __result)
        {
            if (!visualService.IsCopy(__instance) || collider == null)
            {
                return true;
            }

            if (collider.GetComponentInParent<Assets.Scripts.Actors.Enemies.Enemy>() == null)
            {
                return true;
            }

            visualService.NoteCopyEndedOnEnemy();
            __instance.ProjectileDone();
            __result = true;
            return false;
        }

        [HarmonyPostfix]
        [HarmonyPatch("ProjectileDone")]
        public static void ProjectileDone_Postfix(ItemProjectile __instance) => visualService.ForgetCopy(__instance);
    }
}
