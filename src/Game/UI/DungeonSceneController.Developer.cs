using System.Globalization;
using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

public partial class DungeonSceneController
{
    private ColorRect? _developerDialog;
    private WndInfoSelection? _selectionInfo;
    private CenterContainer _developerCenter = null!;
    private Label? _developerBadge;
    private bool _devKeepSpawnerOpen = true;

    /// <summary>背包和快捷栏共用入口，调试操作不提交回合命令。</summary>
    /// <param name="item">当前持有的开发者工具。</param>
    private void UseDeveloperTool(ItemInstance item)
    {
        if (_session.ResolveDeveloperTool(item.Id) is not { } kind || _renderer.IsVisualTimelineBusy) return;
        _input.CancelAutoWalk();
        _input.ClearHeldInputs();
        CloseAllModalsExcept();
        switch (kind)
        {
            case DeveloperTool.Invincibility:
                if (_session.ToggleInvincibility(item.Id)) FinishDeveloperAction();
                break;
            case DeveloperTool.MobSpawner:
            case DeveloperTool.TerrainEditor:
                if (_session.DeveloperSelectionKey(kind) != null)
                    BeginTargeting(item, TargetingActionKind.DeveloperPlacement);
                else OpenDeveloperDialog(item, kind, place: true);
                break;
            case DeveloperTool.ItemSpawner:
                OpenDeveloperDialog(item, kind);
                break;
            case DeveloperTool.Cell:
                BeginTargeting(item, TargetingActionKind.DeveloperCell);
                break;
            case DeveloperTool.Stats:
            case DeveloperTool.Depth:
                OpenDeveloperDialog(item, kind);
                break;
        }
    }

    /// <summary>跳转后丢弃旧路径和长按状态，并让相机立即跟随新位置。</summary>
    /// <param name="relocated">英雄坐标或当前楼层是否发生变化。</param>
    private void FinishDeveloperAction(bool relocated = false) =>
        RefreshAfterDeveloperAction(closeDialog: true, relocated);

    /// <summary>刷新调试结果并存档，支持在连续生成模式下保持主面板打开。</summary>
    /// <param name="closeDialog">是否关闭开发者主面板。</param>
    /// <param name="relocated">英雄坐标或当前楼层是否发生变化。</param>
    private void RefreshAfterDeveloperAction(bool closeDialog, bool relocated = false)
    {
        if (closeDialog) CloseDeveloperDialog();
        if (relocated)
        {
            _input.CancelAutoWalk();
            _input.ClearHeldInputs();
            _camera.SnapToWorld(DungeonRenderer.GridToWorldCenter(_session.Hero.Position));
        }
        _renderer.RefreshDynamicState();
        RefreshHud();
        _app.SaveCurrentSlot();
    }

    private void CloseDeveloperDialog()
    {
        _selectionInfo = null;
        _developerDialog?.Hide();
        _developerDialog?.QueueFree();
        _developerDialog = null;
        UpdateBlockingState();
    }

    private Button DeveloperButton(string text, Action pressed, bool primary = false)
    {
        var button = new Button { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        PixelUiFactory.ApplyButtonChrome(button, primary ? ChromeType.RedButton : ChromeType.GreyButton,
            Math.Clamp(_uiScale, 2, 3), 6, 4);
        button.Pressed += pressed;
        return button;
    }

    private void StylePixelLineEdit(LineEdit input)
    {
        int scale = Math.Clamp(_uiScale, 2, 3);
        input.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 3, 13, 18));
        input.AddThemeColorOverride("font_color", Colors.White);
        input.AddThemeColorOverride("font_placeholder_color", new Color(0.62f, 0.65f, 0.70f));
        var normal = new StyleBoxFlat
        {
            BgColor = new Color(0.14f, 0.15f, 0.18f, 0.95f),
            BorderColor = new Color(0.42f, 0.44f, 0.49f, 1f),
            BorderWidthLeft = 2,
            BorderWidthTop = 2,
            BorderWidthRight = 2,
            BorderWidthBottom = 2,
            ContentMarginLeft = 6,
            ContentMarginRight = 6,
            ContentMarginTop = 3,
            ContentMarginBottom = 3
        };
        var focus = (StyleBoxFlat)normal.Duplicate();
        focus.BorderColor = new Color(0.95f, 0.82f, 0.35f, 1f);
        input.AddThemeStyleboxOverride("normal", normal);
        input.AddThemeStyleboxOverride("focus", focus);
    }

    /// <summary>限制面板内容高度，让新增楼层和小屏设备都能滚动访问，取消按钮始终在滚动区外。</summary>
    /// <param name="item">打开面板的工具，提交时重新校验实例。</param>
    /// <param name="kind">决定配置项的工具类型。</param>
    /// <param name="place">首次从放置操作进入时，选择后直接开始选格。</param>
    private void OpenDeveloperDialog(ItemInstance item, DeveloperTool kind, bool place = false)
    {
        var view = GetViewportRect().Size;
        int chromeScale = Math.Clamp(_uiScale, 2, 3);
        bool isGridTool = kind is DeveloperTool.ItemSpawner or DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor;
        float panelWidth = isGridTool
            ? Math.Clamp(view.X - 32f, 340f, 640f)
            : kind == DeveloperTool.Stats
                ? Math.Clamp(view.X - 32f, 360f, 520f)
                : Math.Clamp(view.X - 32f, 320f, 440f);

        _developerDialog = new ColorRect { Color = new Color(0, 0, 0, 0.68f), Theme = ThemeFactory.GetDefaultTheme() };
        _modalLayer.AddChild(_developerDialog);
        PixelUiFactory.ConfigureFullscreenModal(_developerDialog);
        PixelUiFactory.BindBackdropDismiss(_developerDialog, CloseDeveloperDialog);

        _developerCenter = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _developerDialog.AddChild(_developerCenter);
        _developerCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var panel = new PanelContainer
        {
            CustomMinimumSize = new Vector2(panelWidth, 0),
            MouseFilter = MouseFilterEnum.Stop
        };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
        _developerCenter.AddChild(panel);

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", 6);
        panel.AddChild(body);

        var title = new Label
        {
            Text = _app.Text(item.Def.NameKey),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeColorOverride("font_color", Colors.Gold);
        title.AddThemeFontSizeOverride("font_size", Math.Clamp(chromeScale * 5 + 4, 16, 22));
        title.AddThemeColorOverride("font_outline_color", Colors.Black);
        title.AddThemeConstantOverride("outline_size", 2);
        body.AddChild(title);

        var filters = new VBoxContainer { Visible = isGridTool };
        filters.AddThemeConstantOverride("separation", 6);
        body.AddChild(filters);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        body.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", 6);
        scroll.AddChild(content);

        var error = new Label { Visible = false, Modulate = Colors.Salmon, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        body.AddChild(error);
        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", 6);
        body.AddChild(actions);
        actions.AddChild(DeveloperButton(_app.Text("ui.cancel"), CloseDeveloperDialog));

        if (kind == DeveloperTool.Stats) BuildStatsAndDebugTool(item, content, actions, error);
        else if (kind == DeveloperTool.ItemSpawner) BuildItemSpawner(item, filters, content, error);
        else if (kind is DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor)
            BuildPlacementGrid(item, kind, filters, content, error, place);
        else
            BuildDepthSelector(item, content, error);
        void ResizeScroll()
        {
            float height = Math.Max(80f, GetViewportRect().Size.Y - 190f - (filters.Visible ? filters.GetCombinedMinimumSize().Y : 0f));
            scroll.CustomMinimumSize = new Vector2(0, Math.Min(content.GetCombinedMinimumSize().Y + 8, height));
        }
        content.MinimumSizeChanged += ResizeScroll;
        filters.MinimumSizeChanged += ResizeScroll;
        ResizeScroll();
        UpdateBlockingState();
    }

    private void ShowDeveloperError(Label error, string key)
    {
        error.Text = _app.Text(key);
        error.Visible = true;
    }

    /// <summary>按大区分组构建楼层跳转列表，Boss 层高亮星标。</summary>
    private void BuildDepthSelector(ItemInstance item, VBoxContainer content, Label error)
    {
        int currentDepth = _session.Map.Depth;
        foreach (var region in _session.DeveloperRegions)
        {
            var header = new Label
            {
                Text = $"{_app.Text(region.NameKey)} ({region.MinDepth}–{region.MaxDepth})",
                Modulate = new Color(1f, 0.88f, 0.42f)
            };
            header.AddThemeFontSizeOverride("font_size", 15);
            content.AddChild(header);

            var grid = new GridContainer { Columns = 5 };
            grid.AddThemeConstantOverride("h_separation", 6);
            grid.AddThemeConstantOverride("v_separation", 6);
            content.AddChild(grid);

            for (int d = region.MinDepth; d <= region.MaxDepth; d++)
            {
                int depth = d;
                bool isBoss = region.BossDepth == depth;
                string label = isBoss ? $"{depth} ★" : depth.ToString();
                var button = DeveloperButton(label, () =>
                {
                    if (_session.JumpDeveloper(item.Id, depth)) FinishDeveloperAction(relocated: true);
                    else ShowDeveloperError(error, "dev.invalid_depth");
                });
                if (isBoss)
                {
                    button.AddThemeColorOverride("font_color", Colors.Gold);
                    button.TooltipText = _app.Text(DeveloperUi.BossFloor);
                }
                button.Disabled = depth == currentDepth;
                grid.AddChild(button);
            }
        }
    }

    /// <summary>构建属性编辑、一键调试操作与英雄 Buff 管理双页签面板。</summary>
    /// <param name="item">属性调整器实例。</param>
    /// <param name="content">可滚动的内容容器。</param>
    /// <param name="actions">底部操作栏。</param>
    /// <param name="error">校验错误提示标签。</param>
    private void BuildStatsAndDebugTool(ItemInstance item, VBoxContainer content, HBoxContainer actions, Label error)
    {
        var tabRow = new HBoxContainer();
        tabRow.AddThemeConstantOverride("separation", 6);
        content.AddChild(tabRow);

        var statsPage = new VBoxContainer();
        statsPage.AddThemeConstantOverride("separation", 6);
        content.AddChild(statsPage);

        var buffsPage = new VBoxContainer { Visible = false };
        buffsPage.AddThemeConstantOverride("separation", 6);
        content.AddChild(buffsPage);

        // 页签 1：数值与快捷调试
        var values = _session.ReadDeveloperStats();
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 6);
        statsPage.AddChild(grid);

        LineEdit Field(string key, double value)
        {
            grid.AddChild(new Label { Text = _app.Text(key) });
            var input = new LineEdit
            {
                Text = value.ToString(CultureInfo.InvariantCulture),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SelectAllOnFocus = true
            };
            StylePixelLineEdit(input);
            grid.AddChild(input);
            return input;
        }

        var hp = Field("dev.hp", values.Hp);
        var max = Field("dev.max_hp", values.MaxHp);
        var str = Field("dev.strength", values.Strength);
        var level = Field("dev.level", values.Level);
        var xp = Field("dev.exp", values.Experience);
        var gold = Field("dev.gold", values.Gold);
        var hunger = Field("dev.hunger", values.Hunger);

        var quickValueRow = new HBoxContainer();
        quickValueRow.AddThemeConstantOverride("separation", 6);
        statsPage.AddChild(quickValueRow);
        quickValueRow.AddChild(DeveloperButton(_app.Text("dev.heal"), () => hp.Text = max.Text));
        quickValueRow.AddChild(DeveloperButton(_app.Text(DeveloperUi.FillHunger), () =>
            hunger.Text = _session.DeveloperMaxHunger.ToString(CultureInfo.InvariantCulture)));
        quickValueRow.AddChild(DeveloperButton(_app.Text(DeveloperUi.AddGold), () =>
        {
            int cur = int.TryParse(gold.Text, out int v) ? v : 0;
            gold.Text = Math.Min(9999999, cur + 1000).ToString();
        }));

        var quickDebugRow = new HBoxContainer();
        quickDebugRow.AddThemeConstantOverride("separation", 6);
        statsPage.AddChild(quickDebugRow);
        quickDebugRow.AddChild(DeveloperButton(_app.Text(DeveloperUi.RevealMap), () =>
        {
            if (!_session.RevealDeveloperMap(item.Id)) return;
            AppendLog("$" + DeveloperUi.RevealMapDone);
            RefreshAfterDeveloperAction(closeDialog: false);
        }));
        quickDebugRow.AddChild(DeveloperButton(_app.Text(DeveloperUi.IdentifyAll), () =>
        {
            int count = _session.IdentifyAllDeveloperItems(item.Id);
            if (count < 0) return;
            AppendLog("$" + DeveloperUi.IdentifyAllDone, new { count });
            RefreshAfterDeveloperAction(closeDialog: false);
        }));
        quickDebugRow.AddChild(DeveloperButton(_app.Text(DeveloperUi.ClearMobs), () =>
        {
            int count = _session.ClearDeveloperMobs(item.Id);
            if (count < 0) return;
            AppendLog("$" + DeveloperUi.ClearMobsDone, new { count });
            RefreshAfterDeveloperAction(closeDialog: false);
        }));

        var confirmBtn = DeveloperButton(_app.Text("ui.confirm"), () =>
        {
            if (!int.TryParse(hp.Text, out int h) || !int.TryParse(max.Text, out int m)
                || !int.TryParse(str.Text, out int s) || !int.TryParse(level.Text, out int l)
                || !int.TryParse(xp.Text, out int x) || !int.TryParse(gold.Text, out int g)
                || !double.TryParse(hunger.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double food)
                || !double.IsFinite(food))
            {
                ShowDeveloperError(error, "dev.invalid_number");
                return;
            }
            if (_session.EditDeveloperStats(item.Id, new(h, m, s, l, x, g, food))) FinishDeveloperAction();
            else ShowDeveloperError(error, "dev.no_space");
        }, primary: true);
        actions.AddChild(confirmBtn);

        // 页签 2：Buff 增删管理
        var activeTitle = new Label
        {
            Text = _app.Text(DeveloperUi.ActiveBuffs),
            Modulate = new Color(1f, 0.88f, 0.42f)
        };
        buffsPage.AddChild(activeTitle);

        var activeList = new VBoxContainer();
        activeList.AddThemeConstantOverride("separation", 4);
        buffsPage.AddChild(activeList);

        void RebuildActiveBuffs()
        {
            foreach (Node child in activeList.GetChildren())
            {
                activeList.RemoveChild(child);
                child.QueueFree();
            }

            if (_session.Hero.Buffs.Count == 0)
            {
                activeList.AddChild(new Label
                {
                    Text = _app.Text(DeveloperUi.NoActiveBuffs),
                    Modulate = new Color(0.68f, 0.70f, 0.75f)
                });
                return;
            }

            foreach (var buff in _session.Hero.Buffs)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", 6);
                activeList.AddChild(row);

                var tex = PixelUiFactory.GetBuffIcon(buff, large: false, scale: 1);
                if (tex != null)
                {
                    row.AddChild(new TextureRect
                    {
                        Texture = tex,
                        CustomMinimumSize = new Vector2(18f, 18f),
                        ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                        StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
                        TextureFilter = TextureFilterEnum.Nearest
                    });
                }

                string remain = buff.Remaining > 0
                    ? _app.Text("ui.buff_info.remaining", new Dictionary<string, object?> { ["turns"] = buff.Remaining })
                    : _app.Text("ui.buff_info.permanent");
                var lbl = new Label
                {
                    Text = $"{_app.Text(buff.Def.NameKey)} · {remain}",
                    SizeFlagsHorizontal = SizeFlags.ExpandFill,
                    Modulate = buff.Def.IsNegative ? new Color(1f, 0.62f, 0.62f) : Colors.White
                };
                row.AddChild(lbl);

                string instId = buff.Id;
                string nameKey = buff.Def.NameKey;
                var removeBtn = DeveloperButton(_app.Text(DeveloperUi.Remove), () =>
                {
                    if (!_session.RemoveDeveloperBuff(item.Id, instId)) return;
                    AppendLog("$" + DeveloperUi.BuffRemoved, new { name = $"${nameKey}" });
                    RebuildActiveBuffs();
                    RefreshAfterDeveloperAction(closeDialog: false);
                }, primary: true);
                removeBtn.SizeFlagsHorizontal = SizeFlags.ShrinkEnd;
                removeBtn.CustomMinimumSize = new Vector2(64f, 0f);
                row.AddChild(removeBtn);
            }
        }

        var buffSearchRow = new HBoxContainer();
        buffSearchRow.AddThemeConstantOverride("separation", 6);
        buffsPage.AddChild(buffSearchRow);

        var buffSearch = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.SearchPlaceholder),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        StylePixelLineEdit(buffSearch);
        buffSearchRow.AddChild(buffSearch);

        var buffDuration = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.BuffDuration),
            CustomMinimumSize = new Vector2(150f, 0f),
            SelectAllOnFocus = true
        };
        StylePixelLineEdit(buffDuration);
        buffSearchRow.AddChild(buffDuration);

        var buffFlow = new HFlowContainer();
        buffFlow.AddThemeConstantOverride("h_separation", 4);
        buffFlow.AddThemeConstantOverride("v_separation", 4);
        buffsPage.AddChild(buffFlow);

        var allBuffs = _session.Database.Buffs.OrderBy(b => b.IsNegative).ThenBy(b => b.Id, StringComparer.Ordinal).ToArray();
        void PopulateBuffDefs()
        {
            foreach (Node child in buffFlow.GetChildren())
            {
                buffFlow.RemoveChild(child);
                child.QueueFree();
            }

            string q = buffSearch.Text.Trim();
            foreach (var def in allBuffs)
            {
                string locName = _app.Text(def.NameKey);
                if (!string.IsNullOrEmpty(q)
                    && !locName.Contains(q, StringComparison.OrdinalIgnoreCase)
                    && !def.Id.Contains(q, StringComparison.OrdinalIgnoreCase))
                    continue;

                var btn = new Button
                {
                    Text = locName,
                    Icon = PixelUiFactory.GetBuffIcon(def, large: false, scale: 1),
                    TooltipText = def.Id,
                    FocusMode = FocusModeEnum.None
                };
                btn.AddThemeFontSizeOverride("font_size", 13);
                PixelUiFactory.ApplyButtonChrome(btn, ChromeType.GreyButton, 2, 6, 3);
                btn.AddThemeColorOverride("font_color", def.IsNegative ? new Color(1f, 0.72f, 0.72f) : Colors.White);
                btn.Pressed += () =>
                {
                    error.Visible = false;
                    int? duration = null;
                    string rawDur = buffDuration.Text.Trim();
                    if (!string.IsNullOrEmpty(rawDur))
                    {
                        if (!int.TryParse(rawDur, out int parsed))
                        {
                            ShowDeveloperError(error, "dev.invalid_number");
                            return;
                        }
                        duration = parsed;
                    }
                    if (!_session.ApplyDeveloperBuff(item.Id, def.Id, duration)) return;
                    AppendLog("$" + DeveloperUi.BuffApplied, new { name = $"${def.NameKey}" });
                    RebuildActiveBuffs();
                    RefreshAfterDeveloperAction(closeDialog: false);
                };
                buffFlow.AddChild(btn);
            }
        }

        buffSearch.TextChanged += _ => PopulateBuffDefs();
        RebuildActiveBuffs();
        PopulateBuffDefs();

        // 页签切换
        bool showingStats = true;
        var statsTabBtn = new Button { Text = _app.Text(DeveloperUi.TabStats), SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        var buffsTabBtn = new Button { Text = _app.Text(DeveloperUi.TabBuffs), SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        tabRow.AddChild(statsTabBtn);
        tabRow.AddChild(buffsTabBtn);

        void ApplyTabs()
        {
            error.Visible = false;
            statsPage.Visible = showingStats;
            buffsPage.Visible = !showingStats;
            confirmBtn.Visible = showingStats;
            int scale = Math.Clamp(_uiScale, 2, 3);
            PixelUiFactory.ApplyButtonChrome(statsTabBtn, showingStats ? ChromeType.RedButton : ChromeType.GreyButton, scale, 6, 4);
            PixelUiFactory.ApplyButtonChrome(buffsTabBtn, !showingStats ? ChromeType.RedButton : ChromeType.GreyButton, scale, 6, 4);
            statsTabBtn.AddThemeColorOverride("font_color", showingStats ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            buffsTabBtn.AddThemeColorOverride("font_color", !showingStats ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            if (!showingStats) RebuildActiveBuffs();
        }

        statsTabBtn.Pressed += () => { showingStats = true; ApplyTabs(); };
        buffsTabBtn.Pressed += () => { showingStats = false; ApplyTabs(); };
        ApplyTabs();
    }
}
