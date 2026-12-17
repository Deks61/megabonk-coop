using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(PlayerCamera))]
    internal class PlayerCameraPatches
    {
        private static readonly Services.ISynchronizationService synchronizationService = Plugin.Services.GetService<Services.ISynchronizationService>();

        /// <summary>While spectating, camera input drives the camera switcher instead.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(PlayerCamera.CameraInput))]
        public static bool CameraInput_Prefix(PlayerCamera __instance, Vector3 playerRotation)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            if (Scripts.CameraSwitcher.IsSpectatorInputBlocked(allowWhenDead: true))
            {
                return true;
            }

            if (Plugin.Instance.CameraSwitcher != null && Plugin.Instance.CameraSwitcher.IsSpectating)
            {
                Plugin.Instance.CameraSwitcher.UpdateFromPlayerRotation(playerRotation);
                return false;
            }

            return true;
        }
    }
}
