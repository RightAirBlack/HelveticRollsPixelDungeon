using Godot;
using HelveticRollsPixelDungeon.Audio;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 对标原版 HeroSelectScene 的独立英雄选择场景：
/// - 横屏左侧控制区 + 右侧渐变立绘；竖屏全屏立绘 + 贴底英雄条 + 开始/选项/详情按钮
/// - 右上角无底框 Icons.EXIT 返回存档选择
/// - 齿轮选项按钮支持输入自定义种子（XXX-XXX-XXX 或任意文本哈希）
/// </summary>
public partial class HeroSelectController : Control
{
    private readonly GameApp _app = GameApp.Instance;
    private readonly List<HeroDef> _heroes = [];
    private int _selectedIndex;
    private bool _developerMode;
    private long? _customSeed;
    private string _customSeedRawText = "";

    private PixelArchsBackground _archs = null!;
    private TextureRect _splashRect = null!;
    private Control _leftFade = null!;
    private bool _viewingArt;
    private Control _stageRoot = null!;
    private Control? _optionsOverlay;
    private Control? _infoOverlay;

    public override void _Ready()
    {
        AudioManager.Instance.PlayMenuMusic();
        Theme = ThemeFactory.GetMenuTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);

        foreach (var hero in _app.Data.Database.Heroes.OrderBy(h => h.Id, StringComparer.Ordinal))
            _heroes.Add(hero);

        _archs = new PixelArchsBackground();
        AddChild(_archs);

        _splashRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
            TextureFilter = TextureFilterEnum.Linear,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _splashRect.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_splashRect);

        _leftFade = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _leftFade.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_leftFade);

        _stageRoot = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _stageRoot.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_stageRoot);

        if (!GamePlatform.IsAndroid) Resized += RebuildLayout;
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += RebuildLayout;

        CallDeferred(nameof(RebuildLayout));
    }

    /// <summary>立绘模式下先消费点按，避免恢复界面后同一次点按触发启动按钮。</summary>
    public override void _Input(InputEvent @event)
    {
        if (!_viewingArt || @event is not InputEventMouseButton { ButtonIndex: MouseButton.Left } click) return;
        GetViewport().SetInputAsHandled();
        if (!click.Pressed) SetArtView(false);
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!PixelUiFactory.IsEscapePressed(@event) && !_app.Settings.KeyBindings.IsActionPressed(@event, "open_menu"))
            return;

        GetViewport()?.SetInputAsHandled();
        if (_viewingArt) { SetArtView(false); return; }
        if (IsInstanceValid(_optionsOverlay))
        {
            CloseOverlay(ref _optionsOverlay);
            return;
        }
        if (IsInstanceValid(_infoOverlay))
        {
            CloseOverlay(ref _infoOverlay);
            return;
        }
        GetTree().ChangeSceneToFile("res://scenes/StartScene.tscn");
    }

    private void RebuildLayout()
    {
        if (!IsInsideTree()) return;
        var (viewSize, scale) = PixelUiFactory.MenuLayout(this);
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        foreach (Node c in _stageRoot.GetChildren()) c.QueueFree();
        foreach (Node c in _leftFade.GetChildren()) c.QueueFree();
        SetArtView(false);

        var exit = PixelUiFactory.CreateExitButton(scale,
            () => GetTree().ChangeSceneToFile("res://scenes/StartScene.tscn"));
        _stageRoot.AddChild(exit);
        exit.Size = exit.CustomMinimumSize;
        exit.SetAnchorsAndOffsetsPreset(LayoutPreset.TopRight, LayoutPresetMode.KeepSize);
        exit.Position = new Vector2(viewSize.X - exit.CustomMinimumSize.X, 0);
        if (_heroes.Count == 0) return;

        var hero = _heroes[_selectedIndex];
        float left = MathF.Max(116 * scale, viewSize.X / 3f);
        UpdateSplashArt(hero, viewSize, landscape ? left : 0);
        var controls = new VBoxContainer();
        _stageRoot.AddChild(controls);
        controls.AddThemeConstantOverride("separation", landscape ? 4 * scale : 0);
        if (landscape)
        {
            float height = MathF.Min(viewSize.Y - 18 * scale, 240 * scale);
            controls.Position = new Vector2(0, (viewSize.Y - height) / 2).Round();
            controls.Size = new Vector2(left, height);
            var title = new Label { Text = _app.Text("ui.hero_select.title"), HorizontalAlignment = HorizontalAlignment.Center };
            title.AddThemeFontSizeOverride("font_size", 11 * scale);
            title.AddThemeColorOverride("font_color", new Color(1, 0.88f, 0.45f));
            controls.AddChild(title);
            AddHeroStrip(controls, scale, chromeScale, true, left);

            var nameRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            controls.AddChild(nameRow);
            var name = new Label { Text = _app.Text(hero.NameKey), VerticalAlignment = VerticalAlignment.Center };
            name.AddThemeFontSizeOverride("font_size", 9 * scale);
            name.AddThemeColorOverride("font_color", new Color(1, 0.88f, 0.45f));
            nameRow.AddChild(name);
            nameRow.AddChild(CreateIconButton(UiIcon.Info, scale, () => OpenHeroInfoModal(hero)));

            var description = new PixelRichText
            {
                BaseFontSize = 7 * scale,
                SizeFlagsHorizontal = SizeFlags.ShrinkCenter,
                CustomMinimumSize = new Vector2(84 * scale, 0),
                SizeFlagsVertical = SizeFlags.ExpandFill,
                FitContent = false,
                ScrollActive = true
            };
            description.SetRichText($"[center]${hero.DescriptionKey}[/center]");
            controls.AddChild(description);
            controls.AddChild(CreateAdventureRow(hero, scale, true));
        }
        else
        {
            controls.SetAnchorsAndOffsetsPreset(LayoutPreset.BottomWide);
            controls.GrowVertical = GrowDirection.Begin;
            controls.AddChild(CreateAdventureRow(hero, scale, false));
            AddHeroStrip(controls, scale, chromeScale, false, viewSize.X);
        }
    }

    /// <summary>以屏幕高度等比显示立绘，横屏右移给左侧说明留出空间。</summary>
    private void UpdateSplashArt(HeroDef hero, Vector2 view, float left)
    {
        string localName = hero.Id.Contains(':') ? hero.Id[(hero.Id.IndexOf(':') + 1)..] : hero.Id;
        var texture = _app.Textures.LoadTexture($"res://assets/splashes/{localName}.jpg");
        _splashRect.Texture = texture;
        _archs.Visible = true;
        if (texture == null) return;
        float width = view.Y * texture.GetWidth() / texture.GetHeight();
        _splashRect.SetAnchorsPreset(LayoutPreset.TopLeft);
        _splashRect.Size = new Vector2(width, view.Y);
        _splashRect.Position = new Vector2((view.X - width) / 2 + left / 6, 0).Round();
        if (left <= 0) return;
        var shade = new TextureRect
        {
            Texture = new GradientTexture1D
            {
                Gradient = new Gradient
                {
                    Colors = [Colors.Black, new Color(0, 0, 0, 0.7f), new Color(0, 0, 0, 0)],
                    Offsets = [0, 0.6f, 1]
                }
            },
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            Size = new Vector2(left * 1.5f, view.Y),
            MouseFilter = MouseFilterEnum.Ignore
        };
        _leftFade.AddChild(shade);
    }

    /// <summary>原版职业头像取精灵表第七行，缺少专用帧的模组使用待机帧。</summary>
    private void AddHeroStrip(VBoxContainer parent, int scale, int chrome, bool landscape, float width)
    {
        int columns = landscape ? (_heroes.Count + 1) / 2 : _heroes.Count;
        columns = Math.Clamp(columns, 1, Math.Max(1, (int)(width / (20 * scale))));
        for (int first = 0; first < _heroes.Count; first += columns)
        {
            var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            row.AddThemeConstantOverride("separation", landscape ? scale : 0);
            parent.AddChild(row);
            for (int i = first; i < Math.Min(first + columns, _heroes.Count); i++)
            {
                int index = i;
                var hero = _heroes[i];
                string path = PixelUiFactory.ResolveHeroSpritePath(hero.Id);
                var icon = PixelUiFactory.GetSourceImage(path) is { } sheet && sheet.GetHeight() >= 105
                    ? PixelUiFactory.GetScaledTexture(path, new Rect2I(0, 90, 12, 15), scale)
                    : GetHeroIdleTex(hero, scale);
                var button = new Button
                {
                    Icon = icon,
                    IconAlignment = HorizontalAlignment.Center,
                    TooltipText = _app.Text(hero.NameKey),
                    CustomMinimumSize = new Vector2(MathF.Min(35 * scale, width / columns - scale), 24 * scale),
                    Modulate = index == _selectedIndex ? Colors.White : new Color(0.6f, 0.6f, 0.6f),
                    FocusMode = FocusModeEnum.None
                };
                PixelUiFactory.ApplyButtonChrome(button, ChromeType.GreyButtonTr, chrome, 0, 0);
                button.Pressed += () =>
                {
                    if (_selectedIndex == index) OpenHeroInfoModal(hero);
                    else SelectHero(index);
                };
                row.AddChild(button);
            }
        }
    }

    private void SetArtView(bool enabled)
    {
        _viewingArt = enabled;
        _stageRoot.Visible = _leftFade.Visible = !enabled;
    }

    /// <summary>竖屏以职业名启动冒险，横屏将详情移到职业名旁，操作行提供隐藏界面和游戏选项。</summary>
    private HBoxContainer CreateAdventureRow(HeroDef hero, int scale, bool landscape)
    {
        var row = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        row.AddThemeConstantOverride("separation", 0);
        var options = CreateIconButton(UiIcon.Prefs, scale, OpenGameOptions);
        options.TooltipText = _app.Text("ui.hero_select.options");
        if (_customSeed.HasValue || _developerMode) options.Modulate = new Color(1f, 0.94f, 0.45f);
        if (landscape) row.AddChild(CreateIconButton(UiIcon.Arrow, scale, () => SetArtView(true)));
        else row.AddChild(options);

        string text = _app.Text(landscape ? "ui.hero_select.start" : hero.NameKey);
        if (_developerMode) text += " · " + _app.Text("dev.badge");
        var (start, label) = PixelUiFactory.CreateStyledButton(text, PixelUiFactory.GetIcon(UiIcon.Enter, scale),
            ChromeType.GreyButtonTr, scale, StartSelectedHero, new Color(1, 0.88f, 0.45f), 21 * scale);
        start.TooltipText = _app.Text("ui.hero_select.start");
        start.CustomMinimumSize = new Vector2(label.GetCombinedMinimumSize().X + 26 * scale, 21 * scale);
        start.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        row.AddChild(start);
        row.AddChild(landscape ? options : CreateIconButton(UiIcon.Info, scale, () => OpenHeroInfoModal(hero)));
        return row;
    }

    private static TextureButton CreateIconButton(UiIcon icon, int scale, Action onPressed)
    {
        var button = new TextureButton
        {
            TextureNormal = PixelUiFactory.GetIcon(icon, scale),
            CustomMinimumSize = Vector2.One * (21 * scale),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            FocusMode = FocusModeEnum.None
        };
        button.Pressed += onPressed;
        return button;
    }

    private void SelectHero(int index)
    {
        if (_heroes.Count == 0) return;
        _selectedIndex = Math.Clamp(index, 0, _heroes.Count - 1);
        RebuildLayout();
    }

    private Texture2D? GetHeroIdleTex(HeroDef hero, int scale)
    {
        string path = PixelUiFactory.ResolveHeroSpritePath(hero.Id);
        return PixelUiFactory.GetHeroAvatar(path, armorTier: 0, scale: Math.Clamp(scale, 2, 3), fullSprite: true);
    }

    private string FormatHeroStats(HeroDef hero)
    {
        int hp = hero.BaseStats.TryGetValue(BaseStatIds.MaxHp, out double hpVal) ? (int)hpVal : 20;
        int str = hero.BaseStats.TryGetValue(BaseStatIds.Strength, out double strVal) ? (int)strVal : 10;
        return _app.Text("ui.hero_select.stats", new Dictionary<string, object?> { ["hp"] = hp, ["str"] = str });
    }

    private string FormatHeroGear(HeroDef hero)
    {
        var gearNames = hero.StartingEquipment
            .Select(id => _app.Data.Database.Items[id])
            .Where(def => !def.IsDeveloper)
            .Select(def => _app.Text(def.NameKey));
        return _app.Text("ui.hero_select.equipment", new Dictionary<string, object?> { ["items"] = string.Join("、", gearNames) });
    }

    private void OpenHeroInfoModal(HeroDef hero)
    {
        if (IsInstanceValid(_infoOverlay)) { CloseOverlay(ref _infoOverlay); return; }
        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f) };
        _infoOverlay = backdrop;
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.BindBackdropDismiss(backdrop, () => CloseOverlay(ref _infoOverlay));

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.AddChild(center);

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);
        var avatar = new TextureRect
        {
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(avatar);
        var titleLbl = new Label
        {
            Text = _app.Text(hero.NameKey),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        header.AddChild(titleLbl);

        var stats = new Label { Text = FormatHeroStats(hero) };
        stats.AddThemeColorOverride("font_color", new Color(0.75f, 0.92f, 1f));
        box.AddChild(stats);

        var description = new PixelRichText();
        description.SetRichText($"${hero.DescriptionKey}");
        box.AddChild(description);
        box.AddChild(new Label
        {
            Text = FormatHeroGear(hero),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
        AdaptiveWindowHelper.Bind(backdrop, panel, description, new()
        {
            BaseLogicalWidth = 145f,
            MaxViewportWidthRatio = 0.92f,
            OnApplyLayout = layout =>
            {
                avatar.Texture = GetHeroIdleTex(hero, layout.ChromeScale);
                titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(layout.Scale * 5 + 4, 16, 22));
            }
        });
        PixelUiFactory.ConfigureFullscreenModal(backdrop);
    }

    private void OpenGameOptions()
    {
        if (IsInstanceValid(_optionsOverlay)) { CloseOverlay(ref _optionsOverlay); return; }
        int scale = PixelUiFactory.LocalLayout(this).Scale;
        int chromeScale = Math.Clamp(scale, 2, 3);
        int btnScale = Math.Max(2, scale - 1);

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.68f) };
        _optionsOverlay = backdrop;
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.BindBackdropDismiss(backdrop, () => CloseOverlay(ref _optionsOverlay));

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.AddChild(center);

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
        center.AddChild(panel);
        void ResizePanel()
        {
            float width = PixelUiFactory.ComputeAdaptiveWindowWidth(backdrop.Size, scale, ChromeType.Window, chromeScale, 145f);
            panel.CustomMinimumSize = new Vector2(width, 0);
        }
        backdrop.Resized += ResizePanel;
        ResizePanel();

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Math.Max(6, 3 * scale));
        panel.AddChild(box);

        var title = new Label
        {
            Text = _app.Text("ui.hero_select.options"),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 24));
        title.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        box.AddChild(title);

        bool developerMode = _developerMode;
        var modes = new HBoxContainer();
        modes.AddThemeConstantOverride("separation", scale);
        box.AddChild(modes);
        modes.AddChild(PixelUiFactory.CreatePixelCheckBox(_app.Text("dev.mode"), developerMode,
            scale, enabled => developerMode = enabled));
        var details = new Label
        {
            Text = _app.Text("dev.mode_description"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Visible = false
        };
        var info = CreateIconButton(UiIcon.Info, scale, () => details.Visible = !details.Visible);
        info.CustomMinimumSize = Vector2.One * (16 * scale);
        modes.AddChild(info);
        box.AddChild(details);
        box.AddChild(new HSeparator());
        box.AddChild(new Label { Text = _app.Text("ui.hero_select.custom_seed") });

        var input = new LineEdit
        {
            Text = _customSeedRawText,
            PlaceholderText = _app.Text("ui.hero_select.seed_placeholder"),
            ClearButtonEnabled = true
        };
        input.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        box.AddChild(input);

        var previewLbl = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        previewLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 12, 16));
        previewLbl.AddThemeColorOverride("font_color", new Color(0.75f, 0.92f, 1f));
        box.AddChild(previewLbl);

        void UpdatePreview(string txt)
        {
            string trimmed = txt.Trim();
            if (string.IsNullOrEmpty(trimmed))
            {
                previewLbl.Text = _app.Text("ui.hero_select.seed_random");
                return;
            }
            long parsed = DungeonSeed.ConvertFromText(trimmed);
            previewLbl.Text = _app.Text("ui.hero_select.seed_preview", new Dictionary<string, object?>
            {
                ["code"] = parsed >= 0 ? DungeonSeed.FormatAnySeed(parsed) : "-"
            });
        }

        UpdatePreview(_customSeedRawText);
        input.TextChanged += UpdatePreview;

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        box.AddChild(actions);

        var clearBtn = new Button
        {
            Text = _app.Text("ui.hero_select.seed_clear"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, Math.Max(30f, 17f * scale)),
            FocusMode = FocusModeEnum.None
        };
        PixelUiFactory.ApplyButtonChrome(clearBtn, ChromeType.GreyButton, btnScale, 6, 3);
        clearBtn.Pressed += () =>
        {
            _developerMode = developerMode;
            _customSeed = null;
            _customSeedRawText = "";
            CloseOverlay(ref _optionsOverlay);
            RebuildLayout();
        };
        actions.AddChild(clearBtn);

        var confirmBtn = new Button
        {
            Text = _app.Text("ui.confirm"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, Math.Max(30f, 17f * scale)),
            FocusMode = FocusModeEnum.None
        };
        PixelUiFactory.ApplyButtonChrome(confirmBtn, ChromeType.RedButton, btnScale, 6, 3);
        confirmBtn.Pressed += () =>
        {
            _developerMode = developerMode;
            string raw = input.Text.Trim();
            _customSeedRawText = raw;
            if (string.IsNullOrEmpty(raw))
            {
                _customSeed = null;
            }
            else
            {
                long resolved = DungeonSeed.ConvertFromText(raw);
                _customSeed = resolved >= 0 ? resolved : null;
            }
            CloseOverlay(ref _optionsOverlay);
            RebuildLayout();
        };
        actions.AddChild(confirmBtn);

        PixelUiFactory.ConfigureFullscreenModal(backdrop);
        if (GamePlatform.IsDesktop) input.CallDeferred(Control.MethodName.GrabFocus);
    }

    private static void CloseOverlay(ref Control? overlay)
    {
        if (!IsInstanceValid(overlay))
        {
            overlay = null;
            return;
        }
        overlay.Visible = false;
        overlay.QueueFree();
        overlay = null;
    }

    private void StartSelectedHero()
    {
        if (_heroes.Count == 0) return;
        var hero = _heroes[Math.Clamp(_selectedIndex, 0, _heroes.Count - 1)];
        int slot = Math.Clamp(_app.PendingNewGameSlot, 1, 4);
        _app.StartNewGame(slot, seed: _customSeed, heroId: hero.Id, isDeveloperMode: _developerMode);
        GetTree().ChangeSceneToFile("res://scenes/DungeonScene.tscn");
    }
}
