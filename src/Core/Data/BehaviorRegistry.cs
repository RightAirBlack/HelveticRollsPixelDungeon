using System.Text.Json;

namespace HelveticRolls.Core.Data;

/// <summary>Trigger 可指定 use/equip/hit 等调用时机；行为参数由对应处理器解释。</summary>
public sealed record BehaviorBinding(string BehaviorId, JsonElement? Params = null, string? Trigger = null);
