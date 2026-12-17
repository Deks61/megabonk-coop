using OmniBonk.Common.Models;

namespace OmniBonk.Common.Tests;

public sealed class WorldPingQuotaTrackerTests
{
    [Fact]
    public void Cooldown_EnforcesPointFourSecondsPerSender()
    {
        var tracker = new WorldPingQuotaTracker();

        Assert.True(tracker.CanSendPing(1u, 0.0));
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Location, 0.0, out var seq1, out var evicted1));
        Assert.Equal(1u, seq1);
        Assert.Empty(evicted1);

        Assert.False(tracker.CanSendPing(1u, 0.39));
        Assert.False(tracker.TryRecordLocalPing(1u, WorldPingKind.Chest, 0.39, out _, out _));

        // Different sender is unaffected by sender 1's cooldown
        Assert.True(tracker.CanSendPing(2u, 0.1));
        Assert.True(tracker.TryRecordLocalPing(2u, WorldPingKind.Chest, 0.1, out var otherSeq, out _));
        Assert.Equal(1u, otherSeq);

        // Sender 1 succeeds once 0.4s has elapsed
        Assert.True(tracker.CanSendPing(1u, 0.4));
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Chest, 0.4, out var seq2, out var evicted2));
        Assert.Equal(2u, seq2);
        Assert.Empty(evicted2);
    }

    [Fact]
    public void ActiveCap_EvictsOldestSequenceOnThirdPing()
    {
        var tracker = new WorldPingQuotaTracker();

        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Location, 1.0, out var s1, out _));
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Chest, 2.0, out var s2, out _));
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Shrine, 3.0, out var s3, out var evicted));

        Assert.Equal(new[] { s1 }, evicted);
        var active = tracker.GetActivePingsForSender(1u, 3.0);
        Assert.Equal(2, active.Count);
        Assert.Equal(new[] { s2, s3 }, new[] { active[0].PingSequence, active[1].PingSequence });
    }

    [Theory]
    [InlineData(WorldPingKind.Location, 10.0)]
    [InlineData(WorldPingKind.Chest, 10.0)]
    [InlineData(WorldPingKind.FreeChest, 10.0)]
    [InlineData(WorldPingKind.Shrine, 10.0)]
    [InlineData(WorldPingKind.VendorOrUtility, 10.0)]
    [InlineData(WorldPingKind.Enemy, 10.0)]
    [InlineData(WorldPingKind.Boss, 15.0)]
    [InlineData(WorldPingKind.BossSpawner, 15.0)]
    [InlineData(WorldPingKind.CoffinReviver, 15.0)]
    public void GetTtlSeconds_MatchesKindContract(WorldPingKind kind, double expectedTtl)
    {
        Assert.Equal(expectedTtl, WorldPingQuotaTracker.GetTtlSeconds(kind));
    }

    [Fact]
    public void PruneExpired_RemovesExpiredPingsAndLeavesPriorityPings()
    {
        var tracker = new WorldPingQuotaTracker();

        tracker.TryRecordLocalPing(1u, WorldPingKind.Location, 10.0, out var standardSeq, out _); // expires 20.0
        tracker.TryRecordLocalPing(1u, WorldPingKind.Boss, 11.0, out var bossSeq, out _);        // expires 26.0

        Assert.Empty(tracker.PruneExpired(19.99));

        var prunedAt20 = tracker.PruneExpired(20.0);
        var single = Assert.Single(prunedAt20);
        Assert.Equal((1u, standardSeq), single);

        var remaining = tracker.GetActivePings(20.0);
        var bossEntry = Assert.Single(remaining);
        Assert.Equal(bossSeq, bossEntry.PingSequence);

        var prunedAt26 = tracker.PruneExpired(26.0);
        Assert.Equal((1u, bossSeq), Assert.Single(prunedAt26));
        Assert.Empty(tracker.GetActivePings(26.0));
    }

    [Fact]
    public void TryAcceptPing_CanEnforceCooldownWhenRequestedAndClearResets()
    {
        var tracker = new WorldPingQuotaTracker();

        Assert.True(tracker.TryAcceptPing(5u, 10u, WorldPingKind.CoffinReviver, 1.0, out _, enforceCooldown: true));
        Assert.False(tracker.TryAcceptPing(5u, 11u, WorldPingKind.CoffinReviver, 1.2, out _, enforceCooldown: true));
        Assert.True(tracker.TryAcceptPing(5u, 11u, WorldPingKind.CoffinReviver, 1.2, out _, enforceCooldown: false));

        tracker.Clear();
        Assert.Empty(tracker.GetActivePings(1.2));
        Assert.True(tracker.CanSendPing(5u, 1.2));
    }

    [Fact]
    public void SpamRejections_DoNotResetCooldownWindow()
    {
        var tracker = new WorldPingQuotaTracker();
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Location, 10.0, out var seq1, out _));
        Assert.Equal(1u, seq1);

        // Repeated sub-0.4s spam attempts must be rejected and must NOT push back the 10.4s unlock time
        foreach (var t in new[] { 10.05, 10.15, 10.25, 10.35, 10.3999 })
        {
            Assert.False(tracker.TryRecordLocalPing(1u, WorldPingKind.Chest, t, out var rejectedSeq, out var rejectedEvicted));
            Assert.Equal(0u, rejectedSeq);
            Assert.Empty(rejectedEvicted);
        }

        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Chest, 10.4, out var seq2, out _));
        Assert.Equal(2u, seq2);
    }

    [Fact]
    public void ThirdPingAfterFirstExpires_DoesNotEvictStillActiveSecondPing()
    {
        var tracker = new WorldPingQuotaTracker();

        // Ping 1 (Location, TTL 10s -> expires 11.0)
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Location, 1.0, out var s1, out _));
        // Ping 2 (Boss, TTL 15s -> expires 20.0)
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Boss, 5.0, out var s2, out _));

        // At 11.0, s1 is expired while s2 is still active; s3 should NOT evict s2
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Shrine, 11.0, out var s3, out var evicted));
        Assert.Empty(evicted);

        var active = tracker.GetActivePingsForSender(1u, 11.0);
        Assert.Equal(new[] { s2, s3 }, active.Select(x => x.PingSequence).ToArray());
        Assert.DoesNotContain(active, x => x.PingSequence == s1);
    }

    [Fact]
    public void MultiPlayerIsolation_EvictionAndPruningDoNotAffectOtherPlayers()
    {
        var tracker = new WorldPingQuotaTracker();

        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Location, 1.0, out var p1s1, out _));
        Assert.True(tracker.TryRecordLocalPing(2u, WorldPingKind.CoffinReviver, 1.0, out var p2s1, out _));
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Chest, 2.0, out var p1s2, out _));
        Assert.True(tracker.TryRecordLocalPing(1u, WorldPingKind.Shrine, 3.0, out var p1s3, out var evictedP1));

        Assert.Equal(new[] { p1s1 }, evictedP1);
        Assert.Equal(new[] { p2s1 }, tracker.GetActivePingsForSender(2u, 3.0).Select(x => x.PingSequence).ToArray());
        Assert.Equal(new[] { p1s2, p1s3 }, tracker.GetActivePingsForSender(1u, 3.0).Select(x => x.PingSequence).ToArray());

        // At 13.0, p1s2 (created 2.0, TTL 10s) and p1s3 (created 3.0, TTL 10s) expire; p2s1 (TTL 15s -> 16.0) stays
        var pruned = tracker.PruneExpired(13.0);
        Assert.Equal(2, pruned.Count);
        var remaining = tracker.GetActivePings(13.0);
        var survivor = Assert.Single(remaining);
        Assert.Equal(2u, survivor.SenderId);
        Assert.Equal(p2s1, survivor.PingSequence);
    }

    [Fact]
    public void ConcurrentOperationsAcrossPlayers_AreThreadSafe()
    {
        var tracker = new WorldPingQuotaTracker();
        Parallel.For(1, 9, player =>
        {
            for (var i = 0; i < 100; i++)
            {
                var now = i * 0.45;
                tracker.TryRecordLocalPing((uint)player, WorldPingKind.Enemy, now, out _, out _);
                _ = tracker.GetActivePings(now);
                _ = tracker.PruneExpired(now);
            }
        });

        Assert.True(tracker.GetActivePings(45.0).Count <= 8 * WorldPingQuotaTracker.DefaultMaxActivePerSender);
    }
}
