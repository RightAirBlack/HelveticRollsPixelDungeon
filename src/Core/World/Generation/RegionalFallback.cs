using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Generation;

/// <summary>监狱和洞穴布局重试耗尽时使用的固定保底图。</summary>
internal static class RegionalFallback
{
    private readonly record struct Sector(GridRect Pump, GridRect AlongX, GridRect AlongY);

    internal static void BuildFallback(RegionalFloor floor)
    {
        var map = floor.Map;
        int splitX = map.Width / 2, splitY = map.Height / 2;
        Sector[] sectors = new Sector[4];
        for (int i = 0; i < sectors.Length; i++)
        {
            bool right = (i & 1) != 0, bottom = i >= 2;
            sectors[i] = BuildSector(floor, right ? map.Width - splitX : splitX,
                bottom ? map.Height - splitY : splitY, right, bottom, i < 2);
        }

        for (int i = 0; i < 4; i++)
        {
            bool horizontal = i < 2;
            var a = sectors[horizontal ? i * 2 : i - 2];
            var b = sectors[horizontal ? i * 2 + 1 : i];
            Join(map, horizontal ? a.AlongX : a.AlongY, horizontal ? b.AlongX : b.AlongY,
                horizontal, horizontal ? splitX : splitY);
            Join(map, a.Pump, b.Pump, horizontal, horizontal ? splitX : splitY);
        }
    }

    /// <summary>以地图外角为局部原点，内角放泵房，外角留单门特殊房。转置后复用横渠的门位规则。</summary>
    /// <param name="floor">目标布局。</param>
    /// <param name="width">分区宽度。</param>
    /// <param name="height">分区高度。</param>
    /// <param name="right">是否从右侧向内排房。</param>
    /// <param name="bottom">是否从下方向内排房。</param>
    /// <param name="wet">是否有主渠。</param>
    /// <returns>需要跨区连接的三个普通房间。</returns>
    private static Sector BuildSector(RegionalFloor floor, int width, int height,
        bool right, bool bottom, bool wet)
    {
        var map = floor.Map;
        bool vertical = right;
        if (vertical) (width, height) = (height, width);
        int lane = wet ? Math.Clamp(floor.Options.CorridorWidth ?? 3, 3, 5) : 1;
        int x = width - 10, y = height - 10;
        const int smallWidth = 4, smallHeight = 4, outerWidth = 4, outerHeight = 4;
        GridRect special = new(1, 1, outerWidth, outerHeight);
        GridRect upper = new(width - 2 - smallWidth, special.Y, smallWidth, outerHeight);
        GridRect lower = new(special.X, height - 2 - smallHeight, outerWidth, smallHeight);
        GridRect pump = new(x, y, 8, 8);
        foreach (var room in new[] { special, upper, lower, pump }) floor.Fill(World(room));
        floor.AddRoom(World(pump), RoomRole.Hall);
        floor.AddRoom(World(upper), RoomRole.Service);
        floor.AddRoom(World(lower), RoomRole.Service);

        if (wet)
        {
            int bank = (int)special.BottomExclusive + 1;
            for (int j = 0; j < lane; j++)
            for (int i = special.Center.X - 1; i <= upper.Center.X + 1; i++)
                map[At(i, bank + j)] = j == 0 || j == lane - 1 ? TerrainType.Floor : TerrainType.Water;

            ToBank(special, bank, 1);
            ToBank(upper, bank, 1);
            ToBank(lower, bank + lane - 1, -1);
            ToBank(pump, bank + lane - 1, -1);
        }
        else
        {
            // 干区直接穿门进入下一间房，不需要折返到主渠。
            Across(special, upper);
            Across(lower, pump);
            int col = upper.Center.X;
            for (int j = (int)upper.BottomExclusive; j < pump.Y; j++)
                map[At(col, j)] = j == upper.BottomExclusive || j == pump.Y - 1
                    ? TerrainType.ClosedDoor : TerrainType.Floor;
        }
        return new(World(pump), World(vertical ? lower : upper), World(vertical ? upper : lower));

        GridPoint At(int u, int v)
        {
            if (vertical) (u, v) = (v, u);
            return new(right ? map.Width - 1 - u : u, bottom ? map.Height - 1 - v : v);
        }

        GridRect World(GridRect r)
        {
            var a = At(r.X, r.Y);
            var b = At((int)r.RightExclusive - 1, (int)r.BottomExclusive - 1);
            return new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X) + 1, Math.Abs(a.Y - b.Y) + 1);
        }

        void Door(GridRect room, GridPoint p)
        {
            if (room == special) floor.AddRoom(World(room), RoomRole.Service, p);
            else map[p] = TerrainType.ClosedDoor;
        }

        void ToBank(GridRect room, int bank, int sign)
        {
            int door = sign > 0 ? (int)room.BottomExclusive : room.Y - 1;
            Door(room, At(room.Center.X, door));
            for (int j = door + sign; sign > 0 ? j < bank : j > bank; j += sign)
                map[At(room.Center.X, j)] = TerrainType.Floor;
        }

        void Across(GridRect left, GridRect other)
        {
            int row = left.Center.Y;
            Door(left, At((int)left.RightExclusive, row));
            Door(other, At(other.X - 1, row));
            for (int i = (int)left.RightExclusive + 1; i < other.X - 1; i++)
                map[At(i, row)] = TerrainType.Floor;
        }
    }

    /// <summary>两端各留一格门框，在分区边界错位转弯，避免把两间房直接挖成一间。</summary>
    /// <param name="map">目标地图。</param>
    /// <param name="a">左侧或上侧房间。</param>
    /// <param name="b">右侧或下侧房间。</param>
    /// <param name="horizontal">是否横向穿过分区边界。</param>
    /// <param name="split">分区分界线。</param>
    private static void Join(LevelMap map, GridRect a, GridRect b, bool horizontal, int split)
    {
        GridPoint At(int u, int v) => horizontal ? new(u, v) : new(v, u);
        int start = horizontal ? a.Center.Y : a.Center.X;
        int end = horizontal ? b.Center.Y : b.Center.X;
        int from = (int)(horizontal ? a.RightExclusive : a.BottomExclusive);
        int to = (horizontal ? b.X : b.Y) - 1;
        map[At(from, start)] = map[At(to, end)] = TerrainType.ClosedDoor;
        for (int i = from + 1; i < to; i++)
            map[At(i, i < split ? start : end)] = TerrainType.Floor;
        for (int j = Math.Min(start, end); j <= Math.Max(start, end); j++)
            map[At(split, j)] = TerrainType.Floor;
    }
}
