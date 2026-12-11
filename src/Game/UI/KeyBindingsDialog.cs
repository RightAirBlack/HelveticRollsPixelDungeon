using Godot;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Input;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 对标原版 WndKeyBindings 的独立按键绑定弹窗：
/// 顶部流式预设栏，中部 40%/20%/20%/20% 四列比例对齐的动作键位表与冲突提示，
/// 底部为整行恢复默认及纯文字确认/取消按钮；窗外点击不直接关闭以免误丢修改。
/// </summary>
public partial class KeyBindingsDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private PanelContainer _panel = null!;
    private VBoxContainer _rootBox = null!;
    private Label _titleLabel = null!;
    private HFlowContainer _presetBar = null!;
    private VBoxContainer _bannerBox = null!;
    private ScrollContainer _scroll = null!;
    private VBoxContainer _rowsBox = null!;
    private Button _resetBtn = null!;
    private Button _confirmBtn = null!;
    private Button _cancelBtn = null!;

    private KeyBindingsConfig _working = KeyBindingsConfig.CreateDefault();
    private string? _capturingActionId;
    private int _capturingSlotIndex = -1;

    public event Action? Closed;
    public event Action? Applied;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        // 对照 WndKeyBindings.onBackPressed(): 禁用点击窗外直接关闭，防止误操作丢失改键
        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.72f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(_panel);

        _rootBox = new VBoxContainer();
        _rootBox.AddThemeConstantOverride("separation", 6);
        _panel.AddChild(_rootBox);

        _titleLabel = new Label
        {
            HorizontalAlignment = HorizontalAlignment.Center
        };
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        _rootBox.AddChild(_titleLabel);

        _presetBar = new HFlowContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rootBox.AddChild(_presetBar);

        _bannerBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _bannerBox.AddThemeConstantOverride("separation", 4);
        _rootBox.AddChild(_bannerBox);

        _scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _rootBox.AddChild(_scroll);

        _rowsBox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _rowsBox.AddThemeConstantOverride("separation", 4);
        _scroll.AddChild(_rowsBox);

        _resetBtn = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _resetBtn.Pressed += OnResetDefaults;
        _rootBox.AddChild(_resetBtn);

        var footer = new HBoxContainer();
        footer.AddThemeConstantOverride("separation", 6);
        _rootBox.AddChild(footer);

        _confirmBtn = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _confirmBtn.Pressed += OnConfirm;
        footer.AddChild(_confirmBtn);

        _cancelBtn = new Button { SizeFlagsHorizontal = SizeFlags.ExpandFill, FocusMode = FocusModeEnum.None };
        _cancelBtn.Pressed += Close;
        footer.AddChild(_cancelBtn);

        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null)
            vp.SizeChanged += OnViewportResized;
    }

    public void Open()
    {
        _working = _app.Settings.KeyBindings.Clone();
        _capturingActionId = null;
        _capturingSlotIndex = -1;
        RebuildLayout();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        _capturingActionId = null;
        _capturingSlotIndex = -1;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _Input(InputEvent @event)
    {
        if (!Visible || _capturingActionId == null) return;
        if (@event is not InputEventKey keyEvent || !keyEvent.Pressed || keyEvent.Echo) return;

        Key key = KeyBindingsConfig.NormalizeEventKey(keyEvent);
        if (key == Key.None) return;

        if (key == Key.Escape)
        {
            _capturingActionId = null;
            _capturingSlotIndex = -1;
            Callable.From(RebuildLayout).CallDeferred();
            GetViewport().SetInputAsHandled();
            return;
        }

        Key bindKey = (key is Key.Delete or Key.Backspace) ? Key.None : key;
        _working.SetKeySlot(_capturingActionId, _capturingSlotIndex, bindKey);
        _capturingActionId = null;
        _capturingSlotIndex = -1;
        Callable.From(RebuildLayout).CallDeferred();
        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || _capturingActionId != null || !PixelUiFactory.IsEscapePressed(@event))
            return;

        Close();
        GetViewport().SetInputAsHandled();
    }

    private void OnViewportResized()
    {
        if (Visible)
            RebuildLayout();
    }

    private void OnResetDefaults()
    {
        _capturingActionId = null;
        _capturingSlotIndex = -1;
        string preset = _working.ActiveScheme == KeyBindingsConfig.SchemeViNumpad
            ? KeyBindingsConfig.SchemeViNumpad
            : KeyBindingsConfig.SchemeWasdNumpad;
        _working.ApplyPreset(preset);
        RebuildLayout();
    }

    private void OnConfirm()
    {
        _app.Settings.KeyBindings = _working.Clone();
        _app.Settings.ApplyAndNotify();
        Applied?.Invoke();
        Close();
    }

    private void RebuildLayout()
    {
        if (!IsInsideTree()) return;
        var viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        int btnScale = Math.Max(2, scale - 1);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        _working.EnsureComplete();
        _titleLabel.Text = _app.Text("ui.settings.input.bindings_title");
        _titleLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 4, 15, 22));

        _resetBtn.Text = _app.Text("ui.settings.input.reset_default");
        _resetBtn.CustomMinimumSize = new Vector2(0f, Math.Max(30f, 16f * scale));
        _resetBtn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 3, 12, 17));
        PixelUiFactory.ApplyButtonChrome(_resetBtn, ChromeType.GreyButton, btnScale, 6, 3);

        _confirmBtn.Text = _app.Text("ui.confirm");
        _confirmBtn.CustomMinimumSize = new Vector2(0f, Math.Max(32f, 17f * scale));
        _confirmBtn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        PixelUiFactory.ApplyButtonChrome(_confirmBtn, ChromeType.RedButton, btnScale, 6, 3);

        _cancelBtn.Text = _app.Text("ui.cancel");
        _cancelBtn.CustomMinimumSize = new Vector2(0f, Math.Max(32f, 17f * scale));
        _cancelBtn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        PixelUiFactory.ApplyButtonChrome(_cancelBtn, ChromeType.RedButton, btnScale, 6, 3);

        // 重建预设栏（使用 HFlowContainer 自动换行，避免宽度不足时溢边框外）
        foreach (Node c in _presetBar.GetChildren()) c.QueueFree();
        _presetBar.AddThemeConstantOverride("h_separation", Math.Max(4, scale * 2));
        _presetBar.AddThemeConstantOverride("v_separation", Math.Max(4, scale * 2));

        (string Id, string TextKey)[] schemes =
        [
            (KeyBindingsConfig.SchemeWasdNumpad, "ui.settings.input.scheme_wasd"),
            (KeyBindingsConfig.SchemeViNumpad, "ui.settings.input.scheme_vi")
        ];
        float presetRowNaturalW = 0f;
        foreach (var (schemeId, textKey) in schemes)
        {
            string capturedId = schemeId;
            bool selected = _working.ActiveScheme == capturedId;
            var btn = new Button
            {
                Text = _app.Text(textKey),
                CustomMinimumSize = new Vector2(0f, Math.Max(26f, 14f * scale)),
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 12, 16));
            PixelUiFactory.ApplyButtonChrome(btn, selected ? ChromeType.RedButton : ChromeType.ToastTrHeavy, btnScale, 6, 2);
            btn.AddThemeColorOverride("font_color", selected ? new Color(1f, 0.94f, 0.38f) : new Color(0.92f, 0.92f, 0.94f));
            btn.Pressed += () =>
            {
                _capturingActionId = null;
                _working.ApplyPreset(capturedId);
                RebuildLayout();
            };
            _presetBar.AddChild(btn);
            presetRowNaturalW += btn.GetCombinedMinimumSize().X + Math.Max(4, scale * 2);
        }

        if (_working.ActiveScheme == KeyBindingsConfig.SchemeCustom)
        {
            var customTag = new Label
            {
                Text = $"[{_app.Text("ui.settings.input.scheme_custom")}]",
                VerticalAlignment = VerticalAlignment.Center
            };
            customTag.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 11, 15));
            customTag.AddThemeColorOverride("font_color", new Color(0.55f, 0.92f, 1f));
            _presetBar.AddChild(customTag);
            presetRowNaturalW += customTag.GetCombinedMinimumSize().X + Math.Max(4, scale * 2);
        }

        // 重建提示与冲突横幅
        foreach (Node c in _bannerBox.GetChildren()) c.QueueFree();
        if (_capturingActionId != null)
        {
            var captureBanner = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            captureBanner.AddThemeStyleboxOverride("panel",
                PixelUiFactory.GetChromeStyle(ChromeType.RedButton, btnScale, new Color(1f, 0.92f, 0.4f), 8, 5));
            var captureLbl = new Label
            {
                Text = _app.Text("ui.settings.input.capture_prompt", new Dictionary<string, object?>
                {
                    ["action"] = _app.Text($"ui.settings.input.action.{_capturingActionId}")
                }),
                AutowrapMode = TextServer.AutowrapMode.WordSmart,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            captureLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 12, 16));
            captureLbl.AddThemeColorOverride("font_color", new Color(1f, 0.96f, 0.45f));
            captureBanner.AddChild(captureLbl);
            _bannerBox.AddChild(captureBanner);
        }

        var conflicts = _working.DetectConflicts();
        if (conflicts.Count > 0)
        {
            var details = conflicts.Select(kv =>
            {
                string keyName = KeyBindingsConfig.FormatKeyName(kv.Key);
                string actions = string.Join(" / ", kv.Value.Select(a => _app.Text($"ui.settings.input.action.{a}")));
                return $"[{keyName}: {actions}]";
            });
            var conflictBanner = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            conflictBanner.AddThemeStyleboxOverride("panel",
                PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, btnScale, new Color(1f, 0.35f, 0.35f), 8, 5));
            var conflictLbl = new Label
            {
                Text = _app.Text("ui.settings.input.conflict_banner", new Dictionary<string, object?>
                {
                    ["count"] = conflicts.Count,
                    ["detail"] = string.Join("  ", details)
                }),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            conflictLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 3, 11, 15));
            conflictLbl.AddThemeColorOverride("font_color", new Color(1f, 0.42f, 0.42f));
            conflictBanner.AddChild(conflictLbl);
            _bannerBox.AddChild(conflictBanner);
        }

        // 重建 40% / 20% / 20% / 20% 对齐键位表，并测量最宽单行以驱动窗口宽度自适应
        foreach (Node c in _rowsBox.GetChildren()) c.QueueFree();
        int rowFont = Math.Clamp(scale * 3 + 4, 11, 15);
        int slotFont = Math.Clamp(scale * 3 + 3, 11, 14);
        float rowHeight = MathF.Max(24f, 13f * scale);
        float maxLabelNaturalW = 0f;
        float maxSlotNaturalW = 0f;

        foreach (string actionId in KeyBindingsConfig.ActionOrder)
        {
            string capturedAction = actionId;
            bool rowHasConflict = _working.HasActionConflict(capturedAction, out var conflictKeys);
            var keys = _working.GetKeys(capturedAction);

            var rowPanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            Color rowTint = rowHasConflict ? new Color(1f, 0.55f, 0.55f) : new Color(0.85f, 0.85f, 0.88f);
            rowPanel.AddThemeStyleboxOverride("panel",
                PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, btnScale, rowTint, 6, 3));
            _rowsBox.AddChild(rowPanel);

            var row = new HBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
            row.AddThemeConstantOverride("separation", Math.Max(3, scale));
            rowPanel.AddChild(row);

            string actionLabelText = _app.Text($"ui.settings.input.action.{capturedAction}");
            var nameLbl = new Label
            {
                Text = actionLabelText,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                SizeFlagsStretchRatio = 2f, // 40%
                VerticalAlignment = VerticalAlignment.Center,
                ClipText = true
            };
            nameLbl.AddThemeFontSizeOverride("font_size", rowFont);
            nameLbl.AddThemeColorOverride("font_color", rowHasConflict ? new Color(1f, 0.45f, 0.45f) : new Color(0.95f, 0.94f, 0.88f));
            row.AddChild(nameLbl);

            var defaultFont = ThemeFactory.GetDefaultTheme().DefaultFont;
            if (defaultFont != null)
            {
                float strW = defaultFont.GetStringSize(actionLabelText, HorizontalAlignment.Left, -1, rowFont).X;
                maxLabelNaturalW = MathF.Max(maxLabelNaturalW, strW + 12f);
            }

            bool addPlaced = false;
            for (int slot = 0; slot < 3; slot++)
            {
                if (slot < keys.Count)
                {
                    int capturedSlot = slot;
                    var boundKey = (Key)keys[slot];
                    bool isKeyConflict = conflictKeys.Contains(boundKey);
                    bool isCapturingThis = _capturingActionId == capturedAction && _capturingSlotIndex == capturedSlot;

                    var keyBtn = new Button
                    {
                        Text = isCapturingThis ? "..." : KeyBindingsConfig.FormatKeyName(boundKey),
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                        SizeFlagsStretchRatio = 1f, // 20%
                        CustomMinimumSize = new Vector2(0f, rowHeight),
                        ClipText = true,
                        FocusMode = FocusModeEnum.None
                    };
                    keyBtn.AddThemeFontSizeOverride("font_size", slotFont);
                    ChromeType chrome = isCapturingThis || isKeyConflict ? ChromeType.RedButton : ChromeType.ToastTrHeavy;
                    PixelUiFactory.ApplyButtonChrome(keyBtn, chrome, btnScale, 4, 2);
                    keyBtn.AddThemeColorOverride("font_color",
                        isCapturingThis ? new Color(1f, 0.95f, 0.35f)
                        : isKeyConflict ? new Color(1f, 0.45f, 0.45f)
                        : Colors.White);
                    keyBtn.Pressed += () =>
                    {
                        _capturingActionId = capturedAction;
                        _capturingSlotIndex = capturedSlot;
                        RebuildLayout();
                    };
                    row.AddChild(keyBtn);
                    maxSlotNaturalW = MathF.Max(maxSlotNaturalW, keyBtn.GetCombinedMinimumSize().X);
                }
                else if (!addPlaced)
                {
                    addPlaced = true;
                    int nextSlot = keys.Count;
                    bool isCapturingAdd = _capturingActionId == capturedAction && _capturingSlotIndex == nextSlot;
                    var addBtn = new Button
                    {
                        Text = isCapturingAdd ? "..." : _app.Text("ui.settings.input.add_key"),
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                        SizeFlagsStretchRatio = 1f, // 20%
                        CustomMinimumSize = new Vector2(0f, rowHeight),
                        ClipText = true,
                        FocusMode = FocusModeEnum.None
                    };
                    addBtn.AddThemeFontSizeOverride("font_size", slotFont);
                    PixelUiFactory.ApplyButtonChrome(addBtn, isCapturingAdd ? ChromeType.RedButton : ChromeType.GreyButton, btnScale, 4, 2);
                    addBtn.Pressed += () =>
                    {
                        _capturingActionId = capturedAction;
                        _capturingSlotIndex = nextSlot;
                        RebuildLayout();
                    };
                    row.AddChild(addBtn);
                    maxSlotNaturalW = MathF.Max(maxSlotNaturalW, addBtn.GetCombinedMinimumSize().X);
                }
                else
                {
                    row.AddChild(new Control
                    {
                        SizeFlagsHorizontal = SizeFlags.ExpandFill,
                        SizeFlagsStretchRatio = 1f,
                        MouseFilter = MouseFilterEnum.Ignore
                    });
                }
            }
        }

        // 依据 40%/20%/20%/20% 比例换算所需总净宽（再加滚动条预留与边距）
        float rowRequiredByLabel = maxLabelNaturalW / 0.40f;
        float rowRequiredBySlot = maxSlotNaturalW / 0.20f;
        float measuredContentW = MathF.Max(presetRowNaturalW, MathF.Max(rowRequiredByLabel, rowRequiredBySlot) + 32f);
        float baseLogicalW = landscape ? 185f : 135f;
        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(
            viewSize, scale, ChromeType.Window, chromeScale, baseLogicalW, measuredContentW, 0.92f);
        float panelH = MathF.Min(MathF.Max(320f, 190f * scale), viewSize.Y * 0.86f);

        _panel.CustomMinimumSize = new Vector2(panelW, panelH);
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));
    }
}
