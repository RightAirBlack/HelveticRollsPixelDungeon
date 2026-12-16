using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Scripting;

namespace HelveticRolls.Core.World.Generation;

/// <summary>普通房和单入口特殊房共用的局部画笔。先在独立坐标表验证整个提案，再一次性应用。</summary>
internal static class RoomPattern
{
    /// <summary>合并所有数据包后检查静态布局，确保脚本失败时有可用的回退方案。</summary>
    internal static void ValidateStatic(RoomDef def, GameDatabase? db)
    {
        ValidateSupplies(def, db, def.DefaultSupplies);
        if (def.Cells.Count == 0) return;
        int radius = def.Size / 2;
        Dictionary<GridPoint, RoomCellDef> cells = [];
        Stage(def, db, def.Cells, cells, radius, radius);
        ValidatePaths(def, db, cells, radius, radius, def.DefaultSupplies);
    }

    /// <summary>静态回退与动态提案共用物资约束。解谜房不能因脚本错误而失去必需品，且禁止投放钥匙。</summary>
    private static void ValidateSupplies(RoomDef def, GameDatabase? db, IReadOnlyList<RoomSupplyDef> supplies)
    {
        if (supplies.Count > 8 || supplies.Count > 0 && def.Pool == RoomPool.Ordinary ||
            supplies.Count == 0 && (def.Entrance == RoomEntrance.Barricade || def.Painter is RoomPainter.Minefield or RoomPainter.Gas))
            throw new InvalidDataException($"{def.Id}: Invalid number of room supplies.");
        foreach (var s in supplies)
            if (s == null || string.IsNullOrWhiteSpace(s.ItemId) || s.Quantity is < 1 or > 999 || IsKeyItem(s.ItemId) ||
                db != null && (!db.Items.TryGet(s.ItemId, out var item) || item.IsDeveloper || s.Quantity > 1 && !item.Stackable))
                throw new InvalidDataException($"{def.Id}: Invalid room supply or quantity.");
    }

    private static bool IsKeyItem(string id) => id is BaseItemIds.IronKey or BaseItemIds.GoldenKey
        or BaseItemIds.CrystalKey or BaseItemIds.SkeletonKey;

    /// <summary>普通房保护外围一圈。特殊房将入口旋转到局部负 Y 方向，脚本无法写入外墙或门格。</summary>
    internal static IReadOnlyList<RoomSupplyDef> Paint(RoomCatalog catalog, LevelMap map, RoomDef def, GridRect room, GridPoint? door,
        IDefRegistry<FacilityDef>? facilities, IRandomSource rng)
    {
        int rx = room.Width / 2 - (door == null ? 1 : 0);
        int ry = room.Height / 2 - (door == null ? 1 : 0);
        var axis = door is {} entry ? room.Center - entry : default;
        var forward = new GridPoint(Math.Sign(axis.X), Math.Sign(axis.Y));
        GridPoint World(GridPoint p) => door == null ? room.Center + p : room.Center
            + new GridPoint(forward.X*p.Y - forward.Y*p.X, forward.Y*p.Y + forward.X*p.X);

        void ValidateWorld(Dictionary<GridPoint, RoomCellDef> candidate)
        {
            foreach (var local in candidate.Keys)
            {
                var p = World(local);
                bool inOrdinaryMargin = door == null && (p.X <= room.X || p.X >= room.RightExclusive - 1
                    || p.Y <= room.Y || p.Y >= room.BottomExclusive - 1);
                if (!room.Contains(p) || inOrdinaryMargin || map[p] != TerrainType.Floor || map.HasFacilityAt(p))
                    throw new InvalidDataException($"{def.Id}: Occupied room cell {p}.");
            }
        }

        var supplies = def.DefaultSupplies;
        var planned = def.Cells.ToDictionary(c => new GridPoint(c.X, c.Y));
        if (def.ScriptId != null && catalog.Scripts is {} host)
        {
            try
            {
                string feeling = JsonNamingPolicy.SnakeCaseLower.ConvertName(map.Feeling.ToString());
                var dto = new RoomPaintDto(def.Id, map.RegionId, map.Depth, rx*2+1, ry*2+1, door.HasValue,
                    rng.NextInt(int.MaxValue), feeling, def.Params);
                if (host.PaintRoom(def, dto) is {} changes)
                {
                    if (def.Painter != RoomPainter.Pattern && changes.Cells.Count != 0)
                        throw new InvalidDataException($"{def.Id}: Native painters only accept supplies.");
                    var proposed = changes.Supplies ?? supplies;
                    ValidateSupplies(def, catalog.Database, proposed);
                    Stage(def, catalog.Database, changes.Cells, planned, rx, ry);
                    ValidatePaths(def, catalog.Database, planned, rx, ry, proposed);
                    ValidateWorld(planned);
                    supplies = proposed;
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                host.ReportRoomError(def, ex);
                planned = def.Cells.ToDictionary(c => new GridPoint(c.X, c.Y));
            }
        }

        ValidateWorld(planned);

        foreach (var (local, cell) in planned)
        {
            var p = World(local);
            if (cell.Tile is {} tile)
            {
                map[p] = tile;
                if (tile == TerrainType.Chasm && supplies.Any(s => s.ItemId == BaseItemIds.PotionLevitation))
                    map.BridgedPits.Add(p);
            }
            if (cell.Trap is {} trap)
            {
                map[p] = cell.Hidden ? TerrainType.TrapHidden : TerrainType.TrapVisible;
                map.RoomTraps[p] = trap;
            }
            else if (cell.FacilityId is {} id)
            {
                if (facilities != null && facilities.TryGet(id, out var definition))
                    map.AddFacility(new($"room-{map.Depth}-{p.X}-{p.Y}", definition, p));
            }
            else if (cell.MobId is {} mob) map.RoomMobs.Add((p, mob));
            else if (cell.HasLoot)
                map.RoomDrops.Add(new(p, cell.ItemId, cell.EffectiveChestState, cell.PrizeCategory,
                    Quantity: cell.Quantity, Quality: cell.Quality));
            map.ReservedRoomCells.Add(p);
        }
        if (door == null && def.PreserveFloor)
        {
            for (int y = -ry; y <= ry; y++)
                for (int x = -rx; x <= rx; x++)
                {
                    var p = World(new GridPoint(x, y));
                    if (room.Contains(p) && p.X > room.X && p.X < room.RightExclusive - 1
                        && p.Y > room.Y && p.Y < room.BottomExclusive - 1)
                        map.ReservedRoomCells.Add(p);
                }
        }
        return supplies;
    }

    /// <summary>脚本可以替换静态格，但同一批次不能重复写入。局部坐标在变换前检查，防止溢出。</summary>
    private static void Stage(RoomDef def, GameDatabase? db, IEnumerable<RoomCellDef> cells,
        Dictionary<GridPoint, RoomCellDef> planned, int rx, int ry)
    {
        HashSet<GridPoint> seen = [];
        foreach (var cell in cells)
        {
            if (cell == null) throw new InvalidDataException($"{def.Id}: Null room cell.");
            cell.Validate(rx, ry);
            var p = new GridPoint(cell.X, cell.Y);
            if (!seen.Add(p)) throw new InvalidDataException($"{def.Id}: Duplicate room cell {p}.");
            if (cell.FacilityId is {} facility && (facility is BaseFacilityIds.Door or BaseFacilityIds.Chest
                || db != null && !db.Facilities.TryGet(facility, out _)))
                throw new InvalidDataException($"{def.Id}: Invalid facility {facility}.");
            if (cell.ItemId is {} item && (IsKeyItem(item) || db != null && (!db.Items.TryGet(item, out var value)
                || value.IsDeveloper || cell.Quantity > 1 && !value.Stackable)))
                throw new InvalidDataException($"{def.Id}: Invalid item or quantity at {p}.");
            if (db != null)
            {
                if (cell.MobId is {} mob && (!db.Mobs.TryGet(mob, out var actor) || actor.Tags.Contains(DefTags.Boss)))
                    throw new InvalidDataException($"{def.Id}: Invalid mob {mob}.");
            }
            planned[p] = cell;
        }
    }

    /// <summary>普通房外圈保留通道。容器与阻挡设施按占位计算，所有地面必须互通，且英雄能走到每个交互点旁边。</summary>
    private static void ValidatePaths(RoomDef def, GameDatabase? db, Dictionary<GridPoint, RoomCellDef> planned, int rx, int ry,
        IReadOnlyList<RoomSupplyDef> supplies)
    {
        bool BlocksFacility(RoomCellDef c) => c.FacilityId != null
            && (db == null || !db.Facilities.TryGet(c.FacilityId, out var f) || f.BlocksMovement);
        if (def.Pool == RoomPool.Ordinary) { rx++; ry++; }
        var room = new GridRect(-rx, -ry, rx * 2 + 1, ry * 2 + 1);
        bool flying = supplies.Any(s => s.ItemId == BaseItemIds.PotionLevitation);
        bool Open(GridPoint p) => !planned.TryGetValue(p, out var c) ||
            !c.HasContainer && !BlocksFacility(c) && ((c.Tile?.IsPassable() ?? true) || flying && c.Tile == TerrainType.Chasm);
        if (def.Pool == RoomPool.Pit && planned.TryGetValue(default, out var center)
            && (!Open(default) || center.Trap.HasValue || center.MobId != null))
            throw new InvalidDataException($"{def.Id}: Keep the center of the pit passable and clear for landing.");
        var start = new GridPoint(0, -ry);
        if (!Open(start)) throw new InvalidDataException($"{def.Id}: Blocked entrance.");
        HashSet<GridPoint> seen = [start];
        Queue<GridPoint> queue = new(seen);
        while (queue.TryDequeue(out var here))
            foreach (var q in here.Neighbors4())
                if (room.Contains(q) && Open(q) && seen.Add(q)) queue.Enqueue(q);
        if (room.Points().Any(p => Open(p) && !seen.Contains(p)) ||
            planned.Any(pair => (pair.Value.HasContainer || BlocksFacility(pair.Value))
                && !pair.Key.Neighbors4().Any(seen.Contains)))
            throw new InvalidDataException($"{def.Id}: Inaccessible room contents.");
    }
}
