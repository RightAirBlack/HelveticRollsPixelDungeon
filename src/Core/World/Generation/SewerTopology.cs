using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Generation;

/// <summary>四个泵区分别布置局部排水渠或干式检修道。跨区连接分为泵房和小房间两层。</summary>
internal sealed class SewerTopology : IRegionalTopology
{
    private readonly record struct Sector(GridRect Pump, GridRect AlongX, GridRect AlongY);

    public void Build(RegionalFloor floor) => BuildNetwork(floor, false);

    internal static void BuildFallback(RegionalFloor floor) => BuildNetwork(floor, true);

    /// <summary>每个泵区至少保留 22 格，确保最宽的渠两侧仍能放下房间、门框和跨区转角。</summary>
    /// <param name="floor">本次生成的地图与随机流。</param>
    /// <param name="fixedPlan">保底时固定分区、房间和连接方式。</param>
    private static void BuildNetwork(RegionalFloor floor, bool fixedPlan)
    {
        var map = floor.Map;
        var rng = floor.Random;
        int Split(int length) => fixedPlan ? length / 2 :
            rng.NextInt(Math.Max(22, length / 2 - 3), Math.Min(length - 22, length / 2 + 3) + 1);
        int splitX = Split(map.Width), splitY = Split(map.Height);
        List<int> order = [0, 1, 2, 3];
        if (!fixedPlan) rng.Shuffle(order);
        int min = Math.Clamp(floor.Options.MinChannels, 1, 4);
        int max = Math.Clamp(floor.Options.MaxChannels, min, 4);
        int channels = fixedPlan ? 2 : rng.NextInt(min, max + 1);
        Sector[] sectors = new Sector[4];
        for (int i = 0; i < sectors.Length; i++)
        {
            bool right = (i & 1) != 0, bottom = i >= 2;
            sectors[i] = BuildSector(floor, right ? map.Width - splitX : splitX,
                bottom ? map.Height - splitY : splitY, right, bottom, order.IndexOf(i) < channels, fixedPlan);
        }

        // 四对小房间始终互通。泵房至少连成一棵树，剩余一边按种子闭环。
        bool closeRing = fixedPlan || (floor.Options.Loops is int loops ? loops > 0 : rng.Chance(0.65));
        int omit = closeRing ? -1 : rng.NextInt(4);
        for (int i = 0; i < 4; i++)
        {
            bool horizontal = i < 2;
            var a = sectors[horizontal ? i * 2 : i - 2];
            var b = sectors[horizontal ? i * 2 + 1 : i];
            Join(map, horizontal ? a.AlongX : a.AlongY, horizontal ? b.AlongX : b.AlongY,
                horizontal, horizontal ? splitX : splitY);
            if (i != omit) Join(map, a.Pump, b.Pump, horizontal, horizontal ? splitX : splitY);
        }
    }

    /// <summary>以地图外角为局部原点，内角放泵房，外角留单门特殊房。转置后复用横渠的门位规则。</summary>
    /// <param name="floor">目标布局。</param>
    /// <param name="width">分区宽度。</param>
    /// <param name="height">分区高度。</param>
    /// <param name="right">是否从右侧向内排房。</param>
    /// <param name="bottom">是否从下方向内排房。</param>
    /// <param name="wet">是否有主渠。</param>
    /// <param name="fixedPlan">是否采用固定保底几何。</param>
    /// <returns>需要跨区连接的三个普通房间。</returns>
    private static Sector BuildSector(RegionalFloor floor, int width, int height,
        bool right, bool bottom, bool wet, bool fixedPlan)
    {
        var map = floor.Map;
        var rng = floor.Random;
        bool vertical = fixedPlan ? right : rng.Chance(0.5);
        if (vertical) (width, height) = (height, width);
        int Pick(int low, int high) => fixedPlan ? low : rng.NextInt(low, high + 1);
        int lane = wet ? Math.Clamp(floor.Options.CorridorWidth ?? Pick(3, 5), 3, 5) : 1;
        int pumpWidth = Pick(8, Math.Min(11, width - 10));
        int pumpHeight = Pick(8, Math.Min(10, height - lane - 9));
        int x = width - 2 - pumpWidth, y = height - 2 - pumpHeight;
        int outerWidth = Pick(4, Math.Min(7, x - 4));
        int outerHeight = Pick(4, Math.Min(7, y - lane - 3));
        int smallWidth = Pick(4, 7), smallHeight = Pick(4, 7);
        GridRect special = new(Pick(1, x - outerWidth - 3), Pick(1, y - outerHeight - lane - 2),
            outerWidth, outerHeight);
        GridRect upper = new(width - 2 - smallWidth, special.Y, smallWidth, outerHeight);
        GridRect lower = new(special.X, height - 2 - smallHeight, outerWidth, smallHeight);
        GridRect pump = new(x, y, pumpWidth, pumpHeight);
        foreach (var room in new[] { special, upper, lower, pump }) floor.Fill(World(room));
        floor.AddRoom(World(pump), RoomRole.Hall);
        floor.AddRoom(World(upper), RoomRole.Service);
        floor.AddRoom(World(lower), RoomRole.Service);

        if (wet)
        {
            int bank = Pick((int)special.BottomExclusive + 1, y - lane - 1);
            for (int j = 0; j < lane; j++)
            for (int i = special.Center.X - 1; i <= upper.Center.X + 1; i++)
                map[At(i, bank + j)] = j == 0 || j == lane - 1 ? TerrainType.Floor : TerrainType.Water;

            ToBank(special, bank, 1);
            ToBank(upper, bank, 1);
            ToBank(lower, bank + lane - 1, -1);
            ToBank(pump, bank + lane - 1, -1);
            if (!fixedPlan && rng.Chance(0.5)) Across(lower, pump);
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
