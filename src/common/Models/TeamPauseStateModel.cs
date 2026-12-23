using System;
using System.Collections.Generic;
using System.Linq;
using OmniBonk.Common.Messages.GameNetworkMessages;

namespace OmniBonk.Common.Models
{
    public sealed class TeamPauseState
    {
        private readonly HashSet<uint> votedIds = new();
        private uint[] votedSnapshot = Array.Empty<uint>();

        public bool IsTeamPaused { get; private set; }
        public uint PausedByConnectionId { get; private set; }
        public string PausedByName { get; private set; } = string.Empty;
        public IReadOnlyCollection<uint> VotedConnectionIds => votedSnapshot;
        public int RequiredVoters { get; private set; }

        public bool HasVoted(uint connectionId) => votedIds.Contains(connectionId);

        public TeamPauseStateChanged ApplyHostVote(
            uint voterId,
            string voterName,
            IReadOnlyCollection<uint> activeParticipantIds)
        {
            if (activeParticipantIds == null)
            {
                throw new ArgumentNullException(nameof(activeParticipantIds));
            }

            var safeName = voterName ?? string.Empty;
            var activeSet = new HashSet<uint>(activeParticipantIds);

            votedIds.IntersectWith(activeSet);
            RequiredVoters = activeSet.Count;

            if (activeSet.Contains(voterId))
            {
                if (!votedIds.Add(voterId))
                {
                    votedIds.Remove(voterId);
                }
            }

            bool flipped = false;
            if (activeSet.Count > 0 && votedIds.Count >= activeSet.Count)
            {
                IsTeamPaused = !IsTeamPaused;
                votedIds.Clear();
                flipped = true;

                if (IsTeamPaused)
                {
                    PausedByConnectionId = voterId;
                    PausedByName = safeName;
                }
                else
                {
                    PausedByConnectionId = 0;
                    PausedByName = string.Empty;
                }
            }

            RebuildSnapshot();

            return new TeamPauseStateChanged
            {
                IsPaused = IsTeamPaused,
                TriggeredById = voterId,
                TriggeredByName = safeName,
                Reason = flipped ? (IsTeamPaused ? "TeamPause" : "TeamResume") : "vote",
                VotedConnectionIds = CopySnapshot(),
                RequiredVoters = RequiredVoters
            };
        }

        public TeamPauseStateChanged? ReconcileParticipants(IReadOnlyCollection<uint> activeParticipantIds)
        {
            if (activeParticipantIds == null)
            {
                throw new ArgumentNullException(nameof(activeParticipantIds));
            }

            var activeSet = new HashSet<uint>(activeParticipantIds);
            var previousCount = votedIds.Count;
            var previousRequired = RequiredVoters;

            votedIds.IntersectWith(activeSet);
            RequiredVoters = activeSet.Count;

            bool changed = votedIds.Count != previousCount || RequiredVoters != previousRequired;
            bool flipped = false;

            if (activeSet.Count > 0 && votedIds.Count >= activeSet.Count)
            {
                IsTeamPaused = !IsTeamPaused;
                votedIds.Clear();
                flipped = true;
                changed = true;

                if (!IsTeamPaused)
                {
                    PausedByConnectionId = 0;
                    PausedByName = string.Empty;
                }
            }

            if (!changed)
            {
                return null;
            }

            RebuildSnapshot();

            return new TeamPauseStateChanged
            {
                IsPaused = IsTeamPaused,
                TriggeredById = flipped && IsTeamPaused ? PausedByConnectionId : 0u,
                TriggeredByName = flipped && IsTeamPaused ? PausedByName : string.Empty,
                Reason = flipped ? (IsTeamPaused ? "TeamPause" : "TeamResume") : "reconcile",
                VotedConnectionIds = CopySnapshot(),
                RequiredVoters = RequiredVoters
            };
        }

        public void ApplyRemoteState(TeamPauseStateChanged msg)
        {
            if (msg == null)
            {
                throw new ArgumentNullException(nameof(msg));
            }

            bool wasPaused = IsTeamPaused;
            IsTeamPaused = msg.IsPaused;

            votedIds.Clear();
            if (msg.VotedConnectionIds != null)
            {
                foreach (var id in msg.VotedConnectionIds)
                {
                    votedIds.Add(id);
                }
            }

            RequiredVoters = Math.Max(0, msg.RequiredVoters);
            RebuildSnapshot();

            if (msg.IsPaused)
            {
                if (!wasPaused || PausedByConnectionId == 0 || msg.Reason == "TeamPause")
                {
                    PausedByConnectionId = msg.TriggeredById;
                    PausedByName = msg.TriggeredByName ?? string.Empty;
                }
            }
            else
            {
                PausedByConnectionId = 0;
                PausedByName = string.Empty;
            }
        }

        public void Reset()
        {
            IsTeamPaused = false;
            PausedByConnectionId = 0;
            PausedByName = string.Empty;
            RequiredVoters = 0;
            votedIds.Clear();
            votedSnapshot = Array.Empty<uint>();
        }

        private void RebuildSnapshot()
        {
            if (votedIds.Count == 0)
            {
                votedSnapshot = Array.Empty<uint>();
                return;
            }

            var arr = votedIds.ToArray();
            Array.Sort(arr);
            votedSnapshot = arr;
        }

        private uint[] CopySnapshot()
        {
            if (votedSnapshot.Length == 0)
            {
                return Array.Empty<uint>();
            }

            var copy = new uint[votedSnapshot.Length];
            Array.Copy(votedSnapshot, copy, votedSnapshot.Length);
            return copy;
        }
    }
}
