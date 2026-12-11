using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Fov;
using HelveticRolls.Core.World.Generation;

namespace HelveticRolls.Core.Tests;

public class LevelGenerationTests
{
    private static readonly RegionDefinition Region = TestPacks.Load(("base/regions/test.json", """
        {"id":"base:test","min_depth":1,"max_depth":5,"boss_depth":5,
         "map_size":{"min_width":34,"max_width":42,"min_height":29,"max_height":35},
         "extra":{"generator_id":"standard_rooms","boss_generator_id":"sewer_boss","min_rooms":6,"max_rooms":9,
                  "water_density":0.19,"grass_density":0.08,"entrance_view_radius":7}}
        """)).Database.Regions["base:test"];

    [Fact]
    public void TwentySeedsAtEveryDepthReplayWithLegalDoorsAndReachableRooms()
    {
        var registry = new LevelGeneratorRegistry();
        HashSet<string> layouts = [];
        for (int seed = 0; seed < 20; seed++)
        for (int depth = 1; depth <= 5; depth++)
        {
            var map = registry.Generate(Region, depth, seed);
            var copy = registry.Generate(Region, depth, seed);
            Assert.Equal((Region.Id, depth, (long)seed), (map.RegionId, map.Depth, map.Seed));
            Assert.InRange(map.Width, 34, 42);
            Assert.InRange(map.Height, 29, 35);
            Assert.Equal((map.Width, map.Height, map.EntrancePos, map.ExitPos, map.IsExitLocked),
                (copy.Width, copy.Height, copy.EntrancePos, copy.ExitPos, copy.IsExitLocked));
            Assert.Equal(map.Terrain.ToArray(), copy.Terrain.ToArray());
            Assert.Equal(map.Rooms.ToArray(), copy.Rooms.ToArray());
            Assert.Equal(map.MonsterSpawnCandidates.ToArray(), copy.MonsterSpawnCandidates.ToArray());
            Assert.Equal(map.ItemPlacementCandidates.ToArray(), copy.ItemPlacementCandidates.ToArray());
            Assert.True(MapConnectivityValidator.IsConnected(map), $"seed={seed}, depth={depth}");
            Assert.All(map.Rooms, r => Assert.DoesNotContain(map.Rooms, other => other != r && other.Intersects(r)));
            Assert.Equal(map.Rooms.Count, map.Rooms.Distinct().Count());
            var bounds = new GridRect(0, 0, map.Width, map.Height);
            Assert.All(bounds.BoundaryPoints(), p => Assert.Equal(TerrainType.Wall, map[p]));
            var doors = bounds.Points().Where(p => map[p] == TerrainType.ClosedDoor).ToList();
            Assert.NotEmpty(doors);
            foreach (var p in doors)
            {
                var across = p.Neighbors4().Where(n => map[n].IsPassable()).ToArray();
                Assert.Equal(2, across.Length);
                Assert.True(across[0].X == across[1].X || across[0].Y == across[1].Y);
                Assert.Contains(across, n => map.Rooms.Any(r => r.Contains(n)));
            }
            Assert.Contains(TerrainType.Water, map.Terrain);
            Assert.DoesNotContain(true, map.Explored);
            Assert.DoesNotContain(true, map.Visible);
            var seen = ShadowcastFov.Compute(map, map.EntrancePos, 7);
            Assert.NotEmpty(map.MonsterSpawnCandidates);
            Assert.NotEmpty(map.ItemPlacementCandidates);
            Assert.All(map.MonsterSpawnCandidates.Concat(map.ItemPlacementCandidates), p =>
            {
                Assert.DoesNotContain(p, seen);
                Assert.True(map[p].IsPassable() && !map[p].IsTrap() && p != map.ExitPos);
            });
            Assert.Equal(depth == 5, map.IsExitLocked);
            if (depth == 5)
            {
                Assert.Equal(2, map.Rooms.Count);
                Assert.Equal(4, map.Terrain.Count(t => t == TerrainType.Statue));
                Assert.True(map.Rooms[0].Contains(map.EntrancePos) && map.Rooms[1].Contains(map.ExitPos));
                map.IsExitLocked = false;
                Assert.Equal(TerrainType.Exit, map[map.ExitPos]);
            }
            else
            {
                Assert.InRange(map.Rooms.Count, 6, 9);
                // 每个连接有两扇门；至少有一条连接在生成树以外。
                Assert.True(doors.Count >= 2 * map.Rooms.Count);
                Assert.NotEmpty(map.Traps);
                Assert.Contains(TerrainType.HighGrass, map.Terrain);
            }
            Assert.True(layouts.Add(string.Join(',', map.Terrain.Select(t => (int)t))));
        }
    }

    [Fact]
    public void ThinTwoRoomRegionRespectsZeroDensityAndReplaysFromLevelSeed()
    {
        var region = TestPacks.Load(("base/regions/strip.json", """
            {"id":"base:strip","min_depth":7,"max_depth":7,
             "map_size":{"min_width":9,"max_width":9,"min_height":16,"max_height":16},
             "extra":{"min_rooms":2,"max_rooms":2,"grass_density":0,"water_density":0}}
            """)).Database.Regions["base:strip"];
        var registry = new LevelGeneratorRegistry();
        var map = registry.Generate(region, 7, new SeededRandom(44));
        Assert.Equal(44, map.Seed);
        Assert.Equal(map.Terrain.ToArray(), registry.Generate(region, 7, map.Seed).Terrain.ToArray());
        Assert.Equal(4, map.Terrain.Count(t => t.IsDoor()));
        Assert.DoesNotContain(map.Terrain, t => t.IsWater() || t is TerrainType.HighGrass or TerrainType.Grass);
        Assert.True(MapConnectivityValidator.IsConnected(map));
        map[new(1, 1)] = TerrainType.Floor;
        map[new(1, 2)] = TerrainType.Wall;
        map[new(2, 1)] = TerrainType.Wall;
        Assert.False(MapConnectivityValidator.IsConnected(map));
    }

    [Fact]
    public void CustomStrategySelectedByIdAndBossDepth()
    {
        var region = TestPacks.Load(("base/regions/other.json", """
            {"id":"base:other","min_depth":9,"max_depth":10,"boss_depth":9,
             "extra":{"boss_generator_id":"mod:arena","generator_id":"missing"}}
            """)).Database.Regions["base:other"];
        var registry = new LevelGeneratorRegistry();
        registry.Register("mod:arena", new CustomArena());
        Assert.Equal(new GridPoint(2, 1), registry.Generate(region, 9, 4).ExitPos);
        Assert.Throws<InvalidDataException>(() => registry.Generate(region, 10, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => registry.Generate(region, 1, 4));
    }

    [Fact]
    public void LoopRoomsAndCavernStrategiesProduceConnectedDeterministicMaps()
    {
        var loopRegion = TestPacks.Load(("base/regions/loop.json", """
            {"id":"base:loop","min_depth":1,"max_depth":2,"boss_depth":99,
             "map_size":{"min_width":32,"max_width":38,"min_height":30,"max_height":36},
             "extra":{"generator_id":"modular","layout_strategy":"loop_rooms","decoration_strategy":"standard_decoration",
                      "placement_strategy":"standard_placement","min_rooms":6,"max_rooms":8,
                      "water_density":0.16,"grass_density":0.12,"entrance_view_radius":8}}
            """)).Database.Regions["base:loop"];

        var cavernRegion = TestPacks.Load(("base/regions/cavern.json", """
            {"id":"base:cavern","min_depth":1,"max_depth":2,"boss_depth":99,
             "map_size":{"min_width":32,"max_width":38,"min_height":30,"max_height":36},
             "extra":{"generator_id":"cavern","water_density":0.18,"grass_density":0.10,"entrance_view_radius":7}}
            """)).Database.Regions["base:cavern"];

        var registry = new LevelGeneratorRegistry();
        for (int seed = 0; seed < 20; seed++)
        {
            var loopMap = registry.Generate(loopRegion, 1, seed);
            var loopCopy = registry.Generate(loopRegion, 1, seed);
            Assert.Equal(loopMap.Terrain.ToArray(), loopCopy.Terrain.ToArray());
            Assert.True(MapConnectivityValidator.IsConnected(loopMap), $"loop seed={seed}");
            Assert.True(loopMap.Rooms.Count >= 4);
            Assert.All(loopMap.Rooms, r => Assert.DoesNotContain(loopMap.Rooms, other => other != r && other.Intersects(r)));
            var bounds = new GridRect(0, 0, loopMap.Width, loopMap.Height);
            Assert.All(bounds.BoundaryPoints(), p => Assert.Equal(TerrainType.Wall, loopMap[p]));
            var doors = bounds.Points().Where(p => loopMap[p] == TerrainType.ClosedDoor).ToList();
            Assert.NotEmpty(doors);
            foreach (var p in doors)
            {
                var across = p.Neighbors4().Where(n => loopMap[n].IsPassable()).ToArray();
                Assert.Equal(2, across.Length);
                Assert.True(across[0].X == across[1].X || across[0].Y == across[1].Y);
            }
            Assert.NotEmpty(loopMap.MonsterSpawnCandidates);
            Assert.NotEmpty(loopMap.ItemPlacementCandidates);

            var cavernMap = registry.Generate(cavernRegion, 1, seed);
            var cavernCopy = registry.Generate(cavernRegion, 1, seed);
            Assert.Equal(cavernMap.Terrain.ToArray(), cavernCopy.Terrain.ToArray());
            Assert.True(MapConnectivityValidator.IsConnected(cavernMap), $"cavern seed={seed}");
            var cavernBounds = new GridRect(0, 0, cavernMap.Width, cavernMap.Height);
            Assert.All(cavernBounds.BoundaryPoints(), p => Assert.Equal(TerrainType.Wall, cavernMap[p]));
            Assert.NotEmpty(cavernMap.MonsterSpawnCandidates);
            Assert.NotEmpty(cavernMap.ItemPlacementCandidates);
        }
    }

    [Fact]
    public void ModularPipelineResolvesCustomRegisteredSubStrategies()
    {
        var region = TestPacks.Load(("base/regions/mod.json", """
            {"id":"base:mod","min_depth":1,"max_depth":1,"boss_depth":99,
             "map_size":{"min_width":10,"max_width":10,"min_height":10,"max_height":10},
             "extra":{"generator_id":"modular","layout_strategy":"mod:box",
                      "decoration_strategy":"mod:mark","placement_strategy":"standard_placement"}}
            """)).Database.Regions["base:mod"];
        var registry = new LevelGeneratorRegistry();
        registry.RegisterLayout("mod:box", new BoxLayout());
        registry.RegisterDecoration("mod:mark", new FixedDecor());
        var map = registry.Generate(region, 1, 7);
        Assert.Equal(new GridPoint(1, 1), map.EntrancePos);
        Assert.Equal(new GridPoint(8, 8), map.ExitPos);
        Assert.Equal(TerrainType.Water, map[new(4, 4)]);
        Assert.True(MapConnectivityValidator.IsConnected(map));
    }

    private sealed class BoxLayout : ILayoutStrategy
    {
        public void GenerateLayout(LevelGenerationContext context)
        {
            var room = new GridRect(1, 1, 8, 8);
            context.Map.Rooms.Add(room);
            foreach (var p in room.Points()) context.Map[p] = TerrainType.Floor;
        }
    }

    private sealed class FixedDecor : IDecorationStrategy
    {
        public void Decorate(LevelGenerationContext context)
        {
            context.Map.PlaceStairs(new(1, 1), new(8, 8));
            context.Map[new(4, 4)] = TerrainType.Water;
        }
    }

    private sealed class CustomArena : ILevelGenerator
    {
        public void Generate(LevelMap map, RegionDefinition region, IRandomSource random) =>
            map.PlaceStairs(new(1, 1), new(2, 1));
    }
}
