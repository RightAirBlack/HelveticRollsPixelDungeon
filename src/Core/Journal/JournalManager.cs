using System.Text.Json;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Save;

namespace HelveticRolls.Core.Journal;

public sealed class JournalManager(string directory, ISaveStorage? storage = null)
{
    private readonly string _path = Path.Combine(directory, "journal.json");
    private readonly ISaveStorage _storage = storage ?? new PhysicalSaveStorage();
    public JournalProgress Progress { get; private set; } = new();

    public JournalProgress Load() => Progress = _storage.Exists(_path)
        ? JsonSerializer.Deserialize<JournalProgress>(_storage.ReadText(_path), SaveManager.JsonOptions)
            ?? throw new InvalidDataException("Journal contains no progress.")
        : new();

    public void Save() => _storage.WriteText(_path, JsonSerializer.Serialize(Progress, SaveManager.JsonOptions));
    public void Reset()
    {
        _storage.Delete(_path);
        Progress = new();
    }

    public void RecordItemSeen(string itemId) => Progress.SeenItems.TryAdd(itemId, 0);
    public void RecordItemUsed(string itemId, int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Progress.SeenItems[itemId] = checked(Progress.SeenItems.GetValueOrDefault(itemId) + count);
    }
    public void RecordEnchantmentSeen(string enchId) => Progress.SeenEnchantments.Add(enchId);
    public void RecordMobSeen(string mobId) => Progress.KilledMobs.TryAdd(mobId, 0);
    public void RecordMobKilled(string mobId) => Progress.KilledMobs[mobId] = checked(Progress.KilledMobs.GetValueOrDefault(mobId) + 1);
    public void RecordAlchemyCrafted(int count = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        Progress.TotalCraftCount = checked(Progress.TotalCraftCount + count);
    }
    public void RecordDepthReached(int depth) => Progress.MaxDepthReached = Math.Max(depth, Progress.MaxDepthReached);
    public void RecordVictory() => Progress.Victories++;

    public IReadOnlyList<string> EvaluateBadges(GameDatabase db)
    {
        List<string> unlocked = [];
        foreach (var badge in db.Badges.OrderBy(b => b.Order).ThenBy(b => b.Id, StringComparer.Ordinal))
        {
            var target = badge.ConditionTarget;
            int progress = badge.ConditionType switch
            {
                BadgeConditions.ItemSeen => target == null ? Progress.SeenItems.Count : Progress.SeenItems.ContainsKey(target) ? 1 : 0,
                BadgeConditions.MobKilled => target == null ? Progress.KilledMobs.Values.Sum() : Progress.KilledMobs.GetValueOrDefault(target),
                BadgeConditions.DepthReached => Progress.MaxDepthReached,
                BadgeConditions.CraftCount => Progress.TotalCraftCount,
                BadgeConditions.Victory => Progress.Victories,
                _ => -1
            };
            if (progress >= Math.Max(1, badge.ConditionCount) && Progress.UnlockedBadges.Add(badge.Id)) unlocked.Add(badge.Id);
        }
        return unlocked;
    }
}
