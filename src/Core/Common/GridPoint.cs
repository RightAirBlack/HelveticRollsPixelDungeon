namespace HelveticRolls.Core.Common;

/// <summary>整数网格坐标。屏幕上方为负 Y，邻居从北侧开始按顺时针枚举。</summary>
public readonly record struct GridPoint(int X, int Y)
{
    private static readonly GridPoint[] Directions =
    [
        new(0, -1), new(1, -1), new(1, 0), new(1, 1),
        new(0, 1), new(-1, 1), new(-1, 0), new(-1, -1)
    ];

    public IEnumerable<GridPoint> Neighbors4() => Neighbors(2);
    public IEnumerable<GridPoint> Neighbors8() => Neighbors(1);

    private IEnumerable<GridPoint> Neighbors(int step)
    {
        for (int i = 0; i < Directions.Length; i += step)
        {
            long x = (long)X + Directions[i].X;
            long y = (long)Y + Directions[i].Y;
            // 坐标边缘没有可表示的外侧邻居，不能回绕到另一端。
            if (x is >= int.MinValue and <= int.MaxValue && y is >= int.MinValue and <= int.MaxValue)
                yield return new((int)x, (int)y);
        }
    }

    public long ChebyshevDistance(GridPoint other) =>
        Math.Max(Math.Abs((long)X - other.X), Math.Abs((long)Y - other.Y));

    public long ManhattanDistance(GridPoint other) =>
        Math.Abs((long)X - other.X) + Math.Abs((long)Y - other.Y);

    public Int128 EuclideanDistanceSquared(GridPoint other)
    {
        Int128 dx = (long)X - other.X;
        Int128 dy = (long)Y - other.Y;
        return dx * dx + dy * dy;
    }

    public static GridPoint operator +(GridPoint a, GridPoint b) =>
        new(checked(a.X + b.X), checked(a.Y + b.Y));

    public static GridPoint operator -(GridPoint a, GridPoint b) =>
        new(checked(a.X - b.X), checked(a.Y - b.Y));
}
