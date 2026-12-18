using Assets.Scripts.Inventory__Items__Pickups.Items;
using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(ChestOpening))]
    internal static class ChestOpeningPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();
        private static readonly Services.ILobbySettingsService lobbySettingsService = Plugin.Services.GetService<Services.ILobbySettingsService>();

        /// <summary>Skip the opening animation only when SkipChestAnimation / local setting enables it.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestOpening.OpenChest))]
        public static void OpenChest_Postfix(ChestOpening __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (!(lobbySettingsService?.SkipsChestAnimation() ?? false))
            {
                return;
            }

            __instance.skipped = true;
        }
    }


    [HarmonyPatch(typeof(ChestWindowUi))]
    internal static class ChestWindowUiPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();
        private static readonly Services.ILobbySettingsService lobbySettingsService = Plugin.Services.GetService<Services.ILobbySettingsService>();
        private static MyButton openButton;

        // SE-12 diagnostic; null = not sampled yet.
        private static bool? itemCallbacksWereSet;
        private static bool reportedStrandedItemCallbacks;

        /// <summary>Diagnostic for #93 (chest soft lock). No netplay guard: logging only.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(ChestWindowUi.Open))]
        public static void Open_Prefix(ChestWindowUi __instance, Assets.Scripts.UI.InGame.Rewards.EEncounter encounterType)
        {
            if (__instance.chestOpening == null || __instance.b_open == null ||
                __instance.b_leave == null || __instance.b_take == null ||
                __instance.b_banish == null || __instance.t_itemName == null)
            {
                Plugin.Log.LogError($"[chest #93] ChestWindowUi.Open about to dereference a destroyed ref: " +
                    $"encounter={encounterType} shared={synchronizationService.IsSharedExperienceEnabled()} " +
                    $"chestOpening={__instance.chestOpening == null} b_open={__instance.b_open == null} " +
                    $"b_leave={__instance.b_leave == null} b_take={__instance.b_take == null} " +
                    $"b_banish={__instance.b_banish == null} t_itemName={__instance.t_itemName == null}");
            }

            ReportStrandedItemCallbacks();
        }

        /// <summary>Reports once if the item-callback statics were stranded by a throw (cf. P1-9).</summary>
        private static void ReportStrandedItemCallbacks()
        {
            var setNow = ItemInventory.A_ItemAdded != null && ItemInventory.A_ItemRemoved != null;

            if (!itemCallbacksWereSet.HasValue)
            {
                itemCallbacksWereSet = setNow;
                return;
            }

            if (!itemCallbacksWereSet.Value || setNow || reportedStrandedItemCallbacks)
            {
                return;
            }

            reportedStrandedItemCallbacks = true;
            Plugin.Log.LogError(
                "[chest #81] ItemInventory.A_ItemAdded/A_ItemRemoved were set when the first chest " +
                $"opened and are null now (added={ItemInventory.A_ItemAdded == null} " +
                $"removed={ItemInventory.A_ItemRemoved == null}). The mod borrows and restores those " +
                "around NetPlayer.AddItem/RemoveItem, so something threw in between and the game's " +
                "item callbacks are dead for the rest of the process - the suspected cause of " +
                "chests only offering banish after the first one.");
        }

        /// <summary>Enters stealth and auto-opens (hiding open button, restored in OnClose_Postfix) when SkipChestAnimation / local setting enables it.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.Open))]
        public static void Open_Postfix(ChestWindowUi __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            RewardStealthHelper.Enter("Chest", __instance.gameObject, __instance.transform);

            MyTime.Unpause();

            if (!(lobbySettingsService?.SkipsChestAnimation() ?? false))
            {
                return;
            }

            if (openButton == null && __instance.b_open != null)
            {
                openButton = __instance.b_open;
            }

            __instance.OpenButton();
            __instance.b_open = null;
        }

        /// <summary>Keeps stealth and unpauses after opening a chest in netplay.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.OpeningFinished))]
        public static void OpeningFinished_Postfix(ChestWindowUi __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            RewardStealthHelper.Enter("Chest", __instance.gameObject, __instance.transform);

            MyTime.Unpause();
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(ChestWindowUi.OnClose))]
        public static void OnClose_Postfix(ChestWindowUi __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            // FIX #93: restore b_open before exiting. Unity's == also rejects a destroyed button.
            if (openButton != null)
            {
                __instance.b_open = openButton;
            }

            RewardStealthHelper.Exit("Chest");
        }

        /// <summary>Clears session statics; a kept <c>openButton</c> would be destroyed next session (#93).</summary>
        internal static void Reset()
        {
            RewardStealthHelper.ForceClear(notifyPeers: false);
            openButton = null;
            itemCallbacksWereSet = null;
            reportedStrandedItemCallbacks = false;
        }
    }
}
