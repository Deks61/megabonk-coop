using System;
using OmniBonk.Common.Messages.GameNetworkMessages;

namespace OmniBonk.Common.Models
{
    public sealed class TeamPauseState
    {
        public bool IsTeamPaused { get; private set; }
        public uint PausedByConnectionId { get; private set; }
        public string PausedByName { get; private set; } = string.Empty;

        public TeamPauseStateChanged ApplyHostToggle(
            uint requesterId,
            string requesterName,
            bool? requestedState = null)
        {
            var nextState = requestedState ?? !IsTeamPaused;
            var safeName = requesterName ?? string.Empty;

            IsTeamPaused = nextState;
            if (nextState)
            {
                PausedByConnectionId = requesterId;
                PausedByName = safeName;
            }
            else
            {
                PausedByConnectionId = 0;
                PausedByName = string.Empty;
            }

            return new TeamPauseStateChanged
            {
                IsPaused = nextState,
                TriggeredById = requesterId,
                TriggeredByName = safeName,
                Reason = nextState ? "TeamPause" : "TeamResume"
            };
        }

        public void ApplyRemoteState(TeamPauseStateChanged msg)
        {
            if (msg == null)
            {
                throw new ArgumentNullException(nameof(msg));
            }

            IsTeamPaused = msg.IsPaused;
            if (msg.IsPaused)
            {
                PausedByConnectionId = msg.TriggeredById;
                PausedByName = msg.TriggeredByName ?? string.Empty;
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
        }
    }
}
