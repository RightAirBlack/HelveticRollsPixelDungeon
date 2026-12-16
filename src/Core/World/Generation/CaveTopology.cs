using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>洞窟按外接矩形留出岩层，人工矿室单独占用南北两条边带。</summary>
internal sealed class CaveTopology : IRegionalTopology
{
    public void Build(RegionalFloor floor)
    {
        var map = floor.Map;
        var rng = floor.Random;
        int target = Math.Clamp(floor.Options.RoomCount ?? map.Width * map.Height / 210, 8, 28);
        if (map.LargeFloor && floor.Options.RoomCount.HasValue) target = (int)Math.Ceiling(target * 1.5);
        List<GridRect> caves = [];
        for (int attempt = 0; attempt < 600 && caves.Count < target; attempt++)
        {
            bool large = attempt < 160 && caves.Count < target / 3;
            int a = large ? rng.NextInt(4, 8) : rng.NextInt(2, 4);
            int b = Math.Clamp(a + rng.NextInt(-1, 2), large ? 4 : 2, large ? 7 : 3);
            int x = rng.NextInt(2, map.Width - 2 * a - 2);
            int y = rng.NextInt(floor.North + 1, map.Height - 2 * b - floor.South - 1);
            GridRect room = new(x, y, 2 * a + 1, 2 * b + 1);
            if (caves.Any(new GridRect(x - 3, y - 3, room.Width + 6, room.Height + 6).Intersects)) continue;
            caves.Add(room);
            floor.AddRoom(room, large ? RoomRole.LargeCave : RoomRole.SmallCave);
            CarveEllipse(floor, room);
        }
        if (caves.Count < 6 || !floor.Roles.ContainsValue(RoomRole.SmallCave)) return;
        Connect(floor, caves);
        if (floor.Scheduled) return;

        foreach (int side in new[] { -1, 1 })
        foreach (int quarter in new[] { 1, 3 })
        {
            int x = map.Width * quarter / 4 + rng.NextInt(-3, 4);
            int y = side < 0 ? 2 : map.Height - 7;
            GridRect mine = new(x - 2, y, 5, 5);
            GridPoint door = new(x, side < 0 ? 7 : y - 1);
            floor.Fill(mine);
            floor.AddRoom(mine, RoomRole.Mine, door);
            GridPoint start = new(x, door.Y - side);
            Tunnel(floor, start, caves.MinBy(r => r.Center.EuclideanDistanceSquared(start)).Center);
        }
    }

    /// <summary>只扰动椭圆边缘，再按四邻同步削尖填凹，保留中心十字。</summary>
    /// <param name="floor">本次布局。</param>
    /// <param name="room">椭圆外接框。</param>
    private static void CarveEllipse(RegionalFloor floor, GridRect room)
    {
        HashSet<GridPoint> rockFree = [];
        foreach (var p in room.Points())
        {
            var d = p - room.Center;
            double x = d.X / (room.Width * 0.5), y = d.Y / (room.Height * 0.5);
            if (x * x + y * y <= 0.90 + floor.Random.NextFloat() * 0.20) rockFree.Add(p);
        }
        foreach (var p in room.Points())
        {
            int neighbors = p.Neighbors4().Count(rockFree.Contains);
            if (neighbors >= 3 || neighbors >= 2 && rockFree.Contains(p) || p.ChebyshevDistance(room.Center) <= 1)
                floor.Map[p] = TerrainType.Floor;
        }
    }

    /// <summary>按中心距离执行 Kruskal，保留最短的非树边形成近邻环路。</summary>
    /// <param name="floor">本次布局。</param>
    /// <param name="caves">按生成顺序排列的洞窟。</param>
    private static void Connect(RegionalFloor floor, List<GridRect> caves)
    {
        var groups = Enumerable.Range(0, caves.Count).ToArray();
        var edges = from i in groups.ToArray()
                    from j in Enumerable.Range(0, i)
                    orderby caves[i].Center.EuclideanDistanceSquared(caves[j].Center)
                    select (i, j);
        List<(int, int)> extra = [];
        foreach (var (i, j) in edges)
        {
            if (groups[i] == groups[j]) { extra.Add((i, j)); continue; }
            int old = groups[j];
            for (int k = 0; k < groups.Length; k++)
                if (groups[k] == old) groups[k] = groups[i];
            Tunnel(floor, caves[i].Center, caves[j].Center);
        }
        foreach (var (i, j) in extra.Take(Math.Clamp(floor.Options.Loops ?? 2, 0, 5)))
            Tunnel(floor, caves[i].Center, caves[j].Center);
    }

    /// <summary>每次向目标推进一至四格，按剩余轴距抽取转向，确保矿道不会越过人工房门线。</summary>
    /// <param name="floor">本次布局。</param>
    /// <param name="p">起点。</param>
    /// <param name="end">终点。</param>
    private static void Tunnel(RegionalFloor floor, GridPoint p, GridPoint end)
    {
        int width = Math.Clamp(floor.Options.CorridorWidth ?? (floor.Random.Chance(0.25) ? 2 : 1), 1, 2);
        floor.Map[p] = TerrainType.Floor;
        while (p != end)
        {
            var d = end - p;
            bool horizontal = floor.Random.NextInt(Math.Abs(d.X) + Math.Abs(d.Y)) < Math.Abs(d.X);
            int length = Math.Min(floor.Random.NextInt(1, 5), Math.Abs(horizontal ? d.X : d.Y));
            for (int step = 0; step < length; step++)
            {
                p += horizontal ? new GridPoint(Math.Sign(d.X), 0) : new GridPoint(0, Math.Sign(d.Y));
                floor.Map[p] = TerrainType.Floor;
                if (width == 2 && p.Y > floor.North + 1 && p.Y < floor.Map.Height - floor.South - 2)
                    floor.Map[p + (horizontal ? new GridPoint(0, 1) : new GridPoint(1, 0))] = TerrainType.Floor;
            }
        }
    }
}
