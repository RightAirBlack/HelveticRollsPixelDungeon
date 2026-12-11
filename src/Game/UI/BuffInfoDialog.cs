using Godot;
using HelveticRolls.Core.Actors;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;


public partial class BuffInfoDialog : Control
{
    private const int UiScale = 3;
    private readonly GameApp _app = GameApp.Instance;

    private PanelContainer _panel = null!;
    private TextureRect _iconRect = null!;
    private Label _titleLabel = null!;
    private Label _durationLabel = null!;
    private RichTextLabel _descLabel = null!;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = new Color(0f, 0f, 0f, 0.52f) };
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

        _panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, UiScale));
        center.AddChild(_panel);
        PixelUiFactory.ConfigureFullscreenModal(this);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        _panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 10);
        box.AddChild(header);

        _iconRect = new TextureRect
        {
            CustomMinimumSize = new Vector2(56f, 56f),
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(_iconRect);

        var nameCol = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        header.AddChild(nameCol);

        _titleLabel = new Label();
        _titleLabel.AddThemeFontSizeOverride("font_size", 20);
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        nameCol.AddChild(_titleLabel);

        _durationLabel = new Label();
        _durationLabel.AddThemeFontSizeOverride("font_size", 13);
        _durationLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.9f, 1f));
        nameCol.AddChild(_durationLabel);

        _descLabel = new RichTextLabel
        {
            BbcodeEnabled = true,
            FitContent = true,
            SizeFlagsVertical = SizeFlags.ExpandFill
        };
        box.AddChild(_descLabel);
    }

    public void Open(Buff buff)
    {
        var viewSize = GetViewportRect().Size;
        if (viewSize.X <= 1f || viewSize.Y <= 1f) viewSize = new Vector2(1152f, 648f);
        int scale = PixelUiFactory.GetEffectiveUiScale(viewSize);
        int chromeScale = Math.Clamp(scale, 2, 3);
        float panelW = PixelUiFactory.ComputeAdaptiveWindowWidth(viewSize, scale, ChromeType.Window, chromeScale, 125f, 0f, 0.88f);
        _panel.CustomMinimumSize = new Vector2(panelW, 0f);
        _panel.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Window, chromeScale));

        if (PixelUiFactory.GetBuffIcon(buff, large: true, scale: UiScale) is { } iconTex)
        {
            _iconRect.Texture = iconTex;
            _iconRect.Visible = true;
        }
        else
        {
            _iconRect.Visible = false;
        }

        _titleLabel.Text = _app.Text(buff.Definition.NameKey);
        _durationLabel.Text = buff.Remaining > 0
            ? _app.Text("ui.buff_info.remaining", new Dictionary<string, object?> { ["turns"] = buff.Remaining })
            : _app.Text("ui.buff_info.permanent");
        _descLabel.Text = _app.BbCode(buff.Definition.DescriptionKey);
        Visible = true;
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
