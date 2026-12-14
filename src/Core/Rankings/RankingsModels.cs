using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Rankings;

public sealed record ScoreBreakdown(
    int ProgressScore,
    int TreasureScore,
    int ExploreScore,
    int BossScore,
    int QuestScore,
    double WinMultiplier,
    int TotalScore);

public sealed record RankingItemSnapshot(
    EquipmentSlot? Slot,
    string DefId,
    int UpgradeLevel,
    int Quantity,
    BlessedType BlessedType,
    string? EnchantmentId,
    int Charges,
    int MaxCharges,
    bool IsIdentified = true,
    bool BlessedTypeKnown = true,
    string? AppearanceKey = null);

public sealed record RankingRecord
{
    public required string GameId { get; init; }
    public bool Win { get; init; }
    public int Score { get; init; }
    public required ScoreBreakdown ScoreBreakdown { get; init; }
    public required string HeroId { get; init; }
    public int ArmorTier { get; init; }
    public int HeroLevel { get; init; }
    public int Strength { get; init; }
    public int Depth { get; init; }
    public required string RegionId { get; init; }
    public string? CauseId { get; init; }
    public string? CauseKind { get; init; }
    public required string Date { get; init; }
    public required string Version { get; init; }
    public long Seed { get; init; }
    public required string SeedCode { get; init; }
    public long DurationTurns { get; init; }
    public int EnemiesSlain { get; init; }
    public int BossesSlain { get; init; }
    public int GoldCollected { get; init; }
    public int FoodEaten { get; init; }
    public int ItemsCrafted { get; init; }
    public List<RankingItemSnapshot> EquippedItems { get; init; } = [];
    public List<RankingItemSnapshot> QuickSlotItems { get; init; } = [];
    public List<string> RunBadges { get; init; } = [];
}

public sealed class RankingsData
{
    public List<RankingRecord> Records { get; init; } = [];
    public int LastRecordIndex { get; set; } = -1;
    public int TotalNumber { get; set; }
    public int WonNumber { get; set; }
}
