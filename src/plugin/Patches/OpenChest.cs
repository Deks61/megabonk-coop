using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using Assets.Scripts.Utility;
using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(OpenChest))]
    internal static class OpenChestPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(OpenChest.CanPickup))]
        public static bool CanPickup_Prefix(ref bool __result)
        {
            if (synchronizationService.HasNetplaySessionStarted() && Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(OpenChest.OnTriggerStay))]
        public static void OnTriggerStay_Postfix(Collider other, OpenChest __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted() || Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                return;
            }

            if (__instance.readyForPickupTime <= MyTime.time && !__instance.pickedup && other == GameManager.Instance.player.GetComponent<Collider>()) //Only send if ready and local player
            {
                synchronizationService.OnChestOpened(__instance);
            }
        }
    }
}
