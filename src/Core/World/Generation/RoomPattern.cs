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
        if (db != null && def.SupplyId is {} supply &&
            (!db.Items.TryGet(supply, out var item) || item.IsDeveloper))
            throw new InvalidDataException($"{def.Id}: Invalid room supply {supply}.");
        if (def.Cells.Count == 0) return;
        int radius = def.Size / 2;
        Dictionary<GridPoint, RoomCellDef> cells = [];
        Stage(def, db, def.Cells, cells, radius, radius);
        ValidatePaths(def, cells, radius, radius);
    }

    /// <summary>普通房保护外围一圈。特殊房将入口旋转到局部负 Y 方向，脚本无法写入外墙或门格。</summary>
    internal static void Paint(RoomCatalog catalog, LevelMap map, RoomDef def, GridRect room, GridPoint? door,
        IDefRegistry<FacilityDef>? facilities, IRandomSource rng)
    {
        int rx = room.Width / 2 - (door == null ? 1 : 0);
        int ry = room.Height / 2 - (door == null ? 1 : 0);
        var axis = door is {} entry ? room.Center - entry : default;
        var forward = new GridPoint(Math.Sign(axis.X), Math.Sign(axis.Y));
        GridPoint World(GridPoint p) => door == null ? room.Center + p : room.Center
            + new GridPoint(forward.X*p.Y - forward.Y*p.X, forward.Y*p.Y + forward.X*p.X);

        var planned = def.Cells.ToDictionary(c => new GridPoint(c.X, c.Y));
        if (def.ScriptId != null && catalog.Scripts is {} host)
        {
            try
            {
                var dto = new RoomPaintDto(def.Id, map.RegionId, map.Depth, rx*2+1, ry*2+1, door.HasValue,
                    rng.NextInt(int.MaxValue), def.Params);
                if (host.PaintRoom(def, dto) is {} changes)
                {
                    Stage(def, catalog.Database, changes, planned, rx, ry);
                    ValidatePaths(def, planned, rx, ry);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or JsonException)
            {
                host.ReportRoomError(def, ex);
                planned = def.Cells.ToDictionary(c => new GridPoint(c.X, c.Y));
            }
        }

        foreach (var local in planned.Keys)
        {
            var p = World(local);
            if (!room.Contains(p) || map[p] != TerrainType.Floor || map.HasFacilityAt(p))
                throw new InvalidDataException($"{def.Id}: Occupied room cell {p}.");
        }

        foreach (var (local, cell) in planned)
        {
            var p = World(local);
            if (cell.Tile is {} tile) map[p] = tile;
            else if (cell.Trap is {} trap)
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
            else map.RoomDrops.Add(new(p, cell.ItemId, cell.Chest ? FacilityStates.Closed : null, Quantity: cell.Quantity));
            map.ReservedRoomCells.Add(p);
        }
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
            if (db != null)
            {
                if (cell.ItemId is {} item && (!db.Items.TryGet(item, out var value) || value.IsDeveloper
                    || cell.Quantity > 1 && !value.Stackable))
                    throw new InvalidDataException($"{def.Id}: Invalid item or quantity at {p}.");
                if (cell.MobId is {} mob && (!db.Mobs.TryGet(mob, out var actor) || actor.Tags.Contains(DefTags.Boss)))
                    throw new InvalidDataException($"{def.Id}: Invalid mob {mob}.");
            }
            planned[p] = cell;
        }
    }

    /// <summary>普通房外圈保留通道。箱子和设施按占位计算，所有地面必须互通，且英雄能走到每个交互点旁边。</summary>
    private static void ValidatePaths(RoomDef def, Dictionary<GridPoint, RoomCellDef> planned, int rx, int ry)
    {
        if (def.Pool == RoomPool.Pit && planned.ContainsKey(default))
            throw new InvalidDataException($"{def.Id}: Keep the center of the pit empty for landing.");
        if (def.Pool == RoomPool.Ordinary) { rx++; ry++; }
        var room = new GridRect(-rx, -ry, rx * 2 + 1, ry * 2 + 1);
        bool Open(GridPoint p) => !planned.TryGetValue(p, out var c) ||
            !c.Chest && c.FacilityId == null && (c.Tile?.IsPassable() ?? true);
        var start = new GridPoint(0, -ry);
        if (!Open(start)) throw new InvalidDataException($"{def.Id}: Blocked entrance.");
        HashSet<GridPoint> seen = [start];
        Queue<GridPoint> queue = new(seen);
        while (queue.TryDequeue(out var here))
            foreach (var q in here.Neighbors4())
                if (room.Contains(q) && Open(q) && seen.Add(q)) queue.Enqueue(q);
        if (room.Points().Any(p => Open(p) && !seen.Contains(p)) ||
            planned.Any(pair => (pair.Value.Chest || pair.Value.FacilityId != null)
                && !pair.Key.Neighbors4().Any(seen.Contains)))
            throw new InvalidDataException($"{def.Id}: Inaccessible room contents.");
    }
}
