using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

internal enum RoomLayout { Grid, Vanilla, Sewer, Prison, Cave, Hall }

public sealed class GridRoomsLayoutStrategy : ILayoutStrategy
{
    private readonly RoomLayout _layout;
    internal RoomLayout Kind => _layout;

    public GridRoomsLayoutStrategy() : this(RoomLayout.Grid) { }
    internal GridRoomsLayoutStrategy(RoomLayout layout) => _layout = layout;

    public void GenerateLayout(LevelGenerationContext context)
    {
        var (map, region, random) = (context.Map, context.Region, context.Random);
        var (columns, rows) = PlaceRooms(map, region, random);
        ConnectRooms(map, columns, rows, random);
        if (_layout == RoomLayout.Grid) return;

        if (_layout == RoomLayout.Sewer)
        {
            context.DefaultWaterDensity = 0.36;
            int AlongDrain(GridRect room) => map.Width >= map.Height ? room.Center.X : room.Center.Y;
            var ordered = map.Rooms.OrderBy(AlongDrain).ToList();
            context.EntranceRoom = ordered[0];
            context.ExitRoom = ordered[^1];
            return;
        }
        LevelFeatures.CarveFissures(context);
    }

    private static int Boundary(int cell, int extent, int divisions) =>
        1 + (int)((long)cell * (extent - 2) / divisions);

    private (int Columns, int Rows) PlaceRooms(LevelMap map, RegionDef region, IRandomSource random)
    {
        // 每个分区至少容纳 3×3 房间及四周各两格的门/走廊缓冲；地图最外圈另留墙。
        int maxCols = (map.Width - 2) / 7, maxRows = (map.Height - 2) / 7;
        int capacity = maxCols * maxRows;
        int min = LevelFeatures.Integer(region, RegionKeys.MinRooms, Math.Min(_layout == RoomLayout.Hall ? 4 : 6, capacity));
        int max = Math.Min(capacity, LevelFeatures.Integer(region, RegionKeys.MaxRooms, _layout == RoomLayout.Hall ? 6 : 10));
        if (min < 2 || min > max) throw new InvalidDataException($"{region.Id}: Map dimensions cannot accommodate the configured room count.");
        int count = random.NextInt(min, max + 1);
        int columns = 0, rows = 0;
        bool horizontal = map.Width >= map.Height;
        double targetAspect = _layout == RoomLayout.Sewer ? (horizontal ? 2.0 : 0.5) : 1.0;
        double best = double.PositiveInfinity;
        for (int c = 1; c <= Math.Min(count, maxCols); c++)
        {
            int r = (count + c - 1) / c;
            if (r > maxRows) continue;
            double aspect = (double)(map.Width - 2) / c / ((double)(map.Height - 2) / r);
            double score = Math.Abs(Math.Log(aspect / targetAspect)) + (double)(r * c - count) / count;
            if (score < best) (columns, rows, best) = (c, r, score);
        }

        var largeRooms = new HashSet<int>();
        if (_layout is RoomLayout.Sewer or RoomLayout.Prison or RoomLayout.Cave)
        {
            int largeCount = LevelFeatures.Integer(region, RegionKeys.LargeRoomCount, Math.Max(1, count / 3));
            if (largeCount < 0) throw new InvalidDataException($"{region.Id}: large_room_count must be nonnegative.");
            var indices = Enumerable.Range(0, count).ToList();
            random.Shuffle(indices);
            largeRooms.UnionWith(indices.Take(largeCount));
        }
        for (int i = 0; i < count; i++)
        {
            int col = i % columns, row = i / columns;
            int left = Boundary(col, map.Width, columns), right = Boundary(col + 1, map.Width, columns);
            int top = Boundary(row, map.Height, rows), bottom = Boundary(row + 1, map.Height, rows);
            bool large = largeRooms.Contains(i) || _layout == RoomLayout.Hall;
            int w = Dimension(right - left - 4, large, horizontal);
            int h = Dimension(bottom - top - 4, large, !horizontal);
            GridRect room = new(random.NextInt(left + 2, right - w - 1), random.NextInt(top + 2, bottom - h - 1), w, h);
            map.Rooms.Add(room);
            foreach (var p in room.Points())
            {
                if (_layout == RoomLayout.Cave)
                {
                    double dx = (double)(p.X - room.Center.X) / (w / 2);
                    double dy = (double)(p.Y - room.Center.Y) / (h / 2);
                    if (dx * dx + dy * dy > 1) continue;
                }
                map[p] = TerrainType.Floor;
            }
        }
        return (columns, rows);

        int Dimension(int limit, bool large, bool longAxis)
        {
            if (large)
                return random.NextInt(Math.Max(3, limit - 1), limit + 1);
            if (_layout == RoomLayout.Sewer) return longAxis ? Math.Min(6, limit) : 3;
            if (_layout is RoomLayout.Prison or RoomLayout.Cave) limit = Math.Min(limit, 5);
            return random.NextInt(3, limit + 1);
        }
    }

    private void ConnectRooms(LevelMap map, int columns, int rows, IRandomSource random)
    {
        int count = map.Rooms.Count;
        List<(int A, int B)> edges = [];
        for (int i = 0; i < count; i++)
        {
            if (i % columns > 0) edges.Add((i - 1, i));
            if (i >= columns) edges.Add((i - columns, i));
        }
        random.Shuffle(edges);
        var parent = Enumerable.Range(0, count).ToArray();
        int Root(int i)
        {
            while (parent[i] != i) i = parent[i] = parent[parent[i]];
            return i;
        }
        List<(int A, int B)> loops = [];
        foreach (var edge in edges.OrderBy(e => map.Rooms[e.A].Center.ManhattanDistance(map.Rooms[e.B].Center)))
        {
            int a = Root(edge.A), b = Root(edge.B);
            if (a == b) loops.Add(edge);
            else
            {
                parent[a] = b;
                Connect(edge.A, edge.B);
            }
        }
        random.Shuffle(loops);
        foreach (var edge in loops.Take(Math.Max(1, count / 4))) Connect(edge.A, edge.B);
        if (loops.Count == 0)
        {
            var a = map.Rooms[0];
            var b = map.Rooms[columns == 1 ? count - 1 : columns - 1];
            if (columns == 1)
                Corridor(new(a.X - 1, a.Center.Y), new(1, a.Center.Y), new(1, b.Center.Y), new(b.X - 1, b.Center.Y));
            else
                Corridor(new(a.Center.X, a.Y - 1), new(a.Center.X, 1), new(b.Center.X, 1), new(b.Center.X, b.Y - 1));
        }

        void Connect(int i, int j)
        {
            var a = map.Rooms[i];
            var b = map.Rooms[j];
            bool across = i / columns == j / columns;
            GridPoint start = across ? new((int)a.RightExclusive, a.Center.Y) : new(a.Center.X, (int)a.BottomExclusive);
            GridPoint end = across ? new(b.X - 1, b.Center.Y) : new(b.Center.X, b.Y - 1);
            if (_layout == RoomLayout.Cave)
            {
                CarveCaveTunnel(map, random, start, end, across ? new(1, 0) : new(0, 1));
            }
            else if (across)
            {
                int seam = Boundary(j % columns, map.Width, columns) - 1;
                Corridor(start, new(seam, start.Y), new(seam, end.Y), end);
            }
            else
            {
                int seam = Boundary(j / columns, map.Height, rows) - 1;
                Corridor(start, new(start.X, seam), new(end.X, seam), end);
            }
        }

        void Corridor(GridPoint start, GridPoint bend1, GridPoint bend2, GridPoint finish)
        {
            GridPoint p = start;
            foreach (var end in new[] { bend1, bend2, finish })
            {
                GridPoint step = new(Math.Sign(end.X - p.X), Math.Sign(end.Y - p.Y));
                while (p != end) { map[p] = TerrainType.Floor; p += step; }
            }
            map[start] = map[finish] = TerrainType.ClosedDoor;
        }
    }

    private static void CarveCaveTunnel(LevelMap map, IRandomSource random, GridPoint start, GridPoint end, GridPoint outward)
    {
        // Keep a straight approach on each side of the winding passage for the doors.
        var p = start + outward;
        var goal = end - outward;
        while (true)
        {
            if (map[p] == TerrainType.Wall) map[p] = TerrainType.Floor;
            if (p == goal) break;
            bool stepX = p.Y == goal.Y || (p.X != goal.X && random.Chance(0.5));
            p += stepX ? new GridPoint(Math.Sign(goal.X - p.X), 0) : new GridPoint(0, Math.Sign(goal.Y - p.Y));
        }
        map[start] = map[end] = TerrainType.ClosedDoor;
    }
}
