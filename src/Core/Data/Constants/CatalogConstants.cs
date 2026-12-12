namespace HelveticRolls.Core.Data;

/// <summary>指南条目所属的章节。</summary>
public static class GuideSections
{
    public const string Alchemy = "alchemy";
    public const string Ambush = "ambush";
    public const string Equipment = "equipment";
    public const string Exploration = "exploration";
    public const string Guns = "guns";
    public const string Identification = "identification";
    public const string Magic = "magic";
    public const string Supplies = "supplies";
}

/// <summary>徽章解锁条件的类型。</summary>
public static class BadgeConditions
{
    public const string CraftCount = "craft_count";
    public const string DepthReached = "depth_reached";
    public const string ItemSeen = "item_seen";
    public const string MobKilled = "mob_killed";
    public const string Victory = "victory";
}

/// <summary>更新日志条目的图标类型。</summary>
public static class ChangelogIconTypes
{
    public const string Icon = "icon";
    public const string Item = "item";
    public const string Mob = "mob";
}

/// <summary>更新日志分栏的类型。</summary>
public static class ChangelogSectionTypes
{
    public const string Buffs = "buffs";
    public const string Changes = "changes";
    public const string Major = "major";
    public const string Nerfs = "nerfs";
    public const string New = "new";
}
