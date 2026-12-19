using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Pathfinding;

public sealed record PathOptions(bool AllowClosedDoors = true, bool AvoidKnownTraps = false,
    bool AvoidActors = true, int MaxSteps = int.MaxValue,
    Func<GridPoint, bool>? PassablePredicate = null, bool CanStartAnyTerrain = false);

public static class AStarPathfinder
{
    // 对照原版 PathFinder.java 的枚举顺序：回溯下降步优先正交再斜向，BFS 扩边用 dirLR 顺序。
    private static readonly GridPoint[] StepDirs =
    [
        new(-1, 0), new(1, 0), new(0, -1), new(0, 1),
        new(-1, -1), new(1, -1), new(-1, 1), new(1, 1)
    ];

    private static readonly GridPoint[] ExpandDirs =
    [
        new(-1, -1), new(-1, 0), new(-1, 1),
        new(0, -1), new(0, 1),
        new(1, -1), new(1, 0), new(1, 1)
    ];

    /// <summary>路径不含起点、包含终点。已在终点或无法在步数内抵达时返回空序列。</summary>
    public static IReadOnlyList<GridPoint> FindPath(LevelMap map, GridPoint start, GridPoint goal,
        PathOptions? options = null)
    {
        options ??= new();
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxSteps);
        if (!map.Contains(start) || !map.Contains(goal) || start == goal || !CanEnter(map, goal, options)
            || !CanStart(map, start, options) || start.ChebyshevDistance(goal) > options.MaxSteps) return [];

        var distances = BuildDistanceMap(map, [goal], p => CanEnter(map, p, options), stopAt: start, maxDistance: options.MaxSteps);
        if (distances[map.Index(start)] == int.MaxValue) return [];
        return TracePath(map, start, distances, options.MaxSteps);
    }

    /// <summary>查找从起点走到目标周围任意可达相邻格（切比雪夫距离为 1）的最短路径，用于点击远距离敌人或设施时靠近。</summary>
    public static IReadOnlyList<GridPoint> FindPathToAdjacent(LevelMap map, GridPoint start, GridPoint target,
        PathOptions? options = null)
    {
        options ??= new();
        ArgumentOutOfRangeException.ThrowIfNegative(options.MaxSteps);
        if (!map.Contains(start) || !map.Contains(target) || !CanStart(map, start, options)
            || start.ChebyshevDistance(target) <= 1)
            return [];

        var adjacentGoals = new List<GridPoint>(8);
        foreach (var dir in StepDirs)
        {
            var candidate = target + dir;
            if (!map.Contains(candidate)) continue;
            if (start.ChebyshevDistance(candidate) > options.MaxSteps) continue;
            if (CanEnter(map, candidate, options))
                adjacentGoals.Add(candidate);
        }

        if (adjacentGoals.Count == 0) return [];

        var distances = BuildDistanceMap(map, adjacentGoals, p => CanEnter(map, p, options), stopAt: start, maxDistance: options.MaxSteps);
        if (distances[map.Index(start)] == int.MaxValue) return [];
        return TracePath(map, start, distances, options.MaxSteps);
    }

    /// <summary>允许飞行或穿墙角色从非普通地形起算路径，也可由调用方强制放行起点。</summary>
    private static bool CanStart(LevelMap map, GridPoint p, PathOptions options) =>
        options.CanStartAnyTerrain || map.IsPassable(p)
        || map.BlockingActorAt(p) is Actors.Character c && (c.IsFlying || c.IsPhasing);

    private static bool CanEnter(LevelMap map, GridPoint p, PathOptions options) =>
        (options.PassablePredicate != null
            ? options.PassablePredicate(p)
            : map.IsPassable(p) || options.AllowClosedDoors && map.CanOpenDoor(p))
        && (!options.AvoidKnownTraps || map[p] != TerrainType.TrapVisible)
        && (!options.AvoidActors || map.BlockingActorAt(p) == null);

    /// <summary>参照原版 SPD PathFinder.buildDistanceMap：等权 8 向 BFS，允许斜向穿过墙角，返回各格到最近目标的步数（不可达为 int.MaxValue）。</summary>
    public static int[] BuildDistanceMap(LevelMap map, IEnumerable<GridPoint> goals, Func<GridPoint, bool> isPassable,
        GridPoint? stopAt = null, int maxDistance = int.MaxValue)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxDistance);
        var distances = new int[map.Terrain.Count];
        Array.Fill(distances, int.MaxValue);
        var queue = new Queue<GridPoint>();

        foreach (var g in goals)
        {
            if (!map.Contains(g) || !isPassable(g)) continue;
            int idx = map.Index(g);
            if (distances[idx] == 0) continue;
            distances[idx] = 0;
            queue.Enqueue(g);
            if (stopAt == g) return distances;
        }

        while (queue.TryDequeue(out var step))
        {
            if (stopAt == step) break;
            int nextDistance = distances[map.Index(step)] + 1;
            if (nextDistance > maxDistance) continue;

            foreach (var dir in ExpandDirs)
            {
                var n = step + dir;
                if (!map.Contains(n)) continue;
                int nIdx = map.Index(n);
                if (distances[nIdx] <= nextDistance) continue;
                if (n != stopAt && !isPassable(n)) continue;

                distances[nIdx] = nextDistance;
                queue.Enqueue(n);
            }
        }

        return distances;
    }

    /// <summary>按原版 SPD 下坡顺序（正交优先于斜向）从起点沿着距离场回溯到任意 0 距离目标，返回不含起点的完整路径。</summary>
    public static IReadOnlyList<GridPoint> TracePath(LevelMap map, GridPoint start, int[] distances,
        int maxSteps = int.MaxValue)
    {
        if (!map.Contains(start) || distances.Length != map.Terrain.Count) return [];
        int startDist = distances[map.Index(start)];
        if (startDist == int.MaxValue || startDist > maxSteps) return [];
        if (startDist == 0) return [];

        var path = new List<GridPoint>(startDist);
        var cur = start;
        int curDist = startDist;
        while (curDist > 0)
        {
            var best = cur;
            int minDist = curDist;
            foreach (var dir in StepDirs)
            {
                var n = cur + dir;
                if (!map.Contains(n)) continue;
                int d = distances[map.Index(n)];
                if (d < minDist)
                {
                    minDist = d;
                    best = n;
                }
            }
            if (best == cur) return [];
            path.Add(best);
            cur = best;
            curDist = minDist;
            if (path.Count > maxSteps) return [];
        }

        return path;
    }
}
