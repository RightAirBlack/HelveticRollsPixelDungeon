using System.Text.Json;

namespace HelveticRolls.Core.Components;

/// <summary>
/// 实体持久化黑板（Blackboard）：供无状态组件共享与持久化标量记忆（如充能层数、冷却、已触发标记等），
/// 严格限制仅存安全标量（bool / int / long / double / string），防止复杂可变对象跨脚本边界泄漏或污染存档。
/// </summary>
public sealed class EntityBlackboard
{
    private readonly Dictionary<string, JsonElement> _values = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, JsonElement> Snapshot => _values;

    public bool Contains(string key) => _values.ContainsKey(key);

    public bool Remove(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        return _values.Remove(key);
    }

    public void Clear() => _values.Clear();

    public void SetBool(string key, bool value) => SetRaw(key, JsonSerializer.SerializeToElement(value));

    public void SetInt(string key, int value) => SetRaw(key, JsonSerializer.SerializeToElement(value));

    public void SetLong(string key, long value) => SetRaw(key, JsonSerializer.SerializeToElement(value));

    public void SetDouble(string key, double value)
    {
        if (!double.IsFinite(value)) throw new ArgumentException("Blackboard numbers must be finite.", nameof(value));
        SetRaw(key, JsonSerializer.SerializeToElement(value));
    }

    public void SetString(string key, string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        SetRaw(key, JsonSerializer.SerializeToElement(value));
    }

    /// <summary>写入经过校验的 JSON 标量（用于脚本或反序列化透传）。</summary>
    public void SetScalarJson(string key, JsonElement value)
    {
        if (value.ValueKind is not (JsonValueKind.True or JsonValueKind.False or JsonValueKind.Number or JsonValueKind.String))
            throw new ArgumentException("Blackboard only accepts scalar values (boolean, finite number, string).", nameof(value));
        if (value.ValueKind == JsonValueKind.Number && (!value.TryGetDouble(out double d) || !double.IsFinite(d)))
            throw new ArgumentException("Blackboard numbers must be finite.", nameof(value));
        SetRaw(key, value.Clone());
    }

    public bool GetBool(string key, bool fallback = false) =>
        _values.TryGetValue(key, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : fallback;

    public int GetInt(string key, int fallback = 0) =>
        _values.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int i) ? i : fallback;

    public long GetLong(string key, long fallback = 0) =>
        _values.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt64(out long l) ? l : fallback;

    public double GetDouble(string key, double fallback = 0) =>
        _values.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out double d) ? d : fallback;

    public string? GetString(string key, string? fallback = null) =>
        _values.TryGetValue(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : fallback;

    public bool TryGetRaw(string key, out JsonElement value) => _values.TryGetValue(key, out value);

    public Dictionary<string, JsonElement> ExportSnapshot() =>
        _values.ToDictionary(kv => kv.Key, kv => kv.Value.Clone(), StringComparer.Ordinal);

    public void RestoreSnapshot(IReadOnlyDictionary<string, JsonElement>? snapshot)
    {
        _values.Clear();
        if (snapshot == null) return;
        foreach (var (k, v) in snapshot)
        {
            if (v.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined) continue;
            SetScalarJson(k, v);
        }
    }

    private void SetRaw(string key, JsonElement value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        _values[key] = value;
    }
}
