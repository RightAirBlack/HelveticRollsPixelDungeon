using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>带确认操作的检视窗。正文与可选参数共用滚动区，取消和确认固定在底部。</summary>
public partial class WndInfoSelection : WndInfo
{
    private ScrollContainer _scroll = null!;
    private VBoxContainer _body = null!;
    private Label _error = null!;
    private Action? _confirm;
    private float _heightLimit;

    protected override Color BackdropColor => Colors.Transparent;
    protected override float? CompactWidth => null;

    protected override VBoxContainer BuildBody(VBoxContainer box)
    {
        _scroll = new ScrollContainer { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled, FollowFocus = true };
        box.AddChild(_scroll);
        _body = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        _scroll.AddChild(_body);
        _body.MinimumSizeChanged += FitBody;
        return _body;
    }

    protected override void BuildFooter(VBoxContainer box)
    {
        _error = new Label { Visible = false, Modulate = Colors.Salmon, AutowrapMode = TextServer.AutowrapMode.WordSmart };
        box.AddChild(_error);
        var actions = new HBoxContainer();
        box.AddChild(actions);
        int scale = PixelUiFactory.GetEffectiveUiScale(GetViewportRect().Size);
        actions.AddChild(PixelUiFactory.CreateStyledButton(_app.Text("ui.cancel"), null, ChromeType.GreyButton,
            scale, Close).Button);
        actions.AddChild(PixelUiFactory.CreateStyledButton(_app.Text("ui.confirm"), null, ChromeType.RedButton,
            scale, () => _confirm?.Invoke()).Button);
    }

    protected override void ApplyLayout(AdaptiveWindowLayout layout)
    {
        base.ApplyLayout(layout);
        _heightLimit = Math.Max(60, layout.MaxContentHeight - _iconRect.CustomMinimumSize.Y - 96);
        FitBody();
    }

    private void FitBody() => _scroll.CustomMinimumSize =
        new Vector2(0, Math.Min(_heightLimit, _body.GetCombinedMinimumSize().Y + 4));

    /// <summary>每次新建一个确认窗，只有按下确认才提交；校验失败时保留当前输入。</summary>
    /// <param name="icon">与网格相同的精灵。</param>
    /// <param name="title">本地化标题。</param>
    /// <param name="description">富文本描述。</param>
    /// <param name="confirm">由调用方在提交成功后关闭工具。</param>
    /// <param name="fields">可选的附加参数面板。</param>
    public void Open(Texture2D? icon, string title, string description, Action confirm, Control? fields = null)
    {
        SetIcon(icon);
        _titleLabel.Text = title;
        if (fields != null) _body.AddChild(fields);
        _confirm = confirm;
        ShowDescription(description);
    }

    public void ShowError(string key)
    {
        _error.Text = _app.Text(key);
        _error.Visible = true;
    }
}
