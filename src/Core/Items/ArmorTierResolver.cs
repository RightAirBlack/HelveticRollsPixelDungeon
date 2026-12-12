using System.Text.Json;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Items;

public static class ArmorTierResolver
{
    public static int Resolve(ItemInstance? armor) => Resolve(armor?.Def);

    public static int Resolve(ItemDef? armor)
    {
        if (armor == null) return 0;
        foreach (string key in new[] { ItemValueKeys.Tier, ItemValueKeys.ArmorTier })
        {
            if (armor.Extra.TryGetValue(key, out var value) && value.ValueKind == JsonValueKind.Number
                && value.TryGetInt64(out long tier))
                return (int)Math.Clamp(tier, 0, 6);
        }
        return KnownTier(armor.Id) ?? (int)Math.Clamp(((long)armor.StrengthRequirement - 8) / 2, 1, 5);
    }

    public static int ResolveById(string? armorDefId, GameDatabase? db = null)
    {
        if (armorDefId != null && db != null && db.Items.TryGet(armorDefId, out var armor))
            return Resolve(armor);
        return KnownTier(armorDefId) ?? 0;
    }

    private static int? KnownTier(string? id) => id switch
    {
        BaseItemIds.ClothArmor => 1,
        BaseItemIds.LeatherArmor => 2,
        BaseItemIds.MailArmor => 3,
        _ => null
    };
}
