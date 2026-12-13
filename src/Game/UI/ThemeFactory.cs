using Godot;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 统一构建像素风 UI 主题（使用原版 Chrome 九宫格贴图 + 中文回退字体 + 像素文字描边）。
/// </summary>
public static class ThemeFactory
{
    private static Theme? _cached;
    private static Theme? _readingTheme;
    private static Theme? _menuTheme;
    private static Font? _pixelBadgeFont;
    private static Font? _androidCjk;
    private const float MenuSampling = 3.25f;

    /// <summary>菜单根节点已经承担整体缩放，未指定字号的控件沿用两倍素材对应的字号。</summary>
    public static Theme GetMenuTheme()
    {
        if (!GamePlatform.IsAndroid) return GetDefaultTheme();
        if (_menuTheme != null) return _menuTheme;
        _menuTheme = (Theme)GetDefaultTheme().Duplicate();
        _menuTheme.DefaultFontSize = 14;
        _menuTheme.DefaultFont = BuildCompositeFont(MenuSampling);
        return _menuTheme;
    }

    /// <summary>署名和协议混排中文、重音拉丁字母和网址，单独使用系统正文与中文回退字体。</summary>
    public static Theme GetReadingTheme()
    {
        if (_readingTheme != null) return _readingTheme;
        var theme = (Theme)GetMenuTheme().Duplicate();
        var font = GamePlatform.IsAndroid ? AndroidCjkFont() : CreateCjkFont();
        theme.DefaultFont = font;
        theme.SetFont("normal_font", "RichTextLabel", font);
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

        _pixelBadgeFont = BuildCompositeFont();
        return _pixelBadgeFont;
    }

    public static Theme GetDefaultTheme()
    {
        if (_cached != null) return _cached;

        var theme = new Theme();
        var font = BuildCompositeFont();
        theme.DefaultFont = font;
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

    private static SystemFont CreateCjkFont(float sampling = 0f) => new()
    {
        Oversampling = sampling,
        FontNames = ["Noto Sans CJK SC", "Noto Sans SC", "Droid Sans Fallback", "Microsoft YaHei", "SimHei", "PingFang SC", "WenQuanYi Micro Hei", "Sans-Serif"]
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

    private static Font BuildCompositeFont(float sampling = 0f)
    {
        var cjkFallback = GamePlatform.IsAndroid ? AndroidCjkFont() : CreateCjkFont(sampling);
        var emojiFallback = new SystemFont
        {
            FontNames = ["Segoe UI Emoji", "Apple Color Emoji", "Noto Color Emoji", "Noto Emoji", "Emoji"]
        };

        var pixelFont = LoadPixelFontRaw();
        if (pixelFont == null)
        {
            cjkFallback.Fallbacks = [emojiFallback];
            return cjkFallback;
        }
        // 菜单的父控件还会放大约两倍，按屏幕像素预先栅格化字形。
        if (sampling > 0)
            pixelFont.Oversampling = sampling;
        pixelFont.Fallbacks = [cjkFallback, emojiFallback];
        return pixelFont;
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
