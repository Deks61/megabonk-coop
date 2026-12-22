using System;
using System.Collections.Generic;

namespace OmniBonk.Common.Audio8Bit
{
    /// <summary>
    /// Fisher-Yates shuffle bag for custom music playback with repeat prevention across cycle boundaries,
    /// sequential playback support, and recent-history tracking for Previous track navigation.
    /// </summary>
    public sealed class CustomTrackShuffleQueue
    {
        private const int MaxHistoryEntries = 128;

        private readonly Func<int, int> _nextInt;
        private readonly List<string> _remainingBag = new List<string>();
        private readonly HashSet<string> _playedInCycle = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> _history = new List<string>();
        private string? _lastPlayedId;

        public CustomTrackShuffleQueue(Func<int, int>? nextInt = null)
        {
            if (nextInt != null)
            {
                _nextInt = nextInt;
            }
            else
            {
                var rng = new Random();
                _nextInt = maxExclusive => rng.Next(maxExclusive);
            }
        }

        public string? LastPlayedId => _lastPlayedId;

        public void Reset()
        {
            _remainingBag.Clear();
            _playedInCycle.Clear();
            _history.Clear();
            _lastPlayedId = null;
        }

        public void MarkPlayed(string? trackId)
        {
            if (string.IsNullOrWhiteSpace(trackId))
            {
                return;
            }

            _lastPlayedId = trackId;
            _playedInCycle.Add(trackId);
            RemoveAllOccurrences(_remainingBag, trackId);
            PushHistory(trackId);
        }

        public string? Next(IReadOnlyList<string> trackIds, string? currentTrackId, bool shuffle)
        {
            var playlist = NormalizePlaylist(trackIds, out var validSet);
            if (playlist.Count == 0)
            {
                PruneState(validSet);
                return null;
            }

            if (playlist.Count == 1)
            {
                PruneState(validSet);
                var only = playlist[0];
                MarkPlayed(only);
                return only;
            }

            PruneState(validSet);

            var activeCurrentId = !string.IsNullOrWhiteSpace(currentTrackId) && validSet.Contains(currentTrackId)
                ? currentTrackId
                : null;

            if (activeCurrentId != null)
            {
                MarkPlayed(activeCurrentId);
            }

            if (!shuffle)
            {
                var anchorId = activeCurrentId ?? (_lastPlayedId != null && validSet.Contains(_lastPlayedId) ? _lastPlayedId : null);
                var nextIndex = 0;
                if (anchorId != null)
                {
                    var currentIdx = IndexOf(playlist, anchorId);
                    if (currentIdx >= 0)
                    {
                        nextIndex = (currentIdx + 1) % playlist.Count;
                    }
                }

                var sequentialPick = playlist[nextIndex];
                MarkPlayed(sequentialPick);
                return sequentialPick;
            }

            SyncNewTracksIntoBag(playlist, validSet);

            if (_remainingBag.Count == 0)
            {
                RefillShuffledBag(playlist, activeCurrentId ?? _lastPlayedId);
            }

            var picked = _remainingBag[0];
            _remainingBag.RemoveAt(0);
            MarkPlayed(picked);
            return picked;
        }

        public string? Previous(IReadOnlyList<string> trackIds, string? currentTrackId, bool shuffle)
        {
            var playlist = NormalizePlaylist(trackIds, out var validSet);
            if (playlist.Count == 0)
            {
                PruneState(validSet);
                return null;
            }

            if (playlist.Count == 1)
            {
                PruneState(validSet);
                var only = playlist[0];
                MarkPlayed(only);
                return only;
            }

            PruneState(validSet);

            var activeCurrentId = !string.IsNullOrWhiteSpace(currentTrackId) && validSet.Contains(currentTrackId)
                ? currentTrackId
                : null;

            if (shuffle && _history.Count > 0)
            {
                while (_history.Count > 0 && string.Equals(_history[_history.Count - 1], activeCurrentId, StringComparison.Ordinal))
                {
                    _history.RemoveAt(_history.Count - 1);
                }

                if (_history.Count > 0)
                {
                    var picked = _history[_history.Count - 1];
                    _lastPlayedId = picked;

                    if (activeCurrentId != null)
                    {
                        _playedInCycle.Remove(activeCurrentId);
                        if (!Contains(_remainingBag, activeCurrentId))
                        {
                            _remainingBag.Insert(0, activeCurrentId);
                        }
                    }

                    RemoveAllOccurrences(_remainingBag, picked);
                    _playedInCycle.Add(picked);
                    return picked;
                }
            }

            var anchorId = activeCurrentId ?? (_lastPlayedId != null && validSet.Contains(_lastPlayedId) ? _lastPlayedId : null);
            var prevIndex = playlist.Count - 1;
            if (anchorId != null)
            {
                var currentIdx = IndexOf(playlist, anchorId);
                if (currentIdx >= 0)
                {
                    prevIndex = (currentIdx - 1 + playlist.Count) % playlist.Count;
                }
            }

            var fallbackPick = playlist[prevIndex];
            MarkPlayed(fallbackPick);
            return fallbackPick;
        }

        private void RefillShuffledBag(List<string> playlist, string? avoidFirstId)
        {
            _playedInCycle.Clear();
            _remainingBag.Clear();
            _remainingBag.AddRange(playlist);

            for (var i = _remainingBag.Count - 1; i > 0; i--)
            {
                var j = NextBounded(i + 1);
                if (j != i)
                {
                    var tmp = _remainingBag[i];
                    _remainingBag[i] = _remainingBag[j];
                    _remainingBag[j] = tmp;
                }
            }

            if (_remainingBag.Count >= 2
                && !string.IsNullOrEmpty(avoidFirstId)
                && string.Equals(_remainingBag[0], avoidFirstId, StringComparison.Ordinal))
            {
                var swapIdx = 1 + NextBounded(_remainingBag.Count - 1);
                var tmp = _remainingBag[0];
                _remainingBag[0] = _remainingBag[swapIdx];
                _remainingBag[swapIdx] = tmp;
            }
        }

        private void SyncNewTracksIntoBag(List<string> playlist, HashSet<string> validSet)
        {
            if (_remainingBag.Count == 0 && _playedInCycle.Count == 0)
            {
                return;
            }

            var inBag = new HashSet<string>(_remainingBag, StringComparer.Ordinal);
            for (var i = 0; i < playlist.Count; i++)
            {
                var id = playlist[i];
                if (!validSet.Contains(id) || _playedInCycle.Contains(id) || inBag.Contains(id))
                {
                    continue;
                }

                var insertAt = NextBounded(_remainingBag.Count + 1);
                _remainingBag.Insert(insertAt, id);
                inBag.Add(id);
            }
        }

        private void PruneState(HashSet<string> validSet)
        {
            for (var i = _remainingBag.Count - 1; i >= 0; i--)
            {
                if (!validSet.Contains(_remainingBag[i]))
                {
                    _remainingBag.RemoveAt(i);
                }
            }

            _playedInCycle.RemoveWhere(id => !validSet.Contains(id));

            for (var i = _history.Count - 1; i >= 0; i--)
            {
                if (!validSet.Contains(_history[i]))
                {
                    _history.RemoveAt(i);
                }
            }

            if (_lastPlayedId != null && !validSet.Contains(_lastPlayedId))
            {
                _lastPlayedId = null;
            }
        }

        private void PushHistory(string trackId)
        {
            if (_history.Count > 0 && string.Equals(_history[_history.Count - 1], trackId, StringComparison.Ordinal))
            {
                return;
            }

            _history.Add(trackId);
            if (_history.Count > MaxHistoryEntries)
            {
                _history.RemoveAt(0);
            }
        }

        private int NextBounded(int maxExclusive)
        {
            if (maxExclusive <= 1)
            {
                return 0;
            }

            var raw = _nextInt(maxExclusive);
            if (raw < 0)
            {
                raw = -raw;
            }

            return raw % maxExclusive;
        }

        private static List<string> NormalizePlaylist(IReadOnlyList<string> trackIds, out HashSet<string> validSet)
        {
            validSet = new HashSet<string>(StringComparer.Ordinal);
            var normalized = new List<string>();
            if (trackIds == null)
            {
                return normalized;
            }

            for (var i = 0; i < trackIds.Count; i++)
            {
                var id = trackIds[i];
                if (string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                if (validSet.Add(id))
                {
                    normalized.Add(id);
                }
            }

            return normalized;
        }

        private static int IndexOf(List<string> list, string target)
        {
            for (var i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i], target, StringComparison.Ordinal))
                {
                    return i;
                }
            }

            return -1;
        }

        private static bool Contains(List<string> list, string target) => IndexOf(list, target) >= 0;

        private static void RemoveAllOccurrences(List<string> list, string target)
        {
            for (var i = list.Count - 1; i >= 0; i--)
            {
                if (string.Equals(list[i], target, StringComparison.Ordinal))
                {
                    list.RemoveAt(i);
                }
            }
        }
    }
}
