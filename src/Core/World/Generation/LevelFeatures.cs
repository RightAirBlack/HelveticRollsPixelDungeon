using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.World.Generation;

internal static class LevelFeatures
{
    internal static int Integer(RegionDefinition region, string field, int fallback) =>
        region.Extra.TryGetValue(field, out var value) ? value.GetInt32() : fallback;

    internal static void Decorate(LevelMap map, RegionDefinition region, IRandomSource random,
        IEnumerable<GridPoint> area, double defaultWater, double defaultGrass,
        List<GridPoint>? poolSeeds = null, List<GridPoint>? grassSeeds = null)
    {
        double Density(string key, double fallback) =>
            region.Extra.TryGetValue(key, out var value) ? value.GetDouble() : fallback;
        double water = Density("water_density", defaultWater), grass = Density("grass_density", defaultGrass);
        if (!(water >= 0 && grass >= 0 && water + grass <= 1))
            throw new InvalidDataException($"{region.Id}: 水域与草丛比例必须非负且总和不能超过 1。");
        var floors = area.Where(p => map[p] == TerrainType.Floor).ToList();
        random.Shuffle(floors);
        var available = floors.ToHashSet();
        Grow((int)(floors.Count * water), TerrainType.Water, poolSeeds);
        Grow((int)(floors.Count * grass), TerrainType.HighGrass, grassSeeds);

        void Grow(int budget, TerrainType tile, List<GridPoint>? preferred)
        {
            // 从主题房间优先播种，每个种子随机向四邻扩散。只改房内空地，
            // 簇的预算独立于门、楼梯和陷阱，狭小房间填满后可在下一房重新播种。
            foreach (var seed in (preferred ?? []).Concat(floors))
            {
                if (budget == 0) break;
                if (!available.Contains(seed)) continue;
                int patch = Math.Min(budget, random.NextInt(5, 16));
                List<GridPoint> frontier = [seed];
                while (patch > 0 && frontier.Count > 0)
                {
                    int i = random.NextInt(frontier.Count);
                    var p = frontier[i];
                    frontier[i] = frontier[^1];
                    frontier.RemoveAt(frontier.Count - 1);
                    if (!available.Remove(p)) continue;
                    map[p] = tile == TerrainType.HighGrass && random.Chance(0.18) ? TerrainType.Grass : tile;
                    patch--;
                    budget--;
                    frontier.AddRange(p.Neighbors4().Where(available.Contains));
                }
            }
        }
    }

    internal static void FindPlacements(LevelMap map, RegionDefinition region)
    {
        var seen = ShadowcastFov.Scan(map, map.EntrancePos, Integer(region, "entrance_view_radius", 8));
        foreach (var p in map.Rooms.SelectMany(room => room.Points()))
        {
            if (seen.Contains(p) || !map.IsPassable(p) || map[p].IsTrap()
                || p == map.EntrancePos || p == map.ExitPos) continue;
            if (map[p] != TerrainType.Pedestal) map.MonsterSpawnCandidates.Add(p);
            map.ItemPlacementCandidates.Add(p);
        }
    }
}
