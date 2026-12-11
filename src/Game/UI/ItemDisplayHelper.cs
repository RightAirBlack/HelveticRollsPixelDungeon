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

    public static int ResolveCornerIconIndex(ItemDefinition def) => def.CornerIconIndex ?? -1;

    public static int ResolveCornerIconIndex(string definitionId) =>
        GameApp.Instance.Data?.Database.Items.TryGet(definitionId, out var def) == true ? ResolveCornerIconIndex(def) : -1;

    public static Texture2D? ResolveCornerIconTexture(string definitionId) =>
        PixelUiFactory.GetTrimmedItemCornerIcon(ResolveCornerIconIndex(definitionId));

    public static int ResolveCatalogHolderFrame(ItemDefinition def)
    {
        if (ResolveCornerIconIndex(def) < 0) return -1;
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
