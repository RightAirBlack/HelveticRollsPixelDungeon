using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using HelveticRolls.Core.Data;
using Tags = HelveticRolls.Core.Data.RichTextConstants;

namespace HelveticRolls.Core.Localization;

public sealed class RichTextFormatter(IDefRegistry<RichTextStyleDef> styles, IDefRegistry<RichTextEmojiDef>? emojis = null)
{
    private const int MaxLocalizationDepth = 8;
    private static readonly Regex Template = new(@"(?<!\\)\$([A-Za-z0-9_]+(?:\.[A-Za-z0-9_]+)*)|\{(\w+)\}",
        RegexOptions.CultureInvariant);
    private static readonly Regex Escape = new(@"\\([\[\]$])");
    private readonly IDefRegistry<RichTextEmojiDef> _emojis = emojis ?? new DefRegistry<RichTextEmojiDef>([]);

    internal static bool IsTagName(string id) => Regex.IsMatch(id, @"\A[A-Za-z][A-Za-z0-9_.:-]*\z");
    internal static bool IsColor(string value) => Regex.IsMatch(value, @"\A#[0-9a-fA-F]{6}\z");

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

    /// <summary>
    /// 只在确认子节点有效后才截断父容器的文本区间，未知标记、错位闭标签和无目标链接
    /// 因而与相邻文字合并。容器出栈后不再修改其子节点。
    /// </summary>
    private sealed class Frame(string name, int start, int contentStart, RichTextStyleSpan? style = null, string? target = null)
    {
        public string Name { get; } = name;
        public int Start { get; } = start;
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

        /// <summary>无参数链接从可显示的纯文本推导目标，无法推导时由父容器保留原文。</summary>
        /// <param name="source">展开后的文本。</param>
        /// <param name="end">闭标签起点或文本末尾。</param>
        /// <returns>完成的容器节点，或表示按字面处理的空值。</returns>
        public RichTextNode? Close(string source, int end)
        {
            var children = Finish(source, end);
            if (style is not null) return new RichTextStyleNode(style, children);
            string? link = target ?? PlainText(children);
            return string.IsNullOrWhiteSpace(link) ? null : new RichTextLinkNode(link, children);
        }
    }

    private static string Unescape(string text) => text.Contains('\\') ? Escape.Replace(text, "$1") : text;

    /// <summary>跳过转义括号，仅允许栈顶同名标签闭合；文末从内向外补齐未闭合的容器。</summary>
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
                if (stack.Count > 1 && tag.AsSpan(1).SequenceEqual(stack.Peek().Name))
                    CloseTop(start, i + 1);
            }
            else if (tag.Length > 0 && !char.IsWhiteSpace(tag[0]) && !char.IsWhiteSpace(tag[^1]))
            {
                string[] parts = tag.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts[0] is Tags.Sprite or Tags.Emoji)
                {
                    if (ParseInline(parts) is { } inline)
                        stack.Peek().Add(text, start, i + 1, inline);
                }
                else if (parts[0] == Tags.Url)
                {
                    if (parts.Length <= 2)
                        stack.Push(new(Tags.Url, start, i + 1, target: parts.ElementAtOrDefault(1)));
                }
                else if (ParseStyle(parts) is { } style)
                    stack.Push(new(parts[0], start, i + 1, style));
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
    }

    /// <summary>内置标签优先，参数不合法时不能回退到同名样式。</summary>
    /// <param name="parts">按空白切分的标签名与参数。</param>
    /// <returns>语义样式，未知或无效标签返回空值。</returns>
    private RichTextStyleSpan? ParseStyle(string[] parts) => parts switch
    {
        [Tags.Color, var color] when IsColor(color) => new(Color: color),
        [Tags.Bold] => new(Bold: true),
        [Tags.Italic] => new(Italic: true),
        [Tags.Underline] => new(Underline: true),
        [Tags.Strikethrough] => new(Strikethrough: true),
        [Tags.Left] => new(Align: RichTextAlign.Left),
        [Tags.Center] => new(Align: RichTextAlign.Center),
        [Tags.Right] => new(Align: RichTextAlign.Right),
        [var name] when name != Tags.Color && styles.TryGet(name, out var def) => def.ToStyleSpan(),
        _ => null
    };

    /// <summary>整体验证内嵌标签，缺失目标、未知表情、重复或非法属性均保留为原文。</summary>
    /// <param name="parts">标签名、目标及可选属性。</param>
    /// <returns>完整有效的贴图或表情节点。</returns>
    private RichTextNode? ParseInline(string[] parts)
    {
        if (parts.Length < 2 || parts[1].Contains('=')) return null;
        float? scale = null;
        int? size = null;
        bool? trim = null;
        for (int i = 2; i < parts.Length; i++)
        {
            int separator = parts[i].IndexOf('=');
            if (separator <= 0) return null;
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
                    return null;
            }
        }

        string target = parts[1];
        if (parts[0] == Tags.Sprite) return new RichTextSpriteNode(target, scale, size, trim);
        return _emojis.TryGet(target, out var emoji) ? new RichTextEmojiNode(target, emoji, scale, size, trim) : null;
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

    /// <summary>提取链接的可见文字，纯贴图无法无损转换为目标。</summary>
    /// <param name="nodes">链接内的节点。</param>
    /// <returns>去除样式的文本，含纯贴图时返回空值。</returns>
    private static string? PlainText(IReadOnlyList<RichTextNode> nodes)
    {
        if (nodes is [RichTextTextNode single]) return single.Text;
        var text = new StringBuilder();
        foreach (var (node, _) in Walk(nodes))
        {
            switch (node)
            {
                case RichTextTextNode literal: text.Append(literal.Text); break;
                case RichTextEmojiNode { Def.Text: { Length: > 0 } unicode }: text.Append(unicode); break;
                case RichTextEmojiNode or RichTextSpriteNode: return null;
            }
        }
        return text.ToString();
    }

    public string FormatToBbCode(string text) => FormatToBbCode(text, null, null);

    /// <summary>将节点树降级为 BBCode，保留文字表情，跳过依赖图形资源的节点。</summary>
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
                case RichTextEmojiNode { Def.Text: { Length: > 0 } unicode }:
                    AppendLiteral(output, unicode);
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
