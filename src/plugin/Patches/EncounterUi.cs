using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Helpers;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(EncounterUi))]
    internal static class EncounterUiPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterUi.Open))]
        public static void Open_Postfix(EncounterUi __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            RewardStealthHelper.Enter("Encounter", __instance.gameObject, __instance.transform);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterUi.OnClose))]
        public static void OnClose_Postfix()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            RewardStealthHelper.Exit("Encounter");
        }
    }
}
