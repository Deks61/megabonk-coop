using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.Interactables
{
    [HarmonyPatch(typeof(InteractableShrineChallenge))]
    internal static class InteractableShrineChallengePatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        /// <summary>
        /// OB-15: clients skip <c>EnemyDied</c> (VA <c>0x1804CDFE0</c>): our cosmetic <c>done = true</c> opens its gate
        /// onto an enemy set a client never populates. <b>UNVERIFIED</b> in-game.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(InteractableShrineChallenge.EnemyDied))]
        public static bool EnemyDied_Prefix()
        {
            // Initialized, not Started: level transitions leave Started while enemies are pooled.
            if (!synchronizationService.HasNetplaySessionInitialized())
            {
                return true;
            }

            // Host owns the challenge; clients receive its results.
            return synchronizationService.IsServerMode() ?? false;
        }
    }
}
