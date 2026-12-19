using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

/// <summary>实体状态机事件中增删组件组的配置。</summary>
public sealed record EntityGroupMutation
{
    public ImmutableList<string> ComponentGroups { get; init; } = [];
}

/// <summary>状态机事件中的加权随机分支。</summary>
public sealed record EntityRandomEventBranch
{
    public double Weight { get; init; } = 1.0;
    public EntityGroupMutation? Add { get; init; }
    public EntityGroupMutation? Remove { get; init; }
    public ImmutableList<EntityEventDef> Sequence { get; init; } = [];
    public EntityEventEmit? Emit { get; init; }
    public string? Trigger { get; init; }
    public string? PlaySound { get; init; }
    public string? Log { get; init; }
}

/// <summary>状态机触发时向外派发的玩法事件提案。</summary>
public sealed record EntityEventEmit
{
    public required string EventId { get; init; }
    public JsonElement? Payload { get; init; }
}

/// <summary>五段式实体 JSON 中 events 段的单个响应节点，支持组合、随机分支、触发子事件与轻量动作。</summary>
public sealed record EntityEventDef
{
    public EntityGroupMutation? Add { get; init; }
    public EntityGroupMutation? Remove { get; init; }
    public ImmutableList<EntityEventDef> Sequence { get; init; } = [];
    public ImmutableList<EntityRandomEventBranch> Randomize { get; init; } = [];
    public EntityEventEmit? Emit { get; init; }
    public string? Trigger { get; init; }
    public string? PlaySound { get; init; }
    public string? Log { get; init; }
}

/// <summary>
/// 五段式数据驱动实体基类：
/// 1) 顶层对象头（Id / Tags）
/// 2) 各子类 Description 静态信息
/// 3) Components 常驻组件表（map[component_id -> config]）
/// 4) ComponentGroups 组件组表（map[group_id -> map[component_id -> config]]）
/// 5) Events 状态机事件表（map[event_id -> EntityEventDef]）
/// </summary>
public abstract record EntityDef : Def
{
    public ImmutableDictionary<string, JsonElement> Components { get; init; }
        = ImmutableDictionary<string, JsonElement>.Empty;

    public ImmutableDictionary<string, ImmutableDictionary<string, JsonElement>> ComponentGroups { get; init; }
        = ImmutableDictionary<string, ImmutableDictionary<string, JsonElement>>.Empty;

    public ImmutableDictionary<string, EntityEventDef> Events { get; init; }
        = ImmutableDictionary<string, EntityEventDef>.Empty;

    /// <summary>尝试从常驻组件表中读取指定组件配置。</summary>
    public bool TryGetComponentConfig(string componentId, out JsonElement config) =>
        Components.TryGetValue(componentId, out config);
}

public sealed record HeroDescription
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public string? SpriteSheetId { get; init; }
}

public sealed record MobDescription
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public string? SpriteSheetId { get; init; }
    public string? AiType { get; init; }
}

/// <summary>投掷物与飞镖的飞行视觉参数；未配置字段均回退为原版默认表现。</summary>
public sealed record ProjectileVisualDef
{
    public static ProjectileVisualDef Default { get; } = new();
    public static ProjectileVisualDef Straight { get; } = new() { AngularSpeed = 0f };

    /// <summary>飞行角速度（度/秒）。0 表示不旋转并锁定指向飞行方向，默认 720。</summary>
    public float AngularSpeed { get; init; } = 720f;
    /// <summary>相对基准速度（240 px/s）的倍率，默认 1.0。</summary>
    public float SpeedScale { get; init; } = 1f;
    /// <summary>向右飞（0°）时使贴图头部对准正右方的顺时针校准角（度），默认 45（对应头部朝右上）。</summary>
    public float SpriteAngleOffset { get; init; } = 45f;
    /// <summary>向左飞（dx &lt; 0）时是否水平翻转并反向旋转，默认 true。</summary>
    public bool FlipLeft { get; init; } = true;
}

public sealed record ItemDescription
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string? Subcategory { get; init; }
    public string? DefaultAction { get; init; }
    public string? TargetFilter { get; init; }
    public string? SpriteSheetId { get; init; }
    public string? IconKey { get; init; }
    public string? CornerSpriteSheetId { get; init; }
    public string? CornerIconKey { get; init; }
    public bool CanDrop { get; init; } = true;
    public bool CanThrow { get; init; } = true;
    public bool CanSell { get; init; } = true;
    public bool? Identifiable { get; init; }
    public bool Identified { get; init; }
    /// <summary>合剂和秘卷共享对应普通物品的外观编号与鉴定进度。</summary>
    public string? IdentificationBaseId { get; init; }
    public bool Stackable { get; init; }
    public string? EquipSlot { get; init; }
    public int StrengthRequirement { get; init; }
    public int Tier { get; init; }
    public string? DefaultEnchantmentId { get; init; }
    public int BaseCharges { get; init; }
    public int BaseDurability { get; init; }
    public ProjectileVisualDef? Projectile { get; init; }
}

public sealed record BuffDescription
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public string? SpriteSheetId { get; init; }
    public string? IconKey { get; init; }
    public bool IsNegative { get; init; }
    public int DefaultDuration { get; init; }
    public string StackingPolicy { get; init; } = BuffPolicies.Refresh;
}

public sealed record FacilityDescription
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public bool BlocksMovement { get; init; }
    public bool BlocksVision { get; init; }
    public bool IsInteractable { get; init; }
    public string SpriteId { get; init; } = string.Empty;
    public string DefaultFrame { get; init; } = SpriteKeys.Intact;
    public string DefaultState { get; init; } = FacilityStates.Intact;
}

public sealed record EnchantmentDescription
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public string Rarity { get; init; } = EnchantmentRarities.Common;
    public bool IsCurse { get; init; }
    public string ColorHex { get; init; } = DefDefaults.EnchantmentColor;
    public double ProcChance { get; init; } = 0.25;
}

/// <summary>供五段式定义辅助解析组件配置中的常用结构。</summary>
internal static class ComponentConfigReader
{
    internal static ImmutableDictionary<string, double> ReadDoubleMap(EntityDef def, string componentId, string? nestedKey = null)
    {
        if (!def.Components.TryGetValue(componentId, out var cfg) || cfg.ValueKind != JsonValueKind.Object)
            return ImmutableDictionary<string, double>.Empty;
        var source = nestedKey == null ? cfg
            : cfg.TryGetProperty(nestedKey, out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : default;
        if (source.ValueKind != JsonValueKind.Object) return ImmutableDictionary<string, double>.Empty;
        var builder = ImmutableDictionary.CreateBuilder<string, double>(StringComparer.Ordinal);
        foreach (var prop in source.EnumerateObject())
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetDouble(out double v))
                builder[prop.Name] = v;
        return builder.ToImmutable();
    }

    internal static ImmutableDictionary<string, int> ReadIntMap(EntityDef def, string componentId, string? nestedKey = null)
    {
        if (!def.Components.TryGetValue(componentId, out var cfg) || cfg.ValueKind != JsonValueKind.Object)
            return ImmutableDictionary<string, int>.Empty;
        var source = nestedKey == null ? cfg
            : cfg.TryGetProperty(nestedKey, out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : default;
        if (source.ValueKind != JsonValueKind.Object) return ImmutableDictionary<string, int>.Empty;
        var builder = ImmutableDictionary.CreateBuilder<string, int>(StringComparer.Ordinal);
        foreach (var prop in source.EnumerateObject())
            if (prop.Value.ValueKind == JsonValueKind.Number && prop.Value.TryGetInt32(out int v))
                builder[prop.Name] = v;
        return builder.ToImmutable();
    }

    internal static ImmutableList<string> ReadStringList(EntityDef def, string componentId, string key)
    {
        if (!def.Components.TryGetValue(componentId, out var cfg) || cfg.ValueKind != JsonValueKind.Object
            || !cfg.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];
        var builder = ImmutableList.CreateBuilder<string>();
        foreach (var item in arr.EnumerateArray())
            if (item.ValueKind == JsonValueKind.String && item.GetString() is { } s)
                builder.Add(s);
        return builder.ToImmutable();
    }

    internal static ImmutableList<string?> ReadNullableStringList(EntityDef def, string componentId, string key)
    {
        if (!def.Components.TryGetValue(componentId, out var cfg) || cfg.ValueKind != JsonValueKind.Object
            || !cfg.TryGetProperty(key, out var arr) || arr.ValueKind != JsonValueKind.Array)
            return [];
        var builder = ImmutableList.CreateBuilder<string?>();
        foreach (var item in arr.EnumerateArray())
            builder.Add(item.ValueKind == JsonValueKind.String ? item.GetString() : null);
        return builder.ToImmutable();
    }

    internal static string? ReadString(EntityDef def, string componentId, string key) =>
        def.Components.TryGetValue(componentId, out var cfg) && cfg.ValueKind == JsonValueKind.Object
            && cfg.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String
            ? val.GetString() : null;

    internal static int ReadInt(EntityDef def, string componentId, string key, int fallback = 0) =>
        def.Components.TryGetValue(componentId, out var cfg) && cfg.ValueKind == JsonValueKind.Object
            && cfg.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int n)
            ? n : fallback;

    internal static int? ReadNullableInt(EntityDef def, string componentId, string key) =>
        def.Components.TryGetValue(componentId, out var cfg) && cfg.ValueKind == JsonValueKind.Object
            && cfg.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number && val.TryGetInt32(out int n)
            ? n : null;

    internal static ImmutableDictionary<string, IntrinsicValue> ReadIntrinsicMap(EntityDef def, string componentId, string? nestedKey = null)
    {
        if (!def.Components.TryGetValue(componentId, out var cfg) || cfg.ValueKind != JsonValueKind.Object)
            return ImmutableDictionary<string, IntrinsicValue>.Empty;
        var source = nestedKey == null ? cfg
            : cfg.TryGetProperty(nestedKey, out var inner) && inner.ValueKind == JsonValueKind.Object ? inner : default;
        if (source.ValueKind != JsonValueKind.Object) return ImmutableDictionary<string, IntrinsicValue>.Empty;
        var builder = ImmutableDictionary.CreateBuilder<string, IntrinsicValue>(StringComparer.Ordinal);
        foreach (var prop in source.EnumerateObject())
            builder[prop.Name] = prop.Value.Deserialize<IntrinsicValue>(DefJson.Options);
        return builder.ToImmutable();
    }

    internal static ImmutableList<IntrinsicModifier> ReadIntrinsicModifiers(EntityDef def, string componentId) =>
        def.Components.TryGetValue(componentId, out var cfg) ? ReadIntrinsicModifiersFromConfig(cfg) : [];

    internal static ImmutableList<IntrinsicModifier> ReadIntrinsicModifiersFromConfig(JsonElement cfg) =>
        cfg.ValueKind == JsonValueKind.Object && cfg.TryGetProperty("modifiers", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.Deserialize<ImmutableList<IntrinsicModifier>>(DefJson.Options) ?? []
            : [];

    internal static T? DecodeComponent<T>(EntityDef def, string componentId)
    {
        if (!def.Components.TryGetValue(componentId, out var cfg) || cfg.ValueKind != JsonValueKind.Object)
            return default;
        return cfg.Deserialize<T>(DefJson.Options);
    }
}
