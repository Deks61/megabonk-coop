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

        [HarmonyPrefix]
        [HarmonyPatch(nameof(OpenChest.OnTriggerStay))]
        public static void OnTriggerStay_Prefix(Collider other, OpenChest __instance, out bool __state)
        {
            __state = false;
            if (!synchronizationService.HasNetplaySessionStarted() || Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                return;
            }

            if (__instance == null || other == null)
            {
                return;
            }

            // Instance id, not `.Pointer`: unity-libs Collider does not derive from Il2CppObjectBase.
            var playerCollider = GameManager.Instance?.player?.GetComponent<Collider>();
            if (playerCollider == null)
            {
                return;
            }

            var otherId = other.GetInstanceID();
            var playerColliderId = playerCollider.GetInstanceID();
            if (otherId == 0 || otherId != playerColliderId)
            {
                return;
            }

            __state = !__instance.pickedup && __instance.readyForPickupTime <= MyTime.time;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(OpenChest.OnTriggerStay))]
        public static void OnTriggerStay_Postfix(OpenChest __instance, bool __state)
        {
            if (__state && __instance != null && __instance.pickedup)
            {
                synchronizationService.OnChestOpened(__instance);
            }
        }
    }
}
