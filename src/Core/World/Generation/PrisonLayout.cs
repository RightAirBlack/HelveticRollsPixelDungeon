using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.World.Generation;

/// <summary>外廊串起两翼，横廊中途换线。牢区、岗哨和院落使用普通空间，特殊房只接外墙。</summary>
internal sealed class PrisonLayout(LevelMap map, IRandomSource rng, bool transpose, RoomCatalog catalog)
{
    private enum Wing { Reception, Patrol, Cells, Lockdown }
    private readonly List<GridRect> halls = [];
    private readonly HashSet<GridPoint> cells = [];
    private GridPoint Point(int x, int y) => transpose ? new(y, x) : new(x, y);
    private GridRect Rect(int x, int y, int w, int h) => transpose ? new(y, x, h, w) : new(x, y, w, h);

    /// <summary>每局洗一次建筑主题。层深只影响敌人和房间计划，不决定哪一层出现长廊。</summary>
    internal static LevelMap Generate(RegionDef region, int depth, long seed, IRandomSource rng,
        IDefRegistry<FacilityDef>? defs, RoomCatalog catalog, IDefRegistry<TrapDef>? traps = null)
    {
        int index = depth - region.MinDepth;
        var options = region.Generation ?? new();
        var plan = RoomSchedule.ForFloor(catalog, region, seed, depth);
        var themes = Enum.GetValues<Wing>().ToList();
        new SeededRandom(seed ^ 0x52E6401D).Shuffle(themes);
        int size = plan.Large ? Math.Clamp(options.BaseWidth ?? 64, 64, 88) + rng.NextInt(5)
            : Math.Clamp(options.MiddleWidth ?? 53, 53, 88) + rng.NextInt(3);
        // 两翼各自只需容纳最大的一间附房。迷宫只占用纵向余量，横廊长度保持不变。
        int extra = plan.Specials.Select(r => Math.Max(0, r.Size - 7)).OrderDescending().Take(2).Sum();
        int height = Math.Max(size, 50 + extra);
        for (int attempt = 0; attempt <= 24; attempt++)
        {
            bool fallback = attempt == 24;
            bool rotate = rng.Chance(0.5);
            // 若 Mod 禁用了开门交互，保底层改用可直接开启的地形门。
            var effectiveDefs = fallback && defs != null && defs.TryGet(BaseFacilityIds.Door, out var door)
                && !door.IsInteractable ? null : defs;
            var map = new LevelMap(rotate ? height : size, rotate ? size : height, region.Id, depth, seed, effectiveDefs, traps)
                { Feeling = plan.Feeling };
            var layout = new PrisonLayout(map, rng, rotate, catalog);
            if (layout.Build(region, plan, themes[index], effectiveDefs, fallback)) return map;
        }
        throw new InvalidOperationException($"Could not connect prison floor {depth}.");
    }

    private void Fill(GridRect area, TerrainType tile = TerrainType.Floor)
    {
        foreach (var p in area.Points()) map[p] = tile;
    }

    /// <summary>先开两条不依赖机关的路线，再放主厅与单入口支房。房位和方向使用同一坐标变换。</summary>
    private bool Build(RegionDef region, RoomSchedule plan, Wing theme, IDefRegistry<FacilityDef>? defs, bool fallback = false)
    {
        map.HasRoomSchedule = true;
        int end = (transpose ? map.Height : map.Width) - 1;
        int[] x = plan.Large ? [rng.NextInt(10, 12), end / 2 + rng.NextInt(-1, 2), end - rng.NextInt(10, 12)]
            : [9, end / 2, end - 9];
        bool doubleLoop = rng.Chance(0.5);
        int fast = rng.NextInt(2);
        int start = rng.Chance(0.5) ? 0 : 2;
        int entry = 3 * fast + start;
        int exit = 5 - entry;
        List<int> slots = [0, 1, 2, 3, 4, 5];
        rng.Shuffle(slots);
        if (map.Depth == region.MinDepth) slots.Remove(entry);
        int specialCount = Math.Min(plan.Specials.Count, slots.Count);
        int[] margins = plan.Large ? [22, 22] : [16, 16];
        for (int i = 0; i < specialCount; i++)
        {
            int side = slots[i] / 3;
            margins[side] = Math.Max(margins[side], plan.Specials[i].Size + 9);
        }
        int[] y = [margins[0] + rng.NextInt(2), (transpose ? map.Width : map.Height) - 1 - margins[1] - rng.NextInt(2)];
        var blocks = fallback ? Array.Empty<int>() : slots.Where(i => i != entry && i != exit && i != 3 * fast + 1)
            .Take(theme == Wing.Cells ? 3 : 2).ToArray();
        int linked = rng.NextInt(1, 3);
        int bend = rng.Chance(0.5) ? 1 : -1;
        for (int row = 0; row < 2; row++)
        {
            int width = row == fast ? rng.NextInt(3, 5) : rng.NextInt(2, 4);
            int lane = y[row] + (row == fast ? 0 : bend * 2);
            if (row == fast)
                Fill(Rect(x[0], lane - 1, x[2] - x[0] + 1, width));
            else
            {
                // 两段侧廊反向折返，转角有柱子遮蔽，避免与横贯院落的快路同形。
                for (int col = 0; col < 2; col++)
                {
                    int mid = (x[col] + x[col+1]) / 2;
                    int delta = col == 0 ? -bend * 4 : -bend * 3;
                    Fill(Rect(x[col], lane - 1, mid - x[col] + width, width));
                    Fill(Rect(mid, Math.Min(lane, lane+delta)-1, width, Math.Abs(delta)+width));
                    Fill(Rect(mid, lane + delta - 1, x[col+1] - mid + 1, width));
                    map[Point(mid, lane)] = TerrainType.Statue;
                    lane += delta;
                    bend = -bend;
                }
            }
        }
        for (int col = 0; col < 3; col++)
        {
            int width = col == 1 ? (doubleLoop ? 4 : 2) : col == start ? 2 : 4;
            int offset = rng.NextInt(-2, 2);
            Fill(Rect(x[col] + offset, y[0], width, y[1] - y[0] + 1));
        }
        if (doubleLoop)
        {
            int mid = (y[0] + y[1]) / 2;
            Fill(Rect(x[1] - 4, mid - 2, 9, 5));
            Fill(Rect(x[1] - 7, y[0], 2, y[1] - y[0] + 1));
            Fill(Rect(x[1] - 7, mid, 6, 2));
            map[Point(x[1], mid)] = TerrainType.Statue;
        }
        int small = theme == Wing.Lockdown || rng.Chance(0.5) ? exit : -1;
        for (int i = 0; i < 6; i++)
        {
            int cx = x[i%3], cy = y[i/3];
            int order = Array.IndexOf(blocks, i);
            int w = order >= 0 ? (plan.Large ? 9 : 8) : i == small ? 3 : rng.NextInt(5, plan.Large ? 8 : 7);
            int h = order >= 0 ? 6 : i == small ? 3 : rng.NextInt(4, 7);
            var hall = Rect(cx-w, cy-h, 2*w+1, 2*h+1);
            halls.Add(hall);
            map.Rooms.Add(hall);
            Fill(hall);
            if (order >= 0) CellRow(cx, cy, order < linked, theme);
            else if (!fallback && i == 3 * fast + 1) Yard(hall);
            else if (!fallback && i != entry && i != exit && i != small)
            {
                var ord = catalog.Ordinary(map, hall, rng);
                if (ord is { Painter: RoomPainter.Pattern })
                    RoomPattern.Paint(catalog, map, ord, hall, null, defs, rng);
                else if (ord is { Painter: RoomPainter.Guard })
                    GuardRoom(cx, cy, theme, true);
            }
            else if (!fallback && i != small)
                GuardRoom(cx, cy, theme, false);
        }
        // 广阔层按六间主厅的 1.5 倍布置，在三条横向联络道上各增加一间，不挤占两翼的附房。
        if (plan.Large)
        {
            int mid = (y[0] + y[1]) / 2;
            int half = Math.Min(4, mid - y[0] - 7);
            foreach (int cx in x)
            {
                var hall = Rect(cx - 4, mid - half, 9, 2 * half + 1);
                halls.Add(hall);
                map.Rooms.Add(hall);
                foreach (var p in hall.Points())
                    if (map[p] == TerrainType.Wall) map[p] = TerrainType.Floor;
            }
        }
        GridPoint Stair(GridRect hall)
        {
            var choices = hall.InteriorPoints().Where(p => map[p] == TerrainType.Floor &&
                p.Neighbors4().All(map.IsPassable)).ToArray();
            return choices.Length == 0 ? hall.Center : choices[rng.NextInt(choices.Length)];
        }
        map.PlaceStairs(Stair(halls[entry]), Stair(halls[exit]));
        if (map.Depth == region.MinDepth)
        {
            var shop = Annex(entry, 3, out _);
            map.ReservedRoomCells.UnionWith(shop.Points());
        }
        // 空出的外墙接短尽头，给巡逻绕行留出可退守的空间。
        foreach (int i in slots.Skip(specialCount))
        {
            int cx = x[i%3], cy = y[i/3], sign = i < 3 ? -1 : 1;
            int length = rng.NextInt(9, 14);
            for (int j = 0; j <= length; j++)
            {
                var p = Point(cx, cy + j*sign);
                if (!halls[i].Contains(p)) map[p] = TerrainType.Floor;
            }
            if (rng.Chance(0.5)) Fill(Rect(cx-2, cy + sign*length-1, 5, 3));
        }

        var open = FloorFinalizer.ReachableOpen(map);
        if (!open.Contains(map.ExitPos) || map.CellBlocks.SelectMany(b => b.Gates)
                .Any(g => !g.Door.Neighbors4().Any(p => !g.Cell.Contains(p) && open.Contains(p)))) return false;
        var sites = FloorFinalizer.CollectSupplySites(map, halls.SelectMany(h => h.InteriorPoints()), rng, open,
            p => map[p] == TerrainType.Floor && !cells.Contains(p) && p.ChebyshevDistance(map.EntrancePos) > 3
                && p.ChebyshevDistance(map.ExitPos) > 1 && !p.Neighbors8().Any(q => map[q].IsDoor()));
        var painter = new SpecialRooms(map, defs, sites, rng, catalog);
        for (int i = 0; i < specialCount; i++)
        {
            var kind = plan.Specials[i];
            var room = Annex(slots[i], kind.Size / 2, out var door);
            if (!painter.Paint(kind, room, door)) return false;
        }
        if (sites.Count < 2) return false;
        PlaceGrowth(sites, region.MinDepth);
        if (!fallback && map.Feeling != LevelFeeling.Traps) FeelingPainter.ScatterTraps(map, region, rng, sites);
        if (!MapConnectivityValidator.IsConnected(map)) return false;
        var safe = EntranceBuffer();
        FloorFinalizer.FinalizeFloor(map, region, rng, halls, excludeItem: cells.Contains,
            excludeMonster: p => cells.Contains(p) || safe.Contains(p) || !open.Contains(p), scalePopulation: false,
            scatterOrdinaryTraps: false);
        map.PatrolSites.AddRange(map.MonsterSpawnCandidates.Where(p => !halls[entry].Contains(p)));
        return map.MonsterSpawnCandidates.Count >= 9;

        GridRect Annex(int i, int radius, out GridPoint door)
        {
            int sign = i < 3 ? -1 : 1;
            int cx = x[i%3], cy = y[i/3] + sign * (radius + 9);
            var room = Rect(cx-radius, cy-radius, 2*radius+1, 2*radius+1);
            Fill(room);
            map.Rooms.Add(room);
            door = Point(cx, cy - sign*(radius+1));
            map[door] = TerrainType.ClosedDoor;
            for (var p = door - Point(0, sign); !halls[i].Contains(p); p -= Point(0, sign))
                map[p] = TerrainType.Floor;
            return room;
        }
    }

    /// <summary>每组牢门前后均有通行空间，封闭的牢房不参与主路、普通怪物或解题物资投放。</summary>
    private void CellRow(int cx, int cy, bool linked, Wing theme)
    {
        int count = theme == Wing.Cells ? rng.NextInt(3, 6) : rng.NextInt(2, 6);
        int width = count >= 4 ? 2 : 3;
        int span = count * (width + 1) + 1;
        int left = cx - span / 2;
        int sign = rng.Chance(0.5) ? 1 : -1;
        int top = sign == 1 ? cy-5 : cy+1;
        Fill(Rect(left, top, span, 5), TerrainType.Wall);
        List<CellGate> gates = [];
        for (int i = 0; i < count; i++)
        {
            int x = left + 1 + i*(width+1);
            var cell = Rect(x, top+1, width, 3);
            Fill(cell, TerrainType.CellFloor);
            cells.UnionWith(cell.Points());
            var door = Point(x+width/2, cy-sign);
            map[door] = TerrainType.ClosedDoor;
            gates.Add(new(door, cell));
            if (rng.Chance(0.25)) map.RoomDrops.Add(new(cell.Center, null));
            if (!linked && i > 0 && rng.Chance(0.25)) map[Point(x-1, top+2)] = TerrainType.SecretDoor;
        }
        if (linked) map.CellBlocks.Add(new(gates));
    }

    private void Yard(GridRect hall)
    {
        var corner = new GridPoint(hall.X+1, hall.Y+1);
        foreach (var p in hall.InteriorPoints())
        {
            if (p.ManhattanDistance(corner) <= 2) map[p] = TerrainType.Water;
            else if (p.X >= hall.RightExclusive-4 && p.Y >= hall.BottomExclusive-4)
                map[p] = rng.Chance(0.4) ? TerrainType.HighGrass : TerrainType.Grass;
        }
    }

    private void GuardRoom(int cx, int cy, Wing theme, bool bridge)
    {
        if (bridge && rng.Chance(0.35))
        {
            for (int dx = -3; dx <= 3; dx++)
            for (int dy = -2; dy <= 2; dy++)
                map[Point(cx+dx, cy+dy)] = dx == 0 || dy == 0 ? TerrainType.WoodenBridge : TerrainType.Chasm;
            return;
        }
        foreach (int dx in new[] { -2, 2 })
        foreach (int dy in new[] { -2, 2 })
        {
            map[Point(cx+dx, cy+dy)] = theme == Wing.Reception ? TerrainType.Cage : TerrainType.Statue;
            if (theme == Wing.Lockdown) map[Point(cx+dx, cy+dy+Math.Sign(dy))] = TerrainType.Wall;
            if (theme == Wing.Patrol) map[Point(cx+dx+Math.Sign(dx), cy+dy)] = TerrainType.Cage;
        }
    }

    /// <summary>入口视野与八步步行范围取并集，转角后同样保留缓冲。</summary>
    private HashSet<GridPoint> EntranceBuffer()
    {
        var safe = ShadowcastFov.Scan(map, map.EntrancePos, 8).ToHashSet();
        HashSet<GridPoint> wave = [map.EntrancePos];
        Queue<(GridPoint Pos, int Dist)> queue = new([(map.EntrancePos, 0)]);
        while (queue.TryDequeue(out var current))
        {
            if (current.Dist >= 8) continue;
            foreach (var p in current.Pos.Neighbors8())
                if (map.Contains(p) && map.IsPassable(p) && wave.Add(p))
                    queue.Enqueue((p, current.Dist + 1));
        }
        safe.UnionWith(wave);
        return safe;
    }

    /// <summary>两瓶力量分到前后半区，升级卷独占三个不同楼层。保底物资与解谜用品共用安全格池。</summary>
    /// <param name="sites">可用的安全投放点。</param>
    /// <param name="minDepth">当前大区的起始层深。</param>
    private void PlaceGrowth(List<GridPoint> sites, int minDepth)
    {
        var roll = new SeededRandom(map.Seed ^ 0x741F12B);
        int first = roll.NextInt(2), second = roll.NextInt(2, 4), skip = roll.NextInt(4);
        int index = map.Depth - minDepth;
        if (index == first || index == second) Give(BaseItemIds.PotionStrength);
        if (index != skip) Give(BaseItemIds.ScrollUpgrade);
        void Give(string id)
        {
            var pos = sites[^1];
            sites.RemoveAt(sites.Count-1);
            map.ReservedRoomCells.Add(pos);
            map.RoomDrops.Add(new(pos, id));
        }
    }

}
