using Assets.Scripts.Inventory__Items__Pickups.Chests;
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using HarmonyLib;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(DetectInteractables))]
    public static class DetectInteractablesPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();


        private static bool isStoppingHover = false;

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DetectInteractables.CanInteract))]
        public static bool CanInteract_Prefix(ref bool __result)
        {
            if (synchronizationService.HasNetplaySessionStarted() && Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                __result = false;
                return false;
            }

            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DetectInteractables.StartHovering))]
        public static bool StartHovering_Prefix(DetectInteractables __instance)
        {
            if (synchronizationService.HasNetplaySessionStarted() && Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                StopHoveringSafe(__instance);
                return false;
            }

            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DetectInteractables.RefreshCurrentInteractable))]
        public static bool RefreshCurrentInteractable_Prefix(DetectInteractables __instance)
        {
            if (synchronizationService.HasNetplaySessionStarted() && Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                StopHoveringSafe(__instance);
                return false;
            }

            return true;
        }

        private static void StopHoveringSafe(DetectInteractables instance)
        {
            if (instance == null || isStoppingHover)
            {
                return;
            }

            isStoppingHover = true;
            try
            {
                instance.StopHovering();
            }
            finally
            {
                isStoppingHover = false;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(DetectInteractables.TryInteract))]
        public static bool TryInteract_Prefix(DetectInteractables __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                return false;
            }

            if (!Plugin.CAN_SEND_MESSAGES) //Prevent sending messages on received events
            {
                return true;
            }

            if (__instance.currentInteractable == null)
            {
                return true;
            }

            if (!CanSynchronize(__instance))
            {
                return true;
            }

            if (synchronizationService.TryStartSoloShop(__instance.currentInteractable))
            {
                return true;
            }

            synchronizationService.OnInteractableUsed(__instance.currentInteractable);

            var isHost = synchronizationService.IsServerMode() ?? false;
            if (!isHost)
            {
                return CanSimulateClientSide(__instance.currentInteractable);
            }

            return true;
        }

        private static bool CanSimulateClientSide(BaseInteractable interactable)
        {
            var challengeShrine = interactable.GetComponentInChildren<InteractableShrineChallenge>();
            if (challengeShrine != null)
            {
                // OB-12: returning false below skips the game's only challenge-shrine counter.
                InteractableCounterHelper.CountAsUsed(interactable.gameObject);

                challengeShrine.done = true;
                challengeShrine.fx.SetActive(true);
                GameObject.Destroy(challengeShrine.alertIcon);
                return false;
            }

            var egg = interactable.GetComponentInChildren<InteractableEgg>();
            if (egg != null)
            {
                egg.done = true;
                egg.breakFx.SetActive(true);
                interactable.gameObject.SetActive(false);
                return false;
            }

            return true;

        }

        private static bool CanSynchronize(DetectInteractables __instance)
        {
            if (Scripts.CameraSwitcher.IsLocalPlayerDeadOrSpectating())
            {
                return false;
            }

            if (!__instance.CanInteract() || !__instance.currentInteractable.CanInteract())
            {
                Plugin.Log.LogWarning($"Cant interact with {__instance?.currentInteractable}");
                return false;
            }

            var microwave = __instance.currentInteractable.GetComponentInChildren<InteractableMicrowave>();
            if (microwave != null)
            {
                // Collecting a cooked item is free (CONFIRMED, see MicrowaveHelper).
                if (microwave.hasItem)
                {
                    Plugin.Log.LogDebug($"Microwave already has an item!");
                    return true;
                }

                if (!MicrowaveHelper.CanAfford(microwave))
                {
                    Plugin.Log.LogDebug($"Not enough gold to interact with microwave! Required: {microwave.GetPrice()}, Current: {GameManager.Instance.player.inventory.gold}");
                    return false;
                }

                if (!MicrowaveHelper.HasEnoughItemsInRarity(microwave))
                {
                    Plugin.Log.LogDebug($"Not enough items of rarity {microwave.rarity} to interact with microwave");
                    return false;
                }
            }

            var chest = __instance.currentInteractable.GetComponentInChildren<InteractableChest>();
            if (chest != null)
            {
                if (!chest.CanAfford())
                {
                    return false;
                }
            }

            var portal = __instance.currentInteractable.GetComponentInChildren<InteractablePortal>();
            if (portal != null)
            {
                if (RewardStealthHelper.IsLocalPlayerStealthed || Plugin.Instance.IS_MANUAL_INVINCIBLE)
                {
                    RewardStealthHelper.ForceClear();
                    return true;
                }

                if (GameManager.Instance.player.isTeleporting)
                {
                    return false;
                }
            }

            var finalPortal = __instance.currentInteractable.GetComponentInChildren<InteractableBossSpawnerFinal>();
            if (finalPortal != null)
            {
                if (RewardStealthHelper.IsLocalPlayerStealthed || Plugin.Instance.IS_MANUAL_INVINCIBLE)
                {
                    RewardStealthHelper.ForceClear();
                    return true;
                }

                if (GameManager.Instance.player.isTeleporting)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
