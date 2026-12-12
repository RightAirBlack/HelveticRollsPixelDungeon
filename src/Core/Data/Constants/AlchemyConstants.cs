namespace HelveticRolls.Core.Data;

/// <summary>炼金手册和配方共用的分类。</summary>
public static class AlchemyCategories
{
    public const string Bomb = "bomb";
    public const string BrewElixir = "brew_elixir";
    public const string ExoticPotion = "exotic_potion";
    public const string ExoticScroll = "exotic_scroll";
    public const string Food = "food";
    public const string PotionsSeed = "potions_seed";
    public const string Spell = "spell";
    public const string Stone = "stone";
    public const string Weapons = "weapons";
}

/// <summary>配方材料按分类或标签匹配时使用的前缀。</summary>
public static class AlchemyIngredients
{
    public const string CategoryPrefix = "category:";
    public const string TagPrefix = "tag:";
}
