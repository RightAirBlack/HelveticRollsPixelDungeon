using System.Text.Json;

namespace HelveticRolls.Core.Scripting;

/// <summary>传给 Mod 陷阱脚本钩子的只读上下文快照，不暴露可变领域对象或 Godot 节点。</summary>
internal sealed record TrapTriggerDto(
    string TrapId,
    int X,
    int Y,
    int Depth,
    string TriggerKind,
    int? TriggerActorId,
    bool IsVisible,
    JsonElement? Params);
