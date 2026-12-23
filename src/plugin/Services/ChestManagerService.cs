
using Assets.Scripts.Inventory__Items__Pickups.Interactables;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace OmniBonk.Services
{
    public interface IChestManagerService
    {
        public uint AddChest(Object chestObject);

        public void PushNextChestId(uint chestId);
        public void DiscardPendingChestId(uint chestId);
        public uint? SetNextChest(Object chestObject);
        public Object? GetChest(uint chestId);
        public void RemoveChest(uint chestId);
        public bool MarkChestProcessed(uint chestId);
        public bool IsChestProcessed(uint chestId);
        public KeyValuePair<uint, Object> GetChestByReference(OpenChest instance);
        public void RecordChestTransform(uint chestId, Vector3 position, Quaternion rotation);
        public IReadOnlyList<(uint ChestId, Vector3 Position, Quaternion Rotation)> GetAllActiveChestSpawns();
        public void ResetForNextLevel();
    }
    public class ChestManagerService : IChestManagerService
    {
        private readonly ConcurrentDictionary<uint, Object> chests = [];
        private readonly ConcurrentDictionary<uint, (Vector3 Position, Quaternion Rotation)> chestTransforms = [];
        private readonly ConcurrentDictionary<uint, byte> processedChestIds = [];
        private readonly object nextIdsLock = new();
        private readonly Queue<uint> nextIds = [];
        private uint nextChestId = 0;
        public uint AddChest(Object chestObject)
        {
            var chestId = nextChestId++;

            chests.TryAdd(chestId, chestObject);

            return chestId;
        }

        public void PushNextChestId(uint chestId)
        {
            lock (nextIdsLock)
            {
                nextIds.Enqueue(chestId);
            }
        }

        public void DiscardPendingChestId(uint chestId)
        {
            lock (nextIdsLock)
            {
                if (nextIds.Count == 0)
                {
                    return;
                }

                var retained = new Queue<uint>(nextIds.Count);
                var discarded = false;
                while (nextIds.Count > 0)
                {
                    var id = nextIds.Dequeue();
                    if (!discarded && id == chestId)
                    {
                        discarded = true;
                        continue;
                    }
                    retained.Enqueue(id);
                }

                while (retained.Count > 0)
                {
                    nextIds.Enqueue(retained.Dequeue());
                }
            }
        }

        public uint? SetNextChest(Object chestObject)
        {
            uint chestId;
            lock (nextIdsLock)
            {
                if (!nextIds.TryDequeue(out chestId))
                {
                    Plugin.Log.LogWarning($"No chest id available for spawned chest.");
                    return null;
                }
            }

            chests.TryAdd(chestId, chestObject);
            return chestId;
        }

        public Object? GetChest(uint chestId)
        {
            chests.TryGetValue(chestId, out var chestObject);
            return chestObject;
        }
        public void RemoveChest(uint chestId)
        {
            chests.TryRemove(chestId, out _);
            chestTransforms.TryRemove(chestId, out _);
        }

        public bool MarkChestProcessed(uint chestId)
        {
            return processedChestIds.TryAdd(chestId, 0);
        }

        public bool IsChestProcessed(uint chestId)
        {
            return processedChestIds.ContainsKey(chestId);
        }

        public KeyValuePair<uint, Object> GetChestByReference(OpenChest instance)
        {
            if (instance == null)
            {
                return new KeyValuePair<uint, Object>(0, null);
            }

            var targetGameObject = instance.gameObject;
            if (targetGameObject == null)
            {
                return new KeyValuePair<uint, Object>(0, null);
            }

            // Instance id, not `.Pointer`: unity-libs UnityEngine.Object does not derive from Il2CppObjectBase.
            var targetId = targetGameObject.GetInstanceID();
            if (targetId == 0)
            {
                return new KeyValuePair<uint, Object>(0, null);
            }

            foreach (var kvp in chests)
            {
                if (kvp.Value != null && kvp.Value.GetInstanceID() == targetId)
                {
                    return kvp;
                }
            }

            return new KeyValuePair<uint, Object>(0, null);
        }

        public void RecordChestTransform(uint chestId, Vector3 position, Quaternion rotation)
        {
            chestTransforms[chestId] = (position, rotation);
        }

        public IReadOnlyList<(uint ChestId, Vector3 Position, Quaternion Rotation)> GetAllActiveChestSpawns()
        {
            var list = new List<(uint ChestId, Vector3 Position, Quaternion Rotation)>();
            foreach (var kv in chests)
            {
                if (kv.Value == null)
                {
                    continue;
                }

                if (chestTransforms.TryGetValue(kv.Key, out var tr))
                {
                    list.Add((kv.Key, tr.Position, tr.Rotation));
                }
            }

            return list;
        }

        public void ResetForNextLevel()
        {
            nextChestId = 0;
            lock (nextIdsLock)
            {
                nextIds.Clear();
            }
            chests.Clear();
            chestTransforms.Clear();
            processedChestIds.Clear();
        }
    }
}
