using OmniBonk.Common;

namespace OmniBonk.Common.Tests;

public sealed class ProtocolTests
{
    [Fact]
    public void Constants_MatchExpectedWireContract()
    {
        Assert.Equal(3, Protocol.Version);
        Assert.Equal("omnibonk_protocol", Protocol.VersionKey);
        Assert.Equal("omnibonk_mod_ver", Protocol.ModVersionKey);
        Assert.Equal("omnibonk_game_ver", Protocol.GameVersionKey);
    }

    [Theory]
    [InlineData("3", true)]
    [InlineData("2", false)]
    [InlineData("1", false)]
    [InlineData("4", false)]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData(" ", false)]
    [InlineData("v3", false)]
    [InlineData("3.0", false)]
    public void IsCompatible_OnlyAcceptsExactCurrentProtocolVersion(string? published, bool expected)
    {
        Assert.Equal(expected, Protocol.IsCompatible(published));
    }
}
