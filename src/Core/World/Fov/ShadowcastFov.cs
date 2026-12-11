using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Fov;

public static class ShadowcastFov
{
    public static IReadOnlySet<GridPoint> Compute(LevelMap map, GridPoint origin, int radius)
    {
        var visible = Scan(map, origin, radius);
        map.LastView = (origin, radius);
        map.CurrentView = visible;
        Array.Clear(map.Visible);
        foreach (var p in visible)
            map.Visible[map.Index(p)] = map.Explored[map.Index(p)] = true;
        return visible;
    }

    // 生成器也可查询出生视野；生成候选点时不应提前揭开玩家的探索迷雾。
    internal static HashSet<GridPoint> Scan(LevelMap map, GridPoint origin, int radius)
    {
        if (!map.Contains(origin)) throw new ArgumentOutOfRangeException(nameof(origin));
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        HashSet<GridPoint> visible = [origin];
        long radiusSquared = (long)radius * radius;
        // 把第一八分区的 (深度, 横向偏移) 镜像/转置到八个方向。
        // 每行只扫描仍透光的斜率区间。轴线和对角线由相邻分区共享，集合自动去重。
        for (int octant = 0; octant < 8; octant++)
        {
            bool transpose = (octant & 1) != 0;
            int sx = (octant & 2) == 0 ? 1 : -1;
            int sy = (octant & 4) == 0 ? 1 : -1;
            int xLimit = sx > 0 ? map.Width - 1 - origin.X : origin.X;
            int yLimit = sy > 0 ? map.Height - 1 - origin.Y : origin.Y;
            int limit = Math.Min(radius, transpose ? yLimit : xLimit);
            Cast(1, new(0, 1), new(1, 1));

            void Cast(int depth, Slope start, Slope end)
            {
                for (; depth <= limit; depth++)
                {
                    // 行首半格向上取整，行尾半格向下取整；擦过墙角的边界在反向
                    // 观察时具有相同归属。全程用有理数交叉相乘，避免浮点舍入破坏对称性。
                    int first = start.RoundTiesUp(depth);
                    int last = Math.Min(end.RoundTiesDown(depth), transpose ? xLimit : yLimit);
                    bool? previousWall = null;
                    for (int col = first; col <= last; col++)
                    {
                        GridPoint p = new(origin.X + sx * (transpose ? col : depth),
                            origin.Y + sy * (transpose ? depth : col));
                        bool wall = map.BlocksVision(p);
                        // 墙按菱形近边显露，透明格要求中心在透光区间内。墙面可见，
                        // 墙后的中心却不会越过阴影；圆形距离只裁剪输出。
                        if ((long)depth * depth + (long)col * col <= radiusSquared
                            && (wall || start.AtMost(col, depth) && end.AtLeast(col, depth)))
                            visible.Add(p);
                        var edge = new Slope(2L * col - 1, 2L * depth);
                        if (previousWall == false && wall) Cast(depth + 1, start, edge);
                        if (previousWall == true && !wall) start = edge;
                        previousWall = wall;
                    }
                    // 遇墙前的亮段已递归处理；行尾的亮段用循环推进下一行。
                    if (previousWall != false) return;
                }
            }
        }
        return visible;
    }

    private readonly record struct Slope(long Numerator, long Denominator)
    {
        public bool AtMost(int col, int depth) => Numerator * depth <= col * Denominator;
        public bool AtLeast(int col, int depth) => Numerator * depth >= col * Denominator;
        public int RoundTiesUp(int depth) => (int)((Numerator * depth + Denominator / 2) / Denominator);
        public int RoundTiesDown(int depth) => (int)((Numerator * depth + (Denominator - 1) / 2) / Denominator);
    }
}
