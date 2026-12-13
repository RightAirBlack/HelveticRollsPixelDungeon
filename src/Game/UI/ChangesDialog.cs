using Godot;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 ChangesScene 全端更新日志页面：
/// - 滚动石拱背景 + 顶部 20px 居中标题 + 右上角无底框 Icons.EXIT
/// - 桌面宽屏（虚拟分辨率 >= 300×200）：左右双 TOAST 面板，左列表 + 底部版本 Tab，右内嵌详情滚动区（点击左图只更新右侧、不丢滚动位置）
/// - 移动/竖屏/窄屏：单居中 TOAST 面板 + 底部版本 Tab，点击左图弹出居中详情窗（单页 WndChanges / 多页罗马数字 WndChangesTabbed，无红底 X）
/// </summary>
public partial class ChangesDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private Control _headerBar = null!;
    private Control _contentRoot = null!;
    private PanelContainer _leftPanel = null!;
    private ScrollContainer _listScroll = null!;
    private VBoxContainer _listBox = null!;
    private HBoxContainer _versionTabBar = null!;

    private PanelContainer? _rightPanel;
    private ScrollContainer? _detailScroll;
    private TextureRect? _detailIcon;
    private Label? _detailTitle;
    private PixelRichText? _detailBody;

    private Control? _modalOverlay;
    private string _activeTabGroup = "";
    private string? _selectedEntryId;
    private bool _lastDualPane;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetMenuTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        AddChild(new PixelArchsBackground());

        _contentRoot = new Control { MouseFilter = MouseFilterEnum.Ignore };
        _contentRoot.SetAnchorsPreset(LayoutPreset.FullRect);
        AddChild(_contentRoot);

        PixelUiFactory.ConfigureFullscreenModal(this, menu: true);
        var vp = GetViewport();
        if (vp != null) vp.SizeChanged += () => { if (Visible) RebuildLayout(); };
    }

    public void Open()
    {
        _selectedEntryId = null;
        _activeTabGroup = "";
        CloseModal();
        RebuildLayout();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        CloseModal();
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        if (IsInstanceValid(_modalOverlay))
        {
            CloseModal();
            GetViewport().SetInputAsHandled();
            return;
        }
        Close();
        GetViewport().SetInputAsHandled();
    }

    private void CloseModal()
    {
        if (IsInstanceValid(_modalOverlay))
        {
            _modalOverlay.Visible = false;
            _modalOverlay.QueueFree();
        }
        _modalOverlay = null;
    }

    private void RebuildLayout()
    {
        if (!IsInsideTree()) return;
        var (viewSize, scale) = PixelUiFactory.MenuLayout(this);
        int chromeScale = Math.Clamp(scale, 2, 3);

        // 原版分界：虚拟宽 >= 300 且 虚拟高 >= 200 进入桌面双栏内嵌详情
        float logicalW = viewSize.X / scale;
        float logicalH = viewSize.Y / scale;
        bool dualPane = logicalW >= 300f && logicalH >= 200f;
        _lastDualPane = dualPane;

        if (IsInstanceValid(_headerBar)) _headerBar.QueueFree();
        (_headerBar, _, _, _) = PixelUiFactory.CreateFullscreenHeader(
            this, UiIcon.Changes, _app.Text("ui.changes.title"), scale, Close);

        foreach (Node child in _contentRoot.GetChildren()) child.QueueFree();
        _rightPanel = null;
        _detailScroll = null;
        _detailIcon = null;
        _detailTitle = null;
        _detailBody = null;

        int headerH = Math.Max(36, 20 * scale);
        float panelW = MathF.Min(MathF.Max(260f, (GamePlatform.IsAndroid && !dualPane ? 168f : 141f) * scale), dualPane ? (viewSize.X - 24f) * 0.5f - 2f * scale : viewSize.X - 24f);
        float tabAreaH = MathF.Max(34f, 19f * scale);
        float panelH = MathF.Max(180f, viewSize.Y - headerH - tabAreaH - 12f * scale);
        float topY = headerH + 2f * scale;

        float totalW = dualPane ? panelW * 2f + 2f * scale : panelW;
        float startX = (viewSize.X - totalW) * 0.5f;

        var leftCol = new VBoxContainer
        {
            Position = new Vector2(startX, topY),
            Size = new Vector2(panelW, panelH + tabAreaH),
            MouseFilter = MouseFilterEnum.Ignore
        };
        leftCol.AddThemeConstantOverride("separation", -2 * chromeScale);
        _contentRoot.AddChild(leftCol);

        _leftPanel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(panelW, panelH),
            MouseFilter = MouseFilterEnum.Stop
        };
        _leftPanel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Toast, chromeScale));
        leftCol.AddChild(_leftPanel);

        _listScroll = new ScrollContainer
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill,
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
        };
        _leftPanel.AddChild(_listScroll);

        _listBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _listBox.AddThemeConstantOverride("separation", Math.Max(4, 2 * scale));
        _listScroll.AddChild(_listBox);

        _versionTabBar = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        _versionTabBar.AddThemeConstantOverride("separation", -2 * chromeScale);
        leftCol.AddChild(_versionTabBar);

        if (dualPane)
        {
            _rightPanel = new PanelContainer
            {
                Position = new Vector2(startX + panelW + 2f * scale, topY),
                CustomMinimumSize = new Vector2(panelW, panelH),
                Size = new Vector2(panelW, panelH),
                MouseFilter = MouseFilterEnum.Stop
            };
            _rightPanel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Toast, chromeScale));
            _contentRoot.AddChild(_rightPanel);

            _detailScroll = new ScrollContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsVertical = SizeFlags.ExpandFill,
                HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
            };
            _rightPanel.AddChild(_detailScroll);

            var detailBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            detailBox.AddThemeConstantOverride("separation", Math.Max(6, 3 * scale));
            _detailScroll.AddChild(detailBox);

            var detailHeader = new HBoxContainer();
            detailHeader.AddThemeConstantOverride("separation", Math.Max(6, 2 * scale));
            detailBox.AddChild(detailHeader);

            _detailIcon = new TextureRect
            {
                CustomMinimumSize = new Vector2(16f * scale, 16f * scale),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore
            };
            detailHeader.AddChild(_detailIcon);

            _detailTitle = new Label
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            _detailTitle.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 22));
            _detailTitle.AddThemeColorOverride("font_color", new Color(1f, 1f, 0x44 / 255f));
            detailHeader.AddChild(_detailTitle);

            _detailBody = new PixelRichText
            {
                BaseFontSize = Math.Clamp(scale * 4 + 3, 13, 18),
                SizeFlagsHorizontal = SizeFlags.ExpandFill
            };
            detailBox.AddChild(_detailBody);
        }

        PopulateVersions(scale, chromeScale);
    }

    private void PopulateVersions(int scale, int chromeScale)
    {
        foreach (Node c in _listBox.GetChildren()) c.QueueFree();
        foreach (Node c in _versionTabBar.GetChildren()) c.QueueFree();

        var allVersions = _app.Data.Database.Changelogs
            .OrderByDescending(c => c.Order)
            .ThenByDescending(c => c.Version, StringComparer.Ordinal)
            .ToArray();

        if (allVersions.Length == 0)
        {
            var empty = new Label
            {
                Text = _app.Text("ui.changes.empty"),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _listBox.AddChild(empty);
            UpdateRightDetail(null, null, scale);
            return;
        }

        var groups = allVersions
            .Select(v => string.IsNullOrWhiteSpace(v.TabGroup) ? v.Version : v.TabGroup)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        if (string.IsNullOrEmpty(_activeTabGroup) || !groups.Contains(_activeTabGroup))
            _activeTabGroup = groups[0];

        // 底部版本 Tab 栏（选中态高度 19 白字，未选中态高度 15 灰字）
        for (int i = 0; i < groups.Length; i++)
        {
            string grp = groups[i];
            bool selected = grp == _activeTabGroup;
            var tabBtn = new Button
            {
                Text = grp,
                CustomMinimumSize = new Vector2(MathF.Max(34f, (grp.Length > 3 ? 22f : 19f) * scale),
                    MathF.Max(selected ? 34f : 26f, (selected ? 19f : 15f) * scale)),
                FocusMode = FocusModeEnum.None
            };
            tabBtn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 11, 16));
            PixelUiFactory.ApplyButtonChrome(tabBtn, ChromeType.GreyButtonTr, chromeScale, 4, 2);
            tabBtn.AddThemeColorOverride("font_color", selected ? Colors.White : new Color(0xBB / 255f, 0xBB / 255f, 0xBB / 255f));
            tabBtn.Pressed += () =>
            {
                if (_activeTabGroup == grp) return;
                _activeTabGroup = grp;
                _selectedEntryId = null;
                PopulateVersions(scale, chromeScale);
            };
            _versionTabBar.AddChild(tabBtn);
        }

        var visibleVersions = allVersions
            .Where(v => (string.IsNullOrWhiteSpace(v.TabGroup) ? v.Version : v.TabGroup) == _activeTabGroup)
            .ToArray();

        ChangelogVersionDef? firstVersion = null;
        ChangelogEntryDef? firstEntry = null;

        foreach (var ver in visibleVersions)
        {
            var verColor = Color.FromHtml(string.IsNullOrWhiteSpace(ver.ColorHex) ? DefDefaults.ChangelogColor : ver.ColorHex);
            if (ver.IsMajor)
            {
                // Major 版本顶分隔线 + 居中版本名
                _listBox.AddChild(new ColorRect
                {
                    CustomMinimumSize = new Vector2(0f, Math.Max(1, scale / 2)),
                    Color = new Color(0.13f, 0.13f, 0.13f, 1f),
                    MouseFilter = MouseFilterEnum.Ignore
                });
                var verLbl = new Label
                {
                    Text = ver.Version,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                verLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 22));
                verLbl.AddThemeColorOverride("font_color", verColor);
                _listBox.AddChild(verLbl);
            }

            if (ver.Sections.Count > 0)
            {
                var leftCols = ver.Sections.Where(s => s.Type is ChangelogSectionTypes.New or ChangelogSectionTypes.Buffs).ToList();
                var rightCols = ver.Sections.Where(s => s.Type is ChangelogSectionTypes.Changes or ChangelogSectionTypes.Nerfs).ToList();
                int pairs = Math.Max(leftCols.Count, rightCols.Count);

                for (int p = 0; p < pairs; p++)
                {
                    var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
                    row.AddThemeConstantOverride("separation", Math.Max(2, scale));
                    _listBox.AddChild(row);

                    row.AddChild(BuildMinorSectionControl(ver, p < leftCols.Count ? leftCols[p] : null, scale, ref firstVersion, ref firstEntry));
                    row.AddChild(new ColorRect
                    {
                        CustomMinimumSize = new Vector2(Math.Max(1, scale / 2), 0f),
                        Color = new Color(0.20f, 0.20f, 0.20f, 1f),
                        MouseFilter = MouseFilterEnum.Ignore
                    });
                    row.AddChild(BuildMinorSectionControl(ver, p < rightCols.Count ? rightCols[p] : null, scale, ref firstVersion, ref firstEntry));
                }

                // 任何非左右分栏类型（例如单独 major 块）按整行流式排布
                foreach (var sec in ver.Sections.Where(s => s.Type is not (ChangelogSectionTypes.New or ChangelogSectionTypes.Buffs
                    or ChangelogSectionTypes.Changes or ChangelogSectionTypes.Nerfs)))
                    _listBox.AddChild(BuildMinorSectionControl(ver, sec, scale, ref firstVersion, ref firstEntry));
            }
            else if (ver.Entries.Count > 0)
            {
                // 向下兼容无 sections 的单条/多条格式，居中流式 16×16 图标按钮
                var flow = CreateIconFlow();
                _listBox.AddChild(flow);

                foreach (var entry in ver.Entries)
                {
                    firstVersion ??= ver;
                    firstEntry ??= entry;
                    flow.AddChild(CreateChangeIconButton(ver, entry, scale));
                }
            }
        }

        if (_lastDualPane)
        {
            var (selVer, selEntry) = FindEntry(visibleVersions, _selectedEntryId);
            selVer ??= firstVersion;
            selEntry ??= firstEntry;
            _selectedEntryId = selEntry?.Id;
            UpdateRightDetail(selVer, selEntry, scale);
        }
    }

    private Control BuildMinorSectionControl(
        ChangelogVersionDef ver,
        ChangelogSectionDef? sec,
        int scale,
        ref ChangelogVersionDef? firstVersion,
        ref ChangelogEntryDef? firstEntry)
    {
        var box = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        box.AddThemeConstantOverride("separation", Math.Max(3, scale));
        if (sec == null) return box;

        string titleText = !string.IsNullOrEmpty(sec.TitleKey)
            ? _app.Text(sec.TitleKey)
            : sec.Type switch
            {
                ChangelogSectionTypes.New => _app.Text("ui.changes.section_new"),
                ChangelogSectionTypes.Changes => _app.Text("ui.changes.section_changes"),
                ChangelogSectionTypes.Buffs => _app.Text("ui.changes.section_buffs"),
                ChangelogSectionTypes.Nerfs => _app.Text("ui.changes.section_nerfs"),
                _ => ""
            };

        if (!string.IsNullOrEmpty(titleText))
        {
            Color titleColor = !string.IsNullOrWhiteSpace(sec.ColorHex)
                ? Color.FromHtml(sec.ColorHex)
                : sec.Type switch
                {
                    ChangelogSectionTypes.New => new Color(0xFF / 255f, 0xFF / 255f, 0x44 / 255f),
                    ChangelogSectionTypes.Changes => new Color(0xFF / 255f, 0x99 / 255f, 0x00 / 255f),
                    ChangelogSectionTypes.Buffs => new Color(0x44 / 255f, 0xFF / 255f, 0x44 / 255f),
                    ChangelogSectionTypes.Nerfs => new Color(0xFF / 255f, 0x44 / 255f, 0x44 / 255f),
                    _ => Colors.White
                };

            var lbl = new Label { Text = titleText, HorizontalAlignment = HorizontalAlignment.Center };
            lbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 5, 12, 17));
            lbl.AddThemeColorOverride("font_color", titleColor);
            box.AddChild(lbl);
        }

        var flow = CreateIconFlow();
        box.AddChild(flow);

        foreach (var entry in sec.Entries)
        {
            firstVersion ??= ver;
            firstEntry ??= entry;
            flow.AddChild(CreateChangeIconButton(ver, entry, scale));
        }
        return box;
    }

    /// <summary>原版按连续的 16 像素格居中排列，最后一行从上一行首格开始。</summary>
    private static HFlowContainer CreateIconFlow()
    {
        var flow = new HFlowContainer
        {
            Alignment = FlowContainer.AlignmentMode.Center,
            LastWrapAlignment = FlowContainer.LastWrapAlignmentMode.Begin,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        flow.AddThemeConstantOverride("h_separation", 0);
        flow.AddThemeConstantOverride("v_separation", 0);
        return flow;
    }

    private TextureButton CreateChangeIconButton(ChangelogVersionDef ver, ChangelogEntryDef entry, int scale)
    {
        float side = 16f * scale;
        var tex = ResolveEntryIcon(entry, scale);
        var btn = new TextureButton
        {
            TextureNormal = tex,
            IgnoreTextureSize = true,
            CustomMinimumSize = new Vector2(side, side),
            StretchMode = TextureButton.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            TooltipText = _app.Text(entry.TitleKey),
            FocusMode = FocusModeEnum.None
        };
        btn.Pressed += () => OnEntryClicked(ver, entry, scale);
        return btn;
    }

    private void OnEntryClicked(ChangelogVersionDef ver, ChangelogEntryDef entry, int scale)
    {
        _selectedEntryId = entry.Id;
        if (_lastDualPane)
        {
            UpdateRightDetail(ver, entry, scale);
            return;
        }

        // 移动端/窄屏：弹出居中详情窗（单页 WndChanges / 多页 WndChangesTabbed），无红底 X，点窗外关闭
        OpenMobileDetailModal(entry);
    }

    private void UpdateRightDetail(ChangelogVersionDef? ver, ChangelogEntryDef? entry, int scale)
    {
        if (!IsInstanceValid(_detailTitle) || !IsInstanceValid(_detailBody) || !IsInstanceValid(_detailIcon))
            return;

        if (ver == null || entry == null)
        {
            _detailIcon.Texture = null;
            _detailIcon.Visible = false;
            _detailTitle.Text = _app.Text("ui.changes.empty");
            _detailBody.ClearRichText();
            return;
        }

        _detailIcon.Texture = ResolveEntryIcon(entry, scale);
        _detailIcon.Visible = _detailIcon.Texture != null;
        _detailTitle.Text = _app.Text(entry.TitleKey);
        _detailBody.SetRichTextLines(GetEntryPages(entry).Select(page => ($"${page}", (object?)null)), "\n\n");

        if (IsInstanceValid(_detailScroll))
            _detailScroll.ScrollVertical = 0;
    }

    private void OpenMobileDetailModal(ChangelogEntryDef entry)
    {
        CloseModal();
        var pages = GetEntryPages(entry);
        if (pages.Count == 0) return;

        var overlay = new ColorRect { Color = new Color(0f, 0f, 0f, 0.58f) };
        _modalOverlay = overlay;
        AddChild(overlay);
        overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                CloseModal();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        overlay.AddChild(center);

        bool tabbed = pages.Count > 1;
        ChromeType chrome = tabbed ? ChromeType.TabSet : ChromeType.Window;

        var shell = new VBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
        center.AddChild(shell);

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        shell.AddChild(panel);

        var vbox = new VBoxContainer();
        panel.AddChild(vbox);

        var header = new HBoxContainer();
        vbox.AddChild(header);

        var iconRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        header.AddChild(iconRect);

        var titleLbl = new Label
        {
            Text = _app.Text(entry.TitleKey),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 1f, 0x44 / 255f));
        header.AddChild(titleLbl);

        var scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        vbox.AddChild(scroll);

        var bodyLbl = new PixelRichText { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        bodyLbl.SetRichText($"${pages[0]}");
        scroll.AddChild(bodyLbl);

        var tabButtons = new List<Button>();
        int selectedPage = 0;
        int chromeScale = 2;

        void UpdateTabs()
        {
            for (int k = 0; k < tabButtons.Count; k++)
            {
                bool active = k == selectedPage;
                ChromeType tabChrome = active ? ChromeType.TabSelected : ChromeType.TabUnselected;
                var style = PixelUiFactory.GetChromeStyle(tabChrome, chromeScale, Colors.White, 2, 2);
                tabButtons[k].AddThemeStyleboxOverride("normal", style);
                tabButtons[k].AddThemeStyleboxOverride("hover", style);
                tabButtons[k].AddThemeColorOverride("font_color", active ? Colors.White : new Color(0.75f, 0.75f, 0.75f));
            }
        }

        HBoxContainer? tabBar = null;
        if (tabbed)
        {
            string[] numerals = ["I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];
            tabBar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
            shell.AddChild(tabBar);
            for (int i = 0; i < pages.Count; i++)
            {
                int pageIdx = i;
                var tb = new Button
                {
                    Text = i < numerals.Length ? numerals[i] : (i + 1).ToString(),
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    FocusMode = FocusModeEnum.None
                };
                tb.Pressed += () =>
                {
                    selectedPage = pageIdx;
                    bodyLbl.SetRichText($"${pages[pageIdx]}");
                    scroll.ScrollVertical = 0;
                    UpdateTabs();
                };
                tabButtons.Add(tb);
                tabBar.AddChild(tb);
            }
        }

        AdaptiveWindowHelper.Bind(overlay, panel, bodyLbl, new()
        {
            Chrome = chrome,
            BaseLogicalWidth = 120f,
            LimitRichTextHeight = false,
            OnApplyLayout = ApplyLayout
        });
        PixelUiFactory.ConfigureFullscreenModal(overlay);

        /// <summary>保留外层滚动容器与当前页，先扣除标题和页签占用的高度。</summary>
        void ApplyLayout(AdaptiveWindowLayout layout)
        {
            chromeScale = layout.ChromeScale;
            int scale = layout.Scale;
            int gap = Math.Max(6, 2 * scale);
            header.AddThemeConstantOverride("separation", gap);
            vbox.AddThemeConstantOverride("separation", gap);
            iconRect.Texture = ResolveEntryIcon(entry, scale);
            iconRect.CustomMinimumSize = Vector2.One * (16f * scale);
            titleLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 22));

            float available = layout.MaxContentHeight - header.GetCombinedMinimumSize().Y - gap;
            if (tabBar != null)
            {
                shell.AddThemeConstantOverride("separation", -6 * chromeScale);
                tabBar.AddThemeConstantOverride("separation", chromeScale);
                foreach (var button in tabButtons)
                {
                    button.CustomMinimumSize = new Vector2(28f, 20f * chromeScale);
                    button.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 11, 15));
                }
                UpdateTabs();
                available -= tabBar.GetCombinedMinimumSize().Y - 6 * chromeScale;
            }
            float height = MathF.Min(150f * scale, PixelUiFactory.LocalLayout(this).View.Y * 0.52f);
            // 按正文实际换行高度收紧短日志，长日志仍由外层滚动。
            bodyLbl.Size = new Vector2(layout.ContentWidth, bodyLbl.Size.Y);
            float content = MathF.Max(36f, bodyLbl.GetContentHeight() + 2 * scale);
            scroll.CustomMinimumSize = new Vector2(0f, MathF.Min(content, MathF.Max(72f, MathF.Min(height, available))));
        }
    }

    private List<string> GetEntryPages(ChangelogEntryDef entry)
    {
        if (entry.Pages.Count > 0) return [.. entry.Pages];
        return string.IsNullOrEmpty(entry.BodyKey) ? [] : [entry.BodyKey];
    }

    private static (ChangelogVersionDef? Ver, ChangelogEntryDef? Entry) FindEntry(
        ChangelogVersionDef[] versions,
        string? entryId)
    {
        if (string.IsNullOrEmpty(entryId)) return (null, null);
        foreach (var ver in versions)
        {
            foreach (var sec in ver.Sections)
            {
                var found = sec.Entries.FirstOrDefault(e => e.Id == entryId);
                if (found != null) return (ver, found);
            }
            var flat = ver.Entries.FirstOrDefault(e => e.Id == entryId);
            if (flat != null) return (ver, flat);
        }
        return (null, null);
    }

    private Texture2D? ResolveEntryIcon(ChangelogEntryDef entry, int scale)
    {
        int iconScale = Math.Clamp(scale, 2, 3);
        if (string.Equals(entry.IconType, ChangelogIconTypes.Item, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(entry.IconKey))
        {
            if (_app.Data.Database.Sprites.TryGet(BaseVisualIds.ItemsSheet, out var sheet)
                && _app.Textures.GetNamedFrame(sheet, entry.IconKey) is { } frameTex)
                return frameTex;
        }

        if (string.Equals(entry.IconType, ChangelogIconTypes.Mob, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrEmpty(entry.IconKey))
        {
            string spriteId = entry.IconKey.Contains(':') ? entry.IconKey : DataCategories.BasePrefix + entry.IconKey;
            if (_app.Data.Database.Sprites.TryGet(spriteId, out var mobSheet))
            {
                int frame = mobSheet.Animations.TryGetValue(SpriteKeys.Idle, out var anim) && anim.Frames.Count > 0
                    ? anim.Frames[0] : 0;
                return _app.Textures.GetFrame(mobSheet, frame);
            }
        }

        if (!string.IsNullOrEmpty(entry.IconKey)
            && Enum.TryParse<UiIcon>(entry.IconKey.Replace("_", ""), ignoreCase: true, out var uiIcon))
        {
            return PixelUiFactory.GetIcon(uiIcon, iconScale);
        }

        return PixelUiFactory.GetIcon(UiIcon.Changes, iconScale);
    }
}
