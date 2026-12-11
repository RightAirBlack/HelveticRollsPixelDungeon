using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 统一复用原版 JournalScene / WndJournal 的全屏像素日志与图鉴窗口：
/// - 标题界面模式：4 页签（徽章 / 图鉴[装备·消耗品·生物·附魔] / 冒险指南 / 炼金手册）
/// - 局内模式：6 页签（冒险日志 / 当前楼层 + 冒险指南 / 炼金手册 / 图鉴 / 徽章）
/// 默认遵循游玩发现解锁（可在设置中切换「全解锁图鉴」）。
/// </summary>
public partial class JournalDialog : Control
{
    public enum JournalTabKind
    {
        Log,
        Floor,
        Badges,
        Catalog,
        Guide,
        Alchemy
    }

    private readonly GameApp _app = GameApp.Instance;

    private GameSession? _session;
    private IReadOnlyList<string> _logs = [];
    private bool _titleMode;
    private JournalTabKind[] _tabs = [];
    private int _activeTabIdx;
    private int _catalogSubTab;
    private string? _selectedGuideId;

    private PixelArchsBackground _archsBg = null!;
    private ColorRect _backdrop = null!;
    private Control _titleHeader = null!;
    private TextureRect _titleHeaderIcon = null!;
    private Label _titleHeaderLabel = null!;
    private TextureButton _titleExitBtn = null!;
    private CenterContainer _centerWrap = null!;
    private VBoxContainer _shell = null!;
    private PanelContainer _panel = null!;
    private HBoxContainer _tabBar = null!;
    private Control _contentHost = null!;

    private Control _detailOverlay = null!;
    private PanelContainer _detailPanel = null!;
    private ItemSlotControl _detailSlot = null!;
    private Label _detailTitle = null!;
    private RichTextLabel _detailBody = null!;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        // 标题模式背景：原版 JournalScene 滚动石拱；局内模式背景：半透明遮罩（点击窗外关闭）
        _archsBg = new PixelArchsBackground { Visible = false };
        AddChild(_archsBg);

        _backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.70f) };
        AddChild(_backdrop);
        _backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _backdrop.GuiInput += @event =>
        {
            if (!_titleMode && @event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };

        (_titleHeader, _titleHeaderIcon, _titleHeaderLabel, _titleExitBtn) = PixelUiFactory.CreateFullscreenHeader(
            this, UiIcon.Journal, "", 2, Close);
        _titleHeader.Visible = false;

        _centerWrap = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(_centerWrap);
        _centerWrap.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _shell = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _shell.AddThemeConstantOverride("separation", 0);
        _centerWrap.AddChild(_shell);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _shell.AddChild(_panel);

        _tabBar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        _tabBar.AddThemeConstantOverride("separation", 2);
        _shell.AddChild(_tabBar);

        _contentHost = new VBoxContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _panel.AddChild(_contentHost);

        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += () => { if (Visible) Refresh(); };

        BuildDetailOverlay();
    }

    private void BuildDetailOverlay()
    {
        _detailOverlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.65f), Visible = false };
        AddChild(_detailOverlay);
        _detailOverlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        _detailOverlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                _detailOverlay.Visible = false;
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _detailOverlay.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _detailPanel = new PanelContainer { CustomMinimumSize = new Vector2(360f, 0f) };
        center.AddChild(_detailPanel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        _detailPanel.AddChild(box);

        var top = new HBoxContainer();
        top.AddThemeConstantOverride("separation", 8);
        box.AddChild(top);

        _detailSlot = new ItemSlotControl(40f, 2);
        top.AddChild(_detailSlot);

        _detailTitle = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _detailTitle.AddThemeFontSizeOverride("font_size", 18);
        _detailTitle.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        top.AddChild(_detailTitle);

        _detailBody = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false
        };
        _detailBody.AddThemeFontSizeOverride("normal_font_size", 14);
        box.AddChild(_detailBody);
    }

    public void OpenFromTitle(int tabIndex = 0)
    {
        _session = null;
        _logs = [];
        _titleMode = true;
        _tabs = [JournalTabKind.Badges, JournalTabKind.Catalog, JournalTabKind.Guide, JournalTabKind.Alchemy];
        _activeTabIdx = Math.Clamp(tabIndex, 0, _tabs.Length - 1);
        _detailOverlay.Visible = false;
        Refresh();
        Visible = true;
    }

    public void Open(GameSession session, IReadOnlyList<string> logs, int tab = 0)
    {
        _session = session;
        _logs = logs;
        _titleMode = false;
        _tabs =
        [
            JournalTabKind.Log,
            JournalTabKind.Floor,
            JournalTabKind.Guide,
            JournalTabKind.Alchemy,
            JournalTabKind.Catalog,
            JournalTabKind.Badges
        ];
        _activeTabIdx = Math.Clamp(tab, 0, _tabs.Length - 1);
        _detailOverlay.Visible = false;
        Refresh();
        Visible = true;
    }

    public void OpenAlchemyGuide(GameSession? session = null, IReadOnlyList<string>? logs = null)
    {
        if (session != null)
            Open(session, logs ?? [], 3);
        else
            OpenFromTitle(3);
    }

    public void Close()
    {
        if (!Visible) return;
        _detailOverlay.Visible = false;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        if (_detailOverlay.Visible)
        {
            _detailOverlay.Visible = false;
            GetViewport().SetInputAsHandled();
            return;
        }
        Close();
        GetViewport().SetInputAsHandled();
    }

    public void Refresh()
    {
        if (!IsInsideTree()) return;
        if (!_titleMode && _session == null) return;

        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        _archsBg.Visible = _titleMode;
        _backdrop.Visible = !_titleMode;
        _titleHeader.Visible = _titleMode;

        if (_titleMode)
        {
            // 对照 JournalScene.java：顶部 20px 标题 + 右上 ExitButton，居中 Toast 面板 + 底部挂接 4 个 GreyButtonTr 页签
            int headerH = Math.Max(36, 20 * scale);
            _titleHeader.CustomMinimumSize = new Vector2(0f, headerH);
            _titleHeader.OffsetBottom = headerH;
            _titleHeaderIcon.Texture = PixelUiFactory.GetIcon(UiIcon.Journal, chromeScale);
            _titleHeaderLabel.Text = _app.Text("ui.journal.title_global");
            var exitTex = PixelUiFactory.GetIcon(UiIcon.Exit, Math.Max(1, scale));
            if (exitTex != null) _titleExitBtn.TextureNormal = exitTex;
            _titleExitBtn.CustomMinimumSize = new Vector2(20f * scale, 20f * scale);
            _titleExitBtn.OffsetLeft = -_titleExitBtn.CustomMinimumSize.X;
            _titleExitBtn.OffsetBottom = _titleExitBtn.CustomMinimumSize.Y;

            _centerWrap.OffsetTop = headerH;
            float baseW = landscape ? 216f : 126f;
            float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Toast, chromeScale, MathF.Max(baseW, 180f), 0f, 0.92f);
            float panelH = MathF.Max(220f, viewSize.Y - headerH - 36f * scale);
            _shell.AddThemeConstantOverride("separation", -3 * chromeScale);
            _panel.CustomMinimumSize = new Vector2(panelW, panelH);
            _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Toast, chromeScale));

            RebuildTabs(scale, chromeScale, panelW, titleFullscreenMode: true);
        }
        else
        {
            // 对照 WndJournal.java：居中 TabSet 弹窗（横屏 216×130 / 竖屏 126×180 自适应），底部 TabSelected/Unselected，无红底 X
            _centerWrap.OffsetTop = 0f;
            float baseW = landscape ? 216f : 126f;
            float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.TabSet, chromeScale, baseW, 0f, 0.92f);
            float targetH = (landscape ? 130f : 180f) * scale;
            float panelH = MathF.Min(MathF.Max(260f, targetH), viewSize.Y * 0.80f);
            _shell.AddThemeConstantOverride("separation", -6 * chromeScale);
            _panel.CustomMinimumSize = new Vector2(panelW, panelH);
            _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.TabSet, chromeScale));

            RebuildTabs(scale, chromeScale, panelW, titleFullscreenMode: false);
        }

        _detailPanel.CustomMinimumSize = new Vector2(MathF.Min(_panel.CustomMinimumSize.X * 0.88f, 440f), 0f);
        _detailPanel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
        float detailSide = MathF.Max(36f, 18f * Math.Max(2, scale));
        _detailSlot.CustomMinimumSize = new Vector2(detailSide, detailSide);
        _detailSlot.Size = new Vector2(detailSide, detailSide);

        RebuildTabContent(chromeScale, landscape);
    }

    private void RebuildTabs(int scale, int chromeScale, float panelW, bool titleFullscreenMode)
    {
        foreach (Node child in _tabBar.GetChildren()) child.QueueFree();

        int sep = titleFullscreenMode ? -2 * chromeScale : chromeScale;
        _tabBar.AddThemeConstantOverride("separation", sep);
        float availW = panelW - 2f * chromeScale;
        float tabW = MathF.Max(34f, MathF.Floor((availW - Math.Max(0, (_tabs.Length - 1) * sep)) / Math.Max(1, _tabs.Length)));
        int iconScale = Math.Clamp(scale, 2, 3);

        for (int i = 0; i < _tabs.Length; i++)
        {
            int idx = i;
            var kind = _tabs[i];
            bool active = i == _activeTabIdx;
            float tabH = titleFullscreenMode
                ? (active ? 25f : 20f) * chromeScale
                : 25f * chromeScale;

            var btn = new Button
            {
                Text = "",
                TooltipText = GetTabTitle(kind),
                CustomMinimumSize = new Vector2(tabW, tabH),
                FocusMode = FocusModeEnum.None
            };

            if (titleFullscreenMode)
            {
                PixelUiFactory.ApplyButtonChrome(btn, ChromeType.GreyButtonTr, chromeScale, 2, 2);
            }
            else
            {
                ChromeType chrome = active ? ChromeType.TabSelected : ChromeType.TabUnselected;
                btn.AddThemeStyleboxOverride("normal", PixelUiFactory.GetChromeStyle(chrome, chromeScale, Colors.White, 2, 2));
                btn.AddThemeStyleboxOverride("hover", PixelUiFactory.GetChromeStyle(chrome, chromeScale, new Color(1.12f, 1.12f, 1.15f), 2, 2));
                btn.AddThemeStyleboxOverride("pressed", PixelUiFactory.GetChromeStyle(chrome, chromeScale, new Color(1.22f, 1.22f, 1.25f), 2, 2));
                btn.AddThemeStyleboxOverride("focus", PixelUiFactory.GetChromeStyle(chrome, chromeScale, Colors.White, 2, 2));
            }

            var icon = new TextureRect
            {
                Texture = PixelUiFactory.GetIcon(GetTabIcon(kind), iconScale),
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore,
                Modulate = active ? Colors.White : new Color(1f, 1f, 1f, 0.60f)
            };
            icon.SetAnchorsPreset(LayoutPreset.FullRect);
            if (!titleFullscreenMode && active)
                icon.OffsetTop = 2f * chromeScale;
            btn.AddChild(icon);

            btn.Pressed += () =>
            {
                _activeTabIdx = idx;
                Refresh();
            };
            _tabBar.AddChild(btn);
        }
    }

    private string GetTabTitle(JournalTabKind kind) => kind switch
    {
        JournalTabKind.Log => _app.Text("ui.journal.tab_log"),
        JournalTabKind.Floor => _app.Text("ui.journal.tab_floor"),
        JournalTabKind.Badges => _app.Text("ui.journal.tab_badges"),
        JournalTabKind.Catalog => _app.Text("ui.journal.tab_catalog"),
        JournalTabKind.Guide => _app.Text("ui.journal.tab_guide"),
        JournalTabKind.Alchemy => _app.Text("ui.journal.tab_alchemy"),
        _ => ""
    };

    private static UiIcon GetTabIcon(JournalTabKind kind) => kind switch
    {
        JournalTabKind.Log => UiIcon.Journal,
        JournalTabKind.Floor => UiIcon.Stairs,
        JournalTabKind.Badges => UiIcon.Badges,
        JournalTabKind.Catalog => UiIcon.Catalog,
        JournalTabKind.Guide => UiIcon.Info,
        JournalTabKind.Alchemy => UiIcon.Alchemy,
        _ => UiIcon.Journal
    };

    private void RebuildTabContent(int chromeScale, bool landscape)
    {
        foreach (Node child in _contentHost.GetChildren()) child.QueueFree();

        switch (_tabs[_activeTabIdx])
        {
            case JournalTabKind.Log:
                BuildLogTab();
                break;
            case JournalTabKind.Floor:
                BuildFloorTab();
                break;
            case JournalTabKind.Badges:
                BuildBadgesTab(chromeScale, landscape);
                break;
            case JournalTabKind.Catalog:
                BuildCatalogTab(chromeScale, landscape);
                break;
            case JournalTabKind.Guide:
                BuildGuideTab(chromeScale, landscape);
                break;
            case JournalTabKind.Alchemy:
                BuildAlchemyTab(chromeScale);
                break;
        }
    }

    private void BuildLogTab()
    {
        var view = new RichTextLabel
        {
            BbcodeEnabled = true,
            ScrollFollowing = true,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        view.AddThemeFontSizeOverride("normal_font_size", 16);
        view.Text = string.Join("\n", _logs);
        _contentHost.AddChild(view);
    }

    private void BuildFloorTab()
    {
        if (_session == null) return;
        var view = new RichTextLabel
        {
            BbcodeEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        view.AddThemeFontSizeOverride("normal_font_size", 16);

        var map = _session.Map;
        int exploredCount = map.Explored.Count(e => e);
        int totalCells = map.Width * map.Height;
        int livingMobs = _session.Mobs.Count(m => m.IsAlive);
        int groundItems = map.GroundItems.Count;

        string floorTitle = _app.Text("ui.hud.floor", new Dictionary<string, object?>
        {
            ["region"] = _app.Text(_session.Region.NameKey),
            ["depth"] = map.Depth
        });
        string floorDesc = _app.Text("ui.journal.floor_desc", new Dictionary<string, object?>
        {
            ["explored"] = exploredCount,
            ["total"] = totalCells,
            ["mobs"] = livingMobs,
            ["items"] = groundItems
        });
        view.Text = $"[b]{floorTitle}[/b]\n\n{_app.BbCode(_session.Region.DescriptionKey)}\n\n{floorDesc}";
        _contentHost.AddChild(view);
    }

    private void BuildBadgesTab(int chromeScale, bool landscape)
    {
        _app.Journal.EvaluateBadges(_app.Data.Database);
        bool unlockAll = _app.Settings.UnlockAllJournal;

        var scroll = CreateVerticalScroll();
        _contentHost.AddChild(scroll);

        var grid = new GridContainer { Columns = landscape ? 2 : 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 8);
        scroll.AddChild(grid);

        foreach (var badge in _app.Data.Database.Badges.OrderBy(b => b.Order).ThenBy(b => b.Id, StringComparer.Ordinal))
        {
            bool unlocked = unlockAll || _app.Journal.Progress.UnlockedBadges.Contains(badge.Id);
            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel",
                PixelUiFactory.GetChromeStyle(
                    unlocked ? ChromeType.ToastTrHeavy : ChromeType.GreyButton,
                    chromeScale,
                    unlocked ? new Color(1f, 0.96f, 0.80f) : new Color(0.55f, 0.55f, 0.58f),
                    10, 8));
            grid.AddChild(card);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 8);
            card.AddChild(row);

            var icon = new TextureRect
            {
                Texture = PixelUiFactory.GetIcon(UiIcon.Badges, 2),
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                Modulate = unlocked ? Colors.White : new Color(0.30f, 0.30f, 0.35f)
            };
            row.AddChild(icon);

            var col = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            col.AddThemeConstantOverride("separation", 2);
            row.AddChild(col);

            var nameLbl = new Label
            {
                Text = unlocked ? _app.Text(badge.NameKey) : _app.Text("ui.journal.locked_title"),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            nameLbl.AddThemeFontSizeOverride("font_size", 15);
            nameLbl.AddThemeColorOverride("font_color", unlocked ? new Color(1f, 0.88f, 0.35f) : new Color(0.65f, 0.65f, 0.68f));
            col.AddChild(nameLbl);

            var descLbl = new Label
            {
                Text = _app.Text(badge.DescriptionKey),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            descLbl.AddThemeFontSizeOverride("font_size", 13);
            descLbl.AddThemeColorOverride("font_color", unlocked ? new Color(0.90f, 0.90f, 0.92f) : new Color(0.55f, 0.55f, 0.60f));
            col.AddChild(descLbl);
        }
    }

    private void BuildCatalogTab(int chromeScale, bool landscape)
    {
        var subBar = new HBoxContainer();
        subBar.AddThemeConstantOverride("separation", 4);
        _contentHost.AddChild(subBar);

        string[] subKeys =
        [
            "ui.journal.cat.equipment",
            "ui.journal.cat.consumables",
            "ui.journal.cat.bestiary",
            "ui.journal.cat.enchantments"
        ];

        for (int i = 0; i < subKeys.Length; i++)
        {
            int idx = i;
            bool active = _catalogSubTab == i;
            var btn = new Button
            {
                Text = _app.Text(subKeys[i]),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0f, 30f),
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", 12);
            PixelUiFactory.ApplyButtonChrome(btn, active ? ChromeType.RedButton : ChromeType.GreyButton, chromeScale, 4, 3);
            btn.AddThemeColorOverride("font_color", active ? new Color(1f, 0.94f, 0.50f) : Colors.White);
            btn.Pressed += () =>
            {
                _catalogSubTab = idx;
                Refresh();
            };
            subBar.AddChild(btn);
        }

        var scroll = CreateVerticalScroll();
        _contentHost.AddChild(scroll);

        var body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        body.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(body);

        bool unlockAll = _app.Settings.UnlockAllJournal;
        var progress = _app.Journal.Progress;

        float slotSize = Math.Clamp(chromeScale * 18f, 40f, 52f);
        float innerW = MathF.Max(220f, _panel.CustomMinimumSize.X - 48f);
        int cols = Math.Max(4, (int)MathF.Floor((innerW + 2f) / (slotSize + 2f)));
        int slotScale = Math.Max(2, chromeScale);
        Color cellBg = new(0x47 / 255f, 0x47 / 255f, 0x47 / 255f, 0x99 / 255f);
        Color unseenIconTint = new(0.18f, 0.18f, 0.22f, 0.92f);
        Color unseenCornerTint = new(0.24f, 0.24f, 0.28f, 0.65f);

        void PopulateItemGroup(string groupTitleKey, ItemDefinition[] items)
        {
            if (items.Length == 0) return;
            AddGroupHeader(body, _app.Text(groupTitleKey), items.Count(i => unlockAll || progress.SeenItems.ContainsKey(i.Id)), items.Length);

            var grid = CreateCatalogGrid(cols);
            body.AddChild(grid);

            foreach (var def in items)
            {
                bool seen = unlockAll || progress.SeenItems.ContainsKey(def.Id);
                int uses = progress.SeenItems.GetValueOrDefault(def.Id);
                int holderFrame = ItemDisplayHelper.ResolveCatalogHolderFrame(def);
                Texture2D? cornerTex = ItemDisplayHelper.ResolveCornerIconTexture(def.Id);
                Texture2D? baseTex = holderFrame >= 0
                    ? PixelUiFactory.GetTrimmedItemSheetFrame(holderFrame, 1)
                    : ItemDisplayHelper.ResolveDefinitionIcon(_app, def);

                Color iconTint = seen ? Colors.White : unseenIconTint;
                Color cornerTint = seen ? Colors.White : unseenCornerTint;

                var captured = def;
                var slot = new ItemSlotControl(slotSize, slotScale);
                slot.BindCustomVisual(baseTex, cornerTex, cellBg, iconTint, cornerTint, clickable: true);
                slot.SlotPressed += () =>
                {
                    if (!seen)
                    {
                        ShowEntryDetail(_app.Text("ui.journal.locked_title"), baseTex, cornerTex, _app.Text("ui.journal.unseen_item_hint"), darken: true);
                        return;
                    }
                    var lines = new List<string> { _app.BbCode(captured.DescriptionKey) };
                    if (captured.Tier > 0)
                        lines.Add($"\n[color=#B8D4FF]{_app.Text("ui.journal.stat_tier", new Dictionary<string, object?> { ["tier"] = captured.Tier })}[/color]");
                    if (captured.StrengthRequirement > 0)
                        lines.Add($"[color=#D2F4C8]{_app.Text("ui.bag.need_str", new Dictionary<string, object?> { ["str"] = captured.StrengthRequirement })}[/color]");
                    string aspects = ItemDisplayHelper.FormatAspects(
                        _app,
                        captured.Aspects.ToDictionary(kv => HelveticRolls.Core.Items.AspectExtensions.Parse(kv.Key), kv => kv.Value));
                    if (!string.IsNullOrEmpty(aspects))
                        lines.Add($"[color=#C8C8D8]{_app.Text("ui.bag.aspects", new Dictionary<string, object?> { ["aspects"] = aspects })}[/color]");
                    lines.Add($"\n[color=#FFE488]{_app.Text("ui.journal.use_count", new Dictionary<string, object?> { ["count"] = uses })}[/color]");
                    ShowEntryDetail(_app.Text(captured.NameKey), baseTex, cornerTex, string.Join("\n", lines), darken: false);
                };
                grid.AddChild(slot);
            }
        }

        if (_catalogSubTab == 0)
        {
            string[] cats = ["weapon", "gun", "armor", "ring", "artifact", "trinket", "misc_equipment"];
            var allEquip = _app.Data.Database.Items.Where(i => cats.Contains(i.Category)).ToArray();
            AddCatalogTotalHeader(body, _app.Text(subKeys[0]), allEquip.Count(i => unlockAll || progress.SeenItems.ContainsKey(i.Id)), allEquip.Length);

            foreach (string cat in cats)
            {
                var items = allEquip
                    .Where(i => i.Category == cat)
                    .OrderBy(i => i.Tier)
                    .ThenBy(i => i.Id, StringComparer.Ordinal)
                    .ToArray();
                PopulateItemGroup($"ui.journal.group.{cat}", items);
            }
        }
        else if (_catalogSubTab == 1)
        {
            string[] cats = ["potion", "scroll", "stone", "food", "missile", "wand", "spell", "bomb", "misc_consumable"];
            var allCons = _app.Data.Database.Items.Where(i => cats.Contains(i.Category)).ToArray();
            AddCatalogTotalHeader(body, _app.Text(subKeys[1]), allCons.Count(i => unlockAll || progress.SeenItems.ContainsKey(i.Id)), allCons.Length);

            var basePotions = allCons
                .Where(i => i.Category == "potion" && ItemDisplayHelper.ResolveCornerIconIndex(i.Id) >= 0)
                .OrderBy(i => ItemDisplayHelper.ResolveCornerIconIndex(i.Id))
                .ToArray();
            PopulateItemGroup("ui.journal.group.potion_base", basePotions);

            var brews = allCons
                .Where(i => i.Category == "potion" && ItemDisplayHelper.ResolveCornerIconIndex(i.Id) < 0)
                .OrderBy(i => i.Id, StringComparer.Ordinal)
                .ToArray();
            PopulateItemGroup("ui.journal.group.brew_elixir", brews);

            foreach (string cat in cats)
            {
                if (cat == "potion") continue;
                var items = allCons
                    .Where(i => i.Category == cat)
                    .OrderBy(i => i.Category == "scroll" ? ItemDisplayHelper.ResolveCornerIconIndex(i.Id) : 0)
                    .ThenBy(i => i.Tier)
                    .ThenBy(i => i.Id, StringComparer.Ordinal)
                    .ToArray();
                PopulateItemGroup($"ui.journal.group.{cat}", items);
            }
        }
        else if (_catalogSubTab == 2)
        {
            var mobs = _app.Data.Database.Mobs.OrderBy(m => m.Experience).ThenBy(m => m.Id, StringComparer.Ordinal).ToArray();
            AddCatalogTotalHeader(body, _app.Text(subKeys[2]), mobs.Count(m => unlockAll || progress.KilledMobs.ContainsKey(m.Id)), mobs.Length);

            var grid = CreateCatalogGrid(cols);
            body.AddChild(grid);

            foreach (var mob in mobs)
            {
                bool seen = unlockAll || progress.KilledMobs.ContainsKey(mob.Id);
                int kills = progress.KilledMobs.GetValueOrDefault(mob.Id);
                Texture2D? tex = null;
                if (!string.IsNullOrEmpty(mob.SpriteSheetId) && _app.Data.Database.Sprites.TryGet(mob.SpriteSheetId, out var sheet))
                    tex = _app.Textures.GetNamedFrame(sheet, "idle");
                var captured = mob;
                var slot = new ItemSlotControl(slotSize, slotScale);
                slot.BindCustomVisual(tex, null, cellBg, seen ? Colors.White : unseenIconTint, clickable: true);
                slot.SlotPressed += () =>
                {
                    if (!seen)
                    {
                        ShowEntryDetail(_app.Text("ui.journal.locked_title"), tex, null, _app.Text("ui.journal.unseen_mob_hint"), darken: true);
                        return;
                    }
                    double maxHp = captured.BaseStats.GetValueOrDefault("base:max_hp", 0);
                    string info = $"{_app.BbCode(captured.DescriptionKey)}\n\n" +
                                  $"[color=#B8D4FF]{_app.Text("ui.journal.mob_hp", new Dictionary<string, object?> { ["hp"] = (int)maxHp })}[/color]\n" +
                                  $"[color=#FFE488]{_app.Text("ui.journal.kill_count", new Dictionary<string, object?> { ["count"] = kills })}[/color]";
                    ShowEntryDetail(_app.Text(captured.NameKey), tex, null, info, darken: false);
                };
                grid.AddChild(slot);
            }
        }
        else
        {
            var allEnch = _app.Data.Database.Enchantments.ToArray();
            AddCatalogTotalHeader(body, _app.Text(subKeys[3]), allEnch.Count(e => unlockAll || progress.SeenEnchantments.Contains(e.Id)), allEnch.Length);

            var groups = allEnch
                .GroupBy(e => (e.Kind, e.IsCurse))
                .OrderBy(g => g.Key.Kind)
                .ThenBy(g => g.Key.IsCurse);

            foreach (var grp in groups)
            {
                var list = grp.OrderBy(e => e.Id, StringComparer.Ordinal).ToArray();
                string gTitle = grp.Key.Kind == "weapon"
                    ? _app.Text(grp.Key.IsCurse ? "ui.journal.ench.weapon_curse" : "ui.journal.ench.weapon")
                    : _app.Text(grp.Key.IsCurse ? "ui.journal.ench.armor_curse" : "ui.journal.ench.armor");
                AddGroupHeader(body, gTitle, list.Count(e => unlockAll || progress.SeenEnchantments.Contains(e.Id)), list.Length);

                var grid = CreateCatalogGrid(cols);
                body.AddChild(grid);

                int holder = grp.Key.Kind == "weapon" ? ItemSlotControl.FrameWeaponHolder : ItemSlotControl.FrameArmorHolder;
                Texture2D? enchIcon = PixelUiFactory.GetTrimmedItemSheetFrame(holder, 1);
                Color activeTint = grp.Key.IsCurse
                    ? new Color(0.92f, 0.36f, 0.52f)
                    : (grp.Key.Kind == "weapon" ? new Color(0.55f, 0.88f, 1f) : new Color(1f, 0.86f, 0.42f));

                foreach (var ench in list)
                {
                    bool seen = unlockAll || progress.SeenEnchantments.Contains(ench.Id);
                    var captured = ench;
                    var slot = new ItemSlotControl(slotSize, slotScale);
                    slot.BindCustomVisual(enchIcon, null, cellBg, seen ? activeTint : unseenIconTint, clickable: true);
                    slot.SlotPressed += () =>
                    {
                        if (!seen)
                        {
                            ShowEntryDetail(_app.Text("ui.journal.locked_title"), enchIcon, null, _app.Text("ui.journal.unseen_ench_hint"), darken: true);
                            return;
                        }
                        ShowEntryDetail(_app.Text(captured.NameKey), enchIcon, null, _app.BbCode(captured.DescriptionKey), darken: false);
                    };
                    grid.AddChild(slot);
                }
            }
        }
    }

    private void BuildGuideTab(int chromeScale, bool landscape)
    {
        var entries = _app.Data.Database.GuideEntries.OrderBy(g => g.Order).ThenBy(g => g.Id, StringComparer.Ordinal).ToArray();
        if (entries.Length == 0) return;

        _selectedGuideId ??= entries[0].Id;
        var selected = entries.FirstOrDefault(e => e.Id == _selectedGuideId) ?? entries[0];
        if (_app.Journal.Progress.ReadGuideEntries.Add(selected.Id))
            _app.SaveJournalSafe();

        var split = new BoxContainer
        {
            Vertical = !landscape,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        split.AddThemeConstantOverride("separation", 10);
        _contentHost.AddChild(split);

        var leftScroll = CreateVerticalScroll();
        leftScroll.CustomMinimumSize = landscape ? new Vector2(220f, 0f) : new Vector2(0f, 150f);
        leftScroll.SizeFlagsHorizontal = landscape ? SizeFlags.Fill : SizeFlags.ExpandFill;
        split.AddChild(leftScroll);

        var leftList = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        leftList.AddThemeConstantOverride("separation", 4);
        leftScroll.AddChild(leftList);

        foreach (var g in entries)
        {
            bool active = g.Id == selected.Id;
            var btn = new Button
            {
                Text = _app.Text(g.TitleKey),
                Alignment = HorizontalAlignment.Left,
                CustomMinimumSize = new Vector2(0f, 34f),
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", 13);
            PixelUiFactory.ApplyButtonChrome(btn, active ? ChromeType.RedButton : ChromeType.GreyButton, chromeScale, 6, 4);
            btn.AddThemeColorOverride("font_color", active ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            string capturedId = g.Id;
            btn.Pressed += () =>
            {
                _selectedGuideId = capturedId;
                Refresh();
            };
            leftList.AddChild(btn);
        }

        var rightCard = new PanelContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        rightCard.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, chromeScale, Colors.White, 12, 10));
        split.AddChild(rightCard);

        var rightVbox = new VBoxContainer();
        rightVbox.AddThemeConstantOverride("separation", 6);
        rightCard.AddChild(rightVbox);

        var gTitle = new Label
        {
            Text = _app.Text(selected.TitleKey),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        gTitle.AddThemeFontSizeOverride("font_size", 18);
        gTitle.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        rightVbox.AddChild(gTitle);

        var gBody = new RichTextLabel
        {
            BbcodeEnabled = true,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        gBody.AddThemeFontSizeOverride("normal_font_size", 15);
        gBody.Text = _app.BbCode(selected.BodyKey);
        rightVbox.AddChild(gBody);
    }

    private void BuildAlchemyTab(int chromeScale)
    {
        Vector2 viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);

        var tab = new AlchemyTabControl();
        _contentHost.AddChild(tab);
        tab.ItemInfoRequested += (title, tex, corner, desc) =>
            ShowEntryDetail(title, tex, corner, desc, darken: false);
        float availW = MathF.Max(220f, _panel.CustomMinimumSize.X - 36f);
        tab.Bind(_session, inAlchemyScene: false, availW, scale);
    }

    private void ShowEntryDetail(string title, Texture2D? tex, Texture2D? cornerTex, string bbcodeBody, bool darken)
    {
        _detailTitle.Text = title;
        _detailSlot.Visible = tex != null;
        if (tex != null)
        {
            _detailSlot.BindCustomVisual(
                tex,
                cornerTex,
                Colors.Transparent,
                darken ? new Color(0.22f, 0.22f, 0.28f, 0.90f) : Colors.White,
                darken ? new Color(0.24f, 0.24f, 0.28f, 0.65f) : Colors.White,
                clickable: false);
        }
        _detailBody.Text = bbcodeBody;
        _detailOverlay.Visible = true;
    }

    private static ScrollContainer CreateVerticalScroll() => new()
    {
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        SizeFlagsVertical = SizeFlags.ExpandFill,
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
    };

    private static void AddCatalogTotalHeader(VBoxContainer host, string title, int unlocked, int total)
    {
        var lbl = new Label
        {
            Text = $"{title} ({unlocked}/{total})",
            HorizontalAlignment = HorizontalAlignment.Center
        };
        lbl.AddThemeFontSizeOverride("font_size", 18);
        lbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        lbl.AddThemeColorOverride("font_outline_color", Colors.Black);
        lbl.AddThemeConstantOverride("outline_size", 2);
        host.AddChild(lbl);
    }

    private static void AddGroupHeader(VBoxContainer host, string title, int unlocked, int total)
    {
        var lbl = new Label { Text = $"{title} ({unlocked}/{total}):" };
        lbl.AddThemeFontSizeOverride("font_size", 14);
        lbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        host.AddChild(lbl);
    }

    private static GridContainer CreateCatalogGrid(int columns)
    {
        var grid = new GridContainer { Columns = columns };
        grid.AddThemeConstantOverride("h_separation", 2);
        grid.AddThemeConstantOverride("v_separation", 2);
        return grid;
    }
}
