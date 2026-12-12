using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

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
    public Dictionary<string, object?> CustomState { get; } = new(StringComparer.Ordinal);
    internal LevelMap? Map { get; set; }
    private FacilityStateDef? Overrides => Def.States.GetValueOrDefault(State);
    public bool IsBlockingMovement => Overrides?.BlocksMovement ?? Def.BlocksMovement;
    public bool IsBlockingVision => Overrides?.BlocksVision ?? Def.BlocksVision;
    public string ActiveSpriteId => Overrides?.SpriteId ?? Def.SpriteId;
    public string ActiveFrame => Overrides?.Frame ?? Def.DefaultFrame;
}
