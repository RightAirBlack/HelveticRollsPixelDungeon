using Godot;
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
    private Control _headerBar = null!;
    private Control _stageRoot = null!;
    private Control? _optionsOverlay;
    private Control? _infoOverlay;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);

        foreach (var hero in _app.Data.Database.Heroes.OrderBy(h => h.Id, StringComparer.Ordinal))
            _heroes.Add(hero);

        _archs = new PixelArchsBackground();
        AddChild(_archs);

        _splashRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCovered,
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

        Resized += RebuildLayout;
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += RebuildLayout;

        CallDeferred(nameof(RebuildLayout));
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!PixelUiFactory.IsEscapePressed(@event) && !_app.Settings.KeyBindings.IsActionPressed(@event, "open_menu"))
            return;

        GetViewport()?.SetInputAsHandled();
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
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        if (IsInstanceValid(_headerBar))
            _headerBar.QueueFree();

        (_headerBar, _, _, _) = PixelUiFactory.CreateFullscreenHeader(
            this,
            UiIcon.Enter,
            _app.Text("ui.hero_select.title"),
            scale,
            () => GetTree().ChangeSceneToFile("res://scenes/StartScene.tscn"));

        foreach (Node c in _stageRoot.GetChildren()) c.QueueFree();
        foreach (Node c in _leftFade.GetChildren()) c.QueueFree();

        HeroDef? hero = _heroes.Count > 0 ? _heroes[Math.Clamp(_selectedIndex, 0, _heroes.Count - 1)] : null;
        UpdateSplashArt(hero, viewSize, landscape);

        if (landscape)
            BuildLandscapeLayout(viewSize, scale, chromeScale, hero);
        else
            BuildPortraitLayout(viewSize, scale, chromeScale, hero);
    }

    private void UpdateSplashArt(HeroDef? hero, Vector2 viewSize, bool landscape)
    {
        if (hero == null)
        {
            _splashRect.Texture = null;
            _archs.Visible = true;
            return;
        }

        string localName = hero.Id.Contains(':') ? hero.Id[(hero.Id.IndexOf(':') + 1)..] : hero.Id;
        string splashPath = $"res://assets/splashes/{localName}.jpg";
        var tex = _app.Textures.LoadTexture(splashPath);
        _splashRect.Texture = tex;
        _archs.Visible = tex == null || landscape;

        if (landscape)
        {
            float leftArea = MathF.Max(120f * PixelUiFactory.GetEffectiveUiScale(viewSize), viewSize.X * 0.34f);
            _splashRect.Modulate = new Color(1f, 1f, 1f, 0.86f);
            _splashRect.OffsetLeft = leftArea * 0.35f;
            _splashRect.OffsetRight = 0f;

            // 左侧渐变遮罩确保左栏文字清晰可读（对标 fadeLeft）
            var gradTex = new GradientTexture1D
            {
                Gradient = new Gradient
                {
                    Colors = [new Color(0f, 0f, 0f, 0.96f), new Color(0f, 0f, 0f, 0.72f), new Color(0f, 0f, 0f, 0f)],
                    Offsets = [0f, 0.38f, 0.65f]
                }
            };
            var fadeRect = new TextureRect
            {
                Texture = gradTex,
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                MouseFilter = MouseFilterEnum.Ignore
            };
            fadeRect.SetAnchorsPreset(LayoutPreset.FullRect);
            _leftFade.AddChild(fadeRect);
        }
        else
        {
            _splashRect.OffsetLeft = 0f;
            _splashRect.OffsetRight = 0f;
            _splashRect.Modulate = new Color(1f, 1f, 1f, 0.68f);
        }
    }

    private void BuildLandscapeLayout(Vector2 viewSize, int scale, int chromeScale, HeroDef? hero)
    {
        int headerH = Math.Max(36, 20 * scale);
        float leftArea = MathF.Max(130f * scale, viewSize.X * 0.36f);

        var leftCol = new VBoxContainer
        {
            Position = new Vector2(8f * scale, headerH + 6f * scale),
            Size = new Vector2(leftArea - 16f * scale, viewSize.Y - headerH - 14f * scale)
        };
        leftCol.AddThemeConstantOverride("separation", Math.Max(8, 5 * scale));
        _stageRoot.AddChild(leftCol);

        // 英雄选择按钮流式居中排布
        var heroFlow = new HFlowContainer
        {
            Alignment = FlowContainer.AlignmentMode.Center,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        heroFlow.AddThemeConstantOverride("h_separation", Math.Max(4, 2 * scale));
        heroFlow.AddThemeConstantOverride("v_separation", Math.Max(4, 2 * scale));
        leftCol.AddChild(heroFlow);

        for (int i = 0; i < _heroes.Count; i++)
        {
            int idx = i;
            var h = _heroes[i];
            bool selected = idx == _selectedIndex;
            var btn = new Button
            {
                Text = _app.Text(h.NameKey),
                CustomMinimumSize = new Vector2(Math.Max(70f, 38f * scale), Math.Max(36f, 24f * scale)),
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 18));
            PixelUiFactory.ApplyButtonChrome(btn, selected ? ChromeType.RedButton : ChromeType.GreyButtonTr, chromeScale, 8, 4);
            btn.AddThemeColorOverride("font_color", selected ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            btn.Pressed += () => SelectHero(idx);
            heroFlow.AddChild(btn);
        }

        if (hero != null)
        {
            var infoCard = new PanelContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill
            };
            infoCard.AddThemeStyleboxOverride("panel",
                PixelUiFactory.GetChromeStyle(ChromeType.Toast, chromeScale, new Color(1f, 1f, 1f, 0.85f)));
            leftCol.AddChild(infoCard);

            var cardBox = new VBoxContainer();
            cardBox.AddThemeConstantOverride("separation", Math.Max(4, 3 * scale));
            infoCard.AddChild(cardBox);

            var nameRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            nameRow.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
            cardBox.AddChild(nameRow);

            var spritePreview = new TextureRect
            {
                Texture = GetHeroIdleTex(hero, scale),
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore
            };
            nameRow.AddChild(spritePreview);

            var nameLbl = new Label { Text = _app.Text(hero.NameKey) };
            nameLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 6, 17, 26));
            nameLbl.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.48f));
            nameRow.AddChild(nameLbl);

            var infoBtn = new Button
            {
                Icon = PixelUiFactory.GetIcon(UiIcon.Info, Math.Clamp(scale, 2, 3)),
                Flat = true,
                CustomMinimumSize = new Vector2(20f * scale, 20f * scale),
                FocusMode = FocusModeEnum.None
            };
            infoBtn.Pressed += () => OpenHeroInfoModal(hero);
            nameRow.AddChild(infoBtn);

            var statsLbl = new Label
            {
                Text = FormatHeroStats(hero),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            statsLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 5, 12, 16));
            statsLbl.AddThemeColorOverride("font_color", new Color(0.75f, 0.92f, 1f));
            cardBox.AddChild(statsLbl);

            var descScroll = new ScrollContainer
            {
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            cardBox.AddChild(descScroll);

            var descLbl = new PixelRichText
            {
                BaseFontSize = Math.Clamp(scale * 3 + 5, 13, 17),
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            descLbl.SetRichText($"${hero.DescriptionKey}");
            descScroll.AddChild(descLbl);

            var gearLbl = new Label
            {
                Text = FormatHeroGear(hero),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            gearLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 12, 15));
            gearLbl.AddThemeColorOverride("font_color", new Color(0.88f, 0.88f, 0.82f));
            cardBox.AddChild(gearLbl);
        }

        // 底部居中：开始按钮 + 右侧齿轮开局选项按钮
        var actionRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        actionRow.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        leftCol.AddChild(actionRow);

        var (startBtn, _) = PixelUiFactory.CreateStyledButton(
            _app.Text("ui.hero_select.start") + (_developerMode ? " · " + _app.Text("dev.badge") : ""),
            PixelUiFactory.GetIcon(UiIcon.Enter, Math.Clamp(scale, 2, 3)),
            ChromeType.RedButton,
            scale,
            StartSelectedHero,
            minHeight: (int)MathF.Max(38f, 21f * scale));
        startBtn.CustomMinimumSize = new Vector2(MathF.Max(130f, 64f * scale), startBtn.CustomMinimumSize.Y);
        startBtn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
        actionRow.AddChild(startBtn);

        var optBtn = CreateIconChromeButton(UiIcon.Prefs, scale, chromeScale, OpenGameOptions);
        if (_customSeed.HasValue || _developerMode)
            optBtn.Modulate = new Color(1f, 0.94f, 0.45f);
        actionRow.AddChild(optBtn);
    }

    private void BuildPortraitLayout(Vector2 viewSize, int scale, int chromeScale, HeroDef? hero)
    {
        float margin = 6f * scale;
        float heroStripH = MathF.Max(40f, 24f * scale);

        var bottomWrap = new VBoxContainer
        {
            AnchorLeft = 0f,
            AnchorRight = 1f,
            AnchorTop = 1f,
            AnchorBottom = 1f,
            OffsetLeft = margin,
            OffsetRight = -margin,
            OffsetTop = -(heroStripH + 64f * scale),
            OffsetBottom = -margin
        };
        bottomWrap.AddThemeConstantOverride("separation", Math.Max(6, 3 * scale));
        _stageRoot.AddChild(bottomWrap);

        if (hero != null)
        {
            var nameLbl = new Label
            {
                Text = _app.Text(hero.NameKey),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            nameLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 6, 17, 24));
            nameLbl.AddThemeColorOverride("font_color", new Color(1f, 0.9f, 0.48f));
            nameLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
            nameLbl.AddThemeConstantOverride("outline_size", 3);
            bottomWrap.AddChild(nameLbl);

            var actionRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            actionRow.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
            bottomWrap.AddChild(actionRow);

            var optBtn = CreateIconChromeButton(UiIcon.Prefs, scale, chromeScale, OpenGameOptions);
            if (_customSeed.HasValue || _developerMode)
                optBtn.Modulate = new Color(1f, 0.94f, 0.45f);
            actionRow.AddChild(optBtn);

            var (startBtn, _) = PixelUiFactory.CreateStyledButton(
                _app.Text("ui.hero_select.start") + (_developerMode ? " · " + _app.Text("dev.badge") : ""),
                PixelUiFactory.GetIcon(UiIcon.Enter, Math.Clamp(scale, 2, 3)),
                ChromeType.RedButton,
                scale,
                StartSelectedHero,
                minHeight: (int)MathF.Max(36f, 21f * scale));
            startBtn.CustomMinimumSize = new Vector2(MathF.Max(120f, 60f * scale), startBtn.CustomMinimumSize.Y);
            startBtn.SizeFlagsHorizontal = SizeFlags.ShrinkCenter;
            actionRow.AddChild(startBtn);

            var infoBtn = CreateIconChromeButton(UiIcon.Info, scale, chromeScale, () => OpenHeroInfoModal(hero));
            actionRow.AddChild(infoBtn);
        }

        var heroRow = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
        heroRow.AddThemeConstantOverride("separation", Math.Max(3, scale));
        bottomWrap.AddChild(heroRow);

        for (int i = 0; i < _heroes.Count; i++)
        {
            int idx = i;
            var h = _heroes[i];
            bool selected = idx == _selectedIndex;
            var btn = new Button
            {
                Text = _app.Text(h.NameKey),
                CustomMinimumSize = new Vector2(MathF.Max(56f, 26f * scale), heroStripH),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 12, 16));
            PixelUiFactory.ApplyButtonChrome(btn, selected ? ChromeType.RedButton : ChromeType.GreyButtonTr, chromeScale, 6, 3);
            btn.AddThemeColorOverride("font_color", selected ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            btn.Pressed += () => SelectHero(idx);
            heroRow.AddChild(btn);
        }
    }

    private static Button CreateIconChromeButton(UiIcon icon, int scale, int chromeScale, Action onPressed)
    {
        float side = MathF.Max(36f, 21f * scale);
        var btn = new Button
        {
            Text = "",
            CustomMinimumSize = new Vector2(side, side),
            FocusMode = FocusModeEnum.None
        };
        PixelUiFactory.ApplyButtonChrome(btn, ChromeType.GreyButtonTr, chromeScale, 4, 4);
        var iconRect = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(icon, Math.Clamp(scale, 2, 3)),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        iconRect.SetAnchorsPreset(LayoutPreset.FullRect);
        btn.AddChild(iconRect);
        btn.Pressed += onPressed;
        return btn;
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
        CloseOverlay(ref _infoOverlay);
        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f) };
        _infoOverlay = backdrop;
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseOverlay(ref _infoOverlay);
        };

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
        CloseOverlay(ref _optionsOverlay);
        var viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        int btnScale = Math.Max(2, scale - 1);

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.68f) };
        _optionsOverlay = backdrop;
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseOverlay(ref _optionsOverlay);
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.AddChild(center);

        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, 145f);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(panelW, 0f), MouseFilter = MouseFilterEnum.Stop };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
        center.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", Math.Max(6, 3 * scale));
        panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 6);
        box.AddChild(header);
        header.AddChild(new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Seed, chromeScale),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        });
        var titleLbl = new Label
        {
            Text = _app.Text("ui.hero_select.custom_seed"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 22));
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        header.AddChild(titleLbl);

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

        var developer = new Button { ToggleMode = true, ButtonPressed = _developerMode };
        PixelUiFactory.ApplyButtonChrome(developer, ChromeType.GreyButton, btnScale, 6, 3);
        void ShowMode(bool enabled) => developer.Text = _app.Text(enabled ? "dev.mode_on" : "dev.mode_off");
        developer.Toggled += ShowMode;
        ShowMode(_developerMode);
        box.AddChild(developer);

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
            _developerMode = developer.ButtonPressed;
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
            _developerMode = developer.ButtonPressed;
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
        input.CallDeferred(Control.MethodName.GrabFocus);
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
