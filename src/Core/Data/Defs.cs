using System.Collections.Immutable;
using System.Text.Json;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

/// <summary>实体及引用统一使用完整的“命名空间:本地名”，按序数区分大小写，不推断当前 Mod 命名空间。</summary>
public abstract record Def
{
    public required string Id { get; init; }
    public ImmutableList<string> Tags { get; init; } = [];
}

public interface INamedDef
{
    string Id { get; }
    string NameKey { get; }
    string DescriptionKey { get; }
}

public abstract record NamedDef : Def, INamedDef
{
    public string NameKey { get; init; } = string.Empty;
    public string DescriptionKey { get; init; } = string.Empty;
}

public sealed record MapSize(int MinWidth, int MaxWidth, int MinHeight, int MaxHeight);

/// <summary>普通层房间与主题的独立抽取概率。断井按区域抽取，其余按楼层或普通房抽取。</summary>
public sealed record RoomScheduleDef
{
    public double WellChance { get; init; } = 0.65;
    public double SecondRoomChance { get; init; } = 0.8;
    public double FissureRoomChance { get; init; } = 0.24;
    public double ChestChance { get; init; } = 0.75;
}
public sealed record SpawnEntry(string MobId, int Weight, int MinDepth, int MaxDepth);
public sealed record TrapPoolEntry(string TrapId, int Weight);

/// <summary>区域普通层参数。未指定的尺寸和数量按布局选取，旧版地图尺寸仍供其他生成器使用。</summary>
public sealed record RegionGenerationDef
{
    public int? BaseWidth { get; init; }
    public int? BaseHeight { get; init; }
    public int? MiddleWidth { get; init; }
    public int? MiddleHeight { get; init; }
    public int Growth { get; init; } = 2;
    public int? CorridorWidth { get; init; }
    public RoomScheduleDef RoomSchedule { get; init; } = new();
    public int MinChannels { get; init; } = 2;
    public int MaxChannels { get; init; } = 4;
    public int? RoomCount { get; init; }
    public int? HallCount { get; init; }
    public int? Loops { get; init; }
    public double DensityScale { get; init; } = 0.35;
    public ImmutableDictionary<string, string> SpecialRoomFacilities { get; init; }
        = ImmutableDictionary<string, string>.Empty;
}

public sealed record RegionDef : NamedDef
{
    public RegionGenerationDef? Generation { get; init; }
    public int MinDepth { get; init; }
    public int MaxDepth { get; init; }
    public int? BossDepth { get; init; }
    public string? BossMobId { get; init; }
    public MapSize? MapSize { get; init; }
    public ImmutableSortedDictionary<string, int> RoomTemplateWeights { get; init; }
        = ImmutableSortedDictionary.Create<string, int>(StringComparer.Ordinal);
    public string? TerrainThemeId { get; init; }
    public string? NextRegionId { get; init; }
    public ImmutableList<SpawnEntry> SpawnTable { get; init; } = [];
    public ImmutableList<TrapPoolEntry> TrapPool { get; init; } = [];
    public string? LootTableId { get; init; }
    public string? BgmId { get; init; }
    public ImmutableDictionary<string, JsonElement> Extra { get; init; } = ImmutableDictionary<string, JsonElement>.Empty;
}

public abstract record ActorDef : EntityDef, INamedDef
{
    public virtual string NameKey => string.Empty;
    public virtual string DescriptionKey => string.Empty;
    public virtual string? SpriteSheetId => null;
    public ImmutableDictionary<string, double> BaseStats =>
        ComponentConfigReader.ReadDoubleMap(this, ComponentIds.Stats, "base");
    public ImmutableDictionary<string, IntrinsicValue> BaseIntrinsics =>
        ComponentConfigReader.ReadIntrinsicMap(this, ComponentIds.Intrinsics, "base");
}

public sealed record HeroDef : ActorDef
{
    public HeroDescription Description { get; init; } = new();
    public override string NameKey => Description.NameKey;
    public override string DescriptionKey => Description.DescriptionKey;
    public override string? SpriteSheetId => Description.SpriteSheetId;

    public ImmutableDictionary<string, double> PerLevelStats =>
        ComponentConfigReader.ReadDoubleMap(this, ComponentIds.PerLevelStats);
    public ImmutableList<string> StartingEquipment =>
        ComponentConfigReader.ReadStringList(this, ComponentIds.StartingLoadout, "equipment");
    public ImmutableList<string> StartingInventory =>
        ComponentConfigReader.ReadStringList(this, ComponentIds.StartingLoadout, "inventory");
    public ImmutableList<string> StartingKnownItems =>
        ComponentConfigReader.ReadStringList(this, ComponentIds.StartingLoadout, "known_items");
    // 数组下标是快捷栏槽位，null 表示空槽。
    [AllowNullElements]
    public ImmutableList<string?> QuickSlots =>
        ComponentConfigReader.ReadNullableStringList(this, ComponentIds.StartingLoadout, "quick_slots");
}

public sealed record MobDef : ActorDef
{
    public MobDescription Description { get; init; } = new();
    public override string NameKey => Description.NameKey;
    public override string DescriptionKey => Description.DescriptionKey;
    public override string? SpriteSheetId => Description.SpriteSheetId;
    public string? AiType => Description.AiType;

    public int Experience => ComponentConfigReader.ReadInt(this, ComponentIds.ExperienceReward, "amount");
    public int? MaxSpawnLevel => ComponentConfigReader.ReadNullableInt(this, ComponentIds.ExperienceReward, "max_spawn_level");
    public int? MaxExperienceLevel => ComponentConfigReader.ReadNullableInt(this, ComponentIds.ExperienceReward, "max_level");
    public string? LootTableId => ComponentConfigReader.ReadString(this, ComponentIds.LootTable, "table_id");
}

/// <summary>任一白名单命中即可收纳，三项皆空表示不限普通物品。</summary>
public sealed record BagDef
{
    public required int Capacity { get; init; }
    public bool AutoCollect { get; init; } = true;
    public int TabOrder { get; init; }
    public ImmutableList<string> Categories { get; init; } = [];
    public ImmutableList<string> Subcategories { get; init; } = [];
    public ImmutableList<string> Tags { get; init; } = [];
}

public sealed record ItemDef : EntityDef, INamedDef
{
    public ItemDescription Description { get; init; } = new();
    public string NameKey => Description.NameKey;
    public string DescriptionKey => Description.DescriptionKey;
    public BagDef? Bag => ComponentConfigReader.DecodeComponent<BagDef>(this, ComponentIds.Bag);
    public bool IsGear => Category is ItemCategories.Weapon or ItemCategories.Gun or ItemCategories.Missile or ItemCategories.Armor;
    public bool CanUpgrade => (IsGear || Category is ItemCategories.Wand or ItemCategories.Ring)
        && !Tags.Contains(DefTags.NonUpgradable);
    public bool CanBeCursed => IsGear || Category is ItemCategories.Wand or ItemCategories.Ring
        or ItemCategories.Artifact or ItemCategories.MiscEquipment;
    public bool IsDeveloper => Tags.Contains(DefTags.Developer);
    public bool CanDrop => Description.CanDrop;
    public bool CanThrow => Description.CanThrow;
    public bool CanSell => Description.CanSell;
    public string Category => Description.Category;
    public string? Subcategory => Description.Subcategory;
    public string? DefaultAction => Description.DefaultAction;
    public bool CanQuickSlot => !string.IsNullOrWhiteSpace(DefaultAction);
    public string? TargetFilter => Description.TargetFilter;
    public string? CornerSpriteSheetId => Description.CornerSpriteSheetId;
    public string? CornerIconKey => Description.CornerIconKey;
    public string? DefaultEnchantmentId => Description.DefaultEnchantmentId;
    public int BaseCharges => Description.BaseCharges;
    public int BaseDurability => Description.BaseDurability;
    public bool? Identifiable => Description.Identifiable;
    public bool Identified => Description.Identified;
    public string? IdentificationBaseId => Description.IdentificationBaseId;
    public bool Stackable => Description.Stackable;
    public string? EquipSlot => Description.EquipSlot;
    public int StrengthRequirement => Description.StrengthRequirement;
    public int Tier => Description.Tier;
    public string? SpriteSheetId => Description.SpriteSheetId;
    public string? IconKey => Description.IconKey;
    public ProjectileVisualDef? Projectile => Description.Projectile;

    public ImmutableDictionary<string, int> Aspects =>
        ComponentConfigReader.ReadIntMap(this, ComponentIds.ItemStats, "aspects");
    public ImmutableDictionary<string, double> StatBonuses =>
        ComponentConfigReader.ReadDoubleMap(this, ComponentIds.ItemStats, "stat_bonuses");
    public ImmutableDictionary<string, double> BaseValues =>
        ComponentConfigReader.ReadDoubleMap(this, ComponentIds.ItemStats, "base_values");
    public ImmutableDictionary<string, JsonElement> Extra =>
        Components.TryGetValue(ComponentIds.ItemStats, out var cfg) && cfg.ValueKind == JsonValueKind.Object
        && cfg.TryGetProperty("extra", out var extra) && extra.ValueKind == JsonValueKind.Object
            ? extra.EnumerateObject().ToImmutableDictionary(p => p.Name, p => p.Value)
            : ImmutableDictionary<string, JsonElement>.Empty;
    public ImmutableList<IntrinsicModifier> IntrinsicModifiers =>
        ComponentConfigReader.ReadIntrinsicModifiers(this, ComponentIds.IntrinsicModifiers);
}

public sealed record HaloDef(string Color, float Radius, float Brightness);

public sealed record BuffDef : EntityDef, INamedDef
{
    public BuffDescription Description { get; init; } = new();
    public string NameKey => Description.NameKey;
    public string DescriptionKey => Description.DescriptionKey;
    public string? SpriteSheetId => Description.SpriteSheetId;
    public string? IconKey => Description.IconKey;
    public bool IsNegative => Description.IsNegative;
    public int DefaultDuration => Description.DefaultDuration;
    public string StackingPolicy => Description.StackingPolicy;

    public HaloDef? Halo => ComponentConfigReader.DecodeComponent<HaloDef>(this, ComponentIds.Halo);
    public ImmutableList<StatModifier> Modifiers =>
        Components.TryGetValue(ComponentIds.StatModifiers, out var cfg) && cfg.ValueKind == JsonValueKind.Object
        && cfg.TryGetProperty("modifiers", out var arr) && arr.ValueKind == JsonValueKind.Array
            ? arr.Deserialize<ImmutableList<StatModifier>>(DefJson.Options) ?? [] : [];
    public ImmutableList<IntrinsicModifier> IntrinsicModifiers =>
        ComponentConfigReader.ReadIntrinsicModifiers(this, ComponentIds.IntrinsicModifiers);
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

public sealed record LootTableDef : Def
{
    public double DropChance { get; init; } = 1.0;
    public ImmutableList<LootEntry> Entries { get; init; } = [];
}

public sealed record FacilityStateDef
{
    public bool? BlocksMovement { get; init; }
    public bool? BlocksVision { get; init; }
    public string? SpriteId { get; init; }
    public string? Frame { get; init; }
}

public sealed record FacilityDef : EntityDef, INamedDef
{
    public FacilityDescription Description { get; init; } = new();
    public string NameKey => Description.NameKey;
    public string DescriptionKey => Description.DescriptionKey;
    public bool BlocksMovement => Description.BlocksMovement;
    public bool BlocksVision => Description.BlocksVision;
    public bool IsInteractable => Description.IsInteractable;
    public string SpriteId => Description.SpriteId;
    public string DefaultFrame => Description.DefaultFrame;
    public string DefaultState => Description.DefaultState;

    /// <summary>从 component_groups 中的 base:facility_state 读取各状态对应的外观与通行覆写。</summary>
    public ImmutableDictionary<string, FacilityStateDef> States => BuildStates();

    private ImmutableDictionary<string, FacilityStateDef> BuildStates()
    {
        if (ComponentGroups.Count == 0) return ImmutableDictionary<string, FacilityStateDef>.Empty;
        var builder = ImmutableDictionary.CreateBuilder<string, FacilityStateDef>(StringComparer.Ordinal);
        foreach (var (groupId, components) in ComponentGroups)
        {
            if (components.TryGetValue(ComponentIds.FacilityState, out var cfg)
                && cfg.ValueKind == JsonValueKind.Object
                && cfg.Deserialize<FacilityStateDef>(DefJson.Options) is { } stateDef)
                builder[groupId] = stateDef;
        }
        return builder.ToImmutable();
    }
}

/// <summary>外部 UI 图标。像素区域按左、上、宽、高排列，省略时使用整张图片。</summary>
public sealed record UiIconDef : Def
{
    public required string TexturePath { get; init; }
    public ImmutableList<int>? Region { get; init; }
}

public sealed record SpriteAnimation(ImmutableList<int> Frames, double Fps);
/// <summary>环境粒子的发射间隔和寿命以秒计，旋转速度以度每秒计。无纹理帧时绘制像素粒子。</summary>
public sealed record BlobParticleDef
{
    public string? Frame { get; init; }
    public string Color { get; init; } = "#FFFFFF";
    public bool Additive { get; init; }
    public required float Interval { get; init; }
    public required float MinLife { get; init; }
    public required float MaxLife { get; init; }
    public float MinSpin { get; init; }
    public float MaxSpin { get; init; }
}

public sealed record SpriteSheetDef : Def
{
    public ImmutableDictionary<string, BlobParticleDef> BlobParticles { get; init; } = ImmutableDictionary<string, BlobParticleDef>.Empty;
    /// <summary>地形图集附带的流动水底图及设施图集替换表，未映射的设施沿用自身图集。</summary>
    public string? WaterTexture { get; init; }
    public ImmutableDictionary<string, string> FacilitySprites { get; init; } = ImmutableDictionary<string, string>.Empty;
    public string ResolveFacilitySprite(string id) => FacilitySprites.GetValueOrDefault(id, id);

    public string TexturePath { get; init; } = string.Empty;
    public int FrameWidth { get; init; }
    public int FrameHeight { get; init; }
    /// <summary>定义命名帧时必须提供列数，加载后将二维坐标统一存为行优先索引。</summary>
    public int? FrameColumns { get; init; }
    public double PixelsPerTile { get; init; } = 16.0;
    public double[] Scale { get; init; } = [1.0, 1.0];
    public double[] Pivot { get; init; } = [0.5, 1.0];
    public double[] OffsetTiles { get; init; } = [0.0, 0.0];
    public double[]? TargetSizeTiles { get; init; }
    /// <summary>不等宽图标的像素矩形，与规则网格中的帧名共享命名空间。</summary>
    public ImmutableDictionary<string, ImmutableList<int>> Regions { get; init; } = ImmutableDictionary<string, ImmutableList<int>>.Empty;
    public bool HasFrame(string key) => Frames.ContainsKey(key) || Regions.ContainsKey(key);

    public ImmutableDictionary<string, int> Frames { get; init; } = ImmutableDictionary<string, int>.Empty;
    public ImmutableDictionary<string, ImmutableList<string>> AppearancePools { get; init; } = ImmutableDictionary<string, ImmutableList<string>>.Empty;
    public ImmutableDictionary<string, SpriteAnimation> Animations { get; init; } = ImmutableDictionary<string, SpriteAnimation>.Empty;
}

public sealed record EnchantmentDef : EntityDef, INamedDef
{
    public EnchantmentDescription Description { get; init; } = new();
    public string NameKey => Description.NameKey;
    public string DescriptionKey => Description.DescriptionKey;
    public string Kind => Description.Kind;
    public string Rarity => Description.Rarity;
    public bool IsCurse => Description.IsCurse;
    public string ColorHex => Description.ColorHex;
    public double ProcChance => Description.ProcChance;
}

public sealed record AlchemyRecipeDef : Def
{
    public string Category { get; init; } = string.Empty;
    public string OutputItemId { get; init; } = string.Empty;
    public int OutputCount { get; init; } = 1;
    public int EnergyCost { get; init; }
    public ImmutableList<string> Ingredients { get; init; } = [];
}

public sealed record GuideEntryDef : Def
{
    public string Section { get; init; } = string.Empty;
    public int Order { get; init; }
    public string TitleKey { get; init; } = string.Empty;
    public string BodyKey { get; init; } = string.Empty;
    public string? IconKey { get; init; }
}

/// <summary>像素薄片绕竖轴的摆动组件。相位调制控制经过正面与靠近端点时的速度差。</summary>
public sealed record SwingComponentDef : Def
{
    public required float Period { get; init; }
    public required float AngleDegrees { get; init; }
    public float PhaseWarp { get; init; }
}

/// <summary>用于 sprite_effects（按物品 ID 挂载）和 enchantment_effects（按附魔 ID 或 base:default 挂载）的组件组合。</summary>
public sealed record SpriteEffectDef : Def
{
    public required ImmutableList<string> Components { get; init; }
}

/// <summary>音效定义：支持单音轨或变体池、默认音量增益、音高随机区间、冷却防叠音与并发上限。</summary>
public sealed record SoundDef : Def
{
    public string? Path { get; init; }
    public ImmutableList<string> Clips { get; init; } = [];
    public float Volume { get; init; } = 1.0f;
    public float PitchMin { get; init; } = 1.0f;
    public float PitchMax { get; init; } = 1.0f;
    public float Cooldown { get; init; } = 0.04f;
    public int MaxInstances { get; init; } = 3;
    public int Priority { get; init; }

    /// <summary>解析有效音频路径列表，优先使用 clips 变体池，否则回退到单个 path。</summary>
    public IReadOnlyList<string> ResolveClips() =>
        Clips.Count > 0 ? Clips : (Path is not null ? [Path] : []);
}

/// <summary>背景音乐定义：支持单曲或曲目轮播列表、默认音量、循环、随机与淡入淡出时长。</summary>
public sealed record MusicDef : Def
{
    public string? Path { get; init; }
    public ImmutableList<string> Tracks { get; init; } = [];
    public float Volume { get; init; } = 0.55f;
    public bool Loop { get; init; } = true;
    public bool Shuffle { get; init; } = true;
    public float FadeDuration { get; init; } = 0.6f;

    /// <summary>解析有效曲目路径列表，优先使用 tracks 轮播列表，否则回退到单个 path。</summary>
    public IReadOnlyList<string> ResolveTracks() =>
        Tracks.Count > 0 ? Tracks : (Path is not null ? [Path] : []);
}

public sealed record BadgeDef : NamedDef
{
    public string? SpriteSheetId { get; init; }
    public int Order { get; init; }
    public string? IconKey { get; init; }
    public string ConditionType { get; init; } = string.Empty;
    public string? ConditionTarget { get; init; }
    public int ConditionCount { get; init; } = 1;
}

public sealed record ChangelogEntryDef : Def
{
    [System.Diagnostics.CodeAnalysis.SetsRequiredMembers]
    public ChangelogEntryDef() => Id = string.Empty;
    public string IconType { get; init; } = ChangelogIconTypes.Icon;
    public string IconKey { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string BodyKey { get; init; } = string.Empty;
    public ImmutableList<string> Pages { get; init; } = [];
}

public sealed record ChangelogSectionDef
{
    public string Type { get; init; } = ChangelogSectionTypes.New;
    public string TitleKey { get; init; } = string.Empty;
    public string ColorHex { get; init; } = string.Empty;
    public ImmutableList<ChangelogEntryDef> Entries { get; init; } = [];
}

public sealed record ChangelogVersionDef : Def
{
    public string Version { get; init; } = string.Empty;
    public int Order { get; init; }
    public bool IsMajor { get; init; }
    public string TabGroup { get; init; } = string.Empty;
    public string TitleKey { get; init; } = string.Empty;
    public string SummaryKey { get; init; } = string.Empty;
    public string ColorHex { get; init; } = DefDefaults.ChangelogColor;
    public ImmutableList<ChangelogEntryDef> Entries { get; init; } = [];
    public ImmutableList<ChangelogSectionDef> Sections { get; init; } = [];
}
