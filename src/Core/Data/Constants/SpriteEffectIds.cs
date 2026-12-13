namespace HelveticRolls.Core.Data;

/// <summary>附魔特效组合（默认键与特定组件的 ID）。其中 DefaultEnchantment 用于 enchantment_effects 默认组合，EnchantmentGlow 为纯原版附魔发光组件 ID，TwinkleSparkle 为独立小闪点特效组件 ID。</summary>
public static class SpriteEffectIds
{
    public const string DefaultEnchantment = DataCategories.BasePrefix + "default";
    public const string EnchantmentGlow = DataCategories.BasePrefix + "enchantment_glow";
    public const string TwinkleSparkle = DataCategories.BasePrefix + "twinkle_sparkle";

    /// <summary>判断是否为内建精灵特效组件 ID。</summary>
    /// <param name="id">组件 ID。</param>
    /// <returns>若为内置组件则返回 true。</returns>
    public static bool IsBuiltInComponent(string id) => id is EnchantmentGlow or TwinkleSparkle;
}
