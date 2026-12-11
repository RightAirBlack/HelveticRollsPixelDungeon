using HelveticRolls.Core.Common;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.Tests;

public class ShadowcastFovTests
{
    private static LevelMap Floor(int width, int height)
    {
        var map = new LevelMap(width, height, "test", 1, 0);
        foreach (var p in new GridRect(0, 0, width, height).Points()) map[p] = TerrainType.Floor;
        return map;
    }

    [Fact]
    public void EuclideanDiskClipsAtEdgesAndFogRemembersPreviousView()
    {
        var map = Floor(13, 11);
        GridPoint origin = new(6, 4);
        var seen = ShadowcastFov.Compute(map, origin, 5);
        foreach (var p in new GridRect(0, 0, 13, 11).Points())
        {
            bool expected = origin.EuclideanDistanceSquared(p) <= 25;
            Assert.Equal(expected, seen.Contains(p));
            Assert.Equal(expected, map.Visible[map.Index(p)]);
            Assert.Equal(expected, map.Explored[map.Index(p)]);
        }
        GridPoint corner = new(12, 10);
        Assert.Equal(corner, Assert.Single(ShadowcastFov.Compute(map, corner, 0)));
        Assert.False(map.Visible[map.Index(origin)]);
        Assert.True(map.Explored[map.Index(origin)]);
    }

    [Theory]
    [InlineData(TerrainType.ClosedDoor)]
    [InlineData(TerrainType.Wall)]
    [InlineData(TerrainType.HighGrass)]
    public void OpaqueNearFaceIsVisibleAndCastsAShadowInAllOctants(TerrainType terrain)
    {
        GridPoint origin = new(4, 4);
        foreach (var near in origin.Neighbors8())
        {
            var map = Floor(9, 9);
            map[near] = terrain;
            var behind = near + (near - origin);
            var seen = ShadowcastFov.Compute(map, origin, 5);
            Assert.Contains(near, seen);
            Assert.DoesNotContain(behind, seen);
            Assert.False(map.Explored[map.Index(behind)]);
            map[near] = TerrainType.OpenDoor;
            Assert.Contains(behind, ShadowcastFov.Compute(map, origin, 5));
        }
    }

    [Fact]
    public void TransparentCellsSeeEachOtherReciprocallyAroundCorners()
    {
        var map = Floor(13, 11);
        var points = new GridRect(0, 0, 13, 11).Points().ToArray();
        var rng = new SeededRandom(7301);
        foreach (var p in points) if (rng.Chance(0.24)) map[p] = TerrainType.Wall;
        var views = points.Where(p => !map[p].BlocksVision()).ToDictionary(p => p, p => ShadowcastFov.Compute(map, p, 9));
        foreach (var (a, view) in views)
            foreach (var (b, reverse) in views)
                Assert.True(view.Contains(b) == reverse.Contains(a), $"{a} ↔ {b}");
    }
}
