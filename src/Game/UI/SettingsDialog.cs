using Godot;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Input;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 WndSettings 的全屏居中设置弹窗：
/// 顶部 6 个原版图标页签（显示 / 界面 / 输入 / 数据 / 音频 / 语言），
/// 包含原版界面尺寸（移动 / 平板 / 完整）与 UI 缩放倍率（自动 / 2X / 3X / 4X），
/// 所有修改实时保存至 user://settings.json 并通知当前场景刷新。
/// </summary>
public partial class SettingsDialog : Control
{
    public static int LastTabIndex { get; private set; }

    private readonly GameApp _app = GameApp.Instance;

    private VBoxContainer _shell = null!;
    private PanelContainer _panel = null!;
    private HBoxContainer _tabBar = null!;
    private ScrollContainer _scroll = null!;
    private VBoxContainer _tabContent = null!;
    private KeyBindingsDialog _keyBindingsDialog = null!;
    private readonly List<(Button Btn, TextureRect Icon)> _tabButtons = [];

    public event Action? Closed;
    public event Action? DataReloaded;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.68f) };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        _shell = new VBoxContainer();
        _shell.AddThemeConstantOverride("separation", 0);
        center.AddChild(_shell);

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _shell.AddChild(_panel);

        _tabBar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center, MouseFilter = MouseFilterEnum.Ignore };
        _tabBar.AddThemeConstantOverride("separation", 2);
        _shell.AddChild(_tabBar);

        _scroll = new ScrollContainer
        {
            HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        _panel.AddChild(_scroll);

        _tabContent = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _scroll.AddChild(_tabContent);

        _keyBindingsDialog = new KeyBindingsDialog();
        _keyBindingsDialog.Applied += () =>
        {
            if (Visible) RebuildLayout();
        };
        _keyBindingsDialog.Closed += () =>
        {
            if (Visible) RebuildLayout();
        };
        AddChild(_keyBindingsDialog);

        PixelUiFactory.ConfigureFullscreenModal(this);
        var vp = GetViewport();
        if (vp != null)
            vp.SizeChanged += OnViewportResized;
    }

    public void Open()
    {
        RebuildLayout();
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        if (_keyBindingsDialog.Visible) _keyBindingsDialog.Close();
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || _keyBindingsDialog.Visible || !PixelUiFactory.IsEscapePressed(@event))
            return;

        Close();
        GetViewport().SetInputAsHandled();
    }

    private void OnViewportResized()
    {
        if (Visible)
            RebuildLayout();
    }

    public void RebuildLayout()
    {
        if (!IsInsideTree()) return;
        var viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);

        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        bool landscape = PixelUiFactory.IsLandscape(viewSize);

        // 先构建当前页签内容以测量实际所需最大宽度，再联动撑开面板与底部 TabBar
        RenderCurrentTab(scale, landscape);
        float measuredContentW = _tabContent.GetCombinedMinimumSize().X + 20f;
        float baseLogicalW = landscape ? 223f : 122f;
        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(
            viewSize, scale, ChromeType.TabSet, chromeScale, baseLogicalW, measuredContentW, 0.92f);

        float targetH = landscape ? 176f * scale : 210f * scale;
        float maxH = MathF.Max(260f, viewSize.Y * 0.84f);
        float panelH = MathF.Min(targetH, maxH);

        _shell.AddThemeConstantOverride("separation", -6 * chromeScale);
        _panel.CustomMinimumSize = new Vector2(panelW, panelH);
        _panel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.TabSet, chromeScale));

        BuildTabButtons(scale, landscape, panelW);
    }

    private void BuildTabButtons(int scale, bool landscape, float panelW)
    {
        foreach (Node child in _tabBar.GetChildren()) child.QueueFree();
        _tabButtons.Clear();

        var tabIcons = new[]
        {
            landscape ? UiIcon.DisplayLand : UiIcon.DisplayPort,
            UiIcon.Prefs,
            UiIcon.Keyboard,
            UiIcon.Data,
            UiIcon.Audio,
            UiIcon.Langs
        };

        int chromeScale = Math.Clamp(scale, 2, 3);
        int iconScale = Math.Clamp(scale, 2, 4);
        _tabBar.AddThemeConstantOverride("separation", chromeScale);

        // 对照 WndTabbed.layoutTabs(): 宽度扣掉两侧透明边缘，均分 6 个页签
        float fullWidth = panelW - 2f * chromeScale;
        float tabW = MathF.Max(36f, MathF.Floor((fullWidth - (tabIcons.Length - 1) * chromeScale) / tabIcons.Length));
        float tabH = 25f * chromeScale;

        for (int i = 0; i < tabIcons.Length; i++)
        {
            int idx = i;
            var btn = new Button
            {
                CustomMinimumSize = new Vector2(tabW, tabH),
                FocusMode = FocusModeEnum.None,
                MouseFilter = MouseFilterEnum.Stop
            };
            var icon = new TextureRect
            {
                Texture = PixelUiFactory.GetIcon(tabIcons[i], iconScale),
                StretchMode = TextureRect.StretchModeEnum.KeepCentered,
                TextureFilter = TextureFilterEnum.Nearest,
                MouseFilter = MouseFilterEnum.Ignore
            };
            icon.SetAnchorsPreset(LayoutPreset.FullRect);
            btn.AddChild(icon);

            btn.Pressed += () =>
            {
                LastTabIndex = idx;
                RebuildLayout();
            };
            _tabButtons.Add((btn, icon));
            _tabBar.AddChild(btn);
        }
        UpdateTabHighlight(scale);
    }

    private void UpdateTabHighlight(int scale)
    {
        int chromeScale = Math.Clamp(scale, 2, 3);
        for (int i = 0; i < _tabButtons.Count; i++)
        {
            bool selected = i == LastTabIndex;
            var (btn, icon) = _tabButtons[i];

            ChromeType chrome = selected ? ChromeType.TabSelected : ChromeType.TabUnselected;
            Color normalTint = Colors.White;
            Color hoverTint = selected ? Colors.White : new Color(1.12f, 1.12f, 1.15f, 1f);
            Color pressedTint = selected ? Colors.White : new Color(1.22f, 1.22f, 1.25f, 1f);

            var normal = PixelUiFactory.GetChromeStyle(chrome, chromeScale, normalTint, 2, 2);
            var hover = PixelUiFactory.GetChromeStyle(chrome, chromeScale, hoverTint, 2, 2);
            var pressed = PixelUiFactory.GetChromeStyle(chrome, chromeScale, pressedTint, 2, 2);

            btn.AddThemeStyleboxOverride("normal", normal);
            btn.AddThemeStyleboxOverride("hover", hover);
            btn.AddThemeStyleboxOverride("focus", normal);
            btn.AddThemeStyleboxOverride("pressed", pressed);
            btn.AddThemeStyleboxOverride("disabled", normal);
            btn.Modulate = Colors.White;

            icon.Modulate = selected ? Colors.White : new Color(1f, 1f, 1f, 0.65f);
            icon.OffsetTop = selected ? 2f * chromeScale : 0f;
        }
    }

    private void RenderCurrentTab(int scale, bool landscape)
    {
        foreach (Node child in _tabContent.GetChildren())
        {
            _tabContent.RemoveChild(child);
            child.QueueFree();
        }

        var vbox = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        vbox.AddThemeConstantOverride("separation", 6);
        _tabContent.AddChild(vbox);

        switch (LastTabIndex)
        {
            case 0:
                BuildDisplayTab(vbox, scale, landscape);
                break;
            case 1:
                BuildUiTab(vbox, scale, landscape);
                break;
            case 2:
                BuildInputTab(vbox, scale);
                break;
            case 3:
                BuildDataTab(vbox, scale);
                break;
            case 4:
                BuildAudioTab(vbox, scale);
                break;
            default:
                BuildLangsTab(vbox, scale);
                break;
        }
    }

    private static void AddTabTitle(VBoxContainer box, string titleText, int scale)
    {
        var title = new Label
        {
            Text = titleText,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        title.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 5 + 6, 16, 24));
        title.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        box.AddChild(title);

        box.AddChild(new ColorRect
        {
            CustomMinimumSize = new Vector2(0f, 2f),
            Color = new Color(0.08f, 0.08f, 0.1f, 0.9f)
        });
    }

    private void BuildDisplayTab(VBoxContainer box, int scale, bool landscape)
    {
        var s = _app.Settings;
        AddTabTitle(box, _app.Text("ui.settings.display.title"), scale);

        box.AddChild(PixelUiFactory.CreatePixelCheckBox(
            _app.Text("ui.settings.display.fullscreen"),
            s.Fullscreen, scale, val =>
            {
                s.Fullscreen = val;
                s.ApplyAndNotify();
            }));

        box.AddChild(new ColorRect { CustomMinimumSize = new Vector2(0f, 2f), Color = new Color(0.1f, 0.1f, 0.12f, 0.8f) });

        var grid = new GridContainer { Columns = landscape ? 2 : 1, SizeFlagsHorizontal = SizeFlags.ExpandFill };
        grid.AddThemeConstantOverride("h_separation", 8);
        grid.AddThemeConstantOverride("v_separation", 6);
        box.AddChild(grid);

        grid.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.display.brightness"),
            _app.Text("ui.settings.display.dark"),
            _app.Text("ui.settings.display.bright"),
            -1, 1, s.Brightness, scale, val =>
            {
                s.Brightness = val;
                s.ApplyAndNotify();
            }));

        grid.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.display.visual_grid"),
            _app.Text("ui.settings.off"),
            _app.Text("ui.settings.high"),
            -1, 2, s.VisualGrid, scale, val =>
            {
                s.VisualGrid = val;
                s.ApplyAndNotify();
            }));

        grid.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.display.camera_follow"),
            _app.Text("ui.settings.low"),
            _app.Text("ui.settings.high"),
            1, 4, s.CameraFollow, scale, val =>
            {
                s.CameraFollow = val;
                s.ApplyAndNotify();
            }));

        grid.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.display.screenshake"),
            _app.Text("ui.settings.off"),
            _app.Text("ui.settings.high"),
            0, 4, s.ScreenShake, scale, val =>
            {
                s.ScreenShake = val;
                s.ApplyAndNotify();
            }));
    }

    private void BuildUiTab(VBoxContainer box, int scale, bool landscape)
    {
        var s = _app.Settings;
        AddTabTitle(box, _app.Text("ui.settings.ui.title"), scale);

        box.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.ui.mode"),
            _app.Text("ui.settings.ui.mobile"),
            _app.Text("ui.settings.ui.full"),
            0, 2, s.InterfaceSize, scale, val =>
            {
                s.InterfaceSize = val;
                s.ApplyAndNotify();
                Callable.From(RebuildLayout).CallDeferred();
            }));

        var scalePanel = new PanelContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scalePanel.AddThemeStyleboxOverride("panel",
            PixelUiFactory.GetChromeStyle(ChromeType.GreyButton, scale, new Color(0.88f, 0.88f, 0.9f), 6, 4));
        box.AddChild(scalePanel);

        var scaleBox = new VBoxContainer();
        scaleBox.AddThemeConstantOverride("separation", 3);
        scalePanel.AddChild(scaleBox);

        var scaleTitle = new Label
        {
            Text = _app.Text("ui.settings.ui.scale"),
            HorizontalAlignment = HorizontalAlignment.Center
        };
        scaleTitle.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 12, 18));
        scaleTitle.AddThemeColorOverride("font_color", new Color(1f, 0.92f, 0.65f));
        scaleBox.AddChild(scaleTitle);

        var scaleRow = new HBoxContainer();
        scaleRow.AddThemeConstantOverride("separation", 4);
        scaleBox.AddChild(scaleRow);

        int[] choices = [0, 2, 3, 4];
        foreach (int ch in choices)
        {
            int captured = ch;
            bool selected = s.UiScale == captured;
            string label = captured == 0 ? _app.Text("ui.settings.ui.scale_auto") : $"{captured}X";
            var b = new Button
            {
                Text = label,
                SizeFlagsHorizontal = SizeFlags.ExpandFill,
                CustomMinimumSize = new Vector2(0f, Math.Max(26f, 9f * scale)),
                FocusMode = FocusModeEnum.None
            };
            b.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 12, 16));
            PixelUiFactory.ApplyButtonChrome(b, selected ? ChromeType.RedButton : ChromeType.ToastTrHeavy, Math.Max(2, scale - 1), 4, 2);
            b.AddThemeColorOverride("font_color", selected ? new Color(1f, 0.94f, 0.38f) : new Color(0.9f, 0.9f, 0.92f));
            b.Pressed += () =>
            {
                s.UiScale = captured;
                s.ApplyAndNotify();
                RebuildLayout();
            };
            scaleRow.AddChild(b);
        }

        box.AddChild(PixelUiFactory.CreatePixelCheckBox(
            _app.Text("ui.settings.ui.flip_indicators"),
            s.FlipTags, scale, val =>
            {
                s.FlipTags = val;
                s.ApplyAndNotify();
            }));
    }

    private void BuildInputTab(VBoxContainer box, int scale)
    {
        AddTabTitle(box, _app.Text("ui.settings.input.title"), scale);

        var kb = _app.Settings.KeyBindings;
        kb.EnsureComplete();

        int btnScale = Math.Clamp(scale, 2, 3);
        string schemeKey = kb.ActiveScheme switch
        {
            KeyBindingsConfig.SchemeViNumpad => "ui.settings.input.scheme_vi",
            KeyBindingsConfig.SchemeCustom => "ui.settings.input.scheme_custom",
            _ => "ui.settings.input.scheme_wasd"
        };

        var summaryLbl = new Label
        {
            Text = _app.Text("ui.settings.input.current_scheme", new Dictionary<string, object?>
            {
                ["scheme"] = _app.Text(schemeKey)
            }),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        summaryLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 3, 12, 17));
        summaryLbl.AddThemeColorOverride("font_color", new Color(0.94f, 0.93f, 0.88f));
        box.AddChild(summaryLbl);

        var hintLbl = new Label
        {
            Text = _app.Text("ui.settings.input.bindings_hint"),
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        hintLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 11, 15));
        hintLbl.AddThemeColorOverride("font_color", new Color(0.75f, 0.78f, 0.82f));
        box.AddChild(hintLbl);

        var openBindingsBtn = new Button
        {
            Text = _app.Text("ui.settings.input.open_bindings"),
            Icon = PixelUiFactory.GetIcon(UiIcon.Keyboard, Math.Max(1, scale - 1)),
            CustomMinimumSize = new Vector2(0f, Math.Max(34f, 18f * scale)),
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            FocusMode = FocusModeEnum.None
        };
        openBindingsBtn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 4, 13, 18));
        PixelUiFactory.ApplyButtonChrome(openBindingsBtn, ChromeType.RedButton, btnScale, 8, 4);
        openBindingsBtn.Pressed += () => _keyBindingsDialog.Open();
        box.AddChild(openBindingsBtn);

        var conflicts = kb.DetectConflicts();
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
                PixelUiFactory.GetChromeStyle(ChromeType.ToastTrHeavy, Math.Max(2, scale - 1), new Color(1f, 0.35f, 0.35f), 8, 5));
            var conflictLbl = new Label
            {
                Text = _app.Text("ui.settings.input.conflict_banner", new Dictionary<string, object?>
                {
                    ["count"] = conflicts.Count,
                    ["detail"] = string.Join("  ", details)
                }),
                AutowrapMode = TextServer.AutowrapMode.WordSmart
            };
            conflictLbl.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 3 + 4, 11, 15));
            conflictLbl.AddThemeColorOverride("font_color", new Color(1f, 0.42f, 0.42f));
            conflictBanner.AddChild(conflictLbl);
            box.AddChild(conflictBanner);
        }
    }

    private void BuildDataTab(VBoxContainer box, int scale)
    {
        AddTabTitle(box, _app.Text("ui.settings.data.title"), scale);

        string savesDir = ProjectSettings.GlobalizePath("user://saves");
        var info = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            ScrollActive = false
        };
        info.AddThemeFontSizeOverride("normal_font_size", Math.Clamp(scale * 3 + 5, 12, 16));

        var modNames = string.Join("、", _app.Data.LoadedMods.Select(m => $"{m.Name} ({m.Id} v{m.Version})"));
        info.Text =
            $"[color=#FFE488]{_app.Text("ui.settings.data.saves_path")}[/color]\n{savesDir}\n\n" +
            $"[color=#FFE488]{_app.Text("ui.settings.data.mods_path")}[/color]\n{_app.Files.GlobalizedModsPath}\n\n" +
            $"[color=#FFE488]{_app.Text("ui.settings.data.loaded_mods", new Dictionary<string, object?> { ["count"] = _app.Data.LoadedMods.Count })}[/color]\n{modNames}";
        box.AddChild(info);

        var reloadBtn = new Button
        {
            Text = _app.Text("ui.settings.data.reload"),
            Icon = PixelUiFactory.GetIcon(UiIcon.Data, Math.Max(1, scale - 1)),
            CustomMinimumSize = new Vector2(0f, Math.Max(34f, 13f * scale))
        };
        PixelUiFactory.ApplyButtonChrome(reloadBtn, ChromeType.RedButton, Math.Clamp(scale, 2, 3));
        reloadBtn.Pressed += () =>
        {
            _app.ReloadAllData(_app.CurrentLocale);
            DataReloaded?.Invoke();
            RebuildLayout();
        };
        box.AddChild(reloadBtn);

        box.AddChild(PixelUiFactory.CreatePixelCheckBox(
            _app.Text("ui.settings.data.unlock_all_journal"),
            _app.Settings.UnlockAllJournal,
            scale,
            val =>
            {
                _app.Settings.UnlockAllJournal = val;
                _app.Settings.ApplyAndNotify();
            }));
    }

    private void BuildAudioTab(VBoxContainer box, int scale)
    {
        var s = _app.Settings;
        AddTabTitle(box, _app.Text("ui.settings.audio.title"), scale);

        box.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.audio.music_vol"),
            "0", "10", 0, 10, s.MusicVolume, scale, val =>
            {
                s.MusicVolume = val;
                s.ApplyAndNotify();
            }));

        box.AddChild(PixelUiFactory.CreatePixelCheckBox(
            _app.Text("ui.settings.audio.music_mute"),
            s.MusicMute, scale, val =>
            {
                s.MusicMute = val;
                s.ApplyAndNotify();
            }));

        box.AddChild(PixelUiFactory.CreateOptionSlider(
            _app.Text("ui.settings.audio.sfx_vol"),
            "0", "10", 0, 10, s.SfxVolume, scale, val =>
            {
                s.SfxVolume = val;
                s.ApplyAndNotify();
            }));

        box.AddChild(PixelUiFactory.CreatePixelCheckBox(
            _app.Text("ui.settings.audio.sfx_mute"),
            s.SfxMute, scale, val =>
            {
                s.SfxMute = val;
                s.ApplyAndNotify();
            }));
    }

    private void BuildLangsTab(VBoxContainer box, int scale)
    {
        AddTabTitle(box, _app.Text("ui.settings.langs.title"), scale);

        (string Code, string Label)[] langs =
        [
            ("zh_CN", "简体中文 (zh_CN)"),
            ("en_US", "English (en_US)")
        ];

        foreach (var (code, label) in langs)
        {
            string capturedCode = code;
            bool selected = string.Equals(_app.CurrentLocale, capturedCode, StringComparison.OrdinalIgnoreCase);
            var btn = new Button
            {
                Text = label,
                CustomMinimumSize = new Vector2(0f, Math.Max(36f, 14f * scale)),
                FocusMode = FocusModeEnum.None
            };
            btn.AddThemeFontSizeOverride("font_size", Math.Clamp(scale * 4 + 5, 14, 20));
            PixelUiFactory.ApplyButtonChrome(btn, selected ? ChromeType.RedButton : ChromeType.GreyButton, Math.Clamp(scale, 2, 3));
            btn.AddThemeColorOverride("font_color", selected ? new Color(1f, 0.92f, 0.35f) : new Color(0.95f, 0.95f, 0.95f));
            btn.Pressed += () =>
            {
                _app.SetLocale(capturedCode);
                RebuildLayout();
            };
            box.AddChild(btn);
        }
    }
}
