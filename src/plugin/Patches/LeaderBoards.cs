using Assets.Scripts.Steam;
using HarmonyLib;

namespace OmniBonk.Patches
{
    /// <summary>
    /// <b>Unconditional</b> (no netplay guard on purpose): a modded score risks a ban, even in singleplayer.
    /// Build 21750826: <c>UploadScore</c> is the only caller of <c>QueueLeaderboardUpload</c>; <c>CheckMods</c> gates one of three uploads.
    /// </summary>
    [HarmonyPatch(typeof(Leaderboards))]
    internal static class LeaderBoardsPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Leaderboards.UploadScore))]
        public static bool UploadScore_Prefix()
        {
            Plugin.Log.LogInfo("Blocking leaderboard upload (OmniBonk is installed)");
            return false;
        }
    }
}
