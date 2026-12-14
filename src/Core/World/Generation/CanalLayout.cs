using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>先在分区图上生长连续水系，再让两岸房间组成回路。仅按已选边开门，避免补路切穿密室。</summary>
internal sealed class CanalLayout(LevelMap map, RegionDef region, IRandomSource rng, RoomSchedule schedule)
{
    private readonly Dictionary<GridPoint, GridRect> rooms = [];
    private readonly List<(GridPoint A, GridPoint B)> channels = [];
    private readonly HashSet<GridPoint> wet = [];
    private readonly List<(GridPoint A, GridPoint B)> paths = [];
    private readonly Dictionary<GridPoint, SpecialKind> specials = [];
    private readonly HashSet<GridPoint> banks = [];
    private readonly HashSet<GridPoint> water = [];
    private readonly List<GridPoint> branches = [];
    private readonly bool vertical = rng.Chance(0.5);
    private readonly int[] columns = Axis(map.Width, rng, schedule.Kinds.Contains(SpecialKind.Maze));
    private readonly int[] rows = Axis(map.Height, rng, schedule.Kinds.Contains(SpecialKind.Maze));
    private readonly GridRect cells = new(0, 0, 5, 5);

    /// <summary>跨层房表只依赖局种子，几何重试不会重抽药剂、坑房或炼金层。</summary>
    internal static LevelMap Generate(RegionDef region, int depth, long seed, IRandomSource rng,
        IDefRegistry<FacilityDef>? definitions)
    {
        var options = region.Generation ?? new();
        var chances = options.RoomSchedule;
        if (new[] { chances.WellChance, chances.SecondRoomChance, chances.AbyssChance, chances.FissureRoomChance }
            .Any(p => !(p >= 0 && p <= 1)))
            throw new InvalidDataException($"{region.Id}: Room probabilities must be between zero and one.");
        var plan = RoomSchedule.ForFloor(seed, depth - region.MinDepth, chances);
        int Size(int? size) => Math.Clamp(size ?? 52, 50, 90)
            + Math.Clamp(options.Growth, 0, 3) * Math.Min(4, depth - region.MinDepth) + rng.NextInt(4);
        int width = Size(options.BaseWidth), height = Size(options.BaseHeight);
        if (plan.Kinds.Contains(SpecialKind.Maze)) { width += 18; height += 18; }
        for (int i = 0; i <= 48; i++)
        {
            // 禁用交互的模组门不能作为主路。保底布局使用可直接开启的地形门。
            var defs = i == 48 && definitions != null && definitions.TryGet(BaseFacilityIds.Door, out var door)
                && !door.IsInteractable ? null : definitions;
            var candidate = new LevelMap(width, height, region.Id, depth, seed, defs);
            var layout = new CanalLayout(candidate, region, rng, plan);
            if (layout.Plan(options, i == 48) && layout.Paint(definitions)) return candidate;
        }
        throw new InvalidOperationException($"{region.Id}: Could not connect the canal network.");
    }

    /// <summary>轴线间至少十格，余量随机分给边距和各段走廊，保留两侧独立门框。</summary>
    private static int[] Axis(int length, IRandomSource rng, bool maze)
    {
        int[] gaps = maze ? [8, 13, 13, 13, 13, 8] : [5, 10, 10, 10, 10, 5];
        for (int i = gaps.Sum(); i < length; i++) gaps[rng.NextInt(gaps.Length)]++;
        for (int i = 1; i < 5; i++) gaps[i] += gaps[i - 1];
        return gaps;
    }

    private GridPoint Center(GridPoint p)
    {
        if (vertical) p = new(p.Y, p.X);
        return new(columns[p.X], rows[p.Y]);
    }

    private T Pick<T>(List<T> values) => values[rng.NextInt(values.Count)];

    /// <summary>主渠沿长轴推进，每段允许转弯。支流只接一处水道，剩下的陆地按连通块串房、回接不同渠段。</summary>
    private bool Plan(RegionGenerationDef options, bool fallback)
    {
        GridPoint last = new(0, fallback ? 2 : rng.NextInt(1, 4));
        wet.Add(last);
        void Extend(GridPoint to)
        {
            channels.Add((last, to));
            wet.Add(to);
            last = to;
        }
        for (int x = 1; x < cells.Width; x++)
        {
            Extend(new(x, last.Y));
            if (!fallback && x < 4 && (x == 2 || rng.Chance(0.66)))
                Extend(new(x, last.Y == 2 ? (rng.Chance(0.5) ? 1 : 3) : 2));
        }

        var main = wet.OrderBy(p => p.X).ThenBy(p => p.Y).ToList();
        int min = Math.Clamp(options.MinChannels, 2, 4);
        int branchCount = rng.NextInt(min, Math.Clamp(options.MaxChannels, min, 4) + 1);
        for (int i = 0; i < branchCount; i++)
        {
            var choices = main.SelectMany(a => a.Neighbors4().Where(b => cells.Contains(b) && !wet.Contains(b))
                .Select(b => (a, b))).ToList();
            if (choices.Count == 0) return false;
            var branch = fallback ? (a: new GridPoint(i % 2 == 0 ? 1 : 3, 2),
                b: new GridPoint(i % 2 == 0 ? 1 : 3, i < 2 ? 1 : 3)) : Pick(choices);
            channels.Add(branch);
            wet.Add(branch.b);
            branches.Add(branch.b);
        }

        var land = cells.Points().Where(p => !wet.Contains(p)).ToList();
        foreach (var kind in schedule.Kinds)
        {
            var available = land.Where(p => p.Neighbors4().Any(land.Contains)
                && !p.Neighbors4().Any(specials.ContainsKey)).ToList();
            if (available.Count == 0) return false;
            var site = fallback ? new GridPoint(specials.Count % 2 * 4, specials.Count / 2 * 4) : Pick(available);
            land.Remove(site);
            specials.Add(site, kind);
        }
        foreach (var site in specials.Keys)
            paths.Add((site, Pick(site.Neighbors4().Where(land.Contains).ToList())));

        int loops = 0;
        var unused = land.ToList();
        while (unused.Count > 0)
        {
            List<GridPoint> component = [unused[0]];
            unused.RemoveAt(0);
            while (true)
            {
                var edges = component.SelectMany(a => a.Neighbors4().Where(unused.Contains).Select(b => (a, b))).ToList();
                if (edges.Count == 0) break;
                var edge = Pick(edges);
                paths.Add(edge);
                unused.Remove(edge.b);
                component.Add(edge.b);
            }
            var joins = component.SelectMany(a => a.Neighbors4().Where(wet.Contains).Select(b => (a, b))).ToList();
            if (joins.Count == 0) return false;
            var first = Pick(joins);
            paths.Add(first);
            joins.RemoveAll(e => e.a == first.a || e.b == first.b);
            if (joins.Count == 0) continue;
            rng.Shuffle(joins);
            var second = joins.MaxBy(e => e.b.ManhattanDistance(first.b));
            paths.Add(second);
            loops++;
            if (component.Count >= 5 && rng.Chance(0.6))
            {
                joins.RemoveAll(e => e.a == second.a || e.b == second.b);
                if (joins.Count > 0) paths.Add(Pick(joins));
            }
        }
        return loops >= 2;
    }

    private static GridPoint Direction(GridPoint a, GridPoint b) => new(Math.Sign(b.X - a.X), Math.Sign(b.Y - a.Y));

    /// <summary>先合并主渠与支流的水面，再在深渠直段铺桥。桥面算干地，两岸之间没有浅水过渡。</summary>
    private void PaintChannel()
    {
        List<GridPoint> bridgeDecks = [];
        foreach (var (a, b) in channels)
        {
            var from = Center(a);
            var to = Center(b);
            var step = Direction(from, to);
            int radius = rng.NextInt(1, 3);
            // 汇水口半径为两格，再留一格水面，避免桥头贴着转角或支流。
            int offset = rng.NextInt(4, (int)from.ManhattanDistance(to) - 3);
            if (schedule.Deep)
            {
                var center = new GridPoint(from.X + step.X * offset, from.Y + step.Y * offset);
                for (int i = -radius; i <= radius; i++)
                    bridgeDecks.Add(center + new GridPoint(step.Y * i, step.X * i));
            }
            for (var p = from; ; p += step)
            {
                int r = p == from || p == to ? 2 : radius;
                foreach (var q in new GridRect(p.X-r-1, p.Y-r-1, 2*r+3, 2*r+3).Points())
                {
                    banks.Add(q);
                    if (q.ChebyshevDistance(p) <= r) water.Add(q);
                }
                if (p == to) break;
            }
        }
        var channel = schedule.Deep ? TerrainType.DeepWater : TerrainType.Water;
        foreach (var p in banks)
            map[p] = water.Contains(p) ? channel : TerrainType.Floor;
        foreach (var p in bridgeDecks)
            map[p] = TerrainType.WoodenBridge;
    }

    /// <summary>按房间边界开窗布门，普通装饰先完成，最后放置谜题与奖励，避免水草覆盖机关。</summary>
    /// <param name="definitions">独立设施所需的定义表。</param>
    /// <returns>主路线和所有房间均通过校验时返回真。</returns>
    private bool Paint(IDefRegistry<FacilityDef>? definitions)
    {
        if (schedule.Abyss)
            foreach (var p in new GridRect(1, 1, map.Width-2, map.Height-2).Points()) map[p] = TerrainType.Chasm;
        PaintChannel();
        foreach (var site in cells.Points().Where(p => !wet.Contains(p)))
        {
            var c = Center(site);
            int w = specials.ContainsKey(site) ? 3 : rng.NextInt(2, 4);
            int h = specials.ContainsKey(site) ? 3 : rng.NextInt(2, 4);
            if (specials.GetValueOrDefault(site) == SpecialKind.Maze) w = h = 6;
            var room = new GridRect(c.X-w, c.Y-h, 2*w+1, 2*h+1);
            rooms.Add(site, room);
            map.Rooms.Add(room);
            foreach (var p in new GridRect(room.X-1, room.Y-1, room.Width+2, room.Height+2).Points())
                map[p] = room.Contains(p) ? TerrainType.Floor : TerrainType.Wall;
        }
        Dictionary<GridPoint, GridPoint> doors = [];
        foreach (var (a,b) in paths)
        {
            var step = Direction(Center(a), Center(b));
            var p = Center(a);
            if (!specials.ContainsKey(a))
            {
                int offset = rng.NextInt(-1, 2);
                p += new GridPoint(step.Y * offset, step.X * offset);
            }
            while (rooms[a].Contains(p)) p += step;
            doors[a] = p;
            map[p] = TerrainType.ClosedDoor;
            for (p += step; map.Contains(p) && !banks.Contains(p); p += step)
            {
                if (rooms.TryGetValue(b, out var target) && target.Contains(p + step))
                {
                    // 把暗门藏在普通房的墙面，不让一截空走廊直接暴露密室。
                    if (specials.TryGetValue(a, out var kind) && kind is SpecialKind.Cache or SpecialKind.Garden or SpecialKind.Maze)
                    {
                        map[doors[a]] = TerrainType.Floor;
                        doors[a] = p;
                    }
                    map[p] = TerrainType.ClosedDoor;
                    break;
                }
                map[p] = TerrainType.Floor;
            }
        }

        var ordinary = rooms.Where(r => !specials.ContainsKey(r.Key)).Select(r => r.Value).ToList();
        rng.Shuffle(ordinary);
        var pair = ordinary.SelectMany(a => ordinary.Select(b => (a,b)))
            .MaxBy(e => e.a.Center.ManhattanDistance(e.b.Center));
        map.PlaceStairs(pair.a.Center, pair.b.Center);
        var interior = ordinary.Where(r => r != pair.a && r != pair.b).ToList();
        var options = region.Generation ?? new();
        List<GridPoint> pools = [], thickets = [];
        var weights = region.RoomTemplateWeights.OrderBy(e => e.Key, StringComparer.Ordinal)
            .Select(e => (e.Key, e.Value)).ToArray();
        foreach (var room in interior)
        {
            if (rng.Chance(options.RoomSchedule.FissureRoomChance))
            {
                bool bridge = rng.Chance(0.5);
                foreach (var p in room.InteriorPoints())
                    if (bridge ? p.X != room.Center.X && p.Y != room.Center.Y :
                        p.ChebyshevDistance(room.Center) <= 1) map[p] = TerrainType.Chasm;
            }
            else
            {
                string? theme = weights.Length == 0 ? null : rng.PickWeighted(weights);
                if (theme == GenerationIds.Water) pools.Add(room.Center);
                else if (theme == GenerationIds.Grass) thickets.Add(room.Center);
                else if (map.Depth > region.MinDepth && rng.Chance(0.35)) map[room.Center] = TerrainType.TrapHidden;
            }
        }
        LevelFeatures.Decorate(map, region, rng, ordinary.SelectMany(r => r.Points()), 0.16, 0.12, pools, thickets);
        var deadEnds = branches.Where(b => !paths.Any(path => path.B == b)).ToList();
        if (deadEnds.Count > 0 && rng.Chance(0.65))
        {
            var end = Pick(deadEnds);
            var step = Direction(Center(channels.First(edge => edge.B == end).A), Center(end));
            map.RoomDrops.Add(new(Center(end) + step + step + step, null));
        }
        var supplies = interior.SelectMany(r => r.Points()).Where(p => map.IsPassable(p)
            && !map[p].IsTrap() && !map.HasFacilityAt(p)).ToList();
        rng.Shuffle(supplies);
        var painter = new SpecialRooms(map, definitions, supplies, rng);
        foreach (var (site, kind) in specials)
            if (!painter.Paint(kind, rooms[site], doors[site])) return false;

        if (!Connected(ordinary) || !MapConnectivityValidator.IsConnected(map)) return false;
        LevelFeatures.FindPlacements(map, region);
        map.MonsterSpawnCandidates.RemoveAll(map.ReservedRoomCells.Contains);
        map.ItemPlacementCandidates.RemoveAll(map.ReservedRoomCells.Contains);
        map.PopulationMultiplier = 1 + Math.Clamp((Math.Sqrt(map.Terrain.Count(t => t.IsPassable()) / 300.0)-1)
            * options.DensityScale, 0, 0.5);
        return true;
    }

    /// <summary>只走普通地面和可开门，验证楼梯、解谜物资与每个支路的入口，不假定已经发现暗门。</summary>
    private bool Connected(List<GridRect> ordinary)
    {
        HashSet<GridPoint> seen = [map.EntrancePos];
        Queue<GridPoint> queue = new(seen);
        while (queue.TryDequeue(out var p))
            foreach (var q in p.Neighbors4())
                if (map.Contains(q) && (map.IsPassable(q) || map.CanOpenDoor(q)) && seen.Add(q)) queue.Enqueue(q);
        return seen.Contains(map.ExitPos) && banks.All(seen.Contains)
            && ordinary.SelectMany(r => r.Points()).Where(map.IsPassable).All(seen.Contains);
    }
}
