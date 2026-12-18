using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

internal enum RoomRole { Service, Cell, Hall, LargeCave, SmallCave, Mine, Shop, Secret, Treasure, Trap }

internal interface IRegionalTopology
{
    void Build(RegionalFloor floor);
}

/// <summary>一次尝试独占地图、房间语义和随机流，失败时整张丢弃，避免残留设施与陷阱索引。</summary>
internal sealed class RegionalFloor(LevelMap map, RegionDef region, IRandomSource random,
    IDefRegistry<FacilityDef>? facilities, RoomSchedule? schedule, RoomCatalog catalog)
{
    internal LevelMap Map => map;
    internal IRandomSource Random => random;
    internal RegionGenerationDef Options { get; } = region.Generation ?? new();
    internal Dictionary<GridRect, RoomRole> Roles { get; } = [];
    private readonly Dictionary<GridRect, GridPoint> _doors = [];
    private readonly HashSet<GridPoint> _protected = [];
    internal bool Scheduled => schedule != null;
    internal int North => Margin(schedule, 0);
    internal int South => Margin(schedule, 1);

    /// <summary>按南北两侧分别预留外墙、房间与入口，普通区始终保留完整的通路宽度。</summary>
    private static int Margin(RoomSchedule? plan, int side) =>
        Math.Max(7, plan?.Specials.Where((_, i) => i % 2 == side).Select(d => d.Size).DefaultIfEmpty().Max() ?? 0) + 2;

    /// <summary>下水道使用渠网生成器。其他区域派生独立子种子，最后一次用固定布局保底。</summary>
    /// <param name="kind">已解析的区域布局。</param>
    /// <param name="region">区域数据。</param>
    /// <param name="depth">绝对层深。</param>
    /// <param name="seed">可供回放的原始种子。</param>
    /// <param name="stream">已混入层深的随机流。</param>
    /// <param name="definitions">可选设施注册表。</param>
    /// <returns>通过连通性与楼梯校验的地图。</returns>
    internal static LevelMap Generate(RoomLayout kind, RegionDef region, int depth, long seed,
        IRandomSource stream, IDefRegistry<FacilityDef>? definitions, RoomCatalog catalog, IDefRegistry<TrapDef>? traps = null)
    {
        if (kind == RoomLayout.Sewer) return CanalLayout.Generate(region, depth, seed, stream, definitions, catalog, traps);
        bool isScheduledFloor = depth < region.MaxDepth && depth - region.MinDepth < 4
            && (region.BossDepth == null || depth != region.BossDepth);
        if (kind == RoomLayout.Prison && isScheduledFloor)
            return PrisonLayout.Generate(region, depth, seed, stream, definitions, catalog, traps);
        var options = region.Generation ?? new();
        (int size, IRegionalTopology builder) = kind switch
        {
            RoomLayout.Prison => (50, (IRegionalTopology)new PrisonTopology()),
            _ => (52, new CaveTopology())
        };
        int growth = (int)Math.Min(10, ((long)depth - region.MinDepth) * Math.Clamp(options.Growth, 0, 4));
        int width = Math.Clamp(options.BaseWidth ?? size, size, 96) + growth;
        int height = Math.Clamp(options.BaseHeight ?? size, size, 96) + growth;
        var plan = isScheduledFloor ? RoomSchedule.ForFloor(catalog, region, seed, depth) : null;
        if (plan != null)
        {
            height += Margin(plan, 0) + Margin(plan, 1) - 18;
        }
        if (plan?.Large == true)
        {
            width = (int)Math.Ceiling(width * Math.Sqrt(1.5));
            height = (int)Math.Ceiling(height * Math.Sqrt(1.5));
        }
        if (plan != null)
        {
            int SideWidth(int side) => plan.Specials.Where((_, i) => i % 2 == side).Sum(d => d.Size + 4) + 2;
            width = Math.Max(width, Math.Max(SideWidth(0), SideWidth(1)));
        }
        const int attempts = 6;
        for (int attempt = 0; attempt <= attempts; attempt++)
        {
            var rng = new SeededRandom(((long)stream.NextInt(1 << 30) << 30) | (uint)stream.NextInt(1 << 30));
            bool fallback = attempt == attempts;
            // 若 Mod 禁用了开门交互，保底层改用可直接开启的地形门。
            var defs = fallback && definitions != null && definitions.TryGet(BaseFacilityIds.Door, out var door)
                && !door.IsInteractable ? null : definitions;
            var candidate = new LevelMap(width, height, region.Id, depth, seed, defs, traps)
                { Feeling = plan?.Feeling ?? LevelFeeling.None };
            var floor = new RegionalFloor(candidate, region, rng, defs, plan, catalog);
            if (fallback && plan != null) floor.BuildCentralLoop();
            else if (fallback) RegionalFallback.BuildFallback(floor);
            else builder.Build(floor);
            if (floor.Finish(fallback)) return candidate;
        }
        throw new InvalidOperationException($"{region.Id}: Invalid fixed floor geometry.");
    }

    internal void Fill(GridRect rect, TerrainType tile = TerrainType.Floor)
    {
        foreach (var p in rect.Points()) map[p] = tile;
    }

    /// <summary>仅单入口房间登记门位，保护其外墙和门框免受补路影响。</summary>
    /// <param name="room">净空范围。</param>
    /// <param name="role">房间用途。</param>
    /// <param name="door">外墙上的门位。</param>
    internal void AddRoom(GridRect room, RoomRole role, GridPoint? door = null)
    {
        map.Rooms.Add(room);
        Roles.Add(room, role);
        if (door is not {} p) return;
        _doors.Add(room, p);
        map[p] = TerrainType.ClosedDoor;
        _protected.UnionWith(new GridRect(room.X - 1, room.Y - 1, room.Width + 2, room.Height + 2).BoundaryPoints());
    }

    /// <summary>先修复普通通路再分配独立房间。只有隐秘层可在明路校验后将沿途的门隐藏。</summary>
    /// <param name="fallback">保底时跳过可能阻路的可选装饰。</param>
    /// <returns>能否安全交付本次布局。</returns>
    private bool Finish(bool fallback)
    {
        if (map.Rooms.Count < 6 || !Repair()) return false;
        if (schedule == null && !LegacySpecials(fallback)) return false;
        var ordinary = map.Rooms.Where(r => !map.ReservedRoomCells.Contains(r.Center)).ToList();
        if (!fallback) AddCellShortcuts(ordinary);
        if (!PlaceStairs(ordinary)) return false;
        if (schedule != null) AddAnnexes(schedule);
        if (!fallback)
        {
            if (map.Feeling != LevelFeeling.Chasm) LevelFeatures.CarveFissures(new(map, region, random));
            // 装饰只处理主路房间，随后再画机关，避免水草覆盖物资与陷阱。
            var all = map.Rooms.ToArray();
            map.Rooms.Clear();
            map.Rooms.AddRange(ordinary);
            new StandardDecorationStrategy().Decorate(new(map, region, random)
            {
                EntranceRoom = ordinary.First(r => r.Center == map.EntrancePos),
                ExitRoom = ordinary.First(r => r.Center == map.ExitPos)
            });
            map.Rooms.Clear();
            map.Rooms.AddRange(all);
        }
        if (!DoorsValid() || Distances(map.EntrancePos, true).GetValueOrDefault(map.ExitPos) < (map.Width + map.Height) / 3)
            return false;
        if (schedule != null)
        {
            map.HasRoomSchedule = true;
            var open = FloorFinalizer.ReachableOpen(map);
            var sites = FloorFinalizer.CollectSupplySites(map, ordinary.SelectMany(r => r.Points()), random, open);
            var painter = new SpecialRooms(map, facilities, sites, random, catalog);
            foreach (var (def, room) in _annexes)
                if (!painter.Paint(def, room, _doors[room])) return false;
        }
        if (!MapConnectivityValidator.IsConnected(map)) return false;
        FloorFinalizer.FinalizeFloor(map, region, random, ordinary, keepPedestalItems: true);
        return true;
    }

    private readonly List<(RoomDef Def, GridRect Room)> _annexes = [];

    /// <summary>每侧最多三个独立槽位。城市直接接环廊，洞穴沿纵向穿岩后折向最近的洞心。</summary>
    private void AddAnnexes(RoomSchedule plan)
    {
        var centers = map.Rooms.Select(r => r.Center).ToArray();
        for (int side = 0; side < 2; side++)
        {
            var rooms = plan.Specials.Where((_, i) => i % 2 == side).ToList();
            random.Shuffle(rooms);
            int sign = side == 0 ? 1 : -1;
            int lane = side == 0 ? North : map.Height - South - 1;
            int totalNeed = rooms.Sum(d => d.Size + 4);
            int slack = Math.Max(0, map.Width - 2 - totalNeed);
            int cursor = 1;
            for (int i = 0; i < rooms.Count; i++)
            {
                var def = rooms[i];
                int extra = i == rooms.Count - 1 ? slack : (slack > 0 ? random.NextInt(slack + 1) : 0);
                slack -= extra;
                int x = Math.Clamp(cursor + 2 + extra, 2, map.Width - def.Size - 2);
                cursor = x + def.Size + 2;
                var room = new GridRect(x, sign > 0 ? lane - def.Size - 1 : lane + 2, def.Size, def.Size);
                var door = new GridPoint(room.Center.X, lane - sign);
                Fill(room);
                AddRoom(room, RoomRole.Service, door);
                map.ReservedRoomCells.UnionWith(room.Points());
                _annexes.Add((def, room));
                var start = new GridPoint(door.X, lane);
                if (Walk(start)) continue;
                var target = centers.MinBy(p => p.ManhattanDistance(start));
                for (int y = lane; y != target.Y; y += sign)
                {
                    var p = new GridPoint(start.X, y);
                    if (!_protected.Contains(p)) map[p] = TerrainType.Floor;
                }
                for (int j = Math.Min(start.X, target.X); j <= Math.Max(start.X, target.X); j++)
                {
                    var p = new GridPoint(j, target.Y);
                    if (!_protected.Contains(p)) map[p] = TerrainType.Floor;
                }
            }
        }
    }

    /// <summary>重试耗尽时只替换中央拓扑。外侧特殊房沿用原计划，断井的落点不会因重试消失。</summary>
    private void BuildCentralLoop()
    {
        int[] columns = [6, map.Width / 2, map.Width - 7];
        int[] rows = [North + 5, map.Height - South - 6];
        foreach (int y in rows)
        {
            Fill(new(columns[0], y, columns[2] - columns[0] + 1, 1));
            foreach (int x in columns)
            {
                GridRect room = new(x - 4, y - 4, 9, 9);
                Fill(room);
                AddRoom(room, RoomRole.Hall);
            }
        }
        foreach (int x in columns) Fill(new(x, rows[0], 1, rows[1] - rows[0] + 1));
    }

    private bool LegacySpecials(bool fallback)
    {
        var candidates = map.Rooms.Where(IsSingleEntrance).ToList();
        if (!fallback) random.Shuffle(candidates);
        if (candidates.Count < 4) return false;
        (RoomRole Role, string Key)[] specials =
        [
            (RoomRole.Treasure, GenerationIds.Treasure), (RoomRole.Secret, GenerationIds.Secret),
            (RoomRole.Trap, GenerationIds.Trap), (RoomRole.Shop, GenerationIds.Shop)
        ];
        foreach (var ((role, key), room) in specials.Zip(candidates))
        {
            Roles[room] = role;
            map.ReservedRoomCells.UnionWith(room.Points());
            if (role == RoomRole.Secret) map[_doors[room]] = TerrainType.SecretDoor;
            if (role != RoomRole.Trap) map[room.Center] = TerrainType.Pedestal;
            if (role == RoomRole.Trap)
                foreach (var p in room.Center.Neighbors4())
                    if (FeelingPainter.PickTrapId(region, random, map.TrapDefs) is {} trapId)
                        map.PlaceTrap(p, trapId, visible: false);
            if (!fallback && Options.SpecialRoomFacilities.TryGetValue(key, out var id)
                && facilities != null && facilities.TryGet(id, out var def))
            {
                // 给设施留出独立角位，避免占用门口、陷阱或中央掉落台。
                var slot = room.BoundaryPoints().MaxBy(p => p.ManhattanDistance(_doors[room]));
                if (!map.AddFacility(new($"{key}-{map.Depth}", def, slot))) return false;
            }
        }

        return true;
    }

    /// <summary>特殊房只能有一处登记入口，避免拐角贴到其他通道后被绕入。</summary>
    /// <param name="room">净空矩形。</param>
    /// <returns>四周是否仍由墙体及唯一门位封闭。</returns>
    private bool IsSingleEntrance(GridRect room) =>
        _doors.TryGetValue(room, out var door) && map.CanOpenDoor(door)
        && new GridRect(room.X - 1, room.Y - 1, room.Width + 2, room.Height + 2)
            .BoundaryPoints().All(p => p == door || map[p] == TerrainType.Wall);

    /// <summary>相邻普通牢房共用隔墙时，偶尔在墙中央开一扇暗门。</summary>
    /// <param name="rooms">排除特殊房后的房间。</param>
    private void AddCellShortcuts(List<GridRect> rooms)
    {
        foreach (var r in rooms.Where(r => Roles[r] == RoomRole.Cell))
        {
            var wall = new GridPoint((int)r.RightExclusive, r.Center.Y);
            if (rooms.Any(s => Roles[s] == RoomRole.Cell && s.X == wall.X + 1 && s.Y == r.Y)
                && random.Chance(0.12)) map[wall] = TerrainType.SecretDoor;
        }
    }

    private bool Walk(GridPoint p) => map.IsPassable(p) || map.CanOpenDoor(p);

    /// <summary>门轴两端必须可站立，垂直方向须保留实墙。</summary>
    private bool DoorsValid()
    {
        foreach (var p in new GridRect(1, 1, map.Width - 2, map.Height - 2).Points())
        {
            if (!map[p].IsDoor() && map[p] != TerrainType.SecretDoor) continue;
            var sides = p.Neighbors4().ToArray();
            if (!(Axis(0, 1) || Axis(1, 0))) return false;
            bool Axis(int a, int b) => map.IsPassable(sides[a]) && map.IsPassable(sides[a + 2])
                && map[sides[b]] == TerrainType.Wall && map[sides[b + 2]] == TerrainType.Wall;
        }
        return true;
    }

    /// <summary>四邻最短路。暗门在搜索前不参与主路线。</summary>
    /// <param name="start">普通房间中心。</param>
    /// <param name="includeSecrets">最终复核时也计算发现暗门后的捷径。</param>
    /// <returns>每个可达格的步数。</returns>
    private Dictionary<GridPoint, int> Distances(GridPoint start, bool includeSecrets = false)
    {
        Dictionary<GridPoint, int> distances = new() { [start] = 0 };
        Queue<GridPoint> queue = new();
        queue.Enqueue(start);
        while (queue.TryDequeue(out var p))
            foreach (var n in p.Neighbors4())
                if ((Walk(n) || includeSecrets && map[n] == TerrainType.SecretDoor)
                    && distances.TryAdd(n, distances[p] + 1)) queue.Enqueue(n);
        return distances;
    }

    /// <summary>从已连通分量的全部边界同步扩张，回溯最先碰到的孤岛，开挖最短安全通道。</summary>
    /// <returns>是否已合并所有分量。</returns>
    private bool Repair()
    {
        var inside = new GridRect(1, 1, map.Width - 2, map.Height - 2);
        var start = map.Rooms[0].Center;
        if (!Walk(start)) return false;
        while (true)
        {
            var reached = Distances(start);
            if (inside.Points().All(p => !Walk(p) || reached.ContainsKey(p))) return true;
            Queue<GridPoint> queue = new(reached.Keys);
            Dictionary<GridPoint, GridPoint> previous = [];
            GridPoint? end = null;
            while (end == null && queue.TryDequeue(out var p))
                foreach (var n in p.Neighbors4())
                {
                    if (!inside.Contains(n) || reached.ContainsKey(n) || previous.ContainsKey(n)) continue;
                    if (Walk(n)) { end = p; break; }
                    if (_protected.Contains(n) || map[n] != TerrainType.Wall) continue;
                    previous[n] = p;
                    queue.Enqueue(n);
                }
            if (end is not {} tip) return false;
            while (previous.TryGetValue(tip, out var parent))
            {
                map[tip] = TerrainType.Floor;
                tip = parent;
            }
        }
    }

    /// <summary>仅在开阔普通房中心选梯，采用两轮最远点搜索拉开距离。</summary>
    /// <param name="rooms">允许放置楼梯的房间。</param>
    /// <returns>最短路是否达到地图宽高和的三分之一。</returns>
    private bool PlaceStairs(List<GridRect> rooms)
    {
        var points = rooms.Select(r => r.Center).Where(p => map.IsPassable(p)
            && p.Neighbors4().All(map.IsPassable)).ToList();
        if (points.Count < 2) return false;
        random.Shuffle(points);
        var first = Distances(points[0]);
        if (!points.All(first.ContainsKey)) return false;
        var entrance = points.MaxBy(p => first[p]);
        var distances = Distances(entrance);
        var exit = points.MaxBy(p => distances[p]);
        if (distances[exit] < (map.Width + map.Height) / 3) return false;
        map.PlaceStairs(entrance, exit);
        return true;
    }
}
