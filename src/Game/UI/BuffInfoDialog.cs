using Godot;
using HelveticRolls.Core.Actors;

namespace HelveticRollsPixelDungeon.UI;

public partial class BuffInfoDialog : WndInfo
{
    private Buff? _buff;
    private Label _durationLabel = null!;
    protected override float LogicalWidth => 125f;
    protected override float? CompactWidth => 96f;

    protected override void BuildHeader(VBoxContainer titles, VBoxContainer box)
    {
        _durationLabel = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart };
        _durationLabel.AddThemeColorOverride("font_color", new Color(0.75f, 0.9f, 1f));
        titles.AddChild(_durationLabel);
    }

    /// <summary>按当前边框倍率重新取图，标题与剩余回合随正文一起缩放。</summary>
    protected override void ApplyLayout(AdaptiveWindowLayout layout)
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
        if (Visible && ReferenceEquals(_buff, buff))
        {
            Close();
            return;
        }
        _buff = buff;
        _titleLabel.Text = _app.Text(buff.Def.NameKey);
        _durationLabel.Text = buff.Remaining > 0
            ? _app.Text("ui.buff_info.remaining", new Dictionary<string, object?> { ["turns"] = buff.Remaining })
            : _app.Text("ui.buff_info.permanent");
        ShowDescription($"${buff.Def.DescriptionKey}");
    }

    public override void Close()
    {
        _buff = null;
        base.Close();
    }
}
