using System.Globalization;
using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Save;

namespace HelveticRolls.Core.Rankings;

/// <summary>
/// 复刻原版 Rankings 持久化与计分逻辑：保留按分数降序的前 10 名及第 11 位最近一局槽位。
/// </summary>
public sealed class RankingsManager(string directory, ISaveStorage? storage = null)
{
    public const int TableSize = 11;

    private static readonly EquipmentSlot[] SlotOrder =
    [
        EquipmentSlot.Weapon,
        EquipmentSlot.SecondaryWeapon,
        EquipmentSlot.Armor,
        EquipmentSlot.Artifact,
        EquipmentSlot.Misc,
        EquipmentSlot.Ring
    ];

    private readonly string _path = Path.Combine(directory, "rankings.json");
    private readonly ISaveStorage _storage = storage ?? new PhysicalSaveStorage();

    public RankingsData Data { get; private set; } = new();

    public RankingsData Load()
    {
        if (!_storage.Exists(_path))
        {
            Data = new RankingsData();
            return Data;
        }

        Data = JsonSerializer.Deserialize<RankingsData>(_storage.ReadText(_path), SaveManager.JsonOptions)
            ?? throw new InvalidDataException("Rankings file contains no data.");
        return Data;
    }

    public void Save() =>
        _storage.WriteText(_path, JsonSerializer.Serialize(Data, SaveManager.JsonOptions));

    public void Reset()
    {
        _storage.Delete(_path);
        Data = new RankingsData();
    }

    public static string FormatSeedCode(long seed) => DungeonSeed.FormatAnySeed(seed);

    public static int EstimateItemValue(ItemInstance item)
    {
        int upgradeFactor = Math.Max(1, 1 + item.UpgradeLevel);
        int qty = Math.Max(1, item.Quantity);
        return item.Def.Category switch
        {
            ItemCategories.Weapon or ItemCategories.Armor or ItemCategories.Gun => 20 * Math.Max(1, item.Def.Tier) * upgradeFactor,
            ItemCategories.Ring or ItemCategories.Artifact or ItemCategories.Wand => 50 * upgradeFactor,
            ItemCategories.Potion or ItemCategories.Scroll or ItemCategories.Bomb or ItemCategories.Elixir or ItemCategories.Brew or ItemCategories.Spell => 30 * qty,
            ItemCategories.Gold => 0,
            _ => 15 * qty
        };
    }

    public static ScoreBreakdown CalculateScore(GameSession session, bool win)
    {
        int deepest = Math.Max(1, Math.Max(session.RunStats.DeepestFloor, session.Map.Depth));
        int progress = Math.Min(Math.Max(1, session.Hero.Level) * deepest * 65, 50_000);

        int heldValue = session.Hero.Inventory.Items.Where(i => !i.Def.IsDeveloper).Sum(EstimateItemValue);
        int treasure = Math.Min(Math.Max(0, session.RunStats.GoldCollected) + heldValue, 20_000);

        var ratios = session.GetFloorExploreRatios();
        int perFloor = ratios.Count * 50;
        int explore = ratios.Values.Sum(r => (int)Math.Round(r * perFloor));

        int boss = Math.Max(0, session.RunStats.BossesSlain) * 1000;
        int quest = 0;
        double winMult = win ? 2.0 : 1.0;
        int total = (int)Math.Round((progress + treasure + explore + boss + quest) * winMult);

        return new ScoreBreakdown(progress, treasure, explore, boss, quest, winMult, total);
    }

    public RankingRecord Submit(
        GameSession session,
        string appVersion,
        IEnumerable<string>? unlockedBadges = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(session);

        bool win = session.State == SessionState.Victory;
        var breakdown = CalculateScore(session, win);

        var equipped = new List<RankingItemSnapshot>();
        foreach (var slot in SlotOrder)
        {
            if (session.Hero.Inventory.Equipped(slot) is { } item)
                equipped.Add(ToSnapshot(item, slot));
        }

        var quickSlots = new List<RankingItemSnapshot>();
        var quickSeenIds = new HashSet<string>(StringComparer.Ordinal);
        if (session.Hero.Inventory.Items.FirstOrDefault(i => i.Def.Category == ItemCategories.Trinket) is { } trinket
            && quickSeenIds.Add(trinket.Id))
        {
            quickSlots.Add(ToSnapshot(trinket, session.Hero.Inventory.EquippedSlotOf(trinket)));
        }

        foreach (string? itemId in session.Hero.Inventory.QuickSlots)
        {
            if (!string.IsNullOrEmpty(itemId)
                && quickSeenIds.Add(itemId)
                && session.Hero.Inventory.Find(itemId) is { } item && !item.Def.IsDeveloper)
            {
                quickSlots.Add(ToSnapshot(item, session.Hero.Inventory.EquippedSlotOf(item)));
            }
        }

        var timestamp = now ?? DateTimeOffset.Now;
        var record = new RankingRecord
        {
            GameId = Guid.NewGuid().ToString("N"),
            Win = win,
            Score = breakdown.TotalScore,
            ScoreBreakdown = breakdown,
            HeroId = session.Hero.Def.Id,
            ArmorTier = session.Hero.ArmorTier,
            HeroLevel = session.Hero.Level,
            Strength = (int)session.Hero.Stats.GetFinal(BaseStatIds.Strength),
            Depth = Math.Max(1, Math.Max(session.RunStats.DeepestFloor, session.Map.Depth)),
            RegionId = session.Region.Id,
            CauseId = win ? "victory" : session.RunStats.DeathCauseId,
            CauseKind = win ? "victory" : session.RunStats.DeathCauseKind,
            Date = timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Version = string.IsNullOrWhiteSpace(appVersion) ? "v0.1.0" : appVersion,
            Seed = session.Seed,
            SeedCode = FormatSeedCode(session.Seed),
            DurationTurns = session.Actions,
            EnemiesSlain = session.RunStats.EnemiesSlain,
            BossesSlain = session.RunStats.BossesSlain,
            GoldCollected = session.RunStats.GoldCollected,
            FoodEaten = session.RunStats.FoodEaten,
            ItemsCrafted = session.RunStats.ItemsCrafted,
            EquippedItems = equipped,
            QuickSlotItems = quickSlots,
            RunBadges = unlockedBadges?.Distinct(StringComparer.Ordinal).OrderBy(b => b, StringComparer.Ordinal).ToList() ?? []
        };

        Data.Records.Add(record);
        Data.Records.Sort((lhs, rhs) =>
        {
            int cmp = rhs.Score.CompareTo(lhs.Score);
            return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(rhs.GameId, lhs.GameId);
        });

        Data.LastRecordIndex = Data.Records.IndexOf(record);
        // 严格复刻原版 Rankings.TABLE_SIZE 截断规则：若最近一局排名跌出前 10，挤掉第 10 名后的旧槽位，保留最近一局在第 11 位。
        while (Data.Records.Count > TableSize)
        {
            int last = Data.Records.Count - 1;
            if (Data.LastRecordIndex == last)
            {
                Data.Records.RemoveAt(last - 1);
                Data.LastRecordIndex--;
            }
            else
            {
                Data.Records.RemoveAt(last);
            }
        }

        Data.TotalNumber++;
        if (win) Data.WonNumber++;

        Save();
        return record;
    }

    private static RankingItemSnapshot ToSnapshot(ItemInstance item, EquipmentSlot? slot) =>
        new(slot, item.Def.Id, item.UpgradeLevel, item.Quantity,
            item.BlessedType, item.EnchantmentId, item.Charges, item.MaxCharges,
            item.IsIdentified, item.BlessedTypeKnown, item.AppearanceKey);
}
