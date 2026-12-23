using Assets.Scripts.Utility;
using System;
using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Configuration;
using OmniBonk.Helpers;
using OmniBonk.Scripts.Button;
using OmniBonk.Services;
using UnityEngine;
using UnityEngine.Localization.Components;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(PauseUi))]
    internal static class PauseUiPatches
    {
        private const string TEAM_PAUSE_BUTTON_NAME = "B_TeamPause";
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly ITeamPauseService teamPauseService = Plugin.Services.GetService<ITeamPauseService>();
        private static GameObject cachedButtonObj;
        private static bool subscribedToStateChanged;

        /// <summary>The pause screen does not pause the game in netplay unless Team Pause is active.</summary>
        [HarmonyPostfix]
        [HarmonyPatch(nameof(PauseUi.OnEnable))]
        public static void OnEnable_Postfix(PauseUi __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (!(teamPauseService?.IsTeamPaused ?? false))
            {
                MyTime.Unpause();
            }

            EnsureTeamPauseButton(__instance);
        }

        private static void EnsureTeamPauseButton(PauseUi pauseUi)
        {
            if (pauseUi == null || pauseUi.main == null)
            {
                return;
            }

            EnsureSubscribed();

            var mainTransform = pauseUi.main.transform;
            var existing = mainTransform.Find(TEAM_PAUSE_BUTTON_NAME);
            if (existing != null)
            {
                cachedButtonObj = existing.gameObject;
                RefreshButtonLabel(cachedButtonObj);
                return;
            }

            Transform template = null;
            for (int i = 0; i < mainTransform.childCount; i++)
            {
                var child = mainTransform.GetChild(i);
                if (child == null)
                {
                    continue;
                }

                if (child.name == "B_Resume" || child.name == "B_Settings" || child.name == "B_Options")
                {
                    if (child.GetComponent<MyButtonNormal>() != null)
                    {
                        template = child;
                        break;
                    }
                }
                else if (template == null && child.GetComponent<MyButtonNormal>() != null)
                {
                    template = child;
                }
            }

            if (template == null)
            {
                return;
            }

            var clone = UnityEngine.Object.Instantiate(template.gameObject, mainTransform, false);
            clone.name = TEAM_PAUSE_BUTTON_NAME;
            clone.transform.SetSiblingIndex(Math.Min(mainTransform.childCount - 1, template.GetSiblingIndex() + 1));
            clone.SetActive(true);

            var unityButton = clone.GetComponentInChildren<UnityEngine.UI.Button>();
            if (unityButton != null)
            {
                unityButton.onClick.RemoveAllListeners();
                for (int i = unityButton.onClick.GetPersistentEventCount() - 1; i >= 0; i--)
                {
                    unityButton.onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                }
            }

            var localize = clone.GetComponentInChildren<LocalizeStringEvent>();
            if (localize != null)
            {
                UnityEngine.Object.Destroy(localize);
            }

            var style = ButtonStyle.CaptureAndRemove(clone);
            if (!style.Captured)
            {
                UnityEngine.Object.Destroy(clone);
                return;
            }

            var customButton = clone.AddComponent<CustomButton>();
            style.ApplyTo(customButton);
            customButton.SetOnClickAction(() =>
            {
                teamPauseService?.RequestToggle();
                RefreshButtonLabel(clone);
            });

            cachedButtonObj = clone;
            RefreshButtonLabel(clone);
            pauseUi.mainWindow?.FindAllButtonsInWindow();
        }

        private static void EnsureSubscribed()
        {
            if (subscribedToStateChanged || teamPauseService == null)
            {
                return;
            }

            teamPauseService.OnStateChanged += OnTeamPauseStateChanged;
            subscribedToStateChanged = true;
        }

        private static void OnTeamPauseStateChanged()
        {
            if (cachedButtonObj == null || !cachedButtonObj.activeInHierarchy)
            {
                return;
            }

            RefreshButtonLabel(cachedButtonObj);
        }

        private static void RefreshButtonLabel(GameObject buttonObj)
        {
            if (buttonObj == null)
            {
                return;
            }

            var paused = teamPauseService?.IsTeamPaused ?? false;
            var voted = teamPauseService?.VotedCount ?? 0;
            var req = teamPauseService?.RequiredVoters ?? 0;
            var localVoted = teamPauseService?.HasLocalVoted ?? false;
            var key = ModConfig.ParseKeyCode(ModConfig.TeamPauseKey, KeyCode.F9);

            string label;
            if (!paused)
            {
                label = localVoted
                    ? $"Отменить паузу ({voted}/{req}, {key})"
                    : $"Пауза команды ({voted}/{req}, {key})";
            }
            else
            {
                label = localVoted
                    ? $"Ждём остальных ({voted}/{req}, {key})"
                    : $"Продолжить ({voted}/{req}, {key})";
            }
            var wrapper = buttonObj.GetComponent<ButtonTextWrapper>();
            if (wrapper != null && wrapper.t_text != null)
            {
                wrapper.t_text.text = label;
                wrapper.t_text.enableWordWrapping = false;
                wrapper.t_text.alignment = TMPro.TextAlignmentOptions.Center;
                wrapper.offsetLeftX = 0f;
                wrapper.yOffsetRatio = 0f;

                var textRect = wrapper.t_text.rectTransform;
                if (textRect != null)
                {
                    var preferred = wrapper.t_text.GetPreferredValues(label);
                    var height = textRect.sizeDelta.y > 0f ? textRect.sizeDelta.y : 40f;
                    var width = preferred.x > 0f ? preferred.x : textRect.sizeDelta.x;
                    if (width > 0f)
                    {
                        textRect.sizeDelta = new Vector2(width, height);
                    }
                }

                wrapper.t_text.ForceMeshUpdate(false, false);
                wrapper.Refresh();
                return;
            }

            var tmp = buttonObj.GetComponentInChildren<TMPro.TextMeshProUGUI>();
            if (tmp != null)
            {
                tmp.text = label;
            }
        }
    }
}
