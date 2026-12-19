using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

/// <summary>显式标记允许空槽的集合，避免移动端反射将可空泛型参数误判为非空。</summary>
[AttributeUsage(AttributeTargets.Property)]
internal sealed class AllowNullElementsAttribute : Attribute;

/// <summary>统一数据包的 JSON 字段命名、属性运算枚举格式和引用类型空值校验。</summary>
internal static class DefJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters =
        {
            new JsonStringEnumConverter<StatOperation>(allowIntegerValues: false),
            new JsonStringEnumConverter<IntrinsicValueType>(allowIntegerValues: false),
            new JsonStringEnumConverter<IntrinsicOperation>(allowIntegerValues: false),
            new JsonStringEnumConverter<RoomPool>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false),
            new JsonStringEnumConverter<RoomEntrance>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false),
            new JsonStringEnumConverter<RoomPainter>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false),
            new JsonStringEnumConverter<World.TerrainType>(JsonNamingPolicy.SnakeCaseLower, allowIntegerValues: false)
        },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { EnforceNullability } }
    };

    /// <summary>在反序列化后按 C# 可空标注检查属性、集合元素和字典值，允许快捷栏等集合保留空槽。</summary>
    /// <param name="type">待配置反序列化回调的类型元数据。</param>
    private static void EnforceNullability(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object || type.Type.Assembly != typeof(Def).Assembly) return;
        var annotations = new NullabilityInfoContext();
        foreach (var property in type.Properties)
        {
            if (property.PropertyType.IsValueType || property.AttributeProvider is not PropertyInfo info
                || property.Get is not {} get) continue;
            var annotation = annotations.Create(info);
            if (annotation.ReadState != NullabilityState.NotNull) continue;
            var element = annotation.GenericTypeArguments.LastOrDefault();
            bool checkElements = element?.ReadState == NullabilityState.NotNull && !element.Type.IsValueType
                && !info.IsDefined(typeof(AllowNullElementsAttribute), false);
            type.OnDeserialized += instance =>
            {
                object value = get(instance) ?? throw new JsonException($"Field {property.Name} cannot be null.");
                if (!checkElements) return;
                var entries = value is IDictionary dictionary ? dictionary.Values : (IEnumerable)value;
                foreach (var entry in entries)
                    if (entry is null) throw new JsonException($"Field {property.Name} cannot contain null elements.");
            };
        }
    }
}
