using Godot;
using HelveticRollsPixelDungeon.Audio;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Save;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

public partial class StartSceneController : Control
{
    private readonly GameApp _app = GameApp.Instance;
    private int _uiScale;
    private VBoxContainer _slots = null!;
    private Control? _details;
    private Control? _confirmation;

    public override void _Ready()
    {
        AudioManager.Instance.PlayMenuMusic();
        Theme = ThemeFactory.GetMenuTheme();
        _uiScale = PixelUiFactory.MenuLayout(this).Scale;
        if (GamePlatform.IsAndroid) GetViewport().SizeChanged += ResizeMenu;
        AddChild(new PixelArchsBackground());

        int headerH = Math.Max(36, 20 * _uiScale);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        center.OffsetTop = headerH;
        _slots = new VBoxContainer();
        _slots.AddThemeConstantOverride("separation", Math.Max(4, 3 * _uiScale));
        center.AddChild(_slots);

        PixelUiFactory.CreateFullscreenHeader(
            this,
            UiIcon.Enter,
            _app.Text("ui.slots.title"),
            _uiScale,
            () => GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn"));

        RefreshSlots();
    }

    private void ResizeMenu() => PixelUiFactory.MenuLayout(this);

    public override void _UnhandledInput(InputEvent ev)
    {
        if (!PixelUiFactory.IsEscapePressed(ev) && !_app.Settings.KeyBindings.IsActionPressed(ev, "open_menu")) return;
        GetViewport()?.SetInputAsHandled();
        if (_confirmation != null) Close(ref _confirmation);
        else if (_details != null) Close(ref _details);
        else GetTree().ChangeSceneToFile("res://scenes/MainMenu.tscn");
    }

    private static TextureRect Image(Texture2D? texture) => new()
    {
        Texture = texture, TextureFilter = TextureFilterEnum.Nearest,
        StretchMode = TextureRect.StretchModeEnum.KeepCentered, MouseFilter = MouseFilterEnum.Ignore
    };

    private string HeroName(SaveSlotInfo slot) =>
        _app.Data.Database.Heroes.TryGet(slot.HeroId ?? "", out var hero) ? _app.Text(hero.NameKey) : slot.HeroId ?? "?";

    private TextureRect Avatar(SaveSlotInfo slot, bool fullSprite = false) =>
        Image(PixelUiFactory.GetHeroAvatar(PixelUiFactory.ResolveHeroSpritePath(slot.HeroId), slot.ArmorTier, _uiScale, fullSprite));

    private string LastPlayed(DateTimeOffset? savedAt)
    {
        if (savedAt == null) return "";
        var age = DateTimeOffset.UtcNow - savedAt.Value;
        if (age.TotalDays > 99 * 30) return "";
        if (age.TotalMinutes < 1) return _app.Text("ui.slots.time_just_now");
        var (unit, count) = age.TotalHours < 2 ? ("minutes", age.TotalMinutes)
            : age.TotalDays < 2 ? ("hours", age.TotalHours)
            : age.TotalDays < 60 ? ("days", age.TotalDays) : ("months", age.TotalDays / 30);
        return _app.Text($"ui.slots.time_{unit}_ago", new Dictionary<string, object?> { ["count"] = (int)count });
    }

    private Button SlotButton()
    {
        var button = new Button();
        void FitSlot() => button.CustomMinimumSize = new Vector2(
            Math.Min((GamePlatform.IsAndroid ? 166 : 130) * _uiScale, PixelUiFactory.LocalLayout(this).View.X * 0.92f), 24 * _uiScale);
        Resized += FitSlot;
        button.TreeExiting += () => Resized -= FitSlot;
        FitSlot();
        PixelUiFactory.ApplyButtonChrome(button, ChromeType.GreyButtonTr, Math.Clamp(_uiScale, 2, 3));
        _slots.AddChild(button);
        return button;
    }

    private void RefreshSlots()
    {
        foreach (var child in _slots.GetChildren())
        {
            _slots.RemoveChild(child);
            child.QueueFree();
        }
        var slots = _app.Saves.ListSlots();
        foreach (var slot in slots.Where(s => s.Exists))
        {
            var button = SlotButton();
            if (slot.IsCorrupted)
            {
                button.Text = _app.Text("ui.slots.corrupted");
                button.Icon = PixelUiFactory.GetIcon(UiIcon.Warning, _uiScale);
                button.Pressed += () => AskDelete(slot);
                continue;
            }
            var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
            button.AddChild(row);
            row.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
            row.OffsetLeft = 5 * _uiScale;
            row.OffsetRight = -5 * _uiScale;
            row.AddChild(Avatar(slot, true));
            var names = new VBoxContainer
            {
                SizeFlagsHorizontal = SizeFlags.ExpandFill, Alignment = BoxContainer.AlignmentMode.Center,
                MouseFilter = MouseFilterEnum.Ignore
            };
            row.AddChild(names);
            names.AddChild(new Label { Text = HeroName(slot) });
            var time = new Label { Text = LastPlayed(slot.SavedAt) };
            time.AddThemeFontSizeOverride("font_size", Math.Max(12, 5 * _uiScale));
            names.AddChild(time);
            AddBadge(row, PixelUiFactory.GetIcon(UiIcon.Stairs, _uiScale), slot.Depth);
            AddBadge(row, PixelUiFactory.GetHeroClassIcon(slot.HeroId, _uiScale), slot.Level);
            button.Pressed += () => OpenDetails(slot);
        }
        if (slots.FirstOrDefault(s => !s.Exists) is { } empty)
        {
            var button = SlotButton();
            button.Text = _app.Text("ui.slots.new_game");
            button.Pressed += () =>
            {
                _app.PendingNewGameSlot = empty.Slot;
                GetTree().ChangeSceneToFile("res://scenes/HeroSelectScene.tscn");
            };
        }
    }

    private void AddBadge(Control row, Texture2D? texture, int value)
    {
        var badge = Image(texture);
        row.AddChild(badge);
        var number = new Label
        {
            Text = value.ToString(), HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        number.AddThemeFontOverride("font", ThemeFactory.GetPixelBadgeFont());
        number.AddThemeConstantOverride("outline_size", _uiScale);
        badge.AddChild(number);
        number.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
    }

    private VBoxContainer Window(out Control? overlay, bool closeOnBackdrop = true, Action? onBackdropClosed = null,
        PixelRichText? warning = null)
    {
        var backdrop = new ColorRect { Color = new Color(0, 0, 0, 0.7f) };
        overlay = backdrop;
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        if (closeOnBackdrop && onBackdropClosed != null)
            PixelUiFactory.BindBackdropDismiss(backdrop, onBackdropClosed);
        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        backdrop.AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(panel);
        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 6);
        panel.AddChild(box);
        AdaptiveWindowHelper.Bind(backdrop, panel, warning, new() { BaseLogicalWidth = 140f, MaxViewportWidthRatio = 0.92f });
        return box;
    }

    private void OpenDetails(SaveSlotInfo slot)
    {
        if (_details != null || _confirmation != null) return;
        var metadata = new SaveGameData { SaveVersion = slot.SaveVersion, HeroId = slot.HeroId ?? "",
            RegionId = slot.RegionId ?? "", LoadedMods = [.. slot.LoadedMods], Hero = null! };
        var warnings = SaveManager.CheckCompatibility(metadata, _app.Data.LoadedMods);
        PixelRichText? warning = warnings.Count > 0 ? new PixelRichText() : null;
        warning?.SetRichText("$ui.slots.mod_warning", new
        {
            message = GameApp.EscapeRichTextLiteral(string.Join(" ", warnings.Select(w => w.Message)))
        });

        var box = Window(out _details, onBackdropClosed: () => Close(ref _details), warning: warning);
        var header = new HBoxContainer();
        box.AddChild(header);
        header.AddChild(Avatar(slot));
        var title = new Label
        {
            Text = _app.Text("ui.slots.title_in_progress", new Dictionary<string, object?>
                { ["level"] = slot.Level, ["hero"] = HeroName(slot) }),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        title.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        header.AddChild(title);

        void Stat(string key, string value)
        {
            var row = new HBoxContainer();
            box.AddChild(row);
            row.AddChild(new Label { Text = _app.Text("ui.slots.stat_" + key), SizeFlagsHorizontal = SizeFlags.ExpandFill });
            row.AddChild(new Label { Text = value });
        }
        Stat("str", slot.Strength.ToString());
        Stat("hp", $"{slot.Hp}/{slot.MaxHp}");
        Stat("exp", $"{slot.Experience}/{slot.ExperienceToNextLevel}");
        Stat("depth", slot.Depth.ToString());
        Stat("seed", DungeonSeed.FormatAnySeed(slot.Seed));

        if (warning != null) box.AddChild(warning);
        var buttons = new HBoxContainer();
        box.AddChild(buttons);
        AddAction(buttons, "ui.slots.continue", UiIcon.Enter, () =>
        {
            var result = _app.LoadFromSlot(slot.Slot);
            if (result.Success) GetTree().ChangeSceneToFile("res://scenes/DungeonScene.tscn");
            else GD.PushError($"[Save] Failed to load save slot: {result.ErrorMessage}");
        });
        AddAction(buttons, "ui.slots.delete", UiIcon.Close, () => AskDelete(slot));
    }

    private Button AddAction(Control row, string key, UiIcon? icon, Action action)
    {
        var button = new Button
        {
            Text = _app.Text(key),
            Icon = icon.HasValue ? PixelUiFactory.GetIcon(icon.Value, _uiScale) : null,
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        PixelUiFactory.ApplyButtonChrome(button, ChromeType.RedButton, _uiScale);
        row.AddChild(button);
        button.Pressed += action;
        return button;
    }

    private void AskDelete(SaveSlotInfo slot)
    {
        if (_confirmation != null) return;
        var box = Window(out _confirmation, closeOnBackdrop: true, onBackdropClosed: () => Close(ref _confirmation));
        var titleRow = new HBoxContainer();
        titleRow.AddThemeConstantOverride("separation", Math.Max(6, 2 * _uiScale));
        box.AddChild(titleRow);
        titleRow.AddChild(Image(PixelUiFactory.GetIcon(UiIcon.Warning, _uiScale)));
        var titleLbl = new Label
        {
            Text = _app.Text("ui.slots.delete"),
            SizeFlagsHorizontal = SizeFlags.ExpandFill
        };
        titleLbl.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        titleRow.AddChild(titleLbl);
        box.AddChild(new Label
        {
            Text = _app.Text("ui.slots.delete_confirm", new Dictionary<string, object?> { ["slot"] = slot.Slot }),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        });
        var buttons = new VBoxContainer();
        buttons.AddThemeConstantOverride("separation", Math.Max(4, 2 * _uiScale));
        box.AddChild(buttons);
        AddAction(buttons, "ui.confirm", null, () =>
        {
            _app.Saves.Delete(slot.Slot);
            Close(ref _confirmation);
            Close(ref _details);
            RefreshSlots();
        });
        AddAction(buttons, "ui.cancel", null, () => Close(ref _confirmation)).GrabFocus();
    }

    private static void Close(ref Control? overlay)
    {
        overlay?.Hide();
        overlay?.QueueFree();
        overlay = null;
    }
}
