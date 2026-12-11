using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World;

public sealed class FacilityInstance
{
    public FacilityInstance(string id, FacilityDefinition definition, GridPoint position, string? state = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(definition);
        Id = id;
        Definition = definition;
        Position = position;
        State = state ?? definition.DefaultState;
        ArgumentException.ThrowIfNullOrWhiteSpace(State);
    }

    public string Id { get; }
    public FacilityDefinition Definition { get; }
    public GridPoint Position { get; }
    public string State { get; internal set; }
    public Dictionary<string, object?> CustomState { get; } = new(StringComparer.Ordinal);
    internal LevelMap? Map { get; set; }
    private FacilityStateDefinition? Overrides => Definition.States.GetValueOrDefault(State);
    public bool IsBlockingMovement => Overrides?.BlocksMovement ?? Definition.BlocksMovement;
    public bool IsBlockingVision => Overrides?.BlocksVision ?? Definition.BlocksVision;
    public string ActiveSpriteId => Overrides?.SpriteId ?? Definition.SpriteId;
    public string ActiveFrame => Overrides?.Frame ?? Definition.DefaultFrame;
}
