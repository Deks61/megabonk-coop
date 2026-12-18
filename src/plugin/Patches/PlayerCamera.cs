using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(PlayerCamera))]
    internal class PlayerCameraPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();

        private static bool ShouldSuppressDeathCamera()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return false;
            }

            if (Scripts.CameraSwitcher.IsLocalSpectating)
            {
                return true;
            }

            var isGameOverVisible = UiManager.Instance?.deathScreen != null
                && UiManager.Instance.deathScreen.gameObject.activeInHierarchy;
            return !isGameOverVisible && (GameManager.Instance?.player?.IsDead() is true);
        }

        /// <summary>While spectating, camera input drives the camera switcher instead.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerCamera.CameraInput))]
        public static bool CameraInput_Prefix(PlayerCamera __instance, Vector3 playerRotation)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (Plugin.Instance?.CameraSwitcher != null && Plugin.Instance.CameraSwitcher.IsSpectating)
            {
                if (Scripts.CameraSwitcher.IsSpectatorInputBlocked(allowWhenDead: true))
                {
                    return false;
                }

                Plugin.Instance.CameraSwitcher.UpdateFromPlayerRotation(playerRotation);
                return false;
            }

            return true;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerCamera.DeathCam))]
        public static bool DeathCam_Prefix()
        {
            return !ShouldSuppressDeathCamera();
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerCamera.DeathCamera))]
        public static bool DeathCamera_Prefix(PlayerCamera __instance)
        {
            if (!ShouldSuppressDeathCamera())
            {
                return true;
            }

            if (__instance?.deathCamera != null)
            {
                __instance.deathCamera.enabled = false;
            }

            return false;
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerCamera.SetCameraState))]
        public static bool SetCameraState_Prefix(PlayerCamera.ECameraState state)
        {
            if (state == PlayerCamera.ECameraState.Death && ShouldSuppressDeathCamera())
            {
                return false;
            }

            return true;
        }
    }
}
