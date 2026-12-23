using OmniBonk.Common;

namespace OmniBonk.Common.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public void Constants_MatchExpectedWireContract()
    {
        Assert.Equal(4, Protocol.Version);
        Assert.Equal("omnibonk_protocol", Protocol.VersionKey);
        Assert.Equal("omnibonk_mod_ver", Protocol.ModVersionKey);
        Assert.Equal("omnibonk_game_ver", Protocol.GameVersionKey);
    }

    [Theory]
    [InlineData("4", true)]
    [InlineData("3", false)]
    [InlineData("2", false)]
    [InlineData("1", false)]
    [InlineData("5", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("v4", false)]
    [InlineData("4.0", false)]
    public void IsCompatible_OnlyAcceptsExactCurrentProtocolVersion(string? published, bool expected)
    {
        Assert.Equal(expected, Protocol.IsCompatible(published));
    }
}
