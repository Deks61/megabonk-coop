using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(StealWeaponWui))]
    internal static class StealWeaponWuiPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(StealWeaponWui.Update))]
        public static void Update_Prefix(StealWeaponWui __instance, out bool __state)
        {
            __state = false;

            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            var netPlayers = playerManagerService.GetAllSpawnedNetPlayers();
            foreach (var netPlayer in netPlayers)
            {
                if (netPlayer.StealWeaponWui == __instance)
                {
                    playerManagerService.AddGetNetplayerPositionRequest(netPlayer.ConnectionId);
                    __state = true;

                    return;
                }
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(StealWeaponWui.Update))]
        public static void Update_Finalizer(bool __state)
        {
            if (!__state)
            {
                return;
            }

            playerManagerService.UnqueueNetplayerPositionRequest();
        }
    }
}
