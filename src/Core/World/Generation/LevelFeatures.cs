using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.World.Generation;

internal static class LevelFeatures
{
    internal static int Integer(RegionDef region, string field, int fallback) =>
        region.Extra.TryGetValue(field, out var value) ? value.GetInt32() : fallback;

    internal static void CarveFissures(LevelGenerationContext context)
    {
        var (map, region, random) = (context.Map, context.Region, context.Random);
        double density = region.Extra.TryGetValue(RegionKeys.ChasmDensity, out var field) ? field.GetDouble() : 0.10;
        if (!(density >= 0 && density <= 1))
            throw new InvalidDataException($"{region.Id}: chasm_density must be between zero and one.");
        if (density == 0) return;

        // Trace the solid bank of a room or passage. Door jambs and the outer wall stay solid.
        var banks = new GridRect(1, 1, map.Width - 2, map.Height - 2).Points()
            .Where(p => map[p] == TerrainType.Wall && p.Neighbors4().Any(n => map[n] == TerrainType.Floor)
                && !p.Neighbors4().Any(map.ReservedRoomCells.Contains)
                && !p.Neighbors4().Any(n => map[n].IsDoor() || map[n] == TerrainType.SecretDoor)).ToList();
        random.Shuffle(banks);
        var available = banks.ToHashSet();
        int budget = (int)Math.Ceiling(banks.Count * density);
        foreach (var seed in banks)
        {
            if (budget == 0) break;
            var p = seed;
            int length = Math.Min(budget, random.NextInt(3, 8));
            while (length-- > 0 && available.Remove(p))
            {
                map[p] = TerrainType.Chasm;
                budget--;
                var next = p.Neighbors4().Where(available.Contains).ToList();
                if (next.Count == 0) break;
                p = next[random.NextInt(next.Count)];
            }
        }
    }

    internal static void Decorate(LevelMap map, RegionDef region, IRandomSource random,
        IEnumerable<GridPoint> area, double defaultWater, double defaultGrass,
        List<GridPoint>? poolSeeds = null, List<GridPoint>? grassSeeds = null)
    {
        double Density(string key, double fallback) =>
            region.Extra.TryGetValue(key, out var value) ? value.GetDouble() : fallback;
        double water = Density(RegionKeys.WaterDensity, defaultWater), grass = Density(RegionKeys.GrassDensity, defaultGrass);
        if (!(water >= 0 && grass >= 0 && water + grass <= 1))
            throw new InvalidDataException($"{region.Id}: Water and grass densities must be nonnegative and sum to at most one.");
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

    internal static void FindPlacements(LevelMap map, RegionDef region)
    {
        var seen = ShadowcastFov.Scan(map, map.EntrancePos, Integer(region, RegionKeys.EntranceViewRadius, 8));
        var area = map.Rooms.Count > 0 ? map.Rooms.SelectMany(room => room.Points())
            : new GridRect(1, 1, map.Width - 2, map.Height - 2).Points();
        foreach (var p in area)
        {
            if (seen.Contains(p) || !map.IsPassable(p) || map[p].IsTrap()
                || p == map.EntrancePos || p == map.ExitPos) continue;
            if (map[p] != TerrainType.Pedestal) map.MonsterSpawnCandidates.Add(p);
            map.ItemPlacementCandidates.Add(p);
        }
    }
}
