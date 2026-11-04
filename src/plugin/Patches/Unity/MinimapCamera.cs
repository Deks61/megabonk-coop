using Assets.Scripts.Actors.Player;
using Assets.Scripts.Camera;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.Unity
{
    [HarmonyPatch(typeof(MinimapCamera))]
    internal static class MinimapCameraPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        /// <summary>
        /// OB-17: prefix-false with no local player; VA <c>0x1804B2D60</c> reads <c>MyPlayer.Instance.transform</c>
        /// unchecked. <b>UNVERIFIED</b>, not run in-game.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MinimapCamera.UpdateArrows))]
        public static bool UpdateArrows_Prefix(MinimapCamera __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            // Unity's operator: a destroyed player reads as null too.
            if (MyPlayer.Instance == null)
            {
                return false;
            }

            PruneDeadArrows(__instance);
            return true;
        }

        private static readonly System.Collections.Generic.List<UnityEngine.Transform> deadArrowKeys = [];

        /// <summary>Avatars are rebuilt at stage transitions; UpdateArrows would dereference the dead ones.</summary>
        private static void PruneDeadArrows(MinimapCamera camera)
        {
            var arrows = camera != null ? camera.arrowDict : null;
            if (arrows == null || arrows.Count == 0)
            {
                return;
            }

            deadArrowKeys.Clear();
            foreach (var entry in arrows)
            {
                if (entry.Key == null || entry.Value == null)
                {
                    deadArrowKeys.Add(entry.Key);
                }
            }

            if (deadArrowKeys.Count == 0)
            {
                return;
            }

            foreach (var key in deadArrowKeys)
            {
                if (arrows.TryGetValue(key, out var arrow) && arrow != null)
                {
                    UnityEngine.Object.Destroy(arrow.gameObject);
                }

                arrows.Remove(key);
            }

            Plugin.Log.LogInfo($"[minimap] dropped {deadArrowKeys.Count} arrow(s) whose target was destroyed.");
            deadArrowKeys.Clear();
        }

        /// <summary>
        /// Prefix-false for a duplicate: <c>AddArrow</c> (VA <c>0x1804B16F0</c>) does an unchecked Add that threw
        /// every frame. <b>UNVERIFIED</b>, not run in-game.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MinimapCamera.AddArrow))]
        public static bool AddArrow_Prefix(MinimapCamera __instance, UnityEngine.Transform target)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var arrows = __instance.arrowDict;
            return target == null || arrows == null || !arrows.ContainsKey(target);
        }
    }
}
