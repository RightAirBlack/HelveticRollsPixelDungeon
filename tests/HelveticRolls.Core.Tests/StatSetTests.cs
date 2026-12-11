using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Tests;

public class StatSetTests
{
    private static StatSet Create() => new(TestPacks.Load(
        ("mods/magic/mod.json", """{"id":"magic"}"""),
        ("mods/magic/stats/pool.json", """
        [
          {"id":"magic:mana","default_value":10,"min_value":0,"max_value":100},
          {"id":"magic:focus","default_value":2,"min_value":1.1,"max_value":8.5,"is_integer":true}
        ]
        """)).Database.Stats);

    [Fact]
    public void DynamicDefinitionsHaveIndependentBasesAndCaches()
    {
        var stats = Create();
        Assert.Equal(10, stats.GetBase("magic:mana"));
        Assert.Equal(10, stats.GetFinal("magic:mana"));
        stats.SetBase("magic:mana", 20);
        Assert.Equal(20, stats.GetFinal("magic:mana"));
        Assert.Equal(2, stats.GetFinal("magic:focus"));
        Assert.Throws<KeyNotFoundException>(() => stats.SetBase("missing:id", 1));
    }

    [Fact]
    public void PercentGroupsFollowFlatAndSourceRemovalInvalidatesAffectedStats()
    {
        var stats = Create();
        stats.AddModifier(new("ring", "magic:mana", StatOperation.PercentMul, .5));
        stats.AddModifier(new("aura", "magic:mana", StatOperation.PercentAdd, .2));
        stats.AddModifier(new("ring", "magic:mana", StatOperation.Flat, 10));
        stats.AddModifier(new("aura", "magic:mana", StatOperation.PercentAdd, .3));
        stats.AddModifier(new("aura", "magic:mana", StatOperation.PercentMul, -.5));
        stats.AddModifier(new("ring", "magic:focus", StatOperation.Flat, 3));
        Assert.Equal(22.5, stats.GetFinal("magic:mana")); // (10+10) × 1.5 × 1.5 × 0.5
        Assert.Equal(5, stats.GetFinal("magic:focus"));
        stats.RemoveSource("ring");
        Assert.Equal(7.5, stats.GetFinal("magic:mana"));
        Assert.Equal(2, stats.GetFinal("magic:focus"));
    }

    [Fact]
    public void OverridesResolveByPriorityThenInsertionBeforeClamping()
    {
        var stats = Create();
        stats.AddModifier(new("boost", "magic:focus", StatOperation.Override, 7.5, 5));
        stats.AddModifier(new("weak", "magic:focus", StatOperation.Override, 2, 1));
        Assert.Equal(8, stats.GetFinal("magic:focus"));
        stats.AddModifier(new("latest", "magic:focus", StatOperation.Override, 4.5, 5));
        Assert.Equal(5, stats.GetFinal("magic:focus"));
        stats.AddModifier(new("cap", "magic:focus", StatOperation.Override, 120, 6));
        Assert.Equal(8, stats.GetFinal("magic:focus"));
        stats.SetBase("magic:mana", -15);
        Assert.Equal(0, stats.GetFinal("magic:mana"));
        Assert.Equal(-15, stats.GetBase("magic:mana"));
    }

    [Fact]
    public void EmptyIntegerRangeIsRejectedAtLoadTime()
    {
        var error = Assert.Throws<InvalidDataException>(() => TestPacks.Load(
            ("base/stats/bad.json", """{"id":"base:x","is_integer":true,"min_value":0.3,"max_value":0.9}""")));
        Assert.Contains("base:x", error.Message);
    }
}
