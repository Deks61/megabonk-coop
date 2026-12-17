using OmniBonk.Common.Messages.GameNetworkMessages;
using OmniBonk.Common.Models;

namespace OmniBonk.Common.Tests;

public sealed class StasisRegistryTests
{
    private static StasisPlayerRecord MakeRecord(
        string key,
        uint connId,
        long enteredUnixMs,
        int timeoutSeconds = 600) =>
        new()
        {
            PersistentKey = key,
            OriginalConnectionId = connId,
            PlayerName = $"Player_{connId}",
            Character = 1u,
            Skin = "default",
            Hat = 2u,
            EnteredStasisUnixMs = enteredUnixMs,
            TimeoutSeconds = timeoutSeconds,
            WasDeadBeforeDisconnect = false,
            Checkpoint = new PlayerProgressCheckpoint { ConnectionId = connId, Level = 7 }
        };

    [Fact]
    public void EnterAndConsumeForRejoin_ReturnsRecordOnceBeforeExpiry()
    {
        var registry = new StasisRegistry();
        registry.EnterStasis(MakeRecord("steam:1001", 42u, 1_000_000L, timeoutSeconds: 600));

        Assert.True(registry.IsInStasis(42u));
        Assert.True(registry.HasActiveStasisPlayers(1_599_999L));
        Assert.Single(registry.GetActiveRecords(1_599_999L));

        Assert.True(registry.TryConsumeForRejoin("steam:1001", 1_500_000L, out var consumed));
        Assert.NotNull(consumed);
        Assert.Equal(42u, consumed!.OriginalConnectionId);
        Assert.Equal(7, consumed.Checkpoint.Level);

        Assert.False(registry.IsInStasis(42u));
        Assert.False(registry.HasActiveStasisPlayers(1_500_000L));
        Assert.False(registry.TryConsumeForRejoin("steam:1001", 1_500_000L, out _));
    }

    [Fact]
    public void Expiry_BlocksConsumeAndReturnsFromPruneExpired()
    {
        var registry = new StasisRegistry();
        registry.EnterStasis(MakeRecord("steam:1001", 10u, 1_000_000L, timeoutSeconds: 10)); // expires 1_010_000
        registry.EnterStasis(MakeRecord("steam:1002", 20u, 1_000_000L, timeoutSeconds: 60)); // expires 1_060_000

        // Checking active players at 1_010_000 must NOT prune expired records silently
        Assert.True(registry.HasActiveStasisPlayers(1_010_000L));
        var active = registry.GetActiveRecords(1_010_000L);
        Assert.Equal(20u, Assert.Single(active).OriginalConnectionId);

        // Consuming an expired key fails and cleans it up
        Assert.False(registry.TryConsumeForRejoin("steam:1001", 1_010_000L, out var expiredConsumed));
        Assert.Null(expiredConsumed);
        Assert.False(registry.IsInStasis(10u));

        // PruneExpired returns remaining expired records at 1_060_000
        var pruned = registry.PruneExpired(1_060_000L);
        var singlePruned = Assert.Single(pruned);
        Assert.Equal("steam:1002", singlePruned.PersistentKey);
        Assert.False(registry.IsInStasis(20u));
        Assert.False(registry.HasActiveStasisPlayers(1_060_000L));
    }

    [Fact]
    public void Clear_RemovesAllRecords()
    {
        var registry = new StasisRegistry();
        registry.EnterStasis(MakeRecord("steam:1", 1u, 1000L, 60));
        registry.Clear();

        Assert.False(registry.IsInStasis(1u));
        Assert.False(registry.HasActiveStasisPlayers(1000L));
        Assert.Empty(registry.GetActiveRecords(1000L));
    }

    [Fact]
    public void ExactTimeoutBoundary_AndNonPositiveTimeout_BehaveDeterministically()
    {
        var registry = new StasisRegistry();
        registry.EnterStasis(MakeRecord("steam:exact", 10u, 1_000_000L, timeoutSeconds: 600)); // expires 1_600_000L

        Assert.True(registry.HasActiveStasisPlayers(1_599_999L));
        Assert.Empty(registry.PruneExpired(1_599_999L));
        Assert.True(registry.TryConsumeForRejoin("steam:exact", 1_599_999L, out var beforeExpiry));
        Assert.NotNull(beforeExpiry);

        // Duplicate consume immediately after must return false
        Assert.False(registry.TryConsumeForRejoin("steam:exact", 1_599_999L, out var secondAttempt));
        Assert.Null(secondAttempt);

        // Non-positive timeout expires immediately at EnteredStasisUnixMs
        registry.EnterStasis(MakeRecord("steam:zero", 20u, 2_000_000L, timeoutSeconds: 0));
        Assert.False(registry.HasActiveStasisPlayers(2_000_000L));
        Assert.False(registry.TryConsumeForRejoin("steam:zero", 2_000_000L, out _));
        Assert.False(registry.IsInStasis(20u));
    }

    [Fact]
    public void ReenteringStasisWithNewConnectionId_ReplacesOldConnectionMapping()
    {
        var registry = new StasisRegistry();
        registry.EnterStasis(MakeRecord("steam:p1", 10u, 1_000L, 60));
        Assert.True(registry.IsInStasis(10u));

        // Same key re-enters with new connection id 20
        registry.EnterStasis(MakeRecord("steam:p1", 20u, 2_000L, 60));
        Assert.False(registry.IsInStasis(10u));
        Assert.True(registry.IsInStasis(20u));

        // Different key re-using connection id 20 evicts previous key
        registry.EnterStasis(MakeRecord("steam:p2", 20u, 3_000L, 60));
        Assert.False(registry.TryConsumeForRejoin("steam:p1", 3_500L, out _));
        Assert.True(registry.TryConsumeForRejoin("steam:p2", 3_500L, out var p2));
        Assert.Equal(20u, p2!.OriginalConnectionId);
    }

    [Fact]
    public async Task ConcurrentConsumeRace_AllowsExactlyOneWinnerAndPruneIsThreadSafe()
    {
        var registry = new StasisRegistry();
        const int rounds = 30;
        var totalSuccesses = 0;

        for (var r = 0; r < rounds; r++)
        {
            var key = $"steam:race-{r}";
            registry.EnterStasis(MakeRecord(key, (uint)(100 + r), 1_000_000L, 60));

            var tasks = Enumerable.Range(0, 16).Select(_ => Task.Run(() =>
            {
                if (registry.TryConsumeForRejoin(key, 1_005_000L, out var rec) && rec != null)
                {
                    Interlocked.Increment(ref totalSuccesses);
                }
            })).ToArray();

            await Task.WhenAll(tasks);
        }

        Assert.Equal(rounds, totalSuccesses);
        Assert.False(registry.HasActiveStasisPlayers(1_005_000L));

        // Concurrent Enter + Prune + Query stress
        Parallel.For(0, 100, i =>
        {
            var key = $"steam:stress-{i % 20}";
            registry.EnterStasis(MakeRecord(key, (uint)(i + 1), 1000L + i * 10L, timeoutSeconds: 1));
            _ = registry.IsInStasis((uint)(i + 1));
            _ = registry.GetActiveRecords(1500L + i * 10L);
            _ = registry.PruneExpired(2500L + i * 10L);
        });
    }
}
