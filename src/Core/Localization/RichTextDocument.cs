using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Localization;

public sealed record RichTextStyleDef : Def
{
    public string? Color { get; init; }
    public bool Bold { get; init; }
    public bool Italic { get; init; }
    public bool Underline { get; init; }
    public bool Strikethrough { get; init; }
    public string? Open { get; init; }
    public string? Close { get; init; }

    /// <summary>语义字段优先，只有未指定任何样式时才保留旧模组的成对标记。</summary>
    /// <returns>可供渲染器和 BBCode 导出共用的样式。</returns>
    public RichTextStyleSpan ToStyleSpan() =>
        Color is null && !Bold && !Italic && !Underline && !Strikethrough &&
        !string.IsNullOrWhiteSpace(Open) && !string.IsNullOrWhiteSpace(Close)
            ? new(LegacyOpen: Open, LegacyClose: Close)
            : new(Color, Bold, Italic, Underline, Strikethrough);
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
    string? LegacyOpen = null, string? LegacyClose = null);

public abstract record RichTextNode;
public sealed record RichTextTextNode(string Text) : RichTextNode;
public sealed record RichTextStyleNode(RichTextStyleSpan Style, IReadOnlyList<RichTextNode> Children) : RichTextNode;
public sealed record RichTextLinkNode(string Target, IReadOnlyList<RichTextNode> Children) : RichTextNode;
public sealed record RichTextSpriteNode(string Target, float? Scale = null, int? Size = null,
    bool? Trim = null) : RichTextNode;
public sealed record RichTextEmojiNode(string EmojiId, RichTextEmojiDef? Def, float? Scale = null,
    int? Size = null, bool? Trim = null) : RichTextNode;
public sealed record RichTextDocument(IReadOnlyList<RichTextNode> Nodes);
