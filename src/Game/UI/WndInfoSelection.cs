using Godot;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>带确认操作的检视窗。正文与可选参数共用滚动区，取消和确认固定在底部。</summary>
public partial class WndInfoSelection : WndInfo
{
    private ScrollContainer _scroll = null!;
    private VBoxContainer _body = null!;
    private Label _error = null!;
    private Button _cancelBtn = null!;
    private Button _confirmBtn = null!;
    private Action? _confirm;
    private float _heightLimit;

    protected override Color BackdropColor => new(0f, 0f, 0f, 0.35f);
    protected override float LogicalWidth => 168f;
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
        actions.AddThemeConstantOverride("separation", 6);
        box.AddChild(actions);
        int scale = PixelUiFactory.GetEffectiveUiScale(GetViewportRect().Size);
        _cancelBtn = PixelUiFactory.CreateStyledButton(_app.Text("ui.cancel"), null, ChromeType.GreyButton,
            scale, Close).Button;
        _confirmBtn = PixelUiFactory.CreateStyledButton(_app.Text("ui.confirm"), null, ChromeType.RedButton,
            scale, () => _confirm?.Invoke()).Button;
        actions.AddChild(_cancelBtn);
        actions.AddChild(_confirmBtn);
    }

    protected override void ApplyLayout(AdaptiveWindowLayout layout)
    {
        base.ApplyLayout(layout);
        var m = DungeonSceneController.ComputeDevUiMetrics(this);
        DungeonSceneController.StyleDevButton(_cancelBtn, m, primary: false);
        DungeonSceneController.StyleDevButton(_confirmBtn, m, primary: true);
        _error.AddThemeFontSizeOverride("font_size", m.BodyFontSize);
        _heightLimit = Math.Max(80f, layout.MaxContentHeight - _iconRect.CustomMinimumSize.Y - m.MinButtonHeight - 64f);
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

    /// <summary>打开支持实时物品与附魔特效预览的确认窗。</summary>
    /// <param name="icon">网格底图。</param>
    /// <param name="itemId">物品定义 ID。</param>
    /// <param name="enchantment">当前选中的附魔或刻印。</param>
    /// <param name="title">本地化标题。</param>
    /// <param name="description">富文本描述。</param>
    /// <param name="confirm">由调用方决定是否关闭窗口。</param>
    /// <param name="fields">可选附加参数面板。</param>
    public void OpenPreview(
        Texture2D? icon,
        string? itemId,
        EnchantmentDef? enchantment,
        string title,
        string description,
        Action confirm,
        Control? fields = null)
    {
        UpdatePreview(icon, itemId, enchantment);
        _titleLabel.Text = title;
        if (fields != null) _body.AddChild(fields);
        _confirm = confirm;
        ShowDescription(description);
    }

    /// <summary>刷新确认窗头部图标的实时附魔光波与摆动预览。</summary>
    /// <param name="icon">网格底图。</param>
    /// <param name="itemId">物品定义 ID。</param>
    /// <param name="enchantment">当前选中的附魔或刻印。</param>
    public void UpdatePreview(Texture2D? icon, string? itemId, EnchantmentDef? enchantment)
    {
        _iconRect.BindPreview(icon, itemId, enchantment);
        _iconRect.Visible = _iconRect.HasTexture;
    }

    public void ShowError(string key)
    {
        _error.Text = _app.Text(key);
        _error.Visible = true;
    }
}
