namespace HelveticRolls.Core.Items;

public enum BlessedType { Normal, Blessed, Divine, Cursed }

public enum Aspect
{
    Unknown, Sugar = 1, Boss, Miniboss, BossMinion, Undead, Demonic, Inorganic, Fiery, Icy, Acidic,
    Electric, Large, Immovable, Static, Nomind, Light, Fabric, Leather, Paper, Glass, Wood, Steel, Silver, Gold, Bronze
}

public static class AspectExtensions
{
    private static readonly Dictionary<string, Aspect> Names = Enum.GetValues<Aspect>()
        .ToDictionary(a => a.ToString(), StringComparer.OrdinalIgnoreCase);

    public static int Priority(this Aspect aspect) => aspect == Aspect.Sugar ? 99 : 0;
    public static Aspect Parse(string? name) => Names.GetValueOrDefault(name?.Replace("_", "") ?? "");
}
