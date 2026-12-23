using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;

namespace OmniBonk.Common.Tests;

public sealed class TeamPauseStateTests
{
    [Fact]
    public void SinglePlayer_ReachesConsensusImmediatelyForPauseAndResume()
    {
        var state = new TeamPauseState();
        var participants = new uint[] { 1u };

        var pauseMsg = state.ApplyHostVote(1u, "Solo", participants);
        Assert.True(state.IsTeamPaused);
        Assert.Equal(1u, state.PausedByConnectionId);
        Assert.Equal("Solo", state.PausedByName);
        Assert.Empty(state.VotedConnectionIds);
        Assert.Equal(1, state.RequiredVoters);
        Assert.True(pauseMsg.IsPaused);
        Assert.Equal("TeamPause", pauseMsg.Reason);
        Assert.Empty(pauseMsg.VotedConnectionIds);
        Assert.Equal(1, pauseMsg.RequiredVoters);

        var resumeMsg = state.ApplyHostVote(1u, "Solo", participants);
        Assert.False(state.IsTeamPaused);
        Assert.Equal(0u, state.PausedByConnectionId);
        Assert.Equal(string.Empty, state.PausedByName);
        Assert.Empty(state.VotedConnectionIds);
        Assert.False(resumeMsg.IsPaused);
        Assert.Equal("TeamResume", resumeMsg.Reason);
    }

    [Fact]
    public void TwoPlayers_RequiresBothVotesToPauseAndResume()
    {
        var state = new TeamPauseState();
        var participants = new uint[] { 1u, 2u };

        var v1 = state.ApplyHostVote(1u, "Host", participants);
        Assert.False(state.IsTeamPaused);
        Assert.True(state.HasVoted(1u));
        Assert.False(state.HasVoted(2u));
        Assert.Equal(new uint[] { 1u }, state.VotedConnectionIds);
        Assert.Equal(2, state.RequiredVoters);
        Assert.False(v1.IsPaused);
        Assert.Equal("vote", v1.Reason);
        Assert.Equal(new uint[] { 1u }, v1.VotedConnectionIds);
        Assert.Equal(2, v1.RequiredVoters);

        var v2 = state.ApplyHostVote(2u, "Client", participants);
        Assert.True(state.IsTeamPaused);
        Assert.Equal(2u, state.PausedByConnectionId);
        Assert.Equal("Client", state.PausedByName);
        Assert.Empty(state.VotedConnectionIds);
        Assert.True(v2.IsPaused);
        Assert.Equal("TeamPause", v2.Reason);
        Assert.Empty(v2.VotedConnectionIds);

        var r1 = state.ApplyHostVote(1u, "Host", participants);
        Assert.True(state.IsTeamPaused);
        Assert.True(state.HasVoted(1u));
        Assert.False(state.HasVoted(2u));
        Assert.True(r1.IsPaused);
        Assert.Equal("vote", r1.Reason);
        Assert.Equal(new uint[] { 1u }, r1.VotedConnectionIds);

        var r2 = state.ApplyHostVote(2u, "Client", participants);
        Assert.False(state.IsTeamPaused);
        Assert.Equal(0u, state.PausedByConnectionId);
        Assert.Equal(string.Empty, state.PausedByName);
        Assert.Empty(state.VotedConnectionIds);
        Assert.False(r2.IsPaused);
        Assert.Equal("TeamResume", r2.Reason);
    }

    [Fact]
    public void ApplyHostVote_TogglingOwnVoteBeforeConsensusCancelsIt()
    {
        var state = new TeamPauseState();
        var participants = new uint[] { 1u, 2u };

        state.ApplyHostVote(1u, "Host", participants);
        Assert.True(state.HasVoted(1u));
        Assert.Single(state.VotedConnectionIds);

        var cancelled = state.ApplyHostVote(1u, "Host", participants);
        Assert.False(state.IsTeamPaused);
        Assert.False(state.HasVoted(1u));
        Assert.Empty(state.VotedConnectionIds);
        Assert.Empty(cancelled.VotedConnectionIds);
        Assert.Equal(2, cancelled.RequiredVoters);
    }

    [Fact]
    public void ApplyHostVote_IgnoresInactiveVoterAndEmptyParticipants()
    {
        var state = new TeamPauseState();

        var emptyMsg = state.ApplyHostVote(1u, "Ghost", Array.Empty<uint>());
        Assert.False(state.IsTeamPaused);
        Assert.Empty(state.VotedConnectionIds);
        Assert.Equal(0, emptyMsg.RequiredVoters);

        var inactiveMsg = state.ApplyHostVote(99u, "Stasis", new uint[] { 1u, 2u });
        Assert.False(state.IsTeamPaused);
        Assert.False(state.HasVoted(99u));
        Assert.Empty(inactiveMsg.VotedConnectionIds);
        Assert.Equal(2, inactiveMsg.RequiredVoters);
    }

    [Fact]
    public void ReconcileParticipants_TriggersConsensusWhenRemainingAllVoted()
    {
        var state = new TeamPauseState();
        state.ApplyHostVote(1u, "Host", new uint[] { 1u, 2u });
        Assert.False(state.IsTeamPaused);

        // No-op when participant set didn't change
        Assert.Null(state.ReconcileParticipants(new uint[] { 1u, 2u }));

        // Player 2 disconnects/enters stasis -> Player 1 is now 1/1 -> pauses immediately
        var pauseMsg = state.ReconcileParticipants(new uint[] { 1u });
        Assert.NotNull(pauseMsg);
        Assert.True(state.IsTeamPaused);
        Assert.True(pauseMsg!.IsPaused);
        Assert.Equal("TeamPause", pauseMsg.Reason);
        Assert.Empty(state.VotedConnectionIds);
        Assert.Equal(1, state.RequiredVoters);

        // Player 2 returns while paused -> required updates from 1 to 2
        var joinMsg = state.ReconcileParticipants(new uint[] { 1u, 2u });
        Assert.NotNull(joinMsg);
        Assert.True(state.IsTeamPaused);
        Assert.Equal(2, joinMsg!.RequiredVoters);
        Assert.Equal("reconcile", joinMsg.Reason);

        // Player 2 votes to resume, then Player 1 leaves -> Player 2 is now 1/1 -> resumes immediately
        state.ApplyHostVote(2u, "Client", new uint[] { 1u, 2u });
        var resumeMsg = state.ReconcileParticipants(new uint[] { 2u });
        Assert.NotNull(resumeMsg);
        Assert.False(state.IsTeamPaused);
        Assert.False(resumeMsg!.IsPaused);
        Assert.Equal("TeamResume", resumeMsg.Reason);
        Assert.Empty(state.VotedConnectionIds);
    }

    [Fact]
    public void ApplyRemoteState_AndReset_SyncAllFieldsAndPreserveOriginalPauserDuringResumeVote()
    {
        var remote = new TeamPauseState();
        remote.ApplyRemoteState(new TeamPauseStateChanged
        {
            IsPaused = true,
            TriggeredById = 10u,
            TriggeredByName = "Alice",
            Reason = "TeamPause",
            VotedConnectionIds = Array.Empty<uint>(),
            RequiredVoters = 2
        });

        Assert.True(remote.IsTeamPaused);
        Assert.Equal(10u, remote.PausedByConnectionId);
        Assert.Equal("Alice", remote.PausedByName);
        Assert.Empty(remote.VotedConnectionIds);
        Assert.Equal(2, remote.RequiredVoters);

        // Bob votes to resume; Alice remains recorded as the one who paused
        remote.ApplyRemoteState(new TeamPauseStateChanged
        {
            IsPaused = true,
            TriggeredById = 20u,
            TriggeredByName = "Bob",
            Reason = "vote",
            VotedConnectionIds = new uint[] { 20u },
            RequiredVoters = 2
        });
        Assert.True(remote.IsTeamPaused);
        Assert.Equal(10u, remote.PausedByConnectionId);
        Assert.Equal("Alice", remote.PausedByName);
        Assert.True(remote.HasVoted(20u));
        Assert.Equal(2, remote.RequiredVoters);

        // Bob cancels his vote; Alice still remains recorded as the one who paused
        remote.ApplyRemoteState(new TeamPauseStateChanged
        {
            IsPaused = true,
            TriggeredById = 20u,
            TriggeredByName = "Bob",
            Reason = "vote",
            VotedConnectionIds = Array.Empty<uint>(),
            RequiredVoters = 2
        });
        Assert.True(remote.IsTeamPaused);
        Assert.Equal(10u, remote.PausedByConnectionId);
        Assert.Equal("Alice", remote.PausedByName);
        Assert.Empty(remote.VotedConnectionIds);

        remote.Reset();
        Assert.False(remote.IsTeamPaused);
        Assert.Equal(0u, remote.PausedByConnectionId);
        Assert.Equal(string.Empty, remote.PausedByName);
        Assert.Empty(remote.VotedConnectionIds);
        Assert.Equal(0, remote.RequiredVoters);

        Assert.Throws<ArgumentNullException>(() => remote.ApplyRemoteState(null!));
        Assert.Throws<ArgumentNullException>(() => remote.ApplyHostVote(1u, "A", null!));
        Assert.Throws<ArgumentNullException>(() => remote.ReconcileParticipants(null!));
    }
}
