using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public sealed class SewerBossLevelGenerator : ILevelGenerator
{
    public void Generate(LevelMap map, RegionDefinition region, IRandomSource random)
    {
        if (map.Width < 13 || map.Height < 15)
            throw new InvalidDataException($"{region.Id}: The arena requires at least 13 by 15 tiles.");
        int middle = map.Width / 2;
        GridRect hall = new(middle - 2, map.Height - 5, 5, 4);
        GridRect arena = new(2, 2, map.Width - 4, hall.Y - 3);
        map.Rooms.AddRange([hall, arena]);
        foreach (var room in map.Rooms)
            foreach (var p in room.Points()) map[p] = TerrainType.Floor;
        map[new(middle, hall.Y - 1)] = TerrainType.ClosedDoor;
        map.PlaceStairs(hall.Center, new(middle, arena.Y));
        map.IsExitLocked = true;

        // 柱子分置中轴两侧，保留环绕柱子和横穿中央的通路。
        int dx = arena.Width / 4, dy = arena.Height / 4;
        foreach (int x in new[] { -dx, dx })
            foreach (int y in new[] { -dy, dy })
                map[arena.Center + new GridPoint(x, y)] = TerrainType.Statue;
        LevelFeatures.Decorate(map, region, random, arena.Points(), 0.24, 0);
        LevelFeatures.FindPlacements(map, region);
    }
}
