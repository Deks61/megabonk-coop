using Assets.Scripts.Inventory__Items__Pickups.Pickups;
using OmniBonk.Common.Models;
using OmniBonk.Extensions;
using MonoMod.Utils;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace OmniBonk.Services
{
    public interface IPickupManagerService
    {
        public IEnumerable<PickupModel> GetAllPickups();
        public IEnumerable<(uint, Pickup)> GetAllPickupXp();
        public uint AddSpawnedPickup(Pickup pickup);

        /// <summary>OB-5 merges can alias two ids to one object.</summary>
        int TrackedPickupCount { get; }
        public void SetSpawnedPickup(uint pickupId, Pickup pickup);
        public Pickup GetPickupById(uint id);
        public KeyValuePair<uint, Pickup> GetPickupByReference(Pickup pickup);
        public Pickup GetSpawnedPickupById(uint id);
        public void RemoveSpawnedPickupById(uint id);
        public void ResetForNextLevel();
        public int StopFollowingDepartedPlayer(uint connectionId, UnityEngine.Transform departingTransform);
    }
    internal class PickupManagerService : IPickupManagerService
    {
        private readonly ConcurrentDictionary<uint, Pickup> spawnedPickups = [];

        public int TrackedPickupCount => spawnedPickups.Count;
        // FIX P0-3: int for Interlocked; 0 is reserved as the failure sentinel.
        private int currentPickupId = 0;

        public IEnumerable<PickupModel> GetAllPickups()
        {
            return spawnedPickups.Select(kv => kv.Value.ToModel(kv.Key)).ToList();
        }

        public Pickup GetPickupById(uint id)
        {
            if (spawnedPickups.TryGetValue(id, out var pickup))
            {
                return pickup;
            }
            return null;
        }


        /// <summary>Host side.</summary>
        public uint AddSpawnedPickup(Pickup pickup)
        {
            // FIX P0-3.
            var newId = (uint)Interlocked.Increment(ref currentPickupId);

            if (!spawnedPickups.TryAdd(newId, pickup))
            {
                Plugin.Log.LogWarning($"Attempted to add an pickup that already exists. PickupId: {newId}");
                return 0;
            }

            // OB-5.
            PickupLifetimeDiagnostics.RecordRegistered(newId);

            return newId;
        }

        /// <summary>Client side.</summary>
        public void SetSpawnedPickup(uint pickupId, Pickup pickup)
        {
            if (!spawnedPickups.TryAdd(pickupId, pickup))
            {
                Plugin.Log.LogWarning($"Attempted to add an pickup that already exists. PickupId: {pickupId}");
            }

            // OB-5: even when TryAdd loses; the id is known either way.
            PickupLifetimeDiagnostics.RecordRegistered(pickupId);
        }

        public KeyValuePair<uint, Pickup> GetPickupByReference(Pickup pickup)
        {
            return spawnedPickups.FirstOrDefault(kv => kv.Value == pickup);
        }

        public Pickup GetSpawnedPickupById(uint id)
        {
            if (spawnedPickups.TryGetValue(id, out var pickup))
            {
                return pickup;
            }
            return null;
        }

        public void RemoveSpawnedPickupById(uint id)
        {
            if (!spawnedPickups.TryRemove(id, out var pickup))
            {
                return;
            }

            if (pickup.ePickup == EPickup.Xp)            {
                PickupManager.Instance.xpList.RemovePickup(pickup);
            }
        }

        public IEnumerable<(uint, Pickup)> GetAllPickupXp()
        {
            return spawnedPickups
                .ToList()
                .Where(p => p.Value.ePickup == EPickup.Xp)
                .Select(p => (p.Key, p.Value));
        }

        /// <summary>
        /// dump.cs: <c>Pickup.target</c> at 0x38, <c>pickedUp</c> at 0x30; nulling <c>target</c> releases it.
        /// <b>UNVERIFIED:</b> whether the game re-populates <c>target</c> afterwards.
        /// </summary>
        public int StopFollowingDepartedPlayer(uint connectionId, UnityEngine.Transform departingTransform)
        {
            var stopped = 0;

            foreach (var kv in spawnedPickups.ToList())
            {
                var pickup = kv.Value;
                if (pickup == null)
                {
                    continue;
                }

                try
                {
                    // Match on target, not ownerId: not every path sets ownerId.
                    var target = pickup.target;
                    if (!IsFollowingDepartedPlayer(target, departingTransform))
                    {
                        continue;
                    }

                    // Clearing pickedUp alone does not release it.
                    pickup.target = null;
                    pickup.pickedUp = false;
                    DynamicData.For(pickup).Set("ownerId", (uint?)null);
                    stopped++;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"Could not stop pickup {kv.Key} following departed player {connectionId}: {ex.Message}");
                }
            }

            return stopped;
        }

        /// <summary>Also matches any destroyed transform (Unity null, managed non-null).</summary>
        private static bool IsFollowingDepartedPlayer(UnityEngine.Transform target, UnityEngine.Transform departingTransform)
        {
            if (target is null)
            {
                return false;
            }

            if (target == null)
            {
                return true;
            }

            return departingTransform is not null
                && departingTransform != null
                && target == departingTransform;
        }

        public void ResetForNextLevel()
        {
            Interlocked.Exchange(ref currentPickupId, 0);
            spawnedPickups.Clear();
        }
    }
}
