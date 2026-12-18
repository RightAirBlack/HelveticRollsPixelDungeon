using System.Text.Json;

namespace HelveticRolls.Core.Components;

internal static class ComponentParameterExtensions
{
    internal static int Int(this JsonElement p, string key) => p.GetProperty(key).GetInt32();
    internal static double Number(this JsonElement p, string key) => p.GetProperty(key).GetDouble();
    internal static string Text(this JsonElement p, string key) => p.GetProperty(key).GetString()!;

    internal static int TryGetInt(this JsonElement p, string key, int fallback = 0) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)
            ? n : fallback;

    internal static double TryGetNumber(this JsonElement p, string key, double fallback = 0) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double n)
            ? n : fallback;

    internal static string? TryGetString(this JsonElement p, string key, string? fallback = null) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() : fallback;

    internal static bool TryGetBool(this JsonElement p, string key, bool fallback = false) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean() : fallback;
}
