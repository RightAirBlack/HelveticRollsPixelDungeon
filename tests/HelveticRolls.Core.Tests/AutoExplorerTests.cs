using HelveticRolls.Core.Common;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Tests;

public class AutoExplorerTests
{
    private static LevelMap Map(params string[] rows)
    {
        var map = new LevelMap(rows[0].Length, rows.Length, "test", 1, 0);
        foreach (var p in new GridRect(0, 0, map.Width, map.Height).Points())
            map[p] = rows[p.Y][p.X] switch
            {
                '#' => TerrainType.Wall,
                '+' => TerrainType.ClosedDoor,
                '!' => TerrainType.TrapVisible,
                _ => TerrainType.Floor
            };
        return map;
    }

    private static void MarkExplored(LevelMap map, IEnumerable<GridPoint> points)
    {
        foreach (var p in points)
            if (map.Contains(p))
                map.Explored[map.Index(p)] = true;
    }

    [Fact]
    public void MovesTowardNearestUnexploredFrontierAcrossExploredDoor()
    {
        var map = Map(
            "#######",
            "#..+..#",
            "#######");
        MarkExplored(map,
        [
            new(0, 0), new(1, 0), new(2, 0), new(3, 0), new(4, 0),
            new(0, 1), new(1, 1), new(2, 1), new(3, 1),
            new(0, 2), new(1, 2), new(2, 2), new(3, 2), new(4, 2)
        ]);

        var step = AutoExplorer.ComputeNextStep(map, new(1, 1), inventoryFull: false);
        Assert.NotNull(step);
        Assert.Equal(AutoExploreTargetKind.Frontier, step.TargetKind);
        Assert.Equal(new GridPoint(2, 1), step.NextStep);
        Assert.Equal(new GridPoint(3, 1), step.Goal);
    }

    [Fact]
    public void PrioritizesReachableExploredGroundItemUnlessInventoryIsFull()
    {
        var map = Map(
            ".......",
            ".......",
            ".......");
        MarkExplored(map, new GridRect(0, 0, 5, 3).Points());
        map.GroundItems.Add(new("item-1", new(1, 2)));

        var itemStep = AutoExplorer.ComputeNextStep(map, new(1, 1), inventoryFull: false);
        Assert.NotNull(itemStep);
        Assert.Equal(AutoExploreTargetKind.GroundItem, itemStep.TargetKind);
        Assert.Equal(new GridPoint(1, 2), itemStep.Goal);

        var frontierStep = AutoExplorer.ComputeNextStep(map, new(1, 1), inventoryFull: true);
        Assert.NotNull(frontierStep);
        Assert.Equal(AutoExploreTargetKind.Frontier, frontierStep.TargetKind);
        Assert.Equal(4, frontierStep.Goal.X);
    }

    [Fact]
    public void AvoidsVisibleTrapsAndReturnsNullWhenAllExploredOrVisited()
    {
        var map = Map(
            "###",
            "!.#",
            ".##");
        MarkExplored(map, new GridRect(0, 0, 3, 3).Points());
        map.Explored[map.Index(new(2, 2))] = false;

        // 唯一相邻未探格在 (2,2)，当前位于 (1,1) 且无其它未探入口，即使强行踩陷阱也只会避开
        var step = AutoExplorer.ComputeNextStep(map, new(1, 1), inventoryFull: false);
        Assert.Null(step);

        // 若全图已探索则返回 null
        var open = Map("...", "...", "...");
        MarkExplored(open, new GridRect(0, 0, 3, 3).Points());
        Assert.Null(AutoExplorer.ComputeNextStep(open, new(1, 1), inventoryFull: false));

        // 已加入 excludedFrontiers 的格不会重复作为目标
        open.Explored[open.Index(new(2, 2))] = false;
        var visited = new HashSet<GridPoint> { new(1, 2), new(2, 1) };
        Assert.Null(AutoExplorer.ComputeNextStep(open, new(1, 1), inventoryFull: false, excludedFrontiers: visited));
    }
}
