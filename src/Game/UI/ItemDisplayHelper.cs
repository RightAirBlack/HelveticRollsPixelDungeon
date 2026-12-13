using System.Text.Json;
using Godot;
using HelveticRollsPixelDungeon.Rendering;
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

    /// <summary>详情标题使用实例外观，每次绑定同时覆盖材质，防止复用时残留附魔。</summary>
    /// <param name="icon">标题图标。</param>
    /// <param name="app">当前数据与贴图服务。</param>
    /// <param name="item">正在查看的物品。</param>
    public static void BindInfoIcon(TextureRect icon, GameApp app, ItemInstance item)
    {
        var raw = ResolveItemIcon(app, item);
        var trimmed = PixelUiFactory.GetTrimmedTexture(raw);
        icon.Texture = trimmed ?? raw;
        icon.Material = ItemVisualEffects.GetMaterial(ItemVisualEffects.Resolve(item, trimmed != null));
        icon.Visible = icon.Texture != null;
    }

    public static Texture2D? ResolveItemIcon(GameApp app, ItemInstance item)
    {
        string sheetId = item.Def.SpriteSheetId ?? BaseVisualIds.ItemsSheet;
        if (!app.Data.Database.Sprites.TryGet(sheetId, out var sheet))
            return null;

        string key = !item.IsIdentified && item.Def.Identifiable == true && !string.IsNullOrEmpty(item.AppearanceKey)
            ? item.AppearanceKey
            : (item.Def.IconKey ?? SpriteKeys.Default);
        return app.Textures.GetNamedFrame(sheet, key)
            ?? app.Textures.GetNamedFrame(sheet, item.Def.IconKey ?? SpriteKeys.Default);
    }

    public static Texture2D? ResolveDefIcon(GameApp app, ItemDef def)
    {
        string sheetId = def.SpriteSheetId ?? BaseVisualIds.ItemsSheet;
        if (!app.Data.Database.Sprites.TryGet(sheetId, out var sheet))
            return null;
        return app.Textures.GetNamedFrame(sheet, def.IconKey ?? SpriteKeys.Default);
    }

    public static int ResolveCornerIconIndex(ItemDef def) =>
        def.CornerIconKey is { } key
        && GameApp.Instance.Data.Database.Sprites.TryGet(def.CornerSpriteSheetId ?? BaseVisualIds.ItemIconsSheet, out var sheet)
        && sheet.HasFrame(key) ? sheet.Frames.GetValueOrDefault(key, int.MaxValue) : -1;

    public static int ResolveCornerIconIndex(string defId) =>
        GameApp.Instance.Data?.Database.Items.TryGet(defId, out var def) == true ? ResolveCornerIconIndex(def) : -1;

    public static Texture2D? ResolveCornerIconTexture(string defId)
    {
        var app = GameApp.Instance;
        var db = app.Data.Database;
        return db.Items.TryGet(defId, out var def) && def.CornerIconKey is { } key
            && db.Sprites.TryGet(def.CornerSpriteSheetId ?? BaseVisualIds.ItemIconsSheet, out var sheet)
            ? PixelUiFactory.GetTrimmedTexture(app.Textures.GetNamedFrame(sheet, key)) : null;
    }

    public static string? ResolveCatalogHolderFrame(ItemDef def)
    {
        if (ResolveCornerIconIndex(def) < 0) return null;
        return def.Category switch
        {
            ItemCategories.Potion => SpriteKeys.HolderPotion,
            ItemCategories.Scroll => SpriteKeys.HolderScroll,
            ItemCategories.Ring => SpriteKeys.HolderRing,
            _ => null
        };
    }

    public static string? BuildSlotStatusBadge(ItemInstance item, bool isEquipped, out Color color) =>
        BuildSlotStatusBadge(item.Def, item.IsGun, item.IsIdentified, isEquipped, item.Charges, item.MaxCharges, out color);

    public static string? BuildSlotStatusBadge(
        ItemDef def,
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
        if (maxCharges > 0 && (def.Category is ItemCategories.Wand or ItemCategories.Artifact || def.Id == BaseItemIds.Waterskin))
        {
            color = new Color(0.55f, 0.90f, 1f);
            return $"{charges}/{maxCharges}";
        }
        return null;
    }

    public static string ResolveDisplayName(GameApp app, ItemInstance item, bool includeCount = true)
    {
        string baseName;
        if (!item.IsIdentified && item.Def.Identifiable == true && !string.IsNullOrEmpty(item.AppearanceKey))
        {
            string appKey = $"appearance.{item.AppearanceKey}";
            string localized = app.Text(appKey);
            baseName = localized == appKey ? app.Text(item.Def.NameKey) : localized;
        }
        else
        {
            baseName = app.Text(item.Def.NameKey);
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
        if (ingredientKey.StartsWith(AlchemyIngredients.CategoryPrefix, StringComparison.Ordinal))
        {
            string cat = ingredientKey[AlchemyIngredients.CategoryPrefix.Length..];
            string catKey = $"ui.alchemy.cat.{cat}";
            string loc = app.Text(catKey);
            return loc == catKey ? cat : loc;
        }
        if (ingredientKey.StartsWith(AlchemyIngredients.TagPrefix, StringComparison.Ordinal))
        {
            string tag = ingredientKey[AlchemyIngredients.TagPrefix.Length..];
            string tagKey = $"ui.alchemy.tag.{tag}";
            string loc = app.Text(tagKey);
            return loc == tagKey ? tag : loc;
        }
        if (app.Data.Database.Items.TryGet(ingredientKey, out var item))
            return app.Text(item.NameKey);
        return ingredientKey;
    }
}
