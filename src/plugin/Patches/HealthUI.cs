using Assets.Scripts.Inventory__Items__Pickups;
using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Services;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(HealthUI))]
    internal static class HealthUIPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        private static bool ShouldIgnoreHealth(PlayerHealth ph)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return false;
            }

            return playerManagerService != null && ph != null && playerManagerService.IsRemotePlayerHealth(ph);
        }

        private static bool ShouldIgnoreInventory(PlayerInventory inventory)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return false;
            }

            return playerManagerService != null && inventory != null && playerManagerService.IsRemotePlayerInventory(inventory);
        }

        // NOTE: OnMaxValuesChanged, OnOverhealChanged, and OnDamageTaken are intentionally NOT patched
        // (RefRangeStart=0, XrefRangeStart=0 in Assembly-CSharp.dll — OnMaxValuesChanged and OnOverhealChanged
        // are ICF-folded to the same native address in GameAssembly.dll, so patching both causes infinite recursion).
        // Plugin.SavePlayerInventoryActions() suppresses PlayerHealth.A_* during remote NetPlayer work,
        // and patching UpdateBars below blocks any remaining remote bar redraws safely.

        [HarmonyPrefix]
        [HarmonyPatch(nameof(HealthUI.OnHeal))]
        public static bool OnHeal_Prefix(PlayerHealth ph, float amount, bool isShield)
        {
            return !ShouldIgnoreHealth(ph);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(HealthUI.UpdateBars))]
        public static bool UpdateBars_Prefix(PlayerHealth ph)
        {
            return !ShouldIgnoreHealth(ph);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(HealthUI.OnPlayerInventoryInit))]
        public static bool OnPlayerInventoryInit_Prefix(PlayerInventory inventory)
        {
            return !ShouldIgnoreInventory(inventory);
        }
    }
}
