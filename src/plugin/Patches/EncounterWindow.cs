using Assets.Scripts.UI.InGame.Levelup;
using Assets.Scripts.UI.InGame.Rewards;
using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(EncounterWindows))]
    internal static class EncounterWindowPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IEncounterService encounterService = Plugin.Services.GetService<IEncounterService>();

        /// <summary>Only once the player can move: popping mid level change modifies the queue while iterating.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.PopReward))]
        public static bool PopReward_Prefix()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (!GameManager.Instance.player.playerInput.CanInput())
            {
                return false;
            }

            if (GameManager.Instance.player.IsDead())
            {
                return false;
            }

            ClosePauseMenu();

            return true;
        }

        /// <summary>OB-64: a reward under the pause menu softlocks (<c>WindowOpened</c> 0x18039EAB0, <c>PauseUi.CanPause</c>
        /// 0x180556830), so close the menu first. Its unpause is harmless: the reward pauses after.</summary>
        private static void ClosePauseMenu()
        {
            var pause = UiManager.Instance == null ? null : UiManager.Instance.pause;
            if (pause == null || !pause.IsPaused())
            {
                return;
            }

            pause.gameObject.SetActive(false);
            Plugin.Log.LogInfo("[pause-menu] Closed the pause menu: a reward window is opening (OB-64).");
        }

        /// <summary>Queues an encounter while one is in progress; popped later in LateUpdate.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.AddEncounter))]
        public static bool AddEncounter_Prefix(EncounterWindows __instance, EEncounter rewardWindowType)
        {

            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (__instance.encounterInProgress)
            {
                __instance.rewardQueue.Enqueue(rewardWindowType);
                return false;
            }

            if (GameManager.Instance.player.IsDead())
            {
                return false;
            }

            return true;
        }

        /// <summary>Ensure no reward pop keeps the game paused during netplay, and apply stealth for the active encounter window.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterWindows.PopReward))]
        public static void PopReward_Postfix(EncounterWindows __instance, bool __runOriginal)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (__runOriginal && __instance != null && __instance.encounterInProgress && !(GameManager.Instance?.player?.IsDead() ?? true))
            {
                if (__instance.activeEncounterWindow is { } activeWindow)
                {
                    activeWindow.gameObject.SetActive(true);
                    RewardStealthHelper.Enter("ActiveEncounter", activeWindow.gameObject, activeWindow.transform);
                }
            }

            MyTime.Unpause();
        }

        /// <summary>Pops a reward deferred by PopReward_Prefix once the player can move.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.LateUpdate))]
        public static void LateUpdate_Prefix(EncounterWindows __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (!GameManager.Instance.player.playerInput.CanInput())
            {
                return;
            }

            if (GameManager.Instance.player.IsDead())
            {
                return;
            }

            var currentQueue = __instance.rewardQueue;
            if (currentQueue.Count > 0 && !__instance.encounterInProgress)
            {
                __instance.PopReward();
            }
        }


        /// <summary>No blocking barrier on reward completion: each peer picks independently in real time.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EncounterWindows.RewardFinished))]
        public static bool RewardFinished_Prefix(EncounterWindows __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (encounterService.IsSoloShop)
            {
                encounterService.EndSoloShop();
            }

            ScreenTextHelper.Clear();
            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(EncounterWindows.RewardFinished))]
        public static void RewardFinished_Postfix()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            RewardStealthHelper.Exit("ActiveEncounter");
            MyTime.Unpause();
        }
    }
}
