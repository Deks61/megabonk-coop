using OmniBonk.Common.Audio8Bit;

namespace OmniBonk.Common.Tests;

public sealed class CustomTrackShuffleQueueTests
{
    [Fact]
    public void Next_Shuffle_EmitsEveryTrackOncePerCycleWithoutRepeats()
    {
        var rng = new Random(42);
        var queue = new CustomTrackShuffleQueue(max => rng.Next(max));
        var playlist = new[] { "a", "b", "c", "d", "e" };

        var firstCycle = new List<string>();
        string? current = null;
        for (var i = 0; i < playlist.Length; i++)
        {
            var next = queue.Next(playlist, current, shuffle: true);
            Assert.NotNull(next);
            firstCycle.Add(next!);
            current = next;
        }

        Assert.Equal(playlist.Length, firstCycle.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(playlist.OrderBy(x => x), firstCycle.OrderBy(x => x));
    }

    [Fact]
    public void Next_Shuffle_NeverRepeatsAcrossCycleBoundary()
    {
        var rng = new Random(12345);
        var queue = new CustomTrackShuffleQueue(max => rng.Next(max));
        var playlist = new[] { "t1", "t2", "t3" };

        string? previous = null;
        for (var i = 0; i < 60; i++)
        {
            var next = queue.Next(playlist, previous, shuffle: true);
            Assert.NotNull(next);
            if (previous != null)
            {
                Assert.NotEqual(previous, next);
            }

            previous = next;
        }
    }

    [Fact]
    public void Next_Shuffle_AvoidsBoundaryRepeatEvenWithZeroRng()
    {
        // Deterministic worst-case RNG returning 0 every time would otherwise keep index 0 after refill.
        var queue = new CustomTrackShuffleQueue(_ => 0);
        var playlist = new[] { "a", "b" };

        var first = queue.Next(playlist, null, shuffle: true);
        var second = queue.Next(playlist, first, shuffle: true);
        var third = queue.Next(playlist, second, shuffle: true);

        Assert.NotEqual(first, second);
        Assert.NotEqual(second, third);
        Assert.Equal(first, third);
    }

    [Fact]
    public void Next_And_Previous_EmptyList_ReturnsNull()
    {
        var queue = new CustomTrackShuffleQueue(_ => 0);
        Assert.Null(queue.Next(Array.Empty<string>(), null, shuffle: true));
        Assert.Null(queue.Next(Array.Empty<string>(), "missing", shuffle: false));
        Assert.Null(queue.Previous(Array.Empty<string>(), null, shuffle: true));
    }

    [Fact]
    public void Next_And_Previous_SingleTrack_AlwaysReturnsOnlyTrack()
    {
        var queue = new CustomTrackShuffleQueue(_ => 0);
        var playlist = new[] { "solo" };

        Assert.Equal("solo", queue.Next(playlist, null, shuffle: true));
        Assert.Equal("solo", queue.Next(playlist, "solo", shuffle: true));
        Assert.Equal("solo", queue.Next(playlist, "solo", shuffle: false));
        Assert.Equal("solo", queue.Previous(playlist, "solo", shuffle: true));
        Assert.Equal("solo", queue.Previous(playlist, "solo", shuffle: false));
    }

    [Fact]
    public void Next_And_Previous_SequentialMode_WrapsModuloCount()
    {
        var queue = new CustomTrackShuffleQueue(_ => 0);
        var playlist = new[] { "a", "b", "c" };

        Assert.Equal("b", queue.Next(playlist, "a", shuffle: false));
        Assert.Equal("c", queue.Next(playlist, "b", shuffle: false));
        Assert.Equal("a", queue.Next(playlist, "c", shuffle: false));
        Assert.Equal("c", queue.Previous(playlist, "a", shuffle: false));
        Assert.Equal("b", queue.Previous(playlist, "c", shuffle: false));
    }

    [Fact]
    public void MarkPlayed_ExcludesTrackFromRemainderOfCurrentShuffleCycle()
    {
        var rng = new Random(7);
        var queue = new CustomTrackShuffleQueue(max => rng.Next(max));
        var playlist = new[] { "a", "b", "c", "d" };

        queue.MarkPlayed("b");

        var emitted = new List<string>();
        string? current = "b";
        for (var i = 0; i < playlist.Length - 1; i++)
        {
            var next = queue.Next(playlist, current, shuffle: true);
            Assert.NotNull(next);
            Assert.NotEqual("b", next);
            emitted.Add(next!);
            current = next;
        }

        Assert.Equal(new[] { "a", "c", "d" }, emitted.OrderBy(x => x));
    }

    [Fact]
    public void Next_Shuffle_HandlesAddedAndRemovedTracksMidCycle()
    {
        var rng = new Random(99);
        var queue = new CustomTrackShuffleQueue(max => rng.Next(max));
        var initial = new[] { "a", "b", "c" };

        var first = queue.Next(initial, null, shuffle: true)!;
        var remainingInitial = initial.Where(x => x != first).ToList();

        // Remove one remaining track and add "d".
        var removed = remainingInitial[0];
        var mutated = initial.Where(x => x != removed).Append("d").ToArray();

        var seen = new HashSet<string>(StringComparer.Ordinal) { first };
        string current = first;
        for (var i = 0; i < mutated.Length - 1; i++)
        {
            var next = queue.Next(mutated, current, shuffle: true)!;
            Assert.NotEqual(removed, next);
            Assert.True(seen.Add(next), $"Track '{next}' repeated before cycle ended.");
            current = next;
        }

        Assert.Equal(mutated.OrderBy(x => x), seen.OrderBy(x => x));
    }

    [Fact]
    public void Previous_Shuffle_WalksBackThroughHistory()
    {
        var rng = new Random(2026);
        var queue = new CustomTrackShuffleQueue(max => rng.Next(max));
        var playlist = new[] { "a", "b", "c", "d" };

        var t1 = queue.Next(playlist, null, shuffle: true)!;
        var t2 = queue.Next(playlist, t1, shuffle: true)!;
        var t3 = queue.Next(playlist, t2, shuffle: true)!;

        Assert.Equal(t2, queue.Previous(playlist, t3, shuffle: true));
        Assert.Equal(t1, queue.Previous(playlist, t2, shuffle: true));
    }

    [Fact]
    public void CustomMusicManifest_ResolveShuffleTracks_UsesFallbackWhenNull()
    {
        var manifest = new CustomMusicManifest();
        Assert.Null(manifest.ShuffleTracks);
        Assert.True(manifest.ResolveShuffleTracks());
        Assert.False(manifest.ResolveShuffleTracks(fallback: false));

        manifest.ShuffleTracks = false;
        Assert.False(manifest.ResolveShuffleTracks(fallback: true));

        manifest.ShuffleTracks = true;
        Assert.True(manifest.ResolveShuffleTracks(fallback: false));
    }
}
