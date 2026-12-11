using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Pathfinding;

public enum AutoExploreTargetKind { None, GroundItem, Frontier }

public sealed record AutoExploreStep(GridPoint NextStep, GridPoint Goal, AutoExploreTargetKind TargetKind);

/// <summary>
/// Brogue / DCSS 风格的自动探索规划器（纯 C# 无副作用）：
/// 仅在已探索格子中寻找最近的可达地面物品或未探索边界，自动避开已知陷阱与占格生物。
/// </summary>
public static class AutoExplorer
{
    public static AutoExploreStep? ComputeNextStep(
        LevelMap map,
        GridPoint heroPos,
        bool inventoryFull,
        IReadOnlySet<GridPoint>? excludedFrontiers = null,
        IReadOnlySet<GridPoint>? excludedItems = null)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!map.Contains(heroPos)) return null;

        bool IsSafeExploredTraversable(GridPoint p) =>
            map.Contains(p)
            && map.Explored[map.Index(p)]
            && (map.IsPassable(p) || map.CanOpenDoor(p))
            && map[p] != TerrainType.TrapVisible
            && (p == heroPos || map.BlockingActorAt(p) == null);

        // 1. 优先顺路拾取已探索、可安全抵达的地面物品
        if (!inventoryFull && map.GroundItems.Count > 0)
        {
            var itemGoals = new List<GridPoint>();
            foreach (var ground in map.GroundItems)
            {
                var pos = ground.Position;
                if (excludedItems != null && excludedItems.Contains(pos)) continue;
                if (!map.Contains(pos) || !map.Explored[map.Index(pos)]) continue;
                if (pos == heroPos)
                    return new AutoExploreStep(heroPos, heroPos, AutoExploreTargetKind.GroundItem);
                if (IsSafeExploredTraversable(pos))
                    itemGoals.Add(pos);
            }

            if (itemGoals.Count > 0)
            {
                var step = FindShortestFirstStep(map, heroPos, itemGoals, IsSafeExploredTraversable, AutoExploreTargetKind.GroundItem);
                if (step != null) return step;
            }
        }

        // 2. 寻找最近的可达未探索边界：本身已探索且可通行/开门，至少紧邻一格未探索地图格
        var frontierGoals = new List<GridPoint>();
        for (int y = 0; y < map.Height; y++)
        for (int x = 0; x < map.Width; x++)
        {
            var p = new GridPoint(x, y);
            if (p == heroPos) continue;
            if (excludedFrontiers != null && excludedFrontiers.Contains(p)) continue;
            if (!IsSafeExploredTraversable(p)) continue;
            if (HasUnexploredNeighbor8(map, p))
                frontierGoals.Add(p);
        }

        if (frontierGoals.Count == 0) return null;
        return FindShortestFirstStep(map, heroPos, frontierGoals, IsSafeExploredTraversable, AutoExploreTargetKind.Frontier);
    }

    private static AutoExploreStep? FindShortestFirstStep(
        LevelMap map,
        GridPoint heroPos,
        IEnumerable<GridPoint> goals,
        Func<GridPoint, bool> isPassable,
        AutoExploreTargetKind kind)
    {
        var distances = AStarPathfinder.BuildDistanceMap(map, goals, isPassable, stopAt: heroPos);
        var path = AStarPathfinder.TracePath(map, heroPos, distances);
        if (path.Count == 0) return null;
        return new AutoExploreStep(path[0], path[^1], kind);
    }

    private static bool HasUnexploredNeighbor8(LevelMap map, GridPoint p)
    {
        foreach (var n in p.Neighbors8())
        {
            if (map.Contains(n) && !map.Explored[map.Index(n)])
                return true;
        }
        return false;
    }
}
