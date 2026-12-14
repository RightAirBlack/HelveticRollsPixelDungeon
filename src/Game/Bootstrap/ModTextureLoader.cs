using Godot;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.Bootstrap;

/// <summary>
/// 贴图与图集切帧缓存管理器：
/// 支持内置 res:// 资源、未预导入时的物理路径兜底，以及外部 user://mods 下的高清 PNG 动态加载。
/// </summary>
public sealed class ModTextureLoader
{
    private readonly Dictionary<string, Texture2D> _textures = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Path, Rect2I Region), AtlasTexture> _frames = [];

    public Texture2D? LoadTexture(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        if (_textures.TryGetValue(path, out var cached)) return cached;

        Texture2D? loaded = null;
        if (path.StartsWith("res://", StringComparison.OrdinalIgnoreCase))
        {
            if (ResourceLoader.Exists(path))
                loaded = ResourceLoader.Load<Texture2D>(path);
            if (loaded == null)
            {
                string globalized = ProjectSettings.GlobalizePath(path);
                if (File.Exists(globalized)) loaded = LoadExternalImageTexture(globalized);
            }
        }
        else
        {
            string resolved = path.StartsWith("user://", StringComparison.OrdinalIgnoreCase)
                ? (GameApp.Instance.Files?.ResolvePhysicalPath(path) ?? ProjectSettings.GlobalizePath(path))
                : path;
            if (File.Exists(resolved))
                loaded = LoadExternalImageTexture(resolved);
        }

        if (loaded != null)
            _textures[path] = loaded;
        else
            GD.PushWarning($"[Texture] Failed to load texture: {path}");
        return loaded;
    }

    public AtlasTexture? GetFrame(SpriteSheetDef sheet, int frameIndex)
    {
        var baseTex = LoadTexture(sheet.TexturePath);
        if (baseTex == null || sheet.FrameWidth <= 0 || sheet.FrameHeight <= 0) return null;

        int cols = Math.Max(1, baseTex.GetWidth() / sheet.FrameWidth);
        if (sheet.FrameColumns is int declared && (declared != cols || baseTex.GetWidth() < sheet.FrameWidth
            || frameIndex < 0 || frameIndex / cols >= baseTex.GetHeight() / sheet.FrameHeight))
        {
            GD.PushWarning($"[Texture] Frame {frameIndex} on {sheet.Id} does not fit the texture grid ({declared} declared columns).");
            return null;
        }

        return GetRegion(sheet.TexturePath, baseTex, new Rect2I(frameIndex % cols * sheet.FrameWidth,
            frameIndex / cols * sheet.FrameHeight, sheet.FrameWidth, sheet.FrameHeight));
    }

    internal AtlasTexture? GetRegion(string path, Rect2I region) =>
        LoadTexture(path) is { } texture ? GetRegion(path, texture, region) : null;

    internal AtlasTexture? GetRegion(string path, Texture2D texture, Rect2I region)
    {
        if (region.Position.X < 0 || region.Position.Y < 0 || region.Size.X <= 0 || region.Size.Y <= 0
            || region.Position.X > texture.GetWidth() - region.Size.X
            || region.Position.Y > texture.GetHeight() - region.Size.Y) return null;
        var key = (path, region);
        if (_frames.TryGetValue(key, out var cached)) return cached;
        return _frames[key] = new AtlasTexture { Atlas = texture, Region = region, FilterClip = true };
    }

    /// <summary>网格帧与不规则像素矩形共用命名帧入口和缓存。</summary>
    /// <param name="sheet">图集定义。</param>
    /// <param name="frameName">完整帧名。</param>
    /// <returns>未知帧或越界矩形返回空值。</returns>
    public AtlasTexture? GetNamedFrame(SpriteSheetDef sheet, string frameName)
    {
        if (sheet.Frames.TryGetValue(frameName, out int index)) return GetFrame(sheet, index);
        return sheet.Regions.TryGetValue(frameName, out var rect) && LoadTexture(sheet.TexturePath) is { } texture
            ? GetRegion(sheet.TexturePath, texture, new Rect2I(rect[0], rect[1], rect[2], rect[3])) : null;
    }

    /// <summary>角色静态预览优先使用待机命名帧，纯动画图集取待机序列的首帧。</summary>
    /// <param name="sheet">角色图集。</param>
    /// <returns>待机纹理，缺少待机定义时返回空值。</returns>
    public AtlasTexture? GetIdleFrame(SpriteSheetDef sheet) =>
        GetNamedFrame(sheet, SpriteKeys.IdleFrame)
        ?? (sheet.Animations.TryGetValue(SpriteKeys.Idle, out var idle) && idle.Frames.Count > 0
            ? GetFrame(sheet, idle.Frames[0]) : null);

    private static ImageTexture? LoadExternalImageTexture(string physicalPath)
    {
        var image = Image.LoadFromFile(physicalPath);
        if (image == null || image.IsEmpty()) return null;
        return ImageTexture.CreateFromImage(image);
    }

    public void ClearCache()
    {
        _frames.Clear();
        _textures.Clear();
    }
}
