using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

public sealed class GridRoomsLayoutStrategy : ILayoutStrategy
{
    public void GenerateLayout(LevelGenerationContext context)
    {
        var (map, region, random) = (context.Map, context.Region, context.Random);
        var (columns, rows) = PlaceRooms(map, region, random);
        ConnectRooms(map, columns, rows, random);
    }

    private static int Boundary(int cell, int extent, int divisions) =>
        1 + (int)((long)cell * (extent - 2) / divisions);

    private static (int Columns, int Rows) PlaceRooms(LevelMap map, RegionDefinition region, IRandomSource random)
    {
        // 每个分区至少容纳 3×3 房间及四周各两格的门/走廊缓冲；地图最外圈另留墙。
        int maxCols = (map.Width - 2) / 7, maxRows = (map.Height - 2) / 7;
        int capacity = maxCols * maxRows;
        int min = LevelFeatures.Integer(region, "min_rooms", Math.Min(6, capacity));
        int max = Math.Min(capacity, LevelFeatures.Integer(region, "max_rooms", 10));
        if (min < 2 || min > max) throw new InvalidDataException($"{region.Id}: 地图尺寸无法容纳配置的房间数。");
        int count = random.NextInt(min, max + 1);
        int columns = 0, rows = 0;
        double best = double.PositiveInfinity;
        for (int c = 1; c <= Math.Min(count, maxCols); c++)
        {
            int r = (count + c - 1) / c;
            if (r > maxRows) continue;
            double aspect = (double)(map.Width - 2) / c / ((double)(map.Height - 2) / r);
            double score = Math.Abs(Math.Log(aspect)) + (double)(r * c - count) / count;
            if (score < best) (columns, rows, best) = (c, r, score);
        }

        for (int i = 0; i < count; i++)
        {
            int col = i % columns, row = i / columns;
            int left = Boundary(col, map.Width, columns), right = Boundary(col + 1, map.Width, columns);
            int top = Boundary(row, map.Height, rows), bottom = Boundary(row + 1, map.Height, rows);
            int w = random.NextInt(3, right - left - 3);
            int h = random.NextInt(3, bottom - top - 3);
            GridRect room = new(random.NextInt(left + 2, right - w - 1), random.NextInt(top + 2, bottom - h - 1), w, h);
            map.Rooms.Add(room);
            foreach (var p in room.Points()) map[p] = TerrainType.Floor;
        }
        return (columns, rows);
    }

    private static void ConnectRooms(LevelMap map, int columns, int rows, IRandomSource random)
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
            if (i / columns == j / columns)
            {
                int seam = Boundary(j % columns, map.Width, columns) - 1;
                Corridor(new((int)a.RightExclusive, a.Center.Y), new(seam, a.Center.Y),
                    new(seam, b.Center.Y), new(b.X - 1, b.Center.Y));
            }
            else
            {
                int seam = Boundary(j / columns, map.Height, rows) - 1;
                Corridor(new(a.Center.X, (int)a.BottomExclusive), new(a.Center.X, seam),
                    new(b.Center.X, seam), new(b.Center.X, b.Y - 1));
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
}
