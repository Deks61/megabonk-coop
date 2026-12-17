using Assets.Scripts.Inventory__Items__Pickups;
using Assets.Scripts.Inventory__Items__Pickups.Stats;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;


namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(TomeInventory))]
    internal class TomeInventoryPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerStasisService playerStasisService = Plugin.Services.GetService<IPlayerStasisService>();

        [HarmonyPostfix]
        [HarmonyPatch(nameof(TomeInventory.AddTome))]
        public static void AddTome_Postfix(TomeInventory __instance, TomeData tomeData, Il2CppSystem.Collections.Generic.List<StatModifier> upgradeOffer, ERarity rarity)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (!Plugin.CAN_SEND_MESSAGES)
            {
                return;
            }

            if (tomeData != null && __instance != null
                && __instance.Pointer == GameManager.Instance?.player?.inventory?.tomeInventory?.Pointer)
            {
                int level = 1;
                if (__instance.tomeLevels != null && __instance.tomeLevels.TryGetValue(tomeData.eTome, out var curLvl))
                {
                    level = curLvl;
                }
                playerStasisService?.RecordLocalTomeUpgrade(tomeData.eTome, level, rarity, upgradeOffer);
            }

            synchronizationService.OnTomeAdded(__instance, tomeData, upgradeOffer, rarity);
        }
    }
}
