namespace HelveticRolls.Core.Data;

/// <summary>基础包的角色内在能力（Intrinsic）标识。</summary>
public static class BaseIntrinsicIds
{
    // 移动与地形
    public const string Walkable = DataCategories.BasePrefix + "walkable";
    public const string Flyable = DataCategories.BasePrefix + "flyable";
    public const string Swimmable = DataCategories.BasePrefix + "swimmable";
    public const string Aquatic = DataCategories.BasePrefix + "aquatic";
    public const string Phasing = DataCategories.BasePrefix + "phasing";

    // 解剖与心智
    public const string Hand = DataCategories.BasePrefix + "hand";
    public const string Brain = DataCategories.BasePrefix + "brain";
    public const string Eyes = DataCategories.BasePrefix + "eyes";
    public const string Mouth = DataCategories.BasePrefix + "mouth";
    public const string CanOpenDoors = DataCategories.BasePrefix + "can_open_doors";

    // 生物材质与生理
    public const string Living = DataCategories.BasePrefix + "living";
    public const string Undead = DataCategories.BasePrefix + "undead";
    public const string Inorganic = DataCategories.BasePrefix + "inorganic";
    public const string Construct = DataCategories.BasePrefix + "construct";
    public const string Breathless = DataCategories.BasePrefix + "breathless";
}

/// <summary>心智等级枚举取值（对应 <see cref="BaseIntrinsicIds.Brain"/>）。</summary>
public static class BrainLevels
{
    public const string Mindless = "mindless";
    public const string Animal = "animal";
    public const string Sentient = "sentient";
}

/// <summary>内在能力分类。</summary>
public static class IntrinsicCategories
{
    public const string Mobility = "mobility";
    public const string Anatomy = "anatomy";
    public const string Biology = "biology";
}

/// <summary>内在能力修改器来源前缀，用于在重算或脚本隔离时按域清理。</summary>
public static class IntrinsicSourcePrefixes
{
    public const string Component = "comp:";
    public const string Buff = "buff:";
    public const string Item = "item:";
    public const string Script = "script:";
}
