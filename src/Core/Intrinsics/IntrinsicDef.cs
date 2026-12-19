using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Intrinsics;

/// <summary>内在能力的值类型。</summary>
public enum IntrinsicValueType { Bool, Int, Enum }

/// <summary>内在能力修改器操作。</summary>
public enum IntrinsicOperation { Grant, Revoke, Add, Override }

/// <summary>承载布尔、整数或枚举字符串的内在能力值，JSON 直接映射为原生标量。</summary>
[JsonConverter(typeof(IntrinsicValueJsonConverter))]
public readonly record struct IntrinsicValue
{
    public IntrinsicValueType Kind { get; init; }
    public bool BoolValue { get; init; }
    public int IntValue { get; init; }
    public string? EnumValue { get; init; }

    public static IntrinsicValue FromBool(bool value) => new()
    {
        Kind = IntrinsicValueType.Bool,
        BoolValue = value
    };

    public static IntrinsicValue FromInt(int value) => new()
    {
        Kind = IntrinsicValueType.Int,
        IntValue = value
    };

    public static IntrinsicValue FromEnum(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return new()
        {
            Kind = IntrinsicValueType.Enum,
            EnumValue = value
        };
    }

    public override string ToString() => Kind switch
    {
        IntrinsicValueType.Bool => BoolValue ? "true" : "false",
        IntrinsicValueType.Int => IntValue.ToString(),
        IntrinsicValueType.Enum => EnumValue ?? string.Empty,
        _ => string.Empty
    };
}

/// <summary>将 <see cref="IntrinsicValue"/> 与 JSON 原生布尔/整数/字符串互相转换。</summary>
public sealed class IntrinsicValueJsonConverter : JsonConverter<IntrinsicValue>
{
    public override IntrinsicValue Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.True => IntrinsicValue.FromBool(true),
            JsonTokenType.False => IntrinsicValue.FromBool(false),
            JsonTokenType.Number when reader.TryGetInt32(out int intVal) => IntrinsicValue.FromInt(intVal),
            JsonTokenType.String when reader.GetString() is { } str && !string.IsNullOrWhiteSpace(str) => IntrinsicValue.FromEnum(str),
            _ => throw new JsonException($"Expected a boolean, 32-bit integer, or non-empty string for IntrinsicValue, got {reader.TokenType}.")
        };

    public override void Write(Utf8JsonWriter writer, IntrinsicValue value, JsonSerializerOptions options)
    {
        switch (value.Kind)
        {
            case IntrinsicValueType.Bool:
                writer.WriteBooleanValue(value.BoolValue);
                break;
            case IntrinsicValueType.Int:
                writer.WriteNumberValue(value.IntValue);
                break;
            case IntrinsicValueType.Enum:
                writer.WriteStringValue(value.EnumValue ?? string.Empty);
                break;
            default:
                throw new JsonException($"Unsupported IntrinsicValue kind: {value.Kind}.");
        }
    }
}

/// <summary>角色内在能力（Intrinsic）元数据定义，注册于 <c>data/*/intrinsics/</c>。</summary>
public sealed record IntrinsicDef : Def
{
    public string NameKey { get; init; } = string.Empty;
    public string Category { get; init; } = IntrinsicCategories.Mobility;
    public IntrinsicValueType ValueType { get; init; } = IntrinsicValueType.Bool;
    public IntrinsicValue DefaultValue { get; init; } = IntrinsicValue.FromBool(false);
    public int? MinValue { get; init; }
    public int? MaxValue { get; init; }
    public ImmutableList<string> AllowedValues { get; init; } = [];
    public bool ShowInUi { get; init; } = true;
    public bool HideWhenDefault { get; init; } = true;
}

/// <summary>内在能力修改器；JSON 配置中可省略 <see cref="SourceId"/>，挂载时由来源方填充。</summary>
public sealed record IntrinsicModifier
{
    public string SourceId { get; init; } = string.Empty;
    public required string IntrinsicId { get; init; }
    public required IntrinsicOperation Operation { get; init; }
    public IntrinsicValue? Value { get; init; }
    public int Priority { get; init; }
}
