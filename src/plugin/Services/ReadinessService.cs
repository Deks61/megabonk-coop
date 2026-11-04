using System;
using System.Collections.Generic;
using System.Linq;

namespace OmniBonk.Services
{
    public interface IReadinessService
    {
        uint SessionId { get; }

        /// <summary>1-based; zero means no round open.</summary>
        uint RoundId { get; }

        bool HasStamp { get; }

        /// <summary>Host.</summary>
        (uint SessionId, uint RoundId) OpenRound(IEnumerable<uint> participants);

        /// <summary>Client. Ignores a stamp older than the current round.</summary>
        bool AdoptStamp(uint sessionId, uint roundId);

        /// <summary>Host. False when the stamp does not name the open round.</summary>
        bool TryMarkReady(uint connectionId, uint sessionId, uint roundId);

        /// <summary>Host.</summary>
        bool AreAllParticipantsReady();

        /// <summary>Host.</summary>
        IReadOnlyCollection<uint> MissingParticipants();

        /// <summary>Host. Re-checks completion.</summary>
        void RemoveParticipant(uint connectionId);

        /// <summary>Without ending the run.</summary>
        void CloseRound();

        void ResetSession();
    }

    /// <summary>
    /// Not a flag on <c>Player</c>: replicated fields get clobbered; <c>Player.IsReady</c> is only a display mirror.
    /// <b>UNVERIFIED</b> in-game.
    /// </summary>
    internal class ReadinessService : IReadinessService
    {
        private readonly HashSet<uint> participants = [];
        private readonly HashSet<uint> reported = [];

        private uint nextRoundId;

        public uint SessionId { get; private set; }

        public uint RoundId { get; private set; }

        public bool HasStamp => SessionId != 0 && RoundId != 0;

        public (uint SessionId, uint RoundId) OpenRound(IEnumerable<uint> participantIds)
        {
            EnsureSession();

            RoundId = ++nextRoundId;

            participants.Clear();
            reported.Clear();

            foreach (var id in participantIds)
            {
                participants.Add(id);
            }

            Plugin.Log.LogInfo(
                $"[readiness] Round {RoundId} open over {participants.Count} participant(s): " +
                $"{string.Join(", ", participants)}");

            return (SessionId, RoundId);
        }

        public bool AdoptStamp(uint sessionId, uint roundId)
        {
            if (sessionId == 0 || roundId == 0)
            {
                Plugin.Log.LogWarning($"[readiness] Ignoring an invalid stamp (session {sessionId}, round {roundId}).");
                return false;
            }

            // Duplicate or reordered stamp; would re-open a finished round.
            if (sessionId == SessionId && roundId <= RoundId)
            {
                return false;
            }

            SessionId = sessionId;
            RoundId = roundId;
            reported.Clear();

            return true;
        }

        public bool TryMarkReady(uint connectionId, uint sessionId, uint roundId)
        {
            if (!HasStamp || sessionId != SessionId || roundId != RoundId)
            {
                return false;
            }

            // Admit late joiners, or the run silently starts without them.
            if (participants.Add(connectionId))
            {
                Plugin.Log.LogInfo(
                    $"[readiness] {connectionId} joined round {RoundId} after it opened; admitted as a participant.");
            }

            if (reported.Add(connectionId))
            {
                Plugin.Log.LogInfo($"[readiness] {connectionId} ready ({reported.Count}/{participants.Count}) for round {RoundId}.");
            }

            return true;
        }

        public bool AreAllParticipantsReady()
        {
            if (!HasStamp)
            {
                return false;
            }

            // Empty is satisfied; otherwise a bookkeeping mistake becomes a hang.
            if (participants.Count == 0)
            {
                Plugin.Log.LogWarning($"[readiness] Round {RoundId} has no participants; treating it as satisfied.");
                return true;
            }

            return participants.All(reported.Contains);
        }

        public IReadOnlyCollection<uint> MissingParticipants()
        {
            return participants.Where(p => !reported.Contains(p)).ToList();
        }

        public void RemoveParticipant(uint connectionId)
        {
            var wasParticipant = participants.Remove(connectionId);
            reported.Remove(connectionId);

            if (wasParticipant)
            {
                Plugin.Log.LogInfo(
                    $"[readiness] {connectionId} left during round {RoundId} " +
                    $"({reported.Count}/{participants.Count} remaining participants ready).");
            }
        }

        public void CloseRound()
        {
            RoundId = 0;
            participants.Clear();
            reported.Clear();
        }

        public void ResetSession()
        {
            SessionId = 0;
            RoundId = 0;
            nextRoundId = 0;
            participants.Clear();
            reported.Clear();
        }

        /// <summary>Host only. Per-run id so an in-flight report cannot match the next run's round 1.</summary>
        private void EnsureSession()
        {
            if (SessionId != 0)
            {
                return;
            }

            var bytes = Guid.NewGuid().ToByteArray();
            var candidate = BitConverter.ToUInt32(bytes, 0);

            SessionId = candidate == 0 ? 1u : candidate;
            nextRoundId = 0;
        }
    }
}
