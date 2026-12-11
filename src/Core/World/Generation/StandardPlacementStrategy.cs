using HelveticRolls.Core.Common;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.World.Generation;

public sealed class StandardPlacementStrategy : IPlacementStrategy
{
    public void PopulatePlacements(LevelGenerationContext context)
    {
        var (map, region) = (context.Map, context.Region);
        if (map.Rooms.Count > 0)
        {
            LevelFeatures.FindPlacements(map, region);
            return;
        }

        var seen = ShadowcastFov.Scan(map, map.EntrancePos, LevelFeatures.Integer(region, "entrance_view_radius", 8));
        foreach (var p in new GridRect(1, 1, map.Width - 2, map.Height - 2).Points())
        {
            if (seen.Contains(p) || !map.IsPassable(p) || map[p].IsTrap()
                || p == map.EntrancePos || p == map.ExitPos) continue;
            if (map[p] != TerrainType.Pedestal) map.MonsterSpawnCandidates.Add(p);
            map.ItemPlacementCandidates.Add(p);
        }
    }
}
