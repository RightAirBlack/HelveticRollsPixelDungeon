using Godot;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>贴边的 24 像素动作标签，仅镜像底板，图标和数量保持正向。</summary>
internal sealed class ActionTag
{
    private readonly TextureButton _button;
    private readonly Panel _background;
    private readonly ItemSpriteControl _icon;
    private ItemSpriteControl? _offHand;
    private readonly ItemSlotBadgeOverlay _badges;
    private int _scale;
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
        _icon = new ItemSpriteControl
        {
            ScaleMode = ItemSpriteScaleMode.IntegerScale,
            IconScale = scale,
            Size = Vector2.One * (16 * scale)
        };
        _button.AddChild(_icon);
        _badges = new ItemSlotBadgeOverlay(scale, 2, 2, 2, 2) { Size = size };
        _button.AddChild(_badges);
    }

    /// <summary>旋转屏幕时同步调整标签、触摸区、角标及两手图标，不改变正在执行的动作。</summary>
    /// <param name="scale">由可用高度确定的整数倍率。</param>
    public void SetScale(int scale)
    {
        if (scale == _scale) return;
        float ratio = (float)scale / _scale;
        _scale = scale;
        var size = Vector2.One * (24 * scale);
        _button.CustomMinimumSize = size;
        _background.Size = _badges.Size = size;
        _background.PivotOffset = size / 2;
        _background.AddThemeStyleboxOverride("panel", PixelUiFactory.GetChromeStyle(ChromeType.Tag, scale));
        _badges.SetBasePixelScale(scale);
        _icon.IconScale = scale;
        _icon.Size = (_icon.Size * ratio).Round();
        if (_offHand != null) _offHand.Size = Vector2.One * (8 * scale);
        CenterIcon();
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
        if (_offHand != null)
            _offHand.Position = (center + Vector2.One * (9 * _scale) - _offHand.Size).Round();
    }

    /// <summary>主手居中，副手半尺寸叠在右下角。两个图标共用标签的点击区与忙碌状态。</summary>
    /// <param name="app">贴图和本地化服务。</param>
    /// <param name="inventory">当前英雄的实际装备槽。</param>
    public void ShowWeapons(GameApp app, Inventory inventory)
    {
        var main = inventory.Equipped(EquipmentSlot.Weapon);
        var off = inventory.Equipped(EquipmentSlot.SecondaryWeapon);
        if (main == null || off == null || !inventory.CanSwitchWeapon())
        {
            Hide();
            return;
        }

        if (_offHand == null)
        {
            _offHand = new ItemSpriteControl
            {
                ScaleMode = ItemSpriteScaleMode.FitContainer
            };
            _button.AddChild(_offHand);
        }

        string tooltip = app.Text("ui.hud.switch_weapon", new Dictionary<string, object?>
        {
            ["main"] = ItemDisplayHelper.ResolveDisplayName(app, main, includeCount: false),
            ["off"] = ItemDisplayHelper.ResolveDisplayName(app, off, includeCount: false)
        });
        ShowTag($"{main.Id}|{off.Id}", tooltip, 1);
        _offHand.Visible = true;
        _icon.IconScale = _scale;
        _icon.Size = Vector2.One * (16 * _scale);
        _icon.BindItem(main);
        _offHand.Size = Vector2.One * (8 * _scale);
        _offHand.BindItem(off);
        CenterIcon();
    }

    /// <summary>展示可拾取地面物品的动作标签，保留完整附魔与摆动特效。</summary>
    /// <param name="item">脚下的物品实例。</param>
    /// <param name="tooltip">本地化悬停说明。</param>
    public void ShowItem(ItemInstance item, string tooltip)
    {
        ShowTag(item.Id, tooltip, item.Quantity);
        if (_offHand != null) _offHand.Visible = false;
        _icon.IconScale = _scale;
        _icon.Size = Vector2.One * (16 * _scale);
        _icon.BindItem(item);
        if (!_icon.HasTexture)
            _icon.BindPlainTexture(PixelUiFactory.GetIcon(UiIcon.BackpackLrg, 1));
        CenterIcon();
    }

    /// <summary>只在目标或数量变化时闪亮，保留小精灵的原始比例。</summary>
    /// <param name="key">物品、敌人或楼梯动作标识。</param>
    /// <param name="texture">未放大的像素贴图。</param>
    /// <param name="tooltip">本地化悬停说明。</param>
    /// <param name="quantity">物品堆叠数量。</param>
    public void Show(string key, Texture2D? texture, string tooltip, int quantity = 1)
    {
        ShowTag(key, tooltip, quantity);
        if (_offHand != null) _offHand.Visible = false;
        _icon.IconScale = _scale;
        _icon.Size = Vector2.One * (20 * _scale);
        _icon.BindPlainTexture(texture);
        CenterIcon();
    }

    private void ShowTag(string key, string tooltip, int quantity)
    {
        if (_key != key || _quantity != quantity) _flash = 0.5;
        _key = key;
        _quantity = quantity;
        _hold = 0;
        _button.Visible = true;
        _button.MouseFilter = Control.MouseFilterEnum.Stop;
        _button.TooltipText = tooltip;
        _background.Visible = _icon.Visible = _badges.Visible = true;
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
        if (_offHand != null) _offHand.Visible = false;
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
        if (_offHand != null) _offHand.Modulate = _icon.Modulate;
        _flash = Math.Max(0, _flash - delta);
        _background.Modulate = _button.ButtonPressed ? _color.Darkened(0.3f) : _color.Lerp(Colors.White, (float)_flash * 2);
    }
}
