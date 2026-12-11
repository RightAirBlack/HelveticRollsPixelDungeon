using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

internal static class DefinitionJson
{
    internal static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new JsonStringEnumConverter<StatOperation>(allowIntegerValues: false) },
        TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { EnforceNullability } }
    };

    private static void EnforceNullability(JsonTypeInfo type)
    {
        if (type.Kind != JsonTypeInfoKind.Object || type.Type.Assembly != typeof(Definition).Assembly) return;
        var annotations = new NullabilityInfoContext();
        foreach (var property in type.Properties)
        {
            if (property.PropertyType.IsValueType || property.AttributeProvider is not PropertyInfo info
                || property.Get is not {} get) continue;
            var annotation = annotations.Create(info);
            if (annotation.ReadState != NullabilityState.NotNull) continue;
            // .NET 8 的 JSON 反序列化不会自动检查 C# 可空标注。只检查合并后的记录，
            // 在文件加载处报告非法 null；quick_slots 的空槽及显式可空的字段仍然有效。
            var element = annotation.GenericTypeArguments.LastOrDefault();
            bool checkElements = element?.ReadState == NullabilityState.NotNull && !element.Type.IsValueType;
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
