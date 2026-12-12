using Godot;
using HelveticRolls.Core.Actors;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;


public partial class BuffInfoDialog : Control
{
    private readonly GameApp _app = GameApp.Instance;

    private AdaptiveWindowHandle _adaptiveHandle = null!;
    private Buff? _buff;
    private TextureRect _iconRect = null!;
    private Label _titleLabel = null!;
    private Label _durationLabel = null!;
    private PixelRichText _descLabel = null!;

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

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(panel);
        PixelUiFactory.ConfigureFullscreenModal(this);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 10);
        panel.AddChild(box);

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

        _titleLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.45f));
        nameCol.AddChild(_titleLabel);

        _durationLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _durationLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.9f, 1f));
        nameCol.AddChild(_durationLabel);

        _descLabel = new PixelRichText();
        box.AddChild(_descLabel);
        _adaptiveHandle = AdaptiveWindowHelper.Bind(this, panel, _descLabel, new()
        {
            BaseLogicalWidth = 125f,
            CompactMinLogicalWidth = 96f,
            OnApplyLayout = ApplyLayout
        });
    }

    /// <summary>按当前边框倍率重新取图，标题与剩余回合随正文一起缩放。</summary>
    private void ApplyLayout(AdaptiveWindowLayout layout)
    {
        if (_buff == null) return;
        _iconRect.Texture = PixelUiFactory.GetBuffIcon(_buff, large: true, scale: layout.ChromeScale);
        _iconRect.Visible = _iconRect.Texture != null;
        _iconRect.CustomMinimumSize = Vector2.One * (16f * layout.ChromeScale + 8f);
        _titleLabel.AddThemeFontSizeOverride("font_size", layout.FontSize + 4);
        _durationLabel.AddThemeFontSizeOverride("font_size", Math.Max(12, layout.FontSize - 3));
    }

    public void Open(Buff buff)
    {
        _buff = buff;
        _titleLabel.Text = _app.Text(buff.Def.NameKey);
        _durationLabel.Text = buff.Remaining > 0
            ? _app.Text("ui.buff_info.remaining", new Dictionary<string, object?> { ["turns"] = buff.Remaining })
            : _app.Text("ui.buff_info.permanent");
        _descLabel.SetRichText($"${buff.Def.DescriptionKey}");
        Visible = true;
        _adaptiveHandle.RequestRelayout();
    }

    public void Close()
    {
        if (!Visible) return;
        Visible = false;
        _buff = null;
        Closed?.Invoke();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (!Visible || !PixelUiFactory.IsEscapePressed(@event)) return;
        Close();
        GetViewport().SetInputAsHandled();
    }
}
