using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HelveticRolls.Core.Data;
using Tags = HelveticRolls.Core.Data.RichTextConstants;

namespace HelveticRolls.Core.Localization;

public sealed class RichTextFormatter(
    IDefRegistry<RichTextStyleDef> styles,
    IDefRegistry<RichTextEmojiDef>? emojis = null,
    IDefRegistry<RichTextColorDef>? colors = null)
{
    private const int MaxLocalizationDepth = 8;
    private static readonly Regex Template = new(@"(?<!\\)\$([A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)*)|\{(\w+)\}",
        RegexOptions.CultureInvariant);
    private static readonly Regex Escape = new(@"\\([\[\]$])");

    private readonly IDefRegistry<RichTextEmojiDef> _emojis = emojis ?? new DefRegistry<RichTextEmojiDef>([]);
    private readonly IDefRegistry<RichTextColorDef> _colors = colors ?? new DefRegistry<RichTextColorDef>([]);

    internal static bool IsTagName(string id) => Regex.IsMatch(id, @"\A[A-Za-z][A-Za-z0-9_.:-]*\z");

    internal static bool IsReservedTag(string name) => name is Tags.Color or Tags.Size or Tags.Bold or Tags.Italic
        or Tags.Underline or Tags.Strikethrough or Tags.Left or Tags.Center or Tags.Right
        or Tags.Sprite or Tags.Emoji or Tags.Url;

    /// <summary>校验并规范化 #RGB、#RRGGBB 或 #RRGGBBAA 颜色字面量。</summary>
    /// <param name="value">待校验的颜色文本。</param>
    /// <param name="normalized">展开并转为大写的标准颜色串。</param>
    /// <returns>格式合法时返回 true。</returns>
    internal static bool TryNormalizeHexColor(ReadOnlySpan<char> value, out string normalized)
    {
        normalized = string.Empty;
        if (value.Length < 4 || value[0] != '#') return false;
        var hex = value[1..];
        if (hex.Length is not (3 or 6 or 8)) return false;
        foreach (char c in hex)
        {
            if (!Uri.IsHexDigit(c)) return false;
        }

        if (hex.Length == 3)
        {
            Span<char> expanded =
            [
                '#',
                char.ToUpperInvariant(hex[0]), char.ToUpperInvariant(hex[0]),
                char.ToUpperInvariant(hex[1]), char.ToUpperInvariant(hex[1]),
                char.ToUpperInvariant(hex[2]), char.ToUpperInvariant(hex[2])
            ];
            normalized = new string(expanded);
            return true;
        }

        normalized = "#" + hex.ToString().ToUpperInvariant();
        return true;
    }

    internal static bool IsColor(string value) => TryNormalizeHexColor(value, out _);

    private bool TryResolveColor(string value, out string normalized)
    {
        if (TryNormalizeHexColor(value, out normalized)) return true;
        if (_colors.TryGet(value, out var def) && TryNormalizeHexColor(def.Color, out normalized)) return true;
        normalized = string.Empty;
        return false;
    }

    /// <summary>
    /// 每条引用链最多展开八层，离开当前键时将其移出集合，允许兄弟位置重复引用。
    /// 仅替换原文的占位符，译文由本地化服务替换参数，转义符留给词法扫描统一处理。
    /// </summary>
    /// <param name="source">包含本地化引用或参数的原文。</param>
    /// <param name="localization">省略时保留所有键引用。</param>
    /// <param name="args">原文和各级译文共用的参数。</param>
    /// <returns>保留富文本标记和转义的展开结果。</returns>
    public string ExpandLocalization(string source, ILocalizationService? localization = null, object? args = null)
    {
        if (string.IsNullOrEmpty(source)) return "";
        if ((localization is null || !source.Contains('$')) && (args is null || !source.Contains('{'))) return source;

        HashSet<string> active = new(StringComparer.Ordinal);
        return Template.Replace(source, Expand);

        string Expand(Match match)
        {
            if (match.Groups[2].Success)
                return active.Count == 0 && args is not null ? Substitute(match, args) : match.Value;

            string key = match.Groups[1].Value;
            if (localization is null || active.Count >= MaxLocalizationDepth || !active.Add(key))
                return match.Value;

            string resolved = localization.T(key, args);
            string result = resolved == key ? match.Value : Template.Replace(resolved, Expand);
            active.Remove(key);
            return result;
        }
    }

    /// <summary>沿用本地化服务的字典和公共实例属性查找规则，缺失参数保留原文。</summary>
    /// <param name="match">顶层模板中的占位符。</param>
    /// <param name="args">参数字典或对象。</param>
    /// <returns>使用固定区域格式的参数文本。</returns>
    private static string Substitute(Match match, object args)
    {
        string name = match.Groups[2].Value;
        object? value;
        if (args is IDictionary dictionary)
        {
            if (!dictionary.Contains(name)) return match.Value;
            value = dictionary[name];
        }
        else
        {
            var property = args.GetType().GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            if (property?.GetMethod is null || property.GetIndexParameters().Length != 0) return match.Value;
            value = property.GetValue(args);
        }
        return Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
    }

    private enum FrameKind { Style, Link, Sprite, Emoji }

    /// <summary>
    /// 只在确认子节点有效后才截断父容器的文本区间，未知标记、错位闭标签和无目标链接
    /// 因而与相邻文字合并。容器出栈后不再修改其子节点。
    /// </summary>
    private sealed class Frame(
        string name,
        int start,
        int contentStart,
        FrameKind kind = FrameKind.Style,
        RichTextStyleSpan? style = null,
        string? target = null,
        bool isStreamingColor = false,
        float? inlineScale = null,
        int? inlineSize = null,
        bool? inlineTrim = null,
        RichTextEmojiDef? emojiDef = null)
    {
        public string Name { get; } = name;
        public int Start { get; } = start;
        public FrameKind Kind { get; } = kind;
        public bool IsStreamingColor { get; } = isStreamingColor;
        private int _textStart = contentStart;
        private readonly List<RichTextNode> _children = [];

        public void Add(string source, int from, int until, RichTextNode node)
        {
            FlushText(source, from);
            _children.Add(node);
            _textStart = until;
        }

        private void FlushText(string source, int end)
        {
            if (end > _textStart)
                _children.Add(new RichTextTextNode(Unescape(source[_textStart..end])));
        }

        public IReadOnlyList<RichTextNode> Finish(string source, int end)
        {
            FlushText(source, end);
            return _children.AsReadOnly();
        }

        /// <summary>无参数链接从可显示的纯文本推导目标；成对精灵与表情从内部文本推导回退内容。</summary>
        /// <param name="source">展开后的文本。</param>
        /// <param name="end">闭标签起点或文本末尾。</param>
        /// <returns>完成的容器节点，或表示按字面处理的空值。</returns>
        public RichTextNode? Close(string source, int end)
        {
            var children = Finish(source, end);
            switch (Kind)
            {
                case FrameKind.Style:
                    return style is not null ? new RichTextStyleNode(style, children) : null;
                case FrameKind.Link:
                    string? link = target ?? PlainText(children);
                    return string.IsNullOrWhiteSpace(link) ? null : new RichTextLinkNode(link, children);
                case FrameKind.Sprite:
                {
                    if (string.IsNullOrWhiteSpace(target)) return null;
                    string? fallback = PlainText(children);
                    return new RichTextSpriteNode(target, inlineScale, inlineSize, inlineTrim,
                        string.IsNullOrEmpty(fallback) ? null : fallback);
                }
                case FrameKind.Emoji:
                {
                    if (string.IsNullOrWhiteSpace(target)) return null;
                    string? fallback = PlainText(children);
                    if (emojiDef is null && string.IsNullOrEmpty(fallback)) return null;
                    return new RichTextEmojiNode(target, emojiDef, inlineScale, inlineSize, inlineTrim,
                        string.IsNullOrEmpty(fallback) ? null : fallback);
                }
                default:
                    return null;
            }
        }
    }

    private static string Unescape(string text) => text.Contains('\\') ? Escape.Replace(text, "$1") : text;

    /// <summary>
    /// 跳过转义括号，统一解析 "=" 风格标签与 [color/]/[color=... /] 流式颜色切换；
    /// 闭合外层容器时自动收拢挂在其下的流式颜色帧，文末从内向外补齐未闭合容器。
    /// </summary>
    /// <param name="source">待解析的原文或本地化引用。</param>
    /// <param name="localization">可选的本地化服务。</param>
    /// <param name="args">模板参数。</param>
    /// <returns>独立于渲染后端的只读节点树。</returns>
    public RichTextDocument Parse(string source, ILocalizationService? localization = null, object? args = null)
    {
        string text = ExpandLocalization(source, localization, args);
        if (text.Length == 0) return new([]);
        Stack<Frame> stack = new();
        stack.Push(new("", 0, 0));
        int start = -1;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '\\' && i + 1 < text.Length && text[i + 1] is '[' or ']' or '$')
            {
                i++;
                continue;
            }
            if (text[i] == '[') start = i;
            if (text[i] != ']' || start < 0) continue;

            string tag = Unescape(text[(start + 1)..i]);
            if (tag.StartsWith('/'))
            {
                string closeName = tag[1..];
                if (closeName.Length > 0)
                    TryCloseTag(closeName, start, i + 1);
            }
            else if (tag.Length > 0 && !char.IsWhiteSpace(tag[0]) && !char.IsWhiteSpace(tag[^1]))
            {
                bool selfClosing = false;
                string body = tag;
                if (body.EndsWith('/'))
                {
                    selfClosing = true;
                    body = body[..^1].TrimEnd();
                }

                if (selfClosing && body == Tags.Color)
                {
                    if (stack.Count > 1 && stack.Peek().Name == Tags.Color)
                        CloseTop(start, i + 1);
                }
                else if (body.Length > 0)
                {
                    string[] parts = body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                    if (parts.Length > 0)
                        ProcessOpenTag(parts, selfClosing, start, i + 1);
                }
            }
            start = -1;
        }

        while (stack.Count > 1) CloseTop(text.Length, text.Length);
        return new(stack.Pop().Finish(text, text.Length));

        void CloseTop(int end, int until)
        {
            var frame = stack.Pop();
            if (frame.Close(text, end) is { } node)
                stack.Peek().Add(text, frame.Start, until, node);
        }

        void TryCloseTag(string closeName, int tagStart, int tagUntil)
        {
            if (stack.Count <= 1) return;
            if (stack.Peek().Name == closeName)
            {
                CloseTop(tagStart, tagUntil);
                return;
            }

            // 若栈顶是一段未手动 [color/] 的流式切色，允许外层闭合标签顺带收口。
            int streamingDepth = 0;
            bool foundTarget = false;
            foreach (var frame in stack)
            {
                if (frame.Name.Length == 0) break;
                if (frame.IsStreamingColor)
                {
                    streamingDepth++;
                    continue;
                }
                foundTarget = frame.Name == closeName;
                break;
            }

            if (!foundTarget || streamingDepth == 0) return;
            for (int k = 0; k < streamingDepth; k++) CloseTop(tagStart, tagStart);
            CloseTop(tagStart, tagUntil);
        }

        void ProcessOpenTag(string[] parts, bool selfClosing, int tagStart, int tagUntil)
        {
            string head = parts[0];
            int eq = head.IndexOf('=');
            string tagName = eq >= 0 ? head[..eq] : head;
            string? primaryValue = eq >= 0 ? head[(eq + 1)..] : null;
            if (tagName.Length == 0 || (eq >= 0 && string.IsNullOrEmpty(primaryValue))) return;

            switch (tagName)
            {
                case Tags.Color:
                {
                    if (parts.Length != 1 || primaryValue is null || !TryResolveColor(primaryValue, out var resolvedColor))
                        return;
                    if (selfClosing)
                    {
                        if (stack.Count > 1 && stack.Peek().IsStreamingColor)
                            CloseTop(tagStart, tagStart);
                        stack.Push(new(Tags.Color, tagStart, tagUntil, FrameKind.Style,
                            style: new(Color: resolvedColor), isStreamingColor: true));
                    }
                    else
                    {
                        stack.Push(new(Tags.Color, tagStart, tagUntil, FrameKind.Style,
                            style: new(Color: resolvedColor)));
                    }
                    return;
                }
                case Tags.Size:
                {
                    if (selfClosing || parts.Length != 1 || primaryValue is null
                        || !RichTextSizeSpec.TryParse(primaryValue, out var sizeSpec))
                        return;
                    stack.Push(new(Tags.Size, tagStart, tagUntil, FrameKind.Style, style: new(Size: sizeSpec)));
                    return;
                }
                case Tags.Url:
                {
                    if (selfClosing || parts.Length != 1) return;
                    stack.Push(new(Tags.Url, tagStart, tagUntil, FrameKind.Link, target: primaryValue));
                    return;
                }
                case Tags.Sprite:
                {
                    if (primaryValue is null || !TryParseInlineOptions(parts, out var scale, out var size, out var trim))
                        return;
                    if (selfClosing)
                        stack.Peek().Add(text, tagStart, tagUntil, new RichTextSpriteNode(primaryValue, scale, size, trim));
                    else
                        stack.Push(new(Tags.Sprite, tagStart, tagUntil, FrameKind.Sprite, target: primaryValue,
                            inlineScale: scale, inlineSize: size, inlineTrim: trim));
                    return;
                }
                case Tags.Emoji:
                {
                    if (primaryValue is null || !TryParseInlineOptions(parts, out var scale, out var size, out var trim))
                        return;
                    _emojis.TryGet(primaryValue, out var emojiDef);
                    if (selfClosing)
                    {
                        if (emojiDef is not null)
                            stack.Peek().Add(text, tagStart, tagUntil,
                                new RichTextEmojiNode(primaryValue, emojiDef, scale, size, trim));
                    }
                    else
                    {
                        stack.Push(new(Tags.Emoji, tagStart, tagUntil, FrameKind.Emoji, target: primaryValue,
                            inlineScale: scale, inlineSize: size, inlineTrim: trim, emojiDef: emojiDef));
                    }
                    return;
                }
                default:
                {
                    if (selfClosing || eq >= 0 || parts.Length != 1) return;
                    if (ParseBuiltInOrCustomStyle(tagName) is { } style)
                        stack.Push(new(tagName, tagStart, tagUntil, FrameKind.Style, style: style));
                    return;
                }
            }
        }
    }

    /// <summary>解析无参数内置标签或数据包中定义的语义样式。</summary>
    /// <param name="name">标签名。</param>
    /// <returns>对应样式，未知标签返回空值。</returns>
    private RichTextStyleSpan? ParseBuiltInOrCustomStyle(string name) => name switch
    {
        Tags.Bold => new(Bold: true),
        Tags.Italic => new(Italic: true),
        Tags.Underline => new(Underline: true),
        Tags.Strikethrough => new(Strikethrough: true),
        Tags.Left => new(Align: RichTextAlign.Left),
        Tags.Center => new(Align: RichTextAlign.Center),
        Tags.Right => new(Align: RichTextAlign.Right),
        _ when !IsReservedTag(name) && styles.TryGet(name, out var def) => def.ToStyleSpan(_colors),
        _ => null
    };

    /// <summary>解析 sprite / emoji 标签的可选 scale=、size=、trim= 属性，非法或重复均拒绝。</summary>
    /// <param name="parts">标签头及后续属性片段。</param>
    /// <param name="scale">附加倍率。</param>
    /// <param name="size">显式像素基准高度。</param>
    /// <param name="trim">是否去除透明留白。</param>
    /// <returns>全部可选属性有效时返回 true。</returns>
    private static bool TryParseInlineOptions(string[] parts, out float? scale, out int? size, out bool? trim)
    {
        scale = null;
        size = null;
        trim = null;
        for (int i = 1; i < parts.Length; i++)
        {
            int separator = parts[i].IndexOf('=');
            if (separator <= 0) return false;
            var value = parts[i].AsSpan(separator + 1);
            switch (parts[i][..separator])
            {
                case Tags.Scale when scale is null &&
                    float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float factor) &&
                    factor > 0 && float.IsFinite(factor):
                    scale = factor;
                    break;
                case Tags.Size when size is null &&
                    int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pixels) && pixels > 0:
                    size = pixels;
                    break;
                case Tags.Trim when trim is null && bool.TryParse(value, out bool flag):
                    trim = flag;
                    break;
                default:
                    return false;
            }
        }
        return true;
    }

    /// <summary>使用显式栈按文档顺序遍历，容器在子节点前后各返回一次，避免深层嵌套耗尽调用栈。</summary>
    /// <param name="nodes">待遍历的子树。</param>
    /// <returns>节点及其是否处于闭合位置。</returns>
    private static IEnumerable<(RichTextNode Node, bool Closing)> Walk(IReadOnlyList<RichTextNode> nodes)
    {
        Stack<(RichTextNode Node, bool Closing)> pending = new();
        PushChildren(nodes);
        while (pending.TryPop(out var entry))
        {
            yield return entry;
            if (entry.Closing) continue;
            var children = entry.Node switch
            {
                RichTextStyleNode style => style.Children,
                RichTextLinkNode link => link.Children,
                _ => null
            };
            if (children is null) continue;
            pending.Push((entry.Node, true));
            PushChildren(children);
        }

        void PushChildren(IReadOnlyList<RichTextNode> children)
        {
            for (int i = children.Count - 1; i >= 0; i--) pending.Push((children[i], false));
        }
    }

    /// <summary>提取容器内的纯文本（用于无参数链接或表情/精灵回退文本）。</summary>
    /// <param name="nodes">容器子节点。</param>
    /// <returns>纯文本串；包含无文字贴图时返回空值。</returns>
    private static string? PlainText(IReadOnlyList<RichTextNode> nodes)
    {
        if (nodes.Count == 0) return string.Empty;
        if (nodes is [RichTextTextNode single]) return single.Text;
        var text = new StringBuilder();
        foreach (var (node, _) in Walk(nodes))
        {
            switch (node)
            {
                case RichTextTextNode literal: text.Append(literal.Text); break;
                case RichTextEmojiNode { Def.Text: { Length: > 0 } unicode }: text.Append(unicode); break;
                case RichTextEmojiNode { Fallback: { Length: > 0 } fallback }: text.Append(fallback); break;
                case RichTextSpriteNode { Fallback: { Length: > 0 } spriteFallback }: text.Append(spriteFallback); break;
                case RichTextEmojiNode or RichTextSpriteNode: return null;
            }
        }
        return text.ToString();
    }

    public string FormatToBbCode(string text) => FormatToBbCode(text, null, null);

    /// <summary>将节点树降级为 BBCode，保留文字表情和回退文字，跳过依赖图形资源的节点。</summary>
    /// <param name="text">富文本原文。</param>
    /// <param name="localization">可选的本地化服务。</param>
    /// <param name="args">模板参数。</param>
    /// <returns>兼容旧界面的 BBCode 文本。</returns>
    public string FormatToBbCode(string text, ILocalizationService? localization, object? args = null)
    {
        var output = new StringBuilder();
        foreach (var (node, closing) in Walk(Parse(text, localization, args).Nodes))
        {
            switch (node)
            {
                case RichTextTextNode literal:
                    AppendLiteral(output, literal.Text);
                    break;
                case RichTextEmojiNode emoji:
                    string? emojiText = !string.IsNullOrEmpty(emoji.Def?.Text) ? emoji.Def.Text : emoji.Fallback;
                    if (!string.IsNullOrEmpty(emojiText)) AppendLiteral(output, emojiText);
                    break;
                case RichTextSpriteNode { Fallback: { Length: > 0 } spriteFallback }:
                    AppendLiteral(output, spriteFallback);
                    break;
                case RichTextStyleNode style:
                    AppendStyle(output, style.Style, closing);
                    break;
                case RichTextLinkNode link:
                    if (closing) output.Append("[/").Append(Tags.Url).Append(']');
                    else output.Append('[').Append(Tags.Url).Append('=').Append(link.Target.Replace("]", "%5D")).Append(']');
                    break;
            }
        }
        return output.ToString();
    }

    /// <summary>按固定顺序打开组合样式，闭合时在同一起点插入以反转次序。</summary>
    /// <param name="output">导出缓冲区。</param>
    /// <param name="style">当前节点的样式。</param>
    /// <param name="closing">是否正在结束当前节点。</param>
    private static void AppendStyle(StringBuilder output, RichTextStyleSpan style, bool closing)
    {
        if (style.LegacyOpen is not null)
        {
            output.Append(closing ? style.LegacyClose : style.LegacyOpen);
            return;
        }

        int start = output.Length;
        if (style.Color is not null) Tag(Tags.Color, style.Color);
        if (style.Bold) Tag(Tags.Bold);
        if (style.Italic) Tag(Tags.Italic);
        if (style.Underline) Tag(Tags.Underline);
        if (style.Strikethrough) Tag(Tags.Strikethrough);
        if (style.Align is { } align)
            Tag(align switch
            {
                RichTextAlign.Left => Tags.Left,
                RichTextAlign.Center => Tags.Center,
                _ => Tags.Right
            });

        void Tag(string name, string? value = null)
        {
            if (closing) output.Insert(start, $"[/{name}]");
            else
            {
                output.Append('[').Append(name);
                if (value is not null) output.Append('=').Append(value);
                output.Append(']');
            }
        }
    }

    private static void AppendLiteral(StringBuilder output, string text)
    {
        foreach (char c in text)
        {
            if (c == '[') output.Append(Tags.BbLeftBracket);
            else if (c == ']') output.Append(Tags.BbRightBracket);
            else output.Append(c);
        }
    }
}
