using Godot;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>贴边的 24 像素动作标签，仅镜像底板，图标和数量保持正向。</summary>
internal sealed class ActionTag
{
    private readonly TextureButton _button;
    private readonly Panel _background;
    private readonly TextureRect _icon;
    private readonly ItemSlotBadgeOverlay _badges;
    private readonly int _scale;
    private readonly Color _color;
    private string? _key;
    private int _quantity;
    private double _hold;
    private double _flash;

    public ActionTag(Container parent, int scale, Color color, Action pressed)
    {
        _scale = scale;
        _color = color;
        var size = Vector2.One * (24 * scale);
        _button = new TextureButton
        {
            CustomMinimumSize = size, Visible = false, Disabled = true,
            FocusMode = Control.FocusModeEnum.None, TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        _button.Pressed += pressed;
        parent.AddChild(_button);
        _background = new Panel
        {
            Size = size, PivotOffset = size / 2, MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _background.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Tag, scale));
        _button.AddChild(_background);
        _icon = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        _button.AddChild(_icon);
        _badges = new ItemSlotBadgeOverlay(scale, 2, 2, 2, 2) { Size = size };
        _button.AddChild(_badges);
    }

    public void Flip(bool left)
    {
        _background.Scale = new Vector2(left ? -1 : 1, 1);
        CenterIcon();
    }

    private void CenterIcon()
    {
        var center = new Vector2(12 + _background.Scale.X, 12) * _scale;
        _icon.Position = (center - _icon.Size / 2).Round();
    }

    /// <summary>只在目标或数量变化时闪亮，保留小精灵的原始比例。</summary>
    /// <param name="key">物品、敌人或楼梯动作标识。</param>
    /// <param name="texture">未放大的像素贴图。</param>
    /// <param name="tooltip">本地化悬停说明。</param>
    /// <param name="quantity">物品堆叠数量。</param>
    public void Show(string key, Texture2D? texture, string tooltip, int quantity = 1)
    {
        if (_key != key || _quantity != quantity) _flash = 0.5;
        _key = key;
        _quantity = quantity;
        _hold = 0;
        _button.Visible = true;
        _button.MouseFilter = Control.MouseFilterEnum.Stop;
        _button.TooltipText = tooltip;
        _background.Visible = _icon.Visible = _badges.Visible = true;
        _icon.Texture = texture;
        var size = texture?.GetSize() ?? Vector2.Zero;
        _icon.Size = (size * (_scale * 20f / Math.Max(20f, Math.Max(size.X, size.Y)))).Round();
        CenterIcon();
        _badges.SetBadges(null, null, quantity > 1 ? new BadgeEntry(quantity.ToString(), Colors.White) : null, null);
    }

    /// <summary>攻击目标短暂消失时保留空位，避免拾取标签突然移到手指下方。</summary>
    /// <param name="hold">保留布局的秒数，期间点击穿透。</param>
    public void Hide(double hold = 0)
    {
        if (_key == null) return;
        _key = null;
        _button.Disabled = true;
        _button.MouseFilter = Control.MouseFilterEnum.Ignore;
        _background.Visible = _icon.Visible = _badges.Visible = false;
        _hold = hold;
        _button.Visible = hold > 0;
    }

    /// <summary>在动画锁期间淡化图标并禁用点击。</summary>
    /// <param name="ready">英雄是否可以接收操作。</param>
    /// <param name="delta">本帧耗时（秒）。</param>
    public void Update(bool ready, double delta)
    {
        if (!_button.Visible) return;
        if (_key == null)
        {
            if ((_hold -= delta) <= 0) _button.Visible = false;
            return;
        }
        _button.Disabled = !ready;
        _icon.Modulate = ready ? Colors.White : new Color(1, 1, 1, 0.3f);
        _flash = Math.Max(0, _flash - delta);
        _background.Modulate = _button.ButtonPressed ? _color.Darkened(0.3f) : _color.Lerp(Colors.White, (float)_flash * 2);
    }
}
