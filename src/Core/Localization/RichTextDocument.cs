using System.Globalization;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Localization;

public enum RichTextSizeMode { RelativeScale, Offset, Pixels }

/// <summary>支持相对倍率（默认/x/%）、相对偏移（+/-）与显式像素（px）的响应式字号规格。</summary>
/// <param name="Mode">字号计算模式。</param>
/// <param name="Value">对应模式下的倍率、偏移量或像素值。</param>
public readonly record struct RichTextSizeSpec(RichTextSizeMode Mode, float Value)
{
    public const int MinFontSize = 6;
    public const int MaxFontSize = 128;

    /// <summary>按当前基准字号解析最终渲染像素字号。</summary>
    /// <param name="currentFontSize">外层生效字号。</param>
    /// <returns>限幅后的整型像素字号。</returns>
    public int Resolve(int currentFontSize)
    {
        int resolved = Mode switch
        {
            RichTextSizeMode.RelativeScale => (int)MathF.Round(currentFontSize * Value),
            RichTextSizeMode.Offset => currentFontSize + (int)MathF.Round(Value),
            RichTextSizeMode.Pixels => (int)MathF.Round(Value),
            _ => currentFontSize
        };
        return Math.Clamp(resolved, MinFontSize, MaxFontSize);
    }

    /// <summary>解析字号字符串（如 1.5、1.5x、120%、+2、-2、20px）。</summary>
    /// <param name="raw">原始字号参数文本。</param>
    /// <param name="spec">解析成功的字号规格。</param>
    /// <returns>格式与范围均合法时返回 true。</returns>
    public static bool TryParse(ReadOnlySpan<char> raw, out RichTextSizeSpec spec)
    {
        spec = default;
        var span = raw.Trim();
        if (span.IsEmpty) return false;

        if (span.EndsWith("px", StringComparison.OrdinalIgnoreCase))
        {
            var num = span[..^2].Trim();
            if (!int.TryParse(num, NumberStyles.Integer, CultureInfo.InvariantCulture, out int px)
                || px < MinFontSize || px > MaxFontSize)
                return false;
            spec = new(RichTextSizeMode.Pixels, px);
            return true;
        }

        if (span[^1] == '%')
        {
            var num = span[..^1].Trim();
            if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float pct)
                || !float.IsFinite(pct) || pct <= 0f || pct > 600f)
                return false;
            spec = new(RichTextSizeMode.RelativeScale, pct / 100f);
            return true;
        }

        if (span[^1] is 'x' or 'X')
        {
            var num = span[..^1].Trim();
            if (!float.TryParse(num, NumberStyles.Float, CultureInfo.InvariantCulture, out float factor)
                || !float.IsFinite(factor) || factor <= 0f || factor > 6f)
                return false;
            spec = new(RichTextSizeMode.RelativeScale, factor);
            return true;
        }

        if (span[0] is '+' or '-')
        {
            if (!int.TryParse(span, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int delta)
                || delta < -64 || delta > 64)
                return false;
            spec = new(RichTextSizeMode.Offset, delta);
            return true;
        }

        if (!float.TryParse(span, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out float ratio)
            || !float.IsFinite(ratio) || ratio <= 0f || ratio > 6f)
            return false;

        spec = new(RichTextSizeMode.RelativeScale, ratio);
        return true;
    }
}

public sealed record RichTextColorDef : Def
{
    public string Color { get; init; } = string.Empty;
}

public sealed record RichTextStyleDef : Def
{
    public string? Color { get; init; }
    public string? Size { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }
    public string? Open { get; init; }
    public string? Close { get; init; }

    /// <summary>语义字段优先，只有未指定任何样式时才保留旧模组的成对标记。</summary>
    /// <param name="colors">可选的命名颜色表，用于解析命名颜色引用。</param>
    /// <returns>可供渲染器和 BBCode 导出共用的样式。</returns>
    public RichTextStyleSpan ToStyleSpan(IDefRegistry<RichTextColorDef>? colors = null)
    {
        RichTextSizeSpec? parsedSize = Size is not null && RichTextSizeSpec.TryParse(Size, out var sizeSpec) ? sizeSpec : null;
        string? resolvedColor = Color;
        if (!string.IsNullOrWhiteSpace(resolvedColor))
        {
            if (RichTextFormatter.TryNormalizeHexColor(resolvedColor, out var hex))
                resolvedColor = hex;
            else if (colors is not null && colors.TryGet(resolvedColor, out var colorDef)
                && RichTextFormatter.TryNormalizeHexColor(colorDef.Color, out var namedHex))
                resolvedColor = namedHex;
        }

        return resolvedColor is null && parsedSize is null && !Bold && !Italic && !Underline && !Strikethrough &&
            !string.IsNullOrWhiteSpace(Open) && !string.IsNullOrWhiteSpace(Close)
            ? new(LegacyOpen: Open, LegacyClose: Close)
            : new(resolvedColor, Bold, Italic, Underline, Strikethrough, Size: parsedSize);
    }
}

public sealed record RichTextEmojiDef : Def
{
    public string? Text { get; init; }
    public string? Sprite { get; init; }
    public float? Scale { get; init; }
    public bool? Trim { get; init; }
}

public enum RichTextAlign { Left, Center, Right }

public sealed record RichTextStyleSpan(string? Color = null, bool Bold = false, bool Italic = false,
    bool Underline = false, bool Strikethrough = false, RichTextAlign? Align = null,
    RichTextSizeSpec? Size = null, string? LegacyOpen = null, string? LegacyClose = null);

public abstract record RichTextNode;
public sealed record RichTextTextNode(string Text) : RichTextNode;
public sealed record RichTextStyleNode(RichTextStyleSpan Style, IReadOnlyList<RichTextNode> Children) : RichTextNode;
public sealed record RichTextLinkNode(string Target, IReadOnlyList<RichTextNode> Children) : RichTextNode;
public sealed record RichTextSpriteNode(string Target, float? Scale = null, int? Size = null,
    bool? Trim = null, string? Fallback = null) : RichTextNode;
public sealed record RichTextEmojiNode(string EmojiId, RichTextEmojiDef? Def, float? Scale = null,
    int? Size = null, bool? Trim = null, string? Fallback = null) : RichTextNode;
public sealed record RichTextDocument(IReadOnlyList<RichTextNode> Nodes);
