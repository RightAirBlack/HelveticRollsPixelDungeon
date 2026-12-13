using Godot;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.UI;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>地图按各自的动作时钟取帧，所有 UI 则共享同一图集的待机时间线。</summary>
internal sealed class MobSpriteRenderer(ModTextureLoader textures)
{
    private readonly Dictionary<(string Sheet, bool Trim, int Height), PreviewClip> _clips = [];
    private SceneTree? _tree;

    /// <summary>地图和预览的常驻外观统一在此解析，战斗闪烁和淡出留给地图节点。</summary>
    /// <param name="sheet">怪物图集。</param>
    /// <param name="index">动作帧索引，省略时取待机首帧或静态待机图。</param>
    /// <returns>保留原始画布的怪物帧。</returns>
    public Texture2D? Frame(SpriteSheetDef sheet, int? index = null)
    {
        if (index is int frame) return textures.GetFrame(sheet, frame);
        if (sheet.Animations.TryGetValue(SpriteKeys.Idle, out var idle) && idle.Frames.Count > 0
            && textures.GetFrame(sheet, idle.Frames[0]) is { } first) return first;
        return textures.GetIdleFrame(sheet);
    }

    /// <summary>同一尺寸的所有控件复用动态纹理，行内图片无需重新排版。</summary>
    /// <param name="sheet">怪物图集。</param>
    /// <param name="trim">是否按全部待机帧的可见区域并集裁剪。</param>
    /// <param name="height">行内目标高度，零表示保留原始像素尺寸。</param>
    /// <returns>可直接绑定到图标槽或富文本的纹理。</returns>
    public Texture2D? Preview(SpriteSheetDef sheet, bool trim = true, int height = 0)
    {
        var key = (sheet.Id, trim, height);
        if (_clips.TryGetValue(key, out var cached)) return cached.Texture;

        sheet.Animations.TryGetValue(SpriteKeys.Idle, out var idle);
        var frames = new List<Image>();
        var images = new Dictionary<int, Image>();
        if (idle != null)
        {
            foreach (int index in idle.Frames)
            {
                if (!images.TryGetValue(index, out var image))
                {
                    if (Frame(sheet, index) is not { } source || PixelUiFactory.ReadTextureImage(source) is not { } pixels)
                        continue;
                    image = pixels;
                    images.Add(index, image);
                }
                frames.Add(image);
            }
        }
        if (frames.Count == 0)
        {
            if (Frame(sheet) is not { } source || PixelUiFactory.ReadTextureImage(source) is not { } pixels)
                return null;
            frames.Add(pixels);
        }

        var unique = frames.Distinct().ToArray();
        if (trim) TrimFrames(unique);
        if (height > 0)
            foreach (var image in unique) RichTextSpriteResolver.ScaleFrame(image, height);

        var clip = new PreviewClip(unique.Length == 1 ? unique : frames.ToArray(), Math.Max(1, idle?.Fps ?? 1));
        _clips.Add(key, clip);
        if (trim) PixelUiFactory.RegisterTrimmedAnimation(clip.Texture);
        if (unique.Length > 1 && _tree == null && Engine.GetMainLoop() is SceneTree tree)
        {
            _tree = tree;
            tree.ProcessFrame += Tick;
        }
        return clip.Texture;
    }

    /// <summary>所有帧使用同一裁剪框，保留动作位移，防止待机时图标抖动。</summary>
    /// <param name="images">去重后的待机帧像素副本。</param>
    private static void TrimFrames(Image[] images)
    {
        Rect2I bounds = default;
        foreach (var image in images)
        {
            var used = image.GetUsedRect();
            if (used.HasArea()) bounds = bounds.HasArea() ? bounds.Merge(used) : used;
        }
        if (!bounds.HasArea()) return;
        foreach (var image in images)
        {
            using var cropped = image.GetRegion(bounds);
            image.CopyFrom(cropped);
        }
    }

    private void Tick()
    {
        double seconds = Time.GetTicksMsec() / 1000.0;
        foreach (var clip in _clips.Values) clip.Advance(seconds);
    }

    public void Clear()
    {
        if (GodotObject.IsInstanceValid(_tree)) _tree!.ProcessFrame -= Tick;
        _tree = null;
        foreach (var clip in _clips.Values) clip.Dispose();
        _clips.Clear();
    }

    private sealed class PreviewClip(Image[] frames, double fps) : IDisposable
    {
        private Image _current = frames[(int)(Time.GetTicksMsec() / 1000.0 * fps % frames.Length)];
        private ImageTexture? _texture;
        public ImageTexture Texture => _texture ??= ImageTexture.CreateFromImage(_current);

        /// <summary>缓存独占纹理或连续重复帧时跳过上传，重新显示后按全局时间追帧。</summary>
        /// <param name="seconds">所有预览共享的时钟秒数。</param>
        public void Advance(double seconds)
        {
            if (frames.Length == 1 || Texture.GetReferenceCount() <= 1) return;
            var next = frames[(int)(seconds * fps % frames.Length)];
            if (next == _current) return;
            Texture.Update(next);
            _current = next;
        }

        public void Dispose()
        {
            foreach (var image in frames.Distinct()) image.Dispose();
        }
    }
}
