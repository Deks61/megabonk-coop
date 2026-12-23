using Assets.Scripts.Actors;
using Assets.Scripts.Actors.Enemies;
using Assets.Scripts.Inventory__Items__Pickups.GoldAndMoney;
using HarmonyLib;
using OmniBonk.Services;
using Microsoft.Extensions.DependencyInjection;
using System;
using UnityEngine;

namespace OmniBonk.Patches
{
    [HarmonyPatch(typeof(MoneyUtility))]
    internal static class MoneyUtilityPatches
    {
        private static readonly ISynchronizationService synchronizationService = Plugin.Services.GetService<ISynchronizationService>();
        private static readonly IPlayerManagerService playerManagerService = Plugin.Services.GetService<IPlayerManagerService>();
        private static readonly ITrackerService trackerService = Plugin.Services.GetService<ITrackerService>();

        private static int suppressRemoteMoneySpawnDepth;
        internal static bool IsSuppressingRemoteMoneySpawn => suppressRemoteMoneySpawnDepth > 0;

        internal readonly struct RemoteMoneySpawnSuppression : IDisposable
        {
            private readonly bool active;

            internal RemoteMoneySpawnSuppression(bool active)
            {
                this.active = active;
            }

            public void Dispose()
            {
                if (active)
                {
                    PopSuppressRemoteMoneySpawn();
                }
            }
        }

        internal static RemoteMoneySpawnSuppression EnterSuppressRemoteMoneySpawn()
        {
            PushSuppressRemoteMoneySpawn();
            return new RemoteMoneySpawnSuppression(true);
        }

        internal static void PushSuppressRemoteMoneySpawn()
        {
            suppressRemoteMoneySpawnDepth++;
        }

        internal static void PopSuppressRemoteMoneySpawn()
        {
            if (suppressRemoteMoneySpawnDepth > 0)
            {
                suppressRemoteMoneySpawnDepth--;
            }
        }

        /// <summary>Skips money flying when another player made the kill.</summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MoneyUtility.OnEnemyDied))]
        public static bool OnEnemyDied_Prefix(Enemy enemy, DamageContainer deathSource)
        {
            if (!synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }


            var tracks = trackerService.GetPlayerTrack();
            if (tracks.moneyFlying == 0)
            {
                return false;
            }

            tracks.moneyFlying--;

            return true;
        }

        /// <summary>
        /// Suppresses <c>MoneyUtility.SpawnMoney</c> during remote replays (pots, greed shrine, teammate kills) so
        /// flying coins do not home onto <c>MyPlayer.Instance</c>.
        /// Static non-virtual, RefRange 334653..334658, XrefRange 334553..334653 in Assembly-CSharp.dll.
        /// </summary>
        [HarmonyPrefix]
        [HarmonyPatch(nameof(MoneyUtility.SpawnMoney))]
        public static bool SpawnMoney_Prefix(int amount, Vector3 pos)
        {
            if (synchronizationService == null || !synchronizationService.HasNetplaySessionStarted())
            {
                return true;
            }

            return !IsSuppressingRemoteMoneySpawn;
        }

    }
}
