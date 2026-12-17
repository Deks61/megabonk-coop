using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;

namespace OmniBonk.Common.Tests;

public sealed class TeamPauseStateTests
{
    [Fact]
    public void ApplyHostToggle_TogglesPauseAndPopulatesMessage()
    {
        var state = new TeamPauseState();
        Assert.False(state.IsTeamPaused);
        Assert.Equal(0u, state.PausedByConnectionId);
        Assert.Equal(string.Empty, state.PausedByName);

        var pausedMsg = state.ApplyHostToggle(1u, "Host");
        Assert.True(state.IsTeamPaused);
        Assert.Equal(1u, state.PausedByConnectionId);
        Assert.Equal("Host", state.PausedByName);
        Assert.True(pausedMsg.IsPaused);
        Assert.Equal(1u, pausedMsg.TriggeredById);
        Assert.Equal("Host", pausedMsg.TriggeredByName);

        var resumedMsg = state.ApplyHostToggle(2u, "Client");
        Assert.False(state.IsTeamPaused);
        Assert.Equal(0u, state.PausedByConnectionId);
        Assert.Equal(string.Empty, state.PausedByName);
        Assert.False(resumedMsg.IsPaused);
        Assert.Equal(2u, resumedMsg.TriggeredById);
        Assert.Equal("Client", resumedMsg.TriggeredByName);
    }

    [Fact]
    public void ApplyHostToggle_ExplicitStateAndRemoteSyncAndReset_BehaveCleanly()
    {
        var state = new TeamPauseState();

        var explicitTrue = state.ApplyHostToggle(10u, "Alice", requestedState: true);
        Assert.True(explicitTrue.IsPaused);

        var remote = new TeamPauseState();
        remote.ApplyRemoteState(explicitTrue);
        Assert.True(remote.IsTeamPaused);
        Assert.Equal(10u, remote.PausedByConnectionId);
        Assert.Equal("Alice", remote.PausedByName);

        remote.Reset();
        Assert.False(remote.IsTeamPaused);
        Assert.Equal(0u, remote.PausedByConnectionId);
        Assert.Equal(string.Empty, remote.PausedByName);

        Assert.Throws<ArgumentNullException>(() => remote.ApplyRemoteState(null!));
    }
}
