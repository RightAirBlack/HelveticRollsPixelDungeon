using Godot;
using HelveticRollsPixelDungeon.Audio;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;


public partial class MainMenuController : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private TextureRect _titleBanner = null!;
    private TextureRect _titleGlow = null!;

    private VBoxContainer _buttonsBox = null!;
    private readonly List<HBoxContainer> _buttonRows = [];
    private readonly Dictionary<Button, (UiIcon Icon, HBoxContainer Row, TextureRect Image, Label Caption)> _menuButtons = [];
    private Button _playButton = null!;
    private Button _rankingsButton = null!;
    private Button _journalButton = null!;
    private Button _changesButton = null!;
    private Button _settingsButton = null!;
    private Button _modsButton = null!;
    private Button _aboutButton = null!;
    private Button? _quitButton;
    private HBoxContainer? _portraitRankingsRow;
    private TextureButton? _exitButton;
    private Label _versionLabel = null!;

    private SettingsDialog _settingsDialog = null!;
    private RankingsDialog _rankingsDialog = null!;
    private JournalDialog _journalDialog = null!;
    private ChangesDialog _changesDialog = null!;
    private AboutDialog _aboutDialog = null!;

    private float _glowTimer;
    private int _currentBannerScale = 3;
    private bool _lastLandscape = true;

    public override void _Ready()
    {
        AudioManager.Instance.PlayMenuMusic();
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Resized += LayoutTitleStage;

        BuildBackground();
        BuildBannerStage();
        BuildButtonGrid();
        BuildCornerControls();
        BuildSettingsDialog();
        BuildSubDialogs();

        _app.Settings.Changed += OnSettingsChanged;
        RefreshTexts();
        CallDeferred(nameof(LayoutTitleStage));
    }

    public override void _ExitTree()
    {
        _app.Settings.Changed -= OnSettingsChanged;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!PixelUiFactory.IsEscapePressed(@event)) return;
        if (_rankingsDialog.TryHandleEscape())
        {
            GetViewport().SetInputAsHandled();
        }
        else if (_aboutDialog.Visible)
        {
            _aboutDialog.Close();
            GetViewport().SetInputAsHandled();
        }
        else if (_changesDialog.Visible)
        {
            _changesDialog.Close();
            GetViewport().SetInputAsHandled();
        }
        else if (_journalDialog.Visible)
        {
            _journalDialog.Close();
            GetViewport().SetInputAsHandled();
        }
        else if (_settingsDialog.Visible)
        {
            _settingsDialog.Close();
            GetViewport().SetInputAsHandled();
        }
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        // 标题符文呼吸灯（严格对齐原版 sin 曲线与 1.5*PI 周期归零）。
        _glowTimer += dt;
        if (_glowTimer >= 1.5f * Mathf.Pi) _glowTimer = 0f;
        float glowAlpha = Mathf.Max(0f, Mathf.Sin(_glowTimer));
        _titleGlow.Modulate = new Color(1f, 1f, 1f, glowAlpha);
    }

    private void BuildBackground()
    {
        var archs = new PixelArchsBackground();
        AddChild(archs);
    }

    private void BuildBannerStage()
    {
        _titleBanner = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_titleBanner);

        _titleGlow = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.Keep,
            TextureFilter = TextureFilterEnum.Nearest,
            Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add },
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_titleGlow);
    }

    private void BuildButtonGrid()
    {
        _buttonsBox = new VBoxContainer();
        _buttonsBox.AddThemeConstantOverride("separation", 8);
        AddChild(_buttonsBox);
        _buttonRows.Clear();
        _menuButtons.Clear();

        _playButton = CreateMenuButton(UiIcon.Enter);
        _playButton.Pressed += OnPlayPressed;

        _rankingsButton = CreateMenuButton(UiIcon.Rankings);
        _rankingsButton.Pressed += () => _rankingsDialog.Open();

        _journalButton = CreateMenuButton(UiIcon.Journal);
        _journalButton.Pressed += () => _journalDialog.OpenFromTitle();

        _changesButton = CreateMenuButton(UiIcon.Changes);
        _changesButton.Pressed += () => _changesDialog.Open();

        _settingsButton = CreateMenuButton(UiIcon.Prefs);
        _settingsButton.Pressed += () => _settingsDialog.Open();

        _modsButton = CreateMenuButton(UiIcon.Data);
        _modsButton.Pressed += () => GetTree().ChangeSceneToFile("res://scenes/ModManager.tscn");

        _aboutButton = CreateMenuButton(UiIcon.Info);
        _aboutButton.Pressed += () => _aboutDialog.Open();

        if (GamePlatform.IsDesktop)
        {
            AddButtonRow(_playButton);
            AddButtonRow(_rankingsButton, _journalButton);
            AddButtonRow(_changesButton, _settingsButton);
            AddButtonRow(_modsButton, _aboutButton);
        }
        else
        {
            _quitButton = CreateMenuButton(UiIcon.Exit);
            _quitButton.Pressed += () => GetTree().Quit();

            AddButtonRow(_playButton, _rankingsButton);
            AddButtonRow();
            _portraitRankingsRow = _buttonRows[^1];
            AddButtonRow(_journalButton, _changesButton);
            AddButtonRow(_settingsButton, _modsButton);
            AddButtonRow(_aboutButton, _quitButton);
        }
    }

    private void AddButtonRow(params Button[] buttons)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 8);
        foreach (var btn in buttons)
        {
            btn.SizeFlagsHorizontal = SizeFlags.ExpandFill;
            row.AddChild(btn);
        }
        _buttonsBox.AddChild(row);
        _buttonRows.Add(row);
    }

    private void BuildCornerControls()
    {
        if (GamePlatform.IsDesktop)
        {
            _exitButton = PixelUiFactory.CreateExitButton(2, () => GetTree().Quit());
            _exitButton.SetAnchorsPreset(LayoutPreset.TopRight);
            _exitButton.GrowHorizontal = GrowDirection.Begin;
            _exitButton.OffsetLeft = -_exitButton.CustomMinimumSize.X;
            _exitButton.OffsetRight = 0f;
            _exitButton.OffsetTop = 0f;
            _exitButton.OffsetBottom = _exitButton.CustomMinimumSize.Y;
            AddChild(_exitButton);
        }

        _versionLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            Modulate = new Color(0.85f, 0.85f, 0.85f, 0.55f)
        };
        _versionLabel.SetAnchorsPreset(LayoutPreset.BottomRight);
        _versionLabel.GrowHorizontal = GrowDirection.Begin;
        _versionLabel.GrowVertical = GrowDirection.Begin;
        _versionLabel.OffsetRight = -14;
        _versionLabel.OffsetBottom = -10;
        _versionLabel.AddThemeFontSizeOverride("font_size", 14);
        _versionLabel.Text = _app.AppVersion;
        AddChild(_versionLabel);
    }

    private Button CreateMenuButton(UiIcon icon)
    {
        var btn = new Button();
        var row = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        btn.AddChild(row);
        row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        var image = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        var caption = new Label
        {
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        row.AddChild(image);
        row.AddChild(caption);
        btn.MouseEntered += () => caption.AddThemeColorOverride("font_color", btn.GetThemeColor("font_hover_color"));
        btn.MouseExited += () => caption.RemoveThemeColorOverride("font_color");
        _menuButtons.Add(btn, (icon, row, image, caption));
        return btn;
    }

    /// <summary>图标和标题作为一组居中，较长的译文只在超出按钮内宽时缩小。</summary>
    /// <param name="button">标题页按钮。</param>
    /// <param name="size">当前行分配给按钮的尺寸。</param>
    /// <param name="iconScale">图标的整数像素倍率。</param>
    /// <param name="fontSize">目标字号。</param>
    private void LayoutMenuButton(Button button, Vector2 size, int iconScale, int fontSize)
    {
        var (icon, row, image, caption) = _menuButtons[button];
        PixelUiFactory.ApplyButtonChrome(button, ChromeType.GreyButtonTr,
            GamePlatform.IsAndroid ? iconScale : 3, padX: 14, padY: 10);
        button.CustomMinimumSize = size;
        image.Texture = PixelUiFactory.GetIcon(icon, iconScale);
        int gap = 2 * iconScale;
        row.AddThemeConstantOverride("separation", gap);
        float textWidth = size.X - (image.Texture?.GetWidth() ?? 0) - gap - 4 * iconScale;
        var font = caption.GetThemeFont("font");
        while (fontSize > 12 && font.GetStringSize(caption.Text, HorizontalAlignment.Left, -1, fontSize).X > textWidth)
            fontSize--;
        caption.AddThemeFontSizeOverride("font_size", fontSize);
        caption.AddThemeConstantOverride("outline_size", Math.Max(2, iconScale - 1));
    }

    private void LayoutTitleStage()
    {
        var viewSize = Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) return;

        bool landscape = PixelUiFactory.IsLandscape(viewSize);
        int rawW = landscape ? 240 : 139;
        int rawH = landscape ? 57 : 100;
        int scaleW = (int)MathF.Floor(viewSize.X * 0.80f / rawW);
        int scaleH = (int)MathF.Floor(viewSize.Y * 0.40f / rawH);
        int scale = Math.Clamp(Math.Min(scaleW, scaleH), 1, GamePlatform.IsAndroid && landscape ? 5 : 4);

        if (_titleBanner.Texture == null || landscape != _lastLandscape || scale != _currentBannerScale)
        {
            _lastLandscape = landscape;
            _currentBannerScale = scale;
            _titleBanner.Texture = PixelUiFactory.GetBanner(landscape ? BannerType.TitleLand : BannerType.TitlePort, scale);
            _titleGlow.Texture = PixelUiFactory.GetBanner(landscape ? BannerType.TitleGlowLand : BannerType.TitleGlowPort, scale);
        }

        Vector2 bannerSize = _titleBanner.Texture?.GetSize() ?? new Vector2(rawW * scale, rawH * scale);
        float topRegion = MathF.Min(viewSize.Y * 0.48f, MathF.Max(bannerSize.Y + 16f, viewSize.Y * (landscape ? 0.36f : 0.42f)));

        Vector2 bannerPos = new((viewSize.X - bannerSize.X) * 0.5f, MathF.Max(6f, (topRegion - bannerSize.Y) * 0.5f));
        _titleBanner.Position = bannerPos;
        _titleBanner.Size = bannerSize;
        _titleGlow.Position = bannerPos;
        _titleGlow.Size = bannerSize;

        int uiScale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        if (GamePlatform.IsAndroid)
        {
            LayoutMobileButtons(viewSize, landscape, topRegion, uiScale);
            return;
        }
        int rowCount = Math.Max(1, _buttonRows.Count);
        float availH = MathF.Max(120f, viewSize.Y - topRegion - 28f);
        int vGap = availH < 180f ? 6 : 8;
        float btnH = Math.Clamp(
            MathF.Floor((availH - vGap * (rowCount - 1)) / rowCount),
            30f,
            MathF.Max(42f, 20f * uiScale));

        float areaW = MathF.Min(
            viewSize.X - 32f,
            landscape ? MathF.Max(420f, 224f * uiScale) : MathF.Max(260f, 134f * uiScale));

        int fontSize = Math.Clamp((int)MathF.Round(btnH * 0.42f), 14, 21);
        int menuIconScale = Math.Clamp((int)MathF.Floor((btnH - 12f) / 16f), 2, 3);
        LayoutButtonRows(areaW, btnH, vGap, 8, menuIconScale, fontSize);

        float totalH = rowCount * btnH + (rowCount - 1) * vGap;
        float gridY = topRegion + MathF.Max(4f, (availH - totalH) * 0.42f);
        _buttonsBox.Position = new Vector2((viewSize.X - areaW) * 0.5f, gridY);
        _buttonsBox.Size = new Vector2(areaW, totalH);
    }

    private void LayoutButtonRows(float width, float height, int rowGap, int columnGap, int iconScale, int fontSize)
    {
        _buttonsBox.AddThemeConstantOverride("separation", rowGap);
        foreach (var row in _buttonRows)
        {
            row.AddThemeConstantOverride("separation", columnGap);
            int cols = row.GetChildCount();
            if (cols == 0) continue;
            float cellW = MathF.Floor((width - columnGap * (cols - 1)) / cols);
            foreach (Node child in row.GetChildren())
            {
                if (child is Button b)
                    LayoutMenuButton(b, new Vector2(cellW, height), iconScale, fontSize);
            }
        }
    }


    /// <summary>沿用原版竖屏双主按钮、横屏双列布局，额外保留模组和退出入口。</summary>
    /// <param name="view">可用视口。</param>
    /// <param name="landscape">是否横屏。</param>
    /// <param name="top">标题区域下沿。</param>
    /// <param name="scale">玩家选择的界面倍率。</param>
    private void LayoutMobileButtons(Vector2 view, bool landscape, float top, int scale)
    {
        if (_portraitRankingsRow == null) return;
        var target = landscape ? _buttonRows[0] : _portraitRankingsRow;
        if (_rankingsButton.GetParent() != target)
            _rankingsButton.Reparent(target, false);
        _portraitRankingsRow.Visible = !landscape;

        int rows = landscape ? 4 : 5;
        _versionLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5, 16, 24));
        // 参考图以 20 像素为一行，列距 2、行距 4。先预留版本号和顶部间隔，再按短边约束缩放。
        float available = view.Y - top - MathF.Max(48, _versionLabel.GetCombinedMinimumSize().Y + 20);
        float designWidth = landscape ? 234 : 133;
        float unit = MathF.Min(view.X / (designWidth + 2), available / (rows * 24));
        int height = Math.Max(1, (int)MathF.Floor(20 * unit));
        int rowGap = (int)MathF.Round(4 * unit);
        int columnGap = (int)MathF.Round(2 * unit);
        float width = MathF.Floor(landscape ? designWidth * unit : view.X - 2 * unit);
        int iconScale = Math.Max(1, (int)MathF.Round(unit));
        int fontSize = (int)MathF.Round(9 * unit);
        LayoutButtonRows(width, height, rowGap, columnGap, iconScale, fontSize);

        float total = rows * height + (rows - 1) * rowGap;
        _buttonsBox.Size = new Vector2(width, total);
        _buttonsBox.Position = new Vector2((view.X - width) * 0.5f, top + (available - total) * 0.5f).Round();
    }

    private void BuildSettingsDialog()
    {
        _settingsDialog = new SettingsDialog();
        _settingsDialog.DataReloaded += RefreshTexts;
        AddChild(_settingsDialog);
    }

    private void BuildSubDialogs()
    {
        _rankingsDialog = new RankingsDialog();
        AddChild(_rankingsDialog);

        _journalDialog = new JournalDialog();
        AddChild(_journalDialog);

        _changesDialog = new ChangesDialog();
        AddChild(_changesDialog);

        _aboutDialog = new AboutDialog();
        AddChild(_aboutDialog);
    }

    private void OnSettingsChanged()
    {
        RefreshTexts();
        LayoutTitleStage();
    }


    private void OnPlayPressed()
    {
        GetTree().ChangeSceneToFile("res://scenes/StartScene.tscn");
    }

    private void RefreshTexts()
    {
        bool hasAnySave = _app.Saves.ListSlots().Any(s => s.Exists && !s.IsCorrupted);
        _versionLabel.Text = _app.AppVersion;
        SetCaption(_playButton, hasAnySave ? "ui.menu.continue" : "ui.menu.start");
        SetCaption(_rankingsButton, "ui.menu.rankings");
        SetCaption(_journalButton, "ui.menu.journal");
        SetCaption(_changesButton, "ui.title.changes");
        SetCaption(_settingsButton, "ui.title.settings");
        SetCaption(_modsButton, "ui.title.mods");
        SetCaption(_aboutButton, "ui.menu.about");
        if (_quitButton != null)
            SetCaption(_quitButton, "ui.menu.quit");
        if (_rankingsDialog.Visible) _rankingsDialog.Refresh();
        if (_journalDialog.Visible) _journalDialog.Refresh();

        void SetCaption(Button button, string key)
        {
            string text = _app.Text(key);
            _menuButtons[button].Caption.Text = text;
            button.AccessibilityName = text;
        }
    }
}
