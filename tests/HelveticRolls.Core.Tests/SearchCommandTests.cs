using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.Tests;

public sealed class SearchCommandTests
{
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SearchChecksOnlyVisibleNeighborsAndSpendsTwoTurns(int sightRadius)
    {
        using var game = DungeonScenario.Start();
        var origin = game.Hero.Position;
        var adjacent = origin + new GridPoint(1, 0);
        var diagonal = origin + new GridPoint(1, 1);
        var distant = origin + new GridPoint(2, 0);
        foreach (var p in new[] { origin, adjacent, diagonal, distant })
            game.Map[p] = TerrainType.TrapHidden;
        ShadowcastFov.Compute(game.Map, origin, sightRadius);
        var expectedCells = (sightRadius == 1 ? origin.Neighbors4() : origin.Neighbors8()).ToHashSet();
        var found = new List<SearchPerformedEvent>();
        game.GameplayEvents.Subscribe<SearchPerformedEvent>(found.Add);
        double startTime = game.Scheduler.Time;

        Assert.True(game.Execute(new SearchCommand()));

        Assert.Equal(startTime + 2, game.Scheduler.Time);
        var search = Assert.Single(found);
        Assert.Equal(origin, search.Origin);
        Assert.Equal(expectedCells.Count, search.CheckedCells.Count);
        Assert.True(expectedCells.SetEquals(search.CheckedCells));
        Assert.Equal(sightRadius == 1 ? new[] { adjacent } : new[] { adjacent, diagonal }, search.DiscoveredCells);
        Assert.Equal(TerrainType.TrapVisible, game.Map[adjacent]);
        Assert.Equal(sightRadius == 1 ? TerrainType.TrapHidden : TerrainType.TrapVisible, game.Map[diagonal]);
        Assert.Equal(TerrainType.TrapHidden, game.Map[origin]);
        Assert.Equal(TerrainType.TrapHidden, game.Map[distant]);
    }
}
