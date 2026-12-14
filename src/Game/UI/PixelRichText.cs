using Godot;
using HelveticRolls.Core.Localization;
using HelveticRollsPixelDungeon.Bootstrap;
using Tags = HelveticRolls.Core.Data.RichTextConstants;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>将本地化模板的语法树直接绘制到标签栈，普通文字和参数均不作为 BBCode 执行。</summary>
public partial class PixelRichText : RichTextLabel
{
    private readonly record struct MeasuredRun(string? Text, int ImageWidth, int FontSize, bool Bold, bool Italic);

    private readonly List<(string Source, object? Args)> _entries = [];
    private readonly List<MeasuredRun> _runs = [];
    private string _entrySeparator = "\n";
    private ILocalizationService? _localization;
    private int _baseFontSize;

    public Color LinkColor { get; set; } = new(0.48f, 0.82f, 1f);
    public bool AutoOpenExternalUrls { get; set; } = true;
    public float InlineSpriteScale { get; set; } = 1.1f;

    /// <summary>允许自适应助手管理正文滚动；宿主自行限高时可关闭。重绘始终保留现有滚动配置。</summary>
    public bool SyncScrollState { get; set; } = true;

    public int BaseFontSize
    {
        get => _baseFontSize;
        set
        {
            if (_baseFontSize == value) return;
            _baseFontSize = value;
            BeginBulkThemeOverride();
            AddThemeFontSizeOverride("normal_font_size", value);
            AddThemeFontSizeOverride("bold_font_size", value);
            AddThemeFontSizeOverride("italics_font_size", value);
            AddThemeFontSizeOverride("bold_italics_font_size", value);
            AddThemeFontSizeOverride("mono_font_size", value);
            EndBulkThemeOverride();
            Rebuild();
        }
    }

    public event Action<string>? LinkClicked;
    public event Action? ContentSizeChanged;

    public PixelRichText()
    {
        BbcodeEnabled = false;
        FitContent = true;
        ScrollActive = false;
        AutowrapMode = TextServer.AutowrapMode.WordSmart;
        MetaUnderlined = true;
        SelectionEnabled = false;
        BaseFontSize = 15;
    }

    public void SetRichText(string source, object? args = null)
    {
        SetRichTextLines([(source ?? "", args)]);
    }

    /// <summary>显式设置模板时才接管标签，并清掉可能在重绘时恢复的原生 Text。</summary>
    /// <param name="entries">按显示顺序排列的模板和参数。</param>
    /// <param name="separator">条目间按普通文字绘制的分隔符。</param>
    public void SetRichTextLines(IEnumerable<(string Source, object? Args)> entries, string separator = "\n")
    {
        _entries.Clear();
        _entries.AddRange(entries);
        _entrySeparator = separator;
        Text = "";
        if (_entries.Count == 0) Clear();
        Rebuild();
    }

    /// <summary>追加日志，裁掉最早的整条记录，保留其余模板以便切换语言。</summary>
    /// <param name="source">新条目的模板。</param>
    /// <param name="args">模板参数。</param>
    /// <param name="maxEntries">条数上限，非正数表示不限。</param>
    public void AppendRichText(string source, object? args = null, int maxEntries = 0)
    {
        if (Text.Length > 0)
        {
            _entries.Clear();
            _entrySeparator = "\n";
            Text = "";
        }
        _entries.Add((source ?? "", args));
        if (maxEntries > 0 && _entries.Count > maxEntries)
            _entries.RemoveRange(0, _entries.Count - maxEntries);
        Rebuild();
    }

    public void ClearRichText() => SetRichTextLines([]);

    /// <summary>按最新数据重新解析全部模板。原生 Text 单独赋值后不再回放旧模板。</summary>
    public void Rebuild()
    {
        _runs.Clear();
        if (Text.Length > 0) _entries.Clear();
        if (_entries.Count > 0)
        {
            Clear();
            if (IsInsideTree()) BindLocalization();
            int baseSize = GetEffectiveFontSize();
            for (int i = 0; i < _entries.Count; i++)
            {
                if (i > 0) WriteLiteral(_entrySeparator, baseSize, bold: false, italic: false);
                var entry = _entries[i];
                RenderDocument(GameApp.Instance.ParseRichText(entry.Source, entry.Args));
            }
        }
        ContentSizeChanged?.Invoke();
    }

    private int GetEffectiveFontSize() => GetThemeFontSize("normal_font_size");

    /// <summary>显式保存父节点的续读位置、字体状态与入栈次数，深层嵌套也能逐层配对弹栈。</summary>
    /// <param name="document">已完成本地化展开的语法树。</param>
    private void RenderDocument(RichTextDocument document)
    {
        Stack<(IReadOnlyList<RichTextNode> Nodes, int Index, int Pops, bool Bold, bool Italic, int FontSize)> parents = new();
        var nodes = document.Nodes;
        int index = 0;
        bool curBold = false;
        bool curItalic = false;
        int curFontSize = GetEffectiveFontSize();

        while (true)
        {
            if (index == nodes.Count)
            {
                if (!parents.TryPop(out var parent)) break;
                for (int i = 0; i < parent.Pops; i++) Pop();
                (nodes, index, curBold, curItalic, curFontSize) =
                    (parent.Nodes, parent.Index, parent.Bold, parent.Italic, parent.FontSize);
                continue;
            }

            switch (nodes[index++])
            {
                case RichTextTextNode text:
                    WriteLiteral(text.Text, curFontSize, curBold, curItalic);
                    break;
                case RichTextStyleNode style:
                {
                    var (pops, nextBold, nextItalic, nextFontSize) =
                        PushStyle(style.Style, curBold, curItalic, curFontSize);
                    parents.Push((nodes, index, pops, curBold, curItalic, curFontSize));
                    (curBold, curItalic, curFontSize) = (nextBold, nextItalic, nextFontSize);
                    nodes = style.Children;
                    index = 0;
                    break;
                }
                case RichTextLinkNode link:
                    PushColor(LinkColor);
                    PushMeta(link.Target, MetaUnderline.Always);
                    parents.Push((nodes, index, 2, curBold, curItalic, curFontSize));
                    nodes = link.Children;
                    index = 0;
                    break;
                case RichTextSpriteNode sprite:
                    if (!WriteSprite(sprite.Target, curFontSize, sprite.Scale, sprite.Size, sprite.Trim)
                        && !string.IsNullOrEmpty(sprite.Fallback))
                    {
                        WriteLiteral(sprite.Fallback, curFontSize, curBold, curItalic);
                    }
                    break;
                case RichTextEmojiNode emoji:
                    var def = emoji.Def;
                    if (!string.IsNullOrWhiteSpace(def?.Sprite) &&
                        WriteSprite(def.Sprite, curFontSize, emoji.Scale ?? def.Scale, emoji.Size, emoji.Trim ?? def.Trim))
                        break;
                    string fallback = !string.IsNullOrEmpty(def?.Text)
                        ? def.Text
                        : !string.IsNullOrEmpty(emoji.Fallback) ? emoji.Fallback : $"[{Tags.Emoji}={emoji.EmojiId}]";
                    WriteLiteral(fallback, curFontSize, curBold, curItalic);
                    break;
            }
        }
    }

    /// <summary>语义样式优先，并将外层与内层的粗体、斜体合并为粗斜体，避免 Godot 单次 Push 互相覆盖。</summary>
    private (int Pops, bool NextBold, bool NextItalic, int NextFontSize) PushStyle(
        RichTextStyleSpan style, bool curBold, bool curItalic, int curFontSize)
    {
        int count = 0;
        bool nextBold = curBold || style.Bold;
        bool nextItalic = curItalic || style.Italic;
        int nextFontSize = style.Size is { } sizeSpec ? sizeSpec.Resolve(curFontSize) : curFontSize;

        if (style.Align is { } align)
        {
            PushParagraph(align switch
            {
                RichTextAlign.Left => HorizontalAlignment.Left,
                RichTextAlign.Center => HorizontalAlignment.Center,
                _ => HorizontalAlignment.Right
            });
            count++;
        }
        if (!string.IsNullOrEmpty(style.Color) && Color.HtmlIsValid(style.Color))
        {
            PushColor(Color.FromHtml(style.Color));
            count++;
        }
        if (nextFontSize != curFontSize)
        {
            PushFontSize(nextFontSize);
            count++;
        }
        if (nextBold != curBold || nextItalic != curItalic)
        {
            PushFontFace(nextBold, nextItalic);
            count++;
        }
        if (style.Underline) { PushUnderline(); count++; }
        if (style.Strikethrough) { PushStrikethrough(); count++; }

        if (count == 0 && string.IsNullOrEmpty(style.Color) && style.Size is null
            && !string.IsNullOrWhiteSpace(style.LegacyOpen))
        {
            return PushLegacyStyle(style.LegacyOpen, curBold, curItalic, curFontSize);
        }
        return (count, nextBold, nextItalic, nextFontSize);
    }

    private void PushFontFace(bool bold, bool italic)
    {
        if (bold && italic) PushBoldItalics();
        else if (bold) PushBold();
        else if (italic) PushItalics();
    }

    /// <summary>仅解析旧 Open 中的常用标签；Close 由实际压栈数替代，防止错误闭合影响外围样式。</summary>
    private (int Pops, bool NextBold, bool NextItalic, int NextFontSize) PushLegacyStyle(
        string open, bool curBold, bool curItalic, int curFontSize)
    {
        int count = 0;
        bool nextBold = curBold;
        bool nextItalic = curItalic;
        int start = 0;
        while ((start = open.IndexOf('[', start)) >= 0)
        {
            int end = open.IndexOf(']', ++start);
            if (end < 0) break;
            string tag = open[start..end].Trim().ToLowerInvariant();
            start = end + 1;
            switch (tag)
            {
                case Tags.Bold:
                    if (!nextBold)
                    {
                        nextBold = true;
                        PushFontFace(nextBold, nextItalic);
                        count++;
                    }
                    break;
                case Tags.Italic:
                    if (!nextItalic)
                    {
                        nextItalic = true;
                        PushFontFace(nextBold, nextItalic);
                        count++;
                    }
                    break;
                case Tags.Underline:
                    PushUnderline();
                    count++;
                    break;
                case Tags.Strikethrough:
                    PushStrikethrough();
                    count++;
                    break;
                default:
                    if (!tag.StartsWith(Tags.Color + "=", StringComparison.Ordinal)) continue;
                    var color = tag.AsSpan(Tags.Color.Length + 1);
                    if (!Color.HtmlIsValid(color)) continue;
                    PushColor(Color.FromHtml(color));
                    count++;
                    break;
            }
        }
        return (count, nextBold, nextItalic, curFontSize);
    }

    private void WriteLiteral(string text, int fontSize, bool bold, bool italic)
    {
        AddText(text);
        _runs.Add(new(text, 0, fontSize, bold, italic));
    }

    /// <summary>使用预采样后的真实宽高绘制并记录测宽数据，缺图时留给调用方选择文字回退。</summary>
    private bool WriteSprite(string target, int fontSize, float? scale, int? size, bool? trim)
    {
        var texture = RichTextSpriteResolver.Resolve(target, fontSize, InlineSpriteScale, scale, size, trim);
        if (texture == null) return false;
        AddImage(texture, texture.GetWidth(), texture.GetHeight(), Colors.White, InlineAlignment.Center);
        _runs.Add(new(null, texture.GetWidth(), fontSize, false, false));
        return true;
    }

    /// <summary>复用解析时按绘制顺序保存的文字字号、粗斜体与图片宽度，只按显式换行断行。</summary>
    /// <returns>最长逻辑行的像素宽度，含两侧描边及图片间距。</returns>
    public float MeasureNaturalSingleLineWidth()
    {
        var normalFont = GetThemeFont("normal_font");
        var boldFont = GetThemeFont("bold_font");
        var italicFont = GetThemeFont("italics_font");
        var boldItalicFont = GetThemeFont("bold_italics_font");

        int defaultSize = GetEffectiveFontSize();
        float line = 0, widest = 0;
        if (Text.Length > 0)
        {
            MeasureText(Text, normalFont, defaultSize);
        }
        else
        {
            foreach (var run in _runs)
            {
                if (run.Text != null)
                {
                    var font = (run.Bold, run.Italic) switch
                    {
                        (true, true) => boldItalicFont,
                        (true, false) => boldFont,
                        (false, true) => italicFont,
                        _ => normalFont
                    };
                    MeasureText(run.Text, font, run.FontSize);
                }
                else
                {
                    line += run.ImageWidth + 2;
                }
            }
        }

        widest = MathF.Max(widest, line);
        return widest > 0 ? MathF.Ceiling(widest + GetThemeConstant("outline_size") * 2) : 0;

        void MeasureText(string text, Font font, int size)
        {
            int start = 0;
            while (start < text.Length)
            {
                int end = text.IndexOf('\n', start);
                string part = end < 0 ? text[start..] : text[start..end];
                line += font.GetStringSize(part, HorizontalAlignment.Left, -1f, size).X;
                if (end < 0) break;
                widest = MathF.Max(widest, line);
                line = 0;
                start = end + 1;
            }
        }
    }

    public override void _EnterTree()
    {
        BindLocalization();
        GameApp.Instance.Settings.Changed += OnSettingsChanged;
        if (_entries.Count > 0) Rebuild();
    }

    public override void _Ready()
    {
        MetaClicked += OnMetaClicked;
        MetaHoverStarted += OnMetaHoverStarted;
        MetaHoverEnded += OnMetaHoverEnded;
    }

    /// <summary>按原订阅对象解绑，避免数据重载后旧服务持有控件；再次入树时恢复元数据事件。</summary>
    public override void _ExitTree()
    {
        GameApp.Instance.Settings.Changed -= OnSettingsChanged;
        if (_localization != null) _localization.LanguageChanged -= OnLanguageChanged;
        _localization = null;
        MetaClicked -= OnMetaClicked;
        MetaHoverStarted -= OnMetaHoverStarted;
        MetaHoverEnded -= OnMetaHoverEnded;
        RequestReady();
    }

    /// <summary>重载数据会替换本地化服务，同一服务只订阅一次。</summary>
    private void BindLocalization()
    {
        var current = GameApp.Instance.Data.Localization;
        if (_localization == current) return;
        if (_localization != null) _localization.LanguageChanged -= OnLanguageChanged;
        _localization = current;
        _localization.LanguageChanged += OnLanguageChanged;
    }

    private void OnSettingsChanged()
    {
        if (IsInstanceValid(this) && _localization != GameApp.Instance.Data.Localization)
        {
            BindLocalization();
            Rebuild();
        }
    }

    private void OnLanguageChanged(string locale)
    {
        if (IsInstanceValid(this)) Rebuild();
    }

    private void OnMetaClicked(Variant meta)
    {
        string target = meta.AsString();
        if (AutoOpenExternalUrls && (target.StartsWith(Tags.HttpPrefix, StringComparison.OrdinalIgnoreCase) ||
            target.StartsWith(Tags.HttpsPrefix, StringComparison.OrdinalIgnoreCase)))
            OS.ShellOpen(target);
        LinkClicked?.Invoke(target);
    }

    private void OnMetaHoverStarted(Variant meta) => MouseDefaultCursorShape = CursorShape.PointingHand;
    private void OnMetaHoverEnded(Variant meta) => MouseDefaultCursorShape = CursorShape.Arrow;
}
