using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.Enemies
{
    /// <summary>
    /// OB-13. Shared experience only, or a paused host freezes damage for a teammate still fighting. Not
    /// <c>MakeInvulnerable</c> (VA <c>0x1804AED80</c>): it tints and clears debuffs. <b>UNVERIFIED</b> in-game.
    /// </summary>
    [HarmonyPatch(typeof(Enemy))]
    internal static class EnemyDamageWhilePausedPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(Enemy.DamageFromPlayerWeapon))]
        public static bool DamageFromPlayerWeapon_Prefix() => AllowDamage();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(Enemy.DamageFromPlayerOther))]
        public static bool DamageFromPlayerOther_Prefix() => AllowDamage();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(Enemy.DamageExternal))]
        public static bool DamageExternal_Prefix() => AllowDamage();

        private static bool AllowDamage()
        {
            if (IsSuppressedForPause())
            {
                RecordSuppressed();
                return false;
            }

            return true;
        }

        /// <summary>Shared with <c>Enemy.Damage_Prefix</c> so the gates cannot disagree.</summary>
        internal static bool IsSuppressedForPause()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return false;
            }

            var teamPauseService = Plugin.Services?.GetService<ITeamPauseService>();
            return MyTime.paused || (teamPauseService?.IsTeamPaused ?? false);
        }

        private static int suppressedSinceReport = 0;
        private static float lastReportTime = -999f;
        private const float ReportIntervalSeconds = 2f;

        /// <summary>Throttled proof the gate fires. Unscaled time: the game clock is stopped.</summary>
        internal static void RecordSuppressed()
        {
            suppressedSinceReport++;

            var now = UnityEngine.Time.unscaledTime;
            if (now - lastReportTime < ReportIntervalSeconds)
            {
                return;
            }

            Plugin.Log.LogInfo(
                $"OB-13: suppressed {suppressedSinceReport} enemy hit(s) while paused " +
                $"(host: {synchronizationService.IsServerMode() ?? false}).");
            suppressedSinceReport = 0;
            lastReportTime = now;
        }
    }
}
