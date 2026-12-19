using System.Globalization;
using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

public partial class DungeonSceneController
{
    private enum DevStatsTab { Hero, Buffs, World }

    internal readonly record struct DevUiMetrics(
        Vector2 View,
        int Scale,
        bool Landscape,
        int ChromeScale,
        int TitleFontSize,
        int BodyFontSize,
        int ChipFontSize,
        int ButtonPadX,
        int ButtonPadY,
        int ChipPadX,
        int ChipPadY,
        int CheckScale,
        float MinButtonHeight,
        float MinChipHeight,
        float MinInputHeight,
        int Spacing);

    private ColorRect? _developerDialog;
    private WndInfoSelection? _selectionInfo;
    private CenterContainer _developerCenter = null!;
    private Label? _developerBadge;
    private bool _devKeepSpawnerOpen = true;
    private DevStatsTab _devStatsTab = DevStatsTab.Hero;
    private string? _devItemCategory;
    private TerrainFilterCategory? _devTerrainCategory;

    /// <summary>根据当前坐标系视口与界面倍率计算开发者窗口统一的像素与字号指标。</summary>
    /// <param name="host">用于获取当前局部布局倍率的宿主演示控件。</param>
    /// <returns>涵盖桌面与移动端触控尺寸的开发者 UI 指标。</returns>
    internal static DevUiMetrics ComputeDevUiMetrics(Control host)
    {
        var (view, scale) = PixelUiFactory.LocalLayout(host);
        bool landscape = PixelUiFactory.IsLandscape(view);
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool android = GamePlatform.IsAndroid;
        int titleFont = android ? Math.Clamp(scale * 6 + 4, 22, 30) : Math.Clamp(scale * 5 + 4, 16, 24);
        int bodyFont = android ? Math.Clamp(scale * 5 + 2, 18, 26) : Math.Clamp(scale * 4 + 4, 14, 20);
        int chipFont = android ? Math.Clamp(scale * 4 + 3, 16, 22) : Math.Clamp(scale * 3 + 6, 13, 18);
        int buttonPadX = Math.Max(6, scale * 3);
        int buttonPadY = Math.Max(4, scale * 2);
        int chipPadX = Math.Max(6, scale * 2 + 2);
        int chipPadY = Math.Max(3, scale + 2);
        int checkScale = Math.Clamp(scale, 2, android ? 4 : 3);
        float minBtnH = android ? MathF.Max(44f, scale * 12f) : MathF.Max(30f, scale * 10f);
        float minChipH = android ? MathF.Max(38f, scale * 10f) : MathF.Max(26f, scale * 8f);
        float minInputH = android ? MathF.Max(44f, scale * 12f) : MathF.Max(32f, scale * 10f);
        int spacing = Math.Max(6, scale * 2);
        return new(view, scale, landscape, chromeScale, titleFont, bodyFont, chipFont,
            buttonPadX, buttonPadY, chipPadX, chipPadY, checkScale, minBtnH, minChipH, minInputH, spacing);
    }

    internal static void StyleDevButton(Button button, DevUiMetrics m, bool primary = false)
    {
        PixelUiFactory.ApplyButtonChrome(button, primary ? ChromeType.RedButton : ChromeType.GreyButton,
            m.ChromeScale, m.ButtonPadX, m.ButtonPadY);
        button.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        var min = button.CustomMinimumSize;
        button.CustomMinimumSize = new Vector2(min.X, MathF.Max(min.Y, m.MinButtonHeight));
    }

    internal static void StyleDevChipButton(
        Button button,
        DevUiMetrics m,
        bool active,
        Color? activeText = null,
        Color? normalText = null)
    {
        PixelUiFactory.ApplyButtonChrome(button, active ? ChromeType.RedButton : ChromeType.GreyButton,
            m.ChromeScale, m.ChipPadX, m.ChipPadY);
        button.AddThemeFontSizeOverride("font_size", m.ChipFontSize);
        button.AddThemeColorOverride("font_color",
            active ? activeText ?? new Color(1f, 0.94f, 0.45f) : normalText ?? Colors.White);
        var min = button.CustomMinimumSize;
        button.CustomMinimumSize = new Vector2(min.X, MathF.Max(min.Y, m.MinChipHeight));
    }

    internal static void StylePixelLineEdit(LineEdit input, DevUiMetrics m)
    {
        int border = Math.Max(2, m.ChromeScale);
        input.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        input.AddThemeColorOverride("font_color", Colors.White);
        input.AddThemeColorOverride("font_placeholder_color", new Color(0.62f, 0.65f, 0.70f));
        var normal = new StyleBoxFlat
        {
            BgColor = new Color(0.14f, 0.15f, 0.18f, 0.95f),
            BorderColor = new Color(0.42f, 0.44f, 0.49f, 1f),
            BorderWidthLeft = border,
            BorderWidthTop = border,
            BorderWidthRight = border,
            BorderWidthBottom = border,
            ContentMarginLeft = m.ChipPadX,
            ContentMarginRight = m.ChipPadX,
            ContentMarginTop = Math.Max(4, m.Scale),
            ContentMarginBottom = Math.Max(4, m.Scale)
        };
        var focus = (StyleBoxFlat)normal.Duplicate();
        focus.BorderColor = new Color(0.95f, 0.82f, 0.35f, 1f);
        input.AddThemeStyleboxOverride("normal", normal);
        input.AddThemeStyleboxOverride("focus", focus);
        var min = input.CustomMinimumSize;
        input.CustomMinimumSize = new Vector2(min.X, MathF.Max(min.Y, m.MinInputHeight));
    }

    /// <summary>按可用宽度与当前 UI 倍率计算网格列数、槽位尺寸与整数精灵缩放。</summary>
    /// <param name="availableWidth">网格所在滚动区实际可用宽度。</param>
    /// <param name="m">当前开发者面板布局指标。</param>
    /// <param name="separation">网格槽位间距。</param>
    /// <returns>列数、单个槽位像素边长及精灵整倍缩放。</returns>
    internal static (int Columns, int CellSize, int IconScale) ComputeGridLayout(
        float availableWidth,
        DevUiMetrics m,
        int separation)
    {
        float safeWidth = MathF.Max(140f, availableWidth);
        float targetCell = (m.Landscape ? 24f : 22f) * m.Scale;
        int cols = Math.Max(1, (int)MathF.Floor((safeWidth + separation) / (targetCell + separation)));
        int minCols = safeWidth >= 220f ? 4 : 3;
        int cellSize;
        if (cols < minCols)
        {
            cols = minCols;
            cellSize = Math.Max(36, (int)MathF.Floor((safeWidth - (cols - 1) * separation) / cols));
        }
        else
        {
            cellSize = Math.Max(36, (int)MathF.Round(targetCell));
        }

        int maxSpriteScale = Math.Clamp(m.Scale, 2, 4);
        int iconScale = 1;
        for (int s = maxSpriteScale; s >= 2; s--)
        {
            if (16 * s + 6 <= cellSize)
            {
                iconScale = s;
                break;
            }
        }
        return (cols, cellSize, iconScale);
    }

    private static float ComputeDevPanelWidth(DeveloperTool kind, DevUiMetrics m)
    {
        float maxW = MathF.Max(280f, m.View.X * 0.92f);
        float desired = kind switch
        {
            DeveloperTool.ItemSpawner or DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor =>
                MathF.Max(340f, (m.Landscape ? 225f : 168f) * m.Scale),
            DeveloperTool.Stats =>
                MathF.Max(340f, (m.Landscape ? 195f : 164f) * m.Scale),
            _ =>
                MathF.Max(300f, (m.Landscape ? 168f : 154f) * m.Scale)
        };
        return MathF.Min(maxW, desired);
    }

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

    private Button DeveloperButton(string text, Action pressed, DevUiMetrics m, bool primary = false)
    {
        var button = new Button { Text = text, SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        StyleDevButton(button, m, primary);
        button.Pressed += pressed;
        return button;
    }

    /// <summary>限制面板宽高并响应视口尺寸变化，取消按钮始终固定在滚动区外。</summary>
    /// <param name="item">打开面板的工具，提交时重新校验实例。</param>
    /// <param name="kind">决定配置项的工具类型。</param>
    /// <param name="place">首次从放置操作进入时，选择后直接开始选格。</param>
    private void OpenDeveloperDialog(ItemInstance item, DeveloperTool kind, bool place = false)
    {
        _developerDialog = new ColorRect { Color = new Color(0, 0, 0, 0.68f), Theme = ThemeFactory.GetDefaultTheme() };
        _modalLayer.AddChild(_developerDialog);
        PixelUiFactory.ConfigureFullscreenModal(_developerDialog);
        PixelUiFactory.BindBackdropDismiss(_developerDialog, CloseDeveloperDialog);

        var m = ComputeDevUiMetrics(_developerDialog);
        bool isGridTool = kind is DeveloperTool.ItemSpawner or DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor;

        _developerCenter = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        _developerDialog.AddChild(_developerCenter);
        _developerCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _developerCenter.AddChild(panel);

        var body = new VBoxContainer();
        body.AddThemeConstantOverride("separation", m.Spacing);
        panel.AddChild(body);

        var title = new Label
        {
            Text = _app.Text(item.Def.NameKey),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeColorOverride("font_color", Colors.Gold);
        title.AddThemeFontSizeOverride("font_size", m.TitleFontSize);
        title.AddThemeColorOverride("font_outline_color", Colors.Black);
        title.AddThemeConstantOverride("outline_size", Math.Max(2, m.ChromeScale));
        body.AddChild(title);

        var filters = new VBoxContainer { Visible = isGridTool };
        filters.AddThemeConstantOverride("separation", m.Spacing);
        body.AddChild(filters);

        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        body.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        content.AddThemeConstantOverride("separation", m.Spacing);
        scroll.AddChild(content);

        var error = new Label { Visible = false, Modulate = Colors.Salmon, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        error.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        body.AddChild(error);

        var actions = new HBoxContainer();
        actions.AddThemeConstantOverride("separation", m.Spacing);
        body.AddChild(actions);
        actions.AddChild(DeveloperButton(_app.Text("ui.cancel"), CloseDeveloperDialog, m));

        void ResetScroll() => scroll.ScrollVertical = 0;

        if (kind == DeveloperTool.Stats) BuildStatsAndDebugTool(item, content, actions, error, m, ResetScroll);
        else if (kind == DeveloperTool.ItemSpawner) BuildItemSpawner(item, filters, content, error, m, ResetScroll);
        else if (kind is DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor)
            BuildPlacementGrid(item, kind, filters, content, error, place, m, ResetScroll);
        else
            BuildDepthSelector(item, content, error, m);

        int lastChromeScale = -1;
        bool layoutQueued = false;
        bool applyingLayout = false;

        void ApplyPanelLayout()
        {
            if (applyingLayout || !IsInstanceValid(_developerDialog) || !IsInstanceValid(panel)) return;
            applyingLayout = true;
            try
            {
                var cur = ComputeDevUiMetrics(_developerDialog);
                float panelWidth = ComputeDevPanelWidth(kind, cur);
                if (!Mathf.IsEqualApprox(panel.CustomMinimumSize.X, panelWidth))
                    panel.CustomMinimumSize = new Vector2(panelWidth, 0f);
                if (cur.ChromeScale != lastChromeScale)
                {
                    lastChromeScale = cur.ChromeScale;
                    panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, cur.ChromeScale));
                }

                var (_, topPad, _, bottomPad) = PixelUiFactory.GetChromeMargins(ChromeType.Window, cur.ChromeScale);
                float maxPanelH = cur.View.Y * 0.88f;
                int visibleSections = 3 + (filters.Visible ? 1 : 0) + (error.Visible ? 1 : 0);
                float chromeAndFixed = topPad + bottomPad
                    + title.GetCombinedMinimumSize().Y
                    + (filters.Visible ? filters.GetCombinedMinimumSize().Y : 0f)
                    + (error.Visible ? error.GetCombinedMinimumSize().Y : 0f)
                    + actions.GetCombinedMinimumSize().Y
                    + cur.Spacing * Math.Max(0, visibleSections - 1);
                float availScrollH = MathF.Max(100f, maxPanelH - chromeAndFixed);
                float targetScrollH = isGridTool
                    ? availScrollH
                    : MathF.Min(content.GetCombinedMinimumSize().Y + 8f, availScrollH);
                if (MathF.Abs(scroll.CustomMinimumSize.Y - targetScrollH) > 0.5f)
                    scroll.CustomMinimumSize = new Vector2(0f, targetScrollH);
            }
            finally
            {
                applyingLayout = false;
            }
        }

        void RequestPanelLayout()
        {
            if (layoutQueued || applyingLayout || !IsInstanceValid(_developerDialog)) return;
            layoutQueued = true;
            Callable.From(() =>
            {
                layoutQueued = false;
                ApplyPanelLayout();
            }).CallDeferred();
        }

        var vp = _developerDialog.GetViewport();
        if (vp != null) vp.SizeChanged += RequestPanelLayout;
        _app.Settings.Changed += RequestPanelLayout;
        _developerDialog.TreeExiting += () =>
        {
            if (vp != null && IsInstanceValid(vp)) vp.SizeChanged -= RequestPanelLayout;
            _app.Settings.Changed -= RequestPanelLayout;
        };
        content.MinimumSizeChanged += RequestPanelLayout;
        filters.MinimumSizeChanged += RequestPanelLayout;
        filters.Resized += RequestPanelLayout;
        error.MinimumSizeChanged += RequestPanelLayout;
        ApplyPanelLayout();
        RequestPanelLayout();
        UpdateBlockingState();
    }

    private void ShowDeveloperError(Label error, string key)
    {
        error.Text = _app.Text(key);
        error.Visible = true;
    }

    /// <summary>按大区分组构建楼层跳转列表，Boss 层高亮星标。</summary>
    private void BuildDepthSelector(ItemInstance item, VBoxContainer content, Label error, DevUiMetrics m)
    {
        int currentDepth = _session.Map.Depth;
        foreach (var region in _session.DeveloperRegions)
        {
            var header = new Label
            {
                Text = $"{_app.Text(region.NameKey)} ({region.MinDepth}–{region.MaxDepth})",
                Modulate = new Color(1f, 0.88f, 0.42f)
            };
            header.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
            content.AddChild(header);

            var grid = new GridContainer { Columns = 5 };
            grid.AddThemeConstantOverride("h_separation", m.Spacing);
            grid.AddThemeConstantOverride("v_separation", m.Spacing);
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
                }, m);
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

    /// <summary>构建「角色 / Buff / 世界」三页签属性与全局调试面板。</summary>
    /// <param name="item">属性调整器实例。</param>
    /// <param name="content">可滚动的内容容器。</param>
    /// <param name="actions">底部操作栏。</param>
    /// <param name="error">校验错误提示标签。</param>
    /// <param name="m">统一后的像素与字号布局指标。</param>
    /// <param name="resetScroll">切换页签或筛选条件时将外层滚动区归零的回调。</param>
    private void BuildStatsAndDebugTool(
        ItemInstance item,
        VBoxContainer content,
        HBoxContainer actions,
        Label error,
        DevUiMetrics m,
        Action resetScroll)
    {
        var tabRow = new HBoxContainer();
        tabRow.AddThemeConstantOverride("separation", m.Spacing);
        content.AddChild(tabRow);

        var heroPage = new VBoxContainer();
        heroPage.AddThemeConstantOverride("separation", m.Spacing);
        content.AddChild(heroPage);

        var buffsPage = new VBoxContainer { Visible = false };
        buffsPage.AddThemeConstantOverride("separation", m.Spacing);
        content.AddChild(buffsPage);

        var worldPage = new VBoxContainer { Visible = false };
        worldPage.AddThemeConstantOverride("separation", m.Spacing);
        content.AddChild(worldPage);

        // 页签 1：角色属性与快捷操作
        var values = _session.ReadDeveloperStats();
        var grid = new GridContainer { Columns = 2 };
        grid.AddThemeConstantOverride("h_separation", Math.Max(8, m.Spacing));
        grid.AddThemeConstantOverride("v_separation", m.Spacing);
        heroPage.AddChild(grid);

        LineEdit Field(string key, double value)
        {
            var lbl = new Label
            {
                Text = _app.Text(key),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                VerticalAlignment = VerticalAlignment.Center
            };
            lbl.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
            grid.AddChild(lbl);
            var input = new LineEdit
            {
                Text = value.ToString(CultureInfo.InvariantCulture),
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SelectAllOnFocus = true
            };
            StylePixelLineEdit(input, m);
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
        var alchemy = Field(DeveloperUi.AlchemyEnergy, values.AlchemyEnergy);

        void SyncHeroFields()
        {
            var cur = _session.ReadDeveloperStats();
            hp.Text = cur.Hp.ToString(CultureInfo.InvariantCulture);
            max.Text = cur.MaxHp.ToString(CultureInfo.InvariantCulture);
            str.Text = cur.Strength.ToString(CultureInfo.InvariantCulture);
            level.Text = cur.Level.ToString(CultureInfo.InvariantCulture);
            xp.Text = cur.Experience.ToString(CultureInfo.InvariantCulture);
            gold.Text = cur.Gold.ToString(CultureInfo.InvariantCulture);
            hunger.Text = cur.Hunger.ToString(CultureInfo.InvariantCulture);
            alchemy.Text = cur.AlchemyEnergy.ToString(CultureInfo.InvariantCulture);
        }

        var quickHeroFlow = new HFlowContainer();
        quickHeroFlow.AddThemeConstantOverride("h_separation", m.Spacing);
        quickHeroFlow.AddThemeConstantOverride("v_separation", m.Spacing);
        heroPage.AddChild(quickHeroFlow);

        void AddHeroQuickButton(string textKey, Action pressed)
        {
            var btn = new Button { Text = _app.Text(textKey), FocusMode = FocusModeEnum.None };
            StyleDevChipButton(btn, m, active: false);
            btn.Pressed += pressed;
            quickHeroFlow.AddChild(btn);
        }

        AddHeroQuickButton("dev.heal", () => hp.Text = max.Text);
        AddHeroQuickButton(DeveloperUi.FillHunger, () =>
            hunger.Text = _session.DeveloperMaxHunger.ToString(CultureInfo.InvariantCulture));
        AddHeroQuickButton(DeveloperUi.AddGold, () =>
        {
            int cur = int.TryParse(gold.Text, out int v) ? v : 0;
            gold.Text = Math.Min(9999999, cur + 1000).ToString();
        });
        AddHeroQuickButton(DeveloperUi.RechargeAll, () =>
        {
            int count = _session.RechargeAllDeveloperItems(item.Id);
            if (count < 0) return;
            AppendLog("$" + DeveloperUi.RechargeAllDone, new { count });
            RefreshAfterDeveloperAction(closeDialog: false);
        });
        AddHeroQuickButton(DeveloperUi.LevelUp, () =>
        {
            if (!_session.LevelUpDeveloperHero(item.Id)) return;
            SyncHeroFields();
            AppendLog("$" + DeveloperUi.LevelUpDone, new { level = _session.Hero.Level });
            RefreshAfterDeveloperAction(closeDialog: false);
        });

        var confirmBtn = DeveloperButton(_app.Text("ui.confirm"), () =>
        {
            if (!int.TryParse(hp.Text, out int h) || !int.TryParse(max.Text, out int mHp)
                || !int.TryParse(str.Text, out int s) || !int.TryParse(level.Text, out int l)
                || !int.TryParse(xp.Text, out int x) || !int.TryParse(gold.Text, out int g)
                || !int.TryParse(alchemy.Text, out int energy)
                || !double.TryParse(hunger.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out double food)
                || !double.IsFinite(food))
            {
                ShowDeveloperError(error, "dev.invalid_number");
                return;
            }
            if (_session.EditDeveloperStats(item.Id, new(h, mHp, s, l, x, g, food, energy))) FinishDeveloperAction();
            else ShowDeveloperError(error, "dev.no_space");
        }, m, primary: true);
        actions.AddChild(confirmBtn);

        // 页签 2：Buff 增删与清除负面
        var activeHeaderRow = new HBoxContainer();
        activeHeaderRow.AddThemeConstantOverride("separation", m.Spacing);
        buffsPage.AddChild(activeHeaderRow);

        var activeTitle = new Label
        {
            Text = _app.Text(DeveloperUi.ActiveBuffs),
            Modulate = new Color(1f, 0.88f, 0.42f),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        activeTitle.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        activeHeaderRow.AddChild(activeTitle);

        var clearNegBtn = new Button { Text = _app.Text(DeveloperUi.ClearNegBuffs), FocusMode = FocusModeEnum.None };
        StyleDevChipButton(clearNegBtn, m, active: true);
        activeHeaderRow.AddChild(clearNegBtn);

        var activeList = new VBoxContainer();
        activeList.AddThemeConstantOverride("separation", Math.Max(4, m.Scale));
        buffsPage.AddChild(activeList);

        void RebuildActiveBuffs()
        {
            foreach (Node child in activeList.GetChildren())
            {
                activeList.RemoveChild(child);
                child.QueueFree();
            }

            clearNegBtn.Disabled = !_session.Hero.Buffs.Any(b => b.Def.IsNegative);

            if (_session.Hero.Buffs.Count == 0)
            {
                var empty = new Label
                {
                    Text = _app.Text(DeveloperUi.NoActiveBuffs),
                    Modulate = new Color(0.68f, 0.70f, 0.75f)
                };
                empty.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
                activeList.AddChild(empty);
                return;
            }

            int buffIconScale = Math.Clamp(m.Scale / 2, 1, 2);
            float buffIconBox = MathF.Max(20f, m.Scale * 6f);
            foreach (var buff in _session.Hero.Buffs)
            {
                var row = new HBoxContainer();
                row.AddThemeConstantOverride("separation", m.Spacing);
                activeList.AddChild(row);

                var tex = PixelUiFactory.GetBuffIcon(buff, large: false, scale: buffIconScale);
                if (tex != null)
                {
                    row.AddChild(new TextureRect
                    {
                        Texture = tex,
                        CustomMinimumSize = new Vector2(buffIconBox, buffIconBox),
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
                    VerticalAlignment = VerticalAlignment.Center,
                    AutowrapMode = TextServer.AutowrapMode.WordSmart,
                    Modulate = buff.Def.IsNegative ? new Color(1f, 0.62f, 0.62f) : Colors.White
                };
                lbl.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
                row.AddChild(lbl);

                string instId = buff.Id;
                string nameKey = buff.Def.NameKey;
                var removeBtn = new Button { Text = _app.Text(DeveloperUi.Remove), FocusMode = FocusModeEnum.None };
                StyleDevChipButton(removeBtn, m, active: true);
                removeBtn.Pressed += () =>
                {
                    if (!_session.RemoveDeveloperBuff(item.Id, instId)) return;
                    AppendLog("$" + DeveloperUi.BuffRemoved, new { name = $"${nameKey}" });
                    RebuildActiveBuffs();
                    RefreshAfterDeveloperAction(closeDialog: false);
                };
                row.AddChild(removeBtn);
            }
        }

        clearNegBtn.Pressed += () =>
        {
            int count = _session.ClearNegativeDeveloperBuffs(item.Id);
            if (count < 0) return;
            AppendLog("$" + DeveloperUi.ClearNegBuffsDone, new { count });
            RebuildActiveBuffs();
            RefreshAfterDeveloperAction(closeDialog: false);
        };

        var buffFilterContainer = m.Landscape ? (BoxContainer)new HBoxContainer() : new VBoxContainer();
        buffFilterContainer.AddThemeConstantOverride("separation", m.Spacing);
        buffsPage.AddChild(buffFilterContainer);

        var buffSearch = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.SearchPlaceholder),
            ClearButtonEnabled = true,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        StylePixelLineEdit(buffSearch, m);
        buffFilterContainer.AddChild(buffSearch);

        var buffDuration = new LineEdit
        {
            PlaceholderText = _app.Text(DeveloperUi.BuffDuration),
            CustomMinimumSize = new Vector2(m.Landscape ? m.Scale * 55f : 0f, 0f),
            SizeFlagsHorizontal = m.Landscape ? SizeFlags.ShrinkEnd : SizeFlags.ExpandFill,
            SelectAllOnFocus = true
        };
        StylePixelLineEdit(buffDuration, m);
        buffFilterContainer.AddChild(buffDuration);

        var buffFlow = new HFlowContainer();
        buffFlow.AddThemeConstantOverride("h_separation", Math.Max(4, m.Scale));
        buffFlow.AddThemeConstantOverride("v_separation", Math.Max(4, m.Scale));
        buffsPage.AddChild(buffFlow);

        var allBuffs = _session.Database.Buffs.OrderBy(b => b.IsNegative).ThenBy(b => b.Id, StringComparer.Ordinal).ToArray();
        int chipIconScale = Math.Clamp(m.Scale / 2, 1, 2);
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
                    Icon = PixelUiFactory.GetBuffIcon(def, large: false, scale: chipIconScale),
                    TooltipText = def.Id,
                    FocusMode = FocusModeEnum.None
                };
                StyleDevChipButton(btn, m, active: false,
                    normalText: def.IsNegative ? new Color(1f, 0.72f, 0.72f) : Colors.White);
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

        buffSearch.TextChanged += _ =>
        {
            resetScroll();
            PopulateBuffDefs();
        };
        RebuildActiveBuffs();
        PopulateBuffDefs();

        // 页签 3：世界、种子与楼层工具
        var seedRow = new HBoxContainer();
        seedRow.AddThemeConstantOverride("separation", m.Spacing);
        worldPage.AddChild(seedRow);

        string seedCode = DungeonSeed.FormatAnySeed(_session.Seed);
        var seedLabel = new Label
        {
            Text = _app.Text(DeveloperUi.Seed, new Dictionary<string, object?> { ["seed"] = seedCode }),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            VerticalAlignment = VerticalAlignment.Center
        };
        seedLabel.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        seedLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.42f));
        seedRow.AddChild(seedLabel);

        var copySeedBtn = new Button { Text = _app.Text(DeveloperUi.CopySeed), FocusMode = FocusModeEnum.None };
        StyleDevChipButton(copySeedBtn, m, active: false);
        copySeedBtn.Pressed += () =>
        {
            string code = DungeonSeed.FormatAnySeed(_session.Seed);
            DisplayServer.ClipboardSet(code);
            AppendLog("$" + DeveloperUi.SeedCopied, new { seed = code });
        };
        seedRow.AddChild(copySeedBtn);

        var worldSummary = new Label
        {
            AutowrapMode = TextServer.AutowrapMode.WordSmart,
            Modulate = new Color(0.84f, 0.86f, 0.90f)
        };
        worldSummary.AddThemeFontSizeOverride("font_size", m.ChipFontSize);
        worldPage.AddChild(worldSummary);

        var worldGrid = new GridContainer { Columns = 2 };
        worldGrid.AddThemeConstantOverride("h_separation", m.Spacing);
        worldGrid.AddThemeConstantOverride("v_separation", m.Spacing);
        worldPage.AddChild(worldGrid);

        Button? unlockExitBtn = null;
        void RefreshWorldSummary()
        {
            var pos = _session.Hero.Position;
            worldSummary.Text = _app.Text(DeveloperUi.WorldSummary, new Dictionary<string, object?>
            {
                ["region"] = _app.Text(_session.Region.NameKey),
                ["depth"] = _session.Map.Depth,
                ["x"] = pos.X,
                ["y"] = pos.Y,
                ["mobs"] = _session.Mobs.Count,
                ["items"] = _session.Map.GroundItems.Count
            });
            if (unlockExitBtn != null)
                unlockExitBtn.Disabled = !_session.Map.IsExitLocked;
        }

        worldGrid.AddChild(DeveloperButton(_app.Text(DeveloperUi.RevealMap), () =>
        {
            if (!_session.RevealDeveloperMap(item.Id)) return;
            AppendLog("$" + DeveloperUi.RevealMapDone);
            RefreshAfterDeveloperAction(closeDialog: false);
        }, m));

        worldGrid.AddChild(DeveloperButton(_app.Text(DeveloperUi.RevealSecrets), () =>
        {
            int count = _session.RevealDeveloperSecrets(item.Id);
            if (count < 0) return;
            _renderer.RebuildFloor();
            AppendLog("$" + DeveloperUi.RevealSecretsDone, new { count });
            RefreshAfterDeveloperAction(closeDialog: false);
        }, m));

        unlockExitBtn = DeveloperButton(_app.Text(DeveloperUi.UnlockExit), () =>
        {
            if (!_session.UnlockDeveloperExit(item.Id))
            {
                AppendLog("$" + DeveloperUi.ExitAlreadyUnlocked);
                RefreshWorldSummary();
                return;
            }
            _renderer.RebuildFloor();
            AppendLog("$" + DeveloperUi.UnlockExitDone);
            RefreshWorldSummary();
            RefreshAfterDeveloperAction(closeDialog: false);
        }, m);
        worldGrid.AddChild(unlockExitBtn);

        worldGrid.AddChild(DeveloperButton(_app.Text(DeveloperUi.IdentifyAll), () =>
        {
            int count = _session.IdentifyAllDeveloperItems(item.Id);
            if (count < 0) return;
            AppendLog("$" + DeveloperUi.IdentifyAllDone, new { count });
            RefreshAfterDeveloperAction(closeDialog: false);
        }, m));

        worldGrid.AddChild(DeveloperButton(_app.Text(DeveloperUi.ClearMobs), () =>
        {
            int count = _session.ClearDeveloperMobs(item.Id);
            if (count < 0) return;
            AppendLog("$" + DeveloperUi.ClearMobsDone, new { count });
            RefreshWorldSummary();
            RefreshAfterDeveloperAction(closeDialog: false);
        }, m));

        worldGrid.AddChild(DeveloperButton(_app.Text(DeveloperUi.ResetFloor), () =>
        {
            int depth = _session.Map.Depth;
            if (!_session.ResetDeveloperFloor(item.Id)) return;
            AppendLog("$" + DeveloperUi.ResetFloorDone, new { depth });
            RefreshWorldSummary();
            RefreshAfterDeveloperAction(closeDialog: false, relocated: true);
        }, m, primary: true));

        RefreshWorldSummary();

        // 页签切换
        var currentTab = _devStatsTab;
        Button MakeTabBtn(string key)
        {
            var btn = new Button { Text = _app.Text(key), SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
            tabRow.AddChild(btn);
            return btn;
        }

        var heroTabBtn = MakeTabBtn(DeveloperUi.TabHero);
        var buffsTabBtn = MakeTabBtn(DeveloperUi.TabBuffs);
        var worldTabBtn = MakeTabBtn(DeveloperUi.TabWorld);

        void ApplyTabs()
        {
            error.Visible = false;
            heroPage.Visible = currentTab == DevStatsTab.Hero;
            buffsPage.Visible = currentTab == DevStatsTab.Buffs;
            worldPage.Visible = currentTab == DevStatsTab.World;
            confirmBtn.Visible = currentTab == DevStatsTab.Hero;

            void StyleTab(Button btn, bool active)
            {
                StyleDevButton(btn, m, primary: active);
                btn.AddThemeColorOverride("font_color", active ? new Color(1f, 0.94f, 0.45f) : Colors.White);
            }

            StyleTab(heroTabBtn, currentTab == DevStatsTab.Hero);
            StyleTab(buffsTabBtn, currentTab == DevStatsTab.Buffs);
            StyleTab(worldTabBtn, currentTab == DevStatsTab.World);
            if (currentTab == DevStatsTab.Buffs) RebuildActiveBuffs();
            else if (currentTab == DevStatsTab.World) RefreshWorldSummary();
        }

        void SwitchTab(DevStatsTab tab)
        {
            currentTab = tab;
            _devStatsTab = tab;
            resetScroll();
            ApplyTabs();
        }

        heroTabBtn.Pressed += () => SwitchTab(DevStatsTab.Hero);
        buffsTabBtn.Pressed += () => SwitchTab(DevStatsTab.Buffs);
        worldTabBtn.Pressed += () => SwitchTab(DevStatsTab.World);
        ApplyTabs();
    }
}
