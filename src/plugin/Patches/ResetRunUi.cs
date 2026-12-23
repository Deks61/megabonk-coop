using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Helpers;
using OmniBonk.Scripts;
using OmniBonk.Scripts.Modal;
using OmniBonk.Services;
using TMPro;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(global::ResetRunUi), nameof(global::ResetRunUi.Update))]
    internal static class ResetRunUiPatches
    {
        private static ISynchronizationService synchronizationService;
        private static bool wasQuickResetHeld;

        internal static void Reset()
        {
            wasQuickResetHeld = false;
        }

        [HarmonyPrefix]
        public static bool Update_Prefix(global::ResetRunUi __instance)
        {
            synchronizationService ??= Plugin.Services?.GetService<ISynchronizationService>();
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                wasQuickResetHeld = false;
                return true;
            }

            if (__instance != null)
            {
                __instance.holding = false;
                __instance.restarting = false;
                __instance.startedHoldingTime = 0f;
                if (__instance.content != null && __instance.content.gameObject != null && __instance.content.gameObject.activeSelf)
                {
                    __instance.content.gameObject.SetActive(false);
                }
            }

            var quickResetHeld = IsQuickResetHeld();
            if (quickResetHeld && !wasQuickResetHeld && !IsInputBlocked())
            {
                MultiplayerRerollBanner.Show();
            }

            wasQuickResetHeld = quickResetHeld;
            return false;
        }

        private static bool IsQuickResetHeld()
        {
            try
            {
                var actionName = MyInputManager.QuickReset;
                if (!string.IsNullOrEmpty(actionName) && MyInputManager.GetButton(actionName))
                {
                    return true;
                }
            }
            catch
            {
                // Ignore transient input manager state during transitions.
            }

            try
            {
                return BepInEx.Unity.IL2CPP.UnityEngine.Input.GetKeyInt(
                    (BepInEx.Unity.IL2CPP.UnityEngine.KeyCode)UnityEngine.KeyCode.R);
            }
            catch
            {
                return false;
            }
        }

        private static bool IsInputBlocked()
        {
            if (IsTypingInTextInput())
            {
                return true;
            }

            try
            {
                var uiManager = UiManager.Instance;
                if (uiManager != null)
                {
                    if (uiManager.pause != null && uiManager.pause.IsPaused())
                    {
                        return true;
                    }

                    if (CameraSwitcher.IsDeathScreenVisible(uiManager.deathScreen))
                    {
                        return true;
                    }

                    if (uiManager.encounterWindows != null && uiManager.encounterWindows.encounterInProgress)
                    {
                        return true;
                    }
                }

                if (LobbyPanel.Current != null)
                {
                    return true;
                }

                if (Plugin.Instance != null && Plugin.Instance.HasActiveBlockingModal())
                {
                    return true;
                }
            }
            catch
            {
                // If UI state cannot be inspected, fail closed against showing spurious banners.
                return true;
            }

            return false;
        }

        private static bool IsTypingInTextInput()
        {
            try
            {
                var selected = EventSystem.current?.currentSelectedGameObject;
                if (selected == null)
                {
                    return false;
                }

                return selected.GetComponent<TMP_InputField>() != null
                    || selected.GetComponent<InputField>() != null;
            }
            catch
            {
                return false;
            }
        }
    }
}
