using System.Globalization;
using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

public partial class DungeonSceneController
{
    private ColorRect? _developerDialog;
    private WndInfoSelection? _selectionInfo;
    private CenterContainer _developerCenter = null!;
    private Label? _developerBadge;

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
    private void FinishDeveloperAction(bool relocated = false)
    {
        CloseDeveloperDialog();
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

    /// <summary>限制面板内容高度，让新增楼层和小屏设备都能滚动访问，取消按钮始终在滚动区外。</summary>
    /// <param name="item">打开面板的工具，提交时重新校验实例。</param>
    /// <param name="kind">决定配置项的工具类型。</param>
    /// <param name="place">首次从放置操作进入时，选择后直接开始选格。</param>
    private void OpenDeveloperDialog(ItemInstance item, DeveloperTool kind, bool place = false)
    {
        var view = GetViewportRect().Size;
        _developerDialog = new ColorRect { Color = new Color(0, 0, 0, 0.68f), Theme = ThemeFactory.GetDefaultTheme() };
        _modalLayer.AddChild(_developerDialog);
        _developerCenter = new CenterContainer();
        _developerDialog.AddChild(_developerCenter);
        _developerCenter.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.ConfigureFullscreenModal(_developerDialog);
        var panel = new PanelContainer { CustomMinimumSize = new Vector2(Math.Min(view.X - 24, 360), 0) };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, Math.Clamp(_uiScale, 2, 3)));
        _developerCenter.AddChild(panel);
        var body = new VBoxContainer();
        panel.AddChild(body);
        body.AddChild(new Label { Text = _app.Text(item.Def.NameKey), HorizontalAlignment = HorizontalAlignment.Center,
            Modulate = Colors.Gold });
        var filters = new VBoxContainer { Visible = kind == DeveloperTool.ItemSpawner };
        body.AddChild(filters);
        var scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        body.AddChild(scroll);
        var content = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(content);
        var error = new Label { Visible = false, Modulate = Colors.Salmon, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        body.AddChild(error);
        var actions = new HBoxContainer();
        body.AddChild(actions);
        actions.AddChild(DeveloperButton(_app.Text("ui.cancel"), CloseDeveloperDialog));
        if (kind == DeveloperTool.Stats) BuildStatInputs(item, content, actions, error);
        else if (kind == DeveloperTool.ItemSpawner) BuildItemSpawner(item, filters, content, error);
        else if (kind is DeveloperTool.MobSpawner or DeveloperTool.TerrainEditor)
            BuildPlacementGrid(item, kind, content, error, place);
        else
        {
            var grid = new GridContainer { Columns = 3 };
            content.AddChild(grid);
            foreach (int depth in _session.DeveloperDepths)
            {
                var button = DeveloperButton(depth.ToString(), () =>
                {
                    if (_session.JumpDeveloper(item.Id, depth)) FinishDeveloperAction(relocated: true);
                    else ShowDeveloperError(error, "dev.invalid_depth");
                });
                button.Disabled = depth == _session.Map.Depth;
                grid.AddChild(button);
            }
        }
        void ResizeScroll()
        {
            float height = Math.Max(60, GetViewportRect().Size.Y - 210 - (filters.Visible ? filters.GetCombinedMinimumSize().Y : 0));
            scroll.CustomMinimumSize = new Vector2(0, Math.Min(content.GetCombinedMinimumSize().Y + 6, height));
        }
        content.MinimumSizeChanged += ResizeScroll;
        ResizeScroll();
        UpdateBlockingState();
    }

    private void ShowDeveloperError(Label error, string key)
    {
        error.Text = _app.Text(key);
        error.Visible = true;
    }

    /// <summary>所有输入先解析再统一提交，回满使用正在编辑的最大生命值。</summary>
    /// <param name="item">属性调整器。</param>
    /// <param name="content">可滚动的属性区。</param>
    /// <param name="actions">底部操作栏。</param>
    /// <param name="error">输入失败时显示的提示。</param>
    private void BuildStatInputs(ItemInstance item, VBoxContainer content, HBoxContainer actions, Label error)
    {
        var values = _session.ReadDeveloperStats();
        var grid = new GridContainer { Columns = 2 };
        content.AddChild(grid);
        LineEdit Field(string key, double value)
        {
            grid.AddChild(new Label { Text = _app.Text(key) });
            var input = new LineEdit { Text = value.ToString(CultureInfo.InvariantCulture),
                SizeFlagsHorizontal = SizeFlags.ExpandFill, SelectAllOnFocus = true };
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
        content.AddChild(DeveloperButton(_app.Text("dev.heal"), () => hp.Text = max.Text));
        actions.AddChild(DeveloperButton(_app.Text("ui.confirm"), () =>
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
        }, primary: true));
    }
}
