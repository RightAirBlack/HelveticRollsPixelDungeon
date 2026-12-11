namespace HelveticRolls.Core.Journal;

public sealed class JournalProgress
{
    public Dictionary<string, int> SeenItems { get; init; } = [];
    public HashSet<string> SeenEnchantments { get; init; } = [];
    public Dictionary<string, int> KilledMobs { get; init; } = [];
    public HashSet<string> UnlockedBadges { get; init; } = [];
    public HashSet<string> ReadGuideEntries { get; init; } = [];
    public int TotalCraftCount { get; set; }
    public int MaxDepthReached { get; set; }
    public int Victories { get; set; }
}
