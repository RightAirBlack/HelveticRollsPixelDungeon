using System.Collections.Immutable;
using System.Text.Json;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

/// <summary>实体及引用统一使用完整的“命名空间:本地名”，按序数区分大小写，不推断当前 Mod 命名空间。</summary>
public abstract record Definition
{
    public required string Id { get; init; }
    public ImmutableList<string> Tags { get; init; } = [];
}

public abstract record NamedDefinition : Definition
{
    public string NameKey { get; init; } = "";
    public string DescriptionKey { get; init; } = "";
}

public sealed record MapSize(int MinWidth, int MaxWidth, int MinHeight, int MaxHeight);
public sealed record SpawnEntry(string MobId, int Weight, int MinDepth, int MaxDepth);

public sealed record RegionDefinition : NamedDefinition
{
    public int MinDepth { get; init; }
    public int MaxDepth { get; init; }
    public int? BossDepth { get; init; }
    public string? BossMobId { get; init; }
    public MapSize? MapSize { get; init; }
    public ImmutableSortedDictionary<string, int> RoomTemplateWeights { get; init; }
        = ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);
    public string? TerrainThemeId { get; init; }
    public ImmutableList<SpawnEntry> SpawnTable { get; init; } = [];
    public string? LootTableId { get; init; }
    public string? BgmId { get; init; }
    public ImmutableDictionary<string, JsonElement> Extra { get; init; } = ImmutableDictionary<string, JsonElement>.Empty;
}

public abstract record ActorDefinition : NamedDefinition
{
    public ImmutableDictionary<string, double> BaseStats { get; init; } = ImmutableDictionary<string, double>.Empty;
    public string? SpriteSheetId { get; init; }
    public ImmutableList<BehaviorBinding> Behaviors { get; init; } = [];
}

public sealed record HeroDefinition : ActorDefinition
{
    public ImmutableDictionary<string, double> PerLevelStats { get; init; } = ImmutableDictionary<string, double>.Empty;
    public ImmutableList<string> StartingEquipment { get; init; } = [];
    public ImmutableList<string> StartingInventory { get; init; } = [];
    // 数组下标是快捷栏槽位，null 表示空槽。
    public ImmutableList<string?> QuickSlots { get; init; } = [];
}

public sealed record MobDefinition : ActorDefinition
{
    public int Experience { get; init; }
    public int? MaxSpawnLevel { get; init; }
    public int? MaxExperienceLevel { get; init; }
    public string? AiType { get; init; }
    public string? LootTableId { get; init; }
}

public sealed record ItemDefinition : NamedDefinition
{
    public string Category { get; init; } = "";
    public string? Subcategory { get; init; }
    public string? DefaultAction { get; init; }
    public bool CanQuickSlot => !string.IsNullOrWhiteSpace(DefaultAction);
    public string? TargetFilter { get; init; }
    public int? CornerIconIndex { get; init; }
    public string? DefaultEnchantmentId { get; init; }
    public int BaseCharges { get; init; }
    public int BaseDurability { get; init; }
    public bool? Identifiable { get; init; }
    public bool Identified { get; init; }
    public ImmutableDictionary<string, int> Aspects { get; init; } = ImmutableDictionary<string, int>.Empty;
    public bool Stackable { get; init; }
    public string? EquipSlot { get; init; }
    public int StrengthRequirement { get; init; }
    public int Tier { get; init; }
    public ImmutableDictionary<string, double> StatBonuses { get; init; } = ImmutableDictionary<string, double>.Empty;
    public ImmutableDictionary<string, double> BaseValues { get; init; } = ImmutableDictionary<string, double>.Empty;
    public ImmutableList<BehaviorBinding> Behaviors { get; init; } = [];
    public string? SpriteSheetId { get; init; }
    public string? IconKey { get; init; }
    public ImmutableDictionary<string, JsonElement> Extra { get; init; } = ImmutableDictionary<string, JsonElement>.Empty;
}

public sealed record BuffDefinition : NamedDefinition
{
    public bool IsNegative { get; init; }
    public int DefaultDuration { get; init; }
    public string StackingPolicy { get; init; } = "refresh";
    public ImmutableList<StatModifier> Modifiers { get; init; } = [];
    public ImmutableList<BehaviorBinding> Behaviors { get; init; } = [];
    public string? IconKey { get; init; }
}

public sealed record LootEntry
{
    // 每项恰好填写一种目标，层数区间两端均包含；省略边界表示不限。
    public string? ItemId { get; init; }
    public string? TableId { get; init; }
    public int Weight { get; init; } = 1;
    public int MinCount { get; init; } = 1;
    public int MaxCount { get; init; } = 1;
    public int? MinDepth { get; init; }
    public int? MaxDepth { get; init; }
}

public sealed record LootTableDefinition : Definition
{
    public ImmutableList<LootEntry> Entries { get; init; } = [];
}

public sealed record FacilityStateDefinition
{
    public bool? BlocksMovement { get; init; }
    public bool? BlocksVision { get; init; }
    public string? SpriteId { get; init; }
    public string? Frame { get; init; }
}

public sealed record FacilityDefinition : NamedDefinition
{
    public bool BlocksMovement { get; init; }
    public bool BlocksVision { get; init; }
    public bool IsInteractable { get; init; }
    public string SpriteId { get; init; } = "";
    public string DefaultFrame { get; init; } = "intact";
    public string DefaultState { get; init; } = "intact";
    public ImmutableList<BehaviorBinding> Behaviors { get; init; } = [];
    public ImmutableDictionary<string, FacilityStateDefinition> States { get; init; }
        = ImmutableDictionary<string, FacilityStateDefinition>.Empty;
}

public sealed record SpriteAnimation(ImmutableList<int> Frames, double Fps);
public sealed record SpriteSheetDefinition : Definition
{
    public string TexturePath { get; init; } = "";
    public int FrameWidth { get; init; }
    public int FrameHeight { get; init; }
    public double PixelsPerTile { get; init; } = 16.0;
    public double[] Scale { get; init; } = [1.0, 1.0];
    public double[] Pivot { get; init; } = [0.5, 1.0];
    public double[] OffsetTiles { get; init; } = [0.0, 0.0];
    public double[]? TargetSizeTiles { get; init; }
    public ImmutableDictionary<string, int> Frames { get; init; } = ImmutableDictionary<string, int>.Empty;
    public ImmutableDictionary<string, SpriteAnimation> Animations { get; init; } = ImmutableDictionary<string, SpriteAnimation>.Empty;
}

public sealed record EnchantmentDefinition : NamedDefinition
{
    public string Kind { get; init; } = "";
    public string Rarity { get; init; } = "common";
    public bool IsCurse { get; init; }
    public string ColorHex { get; init; } = "#FFFFFF";
    public double ProcChance { get; init; } = 0.25;
    public ImmutableList<BehaviorBinding> Behaviors { get; init; } = [];
}

public sealed record AlchemyRecipeDefinition : Definition
{
    public string Category { get; init; } = "";
    public string OutputItemId { get; init; } = "";
    public int OutputCount { get; init; } = 1;
    public int EnergyCost { get; init; }
    public ImmutableList<string> Ingredients { get; init; } = [];
}

public sealed record GuideEntryDefinition : Definition
{
    public string Section { get; init; } = "";
    public int Order { get; init; }
    public string TitleKey { get; init; } = "";
    public string BodyKey { get; init; } = "";
    public string? IconKey { get; init; }
}

public sealed record BadgeDefinition : NamedDefinition
{
    public int Order { get; init; }
    public string? IconKey { get; init; }
    public string ConditionType { get; init; } = "";
    public string? ConditionTarget { get; init; }
    public int ConditionCount { get; init; } = 1;
}

public sealed record ChangelogEntryDefinition : Definition
{
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public ChangelogEntryDefinition() => Id = "";
    public string IconType { get; init; } = "icon";
    public string IconKey { get; init; } = "";
    public string TitleKey { get; init; } = "";
    public string BodyKey { get; init; } = "";
    public ImmutableList<string> Pages { get; init; } = [];
}

public sealed record ChangelogSectionDefinition
{
    public string Type { get; init; } = "new"; // major / new / changes / buffs / nerfs
    public string TitleKey { get; init; } = "";
    public string ColorHex { get; init; } = "";
    public ImmutableList<ChangelogEntryDefinition> Entries { get; init; } = [];
}

public sealed record ChangelogVersionDefinition : Definition
{
    public string Version { get; init; } = "";
    public int Order { get; init; }
    public bool IsMajor { get; init; }
    public string TabGroup { get; init; } = "";
    public string TitleKey { get; init; } = "";
    public string SummaryKey { get; init; } = "";
    public string ColorHex { get; init; } = "#FFFF44";
    public ImmutableList<ChangelogEntryDefinition> Entries { get; init; } = [];
    public ImmutableList<ChangelogSectionDefinition> Sections { get; init; } = [];
}
