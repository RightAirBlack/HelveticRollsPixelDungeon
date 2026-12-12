using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Stats;

public sealed record StatDef : Def
{
    public string NameKey { get; init; } = string.Empty;
    public double DefaultValue { get; init; }
    public double? MinValue { get; init; }
    public double? MaxValue { get; init; }
    public bool IsInteger { get; init; }
    public string Format { get; init; } = DefDefaults.StatFormat;
}

public enum StatOperation { Flat, PercentAdd, PercentMul, Override }

public sealed record StatModifier(string SourceId, string StatId, StatOperation Operation, double Value, int Priority = 0);
