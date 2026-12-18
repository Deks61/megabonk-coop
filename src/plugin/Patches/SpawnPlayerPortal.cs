using Assets.Scripts.Utility;
using HarmonyLib;
using OmniBonk.Helpers;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Collections;
using TMPro;
using UnityEngine;
using Utility;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(SpawnPlayerPortal))]
    internal static class SpawnPlayerPortalPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();
        private static TextMeshProUGUI synchronizeText;
        private static float dotAnimTimer = 0f;
        private static int dotCount = 0;
        public static Coroutine WaitForLobbyCoroutine;

        /// <summary>True only while peers synchronize at a stage-transition portal.</summary>
        internal static bool IsWaitingForStageReady { get; private set; }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(SpawnPlayerPortal.StartPortal))]
        public static void StartPortal_Prefix()
        {
            if (!synchronizationService.HasNetplaySessionInitialized())
            {
                return;
            }

            var stasisService = Plugin.Services?.GetService<IPlayerStasisService>();
            if (stasisService != null && stasisService.HasPendingStasisRejoin)
            {
                IsWaitingForStageReady = false;
                synchronizationService.TransitionToState(GameEvent.Ready);
                synchronizationService.TransitionToState(GameEvent.Start);
                var seed = playerManagerService.GetSeed();
                MyRandom.random = new Il2CppSystem.Random(seed);
                synchronizationService.CompletePendingStasisRejoin();
                return;
            }

            // Not gated on IsLobbyReady(): stale on a client, and this is the only path raising GameEvent.Ready (else the host hangs).
            IsWaitingForStageReady = true;
            MyTime.Pause();

            if (WaitForLobbyCoroutine == null)
            {
                WaitForLobbyCoroutine = CoroutineRunner.Instance.Run(WaitForLobbyReady());
            }

        }

        private static IEnumerator WaitForLobbyReady()
        {
            Plugin.Log.LogInfo("Waiting for lobby to be ready");

            if (synchronizeText == null)
            {
                synchronizeText = new GameObject("synchronizeText").AddComponent<TMPro.TextMeshProUGUI>();
                UiFontHelper.ApplyGameFont(synchronizeText);
            }

            synchronizeText.enabled = true;
            synchronizeText.transform.SetParent(UiManager.Instance.transform);
            synchronizeText.rectTransform.anchorMin = new Vector2(0.5f, 0.5f);
            synchronizeText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            synchronizeText.rectTransform.pivot = new Vector2(0.5f, 0.5f);
            synchronizeText.rectTransform.anchoredPosition = new Vector2(0, 0);
            synchronizeText.alignment = TMPro.TextAlignmentOptions.Center;
            synchronizeText.text = "Ожидание других игроков...";
            synchronizeText.fontSize = 48;

            dotAnimTimer = 0f;
            dotCount = 0;

            bool completedSession = false;
            try
            {
                synchronizationService.TransitionToState(GameEvent.Ready);

                const float maxWaitSeconds = 30f;
                float startRealtime = Time.realtimeSinceStartup;

                while (!synchronizationService.IsLobbyReady())
                {
                    if (!synchronizationService.HasNetplaySessionInitialized())
                    {
                        Plugin.Log.LogInfo("[readiness] Netplay session ended while waiting for stage ready; aborting pause.");
                        yield break;
                    }

                    if (Time.realtimeSinceStartup - startRealtime >= maxWaitSeconds)
                    {
                        Plugin.Log.LogWarning($"[readiness] Stage-ready wait timed out after {maxWaitSeconds:F0}s; unpausing locally.");
                        break;
                    }

                    dotAnimTimer += Time.unscaledDeltaTime;
                    if (dotAnimTimer >= 1f)
                    {
                        dotAnimTimer = 0f;
                        dotCount = (dotCount + 1) % 4;
                        string dots = new string('.', dotCount);
                        synchronizeText.text = $"Ожидание других игроков{dots}";
                    }

                    Plugin.Log.LogInfo("Lobby not ready yet, waiting...");

                    yield return new WaitForSecondsRealtime(0.17f);
                }

                if (synchronizationService.HasNetplaySessionInitialized())
                {
                    completedSession = true;
                }
            }
            finally
            {
                IsWaitingForStageReady = false;
                if (synchronizeText != null)
                {
                    synchronizeText.enabled = false;
                }
                WaitForLobbyCoroutine = null;
                MyTime.Unpause();
            }

            if (completedSession)
            {
                Plugin.Log.LogInfo("Lobby is ready, starting the game");

                synchronizationService.TransitionToState(GameEvent.Start);
                var seed = playerManagerService.GetSeed();
                MyRandom.random = new Il2CppSystem.Random(seed);
            }
        }

        internal static void Reset()
        {
            if (WaitForLobbyCoroutine != null)
            {
                try
                {
                    CoroutineRunner.Instance.Stop(WaitForLobbyCoroutine);
                }
                catch
                {
                    // CoroutineRunner may be torn down during quit.
                }
                WaitForLobbyCoroutine = null;
            }

            IsWaitingForStageReady = false;
            if (synchronizeText != null)
            {
                try
                {
                    synchronizeText.enabled = false;
                }
                catch
                {
                    synchronizeText = null;
                }
            }
        }
    }
}
