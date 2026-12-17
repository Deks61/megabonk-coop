using Assets.Scripts.Inventory__Items__Pickups.Stats;
using Assets.Scripts.Managers;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using HarmonyLib;
using Il2CppSystem.Collections.Generic;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System.Linq;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(WeaponInventory))]
    public static class WeaponInventoryPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();
        private static readonly IPlayerStasisService playerStasisService = Plugin.Services.GetService<IPlayerStasisService>();

        /// <summary>OB-19: report once per session.</summary>
        private static bool hasReportedForeignInventory = false;

        [HarmonyPostfix]
        [HarmonyPatch(nameof(WeaponInventory.AddWeapon))]
        public static void AddWeapon_Post(WeaponInventory __instance, WeaponData weaponData, List<StatModifier> upgradeOffer)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (!Plugin.CAN_SEND_MESSAGES)
            {
                return;
            }

            // OB-19 diagnostic: the send is stamped with the local owner even for a remote inventory.
            ReportIfForeignInventory(__instance);

            if (weaponData != null && __instance != null
                && __instance.Pointer == GameManager.Instance?.player?.inventory?.weaponInventory?.Pointer)
            {
                int level = 1;
                if (__instance.weapons != null && __instance.weapons.TryGetValue(weaponData.eWeapon, out var wBase) && wBase != null)
                {
                    level = wBase.level;
                }
                playerStasisService?.RecordLocalWeaponUpgrade(weaponData.eWeapon, level, upgradeOffer);
            }

            synchronizationService.OnWeaponAdded(__instance, weaponData, upgradeOffer);

        }

        /// <summary>OB-19. Compares by native pointer identity; <c>is</c>/<c>as</c> test the managed wrapper.</summary>
        private static void ReportIfForeignInventory(WeaponInventory instance)
        {
            if (hasReportedForeignInventory || instance == null)
            {
                return;
            }

            var localInventory = GameManager.Instance?.player?.inventory?.weaponInventory;
            if (localInventory == null)
            {
                // Cannot tell; claim nothing.
                return;
            }

            if (instance.Pointer == localInventory.Pointer)
            {
                return;
            }

            hasReportedForeignInventory = true;

            var owner = playerManagerService.GetAllSpawnedNetPlayers()
                .FirstOrDefault(np => np != null
                                      && np.Inventory != null
                                      && np.Inventory.weaponInventory != null
                                      && np.Inventory.weaponInventory.Pointer == instance.Pointer);

            Plugin.Log.LogWarning(
                "[weapon-owner] OB-19 CONFIRMED: AddWeapon fired on an inventory that is NOT the " +
                $"local player's{(owner != null ? $" (it belongs to peer {owner.ConnectionId})" : " (owner unidentified)")}, " +
                "and the broadcast stamps it as the local player's weapon. Reported once per " +
                "session. See OB-19 in docs/netplay/08-observed-bugs.md.");
        }

        /// <summary>OB-19.</summary>
        public static void ResetForeignInventoryReport()
        {
            hasReportedForeignInventory = false;
        }

        /// <summary>Prevent weapons tick on client (Server side only)</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(WeaponInventory.Tick))]
        public static bool Tick_Prefix(WeaponInventory __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            var isServer = synchronizationService.IsServerMode() ?? false;

            if (!isServer)
            {
                return false;
            }

            return true;
        }

        [HarmonyPostfix]
        [HarmonyPatch(nameof(WeaponInventory.ToggleWeapon))]
        public static void ToggleWeapon_Postfix(WeaponInventory __instance, EWeapon eWeapon, bool enable)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            if (!Plugin.CAN_SEND_MESSAGES)
            {
                return;
            }

            synchronizationService.OnWeaponToggled(__instance, eWeapon, enable);
        }
    }
}
