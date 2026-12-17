using OmniBonk.Common.Stats;

namespace OmniBonk.Common.Tests;

public sealed class TeamRunSummaryCalculatorTests
{
    [Fact]
    public void Calculate_EmptyMetrics_ReturnsEmptyResult()
    {
        var result = TeamRunSummaryCalculator.Calculate(Array.Empty<TeamPlayerRunMetrics>(), 120.0, false);

        Assert.Equal(120.0, result.RunDurationSeconds);
        Assert.False(result.IsVictory);
        Assert.Equal(0u, result.MvpConnectionId);
        Assert.Empty(result.Rows);
    }

    [Fact]
    public void Calculate_AssignsMvpByWeightedScoreAndUniquePlayfulTitles()
    {
        var metrics = new[]
        {
            new TeamPlayerRunMetrics
            {
                ConnectionId = 1u,
                PlayerName = "Carry",
                TotalDamage = 600,
                BossDamage = 400,
                Kills = 50,
                Deaths = 0,
                RevivesPerformed = 0
            },
            new TeamPlayerRunMetrics
            {
                ConnectionId = 2u,
                PlayerName = "Medic",
                TotalDamage = 200,
                BossDamage = 100,
                Kills = 20,
                Deaths = 0,
                RevivesPerformed = 3,
                ChestsOpened = 2
            },
            new TeamPlayerRunMetrics
            {
                ConnectionId = 3u,
                PlayerName = "BossHunter",
                TotalDamage = 200,
                BossDamage = 500,
                Kills = 10,
                Deaths = 1,
                RevivesPerformed = 0
            },
            new TeamPlayerRunMetrics
            {
                ConnectionId = 4u,
                PlayerName = "Slayer",
                TotalDamage = 100,
                BossDamage = 0,
                Kills = 40,
                Deaths = 1,
                ChestsOpened = 1,
                ItemsCollected = 1
            },
            new TeamPlayerRunMetrics
            {
                ConnectionId = 5u,
                PlayerName = "Looter",
                TotalDamage = 50,
                BossDamage = 0,
                Kills = 5,
                Deaths = 0,
                ChestsOpened = 6,
                ItemsCollected = 12
            },
            new TeamPlayerRunMetrics
            {
                ConnectionId = 6u,
                PlayerName = "Survivor",
                TotalDamage = 20,
                BossDamage = 0,
                Kills = 2,
                Deaths = 0
            },
            new TeamPlayerRunMetrics
            {
                ConnectionId = 7u,
                PlayerName = "Tank",
                TotalDamage = 10,
                BossDamage = 0,
                Kills = 1,
                Deaths = 4
            }
        };

        var result = TeamRunSummaryCalculator.Calculate(metrics, runDurationSeconds: 240.0, isVictory: true);

        Assert.Equal(1u, result.MvpConnectionId);
        Assert.Equal(7, result.Rows.Count);

        var mvp = result.Rows.Single(r => r.ConnectionId == 1u);
        Assert.True(mvp.IsMvp);
        Assert.Equal(TeamRunTitleKind.Mvp, mvp.TitleKind);
        Assert.Equal("MVP забега", mvp.TitleText);

        Assert.Equal(TeamRunTitleKind.GuardianAngel, result.Rows.Single(r => r.ConnectionId == 2u).TitleKind);
        Assert.Equal(TeamRunTitleKind.BossSlayer, result.Rows.Single(r => r.ConnectionId == 3u).TitleKind);
        Assert.Equal(TeamRunTitleKind.Butcher, result.Rows.Single(r => r.ConnectionId == 4u).TitleKind);
        Assert.Equal(TeamRunTitleKind.LootVacuum, result.Rows.Single(r => r.ConnectionId == 5u).TitleKind);
        Assert.Equal(TeamRunTitleKind.Untouchable, result.Rows.Single(r => r.ConnectionId == 6u).TitleKind);
        Assert.Equal(TeamRunTitleKind.DeathMagnet, result.Rows.Single(r => r.ConnectionId == 7u).TitleKind);
    }

    [Fact]
    public void Calculate_UntouchableNotAwardedUnderThreeMinutes()
    {
        var metrics = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 1u, PlayerName = "A", TotalDamage = 100, Deaths = 0 },
            new TeamPlayerRunMetrics { ConnectionId = 2u, PlayerName = "B", TotalDamage = 0, Deaths = 0 }
        };

        var shortRun = TeamRunSummaryCalculator.Calculate(metrics, runDurationSeconds: 180.0, isVictory: false);
        Assert.Equal(TeamRunTitleKind.None, shortRun.Rows.Single(r => r.ConnectionId == 2u).TitleKind);

        var longRun = TeamRunSummaryCalculator.Calculate(metrics, runDurationSeconds: 181.0, isVictory: false);
        Assert.Equal(TeamRunTitleKind.Untouchable, longRun.Rows.Single(r => r.ConnectionId == 2u).TitleKind);
    }

    [Fact]
    public void Calculate_DeterministicTieBreak_UsesPingsHelpfulThenTotalDamageThenConnectionId()
    {
        // All 0 damage/kills => identical scores = 0.0
        var byPings = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 1u, PingsHelpful = 1 },
            new TeamPlayerRunMetrics { ConnectionId = 2u, PingsHelpful = 5 }
        };
        Assert.Equal(2u, TeamRunSummaryCalculator.Calculate(byPings, 60.0, false).MvpConnectionId);

        // Equal score (both 0.5 share of damage, 0 boss, 0 kills, 1 revive vs 1 revive) & equal PingsHelpful => ConnectionId asc
        var byConnectionId = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 20u, TotalDamage = 500, PingsHelpful = 2 },
            new TeamPlayerRunMetrics { ConnectionId = 10u, TotalDamage = 500, PingsHelpful = 2 }
        };
        var tieResult = TeamRunSummaryCalculator.Calculate(byConnectionId, 60.0, false);
        Assert.Equal(10u, tieResult.MvpConnectionId);
        Assert.False(double.IsNaN(tieResult.Rows[0].Score));

        var broadcast = tieResult.ToBroadcast();
        Assert.Equal(10u, broadcast.MvpConnectionId);
        Assert.Equal(2, broadcast.Rows.Count);
    }

    [Fact]
    public void Calculate_SinglePlayerRun_AssignsOnlyMvpAndHandlesNullCollectionEntries()
    {
        Assert.Throws<ArgumentNullException>(() => TeamRunSummaryCalculator.Calculate(null!, 100.0, false));

        var metrics = new TeamPlayerRunMetrics?[]
        {
            null,
            new TeamPlayerRunMetrics
            {
                ConnectionId = 7u,
                PlayerName = null!,
                TotalDamage = 5000,
                BossDamage = 1200,
                Kills = 100,
                Deaths = 2,
                RevivesPerformed = 0
            }
        };

        var result = TeamRunSummaryCalculator.Calculate(metrics!, 300.0, isVictory: true);
        var row = Assert.Single(result.Rows);
        Assert.Equal(7u, result.MvpConnectionId);
        Assert.Equal(string.Empty, row.PlayerName);
        Assert.True(row.IsMvp);
        Assert.Equal(TeamRunTitleKind.Mvp, row.TitleKind);
        Assert.Equal("MVP забега", row.TitleText);
    }

    [Fact]
    public void Calculate_TieBreakByTotalDamageWhenScoreAndPingsEqual()
    {
        // Exact IEEE 754 binary fractions so Score is bit-identical (0.75):
        // Player 5:  damageShare = 250/1000 (0.25) + killShare = 50/100 (0.50) => score = 0.75
        // Player 99: damageShare = 750/1000 (0.75) + killShare = 0/100  (0.00) => score = 0.75
        // Player 3:  damageShare = 0/1000   (0.00) + killShare = 50/100 (0.50) => score = 0.50
        // Equal Score and equal PingsHelpful => higher TotalDamage (99u) beats lower ConnectionId (5u).
        var metrics = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 5u, TotalDamage = 250, Kills = 50, PingsHelpful = 2 },
            new TeamPlayerRunMetrics { ConnectionId = 99u, TotalDamage = 750, Kills = 0, PingsHelpful = 2 },
            new TeamPlayerRunMetrics { ConnectionId = 3u, TotalDamage = 0, Kills = 50, PingsHelpful = 0 }
        };

        var result = TeamRunSummaryCalculator.Calculate(metrics, 200.0, true);
        Assert.Equal(result.Rows[0].Score, result.Rows[1].Score);
        Assert.Equal(99u, result.MvpConnectionId);
    }

    [Fact]
    public void Calculate_UntouchableExactBoundary_180vs180Point1()
    {
        var metrics = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 1u, TotalDamage = 100, Deaths = 0 },
            new TeamPlayerRunMetrics { ConnectionId = 2u, TotalDamage = 0, Deaths = 0 }
        };

        var at180 = TeamRunSummaryCalculator.Calculate(metrics, 180.0, false);
        Assert.Equal(TeamRunTitleKind.None, at180.Rows.Single(r => r.ConnectionId == 2u).TitleKind);

        var at180Point1 = TeamRunSummaryCalculator.Calculate(metrics, 180.1, false);
        Assert.Equal(TeamRunTitleKind.Untouchable, at180Point1.Rows.Single(r => r.ConnectionId == 2u).TitleKind);
    }

    [Fact]
    public void Calculate_DeathMagnetRequiresAtLeastTwoDeaths_AndNegativeMetricsClampCleanly()
    {
        var oneDeath = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 1u, TotalDamage = 100 },
            new TeamPlayerRunMetrics { ConnectionId = 2u, Deaths = 1 }
        };
        var resOne = TeamRunSummaryCalculator.Calculate(oneDeath, 60.0, false);
        Assert.Equal(TeamRunTitleKind.None, resOne.Rows.Single(r => r.ConnectionId == 2u).TitleKind);

        var twoDeaths = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 1u, TotalDamage = 100 },
            new TeamPlayerRunMetrics { ConnectionId = 2u, Deaths = 2 }
        };
        var resTwo = TeamRunSummaryCalculator.Calculate(twoDeaths, 60.0, false);
        Assert.Equal(TeamRunTitleKind.DeathMagnet, resTwo.Rows.Single(r => r.ConnectionId == 2u).TitleKind);

        var negative = new[]
        {
            new TeamPlayerRunMetrics { ConnectionId = 1u, TotalDamage = -50, BossDamage = -10, Kills = -5, Deaths = -1, RevivesPerformed = -2 }
        };
        var resNeg = TeamRunSummaryCalculator.Calculate(negative, 60.0, false);
        Assert.Equal(0.0, Assert.Single(resNeg.Rows).Score);
    }
}
