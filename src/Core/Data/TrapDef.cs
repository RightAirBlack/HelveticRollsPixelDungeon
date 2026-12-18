using System.Text.Json;
using System.Text.Json.Serialization;

namespace HelveticRolls.Core.Data;

/// <summary>陷阱定义：由数据包驱动外观、音效、触发规则、内置行为与可选脚本钩子。</summary>
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record TrapDef : NamedDef
{
    public required string Behavior { get; init; }
    public bool CanBeHidden { get; init; } = true;
    public bool CanBeSearched { get; init; } = true;
    public bool DisarmedByActivation { get; init; } = true;
    public bool AvoidsHallways { get; init; }
    public bool TriggersOnItem { get; init; } = true;
    public bool IsHazard { get; init; } = true;
    public string SpriteSheetId { get; init; } = BaseVisualIds.TerrainFeatures;
    public string ActiveFrame { get; init; } = SpriteKeys.Trap;
    public string SpentFrame { get; init; } = SpriteKeys.SpentTrap;
    public string? SoundId { get; init; }
    public float? SoundPitch { get; init; }
    public string? SecondarySoundId { get; init; }
    public string? VisualColor { get; init; }
    public string? ScriptId { get; init; }
    public JsonElement? Params { get; init; }

    /// <summary>校验陷阱定义的字段合法性，阻止无效行为类型或损坏的外观/音效参数进入运行时。</summary>
    internal void Validate()
    {
        if (!TrapBehaviors.IsValid(Behavior))
            throw new InvalidDataException($"{Id}: Unsupported trap behavior '{Behavior}'.");
        if (string.IsNullOrWhiteSpace(SpriteSheetId) || string.IsNullOrWhiteSpace(ActiveFrame)
            || string.IsNullOrWhiteSpace(SpentFrame))
            throw new InvalidDataException($"{Id}: Trap sprite sheet and frame names cannot be empty.");
        if (SoundPitch is { } pitch && (!float.IsFinite(pitch) || pitch < 0.25f || pitch > 4f))
            throw new InvalidDataException($"{Id}: Trap sound_pitch must be finite and in [0.25, 4].");
        if (Behavior == TrapBehaviors.Script && string.IsNullOrWhiteSpace(ScriptId))
            throw new InvalidDataException($"{Id}: Script trap behavior requires a non-empty script_id.");
        if (ScriptId != null && string.IsNullOrWhiteSpace(ScriptId))
            throw new InvalidDataException($"{Id}: Empty trap script_id.");
        if (Params is { ValueKind: not JsonValueKind.Object })
            throw new InvalidDataException($"{Id}: Trap params must be a JSON object when specified.");
    }
}
