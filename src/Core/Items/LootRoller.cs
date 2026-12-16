using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Items;

internal static class LootRoller
{
    internal static IEnumerable<(ItemDef Item, int Count)> Roll(GameDatabase db, string tableId,
        int depth, IRandomSource random)
    {
        HashSet<string> active = [];
        return Visit(tableId);

        IEnumerable<(ItemDef, int)> Visit(string id)
        {
            if (!active.Add(id)) throw new InvalidDataException($"Loot table cycle at {id}.");
            var table = db.LootTables[id];
            if (table.DropChance < 1.0 && !random.Chance(Math.Clamp(table.DropChance, 0.0, 1.0)))
            {
                active.Remove(id);
                yield break;
            }
            var candidates = table.Entries.Where(e => depth >= (e.MinDepth ?? depth)
                && depth <= (e.MaxDepth ?? depth) && e.Weight > 0
                && (e.ItemId == null || !db.Items[e.ItemId].IsDeveloper)).Select(e => (e, e.Weight)).ToArray();
            if (candidates.Length > 0)
            {
                var entry = random.PickWeighted(candidates);
                int count = random.NextInt(entry.MinCount, entry.MaxCount + 1);
                if (entry.ItemId is {} item && count > 0) yield return (db.Items[item], count);
                if (entry.TableId is {} child)
                    for (int i = 0; i < count; i++)
                        foreach (var drop in Visit(child)) yield return drop;
            }
            active.Remove(id);
        }
    }
}
