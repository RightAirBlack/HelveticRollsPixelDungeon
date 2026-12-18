using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public sealed class StandardDecorationStrategy : IDecorationStrategy
{
    public void Decorate(LevelGenerationContext context)
    {
        var (map, region, random) = (context.Map, context.Region, context.Random);
        if (map.Rooms.Count >= 2)
        {
            var entrance = context.EntranceRoom ?? map.Rooms[random.NextInt(map.Rooms.Count)];
            var exit = context.ExitRoom ?? map.Rooms.MaxBy(room => room.Center.ManhattanDistance(entrance.Center));
            context.EntranceRoom = entrance;
            context.ExitRoom = exit;
            map.PlaceStairs(entrance.Center, exit.Center);

            List<GridPoint> pools = [], thickets = [];
            var weights = region.RoomTemplateWeights.OrderBy(pair => pair.Key, StringComparer.Ordinal)
                .Select(pair => (pair.Key, pair.Value)).ToArray();
            foreach (var room in map.Rooms.Where(r => r != entrance && r != exit))
            {
                if (weights.Length == 0) break;
                switch (random.PickWeighted(weights))
                {
                    case GenerationIds.Water: pools.Add(room.Center); break;
                    case GenerationIds.Grass: thickets.Add(room.Center); break;
                    case GenerationIds.Treasure: map[room.Center] = TerrainType.Pedestal; break;
                }
            }

            var floors = map.Rooms.SelectMany(r => r.Points()).ToList();
            var traps = floors.Where(p => !entrance.Contains(p) && p.ChebyshevDistance(map.EntrancePos) > 3
                && p != map.ExitPos && map[p] == TerrainType.Floor).ToList();
            random.Shuffle(traps);
            if (map.Feeling is not (LevelFeeling.Water or LevelFeeling.Grass))
                LevelFeatures.Decorate(map, region, random, floors, context.DefaultWaterDensity, 0.16, pools, thickets);
            FeelingPainter.ScatterTraps(map, region, random, traps.Where(p => map[p] == TerrainType.Floor).ToList());
            return;
        }

        // 无显式房间列表的布局（如有机洞穴）：挑连通地板放置出入口楼梯、隐藏陷阱与地形簇。
        var allFloors = new GridRect(1, 1, map.Width - 2, map.Height - 2).Points()
            .Where(p => map[p] == TerrainType.Floor).ToList();
        if (allFloors.Count < 2)
            throw new InvalidDataException($"{region.Id}: At least two floor tiles are required to place stairs.");

        var entrancePos = allFloors[random.NextInt(allFloors.Count)];
        var exitPos = FindFarthestReachableFloor(map, entrancePos, allFloors);
        map.PlaceStairs(entrancePos, exitPos);

        var trapCandidates = allFloors
            .Where(p => p != entrancePos && p != exitPos && p.ChebyshevDistance(entrancePos) > 3 && map[p] == TerrainType.Floor)
            .ToList();
        random.Shuffle(trapCandidates);
        LevelFeatures.Decorate(map, region, random, allFloors, 0.12, 0.16);
        FeelingPainter.ScatterTraps(map, region, random, trapCandidates.Where(p => map[p] == TerrainType.Floor).ToList());
    }

    private static GridPoint FindFarthestReachableFloor(LevelMap map, GridPoint start, List<GridPoint> fallback)
    {
        var seen = new HashSet<GridPoint> { start };
        var queue = new Queue<GridPoint>();
        queue.Enqueue(start);
        var farthest = start;
        while (queue.TryDequeue(out var cur))
        {
            farthest = cur;
            foreach (var n in cur.Neighbors4())
            {
                if (map.Contains(n) && map.IsPassable(n) && seen.Add(n))
                    queue.Enqueue(n);
            }
        }
        return farthest != start ? farthest : fallback.MaxBy(p => p.ManhattanDistance(start));
    }
}
