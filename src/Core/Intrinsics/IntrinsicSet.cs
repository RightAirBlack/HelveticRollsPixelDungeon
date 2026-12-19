using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Intrinsics;

/// <summary>
/// 角色内在能力运行时集合，与 <see cref="Stats.StatSet"/> 平级。
/// <para>
/// 裁决规则：
/// Bool 支持 Grant/Revoke，高 Priority 胜出，同级 Revoke 压过 Grant；
/// Int 支持 Base/Add/Override 并受 MinValue/MaxValue 钳制；
/// Enum 支持 Override，高 Priority 胜出（同级后添加者胜出）。
/// </para>
/// </summary>
public sealed class IntrinsicSet(IDefRegistry<IntrinsicDef> defs)
{
    private readonly Dictionary<string, IntrinsicValue> _base = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IntrinsicValue> _baseOverrides = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<IntrinsicModifier>> _modifiers = new(StringComparer.Ordinal);
    // 缓存缺少该键即为脏；改动 hand/brain 会联动使 can_open_doors 失效。
    private readonly Dictionary<string, IntrinsicValue> _cache = new(StringComparer.Ordinal);

    public IDefRegistry<IntrinsicDef> AllRegisteredDefs => defs;

    /// <summary>初始化来自实体 Def 的基础内在能力值。</summary>
    public void InitializeBase(string intrinsicId, IntrinsicValue value)
    {
        var def = defs[intrinsicId];
        ValidateValue(def, value);
        _base[intrinsicId] = value;
        Invalidate(intrinsicId);
    }

    /// <summary>设置运行时持久化基础覆写（如永久变异或脚本修改）。</summary>
    public void SetBaseOverride(string intrinsicId, IntrinsicValue value)
    {
        var def = defs[intrinsicId];
        ValidateValue(def, value);
        _baseOverrides[intrinsicId] = value;
        Invalidate(intrinsicId);
    }

    /// <summary>清除指定内在能力的运行时基础覆写，回退到 Def 初始值或默认值。</summary>
    public bool ClearBaseOverride(string intrinsicId)
    {
        if (!_baseOverrides.Remove(intrinsicId)) return false;
        Invalidate(intrinsicId);
        return true;
    }

    /// <summary>导出运行时基础覆写快照供存档序列化。</summary>
    public IReadOnlyDictionary<string, IntrinsicValue> ExportBaseOverrides() =>
        new Dictionary<string, IntrinsicValue>(_baseOverrides, StringComparer.Ordinal);

    /// <summary>新增一条修改器并严格校验操作与值类型兼容性。</summary>
    public void AddModifier(IntrinsicModifier modifier)
    {
        ArgumentNullException.ThrowIfNull(modifier);
        var def = defs[modifier.IntrinsicId];
        ArgumentException.ThrowIfNullOrWhiteSpace(modifier.SourceId);
        ValidateModifier(def, modifier);

        if (!_modifiers.TryGetValue(modifier.IntrinsicId, out var list))
            _modifiers.Add(modifier.IntrinsicId, list = []);
        list.Add(modifier);
        Invalidate(modifier.IntrinsicId);
    }

    /// <summary>移除指定来源的全部修改器。</summary>
    /// <param name="sourceId">修改器来源标识。</param>
    /// <returns>受影响的内在能力 ID 集合。</returns>
    public HashSet<string> RemoveSource(string sourceId)
    {
        var affected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, list) in _modifiers)
        {
            if (list.RemoveAll(m => string.Equals(m.SourceId, sourceId, StringComparison.Ordinal)) > 0)
            {
                Invalidate(id);
                affected.Add(id);
            }
        }
        return affected;
    }

    /// <summary>移除所有匹配指定前缀来源的修改器（保留其他域，如脚本修改器）。</summary>
    /// <param name="sourcePrefixes">要清除的来源前缀列表。</param>
    /// <returns>受影响的内在能力 ID 集合。</returns>
    public HashSet<string> RemoveSourcesWithPrefix(params string[] sourcePrefixes)
    {
        var affected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (id, list) in _modifiers)
        {
            if (list.RemoveAll(m => sourcePrefixes.Any(p => m.SourceId.StartsWith(p, StringComparison.Ordinal))) > 0)
            {
                Invalidate(id);
                affected.Add(id);
            }
        }
        return affected;
    }

    /// <summary>清空全部派生修改器。</summary>
    public void ClearModifiers()
    {
        foreach (var id in _modifiers.Keys) Invalidate(id);
        _modifiers.Clear();
    }

    /// <summary>判断指定内在能力是否拥有显式基础值、基础覆写或活动修改器。</summary>
    public bool HasExplicitValueOrModifier(string intrinsicId) =>
        _baseOverrides.ContainsKey(intrinsicId)
        || _base.ContainsKey(intrinsicId)
        || (_modifiers.TryGetValue(intrinsicId, out var list) && list.Count > 0);

    /// <summary>计算指定内在能力的最终生效值。</summary>
    public IntrinsicValue GetFinal(string intrinsicId)
    {
        if (_cache.TryGetValue(intrinsicId, out var cached)) return cached;
        var def = defs[intrinsicId];
        IntrinsicValue resolved = def.ValueType switch
        {
            IntrinsicValueType.Bool => ResolveBool(def),
            IntrinsicValueType.Int => ResolveInt(def),
            IntrinsicValueType.Enum => ResolveEnum(def),
            _ => throw new InvalidOperationException($"Unsupported IntrinsicValueType: {def.ValueType}.")
        };
        return _cache[intrinsicId] = resolved;
    }

    public bool GetBool(string intrinsicId)
    {
        var val = GetFinal(intrinsicId);
        if (val.Kind != IntrinsicValueType.Bool)
            throw new InvalidOperationException($"Intrinsic '{intrinsicId}' is {val.Kind}, not Bool.");
        return val.BoolValue;
    }

    public int GetInt(string intrinsicId)
    {
        var val = GetFinal(intrinsicId);
        if (val.Kind != IntrinsicValueType.Int)
            throw new InvalidOperationException($"Intrinsic '{intrinsicId}' is {val.Kind}, not Int.");
        return val.IntValue;
    }

    public string GetEnum(string intrinsicId)
    {
        var val = GetFinal(intrinsicId);
        if (val.Kind != IntrinsicValueType.Enum)
            throw new InvalidOperationException($"Intrinsic '{intrinsicId}' is {val.Kind}, not Enum.");
        return val.EnumValue ?? string.Empty;
    }

    private IntrinsicValue ResolveBool(IntrinsicDef def)
    {
        if (_modifiers.TryGetValue(def.Id, out var mods) && mods.Count > 0)
        {
            int bestPriority = int.MinValue;
            bool hasRevokeAtBest = false;
            foreach (var mod in mods)
            {
                if (mod.Priority > bestPriority)
                {
                    bestPriority = mod.Priority;
                    hasRevokeAtBest = mod.Operation == IntrinsicOperation.Revoke;
                }
                else if (mod.Priority == bestPriority && mod.Operation == IntrinsicOperation.Revoke)
                {
                    hasRevokeAtBest = true;
                }
            }
            return IntrinsicValue.FromBool(!hasRevokeAtBest);
        }

        if (_baseOverrides.TryGetValue(def.Id, out var overridden)) return overridden;
        if (_base.TryGetValue(def.Id, out var baseVal)) return baseVal;

        // 解剖派生：未显式配置开门能力时，有手且非无心智生物默认可开门。
        if (def.Id == BaseIntrinsicIds.CanOpenDoors
            && defs.TryGet(BaseIntrinsicIds.Hand, out _)
            && defs.TryGet(BaseIntrinsicIds.Brain, out _))
        {
            bool derived = GetInt(BaseIntrinsicIds.Hand) > 0 && GetEnum(BaseIntrinsicIds.Brain) != BrainLevels.Mindless;
            return IntrinsicValue.FromBool(derived);
        }

        return def.DefaultValue;
    }

    private IntrinsicValue ResolveInt(IntrinsicDef def)
    {
        int value = _baseOverrides.TryGetValue(def.Id, out var overridden) ? overridden.IntValue
            : _base.TryGetValue(def.Id, out var baseVal) ? baseVal.IntValue
            : def.DefaultValue.IntValue;

        if (_modifiers.TryGetValue(def.Id, out var mods) && mods.Count > 0)
        {
            IntrinsicModifier? winner = null;
            foreach (var mod in mods)
            {
                if (mod.Operation == IntrinsicOperation.Add && mod.Value is { Kind: IntrinsicValueType.Int } addVal)
                    value += addVal.IntValue;
                else if (mod.Operation == IntrinsicOperation.Override)
                {
                    if (winner == null || mod.Priority >= winner.Priority)
                        winner = mod;
                }
            }
            if (winner?.Value is { Kind: IntrinsicValueType.Int } overrideVal)
                value = overrideVal.IntValue;
        }

        int min = def.MinValue ?? int.MinValue;
        int max = def.MaxValue ?? int.MaxValue;
        return IntrinsicValue.FromInt(Math.Clamp(value, min, max));
    }

    private IntrinsicValue ResolveEnum(IntrinsicDef def)
    {
        string value = _baseOverrides.TryGetValue(def.Id, out var overridden) ? overridden.EnumValue ?? string.Empty
            : _base.TryGetValue(def.Id, out var baseVal) ? baseVal.EnumValue ?? string.Empty
            : def.DefaultValue.EnumValue ?? string.Empty;

        if (_modifiers.TryGetValue(def.Id, out var mods) && mods.Count > 0)
        {
            IntrinsicModifier? winner = null;
            foreach (var mod in mods)
            {
                if (mod.Operation == IntrinsicOperation.Override && (winner == null || mod.Priority >= winner.Priority))
                    winner = mod;
            }
            if (winner?.Value is { Kind: IntrinsicValueType.Enum } overrideVal && overrideVal.EnumValue != null)
                value = overrideVal.EnumValue;
        }

        return IntrinsicValue.FromEnum(value);
    }

    private void Invalidate(string intrinsicId)
    {
        _cache.Remove(intrinsicId);
        if (intrinsicId is BaseIntrinsicIds.Hand or BaseIntrinsicIds.Brain)
            _cache.Remove(BaseIntrinsicIds.CanOpenDoors);
    }

    private static void ValidateValue(IntrinsicDef def, IntrinsicValue value)
    {
        if (value.Kind != def.ValueType)
            throw new ArgumentException($"Intrinsic '{def.Id}' expects {def.ValueType}, got {value.Kind}.");
        if (def.ValueType == IntrinsicValueType.Int)
        {
            if (def.MinValue is { } min && value.IntValue < min)
                throw new ArgumentOutOfRangeException(nameof(value), $"Intrinsic '{def.Id}' value {value.IntValue} is below min {min}.");
            if (def.MaxValue is { } max && value.IntValue > max)
                throw new ArgumentOutOfRangeException(nameof(value), $"Intrinsic '{def.Id}' value {value.IntValue} is above max {max}.");
        }
        else if (def.ValueType == IntrinsicValueType.Enum)
        {
            if (string.IsNullOrWhiteSpace(value.EnumValue) || !def.AllowedValues.Contains(value.EnumValue, StringComparer.Ordinal))
                throw new ArgumentException($"Intrinsic '{def.Id}' does not allow value '{value.EnumValue}'.");
        }
    }

    private static void ValidateModifier(IntrinsicDef def, IntrinsicModifier modifier)
    {
        if (!Enum.IsDefined(modifier.Operation))
            throw new ArgumentOutOfRangeException(nameof(modifier), $"Invalid IntrinsicOperation: {modifier.Operation}.");

        switch (def.ValueType)
        {
            case IntrinsicValueType.Bool:
                if (modifier.Operation is not (IntrinsicOperation.Grant or IntrinsicOperation.Revoke))
                    throw new ArgumentException($"Bool intrinsic '{def.Id}' only supports Grant/Revoke, got {modifier.Operation}.");
                break;
            case IntrinsicValueType.Int:
                if (modifier.Operation is not (IntrinsicOperation.Add or IntrinsicOperation.Override))
                    throw new ArgumentException($"Int intrinsic '{def.Id}' only supports Add/Override, got {modifier.Operation}.");
                if (modifier.Value is not { Kind: IntrinsicValueType.Int } intVal)
                    throw new ArgumentException($"Int intrinsic '{def.Id}' modifier requires an Int value.");
                if (modifier.Operation == IntrinsicOperation.Override)
                    ValidateValue(def, intVal);
                break;
            case IntrinsicValueType.Enum:
                if (modifier.Operation != IntrinsicOperation.Override)
                    throw new ArgumentException($"Enum intrinsic '{def.Id}' only supports Override, got {modifier.Operation}.");
                if (modifier.Value is not { Kind: IntrinsicValueType.Enum } enumVal)
                    throw new ArgumentException($"Enum intrinsic '{def.Id}' modifier requires an Enum value.");
                ValidateValue(def, enumVal);
                break;
            default:
                throw new InvalidOperationException($"Unsupported IntrinsicValueType: {def.ValueType}.");
        }
    }
}
