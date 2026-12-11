using System.Text;
using System.Text.RegularExpressions;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Localization;

public sealed record RichTextStyle : Definition
{
    public required string Open { get; init; }
    public required string Close { get; init; }
}

public sealed class RichTextFormatter(IDataRegistry<RichTextStyle> styles)
{
    private const string NamePattern = "[A-Za-z][A-Za-z0-9_.:-]*";
    private static readonly Regex Tag = new("<(/?)(" + NamePattern + ")>", RegexOptions.CultureInvariant);
    internal static bool IsTagName(string id) => Regex.IsMatch(id, @"\A" + NamePattern + @"\z");

    public string FormatToBbCode(string text)
    {
        var output = new StringBuilder(text.Length);
        Stack<RichTextStyle> open = new();
        int start = 0;
        foreach (Match match in Tag.Matches(text))
        {
            AppendLiteral(output, text.AsSpan(start, match.Index - start));
            string id = match.Groups[2].Value;
            if (match.Groups[1].Length == 0 && styles.TryGet(id, out var style))
            {
                output.Append(style.Open);
                open.Push(style);
            }
            else if (match.Groups[1].Length != 0 && open.TryPeek(out var top) && top.Id == id)
                output.Append(open.Pop().Close);
            else
                output.Append(match.Value); // 未知标签或错位闭标签按字面显示。
            start = match.Index + match.Length;
        }

        AppendLiteral(output, text.AsSpan(start));
        // 只允许栈顶闭合；尾部缺少闭标签时逆序补齐，避免样式流入下一条战斗日志。
        while (open.TryPop(out var style)) output.Append(style.Close);
        return output.ToString();
    }

    private static void AppendLiteral(StringBuilder output, ReadOnlySpan<char> text)
    {
        // 仅转义原文中的方括号，样式表插入的 BBCode 以及转义标记自身都不能再转义。
        foreach (char c in text)
        {
            if (c == '[') output.Append("[lb]");
            else if (c == ']') output.Append("[rb]");
            else output.Append(c);
        }
    }
}
