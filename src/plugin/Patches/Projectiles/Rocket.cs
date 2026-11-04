using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using MonoMod.Utils;
using System.Collections.Generic;

namespace OmniBonk.Patches.Projectiles
{
    [HarmonyPatch(typeof(Rocket))]
    internal static class RocketPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        /// <summary>
        /// OB-25: by instance id, because Il2CppInterop caches wrappers weakly and <c>DynamicData</c> keys on
        /// the wrapper, so its "ownerId" tag is lost once the wrapper is collected. Main thread only.
        /// </summary>
        private static readonly HashSet<int> receivedRockets = [];

        internal static void MarkReceived(Rocket rocket)
        {
            if (rocket != null)
            {
                receivedRockets.Add(rocket.GetInstanceID());
            }
        }

        internal static void Reset() => receivedRockets.Clear();

        private static bool IsReceived(Rocket rocket)
            => receivedRockets.Contains(rocket.GetInstanceID())
               || DynamicData.For(rocket).Get<uint?>("ownerId").HasValue;

        /// <summary>
        /// Prefix-false on clients for received rockets: <c>Rocket</c> is not a <c>ProjectileBase</c>, and its
        /// FixedUpdate flies and detonates on the local clock. Keyed on <c>ownerId</c>: weaponBase is only on the parent.
        /// <b>UNVERIFIED:</b> the timeout field offset (Ghidra shows <c>weaponBase+4</c>); nothing here depends on it.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Rocket.FixedUpdate))]
        public static bool MyFixedUpdate_Prefix(Rocket __instance, out bool __state)
        {
            __state = false;

            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var isHost = synchronizationService.IsServerMode() ?? false;

            if (!isHost)
            {
                return !IsReceived(__instance);
            }

            var netPlayer = playerManagerService.GetNetPlayerByWeapon(__instance.weaponBase);
            if (netPlayer == null)
            {
                return true;
            }

            // Host only, matching the finalizer's pop.
            playerManagerService.AddGetNetplayerPositionRequest(netPlayer.ConnectionId);
            __state = true;

            return true;
        }

        /// <summary>Prefix-false on clients for received rockets: it spawns the explosion and pools the rocket.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Rocket.ProjectileDone))]
        public static bool ProjectileDone_Prefix(Rocket __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var isHost = synchronizationService.IsServerMode() ?? false;
            if (isHost)
            {
                // OB-58: weapon rockets only.
                if (__instance.weaponBase != null)
                {
                    Helpers.ExplosionDiagnostics.HostRocketDone();
                }

                return true;
            }

            return !IsReceived(__instance);
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(Rocket.FixedUpdate))]
        public static void MyFixedUpdate_Finalizer(bool __state)
        {
            if (!__state)
            {
                return;
            }

            playerManagerService.UnqueueNetplayerPositionRequest();
        }
    }

    [HarmonyPatch(typeof(ProjectileRocket))]
    internal static class ProjectileRocketPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(ProjectileRocket.TryInit))]
        public static bool TryInit_Prefix(ProjectileRocket __instance, out bool __state)
        {
            __state = false;

            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var isHost = synchronizationService.IsServerMode() ?? false;
            if (!isHost)
            {
                return true;
            }

            var netPlayer = Plugin.Services.GetService<IPlayerManagerService>().GetNetPlayerByWeapon(__instance.weaponBase);
            if (netPlayer == null)
            {
                return true;
            }

            playerManagerService.AddGetNetplayerPositionRequest(netPlayer.ConnectionId);

            __state = true;

            return true;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(ProjectileRocket.TryInit))]
        public static void TryInit_Finalizer(bool __state)
        {
            if (!__state)
            {
                return;
            }

            playerManagerService.UnqueueNetplayerPositionRequest();
        }
    }
}
