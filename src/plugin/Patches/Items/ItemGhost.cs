using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.Items
{
    [HarmonyPatch(typeof(ItemGhost))]
    internal static class ItemGhostPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        /// <summary>
        /// A failed interaction is skipped, ungated on purpose: the original causes an access violation.
        /// OB-2: remote ghosts suppressed; every <c>ItemGhost</c> shares one static action and spawns on the local player. <b>UNVERIFIED.</b>
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(ItemGhost.OnInteracted))]
        public static bool OnInteracted_Prefix(bool success, ItemGhost __instance)
        {
            if (!success)
            {
                return false;
            }

            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (playerManagerService.IsRemoteItem(__instance))
            {
                return false;
            }

            return true;
        }
    }
}
