namespace HelveticRolls.Core.Data;

/// <summary>物品快捷栏和背包使用的默认动作。</summary>
public static class ItemActions
{
    public const string Spawn = "spawn";
    public const string Paint = "paint";
    public const string Activate = "activate";
    public const string Drink = "drink";
    public const string Eat = "eat";
    public const string Equip = "equip";
    public const string Plant = "plant";
    public const string Read = "read";
    public const string Shoot = "shoot";
    public const string Throw = "throw";
    public const string Use = "use";
    public const string Zap = "zap";
}

/// <summary>选择物品目标时使用的过滤规则。</summary>
public static class ItemTargetFilters
{
    public const string AlchemizeTarget = "alchemize_target";
    public const string Augmentable = "augmentable";
    public const string CursedOrUncertain = "cursed_or_uncertain";
    public const string CurseInfusionTarget = "curse_infusion_target";
    public const string DamagedMissile = "damaged_missile";
    public const string Enchantable = "enchantable";
    public const string StylusTarget = "stylus_target";
    public const string Transmutable = "transmutable";
    public const string Unidentified = "unidentified";
    public const string UnidentifiedConsumable = "unidentified_consumable";
    public const string UnknownBlessing = "unknown_blessing";
    public const string Upgradable = "upgradable";
    public const string Wand = "wand";
}

/// <summary>物品定义中可解析为装备栏位的名称。</summary>
public static class EquipSlots
{
    public const string Armor = "Armor";
    public const string Artifact = "Artifact";
    public const string Misc = "Misc";
    public const string Ring = "Ring";
    public const string SecondaryWeapon = "SecondaryWeapon";
    public const string Weapon = "Weapon";
}
