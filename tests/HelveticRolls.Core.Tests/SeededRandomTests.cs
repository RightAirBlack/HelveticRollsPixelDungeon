using System.Text.Json;
using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.Tests;

public class SeededRandomTests
{
    [Fact]
    public void KnownSeedLocksTheReplaySequence()
    {
        var rng = new SeededRandom(0);
        Assert.Equal(new[] { 535, 700, 679 }, Enumerable.Range(0, 3).Select(_ => rng.NextInt(1000)));
    }

    [Fact]
    public void EqualSeedsAndJsonCheckpointReproduceMixedOperations()
    {
        var first = new SeededRandom(-7);
        var second = new SeededRandom(-7);
        for (int i = 0; i < 50; i++)
            Assert.Equal(first.NextInt(int.MinValue, int.MaxValue), second.NextInt(int.MinValue, int.MaxValue));

        var restored = JsonSerializer.Deserialize<SeededRandom>(JsonSerializer.Serialize(first))!;
        (string, int)[] weights = [("a", 4), ("b", 6)];
        for (int i = 0; i < 50; i++)
        {
            float sample = first.NextFloat();
            Assert.InRange(sample, 0f, MathF.BitDecrement(1f));
            Assert.Equal(sample, restored.NextFloat());
            Assert.Equal(first.Chance(0.31), restored.Chance(0.31));
            Assert.Equal(first.PickWeighted(weights), restored.PickWeighted(weights));
        }
        int[] original = Enumerable.Range(0, 20).ToArray();
        int[] a = [.. original], b = [.. original];
        first.Shuffle(a);
        restored.Shuffle(b);
        Assert.Equal(a, b);
        Assert.False(original.SequenceEqual(a));
        Assert.Equal(original, a.Order());
    }

    [Fact]
    public void WeightsUseRelativeIntervalsAndSkipEveryZero()
    {
        var rng = new SeededRandom(33);
        var tickets = new SeededRandom(33);
        (string, int)[] entries = [("zero", 0), ("first", 1), ("zero", 0), ("second", 3), ("zero", 0)];
        var observed = new HashSet<int>();
        for (int i = 0; i < 100; i++)
        {
            int ticket = tickets.NextInt(4);
            observed.Add(ticket);
            Assert.Equal(ticket == 0 ? "first" : "second", rng.PickWeighted(entries));
        }
        Assert.Equal(4, observed.Count);

        (int, int)[] large = [(1, int.MaxValue), (2, int.MaxValue)];
        Assert.InRange(rng.PickWeighted(large), 1, 2);
    }

    [Fact]
    public void InvalidWeightsNeverAdvanceState()
    {
        var rng = new SeededRandom(9);
        Assert.Throws<ArgumentException>(() => rng.PickWeighted<int>([]));
        Assert.Throws<ArgumentException>(() => rng.PickWeighted<int>([(1, 0)]));
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.PickWeighted<int>([(1, 3), (2, -1)]));
        Assert.Equal(9L, rng.State);
    }

    [Fact]
    public void ChanceAndIntegerBoundsAreExplicit()
    {
        var rng = new SeededRandom(2);
        Assert.False(rng.Chance(0));
        Assert.True(rng.Chance(1));
        Assert.Equal(2L, rng.State);
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.Chance(double.NaN));
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.Chance(1.01));
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.NextInt(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => rng.NextInt(5, 4));
        Assert.Equal(-3, rng.NextInt(-3, -2));
    }
}
