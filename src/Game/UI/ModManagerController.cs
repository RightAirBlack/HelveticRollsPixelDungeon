using Godot;
using HelveticRolls.Core.Mods;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

public partial class ModManagerController : Control
{
    private readonly GameApp _app = GameApp.Instance;
    private readonly VBoxContainer _rows = new() { SizeFlagsHorizontal = SizeFlags.ExpandFill };
    private readonly ScrollContainer _scroll = NewScroll();
    private readonly VBoxContainer _body = new();
    private readonly ColorRect _overlay = new() { Color = new Color(0, 0, 0, 0.72f), Visible = false };
    private readonly PanelContainer _panel = new() { MouseFilter = MouseFilterEnum.Stop };
    private readonly Label _details = WrappedLabel();
    private readonly ScrollContainer _detailScroll = NewScroll();
    private List<ModManifest> _mods = [];
    private int _scale;
    private Button _save = null!;

    public override void _Ready()
    {
        Theme = (Theme)ThemeFactory.GetMenuTheme().Duplicate();
        _scale = PixelUiFactory.MenuLayout(this).Scale;
        AddChild(new PixelArchsBackground());
        AddChild(_body);
        _body.AddChild(_scroll);
        _scroll.AddChild(_rows);
        _rows.AddThemeConstantOverride("separation", 4 * _scale);
        _save = MakeButton(_app.Text("ui.mods.save"), Save);
        _body.AddChild(_save);
        PixelUiFactory.CreateFullscreenHeader(this, UiIcon.Data, _app.Text("ui.menu.mods"), _scale, Back);

        AddChild(_overlay);
        _overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        PixelUiFactory.BindBackdropDismiss(_overlay, Back);
        _overlay.AddChild(_panel);
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, 2));
        var content = new VBoxContainer();
        _panel.AddChild(content);
        content.AddChild(_detailScroll);
        _detailScroll.AddChild(_details);
        var close = MakeButton(_app.Text("ui.close"), Back);
        content.AddChild(close);
        _overlay.VisibilityChanged += () =>
        {
            if (_overlay.IsVisibleInTree()) close.GrabFocus();
        };
        GetViewport().SizeChanged += ResizePage;
        ResizePage();

        List<string> errors = [];
        if (_app.ModLoadError is { } error) errors.Add(_app.Text("ui.mods.recovery") + "\n" + error);
        try
        {
            _mods = _app.DiscoverMods(errors.Add);
            foreach (var group in _mods.GroupBy(m => m.Id).Where(g => g.Count() > 1))
                errors.Add(_app.Text("ui.mods.duplicate") + " " + group.Key);
            _mods = _mods.DistinctBy(m => m.Id).ToList();
        }
        catch (Exception ex)
        {
            _save.Disabled = true;
            errors.Add(ex.Message);
        }
        RenderRows();
        if (errors.Count > 0) ShowDetails(string.Join("\n\n", errors));
    }

    public override void _ExitTree() => GetViewport().SizeChanged -= ResizePage;

    private static ScrollContainer NewScroll() => new()
    {
        HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
        SizeFlagsVertical = SizeFlags.ExpandFill,
        FollowFocus = true
    };

    private static Label WrappedLabel() => new()
    {
        AutowrapMode = TextServer.AutowrapMode.WordSmart,
        SizeFlagsHorizontal = SizeFlags.ExpandFill,
        MouseFilter = MouseFilterEnum.Ignore
    };

    /// <summary>按菜单局部尺寸居中，列表和弹窗各自滚动，底部操作按钮保持可见。</summary>
    private void ResizePage()
    {
        var (view, scale) = PixelUiFactory.MenuLayout(this);
        Theme.DefaultFontSize = Math.Clamp(7 * scale, 14, view.X < 440 ? 16 : 24);
        float top = Math.Max(40, 22 * scale);
        _body.Size = new Vector2(Math.Min(view.X * 0.94f, 260 * scale), view.Y - top - 8);
        _body.Position = new Vector2((view.X - _body.Size.X) / 2, top).Round();
        _panel.Size = new Vector2(Math.Min(view.X * 0.92f, 210 * scale), view.Y * 0.76f);
        _panel.Position = ((view - _panel.Size) / 2).Round();
    }

    private Button MakeButton(string text, Action pressed)
    {
        var button = new Button { Text = text, CustomMinimumSize = new Vector2(42, Math.Max(36, 16 * _scale)) };
        PixelUiFactory.ApplyButtonChrome(button, ChromeType.GreyButton, 2, 6, 3);
        button.Pressed += pressed;
        return button;
    }

    private void RenderRows()
    {
        foreach (var child in _rows.GetChildren())
        {
            _rows.RemoveChild(child);
            child.QueueFree();
        }
        var note = WrappedLabel();
        note.Text = _app.Text(_mods.Count == 0 ? "ui.menu.no_external_mods" : "ui.mods.order");
        _rows.AddChild(note);
        for (int i = 0; i < _mods.Count; i++) _rows.AddChild(CreateRow(i));
        var path = WrappedLabel();
        path.Text = _app.Text("ui.menu.mods_path", new Dictionary<string, object?> { ["path"] = _app.Files.GlobalizedModsPath });
        path.Modulate = Colors.LightGray;
        _rows.AddChild(path);
    }

    private PanelContainer CreateRow(int index)
    {
        var mod = _mods[index];
        var panel = new PanelContainer();
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, 2));
        var box = new VBoxContainer();
        panel.AddChild(box);
        var title = WrappedLabel();
        title.Text = $"{index + 1}.  {DisplayName(mod)}  {mod.Version}";
        title.Modulate = new Color(1, 0.87f, 0.48f);
        box.AddChild(title);
        var actions = new HBoxContainer();
        box.AddChild(actions);
        var toggle = MakeButton(_app.Text(mod.Enabled ? "ui.mods.on" : "ui.mods.off"), () =>
        {
            _mods[index] = mod with { Enabled = !mod.Enabled };
            RefreshRow(index);
        });
        toggle.SizeFlagsHorizontal = SizeFlags.ExpandFill;
        toggle.Modulate = mod.Enabled ? Colors.LightGreen : Colors.LightGray;
        actions.AddChild(toggle);
        var up = MakeButton(_app.Text("ui.mods.up"), () => Move(index, index - 1));
        up.Disabled = index == 0;
        actions.AddChild(up);
        var down = MakeButton(_app.Text("ui.mods.down"), () => Move(index, index + 1));
        down.Disabled = index == _mods.Count - 1;
        actions.AddChild(down);
        var info = new TextureButton
        {
            TextureNormal = PixelUiFactory.GetIcon(UiIcon.Info, 2),
            CustomMinimumSize = new Vector2(42, Math.Max(36, 16 * _scale)),
            StretchMode = TextureButton.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest,
            TooltipText = _app.Text("ui.mods.info")
        };
        info.Pressed += () => ShowInfo(mod);
        actions.AddChild(info);
        return panel;
    }

    private static string DisplayName(ModManifest mod) => string.IsNullOrWhiteSpace(mod.Name) ? mod.Id : mod.Name;

    /// <summary>首行是加载规则，只替换发生变化的行，保留列表滚动位置。</summary>
    /// <param name="index">模组在玩家配置中的位置。</param>
    /// <returns>替换后的行控件。</returns>
    private Control RefreshRow(int index)
    {
        var previous = _rows.GetChild<Control>(index + 1);
        var row = CreateRow(index);
        _rows.RemoveChild(previous);
        _rows.AddChild(row);
        _rows.MoveChild(row, index + 1);
        previous.QueueFree();
        return row;
    }

    private void Move(int from, int to)
    {
        (_mods[from], _mods[to]) = (_mods[to], _mods[from]);
        RefreshRow(from);
        var row = RefreshRow(to);
        Callable.From(() =>
        {
            if (IsInstanceValid(row) && row.IsInsideTree()) _scroll.EnsureControlVisible(row);
        }).CallDeferred();
    }

    private void ShowInfo(ModManifest mod)
    {
        int position = _app.Data.LoadedMods.FindIndex(m => m.Id == mod.Id);
        string details = _app.Text("ui.mods.details", new Dictionary<string, object?>
        {
            ["id"] = mod.Id, ["author"] = mod.Author, ["version"] = mod.Version,
            ["dependencies"] = mod.Dependencies.Count == 0 ? "—" : string.Join(", ", mod.Dependencies),
            ["position"] = position > 0 ? position.ToString() : "—",
            ["order"] = mod.LoadOrder
        });
        var scripts = mod.Scripts.Count > 0 ? "\n\n" + string.Join("\n", mod.Scripts) : "";
        ShowDetails($"{DisplayName(mod)}\n\n{details}\n\n{mod.Description}{scripts}");
    }

    private void ShowDetails(string text)
    {
        _details.Text = text;
        _detailScroll.ScrollVertical = 0;
        _overlay.Show();
    }

    private void Save()
    {
        try
        {
            _app.ApplyMods(_mods);
            ShowDetails(_app.Text("ui.mods.saved") + "\n\n" +
                string.Join("\n", _app.Data.LoadedMods.Skip(1).Select((m, i) => $"{i + 1}.  {DisplayName(m)}")));
        }
        catch (Exception ex)
        {
            ShowDetails(_app.Text("ui.mods.failed") + "\n\n" + ex.Message);
        }
    }

    private void Back()
    {
        if (_overlay.Visible) _overlay.Hide();
        else GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
    }

    public override void _UnhandledInput(InputEvent ev)
    {
        if (!PixelUiFactory.IsEscapePressed(ev) && !_app.Settings.KeyBindings.IsActionPressed(ev, "open_menu")) return;
        GetViewport().SetInputAsHandled();
        Back();
    }
}
