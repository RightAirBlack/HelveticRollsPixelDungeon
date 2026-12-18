using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Fov;
using HelveticRolls.Core.World.Generation;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Tests;

public class FacilityTests
{
    [Fact]
    public void ModPatchMergesStatesAndReplaceDropsPreviousProperties()
    {
        var db = TestPacks.Load(
            ("base/facilities/a.json", """
                [{"id":"base:a","tags":["old"],
                  "description":{"blocks_movement":true,"sprite_id":"base:s"},
                  "components":{"mod:glow":{}},
                  "component_groups":{"lit":{"base:facility_state":{"frame":"base:lit","blocks_vision":true}}}},
                 {"id":"base:b","tags":["old"],"description":{"blocks_vision":true}}]
                """),
            ("base/sprites/a.json", """{"id":"base:s","frame_columns":2,"frames":{"base:intact":[0,0],"base:lit":[1,0]}}"""),
            ("mods/theme/mod.json", """{"id":"theme"}"""),
            ("mods/theme/facilities/a.json", """
                [{"id":"base:a","merge_mode":"patch","tags":["new"],
                  "component_groups":{"lit":{"base:facility_state":{"blocks_vision":false}}}},
                 {"id":"base:b","merge_mode":"replace","description":{"sprite_id":"theme:missing"}}]
                """)).Database;
        var a = db.Facilities["base:a"];
        Assert.True(a.BlocksMovement);
        Assert.Equal("new", Assert.Single(a.Tags));
        Assert.Equal("mod:glow", Assert.Single(a.Components).Key);
        Assert.False(a.States["lit"].BlocksVision);
        Assert.Equal(DataCategories.BasePrefix + "lit", a.States["lit"].Frame);
        Assert.False(db.Facilities["base:b"].BlocksVision);
        Assert.Empty(db.Facilities["base:b"].Tags);
        Assert.Equal(new DataDiagnostic("missing_reference", "facilities", "base:b", "theme",
            "sprite_id", "sprites", "theme:missing"), Assert.Single(db.ValidateReferences()));
    }

    [Fact]
    public void AllIndexesAgreeAcrossCollisionsRemovalAndReuse()
    {
        var map = new LevelMap(30, 30, "test", 1, 42);
        var def = new FacilityDef { Id = "test:pot", Tags = ["pot", "pot", "shared"] };
        var left = new FacilityInstance("left", def, new(2, 3));
        var right = new FacilityInstance("right", def, new(4, 3));
        var far = new FacilityInstance("far", def with { Id = "test:far", Tags = ["shared"] }, new(9, 9));
        foreach (var f in new[] { right, far, left }) Assert.True(map.AddFacility(f));
        Assert.False(map.AddFacility(new("collision", far.Def, left.Position)));
        Assert.False(map.AddFacility(new("outside", def, new(-1, 3))));
        Assert.False(new LevelMap(30, 30, "test", 2, 42).AddFacility(left));
        Assert.True(map.TryGetFacilityAt(left.Position, out var indexed));
        Assert.Same(left, indexed);
        Assert.True(map.HasFacilityAt(left.Position));
        Assert.Equal(2, map.GetFacilitiesByDef(def.Id).Count);
        Assert.Equal(2, map.GetFacilitiesByTag("pot").Count);
        Assert.Equal(3, map.GetFacilitiesByTag("shared").Count);
        Assert.Same(left, Assert.Single(map.GetFacilitiesInRect(new(2, 3, 1, 1))));
        Assert.Same(left, Assert.Single(map.GetFacilitiesInRect(new(-30, -30, 34, 34))));
        Assert.Empty(map.GetFacilitiesInRect(new(int.MaxValue, int.MaxValue, 1, 1)));
        Assert.Same(left, map.FindNearestFacility(new(3, 3)));
        Assert.Same(far, map.FindNearestFacility(left.Position, f => f.Def == far.Def));
        Assert.Null(map.FindNearestFacility(left.Position, _ => false));

        Assert.True(map.RemoveFacility(left.Position));
        Assert.False(map.RemoveFacility(left.Position));
        Assert.False(map.HasFacilityAt(left.Position));
        Assert.Same(right, Assert.Single(map.GetFacilitiesByDef(def.Id)));
        Assert.Same(right, Assert.Single(map.GetFacilitiesByTag("pot")));
        Assert.Empty(map.GetFacilitiesInRect(new(2, 3, 1, 1)));
        Assert.Same(right, map.FindNearestFacility(left.Position));
        Assert.True(map.RemoveFacility(right.Position));
        Assert.Empty(map.GetFacilitiesByTag("pot"));
        Assert.Empty(map.GetFacilitiesByDef(def.Id));
        Assert.Same(far, Assert.Single(map.GetFacilitiesByTag("shared")));
        Assert.True(map.AddFacility(left));
        Assert.Same(left, Assert.Single(map.GetFacilitiesByTag("pot")));
    }

    [Fact]
    public void CustomFacilityOnFloorControlsPathAndVisionIndependentlyOfTerrain()
    {
        var map = new LevelMap(5, 1, "test", 1, 0);
        foreach (var p in new GridRect(0, 0, 5, 1).Points()) map[p] = TerrainType.Floor;
        GridPoint pos = new(2, 0), target = new(4, 0);
        var def = new FacilityDef { Id = "mod:screen", Description = new FacilityDescription { BlocksMovement = true, BlocksVision = true } };
        ShadowcastFov.Compute(map, default, 5);
        Assert.True(map.AddFacility(new("screen", def, pos)));
        Assert.Equal(TerrainType.Floor, map[pos]);
        Assert.False(map.IsPassable(pos));
        Assert.Empty(AStarPathfinder.FindPath(map, default, target));
        Assert.False(map.Visible[map.Index(target)]);
        Assert.True(map.RemoveFacility(pos));
        Assert.NotEmpty(AStarPathfinder.FindPath(map, default, target));
        Assert.True(map.Visible[map.Index(target)]);
    }

    [Fact]
    public void DoorChangesMovementPathfindingAndCachedVisibilityWithoutLosingGround()
    {
        var db = DungeonScenario.Shipped().Database;
        var map = new LevelMap(5, 1, "test", 1, 0, db.Facilities);
        foreach (var p in new GridRect(0, 0, 5, 1).Points()) map[p] = TerrainType.Floor;
        GridPoint pos = new(2, 0), behind = new(4, 0);
        map[pos] = TerrainType.Water;
        ShadowcastFov.Compute(map, default, 5);
        var door = new FacilityInstance("door", db.Facilities["base:door"], pos);
        Assert.True(map.AddFacility(door));
        Assert.True(door.IsBlockingMovement && door.IsBlockingVision);
        Assert.False(map.IsPassable(pos));
        Assert.False(map.Visible[map.Index(behind)]);
        Assert.True(map.Explored[map.Index(behind)]);
        Assert.Empty(AStarPathfinder.FindPath(map, default, behind, new(AllowClosedDoors: false)));
        Assert.NotEmpty(AStarPathfinder.FindPath(map, default, behind));
        door.CustomState["key"] = 7;

        Assert.True(map.SetFacilityState(pos, "open"));
        Assert.Equal(("base:door_open", DataCategories.BasePrefix + FacilityStates.Open), (door.ActiveSpriteId, door.ActiveFrame));
        Assert.False(door.IsBlockingMovement || door.IsBlockingVision);
        Assert.True(map.IsPassable(pos));
        Assert.True(map.Visible[map.Index(behind)]);
        Assert.NotEmpty(AStarPathfinder.FindPath(map, default, behind, new(AllowClosedDoors: false)));
        map[pos] = TerrainType.ClosedDoor;
        Assert.Same(door, Assert.Single(map.GetFacilitiesByTag("door")));
        Assert.Equal(7, door.CustomState["key"]);
        Assert.Equal("closed", door.State);
        Assert.False(map.Visible[map.Index(behind)]);
        Assert.True(map.RemoveFacility(pos));
        Assert.Equal(TerrainType.Water, map[pos]);
        Assert.True(map.IsPassable(pos));
        Assert.True(map.Visible[map.Index(behind)]);
    }

    [Fact]
    public void SessionOpensDoorAndTramplesGrassOnTheSameInstances()
    {
        GridPoint doorPos = new(3, 4), grassPos = new(4, 4);
        var game = DungeonScenario.Start(layout: map =>
        {
            map[doorPos] = TerrainType.ClosedDoor;
            map[grassPos] = TerrainType.HighGrass;
        });
        Assert.True(game.Map.TryGetFacilityAt(doorPos, out var door));
        Assert.True(game.Map.TryGetFacilityAt(grassPos, out var grass));
        Assert.DoesNotContain(grassPos, game.Hero.FieldOfView);
        var east = new MoveCommand(new(1, 0));
        Assert.True(game.Execute(east));
        Assert.Equal(doorPos, game.Hero.Position);
        Assert.Equal("open", door.State);
        Assert.Contains(grassPos, game.Hero.FieldOfView);
        Assert.True(game.Execute(east));
        Assert.Equal(grassPos, game.Hero.Position);
        Assert.Equal("closed", door.State);
        Assert.Equal("trampled", grass.State);
        Assert.Equal("base:furrowed_grass", grass.ActiveSpriteId);
        Assert.False(game.Map.BlocksVision(grassPos));
        game.Map[grassPos] = TerrainType.Water;
        Assert.False(game.Map.HasFacilityAt(grassPos));
        Assert.Empty(game.Map.GetFacilitiesByDef(grass.Def.Id));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(5)]
    public void GeneratedFacilityTilesUseTheLoadedDefs(int depth)
    {
        var db = DungeonScenario.Shipped().Database;
        var map = new LevelGeneratorRegistry().Generate(db.Regions["base:sewers"], depth, 42, db.Facilities);
        var doors = map.GetFacilitiesByDef("base:door");
        Assert.NotEmpty(doors);
        Assert.Equal(map.Terrain.Count(t => t.IsDoor()), doors.Count);
        Assert.All(doors, f => Assert.Same(db.Facilities["base:door"], f.Def));
        var grass = map.GetFacilitiesByDef("base:high_grass");
        Assert.Equal(map.Terrain.Count(t => t == TerrainType.HighGrass), grass.Count);
        if (depth == 1) Assert.NotEmpty(grass);
        else
        {
            var pillars = map.GetFacilitiesByDef("base:statue");
            Assert.Equal(4, pillars.Count);
            Assert.All(pillars, f => Assert.True(f.IsBlockingMovement && f.IsBlockingVision));
            var statue = new FacilityInstance("statue", db.Facilities["base:statue"], default);
            Assert.True(statue.IsBlockingMovement);
            Assert.False(statue.IsBlockingVision);
        }
    }
}
