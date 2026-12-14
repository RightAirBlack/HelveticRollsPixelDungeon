using Godot;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 统一构建像素风 UI 主题（使用原版 Chrome 九宫格贴图 + 中文/Emoji 回退字体 + 粗斜体变体 + 像素文字描边）。
/// </summary>
public static class ThemeFactory
{
    private static Theme? _cached;
    private static Theme? _readingTheme;
    private static Theme? _menuTheme;
    private static Font? _pixelBadgeFont;
    private static Font? _androidCjk;
    private const float MenuSampling = 3.25f;
    private const float BoldEmbolden = 0.55f;
    private static readonly Transform2D ItalicSkew = new(1f, 0f, -0.22f, 1f, 0f, 0f);

    /// <summary>菜单根节点已经承担整体缩放，未指定字号的控件沿用两倍素材对应的字号。</summary>
    public static Theme GetMenuTheme()
    {
        if (!GamePlatform.IsAndroid) return GetDefaultTheme();
        if (_menuTheme != null) return _menuTheme;
        _menuTheme = (Theme)GetDefaultTheme().Duplicate();
        _menuTheme.DefaultFontSize = 14;
        var fonts = BuildFontVariants(MenuSampling, includePixelFont: true);
        ApplyRichTextFonts(_menuTheme, fonts);
        return _menuTheme;
    }

    /// <summary>署名和协议混排中文、重音拉丁字母、Emoji 和网址，使用系统正文与中文/Emoji 回退字体并保留粗斜体。</summary>
    public static Theme GetReadingTheme()
    {
        if (_readingTheme != null) return _readingTheme;
        var theme = (Theme)GetMenuTheme().Duplicate();
        var fonts = BuildFontVariants(GamePlatform.IsAndroid ? MenuSampling : 0f, includePixelFont: false);
        ApplyRichTextFonts(theme, fonts);
        theme.SetConstant("outline_size", "Label", 0);
        theme.SetConstant("outline_size", "RichTextLabel", 0);
        theme.SetConstant("outline_size", "Button", 0);
        _readingTheme = theme;
        return theme;
    }

    /// <summary>
    /// 加载原版像素角标字体（关闭抗锯齿与次像素偏移），保证数量 / 力量 / 等级角标清晰锐利。
    /// </summary>
    public static Font GetPixelBadgeFont()
    {
        if (_pixelBadgeFont != null) return _pixelBadgeFont;

        var font = LoadPixelFontRaw();
        if (font != null)
        {
            font.Antialiasing = TextServer.FontAntialiasing.None;
            font.SubpixelPositioning = TextServer.SubpixelPositioning.Disabled;
            font.Hinting = TextServer.Hinting.None;
            font.GenerateMipmaps = false;
            _pixelBadgeFont = font;
            return _pixelBadgeFont;
        }

        _pixelBadgeFont = BuildFontVariants().Normal;
        return _pixelBadgeFont;
    }

    public static Theme GetDefaultTheme()
    {
        if (_cached != null) return _cached;

        var theme = new Theme();
        var fonts = BuildFontVariants();
        ApplyRichTextFonts(theme, fonts);
        theme.DefaultFontSize = GamePlatform.IsAndroid ? 22 : 18;

        theme.SetStylebox("panel", "PanelContainer",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, scale: 3, Colors.White, 16, 14));

        theme.SetStylebox("normal", "Button",
            PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, scale: 3, Colors.White, 12, 8));
        theme.SetStylebox("hover", "Button",
            PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, scale: 3, new Color(1.18f, 1.18f, 1.18f, 1f), 12, 8));
        theme.SetStylebox("pressed", "Button",
            PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, scale: 3, new Color(0.82f, 0.82f, 0.82f, 1f), 12, 8));
        theme.SetStylebox("focus", "Button",
            PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, scale: 3, new Color(1.12f, 1.1f, 0.95f, 1f), 12, 8));
        theme.SetStylebox("disabled", "Button",
            PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, scale: 3, new Color(0.55f, 0.55f, 0.55f, 0.7f), 12, 8));

        theme.SetColor("font_color", "Button", new Color(0.96f, 0.94f, 0.88f));
        theme.SetColor("font_hover_color", "Button", new Color(1f, 0.96f, 0.72f));
        theme.SetColor("font_outline_color", "Button", new Color(0f, 0f, 0f, 0.9f));
        theme.SetConstant("outline_size", "Button", 2);

        theme.SetColor("font_color", "Label", new Color(0.94f, 0.92f, 0.86f));
        theme.SetColor("font_outline_color", "Label", new Color(0f, 0f, 0f, 0.85f));
        theme.SetConstant("outline_size", "Label", 2);

        theme.SetColor("default_color", "RichTextLabel", new Color(0.94f, 0.92f, 0.86f));
        theme.SetColor("font_outline_color", "RichTextLabel", new Color(0f, 0f, 0f, 0.85f));
        theme.SetConstant("outline_size", "RichTextLabel", 2);

        _cached = theme;
        return theme;
    }

    private static void ApplyRichTextFonts(Theme theme, (Font Normal, Font Bold, Font Italics, Font BoldItalics) fonts)
    {
        theme.DefaultFont = fonts.Normal;
        theme.SetFont("normal_font", "RichTextLabel", fonts.Normal);
        theme.SetFont("bold_font", "RichTextLabel", fonts.Bold);
        theme.SetFont("italics_font", "RichTextLabel", fonts.Italics);
        theme.SetFont("bold_italics_font", "RichTextLabel", fonts.BoldItalics);
    }

    private static SystemFont CreateCjkFont(float sampling = 0f) => new()
    {
        Oversampling = sampling,
        FontNames = ["Noto Sans CJK SC", "Noto Sans SC", "Droid Sans Fallback", "Microsoft YaHei", "SimHei", "PingFang SC", "WenQuanYi Micro Hei", "Sans-Serif"]
    };

    private static SystemFont CreateEmojiFallback() => new()
    {
        FontNames = ["Segoe UI Emoji", "Apple Color Emoji", "Noto Color Emoji", "Noto Emoji", "Emoji"]
    };

    /// <summary>部分安卓系统按字体家族查询时仅返回拉丁字体。直接检查字库中的汉字和中文标点，所有页面共用同一份字库。</summary>
    private static Font AndroidCjkFont()
    {
        if (_androidCjk != null) return _androidCjk;
        var paths = OS.GetSystemFontPathForText("sans-serif", "中文。", "zh_CN", "Hans")
            .Prepend("/system/fonts/NotoSansCJK-Regular.ttc").Distinct();
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var file = new FontFile();
            if (file.LoadDynamicFont(path) != Error.Ok) continue;
            file.Oversampling = MenuSampling;
            // Android 标准 Noto CJK 合集中第三个字面为简体中文。
            Font font = path.EndsWith("NotoSansCJK-Regular.ttc", StringComparison.Ordinal) && file.GetFaceCount() >= 3
                ? new FontVariation { BaseFont = file, VariationFaceIndex = 2 }
                : file;
            if (font.HasChar('中') && font.HasChar('。')) return _androidCjk = font;
        }
        return _androidCjk = CreateCjkFont(MenuSampling);
    }

    /// <summary>
    /// Godot 4 的 FontVariation 不会把增粗和斜切传播到 Fallbacks，因此像素主字体与 CJK 回退须各自派生变体，
    /// 末尾的 Emoji 字体保持不变形以免彩色图标模糊或倾斜错位。
    /// </summary>
    private static (Font Normal, Font Bold, Font Italics, Font BoldItalics) BuildFontVariants(
        float sampling = 0f, bool includePixelFont = true)
    {
        var cjkBase = GamePlatform.IsAndroid ? AndroidCjkFont() : CreateCjkFont(sampling);
        var emojiFallback = CreateEmojiFallback();

        var cjkNormal = WrapVariant(cjkBase, bold: false, italic: false, [emojiFallback]);
        var cjkBold = WrapVariant(cjkBase, bold: true, italic: false, [emojiFallback]);
        var cjkItalics = WrapVariant(cjkBase, bold: false, italic: true, [emojiFallback]);
        var cjkBoldItalics = WrapVariant(cjkBase, bold: true, italic: true, [emojiFallback]);

        var pixelFont = includePixelFont ? LoadPixelFontRaw() : null;
        if (pixelFont == null)
            return (cjkNormal, cjkBold, cjkItalics, cjkBoldItalics);

        // 菜单的父控件还会放大约两倍，按屏幕像素预先栅格化字形。
        if (sampling > 0)
            pixelFont.Oversampling = sampling;

        pixelFont.Fallbacks = [cjkNormal, emojiFallback];
        var pixelBold = WrapVariant(pixelFont, bold: true, italic: false, [cjkBold, emojiFallback]);
        var pixelItalics = WrapVariant(pixelFont, bold: false, italic: true, [cjkItalics, emojiFallback]);
        var pixelBoldItalics = WrapVariant(pixelFont, bold: true, italic: true, [cjkBoldItalics, emojiFallback]);
        return (pixelFont, pixelBold, pixelItalics, pixelBoldItalics);

        static FontVariation WrapVariant(Font baseFont, bool bold, bool italic, Font[] fallbacks) => new()
        {
            BaseFont = baseFont,
            VariationEmbolden = bold ? BoldEmbolden : 0f,
            VariationTransform = italic ? ItalicSkew : Transform2D.Identity,
            Fallbacks = new Godot.Collections.Array<Font>(fallbacks)
        };
    }

    private static FontFile? LoadPixelFontRaw()
    {
        const string fontPath = RichTextConstants.ResourcePrefix + "assets/fonts/pixel_font.ttf";
        if (ResourceLoader.Exists(fontPath))
        {
            var res = ResourceLoader.Load<FontFile>(fontPath);
            if (res != null) return res.Duplicate() as FontFile ?? res;
        }

        string globalized = ProjectSettings.GlobalizePath(fontPath);
        if (File.Exists(globalized))
        {
            var f = new FontFile();
            if (f.LoadDynamicFont(globalized) == Error.Ok)
                return f;
        }
        return null;
    }
}
