using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>
/// 参照原版 SPD LoopBuilder：沿椭圆环顺序排布互不重叠的房间并首尾闭环，
/// 若地图宽敞则追加中心支路或弦连接，再经正交走廊与带标准门框的门相连。
/// </summary>
public sealed class LoopRoomsLayoutStrategy : ILayoutStrategy
{
    public void GenerateLayout(LevelGenerationContext context)
    {
        var (map, region, random) = (context.Map, context.Region, context.Random);
        if (map.Width < 18 || map.Height < 18)
        {
            new GridRoomsLayoutStrategy().GenerateLayout(context);
            return;
        }

        int minRooms = LevelFeatures.Integer(region, RegionKeys.MinRooms, 6);
        int maxRooms = LevelFeatures.Integer(region, RegionKeys.MaxRooms, 9);
        int targetCount = Math.Max(4, random.NextInt(minRooms, maxRooms + 1));

        // 沿地图内框顺时针放置 3×N 分区的环向房间：至少 4 个房间围成环，多余房间沿长边加密；
        // 每个房间至少留 1 格墙框，相邻房间在分区接缝处留足走廊缓冲以防门框破损。
        var loopRooms = PlaceRingRooms(map, targetCount, random);
        if (loopRooms.Count < 4)
        {
            map.Rooms.Clear();
            foreach (var p in new GridRect(0, 0, map.Width, map.Height).Points())
                map[p] = TerrainType.Wall;
            new GridRoomsLayoutStrategy().GenerateLayout(context);
            return;
        }

        // 先依次连接成主环，确保即使去掉任意一条边依然全图连通
        var pendingDoors = new List<GridPoint>();
        for (int i = 0; i < loopRooms.Count; i++)
        {
            int next = (i + 1) % loopRooms.Count;
            ConnectPairCleanly(map, loopRooms[i], loopRooms[next], random, pendingDoors);
        }

        // 若环较大（>= 6 间）则补一条跨环弦路（优先挑中间空间宽裕的对角房），丰富环形路径选择
        if (loopRooms.Count >= 6)
        {
            int half = loopRooms.Count / 2;
            ConnectPairCleanly(map, loopRooms[0], loopRooms[half], random, pendingDoors, allowBridgeThroughFloor: true);
        }

        // 所有走廊开凿完毕后统一放门并检查门框完整性
        foreach (var door in pendingDoors)
            PlaceDoorIfValid(map, door);
    }

    private static List<GridRect> PlaceRingRooms(LevelMap map, int targetCount, IRandomSource random)
    {
        // 在四边分配互不重叠的环向单元格：先留最外圈 1 格墙 + 走廊槽
        int innerW = map.Width - 2;
        int innerH = map.Height - 2;
        // 环带采用固定外围槽位（左/上/右/下各分段），每段宽/高至少 6 格以便放 >= 3x3 房间并留两边门距
        int maxSlotsX = Math.Max(2, innerW / 8);
        int maxSlotsY = Math.Max(2, innerH / 8);

        var slots = new List<GridRect>();
        // 顺时针构建环状分区：上边（左->右），右边（上->下），下边（右->左），左边（下->上）
        int bandW = Math.Max(6, Math.Min(11, innerW / 3));
        int bandH = Math.Max(6, Math.Min(11, innerH / 3));

        int topCols = Math.Max(2, (innerW - bandW) / 7);
        int sideRows = Math.Max(1, (innerH - 2 * bandH) / 7);

        // 上排（含左上至右上前）
        for (int c = 0; c < topCols; c++)
        {
            int x0 = 1 + c * (innerW / topCols);
            int x1 = c == topCols - 1 ? map.Width - 1 : 1 + (c + 1) * (innerW / topCols);
            slots.Add(new GridRect(x0, 1, x1 - x0, bandH));
        }
        // 右侧中间段
        for (int r = 0; r < sideRows; r++)
        {
            int midH = innerH - 2 * bandH;
            int y0 = 1 + bandH + r * (midH / sideRows);
            int y1 = r == sideRows - 1 ? 1 + bandH + midH : 1 + bandH + (r + 1) * (midH / sideRows);
            if (y1 - y0 >= 6)
                slots.Add(new GridRect(map.Width - 1 - bandW, y0, bandW, y1 - y0));
        }
        // 下排（右->左）
        for (int c = topCols - 1; c >= 0; c--)
        {
            int x0 = 1 + c * (innerW / topCols);
            int x1 = c == topCols - 1 ? map.Width - 1 : 1 + (c + 1) * (innerW / topCols);
            slots.Add(new GridRect(x0, map.Height - 1 - bandH, x1 - x0, bandH));
        }
        // 左侧中间段（下->上）
        for (int r = sideRows - 1; r >= 0; r--)
        {
            int midH = innerH - 2 * bandH;
            int y0 = 1 + bandH + r * (midH / sideRows);
            int y1 = r == sideRows - 1 ? 1 + bandH + midH : 1 + bandH + (r + 1) * (midH / sideRows);
            if (y1 - y0 >= 6)
                slots.Add(new GridRect(1, y0, bandW, y1 - y0));
        }

        // 若目标房间数低于槽位数，按步长抽样保留环顺次不变
        if (slots.Count > targetCount && targetCount >= 4)
        {
            var sampled = new List<GridRect>(targetCount);
            for (int i = 0; i < targetCount; i++)
                sampled.Add(slots[i * slots.Count / targetCount]);
            slots = sampled;
        }

        var placed = new List<GridRect>(slots.Count);
        foreach (var slot in slots)
        {
            if (slot.Width < 5 || slot.Height < 5) continue;
            int maxW = Math.Min(slot.Width - 2, 7);
            int maxH = Math.Min(slot.Height - 2, 7);
            if (maxW < 3 || maxH < 3) continue;
            int w = random.NextInt(3, maxW + 1);
            int h = random.NextInt(3, maxH + 1);
            int rx = slot.X + 1 + random.NextInt(0, slot.Width - 2 - w + 1);
            int ry = slot.Y + 1 + random.NextInt(0, slot.Height - 2 - h + 1);
            var room = new GridRect(rx, ry, w, h);

            // 确保任意两间房之间至少留 1 格墙体缓冲，不合并成怪形大块
            var buffered = new GridRect(room.X - 1, room.Y - 1, room.Width + 2, room.Height + 2);
            if (placed.Any(r => r.Intersects(buffered))) continue;

            placed.Add(room);
            map.Rooms.Add(room);
            foreach (var p in room.Points())
                map[p] = TerrainType.Floor;
        }

        return placed;
    }

    private static void ConnectPairCleanly(LevelMap map, GridRect a, GridRect b, IRandomSource random,
        List<GridPoint> pendingDoors, bool allowBridgeThroughFloor = false)
    {
        var start = PickDoorSide(a, b, random, out var dirA);
        var finish = PickDoorSide(b, a, random, out var dirB);

        var p1 = start + dirA;
        var p2 = finish + dirB;
        if (!map.Contains(p1) || !map.Contains(p2)) return;

        // 使用四向 BFS 在非房间内部寻一条最短走廊（若 allowBridgeThroughFloor 为 true 则允许穿过已有走廊）
        var route = FindCorridorRoute(map, p1, p2, allowBridgeThroughFloor);
        if (route == null) return;

        foreach (var p in route)
        {
            if (map[p] == TerrainType.Wall)
                map[p] = TerrainType.Floor;
        }
        map[start] = TerrainType.Floor;
        map[finish] = TerrainType.Floor;
        pendingDoors.Add(start);
        pendingDoors.Add(finish);
    }

    private static GridPoint PickDoorSide(GridRect from, GridRect toward, IRandomSource random, out GridPoint outward)
    {
        int dx = toward.Center.X - from.Center.X;
        int dy = toward.Center.Y - from.Center.Y;
        if (Math.Abs(dx) >= Math.Abs(dy))
        {
            if (dx >= 0)
            {
                outward = new(1, 0);
                int y = from.Y + random.NextInt(from.Height);
                return new((int)from.RightExclusive, y);
            }
            outward = new(-1, 0);
            return new(from.X - 1, from.Y + random.NextInt(from.Height));
        }

        if (dy >= 0)
        {
            outward = new(0, 1);
            return new(from.X + random.NextInt(from.Width), (int)from.BottomExclusive);
        }
        outward = new(0, -1);
        return new(from.X + random.NextInt(from.Width), from.Y - 1);
    }

    private static List<GridPoint>? FindCorridorRoute(LevelMap map, GridPoint start, GridPoint goal, bool allowCrossFloor)
    {
        var insideRooms = new HashSet<GridPoint>();
        foreach (var r in map.Rooms)
            foreach (var pt in r.Points())
                insideRooms.Add(pt);

        bool PassableCorridor(GridPoint p) =>
            p.X > 0 && p.X < map.Width - 1 && p.Y > 0 && p.Y < map.Height - 1
            && !insideRooms.Contains(p)
            && !map[p].IsDoor()
            && (allowCrossFloor || map[p] == TerrainType.Wall);

        if (!PassableCorridor(start) || !PassableCorridor(goal)) return null;

        var parent = new Dictionary<GridPoint, GridPoint>();
        var queue = new Queue<GridPoint>();
        queue.Enqueue(start);
        parent[start] = start;

        while (queue.TryDequeue(out var cur))
        {
            if (cur == goal)
            {
                var path = new List<GridPoint>();
                var step = goal;
                while (step != start)
                {
                    path.Add(step);
                    step = parent[step];
                }
                path.Add(start);
                return path;
            }

            foreach (var n in cur.Neighbors4())
            {
                if (!parent.ContainsKey(n) && PassableCorridor(n))
                {
                    parent[n] = cur;
                    queue.Enqueue(n);
                }
            }
        }
        return null;
    }

    private static void PlaceDoorIfValid(LevelMap map, GridPoint door)
    {
        if (!map.Contains(door) || door.X <= 0 || door.X >= map.Width - 1 || door.Y <= 0 || door.Y >= map.Height - 1)
            return;

        bool horizOpen = map[new(door.X - 1, door.Y)].IsPassable() && map[new(door.X + 1, door.Y)].IsPassable()
            && map[new(door.X, door.Y - 1)] == TerrainType.Wall && map[new(door.X, door.Y + 1)] == TerrainType.Wall;
        bool vertOpen = map[new(door.X, door.Y - 1)].IsPassable() && map[new(door.X, door.Y + 1)].IsPassable()
            && map[new(door.X - 1, door.Y)] == TerrainType.Wall && map[new(door.X + 1, door.Y)] == TerrainType.Wall;

        map[door] = (horizOpen || vertOpen) ? TerrainType.ClosedDoor : TerrainType.Floor;
    }
}
