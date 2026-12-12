using Godot;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>检视窗共用像素标题、图标、富文本和关闭行为；子类只补充状态栏、交互区与布局约束。</summary>
public abstract partial class WndInfo : Control
{
    protected readonly GameApp _app = GameApp.Instance;
    private AdaptiveWindowHandle _adaptiveHandle = null!;
    protected TextureRect _iconRect = null!;
    protected Label _titleLabel = null!;
    private PixelRichText _descLabel = null!;

    protected virtual void BuildHeader(VBoxContainer titles, VBoxContainer box) { }
    protected virtual VBoxContainer BuildBody(VBoxContainer box) => box;
    protected virtual void BuildFooter(VBoxContainer box) { }
    protected virtual Color BackdropColor => new(0f, 0f, 0f, 0.55f);
    protected virtual float LogicalWidth => 145f;
    protected virtual float? CompactWidth => 105f;

    public event Action? Closed;

    public override void _Ready()
    {
        Theme = ThemeFactory.GetDefaultTheme();
        SetAnchorsPreset(LayoutPreset.FullRect);
        Visible = false;

        var backdrop = new ColorRect { Color = BackdropColor };
        AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        backdrop.GuiInput += @event =>
        {
            if (@event is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.Left })
                Close();
        };
        PixelUiFactory.ConfigureFullscreenModal(this);

        var center = new CenterContainer { MouseFilter = MouseFilterEnum.Ignore };
        AddChild(center);
        center.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);

        var panel = new PanelContainer { MouseFilter = MouseFilterEnum.Stop };
        center.AddChild(panel);

        var box = new VBoxContainer();
        box.AddThemeConstantOverride("separation", 8);
        panel.AddChild(box);

        var header = new HBoxContainer();
        header.AddThemeConstantOverride("separation", 8);
        box.AddChild(header);

        _iconRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            TextureFilter = TextureFilterEnum.Nearest
        };
        header.AddChild(_iconRect);

        _titleLabel = new Label
        {
            SizeFlagsHorizontal = SizeFlags.ExpandFill,
            AutowrapMode = TextServer.AutowrapMode.WordSmart
        };
        _titleLabel.AddThemeColorOverride("font_color", new Color(1f, 0.88f, 0.35f));
        var titles = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        header.AddChild(titles);
        titles.AddChild(_titleLabel);
        BuildHeader(titles, box);

        _descLabel = new PixelRichText();
        BuildBody(box).AddChild(_descLabel);
        BuildFooter(box);
        _adaptiveHandle = AdaptiveWindowHelper.Bind(this, panel, _descLabel, new()
        {
            BaseLogicalWidth = LogicalWidth,
            CompactMinLogicalWidth = CompactWidth,
            MinContentWidthProvider = scale => (_iconRect.Visible ? 16f * Math.Max(2, scale) + 8f : 0f)
                + _titleLabel.GetThemeFont("font").GetStringSize(_titleLabel.Text,
                    fontSize: Math.Clamp(scale * 5 + 4, 16, 22)).X,
            OnApplyLayout = ApplyLayout
        });
    }

    public virtual void Close()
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

    protected void ShowDescription(string source)
    {
        _descLabel.SetRichText(source);
        Visible = true;
        _adaptiveHandle.RequestRelayout();
    }

    protected virtual void ApplyLayout(AdaptiveWindowLayout layout)
    {
        _iconRect.CustomMinimumSize = Vector2.One * (16f * Math.Max(2, layout.Scale));
        _titleLabel.AddThemeFontSizeOverride("font_size", Math.Clamp(layout.Scale * 5 + 4, 16, 22));
    }

    protected void SetIcon(Texture2D? tex)
    {
        _iconRect.Texture = tex;
        _iconRect.Visible = tex != null;
    }
}
