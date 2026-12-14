using System.Globalization;
using Godot;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;
using Tags = HelveticRolls.Core.Data.RichTextConstants;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>在主线程将行内精灵解析为按实际显示尺寸采样的纹理。</summary>
public static class RichTextSpriteResolver
{
    private static readonly string DisplayTarget = Tags.UiPrefix + PixelUiFactory.GetIconId(UiIcon.Display);
    private static readonly Dictionary<(string Target, int Height, bool Trim, bool LandscapeDisplay), ImageTexture> Cache = [];
    private static readonly char[] SheetSeparators = ['/', '#', '@'];

    public static void ClearCache()
    {
        Cache.Clear();
        PixelUiFactory.ClearFrameCaches();
    }

    /// <summary>先确定基准高度，再叠加倍率。相同目标、最终高度和裁剪选项共用一次采样结果。</summary>
    /// <param name="target">富文本节点给出的资源地址。</param>
    /// <param name="fontSize">当前段落有效正文字号。</param>
    /// <param name="defaultScaleFactor">未指定像素高度时相对字号的倍率。</param>
    /// <param name="scale">基准高度的额外倍率。</param>
    /// <param name="size">可选的基准像素高度。</param>
    /// <param name="trim">是否先去除透明边，默认保留帧画布。</param>
    /// <returns>居中嵌入的等比纹理，解析失败时返回空值。</returns>
    public static Texture2D? Resolve(string target, int fontSize, float defaultScaleFactor = 1.1f,
        float? scale = null, int? size = null, bool? trim = null)
    {
        if (string.IsNullOrWhiteSpace(target) || GameApp.Instance is not { Data.Database: { } db, Textures: { } textures })
            return Failed(target);

        int targetH = size.HasValue ? Math.Clamp(size.Value, 6, 256)
            : Math.Max(8, (int)MathF.Round(fontSize * defaultScaleFactor));
        if (scale.HasValue)
            targetH = (int)Math.Clamp(MathF.Round(targetH * scale.Value), 6f, 256f);

        // 显示设置图标随窗口方向变化，旋转后不能复用另一方向的采样结果。
        var key = (target, targetH, trim ?? false, target == DisplayTarget && PixelUiFactory.LandscapeDisplay);
        if (Cache.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;

        if (target.StartsWith(Tags.MobPrefix, StringComparison.Ordinal))
            return db.Mobs.TryGet(target[Tags.MobPrefix.Length..], out var mob)
                && mob.SpriteSheetId is { } spriteId && db.Sprites.TryGet(spriteId, out var sheet)
                ? GameApp.Instance.MobSprites.Preview(sheet, trim ?? false, targetH) ?? Failed(target)
                : Failed(target);

        var raw = ResolveSource(target, db, textures);
        if (raw == null || !GodotObject.IsInstanceValid(raw)) return Failed(target);
        if (trim == true) raw = PixelUiFactory.GetTrimmedTexture(raw);
        if (raw == null || !GodotObject.IsInstanceValid(raw)) return Failed(target);

        using var image = PixelUiFactory.ReadTextureImage(raw);
        if (image == null || image.IsEmpty()) return Failed(target);
        ScaleFrame(image, targetH);
        var texture = ImageTexture.CreateFromImage(image);
        Cache[key] = texture;
        return texture;
    }

    /// <summary>小帧以最近邻保留像素边缘，大帧以 Lanczos 抗混叠。预采样不会改变整段文字的过滤模式。</summary>
    /// <param name="image">当前帧的独立像素副本。</param>
    /// <param name="targetH">行内显示高度。</param>
    internal static void ScaleFrame(Image image, int targetH)
    {
        int srcW = image.GetWidth(), srcH = image.GetHeight();
        int targetW = Math.Max(1, (int)MathF.Round(targetH * ((float)srcW / Math.Max(1, srcH))));
        var interpolation = Math.Max(srcW, srcH) <= 32 ? Image.Interpolation.Nearest : Image.Interpolation.Lanczos;
        if (srcW != targetW || srcH != targetH)
            image.Resize(targetW, targetH, interpolation);
    }

    /// <summary>按前缀分派资源，保留定义 ID 的命名空间与大小写，支持完整图集与坐标裁剪寻址。</summary>
    /// <param name="target">完整资源地址。</param>
    /// <param name="db">当前数据包快照。</param>
    /// <param name="textures">与当前快照配套的纹理加载器。</param>
    /// <returns>尚未裁剪和缩放的原始帧。</returns>
    private static Texture2D? ResolveSource(string target, GameDatabase db, ModTextureLoader textures)
    {
        if (target.StartsWith(Tags.ItemPrefix, StringComparison.Ordinal))
            return db.Items.TryGet(target[Tags.ItemPrefix.Length..], out var item)
                ? Frame(item.SpriteSheetId ?? BaseVisualIds.ItemsSheet, item.IconKey ?? SpriteKeys.Default) : null;

        if (target.StartsWith(Tags.HeroPrefix, StringComparison.Ordinal))
            return db.Heroes.TryGet(target[Tags.HeroPrefix.Length..], out var hero)
                && hero.SpriteSheetId is { } sheetId && db.Sprites.TryGet(sheetId, out var heroSheet)
                ? PixelUiFactory.GetHeroAvatar(heroSheet, armorTier: 0, scale: 1, fullSprite: true) : null;

        if (target.StartsWith(Tags.FacilityPrefix, StringComparison.Ordinal))
            return db.Facilities.TryGet(target[Tags.FacilityPrefix.Length..], out var facility)
                && db.Sprites.TryGet(facility.SpriteId, out var facSheet)
                ? textures.GetNamedFrame(facSheet, facility.DefaultFrame) ?? textures.GetIdleFrame(facSheet) : null;

        if (target.StartsWith(Tags.BuffPrefix, StringComparison.Ordinal))
            return db.Buffs.TryGet(target[Tags.BuffPrefix.Length..], out var buff)
                ? PixelUiFactory.GetBuffIcon(buff, large: true, scale: 1) : null;

        if (target.StartsWith(Tags.BuffIconPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.BuffIcons, target[Tags.BuffIconPrefix.Length..]);

        if (target.StartsWith(Tags.SmallBuffPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.SmallBuffIcons, target[Tags.SmallBuffPrefix.Length..]);

        if (target.StartsWith(Tags.BadgePrefix, StringComparison.Ordinal))
        {
            string id = target[Tags.BadgePrefix.Length..];
            return db.Badges.TryGet(id, out var badge)
                ? Frame(badge.SpriteSheetId ?? BaseVisualIds.Badges, badge.IconKey ?? SpriteKeys.Default)
                : Frame(BaseVisualIds.Badges, id);
        }

        if (target.StartsWith(Tags.UiPrefix, StringComparison.Ordinal))
            return PixelUiFactory.GetIcon(target[Tags.UiPrefix.Length..], scale: 1);

        if (target.StartsWith(Tags.TalentPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.TalentIcons, target[Tags.TalentPrefix.Length..]);

        if (target.StartsWith(Tags.HeroIconPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.HeroIcons, target[Tags.HeroIconPrefix.Length..]);

        if (target.StartsWith(Tags.SpellPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.SpellIcons, target[Tags.SpellPrefix.Length..]);

        if (target.StartsWith(Tags.TextIconPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.TextIcons, target[Tags.TextIconPrefix.Length..]);

        if (target.StartsWith(Tags.ItemIconPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.ItemIconsSheet, target[Tags.ItemIconPrefix.Length..]);

        if (target.StartsWith(Tags.SpeckPrefix, StringComparison.Ordinal))
            return Frame(BaseVisualIds.Specks, target[Tags.SpeckPrefix.Length..]);

        if (target.StartsWith(Tags.SheetPrefix, StringComparison.Ordinal))
            return ResolveSheet(target[Tags.SheetPrefix.Length..], db, textures);

        if (target.StartsWith(Tags.ResourcePrefix, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(Tags.UserPrefix, StringComparison.OrdinalIgnoreCase))
            return ResolveDirectPath(target, textures);

        return null;

        Texture2D? Frame(string? id, string name) =>
            id != null && db.Sprites.TryGet(id, out var sheet) ? textures.GetNamedFrame(sheet, name) : null;
    }

    /// <summary>解析 sheet:&lt;id&gt; 及其可选的 /帧名、#序号、@列,行 或 @x,y,w,h 定位。</summary>
    private static Texture2D? ResolveSheet(string spec, GameDatabase db, ModTextureLoader textures)
    {
        if (string.IsNullOrWhiteSpace(spec)) return null;
        int sep = spec.IndexOfAny(SheetSeparators);
        string sheetId = sep < 0 ? spec : spec[..sep];
        if (!db.Sprites.TryGet(sheetId, out var sheet)) return null;

        if (sep < 0)
            return textures.GetNamedFrame(sheet, SpriteKeys.Default)
                ?? textures.GetIdleFrame(sheet)
                ?? textures.GetFrame(sheet, 0);

        char kind = spec[sep];
        string loc = spec[(sep + 1)..];
        if (loc.Length == 0) return null;

        switch (kind)
        {
            case '/':
                return textures.GetNamedFrame(sheet, loc);
            case '#':
                return int.TryParse(loc, NumberStyles.Integer, CultureInfo.InvariantCulture, out int frameIndex)
                    && frameIndex >= 0
                    ? textures.GetFrame(sheet, frameIndex)
                    : null;
            case '@':
            {
                string[] nums = loc.Split(',');
                if (nums.Length == 2
                    && sheet.FrameWidth > 0 && sheet.FrameHeight > 0
                    && TryParseInt(nums[0], out int col) && col >= 0
                    && TryParseInt(nums[1], out int row) && row >= 0)
                {
                    return textures.GetRegion(sheet.TexturePath,
                        new Rect2I(col * sheet.FrameWidth, row * sheet.FrameHeight, sheet.FrameWidth, sheet.FrameHeight));
                }
                if (nums.Length == 4 && TryParseRect(nums, out var rect))
                    return textures.GetRegion(sheet.TexturePath, rect);
                return null;
            }
            default:
                return null;
        }
    }

    /// <summary>解析 res:// 或 user:// 直接图片，支持尾部 @x,y,w,h 像素矩形裁剪。</summary>
    private static Texture2D? ResolveDirectPath(string target, ModTextureLoader textures)
    {
        int at = target.LastIndexOf('@');
        if (at > 0)
        {
            string[] nums = target[(at + 1)..].Split(',');
            if (nums.Length == 4 && TryParseRect(nums, out var rect))
                return textures.GetRegion(target[..at], rect);
        }
        return textures.LoadTexture(target) ?? PixelUiFactory.LoadRawTexture(target);
    }

    private static bool TryParseInt(string raw, out int value) =>
        int.TryParse(raw.AsSpan().Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    private static bool TryParseRect(string[] parts, out Rect2I rect)
    {
        rect = default;
        if (parts.Length != 4
            || !TryParseInt(parts[0], out int x) || x < 0
            || !TryParseInt(parts[1], out int y) || y < 0
            || !TryParseInt(parts[2], out int w) || w <= 0
            || !TryParseInt(parts[3], out int h) || h <= 0)
            return false;
        rect = new Rect2I(x, y, w, h);
        return true;
    }

    private static Texture2D? Failed(string target)
    {
        GD.PushWarning($"[RichText] Failed to resolve inline sprite: {target}");
        return null;
    }
}
