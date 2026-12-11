using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.Tests;

public class GridTests
{
    [Fact]
    public void DistancesAndOffsetsWorkAcrossNegativeCoordinates()
    {
        GridPoint a = new(-4, 3), b = new(2, -5);
        Assert.Equal(8, a.ChebyshevDistance(b));
        Assert.Equal(14, a.ManhattanDistance(b));
        Assert.Equal((Int128)100, a.EuclideanDistanceSquared(b));
        Assert.Equal(new GridPoint(6, -8), b - a);
        Assert.Equal(b, a + (b - a));

        GridPoint min = new(int.MinValue, int.MinValue), max = new(int.MaxValue, int.MaxValue);
        Assert.Equal((Int128)2 * uint.MaxValue * uint.MaxValue, min.EuclideanDistanceSquared(max));
    }

    [Fact]
    public void NeighborsAreClockwiseAndStayInCoordinateRange()
    {
        GridPoint p = new(4, 5);
        GridPoint[] four = [new(4, 4), new(5, 5), new(4, 6), new(3, 5)];
        GridPoint[] eight = [new(4, 4), new(5, 4), new(5, 5), new(5, 6),
                             new(4, 6), new(3, 6), new(3, 5), new(3, 4)];
        Assert.Equal(four, p.Neighbors4());
        Assert.Equal(eight, p.Neighbors8());
        Assert.Equal(3, new GridPoint(int.MaxValue, int.MinValue).Neighbors8().Count());
    }

    [Fact]
    public void RectanglesUseHalfOpenEdgesAndRequireAreaToIntersect()
    {
        GridRect room = new(-2, 5, 4, 3);
        Assert.Equal(new GridPoint(0, 6), room.Center);
        Assert.True(room.Contains(new(-2, 5)));
        Assert.True(room.Contains(new(1, 7)));
        Assert.False(room.Contains(new(2, 7)));
        Assert.False(room.Contains(new(1, 8)));
        Assert.True(room.Intersects(new(1, 7, 3, 2)));
        Assert.False(room.Intersects(new(2, 5, 1, 1)));
        Assert.False(room.Intersects(new(0, 6, 0, 1)));
        Assert.False(room.Intersects(new(-3, 8, 5, 1)));
    }

    [Theory]
    [InlineData(0, 3, 0)]
    [InlineData(3, 0, 0)]
    [InlineData(1, 1, 1)]
    [InlineData(1, 4, 4)]
    [InlineData(4, 1, 4)]
    [InlineData(4, 3, 10)]
    public void BoundaryAndInteriorPartitionEveryRow(int width, int height, int boundaryCount)
    {
        GridRect room = new(-1, -1, width, height);
        var all = room.Points().ToArray();
        var boundary = room.BoundaryPoints().ToArray();
        var interior = room.InteriorPoints().ToArray();

        Assert.Equal(width * height, all.Length);
        Assert.Equal(all.Length, all.Distinct().Count());
        Assert.All(all, p => Assert.True(room.Contains(p)));
        Assert.Equal(boundaryCount, boundary.Length);
        Assert.Equal(all.Where(p => p.X == -1 || p.Y == -1 || p.X == width - 2 || p.Y == height - 2), boundary);
        Assert.Equal(all.Except(boundary), interior);
    }

    [Fact]
    public void RectanglesHandleTheLastRepresentableCellAndRejectInvalidSizes()
    {
        var last = new GridRect(int.MaxValue, int.MaxValue, 1, 1);
        Assert.Equal(last.Center, Assert.Single(last.Points()));
        Assert.Equal(last.Center, Assert.Single(last.BoundaryPoints()));
        Assert.Empty(last.InteriorPoints());
        Assert.Throws<ArgumentOutOfRangeException>(() => new GridRect(int.MaxValue, 0, 2, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new GridRect(0, 0, 1, -1));
        Assert.Throws<InvalidOperationException>(() => default(GridRect).Center);
    }
}
