using Godot;
using HelveticRolls.Core.Save;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 4 槽位存档选择面板（Chrome.Window 九宫格窗体 + 战士头像卡片 + Mod 兼容性警告）。
/// </summary>
public partial class SaveSlotsDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;
    private VBoxContainer _slotsBox = null!;
    private Label _titleLabel = null!;
    private TextureButton _closeButton = null!;

    public event Action<int>? StartNewSlotRequested;
    public event Action<int>? ContinueSlotRequested;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.68f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var panel = new PanelContainer { CustomMinimumSize = new Vector2(600f, 450f) };
        panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, 3));
        center.AddChild(panel);
        PixelUiFactory.ConfigureFullscreenModal(this);

        var root = new VBoxContainer();
        root.AddThemeConstantOverride("separation", 10);
        panel.AddChild(root);

        var header = new HBoxContainer();
        root.AddChild(header);

        var titleIcon = new TextureRect
        {
            Texture = PixelUiFactory.GetIcon(UiIcon.Journal, 2),
            StretchMode = TextureRect.StretchModeEnum.KeepCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(titleIcon);

        _titleLabel = new Label { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _titleLabel.AddThemeFontSizeOverride("font_size", 22);
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        header.AddChild(_titleLabel);

        _closeButton = PixelUiFactory.CreateCloseButton(3);
        _closeButton.Pressed += () => Visible = false;
        header.AddChild(_closeButton);

        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        root.AddChild(scroll);

        _slotsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _slotsBox.AddThemeConstantOverride("separation", 8);
        scroll.AddChild(_slotsBox);

        Refresh();
    }

    public void Open()
    {
        Refresh();
        Visible = true;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        Visible = false;
        GetViewport().SetInputAsHandled();
    }

    public void Refresh()
    {
        if (_slotsBox == null) return;
        _titleLabel.Text = _app.Text("ui.slots.title");

        foreach (Node child in _slotsBox.GetChildren()) child.QueueFree();

        foreach (var slot in _app.Saves.ListSlots())
        {
            var card = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            card.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, 3, Colors.White, 12, 10));
            _slotsBox.AddChild(card);

            var row = new HBoxContainer();
            row.AddThemeConstantOverride("separation", 12);
            card.AddChild(row);

            if (slot.Exists && !slot.IsCorrupted)
            {
                var avatar = new TextureRect
                {
                    Texture = PixelUiFactory.GetHeroAvatar(PixelUiFactory.ResolveHeroSpritePath(slot.HeroId), slot.ArmorTier, 3),
                    StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                    TextureFilter = TextureFilterEnum.Nearest
                };
                row.AddChild(avatar);
            }

            var infoBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddChild(infoBox);

            var primary = new Label();
            infoBox.AddChild(primary);

            if (!slot.Exists)
            {
                primary.Text = $"#{slot.Slot}  {_app.Text("ui.slots.empty")}";
                var newBtn = new Button
                {
                    Text = _app.Text("ui.slots.new_game"),
                    Icon = PixelUiFactory.GetIcon(UiIcon.Enter, 2)
                };
                PixelUiFactory.ApplyButtonChrome(newBtn, ChromeType.GreyButton, 3);
                int captured = slot.Slot;
                newBtn.Pressed += () => StartNewSlotRequested?.Invoke(captured);
                row.AddChild(newBtn);
                continue;
            }

            if (slot.IsCorrupted)
            {
                primary.Text = $"#{slot.Slot}  {_app.Text("ui.slots.corrupted")}: {slot.ErrorMessage}";
            }
            else
            {
                string heroName = _app.Data.Database.Heroes.TryGet(slot.HeroId ?? "", out var heroDef)
                    ? _app.Text(heroDef.NameKey) : (slot.HeroId ?? "?");
                string regionName = _app.Data.Database.Regions.TryGet(slot.RegionId ?? "", out var regDef)
                    ? _app.Text(regDef.NameKey) : (slot.RegionId ?? "?");
                primary.Text = _app.Text("ui.slots.summary", new Dictionary<string, object?>
                {
                    ["slot"] = slot.Slot,
                    ["hero"] = heroName,
                    ["level"] = slot.Level,
                    ["region"] = regionName,
                    ["depth"] = slot.Depth
                });

                var timeLabel = new Label
                {
                    Text = _app.Text("ui.slots.saved_at", new Dictionary<string, object?>
                    {
                        ["time"] = slot.SavedAt?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? "-"
                    })
                };
                timeLabel.AddThemeFontSizeOverride("font_size", 14);
                timeLabel.Modulate = new Color(0.8f, 0.8f, 0.85f);
                infoBox.AddChild(timeLabel);

                var fakeSave = new SaveGameData
                {
                    SaveVersion = slot.SaveVersion,
                    HeroId = slot.HeroId ?? "",
                    RegionId = slot.RegionId ?? "",
                    LoadedMods = [.. slot.LoadedMods],
                    Hero = null!
                };
                var warnings = SaveManager.CheckCompatibility(fakeSave, _app.Data.LoadedMods);
                if (warnings.Count > 0)
                {
                    var warn = new RichTextLabel
                    {
                        BbcodeEnabled = true,
                        FitContent = true,
                        ScrollActive = false,
                        Text = _app.BbCode("ui.slots.mod_warning", new Dictionary<string, object?>
                        {
                            ["message"] = string.Join(" ", warnings.Select(w => w.Message))
                        })
                    };
                    infoBox.AddChild(warn);
                }

                var contBtn = new Button
                {
                    Text = _app.Text("ui.slots.continue"),
                    Icon = PixelUiFactory.GetIcon(UiIcon.Enter, 2)
                };
                PixelUiFactory.ApplyButtonChrome(contBtn, ChromeType.GreyButton, 3);
                int capturedCont = slot.Slot;
                contBtn.Pressed += () => ContinueSlotRequested?.Invoke(capturedCont);
                row.AddChild(contBtn);
            }

            var delBtn = new Button { Text = _app.Text("ui.slots.delete") };
            PixelUiFactory.ApplyButtonChrome(delBtn, ChromeType.RedButton, 3);
            int capturedDel = slot.Slot;
            delBtn.Pressed += () =>
            {
                _app.Saves.Delete(capturedDel);
                Refresh();
            };
            row.AddChild(delBtn);
        }
    }
}
