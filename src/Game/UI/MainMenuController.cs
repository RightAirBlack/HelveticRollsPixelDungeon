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
    private readonly List<(Button Button, UiIcon Icon)> _menuButtons = [];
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

    private Control _modsOverlay = null!;
    private PanelContainer _modsPanel = null!;
    private Label _modsTitleLabel = null!;
    private Label _modsPathLabel = null!;
    private PixelRichText _modsBodyLabel = null!;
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
        BuildModsOverlay();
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
        else if (_modsOverlay.Visible)
        {
            _modsOverlay.Visible = false;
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
        _modsButton.Pressed += OpenModsDialog;

        _aboutButton = CreateMenuButton(UiIcon.Info);
        _aboutButton.Pressed += () => _aboutDialog.Open();

        if (GamePlatform.IsDesktop)
        {
            // Desktop uses top-right ExitButton; arrange 7 buttons as 1 full row + 3 dual rows.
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
        var btn = new Button
        {
            CustomMinimumSize = new Vector2(220f, 52f),
            Icon = PixelUiFactory.GetIcon(icon, scale: 2),
            IconAlignment = HorizontalAlignment.Left
        };
        btn.AddThemeFontSizeOverride("font_size", 20);
        PixelUiFactory.ApplyButtonChrome(btn, ChromeType.GreyButtonTr, scale: 3, padX: 14, padY: 10);
        _menuButtons.Add((btn, icon));
        return btn;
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
        foreach (var (btn, icon) in _menuButtons)
            btn.Icon = PixelUiFactory.GetIcon(icon, menuIconScale);

        _buttonsBox.AddThemeConstantOverride("separation", vGap);
        foreach (var row in _buttonRows)
        {
            row.AddThemeConstantOverride("separation", 8);
            int cols = row.GetChildCount();
            float cellW = MathF.Floor((areaW - 8f * Math.Max(0, cols - 1)) / Math.Max(1, cols));
            foreach (Node child in row.GetChildren())
            {
                if (child is Button b)
                {
                    b.CustomMinimumSize = new Vector2(cellW, btnH);
                    b.AddThemeFontSizeOverride("font_size", fontSize);
                }
            }
        }

        float totalH = rowCount * btnH + (rowCount - 1) * vGap;
        float gridY = topRegion + MathF.Max(4f, (availH - totalH) * 0.42f);
        _buttonsBox.Position = new Vector2((viewSize.X - areaW) * 0.5f, gridY);
        _buttonsBox.Size = new Vector2(areaW, totalH);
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
        float width = MathF.Min(view.X - 32, landscape ? MathF.Max(760, 240 * scale) : view.X * 0.92f);
        float available = view.Y - top - 48;
        int gap = (int)Math.Clamp(available / (rows * 9), 6, 18);
        float height = MathF.Floor(MathF.Min((available - gap * (rows - 1)) / rows,
            MathF.Max(64, scale * (landscape ? 24 : 28))));
        int iconScale = Math.Clamp((int)((height - 16) / 16), 2, 5);
        int fontSize = Math.Clamp((int)(height * 0.36f), 22, 42);
        _versionLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5, 16, 24));
        _buttonsBox.AddThemeConstantOverride("separation", gap);
        foreach (var (button, icon) in _menuButtons)
        {
            var row = (HBoxContainer)button.GetParent();
            row.AddThemeConstantOverride("separation", gap);
            float cell = row.GetChildCount() == 1 ? width : MathF.Floor((width - gap) / 2);
            button.Icon = PixelUiFactory.GetIcon(icon, iconScale);
            button.CustomMinimumSize = new Vector2(cell, height);
            float textWidth = cell - (button.Icon?.GetWidth() ?? 0) - 40;
            var font = button.GetThemeFont("font");
            int fit = fontSize;
            while (fit > 16 && font.GetStringSize(button.Text, HorizontalAlignment.Left, -1, fit).X > textWidth) fit--;
            button.AddThemeFontSizeOverride("font_size", fit);
        }

        float total = rows * height + (rows - 1) * gap;
        _buttonsBox.Size = new Vector2(width, total);
        _buttonsBox.Position = new Vector2((view.X - width) * 0.5f, top + (available - total) * 0.5f).Round();
    }

    private void BuildModsOverlay()
    {
        _modsOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f), Visible = false };
        AddChild(_modsOverlay);
        _modsOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _modsOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                _modsOverlay.Visible = false;
        };
        PixelUiFactory.ConfigureFullscreenModal(_modsOverlay, menu: true);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _modsOverlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _modsPanel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(_modsPanel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        _modsPanel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        var icon = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Data, 2),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(icon);

        _modsTitleLabel = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _modsTitleLabel.AddThemeFontSizeOverride("font_size", 22);
        _modsTitleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        header.AddChild(_modsTitleLabel);

        _modsPathLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _modsPathLabel.AddThemeFontSizeOverride("font_size", 14);
        box.AddChild(_modsPathLabel);

        _modsBodyLabel = new PixelRichText { FitContent = false, ScrollActive = true, SizeFlagsVertical = SizeFlags.ExpandFill };
        box.AddChild(_modsBodyLabel);
        AdaptiveWindowHelper.Bind(_modsOverlay, _modsPanel, _modsBodyLabel, new()
        {
            BaseLogicalWidth = 200f,
            MaxViewportHeightRatio = 0.82f,
            LimitRichTextHeight = false,
            OnApplyLayout = ApplyModsLayout
        });
    }

    /// <summary>保留列表窗口高度，长路径换行后由列表滚动显示其余条目。</summary>
    private void ApplyModsLayout(AdaptiveWindowLayout layout)
    {
        var margins = PixelUiFactory.GetChromeMargins(ChromeType.Window, layout.ChromeScale);
        float height = MathF.Min(160f * layout.Scale, layout.MaxContentHeight + margins.Top + margins.Bottom);
        _modsPanel.CustomMinimumSize = new Vector2(layout.PanelWidth, height);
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

    private void OpenModsDialog()
    {
        _modsTitleLabel.Text = _app.Text("ui.menu.mods_title");
        _modsPathLabel.Text = _app.Text("ui.menu.mods_path", new Dictionary<string, object?>
        {
            ["path"] = _app.Files.GlobalizedModsPath
        });

        var lines = new List<(string Source, object? Args)>();
        foreach (var mod in _app.Data.LoadedMods)
        {
            string scriptCount = mod.Scripts.Count > 0 ? $" (JS: {mod.Scripts.Count})" : "";
            lines.Add(("• [b]{id}[/b] v{version} — {name}{scriptCount}", new
            {
                id = GameApp.EscapeRichTextLiteral(mod.Id),
                version = GameApp.EscapeRichTextLiteral(mod.Version),
                name = GameApp.EscapeRichTextLiteral(mod.Name),
                scriptCount
            }));
        }
        if (_app.Data.LoadedMods.Count <= 1)
            lines.Add(("\n[color #AAAAAA]$ui.menu.no_external_mods[/color]", null));

        _modsBodyLabel.SetRichTextLines(lines);
        _modsOverlay.Visible = true;
    }

    private void RefreshTexts()
    {
        bool hasAnySave = _app.Saves.ListSlots().Any(s => s.Exists && !s.IsCorrupted);
        _versionLabel.Text = _app.AppVersion;
        _playButton.Text = hasAnySave ? _app.Text("ui.menu.continue") : _app.Text("ui.menu.start");
        _rankingsButton.Text = _app.Text("ui.menu.rankings");
        _journalButton.Text = _app.Text("ui.menu.journal");
        _changesButton.Text = _app.Text("ui.menu.changes");
        _settingsButton.Text = _app.Text("ui.menu.settings");
        _modsButton.Text = _app.Text("ui.menu.mods", new Dictionary<string, object?>
        {
            ["count"] = _app.Data.LoadedMods.Count
        });
        _aboutButton.Text = _app.Text("ui.menu.about");
        if (_quitButton != null)
            _quitButton.Text = _app.Text("ui.menu.quit");
        if (_rankingsDialog.Visible) _rankingsDialog.Refresh();
        if (_journalDialog.Visible) _journalDialog.Refresh();
    }
}
