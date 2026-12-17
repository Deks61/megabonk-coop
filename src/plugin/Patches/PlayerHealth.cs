using Assets.Scripts.Actors;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(PlayerHealth))]
    internal static class PlayerHealthPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();
        private static readonly ITeamPauseService teamPauseService = Plugin.Services.GetService<ITeamPauseService>();
        private static readonly IPlayerStasisService playerStasisService = Plugin.Services.GetService<IPlayerStasisService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.CanTakeDamage))]
        public static bool CanTakeDamage_Prefix(PlayerHealth __instance, ref bool __result)
        {
            if (synchronizationService.HasNetplaySessionStarted()
                && ((teamPauseService?.IsTeamPaused ?? false)
                    || MyTime.paused
                    || (!playerManagerService.IsRemotePlayerHealth(__instance)
                        && (RewardStealthHelper.IsLocalPlayerStealthed || (playerStasisService?.IsLocalPlayerInRejoinGrace ?? false)))))
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.Damage))]
        public static bool Damage_Prefix(PlayerHealth __instance, DamageContainer dc, bool ignoreShield)
        {
            if (synchronizationService.HasNetplaySessionStarted()
                && ((teamPauseService?.IsTeamPaused ?? false)
                    || MyTime.paused
                    || (!playerManagerService.IsRemotePlayerHealth(__instance)
                        && (RewardStealthHelper.IsLocalPlayerStealthed || (playerStasisService?.IsLocalPlayerInRejoinGrace ?? false)))))
            {
                return false;
            }

            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(PlayerHealth.PlayerDied))]
        public static void PlayerDied_Postfix(PlayerHealth __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            synchronizationService.OnPlayerDied();
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.Tick))]
        public static bool Tick_Prefix(PlayerHealth __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var isRemotePlayer = playerManagerService.IsRemotePlayerHealth(__instance);
            if (isRemotePlayer)
            {
                return false;
            }

            return true;
        }
    }
}
