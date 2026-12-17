using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(MyTime))]
    internal static class MyTimePatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly ITeamPauseService teamPauseService = Plugin.Services.GetService<ITeamPauseService>();

        /// <summary>No pause during active netplay gameplay unless a transition/team-pause is active.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MyTime.Pause))]
        public static bool Pause_Postfix()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (SpawnPlayerPortalPatches.IsWaitingForStageReady
                || teamPauseService.IsAllowingPauseTransition
                || teamPauseService.IsTeamPaused)
            {
                return true;
            }

            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MyTime.Unpause))]
        public static bool Unpause_Prefix()
        {
            if (synchronizationService.HasNetplaySessionStarted()
                && teamPauseService.IsTeamPaused
                && !teamPauseService.IsAllowingPauseTransition)
            {
                return false;
            }

            return true;
        }

    }
}
