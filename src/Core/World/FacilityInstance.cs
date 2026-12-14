using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.World;

public sealed class FacilityInstance
{
    public FacilityInstance(string id, FacilityDef def, GridPoint position, string? state = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(def);
        Id = id;
        Def = def;
        Position = position;
        State = state ?? def.DefaultState;
        ArgumentException.ThrowIfNullOrWhiteSpace(State);
    }

    public string Id { get; }
    public FacilityDef Def { get; }
    public GridPoint Position { get; }
    public string State { get; internal set; }
    public bool IsChest => Def.Id == BaseFacilityIds.Chest;
    public string? MimicId { get; internal init; }
    internal List<ItemInstance>? Contents { get; init; }
    public string? CrystalCategory => IsChest && State == FacilityStates.Crystal
        ? Contents?.FirstOrDefault()?.Def.Category : null;
    public Dictionary<string, object?> CustomState { get; } = new(StringComparer.Ordinal);
    internal LevelMap? Map { get; set; }
    private FacilityStateDef? Overrides => Def.States.GetValueOrDefault(State);
    public bool IsBlockingMovement => Overrides?.BlocksMovement ?? Def.BlocksMovement;
    public bool IsBlockingVision => Overrides?.BlocksVision ?? Def.BlocksVision;
    public string ActiveSpriteId => Overrides?.SpriteId ?? Def.SpriteId;
    public string ActiveFrame => Overrides?.Frame ?? Def.DefaultFrame;

    public bool IsDoor => Def.Tags.Contains(DefTags.Door, StringComparer.OrdinalIgnoreCase)
        || Def.Id.Contains(DefIdPatterns.Door, StringComparison.OrdinalIgnoreCase);

    /// <summary>显式侧门状态优先，普通门根据南北两格的墙体判断朝向。</summary>
    public bool IsSidewaysDoor => IsDoor && (State.StartsWith(FacilityStates.SidewaysPrefix, StringComparison.Ordinal)
        || Map != null && WallAt(Position.Y - 1) && WallAt(Position.Y + 1));

    private bool WallAt(int y)
    {
        var point = new GridPoint(Position.X, y);
        return !Map!.Contains(point) || Map.GroundAt(point) == TerrainType.Wall;
    }

    /// <summary>先按门的朝向选择状态帧，再应用当前区域的设施图集替换。</summary>
    /// <param name="theme">本层地形图集。</param>
    /// <returns>最终图集 ID 与帧 ID。</returns>
    public (string SpriteId, string Frame) ResolveVisual(SpriteSheetDef theme)
    {
        var side = IsSidewaysDoor && !State.StartsWith(FacilityStates.SidewaysPrefix, StringComparison.Ordinal)
            ? Def.States.GetValueOrDefault(FacilityStates.SidewaysPrefix + State) : null;
        return (theme.ResolveFacilitySprite(side?.SpriteId ?? ActiveSpriteId), side?.Frame ?? ActiveFrame);
    }
}
