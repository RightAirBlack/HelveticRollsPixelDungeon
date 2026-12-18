using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>在普通通路通过校验、特殊房与保底物资占位后处理楼层感觉，最后再计算出生点和拾取点。</summary>
internal static class FeelingPainter
{
    /// <summary>绘制当前楼层的感觉地形与机关分布。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="region">当前楼层所属区域定义。</param>
    /// <param name="rng">当前布局随机流。</param>
    /// <param name="ordinary">普通房间列表。</param>
    /// <param name="banks">水渠保护岸边格集合。</param>
    /// <param name="scatterOrdinaryTraps">非陷阱感觉层是否由本方法按常规预算撒入区域陷阱。</param>
    internal static void Paint(LevelMap map, RegionDef region, IRandomSource rng, List<GridRect> ordinary,
        HashSet<GridPoint>? banks = null, bool scatterOrdinaryTraps = true)
    {
        if (map.Feeling == LevelFeeling.Chasm)
        {
            PaintChasm(map, banks);
            return;
        }
        if (map.Feeling == LevelFeeling.Secrets)
        {
            HideDoors(map, rng, ordinary);
            return;
        }

        if (map.Feeling is LevelFeeling.Water or LevelFeeling.Grass)
        {
            var wetSites = ordinary.SelectMany(r => r.Points()).Distinct()
                .Where(p => map[p] == TerrainType.Floor && !map.ReservedRoomCells.Contains(p)
                    && !map.HasFacilityAt(p) && banks?.Contains(p) != true).ToList();

            (double wet, int waterSteps, double green, int grassSteps) = map.RegionId switch
            {
                BaseRegionIds.Sewers => (0.85, 5, 0.80, 4),
                BaseRegionIds.Cave => (0.85, 6, 0.65, 3),
                BaseRegionIds.Halls => (0.70, 6, 0.65, 3),
                _ => (0.90, 4, 0.80, 3)
            };
            if (map.Feeling != LevelFeeling.Water) wet = map.RegionId == BaseRegionIds.Halls ? 0.15 : 0.30;
            if (map.Feeling != LevelFeeling.Grass)
                green = map.RegionId switch { BaseRegionIds.Halls => 0.10, BaseRegionIds.Cave => 0.15, _ => 0.20 };
            var water = Patch(map, rng, wet, waterSteps);
            var grass = Patch(map, rng, green, grassSteps);
            foreach (var p in wetSites)
            {
                if (water[map.Index(p)]) map[p] = TerrainType.Water;
                else if (grass[map.Index(p)])
                {
                    int count = 1 + p.Neighbors8().Count(n => map.Contains(n) && grass[map.Index(n)]);
                    map[p] = rng.Chance(count / 12.0) ? TerrainType.HighGrass : TerrainType.Grass;
                }
            }
        }

        if (map.Feeling == LevelFeeling.Traps || scatterOrdinaryTraps)
        {
            var trapSites = ordinary.SelectMany(r => r.Points()).Distinct()
                .Where(p => map[p] == TerrainType.Floor && !map.ReservedRoomCells.Contains(p)
                    && !map.HasFacilityAt(p) && banks?.Contains(p) != true
                    && p.ChebyshevDistance(map.EntrancePos) > 3 && p.ChebyshevDistance(map.ExitPos) > 1)
                .ToList();
            rng.Shuffle(trapSites);
            ScatterTraps(map, region, rng, trapSites);
        }
    }

    /// <summary>保留房间、门框和排水渠，把房间之间的空白区整体留空，原通路铺成栈桥。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="banks">水渠保护岸边格集合。</param>
    private static void PaintChasm(LevelMap map, HashSet<GridPoint>? banks)
    {
        var rooms = map.Rooms.SelectMany(r => r.Points()).ToHashSet();
        var walls = map.Rooms.SelectMany(r => new GridRect(r.X-1, r.Y-1, r.Width+2, r.Height+2)
            .BoundaryPoints()).ToHashSet();
        foreach (var p in new GridRect(1, 1, map.Width-2, map.Height-2).Points())
        {
            if (rooms.Contains(p) || banks?.Contains(p) == true || map.HasFacilityAt(p)) continue;
            if (map[p] == TerrainType.Wall && !walls.Contains(p)) map[p] = TerrainType.Chasm;
            else if (map[p] == TerrainType.Floor) map[p] = TerrainType.WoodenBridge;
        }
    }

    /// <summary>按原版 Patch 对全图做含中心的九格多数平滑，再沿斑块边缘补足或削减到目标覆盖率。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="rng">随机流。</param>
    /// <param name="fill">目标填充率。</param>
    /// <param name="steps">平滑迭代轮数。</param>
    /// <returns>全图掩码，实际绘制时还要排除不允许覆盖的格子。</returns>
    private static bool[] Patch(LevelMap map, IRandomSource rng, double fill, int steps)
    {
        int w = map.Width, h = map.Height;
        var mask = new bool[w*h];
        var next = new bool[mask.Length];
        for (int i = 0; i < mask.Length; i++) mask[i] = rng.Chance((fill + 0.5) / 2);
        for (int step = 0; step < steps; step++)
        {
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int votes = 0;
                for (int j = Math.Max(y-1, 0); j <= Math.Min(y+1, h-1); j++)
                for (int i = Math.Max(x-1, 0); i <= Math.Min(x+1, w-1); i++)
                    votes += mask[j*w+i] ? 1 : -1;
                next[y*w+x] = votes >= 0;
            }
            (mask, next) = (next, mask);
        }

        int delta = (int)Math.Floor(fill * mask.Length + 0.5) - mask.Count(v => v);
        bool grow = delta > 0;
        int[] offsets = [-w-1, -w, -w+1, -1, 0, 1, w-1, w, w+1];
        int maxRandomRounds = Math.Max(64, mask.Length * 2);
        for (int round = 0; delta != 0 && round < maxRandomRounds; round++)
        {
            int center, attempts = 0;
            do center = rng.NextInt(1, w-1) + w*rng.NextInt(1, h-1);
            while (mask[center] != grow && ++attempts * 10 < mask.Length);
            foreach (int offset in offsets)
            {
                if (mask[center+offset] == grow) continue;
                mask[center+offset] = grow;
                delta += grow ? -1 : 1;
                if (delta == 0) break;
            }
        }
        // 随机边缘采样达到上限时，改用确定性边缘扫与全图兜底扫描保证 O(W*H) 线性收敛。
        if (delta != 0)
        {
            for (int y = 1; y < h - 1 && delta != 0; y++)
            for (int x = 1; x < w - 1 && delta != 0; x++)
            {
                int idx = y * w + x;
                if (mask[idx] == grow) continue;
                bool touchesBorder = false;
                foreach (int offset in offsets)
                {
                    if (offset != 0 && mask[idx + offset] == grow) { touchesBorder = true; break; }
                }
                if (!touchesBorder) continue;
                mask[idx] = grow;
                delta += grow ? -1 : 1;
            }
        }
        for (int idx = 0; idx < mask.Length && delta != 0; idx++)
        {
            if (mask[idx] == grow) continue;
            mask[idx] = grow;
            delta += grow ? -1 : 1;
        }
        return mask;
    }

    /// <summary>隐秘层允许切断明路。逐扇试藏，每侧都必须还能走到至少两间普通房，锁门、联动门和特殊房不参与。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="rng">随机流。</param>
    /// <param name="ordinary">普通房间列表。</param>
    private static void HideDoors(LevelMap map, IRandomSource rng, List<GridRect> ordinary)
    {
        double chance = (0.5 + Math.Min(1, map.Depth / 20.0)) / 2;
        int[] roomIdAtCell = new int[map.Width * map.Height];
        Array.Fill(roomIdAtCell, -1);
        for (int rIdx = 0; rIdx < ordinary.Count; rIdx++)
            foreach (var pt in ordinary[rIdx].Points())
                if (map.Contains(pt)) roomIdAtCell[map.Index(pt)] = rIdx;
        var inside = ordinary.SelectMany(r => r.Points()).ToHashSet();
        var borders = ordinary.SelectMany(r => new GridRect(r.X-1, r.Y-1, r.Width+2, r.Height+2)
            .BoundaryPoints()).Distinct().Where(map.Contains).ToList();
        rng.Shuffle(borders);
        foreach (var door in borders)
        {
            if (inside.Contains(door) || door.Neighbors4().Any(map.ReservedRoomCells.Contains)) continue;
            if (map.CanOpenDoor(door))
            {
                if (!rng.Chance(chance)) continue;
                var ends = door.Neighbors4().Where(Walk).ToArray();
                if (ends.Length == 2 && ends[0] + ends[1] == door + door &&
                    HasRooms(ends[0], [door]) && HasRooms(ends[1], [door])) map[door] = TerrainType.SecretDoor;
                continue;
            }

            // 监狱和洞窟多为敞口通道，只在两端有实墙的完整廊口收成门框。水渠和附房始终保持原形。
            if (map.RegionId == BaseRegionIds.Sewers || map[door] != TerrainType.Floor) continue;
            foreach (var side in new GridPoint[] { new(1, 0), new(0, 1) })
            {
                var step = new GridPoint(side.Y, side.X);
                if (!map.Contains(door-side) || map[door-side] != TerrainType.Wall) continue;
                List<GridPoint> span = [];
                var end = door;
                while (span.Count < 4 && map.Contains(end) && map[end] == TerrainType.Floor &&
                    !inside.Contains(end) && !map.HasFacilityAt(end) && !map.ReservedRoomCells.Contains(end)
                    && (inside.Contains(end-step) || inside.Contains(end+step))
                    && Walk(end-step) && Walk(end+step))
                {
                    span.Add(end);
                    end += side;
                }
                if (span.Count == 0 || !map.Contains(end) || map[end] != TerrainType.Wall || !rng.Chance(chance)) continue;
                var center = span[span.Count / 2];
                if (!HasRooms(center-step, span) || !HasRooms(center+step, span)) continue;
                foreach (var p in span) map[p] = p == center ? TerrainType.SecretDoor : TerrainType.Wall;
                if (!MapConnectivityValidator.IsConnected(map))
                    foreach (var p in span) map[p] = TerrainType.Floor;
                break;
            }
        }

        bool Walk(GridPoint p) => map.Contains(p) && (map.IsPassable(p) || map.CanOpenDoor(p));

        bool HasRooms(GridPoint start, List<GridPoint> blocked)
        {
            HashSet<GridPoint> seen = [.. blocked, start];
            Queue<GridPoint> queue = new();
            queue.Enqueue(start);
            int first = -1;
            while (queue.TryDequeue(out var p))
            {
                int roomId = roomIdAtCell[map.Index(p)];
                if (roomId >= 0)
                {
                    if (first < 0) first = roomId;
                    else if (roomId != first) return true;
                }
                foreach (var n in p.Neighbors4())
                    if (Walk(n) && seen.Add(n)) queue.Enqueue(n);
            }
            return false;
        }
    }

    /// <summary>按区域配置的陷阱池从候选格中抽取并落位机关，尊重明置与避走廊规则，Boss 层不随机撒入普通陷阱。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="region">区域定义。</param>
    /// <param name="rng">随机流。</param>
    /// <param name="sites">可放置陷阱的普通空地列表。</param>
    internal static void ScatterTraps(LevelMap map, RegionDef region, IRandomSource rng, List<GridPoint> sites)
    {
        if (region.BossDepth == map.Depth || sites.Count == 0) return;
        var pool = BuildTrapPool(region, map.TrapDefs);
        if (pool.Length == 0) return;

        int budget = 2 + (int)((rng.NextFloat() + rng.NextFloat()) * (2 + map.Depth / 5) / 2);
        budget = Math.Min(budget, sites.Count / 5);
        if (budget <= 0) return;

        int total = map.Feeling == LevelFeeling.Traps ? 5 * budget : budget;
        var available = new List<GridPoint>(sites);
        for (int i = 0; i < total && available.Count > 0; i++)
        {
            string trapId = rng.PickWeighted(pool);
            TrapDef? def = map.TrapDefs != null && map.TrapDefs.TryGet(trapId, out var td) ? td : null;
            bool avoidsHallways = def?.AvoidsHallways ?? false;

            int pickedIndex = -1;
            for (int j = 0; j < available.Count; j++)
            {
                var candidate = available[j];
                if (avoidsHallways && IsHallwayCell(map, candidate)) continue;
                pickedIndex = j;
                break;
            }
            if (pickedIndex < 0) continue;

            var p = available[pickedIndex];
            available.RemoveAt(pickedIndex);
            bool visible = i >= budget || def?.CanBeHidden == false;
            map.PlaceTrap(p, trapId, visible);
        }
    }

    /// <summary>按区域陷阱池抽取单个陷阱定义 ID。</summary>
    internal static string? PickTrapId(RegionDef region, IRandomSource rng, IDefRegistry<TrapDef>? trapDefs)
    {
        var pool = BuildTrapPool(region, trapDefs);
        return pool.Length == 0 ? null : rng.PickWeighted(pool);
    }

    private static (string Id, int Weight)[] BuildTrapPool(RegionDef region, IDefRegistry<TrapDef>? trapDefs) =>
        region.TrapPool
            .Where(e => e.Weight > 0 && (trapDefs == null || trapDefs.TryGet(e.TrapId, out _)))
            .Select(e => (e.TrapId, e.Weight))
            .ToArray();

    /// <summary>判定坐标是否处于左右或上下夹墙的单格宽走廊位置，避免召唤与羊群等机制堵死通道。</summary>
    private static bool IsHallwayCell(LevelMap map, GridPoint p)
    {
        bool blockedN = !map.Contains(p + new GridPoint(0, -1)) || !map.IsPassable(p + new GridPoint(0, -1));
        bool blockedS = !map.Contains(p + new GridPoint(0, 1)) || !map.IsPassable(p + new GridPoint(0, 1));
        bool blockedW = !map.Contains(p + new GridPoint(-1, 0)) || !map.IsPassable(p + new GridPoint(-1, 0));
        bool blockedE = !map.Contains(p + new GridPoint(1, 0)) || !map.IsPassable(p + new GridPoint(1, 0));
        return (blockedN && blockedS) || (blockedW && blockedE);
    }
}
