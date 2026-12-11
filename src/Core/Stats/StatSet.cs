using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Stats;

public sealed class StatSet(IDataRegistry<StatDefinition> definitions)
{
    private readonly Dictionary<string, double> _base = new();
    private readonly Dictionary<string, List<StatModifier>> _modifiers = new();
    // 缓存中缺少该 ID 即为脏；改动基础值或移除来源只使受影响的属性失效。
    private readonly Dictionary<string, double> _cache = new();

    public double GetBase(string statId) => _base.TryGetValue(statId, out var value)
        ? value : definitions[statId].DefaultValue;

    /// <summary>导出当前被显式设置过的基础属性值快照，供存档序列化使用。</summary>
    internal IReadOnlyDictionary<string, double> ExportBaseValues() =>
        new Dictionary<string, double>(_base, StringComparer.Ordinal);

    /// <summary>导出当前所有激活的属性修正器列表，供存档无损还原。</summary>
    internal IReadOnlyList<StatModifier> ExportModifiers() =>
        _modifiers.Values.SelectMany(list => list).ToArray();

    public void SetBase(string statId, double value)
    {
        _ = definitions[statId];
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        _base[statId] = value;
        _cache.Remove(statId);
    }

    public void AddModifier(StatModifier modifier)
    {
        _ = definitions[modifier.StatId];
        ArgumentException.ThrowIfNullOrWhiteSpace(modifier.SourceId);
        if (!double.IsFinite(modifier.Value) || !Enum.IsDefined(modifier.Operation))
            throw new ArgumentOutOfRangeException(nameof(modifier));
        if (!_modifiers.TryGetValue(modifier.StatId, out var list))
            _modifiers.Add(modifier.StatId, list = []);
        list.Add(modifier);
        _cache.Remove(modifier.StatId);
    }

    public void RemoveSource(string sourceId)
    {
        foreach (var (id, modifiers) in _modifiers)
            if (modifiers.RemoveAll(m => m.SourceId == sourceId) > 0) _cache.Remove(id);
    }

    public double GetFinal(string statId)
    {
        if (_cache.TryGetValue(statId, out var value)) return value;
        var stat = definitions[statId];
        value = GetBase(statId);
        if (_modifiers.TryGetValue(statId, out var mods))
        {
            // 先加固定值，再统一乘 (1 + 加算百分比之和)，再逐项乘 (1 + 乘算百分比)。
            // Override 最后执行：高优先级胜出，同优先级以后添加者为准。
            value += mods.Where(m => m.Operation == StatOperation.Flat).Sum(m => m.Value);
            value *= 1 + mods.Where(m => m.Operation == StatOperation.PercentAdd).Sum(m => m.Value);
            foreach (var m in mods.Where(m => m.Operation == StatOperation.PercentMul))
                value *= 1 + m.Value;
            var winner = mods.Where(m => m.Operation == StatOperation.Override).OrderBy(m => m.Priority).LastOrDefault();
            if (winner is not null) value = winner.Value;
        }

        var min = stat.MinValue ?? double.NegativeInfinity;
        var max = stat.MaxValue ?? double.PositiveInfinity;
        if (stat.IsInteger)
        {
            value = Math.Round(value, MidpointRounding.AwayFromZero);
            min = Math.Ceiling(min);
            max = Math.Floor(max);
        }
        return _cache[statId] = Math.Clamp(value, min, max);
    }
}
