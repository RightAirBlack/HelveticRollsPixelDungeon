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
    private readonly Dictionary<(string Path, int Frame, int W, int H), AtlasTexture> _frames = [];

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
                ? ProjectSettings.GlobalizePath(path)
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

    public AtlasTexture? GetFrame(SpriteSheetDefinition sheet, int frameIndex)
    {
        var baseTex = LoadTexture(sheet.TexturePath);
        if (baseTex == null || sheet.FrameWidth <= 0 || sheet.FrameHeight <= 0) return null;

        var key = (sheet.TexturePath, frameIndex, sheet.FrameWidth, sheet.FrameHeight);
        if (_frames.TryGetValue(key, out var cached)) return cached;

        int texWidth = baseTex.GetWidth();
        int cols = Math.Max(1, texWidth / sheet.FrameWidth);
        int col = frameIndex % cols;
        int row = frameIndex / cols;
        var atlas = new AtlasTexture
        {
            Atlas = baseTex,
            Region = new Rect2(col * sheet.FrameWidth, row * sheet.FrameHeight, sheet.FrameWidth, sheet.FrameHeight),
            FilterClip = true
        };
        _frames[key] = atlas;
        return atlas;
    }

    public AtlasTexture? GetNamedFrame(SpriteSheetDefinition sheet, string frameName)
    {
        int index = sheet.Frames.TryGetValue(frameName, out int found)
            ? found
            : (sheet.Frames.TryGetValue("default", out int fallback) ? fallback : 0);
        return GetFrame(sheet, index);
    }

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
