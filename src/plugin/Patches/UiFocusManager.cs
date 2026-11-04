using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine.EventSystems;

namespace OmniBonk.Patches
{
    /// <summary>
    /// <c>Update</c> (VA 0x180393840) dereferences a null <c>EventSystem.current</c> every frame in netplay; prefix-false only then.
    /// No ownership check: local UI. Cause (an unfocused window) is <b>LIKELY</b>, not reproduced.
    /// </summary>
    [HarmonyPatch(typeof(UiFocusManager))]
    internal static class UiFocusManagerPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        [HarmonyPrefix]
        [HarmonyPatch("Update")]
        public static bool Update_Prefix()
            => !synchronizationService.HasNetplaySessionInitialized() || EventSystem.current != null;
    }
}
