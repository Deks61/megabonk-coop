using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Services;

namespace OmniBonk.Patches
{
    /// <summary>
    /// Forces local money pickups to credit <c>MyPlayer.Instance.inventory</c> with local stats even if a remote
    /// <c>NetPlayer</c> position request is active on the stack.
    /// Non-virtual, distinct XrefRanges in Assembly-CSharp.dll: FixedUpdate (247355..247380), Pickup (247387..247405).
    /// </summary>
    [HarmonyPatch(typeof(MoneyFlying))]
    internal static class MoneyFlyingPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();

        internal static int localGoldPickupDepth;
        internal static bool IsInLocalMoneyPickup => localGoldPickupDepth > 0;

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MoneyFlying.FixedUpdate))]
        public static void FixedUpdate_Prefix(out bool __state)
        {
            if (synchronizationService != null && synchronizationService.HasNetplaySessionStarted())
            {
                localGoldPickupDepth++;
                __state = true;
                return;
            }

            __state = false;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(MoneyFlying.FixedUpdate))]
        public static void FixedUpdate_Finalizer(bool __state)
        {
            if (__state && localGoldPickupDepth > 0)
            {
                localGoldPickupDepth--;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(MoneyFlying.Pickup))]
        public static void Pickup_Prefix(out bool __state)
        {
            if (synchronizationService != null && synchronizationService.HasNetplaySessionStarted())
            {
                localGoldPickupDepth++;
                __state = true;
                return;
            }

            __state = false;
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(MoneyFlying.Pickup))]
        public static void Pickup_Finalizer(bool __state)
        {
            if (__state && localGoldPickupDepth > 0)
            {
                localGoldPickupDepth--;
            }
        }
    }
}
