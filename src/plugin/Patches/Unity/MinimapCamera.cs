using Assets.Scripts.Actors.Player;
using Assets.Scripts.Camera;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches.Unity
{
    [HarmonyPatch(typeof(MinimapCamera))]
    internal static class MinimapCameraPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        private static Transform savedParent;
        private static Vector3 savedLocalPosition;
        private static bool hasSavedAttachment;
        private static GameObject ghostAnchor;

        /// <summary>
        /// Tracks the alive parent/localPosition and self-heals if <c>MinimapCamera.Update</c> detached it while dead.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MinimapCamera.Update))]
        public static bool Update_Prefix(MinimapCamera __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var player = MyPlayer.Instance;
            if (player == null || __instance == null)
            {
                return true;
            }

            if (!player.IsDead())
            {
                var currentParent = __instance.transform.parent;
                if (currentParent != null)
                {
                    savedParent = currentParent;
                    savedLocalPosition = __instance.transform.localPosition;
                    hasSavedAttachment = true;
                }
                else
                {
                    Reattach(__instance, player, "Update self-heal");
                }
            }

            return true;
        }

        internal static void RestoreToLocalPlayer()
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            var player = ResolveLocalPlayer();
            var minimapCam = ResolveMinimapCamera(player);
            if (player == null || minimapCam == null)
            {
                return;
            }

            if (minimapCam.transform.parent == null || minimapCam.transform.parent != GetTargetParent(player))
            {
                Reattach(minimapCam, player, "revive");
            }
        }

        internal static void FollowSpectateTarget(Transform targetTransform)
        {
            if (!synchronizationService.HasNetplaySessionStarted() || targetTransform == null)
            {
                return;
            }

            var player = ResolveLocalPlayer();
            var minimapCam = ResolveMinimapCamera(player);
            if (minimapCam == null)
            {
                return;
            }

            var camTransform = minimapCam.transform;
            if (camTransform.parent != null)
            {
                if (!hasSavedAttachment)
                {
                    savedParent = camTransform.parent;
                    savedLocalPosition = camTransform.localPosition;
                    hasSavedAttachment = true;
                }

                camTransform.SetParent(null, true);
            }

            var y = hasSavedAttachment
                ? targetTransform.position.y + savedLocalPosition.y
                : camTransform.position.y;
            var x = targetTransform.position.x + (hasSavedAttachment ? savedLocalPosition.x : 0f);
            var z = targetTransform.position.z + (hasSavedAttachment ? savedLocalPosition.z : 0f);
            camTransform.position = new Vector3(x, y, z);
        }

        internal static void FollowWorldPosition(Vector3 worldPos)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (ghostAnchor == null)
            {
                ghostAnchor = new GameObject("MinimapGhostAnchor");
                UnityEngine.Object.DontDestroyOnLoad(ghostAnchor);
            }

            ghostAnchor.transform.position = worldPos;
            FollowSpectateTarget(ghostAnchor.transform);
        }

        internal static void Reset()
        {
            savedParent = null;
            savedLocalPosition = Vector3.zero;
            hasSavedAttachment = false;
            if (ghostAnchor != null)
            {
                UnityEngine.Object.Destroy(ghostAnchor);
                ghostAnchor = null;
            }
        }

        private static MyPlayer ResolveLocalPlayer()
        {
            var gm = GameManager.Instance;
            var player = gm != null ? gm.player : null;
            return player != null ? player : MyPlayer.Instance;
        }

        private static MinimapCamera ResolveMinimapCamera(MyPlayer player)
        {
            if (player == null)
            {
                return null;
            }

            var camObj = player.minimapCamera;
            return camObj != null ? camObj.GetComponent<MinimapCamera>() : null;
        }

        private static Transform GetTargetParent(MyPlayer player)
        {
            return savedParent != null ? savedParent : player.transform;
        }

        private static void Reattach(MinimapCamera minimapCam, MyPlayer player, string reason)
        {
            var parent = GetTargetParent(player);
            if (parent == null)
            {
                return;
            }

            var camTransform = minimapCam.transform;
            var localPos = hasSavedAttachment
                ? savedLocalPosition
                : new Vector3(0f, camTransform.position.y - parent.position.y, 0f);

            camTransform.SetParent(parent, false);
            camTransform.localPosition = localPos;

            Plugin.Log.LogInfo(
                $"[minimap] Re-attached MinimapCamera ({reason}) to {parent.name}, " +
                $"localPos={localPos}, worldPos={camTransform.position}.");
        }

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
