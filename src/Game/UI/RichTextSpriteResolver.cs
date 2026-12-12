using Godot;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;
using Tags = HelveticRolls.Core.Data.RichTextConstants;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>在主线程将行内精灵解析为按实际显示尺寸采样的纹理。</summary>
public static class RichTextSpriteResolver
{
    private static readonly Dictionary<(string Target, int Height, bool Trim), ImageTexture> Cache = [];
    private static readonly Dictionary<string, UiIcon> Icons = Enum.GetValues<UiIcon>()
        .ToDictionary(icon => icon.ToString().Replace("_", ""), StringComparer.OrdinalIgnoreCase);

    public static void ClearCache()
    {
        Cache.Clear();
        PixelUiFactory.ClearFrameCaches();
    }

    /// <summary>先确定基准高度，再叠加倍率。相同目标、最终高度和裁剪选项共用一次采样结果。</summary>
    /// <param name="target">富文本节点给出的资源地址。</param>
    /// <param name="fontSize">当前正文字号。</param>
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

        var key = (target, targetH, trim ?? false);
        if (Cache.TryGetValue(key, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;

        var raw = ResolveSource(target, db, textures);
        if (raw == null || !GodotObject.IsInstanceValid(raw)) return Failed(target);
        if (trim == true) raw = PixelUiFactory.GetTrimmedTexture(raw);
        if (raw == null || !GodotObject.IsInstanceValid(raw)) return Failed(target);

        using var image = PixelUiFactory.ReadTextureImage(raw);
        if (image == null || image.IsEmpty()) return Failed(target);
        var texture = ScaleFrame(image, targetH);
        if (texture == null) return Failed(target);
        Cache[key] = texture;
        return texture;
    }

    /// <summary>小帧以最近邻保留像素边缘，大帧以 Lanczos 抗混叠。预采样不会改变整段文字的过滤模式。</summary>
    /// <param name="image">当前帧的独立像素副本。</param>
    /// <param name="targetH">行内显示高度。</param>
    /// <returns>等比缩放后的纹理。</returns>
    private static ImageTexture? ScaleFrame(Image image, int targetH)
    {
        int srcW = image.GetWidth(), srcH = image.GetHeight();
        int targetW = Math.Max(1, (int)MathF.Round(targetH * ((float)srcW / Math.Max(1, srcH))));
        var interpolation = Math.Max(srcW, srcH) <= 32 ? Image.Interpolation.Nearest : Image.Interpolation.Lanczos;
        if (srcW != targetW || srcH != targetH)
            image.Resize(targetW, targetH, interpolation);
        return ImageTexture.CreateFromImage(image);
    }

    /// <summary>按前缀分派资源，保留定义 ID 的命名空间与大小写，图集只用首个斜线分隔帧名。</summary>
    /// <param name="target">完整资源地址。</param>
    /// <param name="db">当前数据包快照。</param>
    /// <param name="textures">与当前快照配套的纹理加载器。</param>
    /// <returns>尚未裁剪和缩放的原始帧。</returns>
    private static Texture2D? ResolveSource(string target, GameDatabase db, ModTextureLoader textures)
    {
        if (target.StartsWith(Tags.ItemPrefix, StringComparison.Ordinal))
            return db.Items.TryGet(target[Tags.ItemPrefix.Length..], out var item)
                ? Frame(item.SpriteSheetId, item.IconKey ?? SpriteKeys.Default) : null;

        if (target.StartsWith(Tags.MobPrefix, StringComparison.Ordinal))
            return db.Mobs.TryGet(target[Tags.MobPrefix.Length..], out var mob)
                ? Frame(mob.SpriteSheetId, SpriteKeys.Idle) : null;

        if (target.StartsWith(Tags.BuffPrefix, StringComparison.Ordinal))
        {
            if (!db.Buffs.TryGet(target[Tags.BuffPrefix.Length..], out var buff) ||
                !db.Sprites.TryGet(BaseVisualIds.BuffIcons, out var sheet)) return null;
            string name = buff.IconKey ?? SpriteKeys.Default;
            if (sheet.Frames.TryGetValue(name, out int index) &&
                PixelUiFactory.GetBuffIcon(index, large: true, scale: 1) is { } large) return large;
            return textures.GetNamedFrame(sheet, name);
        }

        if (target.StartsWith(Tags.UiPrefix, StringComparison.OrdinalIgnoreCase))
            return Icons.TryGetValue(target[Tags.UiPrefix.Length..].Replace("_", ""), out var icon)
                ? PixelUiFactory.GetIcon(icon, scale: 1) : null;

        if (target.StartsWith(Tags.SheetPrefix, StringComparison.Ordinal))
        {
            string id = target[Tags.SheetPrefix.Length..];
            int slash = id.IndexOf('/');
            return slash < 0 ? Frame(id, SpriteKeys.Default) : Frame(id[..slash], id[(slash + 1)..]);
        }

        if (target.StartsWith(Tags.ResourcePrefix, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(Tags.UserPrefix, StringComparison.OrdinalIgnoreCase))
            return textures.LoadTexture(target) ?? PixelUiFactory.LoadRawTexture(target);

        return null;

        Texture2D? Frame(string? id, string name) =>
            id != null && db.Sprites.TryGet(id, out var sheet) ? textures.GetNamedFrame(sheet, name) : null;
    }

    private static Texture2D? Failed(string target)
    {
        GD.PushWarning($"[RichText] Failed to resolve inline sprite: {target}");
        return null;
    }
}
