using HarmonyLib;
using OmniBonk.Common;
using OmniBonk.Common.Saves;
using OmniBonk.Configuration;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.IO;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(SaveManager))]
    internal static class SaveManagerPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetRequiredService<ISynchronizationService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveStats))]
        public static bool SaveGame_Prefix()
        {
            if (synchronizationService.HasNetplaySessionInitialized() || synchronizationService.IsLoadingNextLevel())
            {
                if (!ModConfig.AllowSavesDuringNetplay.Value)
                {
                    Plugin.Log.LogInfo("Skipping SaveStats during netplay session");
                    return false;
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveProgression))]
        public static bool SaveProgression_Prefix()
        {
            if (synchronizationService.HasNetplaySessionInitialized() || synchronizationService.IsLoadingNextLevel())
            {
                if (!ModConfig.AllowSavesDuringNetplay.Value)
                {
                    Plugin.Log.LogInfo("Skipping SaveProgression during netplay session");
                    return false;
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveConfig))]
        public static bool SaveConfig_Prefix()
        {
            if (synchronizationService.HasNetplaySessionInitialized() || synchronizationService.IsLoadingNextLevel())
            {
                if (!ModConfig.AllowSavesDuringNetplay.Value)
                {
                    Plugin.Log.LogInfo("Skipping SaveConfig during netplay session");
                    return false;
                }
            }
            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SaveManager.SaveTemp))]
        public static bool SaveTemp_Prefix()
        {
            if (synchronizationService.HasNetplaySessionInitialized() || synchronizationService.IsLoadingNextLevel())
            {
                if (!ModConfig.AllowSavesDuringNetplay.Value)
                {
                    Plugin.Log.LogInfo("Skipping SaveTemp during netplay session");
                    return false;
                }
            }
            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(SaveManager.GetProgressionPath))]
        public static void GetProgressionPath_Postfix(ref string __result)
        {
            RedirectActiveSlotPath(ref __result);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(SaveManager.GetStatsPath))]
        public static void GetStatsPath_Postfix(ref string __result)
        {
            RedirectActiveSlotPath(ref __result);
        }

        private static bool loggedRedirectWarning;

        private static void RedirectActiveSlotPath(ref string result)
        {
            var activeSlot = SaveSlotPaths.ClampSlot(ModConfig.ActiveSaveSlot?.Value ?? SaveSlotPaths.MinSlot);
            if (activeSlot == SaveSlotPaths.MinSlot || string.IsNullOrWhiteSpace(result))
            {
                return;
            }

            var redirected = SaveSlotPaths.RedirectSaveFilePath(result, activeSlot);
            if (string.Equals(redirected, result, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                var dir = Path.GetDirectoryName(redirected);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }
            }
            catch (Exception ex)
            {
                if (!loggedRedirectWarning)
                {
                    loggedRedirectWarning = true;
                    Plugin.Log.LogWarning($"[save-slots] Could not create directory for slot {activeSlot}: {ex.GetType().Name}: {ex.Message}");
                }
            }

            result = redirected;
        }
    }
}
