using System;
using System.Collections.Generic;
using MemoryPack;
using OmniBonk.Common.Messages;
using OmniBonk.Common.Messages.GameNetworkMessages;

namespace OmniBonk.Common.Models
{
    [MemoryPackable]
    public partial class WeaponCheckpointEntry
    {
        public int WeaponId { get; set; }
        public int Level { get; set; }
        public List<StatModifierModel> Upgrades { get; set; } = new List<StatModifierModel>();
    }

    [MemoryPackable]
    public partial class TomeCheckpointEntry
    {
        public int TomeId { get; set; }
        public int Level { get; set; }
        public int Rarity { get; set; }
        public List<StatModifierModel> Upgrades { get; set; } = new List<StatModifierModel>();
    }

    [MemoryPackable]
    public partial class ItemCheckpointEntry
    {
        public int ItemId { get; set; }
        public int Count { get; set; }
    }

    public sealed class StasisPlayerRecord
    {
        public string PersistentKey { get; set; } = string.Empty;
        public uint OriginalConnectionId { get; set; }
        public string PlayerName { get; set; } = string.Empty;
        public uint Character { get; set; }
        public string Skin { get; set; } = string.Empty;
        public uint Hat { get; set; }
        public long EnteredStasisUnixMs { get; set; }
        public int TimeoutSeconds { get; set; }
        public bool WasDeadBeforeDisconnect { get; set; }
        public PlayerProgressCheckpoint Checkpoint { get; set; } = new PlayerProgressCheckpoint();

        public long ExpiresAtUnixMs =>
            TimeoutSeconds <= 0
                ? EnteredStasisUnixMs
                : EnteredStasisUnixMs + (long)TimeoutSeconds * 1000L;

        public bool IsExpired(long nowUnixMs) => nowUnixMs >= ExpiresAtUnixMs;
    }

    /// <summary>
    /// Deterministic, thread-safe registry of disconnected players held in stasis for mid-run rejoin.
    /// </summary>
    public sealed class StasisRegistry
    {
        private readonly object _lock = new();
        private readonly Dictionary<string, StasisPlayerRecord> _byPersistentKey =
            new Dictionary<string, StasisPlayerRecord>(StringComparer.Ordinal);
        private readonly Dictionary<uint, string> _keyByConnectionId = new Dictionary<uint, string>();

        public void EnterStasis(StasisPlayerRecord record)
        {
            if (record == null)
            {
                throw new ArgumentNullException(nameof(record));
            }

            if (string.IsNullOrWhiteSpace(record.PersistentKey))
            {
                throw new ArgumentException("PersistentKey cannot be null or whitespace.", nameof(record));
            }

            lock (_lock)
            {
                if (_byPersistentKey.TryGetValue(record.PersistentKey, out var previous))
                {
                    _keyByConnectionId.Remove(previous.OriginalConnectionId);
                }

                if (_keyByConnectionId.TryGetValue(record.OriginalConnectionId, out var existingKey) &&
                    !string.Equals(existingKey, record.PersistentKey, StringComparison.Ordinal))
                {
                    _byPersistentKey.Remove(existingKey);
                }

                _byPersistentKey[record.PersistentKey] = record;
                _keyByConnectionId[record.OriginalConnectionId] = record.PersistentKey;
            }
        }

        public bool TryConsumeForRejoin(
            string persistentKey,
            long nowUnixMs,
            out StasisPlayerRecord? record)
        {
            if (string.IsNullOrWhiteSpace(persistentKey))
            {
                record = null;
                return false;
            }

            lock (_lock)
            {
                if (!_byPersistentKey.TryGetValue(persistentKey, out var found))
                {
                    record = null;
                    return false;
                }

                _byPersistentKey.Remove(persistentKey);
                _keyByConnectionId.Remove(found.OriginalConnectionId);

                if (found.IsExpired(nowUnixMs))
                {
                    record = null;
                    return false;
                }

                record = found;
                return true;
            }
        }

        public bool IsInStasis(uint connectionId)
        {
            lock (_lock)
            {
                return _keyByConnectionId.ContainsKey(connectionId);
            }
        }

        public bool HasActiveStasisPlayers(long nowUnixMs)
        {
            lock (_lock)
            {
                foreach (var record in _byPersistentKey.Values)
                {
                    if (!record.IsExpired(nowUnixMs))
                    {
                        return true;
                    }
                }

                return false;
            }
        }

        public IReadOnlyList<StasisPlayerRecord> PruneExpired(long nowUnixMs)
        {
            lock (_lock)
            {
                var expired = new List<StasisPlayerRecord>();
                foreach (var kvp in _byPersistentKey)
                {
                    if (kvp.Value.IsExpired(nowUnixMs))
                    {
                        expired.Add(kvp.Value);
                    }
                }

                foreach (var item in expired)
                {
                    _byPersistentKey.Remove(item.PersistentKey);
                    _keyByConnectionId.Remove(item.OriginalConnectionId);
                }

                return expired;
            }
        }

        public IReadOnlyList<StasisPlayerRecord> GetActiveRecords(long nowUnixMs)
        {
            lock (_lock)
            {
                var active = new List<StasisPlayerRecord>(_byPersistentKey.Count);
                foreach (var record in _byPersistentKey.Values)
                {
                    if (!record.IsExpired(nowUnixMs))
                    {
                        active.Add(record);
                    }
                }

                return active;
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _byPersistentKey.Clear();
                _keyByConnectionId.Clear();
            }
        }
    }
}
