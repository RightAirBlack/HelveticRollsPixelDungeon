using System.Globalization;
using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Rankings;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 复刻原版 RankingsScene、WndRanking、WndScoreBreakdown 与 WndInfoItem 的全屏排行榜与多层嵌套详情弹窗。
/// </summary>
public partial class RankingsDialog : Control
{
    private static readonly Color[] WinRowColors =
    [
        new(1f, 1f, 0x88 / 255f),
        new(0xB2 / 255f, 0xB2 / 255f, 0x5F / 255f)
    ];

    private static readonly Color[] LoseRowColors =
    [
        new(0xDD / 255f, 0xDD / 255f, 0xDD / 255f),
        new(0x88 / 255f, 0x88 / 255f, 0x88 / 255f)
    ];

    private readonly GameApp _app = GameApp.Instance;

    private Label _titleLabel = null!;
    private TextureRect _titleIcon = null!;
    private TextureButton _exitBtn = null!;
    private Control _listFrame = null!;
    private VBoxContainer _listBox = null!;
    private RichTextLabel _footerLabel = null!;

    // 第一层叠层弹窗：WndRanking（带底部突出 Tab）
    private Control _detailOverlay = null!;
    private VBoxContainer _detailStack = null!;
    private PanelContainer _detailPanel = null!;
    private VBoxContainer _detailBody = null!;
    private HBoxContainer _detailTabRow = null!;
    private Button[] _detailTabButtons = [];

    // 第二层叠层弹窗：独立得分详情 WndScoreBreakdown
    private Control _scoreOverlay = null!;
    private PanelContainer _scorePanel = null!;
    private VBoxContainer _scoreBody = null!;

    // 第三层叠层弹窗：物品 / 徽章详情 WndInfoItem
    private Control _itemInfoOverlay = null!;
    private PanelContainer _itemInfoPanel = null!;
    private ItemSlotControl _itemInfoSlot = null!;
    private TextureRect _itemInfoFallbackIcon = null!;
    private Label _itemInfoTitle = null!;
    private RichTextLabel _itemInfoBody = null!;

    private RankingRecord? _activeRecord;
    private int _detailTab;
    private string? _copiedSeedId;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        // 严格复刻原版 RankingsScene：滚动石拱背景 + 居中条目列表，外层不包裹大灰窗框。
        AddChild(new PixelArchsBackground { DarknessAlpha = 0.42f });

        var root = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        root.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        root.OffsetLeft = 12f;
        root.OffsetRight = -12f;
        root.OffsetTop = 4f;
        root.OffsetBottom = -12f;
        root.AddThemeConstantOverride("separation", 8);
        AddChild(root);

        var topBar = new Control { CustomMinimumSize = new Vector2(0f, 40f) };
        root.AddChild(topBar);

        var centerTitle = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        centerTitle.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        topBar.AddChild(centerTitle);

        var titleHBox = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        titleHBox.AddThemeConstantOverride("separation", 8);
        centerTitle.AddChild(titleHBox);

        _titleIcon = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Rankings, 2),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        titleHBox.AddChild(_titleIcon);

        _titleLabel = new Label();
        _titleLabel.AddThemeFontSizeOverride("font_size", 20);
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        titleHBox.AddChild(_titleLabel);

        _exitBtn = PixelUiFactory.CreateExitButton(2, Close);
        _exitBtn.SetAnchorsPreset(LayoutPreset.TopRight);
        _exitBtn.GrowHorizontal = GrowDirection.Begin;
        _exitBtn.OffsetLeft = -_exitBtn.CustomMinimumSize.X;
        _exitBtn.OffsetRight = 0f;
        _exitBtn.OffsetTop = 0f;
        _exitBtn.OffsetBottom = _exitBtn.CustomMinimumSize.Y;
        topBar.AddChild(_exitBtn);

        var listCenter = new CenterContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            MouseFilter = MouseFilterEnum.Ignore
        };
        root.AddChild(listCenter);

        _listFrame = new PanelContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _listFrame.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
        listCenter.AddChild(_listFrame);

        var scroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _listFrame.AddChild(scroll);

        _listBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _listBox.AddThemeConstantOverride("separation", 3);
        scroll.AddChild(_listBox);

        _footerLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false,
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _footerLabel.AddThemeFontSizeOverride("normal_font_size", 15);
        root.AddChild(_footerLabel);

        BuildDetailOverlay();
        BuildScoreBreakdownOverlay();
        BuildItemInfoOverlay();

        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null)
            vp.SizeChanged += () => { if (Visible) RefreshAllVisible(); };
    }

    public void Open()
    {
        _detailOverlay.Visible = false;
        _scoreOverlay.Visible = false;
        _itemInfoOverlay.Visible = false;
        _activeRecord = null;
        Refresh();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        _itemInfoOverlay.Visible = false;
        _scoreOverlay.Visible = false;
        _detailOverlay.Visible = false;
        _activeRecord = null;
        Visible = false;
        Closed?.Invoke();
    }

    public bool TryHandleEscape()
    {
        if (!Visible) return false;
        if (_itemInfoOverlay.Visible)
        {
            _itemInfoOverlay.Visible = false;
            return true;
        }
        if (_scoreOverlay.Visible)
        {
            _scoreOverlay.Visible = false;
            return true;
        }
        if (_detailOverlay.Visible)
        {
            CloseDetail();
            return true;
        }
        Close();
        return true;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        if (TryHandleEscape())
            GetViewport().SetInputAsHandled();
    }

    private void RefreshAllVisible()
    {
        Refresh();
        if (_detailOverlay.Visible && _activeRecord != null)
            RefreshDetail();
        if (_scoreOverlay.Visible && _activeRecord != null)
            RefreshScoreBreakdown(_activeRecord);
        if (_itemInfoOverlay.Visible)
            LayoutItemInfoPanel();
    }

    public void Refresh()
    {
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int iconScale = Math.Clamp(scale, 2, 3);
        _titleIcon.Texture = PixelUiFactory.GetIcon(UiIcon.Rankings, iconScale);

        var exitTex = PixelUiFactory.GetIcon(UiIcon.Exit, Math.Max(1, scale));
        if (exitTex != null) _exitBtn.TextureNormal = exitTex;
        _exitBtn.CustomMinimumSize = new Vector2(20f * scale, 20f * scale);
        _exitBtn.OffsetLeft = -_exitBtn.CustomMinimumSize.X;
        _exitBtn.OffsetBottom = _exitBtn.CustomMinimumSize.Y;

        float listW = MathF.Min(MathF.Max(300f, 168f * scale), viewSize.X - 24f);
        float listH = MathF.Max(220f, viewSize.Y - 110f);
        _listFrame.CustomMinimumSize = new Vector2(listW, listH);

        _titleLabel.Text = _app.Text("ui.rankings.title");

        foreach (Node child in _listBox.GetChildren())
            child.QueueFree();

        var data = _app.Rankings.Data;
        if (data.Records.Count == 0)
        {
            _footerLabel.Visible = false;
            var emptyLbl = new Label
            {
                Text = _app.Text("ui.rankings.no_games"),
                HorizontalAlignment = HorizontalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                CustomMinimumSize = new Vector2(0f, 180f),
                VerticalAlignment = VerticalAlignment.Center
            };
            emptyLbl.AddThemeFontSizeOverride("font_size", 16);
            emptyLbl.AddThemeColorOverride("font_color", new Color(0.80f, 0.80f, 0.82f));
            _listBox.AddChild(emptyLbl);
            return;
        }

        float compactRowH = Math.Clamp((listH - 12f) / Math.Max(1, data.Records.Count) - 3f, 26f, 44f);
        bool stagger = compactRowH <= 32f;
        for (int i = 0; i < data.Records.Count; i++)
        {
            var rec = data.Records[i];
            bool isLatest = i == data.LastRecordIndex;
            var rowNode = BuildRecordRow(i, isLatest, rec, compactRowH);
            if (stagger)
            {
                var wrap = new MarginContainer();
                int shift = 5 * scale;
                wrap.AddThemeConstantOverride("margin_left", i % 2 == 0 ? 0 : shift);
                wrap.AddThemeConstantOverride("margin_right", i % 2 == 0 ? shift : 0);
                wrap.AddChild(rowNode);
                _listBox.AddChild(wrap);
            }
            else
            {
                _listBox.AddChild(rowNode);
            }
        }

        if (data.TotalNumber > 0)
        {
            _footerLabel.Visible = true;
            _footerLabel.Text = $"[center]{_app.Text("ui.rankings.total", new Dictionary<string, object?> { ["won"] = data.WonNumber, ["total"] = data.TotalNumber })}[/center]";
        }
        else
        {
            _footerLabel.Visible = false;
        }
    }

    private Control BuildRecordRow(int index, bool isLatest, RankingRecord rec, float rowHeight)
    {
        Color rowColor = rec.Win ? WinRowColors[index % 2] : LoseRowColors[index % 2];

        var btn = new Button
        {
            Text = "",
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, rowHeight),
            FocusMode = FocusModeEnum.None
        };
        var normalStyle = new StyleBoxFlat { BgColor = new Color(0f, 0f, 0f, 0f) };
        var hoverStyle = new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.08f) };
        var pressStyle = new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.14f) };
        btn.AddThemeStyleboxOverride("normal", normalStyle);
        btn.AddThemeStyleboxOverride("hover", hoverStyle);
        btn.AddThemeStyleboxOverride("pressed", pressStyle);
        btn.AddThemeStyleboxOverride("focus", hoverStyle);
        btn.Pressed += () => OpenRecordDetail(rec);

        var hbox = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        hbox.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        hbox.OffsetLeft = 4f;
        hbox.OffsetRight = -4f;
        hbox.OffsetTop = 2f;
        hbox.OffsetBottom = -2f;
        hbox.AddThemeConstantOverride("separation", 8);
        btn.AddChild(hbox);

        var shieldBox = new Control
        {
            CustomMinimumSize = new Vector2(40f, 40f),
            MouseFilter = MouseFilterEnum.Ignore,
            SizeFlagsVertical = SizeFlags.ShrinkCenter
        };
        hbox.AddChild(shieldBox);

        if (isLatest)
        {
            var flare = new PixelFlareControl
            {
                Rays = 6,
                Radius = 22f,
                AngularSpeedDeg = 90f,
                FlareColor = rec.Win
                    ? new Color(0x99 / 255f, 0x99 / 255f, 0x66 / 255f)
                    : new Color(0x66 / 255f, 0x66 / 255f, 0x66 / 255f),
                LightMode = true
            };
            flare.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            shieldBox.AddChild(flare);
        }

        int sheetFrame = rec.Win ? PixelUiFactory.AmuletItemFrame : PixelUiFactory.TombItemFrame;
        if (PixelUiFactory.GetItemSheetFrame(sheetFrame, 2) is { } shieldTex)
        {
            var shieldImg = new TextureRect
            {
                Texture = shieldTex,
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore
            };
            shieldImg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            shieldBox.AddChild(shieldImg);
        }

        if (index < RankingsManager.TableSize - 1)
        {
            var rankLbl = new Label
            {
                Text = (index + 1).ToString(CultureInfo.InvariantCulture),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            rankLbl.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            rankLbl.AddThemeFontSizeOverride("font_size", 15);
            rankLbl.AddThemeColorOverride("font_color", rowColor);
            rankLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
            rankLbl.AddThemeConstantOverride("outline_size", 3);
            shieldBox.AddChild(rankLbl);
        }

        var descLbl = new Label
        {
            Text = FormatRecordDesc(rec),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            MouseFilter = MouseFilterEnum.Ignore
        };
        descLbl.AddThemeFontSizeOverride("font_size", 15);
        descLbl.AddThemeColorOverride("font_color", rowColor);
        descLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        descLbl.AddThemeConstantOverride("outline_size", 2);
        hbox.AddChild(descLbl);

        if (!rec.Win && rec.Depth > 0)
            hbox.AddChild(CreateIconOverlayBadge(PixelUiFactory.GetIcon(UiIcon.Stairs, 2), rec.Depth.ToString(CultureInfo.InvariantCulture), rowColor));

        var heroIcon = PixelUiFactory.GetHeroClassIcon(rec.HeroId, 2) ?? PixelUiFactory.GetIcon(UiIcon.Badges, 2);
        if (heroIcon != null)
            hbox.AddChild(CreateIconOverlayBadge(heroIcon, rec.HeroLevel.ToString(CultureInfo.InvariantCulture), rowColor));

        return btn;
    }

    private static Control CreateIconOverlayBadge(Texture2D? iconTex, string valueText, Color textColor)
    {
        var box = new Control
        {
            CustomMinimumSize = new Vector2(34f, 34f),
            SizeFlagsVertical = SizeFlags.ShrinkCenter,
            MouseFilter = MouseFilterEnum.Ignore
        };

        if (iconTex != null)
        {
            var img = new TextureRect
            {
                Texture = iconTex,
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore
            };
            img.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            box.AddChild(img);
        }

        var lbl = new Label
        {
            Text = valueText,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        lbl.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        lbl.AddThemeFontSizeOverride("font_size", 14);
        lbl.AddThemeColorOverride("font_color", textColor);
        lbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        lbl.AddThemeConstantOverride("outline_size", 3);
        box.AddChild(lbl);
        return box;
    }

    private void BuildDetailOverlay()
    {
        _detailOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f), Visible = false };
        AddChild(_detailOverlay);
        _detailOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _detailOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseDetail();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _detailOverlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        // 原版 WndTabbed 布局：Window 在上、Tab 按钮条以负边距紧贴底边凸出在外。
        _detailStack = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _detailStack.AddThemeConstantOverride("separation", -10);
        center.AddChild(_detailStack);

        _detailPanel = new PanelContainer();
        _detailStack.AddChild(_detailPanel);

        _detailBody = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _detailBody.AddThemeConstantOverride("separation", 4);
        _detailPanel.AddChild(_detailBody);

        var tabHost = new Control
        {
            CustomMinimumSize = new Vector2(0f, 44f),
            MouseFilter = MouseFilterEnum.Ignore
        };
        _detailStack.AddChild(tabHost);

        _detailTabRow = new HBoxContainer
        {
            Alignment = BoxContainer.AlignmentMode.Center,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _detailTabRow.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _detailTabRow.AddThemeConstantOverride("separation", 6);
        tabHost.AddChild(_detailTabRow);

        UiIcon[] tabIcons = [UiIcon.Rankings, UiIcon.BackpackLrg, UiIcon.Badges];
        _detailTabButtons = new Button[tabIcons.Length];
        for (int i = 0; i < tabIcons.Length; i++)
        {
            int idx = i;
            var btn = new Button
            {
                Text = "",
                Icon = PixelUiFactory.GetIcon(tabIcons[i], 2),
                IconAlignment = HorizontalAlignment.Center,
                CustomMinimumSize = new Vector2(58f, 42f),
                FocusMode = FocusModeEnum.None
            };
            btn.Pressed += () =>
            {
                _detailTab = idx;
                RefreshDetail();
            };
            _detailTabRow.AddChild(btn);
            _detailTabButtons[i] = btn;
        }
    }

    private void BuildScoreBreakdownOverlay()
    {
        _scoreOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.55f), Visible = false };
        AddChild(_scoreOverlay);
        _scoreOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _scoreOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                _scoreOverlay.Visible = false;
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _scoreOverlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _scorePanel = new PanelContainer();
        center.AddChild(_scorePanel);

        _scoreBody = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _scoreBody.AddThemeConstantOverride("separation", 4);
        _scorePanel.AddChild(_scoreBody);
    }

    private void BuildItemInfoOverlay()
    {
        _itemInfoOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.55f), Visible = false };
        AddChild(_itemInfoOverlay);
        _itemInfoOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _itemInfoOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                _itemInfoOverlay.Visible = false;
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _itemInfoOverlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _itemInfoPanel = new PanelContainer();
        center.AddChild(_itemInfoPanel);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 8);
        _itemInfoPanel.AddChild(root);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        root.AddChild(header);

        _itemInfoSlot = new ItemSlotControl(38f, 2);
        header.AddChild(_itemInfoSlot);

        _itemInfoFallbackIcon = new TextureRect
        {
            CustomMinimumSize = new Vector2(36f, 36f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            Visible = false
        };
        header.AddChild(_itemInfoFallbackIcon);

        _itemInfoTitle = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _itemInfoTitle.AddThemeFontSizeOverride("font_size", 17);
        header.AddChild(_itemInfoTitle);

        _itemInfoBody = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false
        };
        _itemInfoBody.AddThemeFontSizeOverride("normal_font_size", 14);
        root.AddChild(_itemInfoBody);
    }

    private void OpenRecordDetail(RankingRecord rec)
    {
        _activeRecord = rec;
        _detailTab = 0;
        _copiedSeedId = null;
        _scoreOverlay.Visible = false;
        _itemInfoOverlay.Visible = false;
        RefreshDetail();
        _detailOverlay.Visible = true;
    }

    private void CloseDetail()
    {
        _itemInfoOverlay.Visible = false;
        _scoreOverlay.Visible = false;
        _detailOverlay.Visible = false;
        _activeRecord = null;
    }

    private void RefreshDetail()
    {
        if (_activeRecord is not { } rec) return;

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);

        // 对照 WndRanking (115 x 144)：紧凑纵向面板 + 底部突出的纯图标页签
        float panelW = Math.Clamp(viewSize.X * 0.78f, 300f, 380f);
        float panelH = Math.Clamp(viewSize.Y * 0.70f, 360f, 446f);
        _detailPanel.CustomMinimumSize = new Vector2(panelW, panelH);
        _detailPanel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale, Colors.White, 14, 12));

        _detailStack.AddThemeConstantOverride("separation", -(chromeScale * 5));

        UiIcon[] tabIcons = [UiIcon.Rankings, UiIcon.BackpackLrg, UiIcon.Badges];
        int tabIconScale = Math.Clamp(chromeScale, 2, 3);
        float tabW = MathF.Max(52f, MathF.Floor((panelW - 44f) / 3.4f));
        for (int i = 0; i < _detailTabButtons.Length; i++)
        {
            bool selected = i == _detailTab;
            var btn = _detailTabButtons[i];
            btn.Icon = PixelUiFactory.GetIcon(tabIcons[i], tabIconScale);
            btn.CustomMinimumSize = new Vector2(tabW, selected ? 44f : 38f);
            btn.ZIndex = selected ? 1 : 0;
            btn.Modulate = selected ? Colors.White : new Color(0.84f, 0.84f, 0.84f);
            PixelUiFactory.ApplyButtonChrome(
                btn,
                selected ? ChromeType.TabSelected : ChromeType.TabUnselected,
                chromeScale, padX: 4, padY: 4);
        }

        foreach (Node child in _detailBody.GetChildren())
            child.QueueFree();

        string heroName = _app.Data.Database.Heroes.TryGet(rec.HeroId, out var heroDef)
            ? _app.Text(heroDef.NameKey)
            : rec.HeroId;

        switch (_detailTab)
        {
            case 0:
                BuildStatsTab(rec, heroName, chromeScale);
                break;
            case 1:
                BuildItemsTab(rec, chromeScale);
                break;
            case 2:
                BuildBadgesTab(rec, chromeScale);
                break;
        }
    }

    private void BuildStatsTab(RankingRecord rec, string heroName, int chromeScale)
    {
        var heroRow = new HBoxContainer();
        heroRow.AddThemeConstantOverride("separation", 8);
        _detailBody.AddChild(heroRow);

        string sheetPath = PixelUiFactory.ResolveHeroSpritePath(rec.HeroId);
        if (PixelUiFactory.GetHeroAvatar(sheetPath, rec.ArmorTier, 2) is { } avatar)
        {
            heroRow.AddChild(new TextureRect
            {
                Texture = avatar,
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest
            });
        }

        var heroTitleLbl = new Label
        {
            Text = _app.Text("ui.rankings.hero_title", new Dictionary<string, object?>
            {
                ["level"] = rec.HeroLevel,
                ["hero"] = heroName
            }),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        heroTitleLbl.AddThemeFontSizeOverride("font_size", 18);
        heroTitleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        heroTitleLbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        heroTitleLbl.AddThemeConstantOverride("outline_size", 2);
        heroRow.AddChild(heroTitleLbl);

        var dvRow = new HBoxContainer();
        _detailBody.AddChild(dvRow);

        var dateLbl = new Label { Text = rec.Date, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        dateLbl.AddThemeFontSizeOverride("font_size", 13);
        dateLbl.AddThemeColorOverride("font_color", new Color(0.80f, 0.80f, 0.80f));
        dvRow.AddChild(dateLbl);

        var verLbl = new Label { Text = rec.Version, HorizontalAlignment = HorizontalAlignment.Right };
        verLbl.AddThemeFontSizeOverride("font_size", 13);
        verLbl.AddThemeColorOverride("font_color", new Color(0.80f, 0.80f, 0.80f));
        dvRow.AddChild(verLbl);

        _detailBody.AddChild(new Control { CustomMinimumSize = new Vector2(0f, 4f) });

        // 得分行：左侧标签 60%，数值左对齐于 60% 列，最右蓝底 [i] 按钮弹出独立得分详情窗
        var scoreRow = new HBoxContainer();
        scoreRow.AddThemeConstantOverride("separation", 4);
        _detailBody.AddChild(scoreRow);

        var scoreKey = new Label
        {
            Text = _app.Text("ui.rankings.score"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.60f
        };
        scoreKey.AddThemeFontSizeOverride("font_size", 14);
        scoreRow.AddChild(scoreKey);

        var scoreVal = new Label
        {
            Text = rec.Score.ToString("N0", CultureInfo.InvariantCulture),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.25f
        };
        scoreVal.AddThemeFontSizeOverride("font_size", 14);
        scoreRow.AddChild(scoreVal);

        var infoTex = PixelUiFactory.GetIcon(UiIcon.Info, 2);
        var infoBtn = new TextureButton
        {
            TextureNormal = infoTex,
            CustomMinimumSize = infoTex?.GetSize() ?? new Vector2(28f, 28f),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseDefaultCursorShape = CursorShape.PointingHand
        };
        infoBtn.Pressed += () => OpenScoreBreakdown(rec);
        scoreRow.AddChild(infoBtn);

        _detailBody.AddChild(new Control { CustomMinimumSize = new Vector2(0f, 4f) });

        AddStatSlot(_detailBody, _app.Text("ui.rankings.str"), rec.Strength.ToString(CultureInfo.InvariantCulture));
        AddStatSlot(_detailBody, _app.Text("ui.rankings.duration"), rec.DurationTurns.ToString("N0", CultureInfo.InvariantCulture));
        AddStatSlot(_detailBody, _app.Text("ui.rankings.depth"), rec.Depth.ToString(CultureInfo.InvariantCulture));
        AddStatSlot(_detailBody, _app.Text("ui.rankings.seed"), rec.SeedCode);

        _detailBody.AddChild(new Control { CustomMinimumSize = new Vector2(0f, 6f) });

        AddStatSlot(_detailBody, _app.Text("ui.rankings.enemies"), rec.EnemiesSlain.ToString("N0", CultureInfo.InvariantCulture));
        AddStatSlot(_detailBody, _app.Text("ui.rankings.gold"), rec.GoldCollected.ToString("N0", CultureInfo.InvariantCulture));
        AddStatSlot(_detailBody, _app.Text("ui.rankings.food"), rec.FoodEaten.ToString("N0", CultureInfo.InvariantCulture));
        AddStatSlot(_detailBody, _app.Text("ui.rankings.alchemy"), rec.ItemsCrafted.ToString("N0", CultureInfo.InvariantCulture));

        _detailBody.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });

        bool justCopied = string.Equals(_copiedSeedId, rec.GameId, StringComparison.Ordinal);
        var seedBtn = new Button
        {
            Text = justCopied ? _app.Text("ui.rankings.copied") : _app.Text("ui.rankings.copy_seed"),
            Icon = PixelUiFactory.GetIcon(UiIcon.Seed, 2),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 36f),
            FocusMode = FocusModeEnum.None
        };
        seedBtn.AddThemeFontSizeOverride("font_size", 15);
        PixelUiFactory.ApplyButtonChrome(seedBtn, ChromeType.RedButton, chromeScale, padX: 10, padY: 5);
        if (justCopied)
            seedBtn.AddThemeColorOverride("font_color", new Color(0.70f, 1f, 0.55f));
        seedBtn.Pressed += () =>
        {
            DisplayServer.ClipboardSet(rec.SeedCode);
            _copiedSeedId = rec.GameId;
            RefreshDetail();
        };
        _detailBody.AddChild(seedBtn);
    }

    private void BuildItemsTab(RankingRecord rec, int chromeScale)
    {
        if (rec.EquippedItems.Count == 0 && rec.QuickSlotItems.Count == 0)
        {
            var empty = new Label
            {
                Text = _app.Text("ui.rankings.no_items"),
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            empty.AddThemeFontSizeOverride("font_size", 14);
            _detailBody.AddChild(empty);
            return;
        }

        // 上方：原版 WndRanking.ItemsTab 列表式已装备槽（左槽右名，不加多余标题或分隔线）
        var eqList = new VBoxContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        eqList.AddThemeConstantOverride("separation", 3);
        _detailBody.AddChild(eqList);

        int slotScale = Math.Max(2, chromeScale);
        foreach (var snap in rec.EquippedItems)
            eqList.AddChild(CreateVanillaEquippedRow(snap, rec.Strength, slotScale));

        // 底部：原版快捷栏 + 饰品方槽横排（带 1:1 角标与强化等级）
        if (rec.QuickSlotItems.Count > 0)
        {
            var quickRow = new HBoxContainer();
            quickRow.AddThemeConstantOverride("separation", 4);
            _detailBody.AddChild(quickRow);

            foreach (var snap in rec.QuickSlotItems)
            {
                var captured = snap;
                var slot = new ItemSlotControl(48f, 2);
                slot.BindSnapshot(_app, captured, rec.Strength, showAsEquipped: captured.Slot != null, clickable: true);
                slot.SlotPressed += () => OpenItemInfo(captured, rec.Strength);
                quickRow.AddChild(slot);
            }
        }
    }

    private Control CreateVanillaEquippedRow(RankingItemSnapshot snap, int heroStrength, int slotScale)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);

        var slot = new ItemSlotControl(46f, Math.Clamp(slotScale, 2, 2));
        slot.BindSnapshot(_app, snap, heroStrength, showAsEquipped: true, clickable: true);
        slot.SlotPressed += () => OpenItemInfo(snap, heroStrength);
        row.AddChild(slot);

        bool hasDef = _app.Data.Database.Items.TryGet(snap.DefinitionId, out var def);
        string title = hasDef ? _app.Text(def!.NameKey) : snap.DefinitionId;
        if (snap.UpgradeLevel > 0) title += $" +{snap.UpgradeLevel}";
        else if (snap.UpgradeLevel < 0) title += $" {snap.UpgradeLevel}";

        var nameBtn = new Button
        {
            Text = title,
            Alignment = HorizontalAlignment.Left,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            CustomMinimumSize = new Vector2(0f, 46f),
            FocusMode = FocusModeEnum.None
        };
        nameBtn.AddThemeFontSizeOverride("font_size", 15);
        nameBtn.AddThemeColorOverride("font_color", Colors.White);
        nameBtn.AddThemeStyleboxOverride("normal", new StyleBoxEmpty());
        nameBtn.AddThemeStyleboxOverride("hover", new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.08f) });
        nameBtn.AddThemeStyleboxOverride("pressed", new StyleBoxFlat { BgColor = new Color(1f, 1f, 1f, 0.14f) });
        nameBtn.AddThemeStyleboxOverride("focus", new StyleBoxEmpty());
        nameBtn.Pressed += () => OpenItemInfo(snap, heroStrength);
        row.AddChild(nameBtn);

        return row;
    }

    private void BuildBadgesTab(RankingRecord rec, int chromeScale)
    {
        if (rec.RunBadges.Count == 0)
        {
            var empty = new Label
            {
                Text = _app.Text("ui.rankings.no_badges"),
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            empty.AddThemeFontSizeOverride("font_size", 14);
            empty.AddThemeColorOverride("font_color", new Color(0.78f, 0.78f, 0.80f));
            _detailBody.AddChild(empty);
            return;
        }

        var scroll = new ScrollContainer
        {
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _detailBody.AddChild(scroll);

        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        list.AddThemeConstantOverride("separation", 4);
        scroll.AddChild(list);

        foreach (string badgeId in rec.RunBadges)
        {
            if (!_app.Data.Database.Badges.TryGet(badgeId, out var badge)) continue;
            var captured = badge;
            var btn = new Button
            {
                Text = _app.Text(badge.NameKey),
                Icon = PixelUiFactory.GetIcon(UiIcon.Badges, Math.Clamp(chromeScale, 2, 3)),
                Alignment = HorizontalAlignment.Left,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0f, 38f),
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", 14);
            btn.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.42f));
            PixelUiFactory.ApplyButtonChrome(btn, ChromeType.GreyButtonTr, Math.Min(2, chromeScale), padX: 8, padY: 4);
            btn.Pressed += () => OpenBadgeInfo(captured);
            list.AddChild(btn);
        }
    }

    private void OpenScoreBreakdown(RankingRecord rec)
    {
        RefreshScoreBreakdown(rec);
        _scoreOverlay.Visible = true;
    }

    private void RefreshScoreBreakdown(RankingRecord rec)
    {
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);

        float panelW = Math.Clamp(viewSize.X * 0.76f, 290f, 370f);
        _scorePanel.CustomMinimumSize = new Vector2(panelW, 0f);
        _scorePanel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale, Colors.White, 14, 12));

        foreach (Node child in _scoreBody.GetChildren())
            child.QueueFree();

        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", 8);
        _scoreBody.AddChild(titleRow);

        titleRow.AddChild(new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Info, 2),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        });

        var titleLbl = new Label
        {
            Text = _app.Text("ui.rankings.bd_title"),
            VerticalAlignment = VerticalAlignment.Center
        };
        titleLbl.AddThemeFontSizeOverride("font_size", 19);
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        titleRow.AddChild(titleLbl);

        var bd = rec.ScoreBreakdown;
        AddBreakdownItem("ui.rankings.bd_progress", "ui.rankings.bd_progress_desc", bd.ProgressScore, bd.ProgressScore >= 50_000);
        AddBreakdownItem("ui.rankings.bd_treasure", "ui.rankings.bd_treasure_desc", bd.TreasureScore, bd.TreasureScore >= 20_000);
        AddBreakdownItem("ui.rankings.bd_explore", "ui.rankings.bd_explore_desc", bd.ExploreScore, bd.ExploreScore >= 20_000);
        AddBreakdownItem("ui.rankings.bd_boss", "ui.rankings.bd_boss_desc", bd.BossScore, bd.BossScore >= 15_000);
        AddBreakdownItem("ui.rankings.bd_quest", "ui.rankings.bd_quest_desc", bd.QuestScore, bd.QuestScore >= 10_000);

        if (bd.WinMultiplier > 1.0)
            AddBreakdownSummaryRow(_app.Text("ui.rankings.bd_win_mult"), $"{bd.WinMultiplier:0.##}x");

        AddBreakdownSummaryRow(_app.Text("ui.rankings.bd_chal_mult"), "1x");
        AddBreakdownSummaryRow(_app.Text("ui.rankings.bd_total"), rec.Score.ToString("N0", CultureInfo.InvariantCulture));
    }

    private void AddBreakdownItem(string titleKey, string descKey, int value, bool capped)
    {
        Color color = capped ? new Color(1f, 0.88f, 0.35f) : Colors.White;

        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        _scoreBody.AddChild(row);

        var kLbl = new Label
        {
            Text = _app.Text(titleKey),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.65f
        };
        kLbl.AddThemeFontSizeOverride("font_size", 15);
        kLbl.AddThemeColorOverride("font_color", color);
        row.AddChild(kLbl);

        var vLbl = new Label
        {
            Text = value.ToString("N0", CultureInfo.InvariantCulture),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.35f
        };
        vLbl.AddThemeFontSizeOverride("font_size", 15);
        vLbl.AddThemeColorOverride("font_color", color);
        row.AddChild(vLbl);

        var descLbl = new Label
        {
            Text = _app.Text(descKey),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        descLbl.AddThemeFontSizeOverride("font_size", 12);
        descLbl.AddThemeColorOverride("font_color", new Color(0.60f, 0.60f, 0.60f));
        _scoreBody.AddChild(descLbl);
    }

    private void AddBreakdownSummaryRow(string label, string value)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 6);
        _scoreBody.AddChild(row);

        var kLbl = new Label
        {
            Text = label,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.65f
        };
        kLbl.AddThemeFontSizeOverride("font_size", 15);
        kLbl.AddThemeColorOverride("font_color", Colors.White);
        row.AddChild(kLbl);

        var vLbl = new Label
        {
            Text = value,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.35f
        };
        vLbl.AddThemeFontSizeOverride("font_size", 15);
        vLbl.AddThemeColorOverride("font_color", Colors.White);
        row.AddChild(vLbl);
    }

    private void OpenItemInfo(RankingItemSnapshot snap, int heroStrength)
    {
        LayoutItemInfoPanel();

        bool hasDef = _app.Data.Database.Items.TryGet(snap.DefinitionId, out var def);
        string name = hasDef ? _app.Text(def!.NameKey) : snap.DefinitionId;
        if (snap.UpgradeLevel > 0) name += $" +{snap.UpgradeLevel}";
        else if (snap.UpgradeLevel < 0) name += $" {snap.UpgradeLevel}";
        if (snap.Quantity > 1) name += $" ({snap.Quantity})";

        string enchName = "";
        if (!string.IsNullOrEmpty(snap.EnchantmentId) && _app.Data.Database.Enchantments.TryGet(snap.EnchantmentId, out var ench))
            enchName = $" [{_app.Text(ench.NameKey)}]";

        Color titleCol = snap.BlessedType switch
        {
            BlessedType.Cursed => ItemDisplayHelper.ColorCursed,
            BlessedType.Blessed => ItemDisplayHelper.ColorBlessed,
            BlessedType.Divine => ItemDisplayHelper.ColorDivine,
            _ => snap.UpgradeLevel > 0 ? ItemDisplayHelper.ColorUpgraded : ItemDisplayHelper.ColorNormal
        };

        _itemInfoFallbackIcon.Visible = false;
        _itemInfoSlot.Visible = true;
        _itemInfoSlot.BindSnapshot(_app, snap, heroStrength, showAsEquipped: snap.Slot != null, clickable: false);
        _itemInfoTitle.Text = name + enchName;
        _itemInfoTitle.AddThemeColorOverride("font_color", titleCol);

        var lines = new List<string>();
        string desc = hasDef && !string.IsNullOrEmpty(def!.DescriptionKey) ? _app.BbCode(def.DescriptionKey) : name;
        lines.Add(desc);
        lines.Add("");
        lines.Add(_app.Text("ui.bag.blessing", new Dictionary<string, object?> { ["blessing"] = ItemDisplayHelper.FormatBlessing(_app, snap.BlessedType) }));
        if (!string.IsNullOrEmpty(snap.EnchantmentId) && _app.Data.Database.Enchantments.TryGet(snap.EnchantmentId, out var enchDef))
        {
            lines.Add(_app.Text("ui.bag.enchantment", new Dictionary<string, object?>
            {
                ["name"] = _app.Text(enchDef.NameKey),
                ["desc"] = _app.BbCode(enchDef.DescriptionKey)
            }));
        }
        if (snap.MaxCharges > 0)
        {
            lines.Add(_app.Text("ui.bag.charges", new Dictionary<string, object?>
            {
                ["cur"] = snap.Charges,
                ["max"] = snap.MaxCharges
            }));
        }

        _itemInfoBody.Text = string.Join("\n", lines);
        _itemInfoOverlay.Visible = true;
    }

    private void OpenBadgeInfo(BadgeDefinition badge)
    {
        LayoutItemInfoPanel();
        _itemInfoSlot.Visible = false;
        _itemInfoFallbackIcon.Visible = true;
        _itemInfoFallbackIcon.Texture = PixelUiFactory.GetIcon(UiIcon.Badges, 2);
        _itemInfoTitle.Text = _app.Text(badge.NameKey);
        _itemInfoTitle.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.40f));
        _itemInfoBody.Text = _app.BbCode(badge.DescriptionKey);
        _itemInfoOverlay.Visible = true;
    }

    private void LayoutItemInfoPanel()
    {
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);

        _itemInfoPanel.CustomMinimumSize = new Vector2(Math.Clamp(viewSize.X * 0.74f, 280f, 380f), 0f);
        _itemInfoPanel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale, Colors.White, 14, 12));
    }

    private string FormatRecordDesc(RankingRecord rec)
    {
        if (rec.Win)
            return _app.Text("ui.rankings.desc_win");

        if (!string.IsNullOrEmpty(rec.CauseId))
        {
            if (rec.CauseKind == "mob" && _app.Data.Database.Mobs.TryGet(rec.CauseId, out var mob))
            {
                return _app.Text("ui.rankings.desc_killed_by", new Dictionary<string, object?>
                {
                    ["cause"] = _app.Text(mob.NameKey)
                });
            }
            if (rec.CauseKind == "buff" && _app.Data.Database.Buffs.TryGet(rec.CauseId, out var buff))
            {
                return _app.Text("ui.rankings.desc_killed_by", new Dictionary<string, object?>
                {
                    ["cause"] = _app.Text(buff.NameKey)
                });
            }

            string causeKey = $"ui.rankings.cause_{rec.CauseId.Replace("base:", "", StringComparison.Ordinal)}";
            string localized = _app.Text(causeKey);
            if (!string.Equals(localized, causeKey, StringComparison.Ordinal))
            {
                return _app.Text("ui.rankings.desc_killed_by", new Dictionary<string, object?>
                {
                    ["cause"] = localized
                });
            }
        }

        return _app.Text("ui.rankings.desc_something");
    }

    private static void AddStatSlot(Control parent, string label, string value)
    {
        var row = new HBoxContainer();
        row.AddThemeConstantOverride("separation", 4);
        parent.AddChild(row);

        var kLbl = new Label
        {
            Text = label,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.60f
        };
        kLbl.AddThemeFontSizeOverride("font_size", 14);
        kLbl.AddThemeColorOverride("font_color", Colors.White);
        row.AddChild(kLbl);

        var vLbl = new Label
        {
            Text = value,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsStretchRatio = 0.40f
        };
        vLbl.AddThemeFontSizeOverride("font_size", 14);
        vLbl.AddThemeColorOverride("font_color", Colors.White);
        row.AddChild(vLbl);
    }
}
