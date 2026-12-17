using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Models
{
    public enum WorldPingKind : byte
    {
        Location = 0,
        Chest = 1,
        FreeChest = 2,
        Shrine = 3,
        BossSpawner = 4,
        Boss = 5,
        CoffinReviver = 6,
        VendorOrUtility = 7,
        Enemy = 8
    }

    public enum WorldPingTargetSource : byte
    {
        None = 0,
        Enemy = 1,
        ChestManager = 2,
        SpawnedObject = 3
    }

    public sealed record ActiveWorldPing(
        uint SenderId,
        uint PingSequence,
        WorldPingKind Kind,
        double CreatedAtSeconds,
        double ExpiresAtSeconds);

    /// <summary>
    /// Enforces per-player ping cooldown (0.4s default), max active pings per sender (2 default,
    /// evicting the oldest sequence on the 3rd ping), and kind-based TTL (10s default, 15s for
    /// Boss, BossSpawner, and CoffinReviver).
    /// </summary>
    public sealed class WorldPingQuotaTracker
    {
        public const double DefaultCooldownSeconds = 0.4;
        public const int DefaultMaxActivePerSender = 2;
        public const double DefaultTtlSeconds = 10.0;
        public const double PriorityTtlSeconds = 15.0;

        private readonly double _cooldownSeconds;
        private readonly int _maxActivePerSender;
        private readonly object _lock = new();
        private readonly Dictionary<uint, double> _lastSentSeconds = new();
        private readonly Dictionary<uint, uint> _nextSequenceBySender = new();
        private readonly Dictionary<uint, List<ActiveWorldPing>> _activeBySender = new();

        public WorldPingQuotaTracker(
            double cooldownSeconds = DefaultCooldownSeconds,
            int maxActivePerSender = DefaultMaxActivePerSender)
        {
            if (cooldownSeconds < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(cooldownSeconds));
            }

            if (maxActivePerSender < 1)
            {
                throw new ArgumentOutOfRangeException(nameof(maxActivePerSender));
            }

            _cooldownSeconds = cooldownSeconds;
            _maxActivePerSender = maxActivePerSender;
        }

        public static double GetTtlSeconds(WorldPingKind kind)
        {
            switch (kind)
            {
                case WorldPingKind.Boss:
                case WorldPingKind.BossSpawner:
                case WorldPingKind.CoffinReviver:
                    return PriorityTtlSeconds;
                default:
                    return DefaultTtlSeconds;
            }
        }

        public bool CanSendPing(uint senderId, double nowSeconds)
        {
            lock (_lock)
            {
                return !_lastSentSeconds.TryGetValue(senderId, out var lastSent) ||
                       nowSeconds - lastSent >= _cooldownSeconds;
            }
        }

        public bool TryRecordLocalPing(
            uint senderId,
            WorldPingKind kind,
            double nowSeconds,
            out uint assignedSequence,
            out IReadOnlyList<uint> evictedSequences)
        {
            lock (_lock)
            {
                PruneExpiredLocked(nowSeconds);

                if (_lastSentSeconds.TryGetValue(senderId, out var lastSent) &&
                    nowSeconds - lastSent < _cooldownSeconds)
                {
                    assignedSequence = 0;
                    evictedSequences = Array.Empty<uint>();
                    return false;
                }

                var nextSeq = _nextSequenceBySender.TryGetValue(senderId, out var current)
                    ? current + 1u
                    : 1u;
                _nextSequenceBySender[senderId] = nextSeq;
                _lastSentSeconds[senderId] = nowSeconds;

                evictedSequences = AddActivePingLocked(senderId, nextSeq, kind, nowSeconds);
                assignedSequence = nextSeq;
                return true;
            }
        }

        public bool TryAcceptPing(
            uint senderId,
            uint pingSequence,
            WorldPingKind kind,
            double nowSeconds,
            out IReadOnlyList<uint> evictedSequences,
            bool enforceCooldown = false)
        {
            lock (_lock)
            {
                PruneExpiredLocked(nowSeconds);

                if (enforceCooldown &&
                    _lastSentSeconds.TryGetValue(senderId, out var lastSent) &&
                    nowSeconds - lastSent < _cooldownSeconds)
                {
                    evictedSequences = Array.Empty<uint>();
                    return false;
                }

                _lastSentSeconds[senderId] = nowSeconds;
                if (!_nextSequenceBySender.TryGetValue(senderId, out var current) || pingSequence > current)
                {
                    _nextSequenceBySender[senderId] = pingSequence;
                }

                evictedSequences = AddActivePingLocked(senderId, pingSequence, kind, nowSeconds);
                return true;
            }
        }

        public IReadOnlyList<(uint SenderId, uint PingSequence)> PruneExpired(double nowSeconds)
        {
            lock (_lock)
            {
                return PruneExpiredLocked(nowSeconds);
            }
        }

        public IReadOnlyList<ActiveWorldPing> GetActivePings(double nowSeconds)
        {
            lock (_lock)
            {
                var result = new List<ActiveWorldPing>();
                foreach (var kvp in _activeBySender)
                {
                    foreach (var entry in kvp.Value)
                    {
                        if (entry.ExpiresAtSeconds > nowSeconds)
                        {
                            result.Add(entry);
                        }
                    }
                }

                return result;
            }
        }

        public IReadOnlyList<ActiveWorldPing> GetActivePingsForSender(uint senderId, double nowSeconds)
        {
            lock (_lock)
            {
                if (!_activeBySender.TryGetValue(senderId, out var list))
                {
                    return Array.Empty<ActiveWorldPing>();
                }

                var result = new List<ActiveWorldPing>(list.Count);
                foreach (var entry in list)
                {
                    if (entry.ExpiresAtSeconds > nowSeconds)
                    {
                        result.Add(entry);
                    }
                }

                return result;
            }
        }

        public void Clear()
        {
            lock (_lock)
            {
                _lastSentSeconds.Clear();
                _nextSequenceBySender.Clear();
                _activeBySender.Clear();
            }
        }

        private IReadOnlyList<uint> AddActivePingLocked(
            uint senderId,
            uint pingSequence,
            WorldPingKind kind,
            double nowSeconds)
        {
            if (!_activeBySender.TryGetValue(senderId, out var list))
            {
                list = new List<ActiveWorldPing>();
                _activeBySender[senderId] = list;
            }

            var evicted = new List<uint>();

            // Replace if same sequence is re-submitted
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (list[i].PingSequence == pingSequence)
                {
                    list.RemoveAt(i);
                }
            }

            while (list.Count >= _maxActivePerSender)
            {
                var oldestIndex = 0;
                for (var i = 1; i < list.Count; i++)
                {
                    if (list[i].CreatedAtSeconds < list[oldestIndex].CreatedAtSeconds ||
                        (list[i].CreatedAtSeconds == list[oldestIndex].CreatedAtSeconds &&
                         list[i].PingSequence < list[oldestIndex].PingSequence))
                    {
                        oldestIndex = i;
                    }
                }

                evicted.Add(list[oldestIndex].PingSequence);
                list.RemoveAt(oldestIndex);
            }

            var ttl = GetTtlSeconds(kind);
            list.Add(new ActiveWorldPing(senderId, pingSequence, kind, nowSeconds, nowSeconds + ttl));
            return evicted;
        }

        private List<(uint SenderId, uint PingSequence)> PruneExpiredLocked(double nowSeconds)
        {
            var expired = new List<(uint SenderId, uint PingSequence)>();
            var emptySenders = new List<uint>();

            foreach (var kvp in _activeBySender)
            {
                var list = kvp.Value;
                for (var i = list.Count - 1; i >= 0; i--)
                {
                    if (list[i].ExpiresAtSeconds <= nowSeconds)
                    {
                        expired.Add((kvp.Key, list[i].PingSequence));
                        list.RemoveAt(i);
                    }
                }

                if (list.Count == 0)
                {
                    emptySenders.Add(kvp.Key);
                }
            }

            foreach (var senderId in emptySenders)
            {
                _activeBySender.Remove(senderId);
            }

            return expired;
        }
    }
}
