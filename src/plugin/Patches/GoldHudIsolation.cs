using Assets.Scripts.Actors.Player;
using HarmonyLib;
using Microsoft.Extensions.DependencyInjection;
using OmniBonk.Services;
using System;
using System.Globalization;

namespace OmniBonk.Patches
{
    /// <summary>
    /// Keeps <c>KillsAndGoldCounter</c> synced to the local player's gold and ignores remote inventories.
    /// NOTE: <c>KillsAndGoldCounter.OnGoldIncrease</c> is intentionally NOT patched (no CachedScanResults / ICF risk).
    /// Verified non-virtual, distinct XrefRanges in Assembly-CSharp.dll:
    /// - OnInventoryInitialized: 266728..266732
    /// - Update: 266732..266734
    /// - UpdateGoldCounter: RefRange 266768..266771, XrefRange 266748..266768
    /// </summary>
    [HarmonyPatch(typeof(KillsAndGoldCounter))]
    internal static class KillsAndGoldCounterPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        private static int lastDisplayedGold = int.MinValue;
        private static int lastCounterId;
        private static bool isUpdatingGoldCounter;

        private static void ResetCacheIfNeeded()
        {
            if (lastCounterId != 0 || lastDisplayedGold != int.MinValue)
            {
                lastDisplayedGold = int.MinValue;
                lastCounterId = 0;
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(KillsAndGoldCounter.OnInventoryInitialized))]
        public static bool OnInventoryInitialized_Prefix(PlayerInventory inv)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            return inv == null || playerManagerService == null || !playerManagerService.IsRemotePlayerInventory(inv);
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(KillsAndGoldCounter.Update))]
        public static void Update_Postfix(KillsAndGoldCounter __instance)
        {
            if (__instance == null || isUpdatingGoldCounter)
            {
                return;
            }

            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                ResetCacheIfNeeded();
                return;
            }

            var localPlayer = MyPlayer.Instance;
            var inv = localPlayer != null ? localPlayer.inventory : null;
            if (inv == null)
            {
                ResetCacheIfNeeded();
                return;
            }

            var goldInt = (int)Math.Floor((double)inv.gold);
            if (__instance.GetInstanceID() == lastCounterId && goldInt == lastDisplayedGold)
            {
                return;
            }

            isUpdatingGoldCounter = true;
            try
            {
                __instance.UpdateGoldCounter();
            }
            finally
            {
                isUpdatingGoldCounter = false;
            }
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(KillsAndGoldCounter.UpdateGoldCounter))]
        public static void UpdateGoldCounter_Postfix(KillsAndGoldCounter __instance)
        {
            if (__instance == null)
            {
                return;
            }

            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                ResetCacheIfNeeded();
                return;
            }

            var localPlayer = MyPlayer.Instance;
            var inv = localPlayer != null ? localPlayer.inventory : null;
            if (inv == null)
            {
                ResetCacheIfNeeded();
                return;
            }

            var goldInt = (int)Math.Floor((double)inv.gold);
            lastDisplayedGold = goldInt;
            lastCounterId = __instance.GetInstanceID();

            if (__instance.t_gold != null)
            {
                __instance.t_gold.text = $"<size=110%><sprite name=gold></size> {goldInt.ToString("N0", CultureInfo.InvariantCulture)}";
            }
        }
    }

    /// <summary>
    /// Ignores remote inventories in <c>XpAndGoldHUD.OnGoldIncrease</c> so teammate gold changes do not pop up locally.
    /// Verified non-virtual, distinct XrefRange in Assembly-CSharp.dll: 267766..267768.
    /// </summary>
    [HarmonyPatch(typeof(XpAndGoldHUD))]
    internal static class XpAndGoldHUDPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        [HarmonyPrefix]
        [HarmonyPatch(nameof(XpAndGoldHUD.OnGoldIncrease))]
        public static bool OnGoldIncrease_Prefix(PlayerInventory inv, int amount)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            return inv == null || playerManagerService == null || !playerManagerService.IsRemotePlayerInventory(inv);
        }
    }
}
