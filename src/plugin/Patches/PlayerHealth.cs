using Assets.Scripts.Actors;
using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Menu.Shop;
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

            if (playerManagerService.IsRemotePlayerHealth(__instance))
            {
                return;
            }

            synchronizationService.OnPlayerDied();
        }

        private static bool IsRemoteOrInRemoteContext(PlayerHealth instance)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return false;
            }

            return playerManagerService.IsRemotePlayerHealth(instance)
                || playerManagerService.HasActiveRemoteNetplayerContext();
        }

        private static bool IsRemote(PlayerHealth instance)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return false;
            }

            return playerManagerService.IsRemotePlayerHealth(instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.OnStatUpdate))]
        public static bool OnStatUpdate_Prefix(PlayerHealth __instance, EStat stat)
        {
            return !IsRemoteOrInRemoteContext(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.OnLevelUp))]
        public static bool OnLevelUp_Prefix(PlayerHealth __instance, int lvl)
        {
            return !IsRemoteOrInRemoteContext(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.UpdateMaxValues))]
        public static bool UpdateMaxValues_Prefix(PlayerHealth __instance)
        {
            return !IsRemoteOrInRemoteContext(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.Heal))]
        public static bool Heal_Prefix(PlayerHealth __instance, float amount, bool allowOverheal)
        {
            return !IsRemote(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.UpdateRegenValues))]
        public static bool UpdateRegenValues_Prefix(PlayerHealth __instance, float forceValue)
        {
            return !IsRemote(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.UpdateHealthRegen))]
        public static bool UpdateHealthRegen_Prefix(PlayerHealth __instance)
        {
            return !IsRemote(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.OnPickup))]
        public static bool OnPickup_Prefix(PlayerHealth __instance, Pickup pickup)
        {
            return !IsRemote(__instance);
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerHealth.OnPlayerLanded))]
        public static bool OnPlayerLanded_Prefix(PlayerHealth __instance, float speed)
        {
            return !IsRemote(__instance);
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
