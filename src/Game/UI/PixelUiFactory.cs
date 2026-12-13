using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

public enum ChromeType
{
    Window,
    WindowSilver,
    Toast,
    GreyButtonTr,
    ToastTrHeavy,
    RedButton,
    GreyButton,
    Tag,
    TabSet,
    TabSelected,
    TabUnselected
}

public enum UiIcon
{
    Enter,
    Gold,
    Rankings,
    Changes,
    Prefs,
    Journal,
    Exit,
    DisplayPort,
    DisplayLand,
    Data,
    Audio,
    Langs,
    Keyboard,
    Info,
    Warning,
    Unchecked,
    Checked,
    Close,
    BackpackLrg,
    Backpack,
    SeedPouch,
    ScrollHolder,
    WandHolster,
    PotionBandolier,
    Magnify,
    Buffs,
    Sleep,
    Alert,
    Lost,
    Busy,
    Arrow,
    Stairs,
    Skull,
    Depth,
    Badges,
    Shpx,
    Target,
    Plus,
    Repeat,
    Catalog,
    Alchemy,
    EnergySml,
    Seed,
    Copy,
    ChallengeColor,
    Libgdx,
    Aleks,
    Wata,
    Celesti,
    Kristjan,
    Arcnor,
    Purigro,
    CubeCode
}

public enum BannerType
{
    TitlePort,
    TitleGlowPort,
    TitleLand,
    TitleGlowLand,
    BossSlain,
    GameOver,
    SelectYourHero
}

/// <summary>
/// 原版像素 UI 贴图裁剪、整数倍 Nearest 缩放与九宫格 StyleBoxTexture 构造工厂。
/// 将原版低分辨率贴图按整数倍预放大，保证高分屏下边框与图标像素锐利，同时不影响中文字体清晰度。
/// </summary>
public static class PixelUiFactory
{
    public const string ChromePath = "res://assets/interfaces/chrome.png";
    public const string IconsPath = "res://assets/interfaces/icons.png";
    public const string BannersPath = "res://assets/interfaces/banners.png";
    public const string StatusPanePath = "res://assets/interfaces/status_pane.png";
    public const string MenuPanePath = "res://assets/interfaces/menu_pane.png";
    public const string MenuButtonPath = "res://assets/interfaces/menu_button.png";
    public const string ToolbarPath = "res://assets/interfaces/toolbar.png";
    public const string BossHpPath = "res://assets/interfaces/boss_hp.png";
    public const string BuffsSmallPath = "res://assets/interfaces/buffs.png";
    public const string BuffsLargePath = "res://assets/interfaces/large_buffs.png";
    public const string ItemsSheetPath = "res://assets/sprites/items.png";
    public const string ItemIconsPath = "res://assets/sprites/item_icons.png";
    public const string AuthorAvatarPath = "res://assets/interfaces/right_avatar.png";
    public const string GodotIconPath = "res://assets/interfaces/icon_godot.png";
    public const string AntigravityIconPath = "res://assets/interfaces/icon_antigravity.png";
    public const string CodexIconPath = "res://assets/interfaces/icon_codex.png";
    public const int SomethingItemFrame = 0;
    public const int RingHolderFrame = 5;
    public const int PotionHolderFrame = 10;
    public const int ScrollHolderFrame = 12;
    public const int TombItemFrame = 66;
    public const int AmuletItemFrame = 109;

    private static readonly Dictionary<string, Image> SourceImages = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, ImageTexture> ScaledTextures = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, ImageTexture> TrimmedTextures = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, StyleBoxTexture> ChromeStyles = new(StringComparer.Ordinal);

    public static Image? GetSourceImage(string resPath)
    {
        if (SourceImages.TryGetValue(resPath, out var cached)) return cached;

        Image? img = null;
        if (ResourceLoader.Exists(resPath) && ResourceLoader.Load<Texture2D>(resPath) is { } resTex)
            img = resTex.GetImage();

        if (img == null)
        {
            string abs = ProjectSettings.GlobalizePath(resPath);
            if (File.Exists(abs))
            {
                var loaded = Image.LoadFromFile(abs);
                if (loaded != null && !loaded.IsEmpty())
                    img = loaded;
            }
        }

        if (img == null && GameApp.Instance.Textures.LoadTexture(resPath) is { } fallbackTex)
            img = fallbackTex.GetImage();

        if (img != null)
            SourceImages[resPath] = img;
        return img;
    }

    public static Texture2D? LoadRawTexture(string resPath) =>
        GameApp.Instance.Textures.LoadTexture(resPath)
        ?? (GetSourceImage(resPath) is { } img ? ImageTexture.CreateFromImage(img) : null);

    public static ImageTexture? GetScaledTexture(string resPath, Rect2I region, int scale = 3)
    {
        scale = Math.Max(1, scale);
        string key = $"{resPath}|{region.Position.X},{region.Position.Y},{region.Size.X},{region.Size.Y}|x{scale}";
        if (ScaledTextures.TryGetValue(key, out var cached)) return cached;

        var src = GetSourceImage(resPath);
        if (src == null) return null;

        int maxW = src.GetWidth();
        int maxH = src.GetHeight();
        int rx = Math.Clamp(region.Position.X, 0, Math.Max(0, maxW - 1));
        int ry = Math.Clamp(region.Position.Y, 0, Math.Max(0, maxH - 1));
        int rw = Math.Clamp(region.Size.X, 1, maxW - rx);
        int rh = Math.Clamp(region.Size.Y, 1, maxH - ry);

        var sub = src.GetRegion(new Rect2I(rx, ry, rw, rh));
        if (scale > 1)
            sub.Resize(rw * scale, rh * scale, Image.Interpolation.Nearest);

        var tex = ImageTexture.CreateFromImage(sub);
        ScaledTextures[key] = tex;
        return tex;
    }

    public static StyleBoxTexture CreateNinePatchStyle(
        string resPath,
        Rect2I region,
        int marginLeft,
        int marginTop,
        int marginRight,
        int marginBottom,
        int scale = 3,
        Color? modulate = null,
        int contentMarginX = 12,
        int contentMarginY = 8)
    {
        var tex = GetScaledTexture(resPath, region, scale);
        var style = new StyleBoxTexture
        {
            Texture = tex,
            TextureMarginLeft = marginLeft * scale,
            TextureMarginTop = marginTop * scale,
            TextureMarginRight = marginRight * scale,
            TextureMarginBottom = marginBottom * scale,
            ContentMarginLeft = contentMarginX,
            ContentMarginRight = contentMarginX,
            ContentMarginTop = contentMarginY,
            ContentMarginBottom = contentMarginY,
            AxisStretchHorizontal = StyleBoxTexture.AxisStretchMode.Stretch,
            AxisStretchVertical = StyleBoxTexture.AxisStretchMode.Stretch
        };
        if (modulate.HasValue)
            style.ModulateColor = modulate.Value;
        return style;
    }

    public static (int Left, int Top, int Right, int Bottom) GetChromeMargins(ChromeType type, int scale = 3)
    {
        var (_, ml, mt, mr, mb) = GetChromeSpec(type);
        return (ml * scale, mt * scale, mr * scale, mb * scale);
    }

    private static (Rect2I Rect, int Ml, int Mt, int Mr, int Mb) GetChromeSpec(ChromeType type) => type switch
    {
        ChromeType.Window => (new Rect2I(0, 0, 20, 20), 6, 6, 6, 6),
        ChromeType.WindowSilver => (new Rect2I(86, 0, 22, 22), 7, 7, 7, 7),
        ChromeType.Toast => (new Rect2I(20, 0, 9, 9), 4, 4, 4, 4),
        ChromeType.GreyButtonTr => (new Rect2I(20, 9, 9, 9), 4, 4, 4, 4),
        ChromeType.ToastTrHeavy => (new Rect2I(29, 9, 9, 9), 4, 4, 4, 4),
        ChromeType.RedButton => (new Rect2I(38, 0, 6, 6), 2, 2, 2, 2),
        ChromeType.GreyButton => (new Rect2I(38, 6, 6, 6), 2, 2, 2, 2),
        ChromeType.Tag => (new Rect2I(22, 18, 16, 14), 3, 3, 3, 3),
        ChromeType.TabSet => (new Rect2I(64, 0, 20, 20), 6, 6, 6, 6),
        ChromeType.TabSelected => (new Rect2I(65, 22, 8, 13), 3, 7, 3, 5),
        ChromeType.TabUnselected => (new Rect2I(75, 22, 8, 13), 3, 7, 3, 5),
        _ => (new Rect2I(0, 0, 20, 20), 6, 6, 6, 6)
    };

    public static StyleBoxTexture GetChromeStyle(
        ChromeType type,
        int scale = 3,
        Color? modulate = null,
        int contentMarginX = 12,
        int contentMarginY = 8)
    {
        var (rect, ml, mt, mr, mb) = GetChromeSpec(type);
        // 窗口/面板级 Chrome 的内容边距不得小于像素边框厚度，防止内部文字或滚动条压盖像素边框
        if (type is ChromeType.Window or ChromeType.WindowSilver or ChromeType.TabSet or ChromeType.Toast)
        {
            contentMarginX = Math.Max(contentMarginX, Math.Max(ml, mr) * scale);
            contentMarginY = Math.Max(contentMarginY, Math.Max(mt, mb) * scale);
        }

        var c = modulate ?? Colors.White;
        string key = $"{type}|x{scale}|{c.ToHtml()}|{contentMarginX}|{contentMarginY}";
        if (ChromeStyles.TryGetValue(key, out var cached)) return cached;

        var style = CreateNinePatchStyle(ChromePath, rect, ml, mt, mr, mb, scale, c, contentMarginX, contentMarginY);
        ChromeStyles[key] = style;
        return style;
    }

    /// <summary>让底部页签压住窗口下边框，左右各留一个逻辑像素，等宽分配剩余空间。</summary>
    /// <param name="shell">依次容纳窗口与页签的纵向布局。</param>
    /// <param name="inset">页签行的外边距。</param>
    /// <param name="row">图标页签行。</param>
    /// <param name="scale">窗口边框的整倍缩放。</param>
    public static void LayoutBottomTabs(VBoxContainer shell, MarginContainer inset, HBoxContainer row, int scale)
    {
        shell.AddThemeConstantOverride("separation", -6 * scale);
        inset.AddThemeConstantOverride("margin_left", scale);
        inset.AddThemeConstantOverride("margin_right", scale);
        row.AddThemeConstantOverride("separation", scale);
    }

    /// <summary>选中图标与窗口连成一体，未选中图标上移并裁去伸入窗口的部分。</summary>
    /// <param name="texture">页签图标。</param>
    /// <param name="title">悬停时显示的本地化名称。</param>
    /// <param name="active">是否为当前页。</param>
    /// <param name="scale">窗口边框的整倍缩放。</param>
    /// <param name="height">页签逻辑高度。</param>
    /// <param name="iconSize">图标的逻辑尺寸。</param>
    /// <returns>可绑定点击事件的等宽页签。</returns>
    public static Button CreateBottomTab(Texture2D? texture, string title, bool active, int scale,
        int height, Vector2I iconSize)
    {
        var tab = new Button
        {
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(iconSize.X + 6, height) * scale,
            FocusMode = Control.FocusModeEnum.None,
            TooltipText = title,
            MouseDefaultCursorShape = Control.CursorShape.PointingHand
        };
        var chrome = active ? ChromeType.TabSelected : ChromeType.TabUnselected;
        var normal = GetChromeStyle(chrome, scale, Colors.White, 0, 0);
        var highlight = GetChromeStyle(chrome, scale, new Color(1.2f, 1.2f, 1.2f), 0, 0);
        tab.AddThemeStyleboxOverride("normal", normal);
        tab.AddThemeStyleboxOverride("hover", highlight);
        tab.AddThemeStyleboxOverride("pressed", highlight);
        tab.AddThemeStyleboxOverride("focus", active ? normal : highlight);

        int clipTop = active ? 0 : 5;
        var cut = new Control { ClipContents = true, MouseFilter = Control.MouseFilterEnum.Ignore };
        tab.AddChild(cut);
        cut.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        cut.OffsetTop = clipTop * scale;
        var icon = new TextureRect
        {
            Texture = texture,
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            Modulate = new Color(1, 1, 1, active ? 1f : 0.6f)
        };
        cut.AddChild(icon);
        icon.AnchorLeft = icon.AnchorRight = 0.5f;
        icon.OffsetLeft = -MathF.Floor(iconSize.X * scale / 2f);
        icon.OffsetRight = icon.OffsetLeft + iconSize.X * scale;
        icon.OffsetTop = MathF.Round(((height - iconSize.Y) / 2f - (active ? 1 : 3) - clipTop) * scale);
        icon.OffsetBottom = icon.OffsetTop + iconSize.Y * scale;
        return tab;
    }

    public static ImageTexture? GetIcon(UiIcon icon, int scale = 2)
    {
        var rect = icon switch
        {
            UiIcon.Enter => new Rect2I(0, 0, 16, 16),
            UiIcon.Gold => new Rect2I(17, 0, 17, 16),
            UiIcon.Rankings => new Rect2I(34, 0, 17, 16),
            UiIcon.Changes => new Rect2I(85, 0, 15, 15),
            UiIcon.Prefs => new Rect2I(102, 0, 14, 14),
            UiIcon.Journal => new Rect2I(136, 0, 17, 15),
            UiIcon.Exit => new Rect2I(0, 16, 15, 11),
            UiIcon.DisplayPort => new Rect2I(16, 16, 12, 16),
            UiIcon.DisplayLand => new Rect2I(32, 16, 16, 12),
            UiIcon.Data => new Rect2I(48, 16, 14, 15),
            UiIcon.Audio => new Rect2I(64, 16, 14, 14),
            UiIcon.Langs => new Rect2I(80, 16, 14, 11),
            UiIcon.Keyboard => new Rect2I(112, 16, 15, 12),
            UiIcon.Info => new Rect2I(16, 32, 14, 14),
            UiIcon.Warning => new Rect2I(32, 32, 14, 14),
            UiIcon.Unchecked => new Rect2I(48, 32, 12, 12),
            UiIcon.Checked => new Rect2I(64, 32, 12, 12),
            UiIcon.Close => new Rect2I(80, 32, 11, 11),
            UiIcon.Backpack => new Rect2I(176, 80, 10, 10),
            UiIcon.ScrollHolder => new Rect2I(186, 80, 10, 10),
            UiIcon.SeedPouch => new Rect2I(196, 80, 10, 10),
            UiIcon.WandHolster => new Rect2I(206, 80, 10, 10),
            UiIcon.PotionBandolier => new Rect2I(216, 80, 10, 10),
            UiIcon.BackpackLrg => new Rect2I(0, 48, 16, 16),
            UiIcon.Magnify => new Rect2I(32, 48, 14, 14),
            UiIcon.Buffs => new Rect2I(64, 48, 16, 15),
            UiIcon.Sleep => new Rect2I(16, 80, 9, 8),
            UiIcon.Alert => new Rect2I(16, 88, 8, 8),
            UiIcon.Lost => new Rect2I(24, 88, 8, 8),
            UiIcon.Busy => new Rect2I(8, 80, 8, 8),
            UiIcon.Arrow => new Rect2I(128, 32, 11, 11),
            UiIcon.Stairs => new Rect2I(0, 64, 15, 16),
            UiIcon.Skull => new Rect2I(0, 80, 8, 8),
            UiIcon.Depth => new Rect2I(32, 80, 6, 7),
            UiIcon.Badges => new Rect2I(51, 0, 16, 16),
            UiIcon.Shpx => new Rect2I(119, 0, 16, 16),
            UiIcon.Target => new Rect2I(0, 32, 16, 16),
            UiIcon.Plus => new Rect2I(96, 32, 11, 11),
            UiIcon.Repeat => new Rect2I(112, 32, 11, 11),
            UiIcon.Catalog => new Rect2I(80, 48, 13, 16),
            UiIcon.Alchemy => new Rect2I(96, 48, 16, 16),
            UiIcon.EnergySml => new Rect2I(168, 88, 8, 7),
            UiIcon.Seed => new Rect2I(176, 16, 15, 10),
            UiIcon.Copy => new Rect2I(176, 32, 13, 13),
            UiIcon.ChallengeColor => new Rect2I(144, 32, 15, 12),
            UiIcon.Libgdx => new Rect2I(0, 96, 16, 13),
            UiIcon.Aleks => new Rect2I(16, 96, 16, 13),
            UiIcon.Wata => new Rect2I(0, 112, 17, 12),
            UiIcon.Celesti => new Rect2I(32, 96, 32, 32),
            UiIcon.Kristjan => new Rect2I(64, 96, 32, 32),
            UiIcon.Arcnor => new Rect2I(96, 96, 32, 32),
            UiIcon.Purigro => new Rect2I(128, 96, 32, 32),
            UiIcon.CubeCode => new Rect2I(160, 96, 27, 30),
            _ => new Rect2I(0, 0, 16, 16)
        };
        return GetScaledTexture(IconsPath, rect, scale);
    }

    /// <summary>
    /// 按原版 PixelScene / WndSettings 逻辑计算有效 UI 像素缩放倍率：
    /// 自动档在安卓采用 4 倍，桌面依视口在 2 至 4 倍之间自适应。
    /// </summary>
    public static int GetEffectiveUiScale(Vector2 viewportSize)
    {
        var settings = GameApp.Instance.Settings;
        if (settings.UiScale > 0)
            return Math.Clamp(settings.UiScale, 2, GameSettings.MaximumUiScale);
        if (GamePlatform.IsAndroid) return 4;

        float w = MathF.Max(1f, viewportSize.X);
        float h = MathF.Max(1f, viewportSize.Y);
        return Math.Clamp((int)MathF.Floor(MathF.Min(w / 440f, h / 260f)), 2, 4);
    }

    /// <summary>对照原版 PixelScene.landscape()：界面模式为平板/完整或视口宽度大于高度时为横屏。</summary>
    public static bool IsLandscape(Vector2 viewportSize) =>
        viewportSize.X > viewportSize.Y || (!GamePlatform.IsAndroid && GameApp.Instance.Settings.InterfaceSize > 0);

    /// <summary>
    /// 从原版 items.png（32 列 × 16×16）按整数倍 Nearest 缩放裁剪指定帧（用于占位图标与金币显示）。
    /// </summary>
    public static ImageTexture? GetItemSheetFrame(int frameIndex, int scale = 2)
    {
        if (frameIndex < 0) return null;
        var src = GetSourceImage(ItemsSheetPath);
        if (src == null) return null;

        const int cell = 16;
        int cols = Math.Max(1, src.GetWidth() / cell);
        int col = frameIndex % cols;
        int row = frameIndex / cols;
        if (col * cell + cell > src.GetWidth() || row * cell + cell > src.GetHeight())
            return null;

        return GetScaledTexture(ItemsSheetPath, new Rect2I(col * cell, row * cell, cell, cell), scale);
    }

    /// <summary>
    /// 复刻原版 ItemSpriteSheet.assignItemRect 语义：从 items.png 的 16×16 槽位内裁掉透明留白，
    /// 仅保留有效图形包围盒并按整数倍 Nearest 缩放，保证不同宽高占比的装备占位符重心居中且密度一致。
    /// </summary>
    public static ImageTexture? GetTrimmedItemSheetFrame(int frameIndex, int scale = 1)
    {
        scale = Math.Max(1, scale);
        string key = $"trimmed_item|{frameIndex}|x{scale}";
        if (TrimmedTextures.TryGetValue(key, out var cached)) return cached;

        if (frameIndex < 0) return null;
        var src = GetSourceImage(ItemsSheetPath);
        if (src == null) return null;

        const int cell = 16;
        int cols = Math.Max(1, src.GetWidth() / cell);
        int col = frameIndex % cols;
        int row = frameIndex / cols;
        if (col * cell + cell > src.GetWidth() || row * cell + cell > src.GetHeight())
            return null;

        var sub = src.GetRegion(new Rect2I(col * cell, row * cell, cell, cell));
        var used = sub.GetUsedRect();
        if (used.HasArea())
            sub = sub.GetRegion(used);
        if (scale > 1)
            sub.Resize(sub.GetWidth() * scale, sub.GetHeight() * scale, Image.Interpolation.Nearest);

        var tex = ImageTexture.CreateFromImage(sub);
        TrimmedTextures[key] = tex;
        return tex;
    }

    /// <summary>
    /// 从 item_icons.png（16 列 × 8×8）裁剪并去除透明边，返回 1x 原始尺寸角标纹理（戒指/药水/卷轴右上角角标）。
    /// </summary>
    public static ImageTexture? GetTrimmedItemCornerIcon(int iconIndex)
    {
        if (iconIndex < 0) return null;
        string key = $"item_icon|{iconIndex}";
        if (TrimmedTextures.TryGetValue(key, out var cached)) return cached;

        var src = GetSourceImage(ItemIconsPath);
        if (src == null) return null;

        const int cell = 8;
        int cols = Math.Max(1, src.GetWidth() / cell);
        int col = iconIndex % cols;
        int row = iconIndex / cols;
        if (col * cell + cell > src.GetWidth() || row * cell + cell > src.GetHeight())
            return null;

        var sub = src.GetRegion(new Rect2I(col * cell, row * cell, cell, cell));
        var used = sub.GetUsedRect();
        if (used.HasArea())
            sub = sub.GetRegion(used);

        var tex = ImageTexture.CreateFromImage(sub);
        TrimmedTextures[key] = tex;
        return tex;
    }

    private static readonly Dictionary<ulong, Image> AtlasImageCache = [];

    /// <summary>数据包重载时释放旧图集的像素副本和依赖纹理 RID 的裁剪结果。</summary>
    internal static void ClearFrameCaches()
    {
        AtlasImageCache.Clear();
        TrimmedTextures.Clear();
    }

    private static Rect2I GetFrameRegion(AtlasTexture frame) => new(
        (int)MathF.Floor(frame.Region.Position.X),
        (int)MathF.Floor(frame.Region.Position.Y),
        Math.Max(1, (int)MathF.Round(frame.Region.Size.X)),
        Math.Max(1, (int)MathF.Round(frame.Region.Size.Y)));

    /// <summary>只缓存整张图集的解压结果，返回独立的帧像素供裁剪或缩放，避免修改共享原图。</summary>
    /// <param name="tex">原始纹理或图集帧。</param>
    /// <returns>与图集边界相交的区域，读取失败或完全越界时返回空值。</returns>
    internal static Image? ReadTextureImage(Texture2D tex)
    {
        if (tex is not AtlasTexture frame)
        {
            var image = tex.GetImage();
            if (image == null || image.IsEmpty()) return null;
            return image.IsCompressed() && image.Decompress() != Error.Ok ? null : image;
        }

        if (frame.Atlas is not { } atlas || !GodotObject.IsInstanceValid(atlas)) return null;
        ulong id = atlas.GetRid().Id;
        if (!AtlasImageCache.TryGetValue(id, out var source) || source.IsEmpty())
        {
            source = atlas.GetImage();
            if (source == null || source.IsEmpty()) return null;
            if (source.IsCompressed() && source.Decompress() != Error.Ok) return null;
            AtlasImageCache[id] = source;
        }

        var region = GetFrameRegion(frame);
        int left = Math.Clamp(region.Position.X, 0, source.GetWidth());
        int top = Math.Clamp(region.Position.Y, 0, source.GetHeight());
        int right = Math.Clamp(region.End.X, 0, source.GetWidth());
        int bottom = Math.Clamp(region.End.Y, 0, source.GetHeight());
        return right > left && bottom > top
            ? source.GetRegion(new Rect2I(left, top, right - left, bottom - top))
            : null;
    }

    /// <summary>
    /// 对任意物品纹理（包括 AtlasTexture）裁掉透明留白，返回原始 1x 有效像素纹理以保证在物品槽中统一整数放大且居中。
    /// 注意：Godot 4 中同一张 Atlas 切出的 AtlasTexture 会共享同一份底层 Atlas RID，因此必须将 Atlas RID + Region 共同作为缓存键。
    /// </summary>
    public static ImageTexture? GetTrimmedTexture(Texture2D? tex)
    {
        if (tex == null) return null;

        string cacheKey;
        if (tex is AtlasTexture at)
        {
            if (at.Atlas is not { } atlas || !GodotObject.IsInstanceValid(atlas)) return null;
            var regionRect = GetFrameRegion(at);
            ulong atlasId = atlas.GetRid().Id;
            cacheKey = $"trimmed_atlas|{atlasId}|{regionRect.Position.X},{regionRect.Position.Y},{regionRect.Size.X},{regionRect.Size.Y}";
        }
        else
        {
            cacheKey = $"trimmed_tex|{tex.GetRid().Id}|{tex.GetWidth()}x{tex.GetHeight()}";
        }

        if (TrimmedTextures.TryGetValue(cacheKey, out var cached) && GodotObject.IsInstanceValid(cached)) return cached;
        using var subImg = ReadTextureImage(tex);
        if (subImg == null || subImg.IsEmpty()) return null;

        var used = subImg.GetUsedRect();
        var cropped = used.HasArea() ? subImg.GetRegion(used) : subImg;
        var result = ImageTexture.CreateFromImage(cropped);
        TrimmedTextures[cacheKey] = result;
        return result;
    }

    /// <summary>
    /// 复刻原版 CheckBox（GreyButton 底框 + 文本 + 右侧 UNCHECKED/CHECKED 像素图标）。
    /// </summary>
    public static Button CreatePixelCheckBox(string label, bool initial, int scale, Action<bool> onChanged)
    {
        bool state = initial;
        int iconScale = Math.Max(1, scale);
        var btn = new Button
        {
            CustomMinimumSize = new Vector2(0f, 16f * scale),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            Alignment = HorizontalAlignment.Left,
            Text = label
        };
        btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 3, 12, 20));
        ApplyButtonChrome(btn, ChromeType.GreyButton, scale, padX: 8, padY: 4);

        var iconRect = new TextureRect
        {
            Texture = GetIcon(state ? UiIcon.Checked : UiIcon.Unchecked, Math.Max(1, iconScale - 1)),
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        iconRect.SetAnchorsPreset(Control.LayoutPreset.CenterRight);
        iconRect.GrowHorizontal = Control.GrowDirection.Begin;
        iconRect.OffsetRight = -8f;
        iconRect.OffsetLeft = -8f - 12f * Math.Max(1, iconScale - 1);
        iconRect.OffsetTop = -6f * Math.Max(1, iconScale - 1);
        iconRect.OffsetBottom = 6f * Math.Max(1, iconScale - 1);
        btn.AddChild(iconRect);

        btn.Pressed += () =>
        {
            state = !state;
            iconRect.Texture = GetIcon(state ? UiIcon.Checked : UiIcon.Unchecked, Math.Max(1, iconScale - 1));
            onChanged(state);
        };
        return btn;
    }

    /// <summary>
    /// 复刻原版 OptionSlider：上方居中标题、左右 min/max 文字、深灰水平滑轨与竖向刻度、RedButton 滑块把手。
    /// </summary>
    public static Control CreateOptionSlider(
        string title,
        string minLabel,
        string maxLabel,
        int min,
        int max,
        int initial,
        int scale,
        Action<int> onChanged) =>
        new OptionSliderControl(title, minLabel, maxLabel, min, max, initial, scale, onChanged);

    /// <summary>
    /// 严格复刻原版 StyledButton.layout()：图标与文字作为一个整体在按钮内居中排版。
    /// </summary>
    public static (Button Button, Label Label) CreateStyledButton(
        string text,
        Texture2D? icon,
        ChromeType chrome,
        int scale,
        Action onPressed,
        Color? textColor = null,
        int minHeight = 0)
    {
        int chromeScale = Math.Clamp(scale, 2, 3);
        var btn = new Button
        {
            Text = "",
            CustomMinimumSize = new Vector2(0f, minHeight > 0 ? minHeight : MathF.Max(36f, 20f * scale)),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            FocusMode = Control.FocusModeEnum.None
        };
        ApplyButtonChrome(btn, chrome, chromeScale, padX: 8, padY: 4);
        btn.Pressed += onPressed;

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        btn.AddChild(center);

        var row = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        row.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        center.AddChild(row);

        if (icon != null)
        {
            var iconRect = new TextureRect
            {
                Texture = icon,
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                SizeFlagsVertical = Control.SizeFlags.ShrinkCenter,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            row.AddChild(iconRect);
        }

        var label = new Label
        {
            Text = text,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        label.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 5, 14, 20));
        label.AddThemeColorOverride("font_color", textColor ?? new Color(0.96f, 0.94f, 0.88f));
        label.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        label.AddThemeConstantOverride("outline_size", 2);
        row.AddChild(label);

        return (btn, label);
    }

    public static ImageTexture? ScaleTexture(Texture2D? source, int scale)
    {
        if (source == null) return null;
        scale = Math.Max(1, scale);
        if (scale == 1 && source is ImageTexture directImg)
            return directImg;

        var img = source.GetImage();
        if (img == null || img.IsEmpty()) return source as ImageTexture;
        if (img.IsCompressed()) img.Decompress();
        if (scale > 1)
            img.Resize(img.GetWidth() * scale, img.GetHeight() * scale, Image.Interpolation.Nearest);
        return ImageTexture.CreateFromImage(img);
    }

    public static ImageTexture? GetBanner(BannerType banner, int scale = 3)
    {
        var rect = banner switch
        {
            BannerType.TitlePort => new Rect2I(0, 0, 139, 100),
            BannerType.TitleGlowPort => new Rect2I(139, 0, 139, 100),
            BannerType.TitleLand => new Rect2I(0, 100, 240, 57),
            BannerType.TitleGlowLand => new Rect2I(240, 100, 240, 57),
            BannerType.BossSlain => new Rect2I(0, 157, 128, 35),
            BannerType.GameOver => new Rect2I(0, 192, 128, 35),
            BannerType.SelectYourHero => new Rect2I(0, 227, 128, 21),
            _ => new Rect2I(0, 100, 240, 57)
        };
        return GetScaledTexture(BannersPath, rect, scale);
    }

    public static ImageTexture? GetHeroClassIcon(string? heroId, int scale = 2) =>
        heroId == BaseActorIds.Warrior ? GetItemSheetFrame(98, scale) : null;

    public static string ResolveHeroSpritePath(string? heroId)
    {
        var db = GameApp.Instance.Data.Database;
        return db.Heroes.TryGet(heroId ?? "", out var hero) && hero.SpriteSheetId is { } id
            && db.Sprites.TryGet(id, out var sheet) ? sheet.TexturePath : "res://assets/sprites/warrior.png";
    }

    public static ImageTexture? GetHeroAvatar(string sheetPath = "res://assets/sprites/warrior.png",
        int armorTier = 0, int scale = 3, bool fullSprite = false)
    {
        var src = GetSourceImage(sheetPath);
        if (src == null) return null;
        int tier = Math.Clamp(armorTier, 0, Math.Max(0, src.GetHeight() / 15 - 1));
        return GetScaledTexture(sheetPath, new Rect2I(fullSprite ? 0 : 1, tier * 15, fullSprite ? 12 : 11, 15), scale);
    }

    /// <summary>
    /// 按整数倍 Nearest 缩放裁剪原版 Buff 图标：
    /// - large=false 使用 7×7 小图标（status_pane 凹槽用）
    /// - large=true 使用 16×16 大图标（WndHero / WndInfoBuff 用）
    /// 列数动态取图集宽度 / 单格尺寸，严格对齐原版 TextureFilm 行为。
    /// </summary>
    public static ImageTexture? GetBuffIcon(int index, bool large, int scale = 3)
    {
        if (index < 0) return null;
        string path = large ? BuffsLargePath : BuffsSmallPath;
        var src = GetSourceImage(path);
        if (src == null) return null;

        int cell = large ? 16 : 7;
        int cols = Math.Max(1, src.GetWidth() / cell);
        int col = index % cols;
        int row = index / cols;
        if (col * cell + cell > src.GetWidth() || row * cell + cell > src.GetHeight())
            return null;

        return GetScaledTexture(path, new Rect2I(col * cell, row * cell, cell, cell), scale);
    }

    public static Texture2D? GetBuffIcon(Buff buff, bool large, int scale = 3)
    {
        if (buff.Def.IconKey is not { } iconKey) return null;
        if (!GameApp.Instance.Data.Database.Sprites.TryGet(BaseVisualIds.BuffIcons, out var sheet))
            return null;

        if (sheet.Frames.TryGetValue(iconKey, out int frameIdx))
            return (Texture2D?)GetBuffIcon(frameIdx, large, scale) ?? GameApp.Instance.Textures.GetNamedFrame(sheet, iconKey);

        return GameApp.Instance.Textures.GetNamedFrame(sheet, iconKey);
    }

    /// <summary>
    /// 仅用于原版破坏性/清空操作（如删除存档、清空炼金槽、关闭提示条）的红底 × 按钮。
    /// 普通浮窗与全屏页面禁止调用此方法。
    /// </summary>
    public static TextureButton CreateCloseButton(int scale = 3)
    {
        var normal = GetIcon(UiIcon.Close, scale);
        var hover = GetTintedIcon(UiIcon.Close, scale, new Color(1.18f, 1.18f, 1.18f, 1f));
        var pressed = GetTintedIcon(UiIcon.Close, scale, new Color(0.75f, 0.75f, 0.75f, 1f));
        Vector2 size = normal?.GetSize() ?? new Vector2(11f * scale, 11f * scale);
        return new TextureButton
        {
            TextureNormal = normal,
            TextureHover = hover,
            TexturePressed = pressed,
            TextureFocused = hover,
            CustomMinimumSize = size,
            StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
    }

    /// <summary>
    /// 原版 ExitButton：无底框纯 Icons.EXIT 图标按钮，20×20 逻辑热区，专用于全屏页面右上角返回。
    /// </summary>
    public static TextureButton CreateExitButton(int scale = 3, Action? onPressed = null)
    {
        int iconScale = Math.Max(1, scale);
        var normal = GetIcon(UiIcon.Exit, iconScale);
        var hover = GetTintedIcon(UiIcon.Exit, iconScale, new Color(1.22f, 1.22f, 1.22f, 1f));
        var pressed = GetTintedIcon(UiIcon.Exit, iconScale, new Color(1.5f, 1.5f, 1.5f, 1f));
        var disabled = GetTintedIcon(UiIcon.Exit, iconScale, new Color(1f, 1f, 1f, 0.3f));
        var btn = new TextureButton
        {
            TextureNormal = normal,
            TextureHover = hover,
            TexturePressed = pressed,
            TextureFocused = hover,
            TextureDisabled = disabled,
            CustomMinimumSize = new Vector2(20f * iconScale, 20f * iconScale),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            FocusMode = Control.FocusModeEnum.None
        };
        if (onPressed != null)
            btn.Pressed += onPressed;
        return btn;
    }

    /// <summary>
    /// 创建原版全屏页面顶部栏（20px 逻辑高度）：居中 IconTitle + 右上角纯图标 ExitButton。
    /// </summary>
    public static (Control Bar, TextureRect Icon, Label Title, TextureButton ExitButton) CreateFullscreenHeader(
        Control host,
        UiIcon icon,
        string titleText,
        int scale,
        Action onExit)
    {
        int barH = Math.Max(36, 20 * scale);
        var bar = new Control
        {
            CustomMinimumSize = new Vector2(0f, barH),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        bar.SetAnchorsPreset(Control.LayoutPreset.TopWide);
        bar.OffsetBottom = barH;
        host.AddChild(bar);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        bar.AddChild(center);

        var titleRow = new HBoxContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        titleRow.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        center.AddChild(titleRow);

        var iconRect = new TextureRect
        {
            Texture = GetIcon(icon, Math.Clamp(scale, 2, 3)),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        titleRow.AddChild(iconRect);

        var titleLbl = new Label
        {
            Text = titleText,
            VerticalAlignment = VerticalAlignment.Center
        };
        titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 5, 16, 24));
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 1f, 0x44 / 255f));
        titleLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        titleLbl.AddThemeConstantOverride("outline_size", 2);
        titleRow.AddChild(titleLbl);

        var exitBtn = CreateExitButton(scale, onExit);
        exitBtn.SetAnchorsPreset(Control.LayoutPreset.TopRight);
        exitBtn.GrowHorizontal = Control.GrowDirection.Begin;
        exitBtn.OffsetLeft = -exitBtn.CustomMinimumSize.X;
        exitBtn.OffsetRight = 0f;
        exitBtn.OffsetTop = 0f;
        exitBtn.OffsetBottom = exitBtn.CustomMinimumSize.Y;
        bar.AddChild(exitBtn);

        return (bar, iconRect, titleLbl, exitBtn);
    }

    /// <summary>
    /// 计算随内容最大宽度自适应撑开的窗口宽度：
    /// 至少达到原版逻辑宽度，若内部内容最宽行超过基准则随之扩展，同时不超过视口安全上限。
    /// </summary>
    public static float ComputeAdaptiveWindowWidth(
        Vector2 viewSize,
        int scale,
        ChromeType chrome,
        int chromeScale,
        float baseLogicalWidth,
        float measuredContentWidth = 0f,
        float maxViewportRatio = 0.92f)
    {
        float safeMax = MathF.Max(220f, viewSize.X * maxViewportRatio);
        var (ml, _, mr, _) = GetChromeMargins(chrome, chromeScale);
        float chromeHor = ml + mr;
        float desired = MathF.Max(baseLogicalWidth * scale, measuredContentWidth + chromeHor);
        return MathF.Min(desired, safeMax);
    }

    /// <summary>
    /// 对标原版 WndOptions：居中弹窗、无右上角红底 X、选项按钮为纯文字 RedButton（无左侧图标），
    /// 支持点击窗外阴影遮罩或按 Esc 关闭。
    /// </summary>
    public static Control CreateOptionsModal(
        Node host,
        string title,
        string message,
        IReadOnlyList<(string Label, Action OnSelected)> options,
        UiIcon? titleIcon = null,
        Action? onCancelled = null,
        bool allowBackdropDismiss = true)
    {
        var fallback = new Vector2(1152f, 648f);
        var (viewSize, scale) = host is Control hostCtrl
            ? LocalLayout(hostCtrl)
            : (fallback, GetEffectiveUiScale(fallback));
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool landscape = IsLandscape(viewSize);

        var modal = new OptionsModalControl(allowBackdropDismiss, onCancelled);
        host.AddChild(modal);

        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        modal.AddChild(center);

        var panel = new PanelContainer { MouseFilter = Control.MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", GetChromeStyle(ChromeType.Window, chromeScale));
        center.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Math.Max(6, 3 * scale));
        panel.AddChild(box);

        if (!string.IsNullOrEmpty(title) || titleIcon.HasValue)
        {
            var header = new HBoxContainer();
            header.AddThemeConstantOverride("separation", Math.Max(6, 2 * scale));
            box.AddChild(header);

            if (titleIcon.HasValue)
            {
                header.AddChild(new TextureRect
                {
                    Texture = GetIcon(titleIcon.Value, Math.Clamp(scale, 2, 3)),
                    StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                    TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
                    MouseFilter = Control.MouseFilterEnum.Ignore
                });
            }

            if (!string.IsNullOrEmpty(title))
            {
                var titleLbl = new Label
                {
                    Text = title,
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart
                };
                titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 22));
                titleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
                header.AddChild(titleLbl);
            }
        }

        if (!string.IsNullOrEmpty(message))
        {
            var msgLbl = new Label
            {
                Text = message,
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            msgLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 3, 13, 18));
            box.AddChild(msgLbl);
        }

        float maxOptionW = 0f;
        var buttonsBox = new VBoxContainer();
        buttonsBox.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        box.AddChild(buttonsBox);

        for (int i = 0; i < options.Count; i++)
        {
            var (labelText, callback) = options[i];
            var btn = new Button
            {
                Text = labelText,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0f, Math.Max(32f, 18f * scale)),
                FocusMode = Control.FocusModeEnum.All
            };
            btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 19));
            ApplyButtonChrome(btn, ChromeType.RedButton, chromeScale, 8, 4);
            btn.Pressed += () =>
            {
                modal.CloseWithoutCancelCallback();
                callback();
            };
            buttonsBox.AddChild(btn);
            maxOptionW = MathF.Max(maxOptionW, btn.GetCombinedMinimumSize().X);
            if (i == 0) btn.CallDeferred(Control.MethodName.GrabFocus);
        }

        float baseLogicalW = landscape ? 144f : 120f;
        float panelW = ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, baseLogicalW, maxOptionW, 0.90f);
        panel.CustomMinimumSize = new Vector2(panelW, 0f);
        ConfigureFullscreenModal(modal);
        return modal;
    }

    private static ImageTexture? GetTintedIcon(UiIcon icon, int scale, Color tint)
    {
        var baseTex = GetIcon(icon, scale);
        if (baseTex == null) return null;
        var img = baseTex.GetImage();
        if (img == null || img.IsEmpty()) return baseTex;

        var copy = (Image)img.Duplicate();
        for (int y = 0; y < copy.GetHeight(); y++)
            for (int x = 0; x < copy.GetWidth(); x++)
            {
                var c = copy.GetPixel(x, y);
                if (c.A > 0f)
                {
                    copy.SetPixel(x, y, new Color(
                        Mathf.Clamp(c.R * tint.R, 0f, 1f),
                        Mathf.Clamp(c.G * tint.G, 0f, 1f),
                        Mathf.Clamp(c.B * tint.B, 0f, 1f),
                        c.A * tint.A));
                }
            }
        return ImageTexture.CreateFromImage(copy);
    }

    /// <summary>菜单以两倍素材和字号排版，统一缩放根节点，给窄屏和横屏保留最小可用空间。</summary>
    /// <param name="root">直接覆盖视口的菜单根节点。</param>
    /// <returns>根节点局部尺寸和内部素材倍率。</returns>
    public static (Vector2 View, int Scale) MenuLayout(Control root)
    {
        Vector2 view = root.GetViewportRect().Size;
        if (view.X <= 1 || view.Y <= 1) view = new Vector2(1152, 648);
        int scale = GetEffectiveUiScale(view);
        if (!GamePlatform.IsAndroid) return (view, scale);

        // 在 4 倍以上分配剩余空间，避免 5 倍和 6 倍同时触及上限。
        float limit = MathF.Min(view.X / 336f, view.Y / 352f);
        float zoom = scale > 4 && limit > 2f
            ? Mathf.Lerp(2f, MathF.Min(3f, limit), (scale - 4) / 2f)
            : MathF.Min(scale / 2f, limit);
        Vector2 local = view / zoom;
        root.Scale = Vector2.One * zoom;
        root.OffsetRight = local.X - view.X;
        root.OffsetBottom = local.Y - view.Y;
        return (local, 2);
    }

    /// <summary>子弹窗沿用父菜单的坐标，防止字体、边框和布局尺寸重复放大。</summary>
    /// <param name="control">已进入场景树的子控件。</param>
    /// <returns>当前坐标系内的视口尺寸与素材倍率。</returns>
    public static (Vector2 View, int Scale) LocalLayout(Control control)
    {
        Vector2 view = control.GetViewportRect().Size;
        if (view.X <= 1 || view.Y <= 1) view = new Vector2(1152, 648);
        if (GamePlatform.IsAndroid)
        {
            float zoom = control.GetGlobalTransform().Scale.X;
            if (!Mathf.IsEqualApprox(zoom, 1f) && zoom > 0f) return (view / zoom, 2);
        }
        return (view, GetEffectiveUiScale(view));
    }

    /// <summary>
    /// 强制全屏模态弹窗在 CanvasLayer 或 Control 节点下都能铺满当前视口，
    /// 并在可见化、进树与窗口大小变更时实时更新，防止弹窗缩在左上角 (0, 0)。
    /// </summary>
    public static void ConfigureFullscreenModal(Control overlay, bool menu = false)
    {
        void Sync()
        {
            if (!GodotObject.IsInstanceValid(overlay) || !overlay.IsInsideTree()) return;
            var viewSize = overlay.GetViewportRect().Size;
            if (viewSize.X <= 0f || viewSize.Y <= 0f) return;

            overlay.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
            if (menu && GamePlatform.IsAndroid)
            {
                MenuLayout(overlay);
                return;
            }

            foreach (Node child in overlay.GetChildren())
            {
                if (child is Control ctrl && ctrl.AnchorRight >= 0.99f && ctrl.AnchorBottom >= 0.99f)
                {
                    ctrl.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
                }
            }
        }

        overlay.TreeEntered += () =>
        {
            Sync();
            var vp = overlay.GetViewport();
            if (vp != null) vp.SizeChanged += Sync;
        };
        overlay.VisibilityChanged += () =>
        {
            if (overlay.Visible)
                Callable.From(Sync).CallDeferred();
        };
        if (overlay.IsInsideTree())
        {
            Sync();
            var vp = overlay.GetViewport();
            if (vp != null) vp.SizeChanged += Sync;
        }
    }

    /// <summary>
    /// 统一为按钮套用指定 Chrome 九宫格风格与悬停/按下反馈。
    /// </summary>
    public static void ApplyButtonChrome(Button button, ChromeType chrome = ChromeType.GreyButton, int scale = 3, int padX = 12, int padY = 6)
    {
        button.AddThemeStyleboxOverride("normal", GetChromeStyle(chrome, scale, Colors.White, padX, padY));
        button.AddThemeStyleboxOverride("hover", GetChromeStyle(chrome, scale, new Color(1.18f, 1.18f, 1.18f, 1f), padX, padY));
        button.AddThemeStyleboxOverride("pressed", GetChromeStyle(chrome, scale, new Color(0.8f, 0.8f, 0.8f, 1f), padX, padY));
        button.AddThemeStyleboxOverride("focus", GetChromeStyle(chrome, scale, new Color(1.1f, 1.08f, 0.95f, 1f), padX, padY));
        button.AddThemeStyleboxOverride("disabled", GetChromeStyle(chrome, scale, new Color(0.6f, 0.6f, 0.6f, 0.65f), padX, padY));
        button.AddThemeColorOverride("font_color", new Color(0.96f, 0.94f, 0.88f));
        button.AddThemeColorOverride("font_outline_color", new Color(0f, 0f, 0f, 0.9f));
        button.AddThemeConstantOverride("outline_size", 2);
    }

    /// <summary>遮罩接收完整的一次点击，松开后再关闭，防止同一次触摸落到下面的打开按钮。</summary>
    /// <param name="backdrop">对话框外的遮罩。</param>
    /// <param name="dismiss">关闭当前弹窗的回调。</param>
    public static void BindBackdropDismiss(Control backdrop, Action dismiss)
    {
        bool armed = false;
        backdrop.MouseFilter = Control.MouseFilterEnum.Stop;
        backdrop.VisibilityChanged += () => armed = false;
        backdrop.GuiInput += ev =>
        {
            if (ev is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse) return;
            backdrop.AcceptEvent();
            bool close = armed && !mouse.Pressed && !mouse.Canceled;
            armed = mouse.Pressed && !mouse.Canceled;
            if (close) dismiss();
        };
    }

    public static bool IsEscapePressed(InputEvent @event) =>
        @event is InputEventKey { Pressed: true, Echo: false } key
        && (key.Keycode == Key.Escape || key.PhysicalKeycode == Key.Escape);
}

internal sealed partial class OptionsModalControl : ColorRect
{
    private readonly bool _allowBackdropDismiss;
    private readonly Action? _onCancelled;

    public OptionsModalControl(bool allowBackdropDismiss, Action? onCancelled)
    {
        _allowBackdropDismiss = allowBackdropDismiss;
        _onCancelled = onCancelled;
        Color = new Color(0f, 0f, 0f, 0.68f);
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (_allowBackdropDismiss && @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
            Dismiss();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        GetViewport()?.SetInputAsHandled();
        Dismiss();
    }

    public void CloseWithoutCancelCallback()
    {
        if (IsQueuedForDeletion()) return;
        Visible = false;
        QueueFree();
    }

    private void Dismiss()
    {
        CloseWithoutCancelCallback();
        _onCancelled?.Invoke();
    }
}
