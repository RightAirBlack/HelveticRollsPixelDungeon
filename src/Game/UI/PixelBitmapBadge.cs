using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 原版 SPD 3x5 位图字体（assets/fonts/pixel_font.png）：按透明像素列自动切片，
/// 保留 1px 黑色像素描边、tracking = -1 与 baseLine = 6 的原生像素尺度。
/// </summary>
public sealed class PixelBitmapFont
{
    public const string FontResPath = "res://assets/fonts/pixel_font.png";
    public const string LatinFull =
        " !\"#$%&'()*+,-./0123456789:;<=>?@ABCDEFGHIJKLMNOPQRSTUVWXYZ[\\]^_`abcdefghijklmnopqrstuvwxyz{|}~\u007F";

    public const float Tracking = -1f;
    public const float BaseLine = 6f;

    private static PixelBitmapFont? _instance;
    public static PixelBitmapFont Instance => _instance ??= new PixelBitmapFont();

    private readonly Dictionary<char, Rect2I> _glyphs = [];

    public ImageTexture? Texture { get; }
    public int GlyphHeight { get; }

    private PixelBitmapFont()
    {
        Image? img = null;
        if (ResourceLoader.Exists(FontResPath) && ResourceLoader.Load<Texture2D>(FontResPath) is { } resTex)
            img = resTex.GetImage();

        if (img == null)
        {
            string abs = ProjectSettings.GlobalizePath(FontResPath);
            if (File.Exists(abs))
            {
                var loaded = Image.LoadFromFile(abs);
                if (loaded != null && !loaded.IsEmpty())
                    img = loaded;
            }
        }

        if (img == null || img.IsEmpty())
        {
            GD.PushError("PixelBitmapFont failed to load res://assets/fonts/pixel_font.png");
            GlyphHeight = 8;
            return;
        }

        if (img.IsCompressed())
            img.Decompress();

        GlyphHeight = Math.Max(1, img.GetHeight());
        Texture = ImageTexture.CreateFromImage(img);
        ParseGlyphs(img);
    }

    private void ParseGlyphs(Image img)
    {
        int width = img.GetWidth();
        int height = GlyphHeight;

        int pos = 0;
        while (pos < width && !IsColumnOpaque(img, pos, height))
            pos++;

        _glyphs[' '] = new Rect2I(0, 0, Math.Max(1, pos), height);

        int sep = pos;
        foreach (char ch in LatinFull)
        {
            if (ch == ' ') continue;

            while (sep < width && !IsColumnOpaque(img, sep, height))
                sep++;
            if (sep >= width)
                break;

            int start = sep;
            while (sep < width && IsColumnOpaque(img, sep, height))
                sep++;

            _glyphs[ch] = new Rect2I(start, 0, Math.Max(1, sep - start), height);
            sep++;
        }
    }

    private static bool IsColumnOpaque(Image img, int x, int height)
    {
        for (int y = 0; y < height; y++)
        {
            if (img.GetPixel(x, y).A8 != 0)
                return true;
        }
        return false;
    }

    public Rect2I GetGlyph(char ch)
    {
        if (_glyphs.TryGetValue(ch, out var rect))
            return rect;
        if (_glyphs.TryGetValue('?', out var fallback))
            return fallback;
        return new Rect2I(0, 0, 4, GlyphHeight);
    }

    public float MeasureWidth(string? text)
    {
        if (string.IsNullOrEmpty(text))
            return 0f;

        float total = 0f;
        for (int i = 0; i < text.Length; i++)
            total += GetGlyph(text[i]).Size.X;

        if (text.Length > 1)
            total += Tracking * (text.Length - 1);

        return MathF.Max(0f, total);
    }

    public void DrawText(CanvasItem canvas, string text, Vector2 pos, float pixelScale, Color color)
    {
        if (Texture == null || string.IsNullOrEmpty(text) || pixelScale <= 0f)
            return;

        float cursorX = pos.X;
        for (int i = 0; i < text.Length; i++)
        {
            Rect2I src = GetGlyph(text[i]);
            // 对齐整数像素边缘，避免 0.8x 等小数缩放时字符之间出现 1px 缝隙
            float x0 = MathF.Round(cursorX);
            float x1 = MathF.Round(cursorX + src.Size.X * pixelScale);
            float y0 = MathF.Round(pos.Y);
            float y1 = MathF.Round(pos.Y + src.Size.Y * pixelScale);
            var dst = new Rect2(x0, y0, MathF.Max(1f, x1 - x0), MathF.Max(1f, y1 - y0));

            canvas.DrawTextureRectRegion(Texture, dst, src, color);
            cursorX += (src.Size.X + Tracking) * pixelScale;
        }
    }
}

public readonly record struct BadgeEntry(string Text, Color Color);

/// <summary>
/// 物品槽四角原版位图角标绘制层：默认 1.0x 原版像素尺度，
/// 仅当单个角标超宽或同一水平边左右两枚角标总宽超过槽内可用宽度时才按需等比缩小。
/// </summary>
public partial class ItemSlotBadgeOverlay : Control
{
    private const float SpdShrinkStep = 0.8f;
    private const float MinShrinkScale = 0.5f;

    private float _basePixelScale;
    private readonly int _marginLeft;
    private readonly int _marginTop;
    private readonly int _marginRight;
    private readonly int _marginBottom;

    private BadgeEntry? _topLeft;
    private BadgeEntry? _topRight;
    private BadgeEntry? _bottomLeft;
    private BadgeEntry? _bottomRight;
    private Texture2D? _topRightIcon;
    private Color _topRightIconColor = Colors.White;

    public ItemSlotBadgeOverlay(float basePixelScale, int marginLeft = 0, int marginTop = 0, int marginRight = 0, int marginBottom = 0)
    {
        _basePixelScale = MathF.Max(1f, basePixelScale);
        _marginLeft = marginLeft;
        _marginTop = marginTop;
        _marginRight = marginRight;
        _marginBottom = marginBottom;

        MouseFilter = MouseFilterEnum.Ignore;
        TextureFilter = TextureFilterEnum.Nearest;
    }

    public void SetBasePixelScale(float scale)
    {
        float clamped = MathF.Max(1f, scale);
        if (MathF.Abs(_basePixelScale - clamped) < 0.001f)
            return;

        _basePixelScale = clamped;
        QueueRedraw();
    }

    public void SetBadges(BadgeEntry? topLeft, BadgeEntry? topRight, BadgeEntry? bottomLeft, BadgeEntry? bottomRight)
    {
        if (Nullable.Equals(_topLeft, topLeft)
            && Nullable.Equals(_topRight, topRight)
            && Nullable.Equals(_bottomLeft, bottomLeft)
            && Nullable.Equals(_bottomRight, bottomRight))
            return;

        _topLeft = topLeft;
        _topRight = topRight;
        _bottomLeft = bottomLeft;
        _bottomRight = bottomRight;
        QueueRedraw();
    }

    public void SetTopRightIcon(Texture2D? icon, Color? color = null)
    {
        Color c = color ?? Colors.White;
        if (_topRightIcon == icon && _topRightIconColor == c)
            return;

        _topRightIcon = icon;
        _topRightIconColor = c;
        QueueRedraw();
    }

    public void Clear()
    {
        bool hadIcon = _topRightIcon != null;
        _topRightIcon = null;
        _topRightIconColor = Colors.White;
        SetBadges(null, null, null, null);
        if (hadIcon) QueueRedraw();
    }

    public override void _Draw()
    {
        if (Size.X <= 1f || Size.Y <= 1f)
            return;

        var font = PixelBitmapFont.Instance;
        float availLogicalW = MathF.Max(1f, (Size.X / _basePixelScale) - (_marginLeft + _marginRight));

        (float tlScale, float trScale) = ResolveRowScales(font, _topLeft?.Text, _topRight?.Text, availLogicalW);
        (float blScale, float brScale) = ResolveRowScales(font, _bottomLeft?.Text, _bottomRight?.Text, availLogicalW);

        float mL = _marginLeft * _basePixelScale;
        float mT = _marginTop * _basePixelScale;
        float mR = _marginRight * _basePixelScale;
        float mB = _marginBottom * _basePixelScale;

        if (_topLeft is { } tl && !string.IsNullOrEmpty(tl.Text))
        {
            float s = _basePixelScale * tlScale;
            font.DrawText(this, tl.Text, new Vector2(mL, mT), s, tl.Color);
        }

        if (_topRightIcon != null)
        {
            float s = _basePixelScale;
            Vector2 sz = _topRightIcon.GetSize() * s;
            float iconX;
            float iconY;
            if (Size.X / s >= 24f || Size.Y / s >= 24f)
            {
                iconX = Size.X - mR - (8f * s + sz.X) * 0.5f;
                iconY = mT + (8f * s - sz.Y) * 0.5f;
            }
            else
            {
                iconX = Size.X - mR - sz.X;
                iconY = mT;
            }
            DrawTextureRect(_topRightIcon, new Rect2(MathF.Round(iconX), MathF.Round(iconY), sz.X, sz.Y), false, _topRightIconColor);
        }
        else if (_topRight is { } tr && !string.IsNullOrEmpty(tr.Text))
        {
            float s = _basePixelScale * trScale;
            float w = font.MeasureWidth(tr.Text) * s;
            font.DrawText(this, tr.Text, new Vector2(Size.X - mR - w, mT), s, tr.Color);
        }

        if (_bottomLeft is { } bl && !string.IsNullOrEmpty(bl.Text))
        {
            float s = _basePixelScale * blScale;
            // 对照 SPD ItemSlot: height - baseLine - 1 - margin.bottom，第 8 行为下伸部预留
            float y = Size.Y - mB - (PixelBitmapFont.BaseLine + 1f) * s;
            font.DrawText(this, bl.Text, new Vector2(mL, y), s, bl.Color);
        }

        if (_bottomRight is { } br && !string.IsNullOrEmpty(br.Text))
        {
            float s = _basePixelScale * brScale;
            float w = font.MeasureWidth(br.Text) * s;
            float y = Size.Y - mB - (PixelBitmapFont.BaseLine + 1f) * s;
            font.DrawText(this, br.Text, new Vector2(Size.X - mR - w, y), s, br.Color);
        }
    }

    private static (float leftScale, float rightScale) ResolveRowScales(
        PixelBitmapFont font,
        string? leftText,
        string? rightText,
        float availLogicalW)
    {
        float wL = font.MeasureWidth(leftText);
        float wR = font.MeasureWidth(rightText);
        if (wL <= 0f && wR <= 0f)
            return (1f, 1f);

        float neededW = wL > 0f && wR > 0f ? wL + wR : MathF.Max(wL, wR);
        float s = ComputeFitScale(neededW, availLogicalW);
        return (s, s);
    }

    private static float ComputeFitScale(float neededW, float availW)
    {
        if (neededW <= availW)
            return 1f;
        if (neededW * SpdShrinkStep <= availW)
            return SpdShrinkStep;

        return Math.Clamp(availW / MathF.Max(1f, neededW), MinShrinkScale, SpdShrinkStep);
    }
}
