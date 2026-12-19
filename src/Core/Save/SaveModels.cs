using System.Collections.Immutable;
using System.Text.Json;
using System.Text.Json.Serialization;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Intrinsics;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Stats;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Save;

/// <summary>当前存档数据格式版本号。结构发生不兼容变更时递增此常量。</summary>
public static class SaveConstants
{
    public const int CurrentSaveVersion = 0;
    public const int MaxSlots = 4;
}

/// <summary>记录开局/存档时已启用的 Mod ID 与版本，用于读档兼容性校验。</summary>
public sealed record SavedModRef(string Id, string Version);

/// <summary>读档时的 Mod 缺失或版本变化告警。</summary>
public sealed record SaveWarning(string Code, string Message, string? ModId = null, string? ExpectedVersion = null,
    string? ActualVersion = null);

/// <summary>用于主菜单与 4 槽位选择界面的轻量槽位摘要。</summary>
public sealed record SaveSlotInfo
{
    public required int Slot { get; init; }
    public bool Exists { get; init; }
    public bool IsCorrupted { get; init; }
    public int SaveVersion { get; init; }
    public DateTimeOffset? SavedAt { get; init; }
    public string? HeroId { get; init; }
    public int ArmorTier { get; init; }
    public int Hp { get; init; }
    public int MaxHp { get; init; }
    public int Strength { get; init; }
    public int Experience { get; init; }
    public int ExperienceToNextLevel { get; init; }
    public long Seed { get; init; }
    public int Level { get; init; }
    public int Depth { get; init; }
    public string? RegionId { get; init; }
    public ImmutableList<SavedModRef> LoadedMods { get; init; } = [];
    public string? ErrorMessage { get; init; }
}

/// <summary>单次读档操作结果，包含恢复后的会话、读档告警或失败原因。</summary>
public sealed record SaveLoadResult(bool Success, GameSession? Session, SaveGameData? Data,
    ImmutableList<SaveWarning> Warnings, string? ErrorMessage = null);

public sealed record SavedStatModifier(string SourceId, string StatId, StatOperation Operation, double Value, int Priority);

public sealed record SavedBuff(string DefId, int Remaining, int Age, float? BleedLevel, double Time,
    List<string> ActiveGroups, Dictionary<string, JsonElement> Properties);

public sealed record SavedItem(string Id, string DefId, int Quantity, int UpgradeLevel, bool IsIdentified,
    EquipmentSlot? EquippedSlot, BlessedType BlessedType, bool BlessedTypeKnown,
    string? EnchantmentId, int Charges, int MaxCharges, double PartialCharge,
    float Durability, float MaxDurability, Dictionary<string, int> Aspects,
    string? Augment, int FuseRemaining, SavedBag? Bag,
    List<string> ActiveGroups, Dictionary<string, JsonElement> Properties);

public sealed record SavedBag(BagDef Rules, List<SavedItem> Items);

public sealed record SavedBlobCell(int Cell, int Volume);
public sealed record SavedBlob(string BlobTypeId, List<SavedBlobCell> Cells);

public sealed record SavedIdentificationState(Dictionary<string, string> Appearances, HashSet<string> IdentifiedTypes);

public sealed record SavedInventory(int Capacity, List<SavedItem> Items, string?[] QuickSlots, string?[] QuickSlotPlaceholders);

public sealed record SavedHero
{
    public required string ActorId { get; init; }
    public required GridPoint Position { get; init; }
    public double Time { get; init; }
    public double TickRemainder { get; init; }
    public bool JustMoved { get; init; }
    public Dictionary<string, double> BaseStats { get; init; } = new(StringComparer.Ordinal);
    public List<SavedStatModifier> Modifiers { get; init; } = [];
    public Dictionary<string, IntrinsicValue> IntrinsicBaseOverrides { get; init; } = new(StringComparer.Ordinal);
    public List<SavedBuff> Buffs { get; init; } = [];
    public List<string> ActiveGroups { get; init; } = [];
    public Dictionary<string, JsonElement> Properties { get; init; } = new(StringComparer.Ordinal);
    public required SavedInventory Inventory { get; init; }
}

public sealed record SavedTrap(GridPoint Position, string TrapId, bool IsVisible, bool IsActive, GridPoint? GatewayTarget = null);

public sealed record SavedFacility
{
    public required string Id { get; init; }
    public required string DefId { get; init; }
    public required GridPoint Position { get; init; }
    public required TerrainType GroundTerrain { get; init; }
    public List<SavedItem>? Contents { get; init; }
    public string? MimicId { get; init; }
    public required string State { get; init; }
    public List<string> ActiveGroups { get; init; } = [];
    public Dictionary<string, JsonElement> Properties { get; init; } = new(StringComparer.Ordinal);
    public Dictionary<string, JsonElement> CustomState { get; init; } = new(StringComparer.Ordinal);
}

public sealed record SavedMob
{
    public required string Id { get; init; }
    public required string DefId { get; init; }
    public required GridPoint Position { get; init; }
    public double Time { get; init; }
    public double TickRemainder { get; init; }
    public List<SavedItem> AttachedMissiles { get; init; } = [];
    public List<SavedItem>? CarriedLoot { get; init; }
    public MobState State { get; init; }
    public string? CurrentTargetId { get; init; }
    public string? RecentlyAttackedById { get; init; }
    public bool Alerted { get; init; }
    public GridPoint? WanderTarget { get; init; }
    public GridPoint? LastKnownTarget { get; init; }
    public bool SeesHero { get; init; }
    public bool DoorAmbush { get; init; }
    public bool GivesRewards { get; init; } = true;
    public int ChargeRemaining { get; init; }
    public int ChargeCooldown { get; init; }
    public bool ChainUsed { get; init; }
    public string? SummonerId { get; init; }
    public GridPoint? SummonAt { get; init; }
    public int SummonDelay { get; init; }
    public bool HasSummoned { get; init; }
    public double ActionCost { get; init; }
    public Dictionary<string, double> BaseStats { get; init; } = new(StringComparer.Ordinal);
    public List<SavedStatModifier> Modifiers { get; init; } = [];
    public Dictionary<string, IntrinsicValue> IntrinsicBaseOverrides { get; init; } = new(StringComparer.Ordinal);
    public List<SavedBuff> Buffs { get; init; } = [];
    public List<string> ActiveGroups { get; init; } = [];
    public Dictionary<string, JsonElement> Properties { get; init; } = new(StringComparer.Ordinal);
}

public sealed record SavedGroundItem(string ItemInstanceId, GridPoint Position, SavedItem Item);

public sealed record SavedBoomerang(SavedItem Item, GridPoint From, double TurnsLeft, GridPoint ReturnPos);

public sealed record SavedFloor
{
    public int Depth { get; init; }
    public int Width { get; init; }
    public int Height { get; init; }
    public required string RegionId { get; init; }
    public long Seed { get; init; }
    public double PausedAt { get; init; }
    public GridPoint EntrancePos { get; init; }
    public GridPoint ExitPos { get; init; }
    public bool IsExitLocked { get; init; }
    public List<TerrainType> Terrain { get; init; } = [];
    /// <summary>按行主序记录已探索状态（"0"/"1" 字符串，避免 JSON 产生海量逗号）。</summary>
    public string ExploredMask { get; init; } = "";
    public List<GridRect> Rooms { get; init; } = [];
    public bool HasRoomSchedule { get; init; }
    public LevelFeeling Feeling { get; init; }
    public GridRect? Well { get; init; }
    public GridRect? FallTarget { get; init; }
    public List<SavedTrap> Traps { get; init; } = [];
    public int GoldenKeys { get; init; }
    public int SkeletonKeys { get; init; }
    public int IronKeys { get; init; }
    public int CrystalKeys { get; init; }
    public List<RoomLock> RoomLocks { get; init; } = [];
    public List<CellBlock> CellBlocks { get; init; } = [];
    public List<GridPoint> BridgedPits { get; init; } = [];
    public List<GridPoint> PatrolSites { get; init; } = [];
    public List<string> SpawnRotation { get; init; } = [];
    public int MobLimit { get; init; }
    public double PatrolTime { get; init; }
    public List<GridPoint> MonsterSpawnCandidates { get; init; } = [];
    public List<GridPoint> ItemPlacementCandidates { get; init; } = [];
    public List<SavedFacility> Facilities { get; init; } = [];
    public List<SavedGroundItem> GroundItems { get; init; } = [];
    public List<SavedBoomerang> PendingBoomerangs { get; init; } = [];
    public List<SavedMob> Mobs { get; init; } = [];
    public List<SavedBlob> Blobs { get; init; } = [];
}

public sealed record SavedRunStatistics(
    int DeepestFloor,
    int EnemiesSlain,
    int BossesSlain,
    int GoldCollected,
    int FoodEaten,
    int ItemsCrafted,
    string? DeathCauseId,
    string? DeathCauseKind);

/// <summary>完整的一局游戏 JSON 存档模型。</summary>
public sealed record SaveGameData
{
    public bool IsDeveloperMode { get; init; }
    public bool IsInvincible { get; init; }
    public string? DeveloperMobId { get; init; }
    public TerrainType? DeveloperTerrain { get; init; }
    public string? DeveloperTrapId { get; init; }
    public bool DeveloperTrapHidden { get; init; }
    [JsonPropertyName("save_version"), JsonRequired]
    public int SaveVersion { get; init; } = SaveConstants.CurrentSaveVersion;

    [JsonPropertyName("saved_at")]
    public DateTimeOffset SavedAt { get; init; }

    [JsonPropertyName("hero_id")]
    public required string HeroId { get; init; }

    [JsonPropertyName("armor_tier"), JsonRequired]
    public int ArmorTier { get; init; }

    [JsonPropertyName("hp")]
    public int Hp { get; init; }

    [JsonPropertyName("max_hp")]
    public int MaxHp { get; init; }

    [JsonPropertyName("strength")]
    public int Strength { get; init; }

    [JsonPropertyName("exp")]
    public int Experience { get; init; }

    [JsonPropertyName("max_exp")]
    public int ExperienceToNextLevel { get; init; }

    [JsonPropertyName("level")]
    public int Level { get; init; }

    [JsonPropertyName("depth")]
    public int Depth { get; init; }

    [JsonPropertyName("region_id")]
    public required string RegionId { get; init; }

    [JsonPropertyName("loaded_mods")]
    public List<SavedModRef> LoadedMods { get; init; } = [];

    public long Seed { get; init; }
    public int AlchemyEnergy { get; init; }
    public required SavedIdentificationState IdentificationState { get; init; }
    public required SavedRunStatistics RunStats { get; init; }
    public long RandomState { get; init; }
    public long Serial { get; init; }
    public long Actions { get; init; }
    public double SchedulerTime { get; init; }
    public SessionState SessionState { get; init; }
    public int? SaveSlot { get; init; }

    public required SavedHero Hero { get; init; }
    public List<SavedFloor> Floors { get; init; } = [];
}
