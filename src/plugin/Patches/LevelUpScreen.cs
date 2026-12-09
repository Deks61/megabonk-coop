using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Helpers;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(LevelupScreen))]
    internal static class LevelUpScreenPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();

        [HarmonyPostfix]
        [HarmonyPatch(nameof(LevelupScreen.ShowLevelupScreen))]
        public static void ShowLevelupScreen_Postfix(LevelupScreen __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            var canInput = GameManager.Instance?.player?.playerInput?.CanInput() ?? false;
            if (!synchronizationService.IsSharedExperienceEnabled() && canInput)
            {
                MyTime.Unpause();
            }

            var windowObj = __instance.window != null ? __instance.window : __instance.gameObject;
            RewardStealthHelper.Enter("Levelup", windowObj, __instance.transform);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(LevelupScreen.OnClose))]
        public static void OnClose_Postfix(LevelupScreen __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (InteractableShadyGuy.currentlyInteracting != null)
            {
                InteractableShadyGuy.currentlyInteracting = null;
            }

            RewardStealthHelper.Exit("Levelup");
        }

        internal static void Reset()
        {
            RewardStealthHelper.ForceClear();
        }
    }
}
