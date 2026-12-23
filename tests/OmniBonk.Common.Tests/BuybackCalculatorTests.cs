using OmniBonk.Common.Models;

namespace OmniBonk.Common.Tests;

public sealed class BuybackCalculatorTests
{
    [Fact]
    public void CalculateCost_BaseCostAndLinearLevelScaling()
    {
        var empty = new Dictionary<int, int>();

        Assert.Equal(50, BuybackCalculator.CalculateCost(0, empty, 0));
        Assert.Equal(70, BuybackCalculator.CalculateCost(1, empty, 0));
        Assert.Equal(150, BuybackCalculator.CalculateCost(5, empty, 0));
        Assert.Equal(50, BuybackCalculator.CalculateCost(0, null, 0));
    }

    [Theory]
    [InlineData(0, 15)]  // Common
    [InlineData(1, 35)]  // Rare
    [InlineData(2, 75)]  // Epic
    [InlineData(3, 160)] // Legendary
    [InlineData(4, 120)] // Corrupted
    [InlineData(5, 50)]  // Quest
    [InlineData(99, 0)]  // Unknown
    [InlineData(-1, 0)]  // Invalid
    public void CalculateCost_AppliesExactRarityWeights(int rarity, int expectedWeight)
    {
        var counts = new Dictionary<int, int> { [rarity] = 1 };
        Assert.Equal(50 + expectedWeight, BuybackCalculator.CalculateCost(0, counts, 0));
    }

    [Fact]
    public void CalculateCost_MatchesPlanExamplesAndRoundingToNearestFive()
    {
        // Start: level 3, 2 Common -> 140 / 175
        var start = new Dictionary<int, int> { [0] = 2 };
        Assert.Equal(140, BuybackCalculator.CalculateCost(3, start, 0));
        Assert.Equal(175, BuybackCalculator.CalculateCost(3, start, 1));

        // Midgame: level 15, 6 Common, 4 Rare, 2 Epic, 1 Legendary -> 890 / 1115 (1112.5 rounded away from zero to 5)
        var mid = new Dictionary<int, int>
        {
            [0] = 6,
            [1] = 4,
            [2] = 2,
            [3] = 1
        };
        Assert.Equal(890, BuybackCalculator.CalculateCost(15, mid, 0));
        Assert.Equal(1115, BuybackCalculator.CalculateCost(15, mid, 1));

        // Lategame: level 35, 12 Common, 8 Rare, 5 Epic, 3 Legendary, 2 Corrupted -> 2305 / 2880 (2881.25 rounded to 5)
        var late = new Dictionary<int, int>
        {
            [0] = 12,
            [1] = 8,
            [2] = 5,
            [3] = 3,
            [4] = 2
        };
        Assert.Equal(2305, BuybackCalculator.CalculateCost(35, late, 0));
        Assert.Equal(2880, BuybackCalculator.CalculateCost(35, late, 1));
    }

    [Fact]
    public void CalculateCost_ClampsNegativeInputsAndMultiplierFloor()
    {
        var counts = new Dictionary<int, int>
        {
            [0] = -10,
            [3] = 0
        };

        Assert.Equal(50, BuybackCalculator.CalculateCost(-5, counts, -3));
        Assert.Equal(5, BuybackCalculator.CalculateCost(0, null, 0, multiplier: 0.0f));
        Assert.Equal(5, BuybackCalculator.CalculateCost(0, null, 0, multiplier: -2.0f));
        Assert.Equal(100, BuybackCalculator.CalculateCost(0, null, 0, multiplier: 2.0f));
        Assert.Equal(50, BuybackCalculator.CalculateCost(0, null, 0, multiplier: float.NaN));
    }
}
