using System.Text.Json;
using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 物品显示与本地化共享工具：统一解析未鉴定外观、四态祝福颜色、弹匣三色与要素列表。
/// </summary>
public static class ItemDisplayHelper
{
    public static readonly Color ColorUpgraded = new(0x44 / 255f, 1f, 0x44 / 255f);
    public static readonly Color ColorDegraded = new(1f, 0x44 / 255f, 0x44 / 255f);
    public static readonly Color ColorNormal = new(1f, 0.88f, 0.35f);
    public static readonly Color ColorBlessed = new(0.47f, 0.83f, 1f);
    public static readonly Color ColorDivine = new(1f, 0.90f, 0.40f);
    public static readonly Color ColorCursed = new(0.88f, 0.32f, 0.48f);

    public static Texture2D? ResolveItemIcon(GameApp app, ItemInstance item)
    {
        string sheetId = item.Definition.SpriteSheetId ?? "base:items_sheet";
        if (!app.Data.Database.Sprites.TryGet(sheetId, out var sheet))
            return null;

        string key = !item.IsIdentified && item.Definition.Identifiable == true && !string.IsNullOrEmpty(item.AppearanceKey)
            ? item.AppearanceKey
            : (item.Definition.IconKey ?? "default");
        return app.Textures.GetNamedFrame(sheet, key)
            ?? app.Textures.GetNamedFrame(sheet, item.Definition.IconKey ?? "default");
    }

    public static Texture2D? ResolveDefinitionIcon(GameApp app, ItemDefinition def)
    {
        string sheetId = def.SpriteSheetId ?? "base:items_sheet";
        if (!app.Data.Database.Sprites.TryGet(sheetId, out var sheet))
            return null;
        return app.Textures.GetNamedFrame(sheet, def.IconKey ?? "default");
    }

    public static int ResolveCornerIconIndex(string definitionId) => definitionId switch
    {
        // Rings (row 0)
        "base:ring_accuracy" => 0,
        "base:ring_arcana" => 1,
        "base:ring_elements" => 2,
        "base:ring_energy" => 3,
        "base:ring_evasion" => 4,
        "base:ring_force" => 5,
        "base:ring_furor" => 6,
        "base:ring_haste" => 7,
        "base:ring_might" => 8,
        "base:ring_sharpshooting" => 9,
        "base:ring_tenacity" => 10,
        "base:ring_wealth" => 11,
        // Scrolls (row 2)
        "base:scroll_upgrade" => 32,
        "base:scroll_identify" => 33,
        "base:scroll_remove_curse" => 34,
        "base:scroll_mirror_image" => 35,
        "base:scroll_recharging" => 36,
        "base:scroll_teleportation" => 37,
        "base:scroll_lullaby" => 38,
        "base:scroll_magic_mapping" => 39,
        "base:scroll_rage" => 40,
        "base:scroll_retribution" => 41,
        "base:scroll_terror" => 42,
        "base:scroll_transmutation" => 43,
        // Exotic Scrolls (row 3)
        "base:scroll_enchantment" => 48,
        "base:scroll_divination" => 49,
        "base:scroll_anti_magic" => 50,
        "base:scroll_prismatic_image" => 51,
        "base:scroll_mystical_energy" => 52,
        "base:scroll_passage" => 53,
        "base:scroll_sirens_song" => 54,
        "base:scroll_foresight" => 55,
        "base:scroll_challenge" => 56,
        "base:scroll_psionic_blast" => 57,
        "base:scroll_dread" => 58,
        "base:scroll_metamorphosis" => 59,
        // Potions (row 5)
        "base:potion_strength" => 80,
        "base:potion_healing" => 81,
        "base:potion_mind_vision" => 82,
        "base:potion_frost" => 83,
        "base:potion_liquid_flame" => 84,
        "base:potion_toxic_gas" => 85,
        "base:potion_haste" => 86,
        "base:potion_invisibility" => 87,
        "base:potion_levitation" => 88,
        "base:potion_paralytic_gas" => 89,
        "base:potion_purity" => 90,
        "base:potion_experience" => 91,
        // Exotic Potions (row 6)
        "base:potion_mastery" => 96,
        "base:potion_shielding" => 97,
        "base:potion_magical_sight" => 98,
        "base:potion_snap_freeze" => 99,
        "base:potion_dragons_breath" => 100,
        "base:potion_corrosive_gas" => 101,
        "base:potion_stamina" => 102,
        "base:potion_shrouding_fog" => 103,
        "base:potion_storm_clouds" => 104,
        "base:potion_earthen_armor" => 105,
        "base:potion_cleansing" => 106,
        "base:potion_divine_inspiration" => 107,
        _ => -1
    };

    public static Texture2D? ResolveCornerIconTexture(string definitionId) =>
        PixelUiFactory.GetTrimmedItemCornerIcon(ResolveCornerIconIndex(definitionId));

    public static int ResolveCatalogHolderFrame(ItemDefinition def)
    {
        if (ResolveCornerIconIndex(def.Id) < 0) return -1;
        return def.Category switch
        {
            "potion" => PixelUiFactory.PotionHolderFrame,
            "scroll" => PixelUiFactory.ScrollHolderFrame,
            "ring" => PixelUiFactory.RingHolderFrame,
            _ => -1
        };
    }

    public static string? BuildSlotStatusBadge(ItemInstance item, bool isEquipped, out Color color) =>
        BuildSlotStatusBadge(item.Definition, item.IsGun, item.IsIdentified, isEquipped, item.Charges, item.MaxCharges, out color);

    public static string? BuildSlotStatusBadge(
        ItemDefinition def,
        bool isGun,
        bool isIdentified,
        bool isEquipped,
        int charges,
        int maxCharges,
        out Color color)
    {
        color = Colors.White;
        if (isGun)
        {
            if (!isEquipped && !isIdentified) return null;
            string capText = isIdentified ? maxCharges.ToString() : "?";
            color = ResolveMagazineColor(charges, Math.Max(1, maxCharges));
            return $"{charges}/{capText}";
        }
        if (maxCharges > 0 && (def.Category is "wand" or "artifact" || def.Id == "base:waterskin"))
        {
            color = new Color(0.55f, 0.90f, 1f);
            return $"{charges}/{maxCharges}";
        }
        return null;
    }

    public static string ResolveDisplayName(GameApp app, ItemInstance item, bool includeCount = true)
    {
        string baseName;
        if (!item.IsIdentified && item.Definition.Identifiable == true && !string.IsNullOrEmpty(item.AppearanceKey))
        {
            string appKey = $"appearance.{item.AppearanceKey}";
            string localized = app.Text(appKey);
            baseName = localized == appKey ? app.Text(item.Definition.NameKey) : localized;
        }
        else
        {
            baseName = app.Text(item.Definition.NameKey);
            if (item.UpgradeLevel > 0) baseName += $" +{item.UpgradeLevel}";
            else if (item.UpgradeLevel < 0) baseName += $" {item.UpgradeLevel}";
        }

        if (includeCount && item.Quantity > 1)
            baseName += $" ({item.Quantity})";
        return baseName;
    }

    public static Color ResolveTitleColor(ItemInstance item, bool isEquipped)
    {
        if ((item.BlessedTypeKnown || isEquipped) && item.BlessedType == BlessedType.Cursed)
            return ColorCursed;
        if (item.BlessedTypeKnown && item.BlessedType == BlessedType.Divine)
            return ColorDivine;
        if (item.BlessedTypeKnown && item.BlessedType == BlessedType.Blessed)
            return ColorBlessed;
        if (item.UpgradeLevel > 0) return ColorUpgraded;
        if (item.UpgradeLevel < 0) return ColorDegraded;
        return ColorNormal;
    }

    public static Color ResolveMagazineColor(int charges, int maxCharges)
    {
        if (maxCharges <= 0) return Colors.White;
        if (charges <= maxCharges / 4) return ColorDegraded;
        if (charges <= maxCharges / 2) return new Color(1f, 0.85f, 0.28f);
        return ColorUpgraded;
    }

    public static string FormatAspects(GameApp app, IReadOnlyDictionary<Aspect, int> aspects)
    {
        if (aspects.Count == 0) return string.Empty;
        var parts = aspects
            .OrderByDescending(kv => kv.Key.Priority())
            .ThenBy(kv => kv.Key.ToString(), StringComparer.Ordinal)
            .Select(kv =>
            {
                string key = "aspect." + JsonNamingPolicy.SnakeCaseLower.ConvertName(kv.Key.ToString());
                string name = app.Text(key);
                return kv.Value > 1 ? $"{name} {kv.Value}" : name;
            });
        return string.Join(" · ", parts);
    }

    public static string FormatBlessing(GameApp app, BlessedType type)
    {
        string key = "blessing." + type.ToString().ToLowerInvariant();
        return app.Text(key);
    }

    public static string ResolveIngredientLabel(GameApp app, string ingredientKey)
    {
        if (ingredientKey.StartsWith("category:", StringComparison.Ordinal))
        {
            string cat = ingredientKey[9..];
            string catKey = $"ui.alchemy.cat.{cat}";
            string loc = app.Text(catKey);
            return loc == catKey ? cat : loc;
        }
        if (ingredientKey.StartsWith("tag:", StringComparison.Ordinal))
        {
            string tag = ingredientKey[4..];
            string tagKey = $"ui.alchemy.tag.{tag}";
            string loc = app.Text(tagKey);
            return loc == tagKey ? tag : loc;
        }
        if (app.Data.Database.Items.TryGet(ingredientKey, out var item))
            return app.Text(item.NameKey);
        return ingredientKey;
    }
}
