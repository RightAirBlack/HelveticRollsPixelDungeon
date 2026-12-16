using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Data;

public enum RoomPool { Ordinary, Equipment, Consumable, Secret, Laboratory, Pit }
public enum RoomPainter { Pattern, Plain, Water, Grass, Guard, Store, Armory, Gas, Maze, Minefield, Well, Vault }
public enum RoomEntrance { Normal, Iron, Barricade }

/// <summary>房间定义独立于地牢拓扑。普通房由布局决定实际尺寸，特殊房按 Size 预留净空。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RoomDef : Def
{
    public required RoomPool Pool { get; init; }
    public RoomPainter Painter { get; init; }
    private readonly int? _size;
    public int Size
    {
        get => _size ?? (Pool == RoomPool.Ordinary && Painter == RoomPainter.Pattern ? 3 : 7);
        init => _size = value;
    }
    public int Weight { get; init; } = 1;
    public int MinDepth { get; init; } = 1;
    public int MaxDepth { get; init; } = int.MaxValue;
    public ImmutableList<string> Regions { get; init; } = [];
    public string? ExclusiveGroup { get; init; }
    public RoomEntrance Entrance { get; init; }
    public string? SupplyId { get; init; }
    public ImmutableList<RoomSupplyDef> Supplies { get; init; } = [];
    [JsonIgnore]
    internal ImmutableList<RoomSupplyDef> DefaultSupplies => SupplyId == null ? Supplies : [new() { ItemId = SupplyId }];
    public string? ScriptId { get; init; }
    public JsonElement? Params { get; init; }
    public bool PreserveFloor { get; init; }
    public ImmutableList<RoomCellDef> Cells { get; init; } = [];
    public ImmutableList<MinefieldDef> Minefields { get; init; } = [];

    internal bool Eligible(string regionId, int depth) => Weight > 0 && depth >= MinDepth && depth <= MaxDepth
        && (Regions.Count == 0 || Regions.Contains(regionId));

    /// <summary>只允许布局能容纳的尺寸。内建绘制器有固定几何要求，自定义画笔使用独立的局部坐标。</summary>
    internal void Validate()
    {
        if (MinDepth < 1 || MaxDepth < MinDepth || Weight is < 0 or > 10000 ||
            Size is < 3 or > 13 || Size % 2 == 0 || Cells.Count > Size * Size)
            throw new InvalidDataException($"{Id}: Invalid room size, depth range, weight or cell count.");
        if (Painter != RoomPainter.Pattern && Pool == RoomPool.Ordinary && ScriptId != null)
            throw new InvalidDataException($"{Id}: Native ordinary painters do not support script_id.");
        if (Painter != RoomPainter.Pattern && Cells.Count > 0)
            throw new InvalidDataException($"{Id}: Custom cells require a pattern painter.");
        if (SupplyId != null && Supplies.Count != 0)
            throw new InvalidDataException($"{Id}: Choose either supply_id or supplies.");
        if (Painter != RoomPainter.Pattern && Pool != RoomPool.Ordinary && Size != (Painter == RoomPainter.Maze ? 13 : 7))
            throw new InvalidDataException($"{Id}: Unsupported size for native painter {Painter}.");
        bool allowed = Painter switch
        {
            RoomPainter.Pattern => true,
            RoomPainter.Plain or RoomPainter.Water or RoomPainter.Grass or RoomPainter.Guard => Pool == RoomPool.Ordinary,
            RoomPainter.Maze => Pool == RoomPool.Secret,
            _ => Pool is RoomPool.Equipment or RoomPool.Consumable
        };
        if (!allowed ||
            Entrance != RoomEntrance.Normal && (Pool is RoomPool.Ordinary or RoomPool.Secret or RoomPool.Pit ||
                Painter is RoomPainter.Well or RoomPainter.Vault))
            throw new InvalidDataException($"{Id}: Incompatible room pool, entrance or painter.");
        if (Painter == RoomPainter.Minefield)
        {
            if (Minefields.Count(m => m.RegionId == null) != 1 ||
                Minefields.DistinctBy(m => m.RegionId).Count() != Minefields.Count ||
                Minefields.Any(m => m.Traps.Contains(RoomTrap.Vent) || m.Traps.Count == 0 && !m.Chasm))
                throw new InvalidDataException($"{Id}: Invalid minefield variants, default or supply.");
        }
        else if (Minefields.Count > 0)
            throw new InvalidDataException($"{Id}: Minefield variants require the minefield painter.");
        if (ScriptId != null && string.IsNullOrWhiteSpace(ScriptId))
            throw new InvalidDataException($"{Id}: Empty room script ID.");
    }
}

/// <summary>每条需求独占普通区的一个可达格。可选容器始终为无锁真箱。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RoomSupplyDef
{
    public required string ItemId { get; init; }
    public int Quantity { get; init; } = 1;
    public bool Chest { get; init; }
}

/// <summary>画笔返回的完整提案。省略补给时沿用静态定义，显式列表替换静态补给。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record RoomPaintDef
{
    public ImmutableList<RoomCellDef> Cells { get; init; } = [];
    public ImmutableList<RoomSupplyDef>? Supplies { get; init; }
}

/// <summary>陷阱房按区域从候选机关中等概率抽一种。裂隙可作为额外候选，未指定区域的条目用于兜底。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MinefieldDef
{
    public string? RegionId { get; init; }
    public ImmutableList<RoomTrap> Traps { get; init; } = [];
    public bool Chasm { get; init; }
}

/// <summary>支持底层地形与单一项表层内容叠加。坐标相对房心，特殊房的正 Y 轴从门指向房内。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RoomCellDef
{
    public required int X { get; init; }
    public required int Y { get; init; }
    public TerrainType? Tile { get; init; }
    public RoomTrap? Trap { get; init; }
    public bool Hidden { get; init; }
    public string? ItemId { get; init; }
    public bool RandomLoot { get; init; }
    public string? PrizeCategory { get; init; }
    public bool Quality { get; init; }
    public int Quantity { get; init; } = 1;
    public bool Chest { get; init; }
    public string? ChestState { get; init; }
    public string? FacilityId { get; init; }
    public string? MobId { get; init; }

    [JsonIgnore]
    internal string? EffectiveChestState => ChestState ?? (Chest ? FacilityStates.Closed : null);
    [JsonIgnore]
    internal bool HasContainer => EffectiveChestState != null;
    [JsonIgnore]
    internal bool HasLoot => ItemId != null || RandomLoot || PrizeCategory != null;

    internal void Validate(int halfWidth, int halfHeight)
    {
        int contentKinds = (Trap.HasValue ? 1 : 0) + (ItemId != null ? 1 : 0) + (RandomLoot ? 1 : 0)
            + (PrizeCategory != null ? 1 : 0) + (FacilityId != null ? 1 : 0) + (MobId != null ? 1 : 0);
        bool validTile = Tile is null or TerrainType.Floor or TerrainType.Grass or TerrainType.HighGrass or TerrainType.Water
            or TerrainType.Wall or TerrainType.Statue or TerrainType.Chasm or TerrainType.WoodenBridge
            or TerrainType.DeepWater or TerrainType.CellFloor or TerrainType.Cage;
        bool validPrize = PrizeCategory is null or ItemCategories.Weapon or ItemCategories.Armor
            or ItemCategories.Missile or ItemCategories.Wand or ItemCategories.Ring or ItemCategories.Artifact;
        bool validChest = ChestState is null or FacilityStates.Closed or FacilityStates.Remains
            or FacilityStates.Locked or FacilityStates.Crystal;
        bool tileConflict = Tile.HasValue && contentKinds > 0 && (!Tile.Value.IsPassable()
            || Trap.HasValue && Tile.Value is not (TerrainType.Floor or TerrainType.Grass or TerrainType.HighGrass or TerrainType.CellFloor));
        if (X < -halfWidth || X > halfWidth || Y < -halfHeight || Y > halfHeight ||
            (!Tile.HasValue && contentKinds == 0) || contentKinds > 1 || !validTile || !validPrize || !validChest || tileConflict ||
            Quantity is < 1 or > 999 || Quantity != 1 && ItemId == null || Hidden && Trap == null ||
            Quality && PrizeCategory == null && !RandomLoot || HasContainer && !HasLoot || Trap == RoomTrap.Vent)
            throw new InvalidDataException($"Invalid room cell at ({X}, {Y}).");
    }
}
