using Assets.Scripts.Inventory__Items__Pickups.Weapons.Projectiles;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.Projectiles
{
    /// <summary>
    /// OB-59: <c>StepMovement</c> (0x1804E65D0) calls <c>HitTarget</c> (0x1804E6320), which damages, counts a bounce and picks the next target; a received
    /// copy whose <c>ProjectileDone</c> is refused would keep choosing its own targets.
    /// </summary>
    [HarmonyPatch(typeof(ProjectileBluetooth))]
    internal static class ProjectileBluetoothPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        /// <summary>Prefix-false on clients for received copies: the host decides what they hit.</summary>
        [HarmonyPrefix]
        [HarmonyPatch("HitTarget")]
        private static bool HitTarget_Prefix(ProjectileBluetooth __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (synchronizationService.IsServerMode() ?? false)
            {
                Helpers.ExplosionDiagnostics.HostBluetoothHit();
                return true;
            }

            if (!ProjectileBasePatches.IsReceived(__instance))
            {
                return true;
            }

            Helpers.ExplosionDiagnostics.BlockedBluetoothHit();
            return false;
        }
    }
}
