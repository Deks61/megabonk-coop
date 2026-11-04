using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;

namespace OmniBonk.Patches.SpecialAttack
{
    [HarmonyPatch(typeof(EnemySpecialAttackTargetLaser))]
    internal static class EnemySpecialAttackTargetLaserPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();

        /// <summary>The original always targets the local player.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(EnemySpecialAttackTargetLaser.FixedUpdate))]
        public static void FixedUpdate_Prefix(EnemySpecialAttackTargetLaser __instance, out bool __state)
        {
            __state = false;

            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return;
            }
            var targetId = MonoMod.Utils.DynamicData.For(__instance.enemy).Get<uint?>("targetId");
            if (targetId.HasValue)
            {
                playerManagerService.AddGetNetplayerPositionRequest(targetId.Value);
                __state = true;
            }
        }

        [HarmonyFinalizer]
        [HarmonyPatch(nameof(EnemySpecialAttackTargetLaser.FixedUpdate))]
        public static void FixedUpdate_Finalizer(bool __state)
        {
            if (!__state)
            {
                return;
            }

            playerManagerService.UnqueueNetplayerPositionRequest();
        }
    }
}
