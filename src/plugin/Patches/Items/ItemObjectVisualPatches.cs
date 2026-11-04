using Assets.Scripts.Inventory__Items__Pickups.Items.ItemImplementations;
using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using HarmonyLib;
using OmniBonk.Helpers;
using UnityEngine;

namespace OmniBonk.Patches.Items
{
    /// <summary>
    /// OB-62: Dragonfire (<c>ProcOnHitEffects</c> 0x180454C90) calls <c>Firefield.Set</c> with no weapon.
    /// A replayed copy must not damage, so both damage paths are skipped for it.
    /// </summary>
    [HarmonyPatch(typeof(Firefield))]
    internal static class FirefieldVisualPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(Firefield.Set))]
        private static void Set_Postfix(Firefield __instance, float radius, float duration, WeaponBase weaponBase)
        {
            if (weaponBase == null && !ItemVisualSync.IsReplaying && ItemVisualSync.IsSessionActive)
            {
                ItemVisualSync.CaptureFirefield(__instance, radius, duration);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(Firefield.CheckDamage))]
        private static bool CheckDamage_Prefix(Firefield __instance) => !ItemVisualSync.IsReplayedObject(__instance.gameObject);

        [HarmonyPrefix]
        [HarmonyPatch(nameof(Firefield.TryPopDamage))]
        private static bool TryPopDamage_Prefix(Firefield __instance) => !ItemVisualSync.IsReplayedObject(__instance.gameObject);
    }

    /// <summary>
    /// OB-62: Borgor (0x18043BCE0) is host-run. <c>Borgar.OnCollisionEnter</c> (0x18048AC10) heals <c>MyPlayer</c>, then
    /// <c>DestroyBorgar</c> (0x18048AB30), so client copies heal whoever eats them and an eaten burger is removed elsewhere.
    /// </summary>
    [HarmonyPatch(typeof(Borgar))]
    internal static class BorgorPatches
    {
        [HarmonyPostfix]
        [HarmonyPatch(nameof(Borgar.Set))]
        private static void Set_Postfix(Borgar __instance, int flatHeal, float ratioHeal)
        {
            if (!ItemVisualSync.IsReplaying && ItemVisualSync.IsSessionActive)
            {
                ItemVisualSync.CaptureBorgorSpawn(__instance, flatHeal, ratioHeal);
            }
        }

        private static int collisionLogs;

        [HarmonyPrefix]
        [HarmonyPatch("OnCollisionEnter")]
        private static void OnCollisionEnter_Prefix(Borgar __instance, Collision collision, out uint __state)
        {
            // Read the id now: DestroyBorgar runs inside the collision and forgets the burger.
            __state = __instance.gameObject.activeSelf ? ItemVisualSync.BorgorId(__instance) : 0;
#if DEBUG
            if (collisionLogs < 10 && ItemVisualSync.IsSessionActive)
            {
                collisionLogs++;
                var other = collision != null ? collision.gameObject : null;
                Plugin.Log.LogInfo($"[item-vfx] burger touched by {(other != null ? other.name : "?")} on layer {(other != null ? LayerMask.LayerToName(other.layer) : "?")}.");
            }
#endif
        }

        [HarmonyPostfix]
        [HarmonyPatch("OnCollisionEnter")]
        private static void OnCollisionEnter_Postfix(Borgar __instance, uint __state)
        {
            if (__state != 0 && !__instance.gameObject.activeSelf && ItemVisualSync.IsSessionActive)
            {
                ItemVisualSync.CaptureBorgorEaten(__state, __instance.transform.position);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch("DestroyBorgar")]
        private static void DestroyBorgar_Prefix(Borgar __instance)
        {
            if (!ItemVisualSync.IsReplaying)
            {
                ItemVisualSync.ForgetBorgor(__instance);
            }
        }
    }

    /// <summary>OB-62. Campfire (<c>CreateCamp</c> 0x18043D380 / <c>RemoveCamp</c> 0x18043D770) is owner-run; the camp is visual on others.</summary>
    [HarmonyPatch(typeof(Campfire))]
    internal static class CampfireVisualPatches
    {
        [HarmonyPrefix]
        [HarmonyPatch(nameof(Campfire.StartFire))]
        private static void StartFire_Prefix(Vector3 pos)
        {
            if (!ItemVisualSync.IsReplaying && ItemVisualSync.IsSessionActive)
            {
                ItemVisualSync.CaptureCampStart(pos);
            }
        }

        [HarmonyPrefix]
        [HarmonyPatch(nameof(Campfire.EndFire))]
        private static void EndFire_Prefix()
        {
            if (!ItemVisualSync.IsReplaying && ItemVisualSync.IsSessionActive)
            {
                ItemVisualSync.CaptureCampEnd();
            }
        }
    }

    /// <summary>OB-62: <c>Explode</c> (0x18043A990) instantiates <c>lanternExplosion</c> once, then moves and re-activates it.</summary>
    [HarmonyPatch(typeof(ItemBobLantern), nameof(ItemBobLantern.Explode))]
    internal static class BobLanternVisualPatches
    {
        private static void Postfix(ItemBobLantern __instance)
        {
            if (!ItemVisualSync.IsReplaying && ItemVisualSync.IsSessionActive)
            {
                ItemVisualSync.CaptureLantern(__instance.explosionPrefab);
            }
        }
    }
}
