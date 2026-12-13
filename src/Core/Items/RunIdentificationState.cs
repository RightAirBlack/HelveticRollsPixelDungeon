using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Save;

namespace HelveticRolls.Core.Items;

public sealed class RunIdentificationState
{
    private readonly Dictionary<string, string> _appearances = [];
    private readonly HashSet<string> _known = [];

    public RunIdentificationState(GameDatabase database, long seed)
    {
        var random = new SeededRandom(seed);
        Assign(ItemCategories.Potion, "crimson amber jade azure violet magenta silver golden indigo charcoal ivory bistre");
        Assign(ItemCategories.Scroll, "kaunan sowilo laguz yngvi gyfu raido isaz mannaz naudhiz berkanan odal tiwaz");
        Assign(ItemCategories.Ring, "ruby emerald sapphire amethyst topaz onyx diamond tourmaline quartz garnet agate opal");

        void Assign(string category, string colors)
        {
            var keys = colors.Split(' ');
            int index = 0;
            foreach (var item in database.Items.Where(i => !i.IsDeveloper && i.Category == category).OrderBy(i => i.Id, StringComparer.Ordinal))
            {
                if (item.Identified || item.Identifiable == false) { _known.Add(item.Id); continue; }
                if (index % keys.Length == 0) random.Shuffle(keys);
                _appearances.Add(item.Id, DataCategories.BasePrefix + category + "_" + keys[index++ % keys.Length]);
            }
        }
    }

    public string? GetAppearanceKey(string itemDefId) => _appearances.GetValueOrDefault(itemDefId);
    public bool IsTypeIdentified(string itemDefId) => _known.Contains(itemDefId);
    public bool IdentifyType(string itemDefId) => _appearances.ContainsKey(itemDefId) && _known.Add(itemDefId);
    public SavedIdentificationState ExportSnapshot() => new(new(_appearances), new(_known));
    public void RestoreSnapshot(SavedIdentificationState snapshot)
    {
        _appearances.Clear();
        foreach (var (id, key) in snapshot.Appearances) _appearances[id] = key;
        _known.Clear();
        _known.UnionWith(snapshot.IdentifiedTypes);
    }
}
