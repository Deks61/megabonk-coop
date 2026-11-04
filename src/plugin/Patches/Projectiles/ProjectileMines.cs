using Assets.Scripts.Inventory__Items__Pickups.Weapons;
using HarmonyLib;
using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using UnityEngine;

namespace OmniBonk.Patches.Projectiles
{
    /// <summary>
    /// OB-58: clients draw only the host's mine explosions; only the host knows when one exploded.
    /// <c>MyFixedUpdate</c> (0x1804EEF10) calls <c>Explode</c> (0x1804EE9A0); most mines instead time out
    /// via <c>CheckTimeout</c> (0x18042BB30) with no explosion.
    /// </summary>
    [HarmonyPatch(typeof(ProjectileMines))]
    internal static class ProjectileMinesPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly INetTransport transport = Plugin.Services.GetService<INetTransport>();

        /// <summary>
        /// A client never runs <c>TryInit</c> (0x1804EF150) on a received mine. From dump.cs offsets:
        /// scaleMultiplier (0x84) = clamp(1 + 0.3 x (size - 1), 1, 3), checkRadius (0x78) = 2 x scaleMultiplier
        /// (.rdata 0x18262EC7C = 1, 0x18262EDB8 = 0.3, 0x18262ECA8 = 3).
        /// Its rb.MovePosition to MyPlayer is deliberately not copied.
        /// </summary>
        internal static void InitReceived(ProjectileMines mine, WeaponBase weapon)
        {
            var size = weapon != null ? WeaponUtility.GetAttackSizeMultiplier(weapon) : 1f;
            var scale = Mathf.Clamp(1f + 0.3f * (size - 1f), 1f, 3f);

            mine.spawnedAtTime = Assets.Scripts.Utility.MyTime.time;
            mine.scaleMultiplier = scale;
            mine.checkRadius = 2f * scale;
            mine.nextCheckTime = 0f;
            mine.transform.localScale = Vector3.zero;
        }

        /// <summary>Prefix-false on clients for received mines: their explosions come from the host.</summary>
        [HarmonyPrefix]
        [HarmonyPatch("MyFixedUpdate")]
        private static bool MyFixedUpdate_Prefix(ProjectileMines __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted() || (synchronizationService.IsServerMode() ?? false))
            {
                return true;
            }

            return !ProjectileBasePatches.IsReceived(__instance);
        }

        [HarmonyPostfix]
        [HarmonyPatch("Explode")]
        private static void Explode_Postfix(ProjectileMines __instance)
        {
            if (!synchronizationService.HasNetplaySessionStarted() || synchronizationService.IsServerMode() != true)
            {
                return;
            }

            Helpers.ExplosionDiagnostics.HostMineExploded();
            transport.SendToAllClients(
                new MineExploded
                {
                    Position = Helpers.Quantizer.Quantize(__instance.transform.position),
                    Scale = __instance.projectileRadius,
                },
                NetDelivery.ReliableUnordered);
        }

        /// <summary>Main thread.</summary>
        internal static void OnReceivedMineExploded(MineExploded exploded)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }

            var explosion = Assets.Scripts.Objects.Pooling.PoolManager.Instance?.explosionPool?.Get();
            if (explosion == null)
            {
                return;
            }

            explosion.transform.position = Helpers.Quantizer.Dequantize(exploded.Position);
            explosion.transform.localScale = Vector3.one * exploded.Scale;
            explosion.SetActive(true);
            Helpers.ExplosionDiagnostics.DrewMine();
        }
    }
}
