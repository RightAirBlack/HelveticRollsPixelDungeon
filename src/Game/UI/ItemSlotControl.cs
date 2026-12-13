using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Rankings;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.Rendering;

namespace HelveticRollsPixelDungeon.UI;

/// <summary>
/// 严格复刻原版 ItemSlot + InventorySlot 的像素物品槽控件：
/// - 纯色半透明 ColorRect 底板（NORMAL 0x99474747 / EQUIPPED 0x9991938C），点击高亮 1.5x
/// - ExpandMode.IgnoreSize + Nearest 像素缩放，保证物品图标与空装备占位轮廓保持一致整数尺寸严格居中
/// - 四角角标使用原版 pixel_font.png 位图按 1:1 UI 缩放渲染（过长或同排撞车时才缩小）：左下数量、右上 :STR、右下 +N/-N
/// </summary>
public partial class ItemSlotControl : Control
{

    private static readonly Color BgNormal = new(0x47 / 255f, 0x47 / 255f, 0x47 / 255f, 0x99 / 255f);
    private static readonly Color BgEquipped = new(0x91 / 255f, 0x93 / 255f, 0x8C / 255f, 0x99 / 255f);
    private static readonly Color BgCursed = new(0.55f, 0.22f, 0.34f, 0x99 / 255f);
    private static readonly Color BgBlessed = new(0.28f, 0.45f, 0.62f, 0x99 / 255f);
    private static readonly Color BgDivine = new(0.62f, 0.52f, 0.22f, 0x99 / 255f);
    private static readonly Color ColorUpgraded = new(0x44 / 255f, 1f, 0x44 / 255f);
    private static readonly Color ColorDegraded = new(1f, 0x44 / 255f, 0x44 / 255f);

    private readonly float _slotSize;
    private readonly int _iconScale;
    private readonly ColorRect _bg;
    private readonly TextureRect _iconRect;
    private readonly ItemSlotBadgeOverlay _badges;
    private readonly ColorRect _twinkleDot;
    private ItemVisualEffects.ItemGlowSpec? _glowSpec;
    private float _twinkleTimer;

    private bool _enabled;
    private bool _pressedLeft;
    private bool _pressedRight;

    public bool AllowSwing { get; init; }
    public ItemInstance? Item { get; private set; }
    public event Action<ItemInstance>? Clicked;
    public event Action<ItemInstance>? RightClicked;
    public event Action? SlotPressed;

    public ItemSlotControl(float slotSize, int? uiScale = null)
    {
        _slotSize = slotSize;
        _iconScale = uiScale.HasValue
            ? Math.Max(1, uiScale.Value)
            : Math.Max(1, (int)MathF.Round(slotSize / 25f));
        while (_iconScale > 1 && 16f * _iconScale > slotSize - 4f)
            _iconScale--;

        CustomMinimumSize = new Vector2(slotSize, slotSize);
        Size = new Vector2(slotSize, slotSize);
        MouseFilter = MouseFilterEnum.Stop;

        _bg = new ColorRect
        {
            Color = BgNormal,
            MouseFilter = MouseFilterEnum.Ignore
        };
        _bg.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        AddChild(_bg);

        _iconRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_iconRect);

        // 左下：数量；右上：力量需求；右下：强化等级（严格复刻原版 pixel_font.png 像素尺度）
        _badges = new ItemSlotBadgeOverlay(_iconScale)
        {
            Position = Vector2.Zero,
            Size = new Vector2(slotSize, slotSize)
        };
        AddChild(_badges);

        _twinkleDot = new ColorRect
        {
            Size = new Vector2(Math.Max(2f, _iconScale), Math.Max(2f, _iconScale)),
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_twinkleDot);
    }

    public void BindPlaceholder(string placeholderFrame, string? tooltip = null)
    {
        Item = null;
        _enabled = false;
        _bg.Visible = true;
        _bg.Color = BgNormal;
        _bg.Modulate = Colors.White;

        var trimmed = PixelUiFactory.GetTrimmedItemSheetFrame(placeholderFrame, scale: 1);
        ApplyCenteredIcon(trimmed);
        _iconRect.Material = null;
        _iconRect.Modulate = new Color(1f, 1f, 1f, 0.30f);
        _glowSpec = null;
        _twinkleDot.Visible = false;

        _badges.Clear();
        _badges.SetTopRightIcon(null);
        TooltipText = tooltip ?? "";
        MouseDefaultCursorShape = CursorShape.Arrow;
    }

    public void BindEmpty()
    {
        Item = null;
        _enabled = false;
        _bg.Visible = true;
        _bg.Color = BgNormal;
        _bg.Modulate = Colors.White;

        _iconRect.Texture = null;
        _iconRect.Material = null;
        _iconRect.Visible = false;
        _glowSpec = null;
        _twinkleDot.Visible = false;
        _badges.Clear();
        TooltipText = "";
        MouseDefaultCursorShape = CursorShape.Arrow;
    }

    public void BindTransparentSpacer()
    {
        Item = null;
        _enabled = false;
        _bg.Visible = false;
        _iconRect.Material = null;
        _iconRect.Visible = false;
        _glowSpec = null;
        _twinkleDot.Visible = false;
        _badges.Clear();
        MouseFilter = MouseFilterEnum.Ignore;
        TooltipText = "";
    }

    public void BindItem(ItemInstance item, bool isEquipped, int heroStrength, bool selectable = true, string? tooltip = null)
    {
        Item = item;
        _enabled = selectable;
        _bg.Visible = true;
        Color bgCol = isEquipped ? BgEquipped : BgNormal;
        if (item.BlessedTypeKnown || isEquipped)
        {
            bgCol = item.BlessedType switch
            {
                BlessedType.Cursed => BgCursed,
                BlessedType.Blessed => BgBlessed,
                BlessedType.Divine => BgDivine,
                _ => bgCol
            };
        }
        _bg.Color = bgCol;
        _bg.Modulate = Colors.White;

        var app = GameApp.Instance;
        Texture2D? itemTex = ItemDisplayHelper.ResolveItemIcon(app, item);

        var trimmed = PixelUiFactory.GetTrimmedTexture(itemTex);
        ApplyCenteredIcon(trimmed ?? itemTex);
        var effects = ItemVisualEffects.Resolve(item, AllowSwing && trimmed != null);
        _glowSpec = effects.Glow;
        _iconRect.Material = ItemVisualEffects.GetMaterial(effects);
        _iconRect.Modulate = selectable ? Colors.White : new Color(1f, 1f, 1f, 0.30f);

        // 左上角：枪械弹匣或法杖/神器/露水袋充能
        BadgeEntry? topLeftBadge = null;
        if (ItemDisplayHelper.BuildSlotStatusBadge(item, isEquipped, out var statusCol) is { } statusText)
        {
            Color c = selectable ? statusCol : new Color(statusCol.R, statusCol.G, statusCol.B, 0.35f);
            topLeftBadge = new BadgeEntry(statusText, c);
        }

        // 左下角：纯数字数量（> 1 时显示，不与右上力量/右下等级冲突）
        BadgeEntry? qtyBadge = null;
        if (item.Quantity > 1)
        {
            Color c = selectable ? new Color(0.96f, 0.96f, 0.92f) : new Color(0.75f, 0.75f, 0.75f, 0.35f);
            qtyBadge = new BadgeEntry(item.Quantity.ToString(), c);
        }

        BadgeEntry? extraBadge = null;
        bool showCorner = item.IsIdentified || item.Def.Identifiable != true;
        Texture2D? cornerTex = showCorner ? ItemDisplayHelper.ResolveCornerIconTexture(item.Def.Id) : null;
        if (cornerTex != null)
        {
            _badges.SetTopRightIcon(cornerTex, selectable ? Colors.White : new Color(1f, 1f, 1f, 0.35f));
        }
        else
        {
            _badges.SetTopRightIcon(null);
            if (item.Def.StrengthRequirement > 0)
            {
                int req = item.Def.StrengthRequirement;
                bool ok = heroStrength >= req;
                Color baseCol = ok ? new Color(0.95f, 0.96f, 1f) : ColorDegraded;
                Color c = selectable ? baseCol : new Color(baseCol.R, baseCol.G, baseCol.B, 0.35f);
                extraBadge = new BadgeEntry($":{req}", c);
            }
        }

        // 右下 level：强化等级（+N 绿 / -N 红）
        BadgeEntry? levelBadge = null;
        if (item.UpgradeLevel != 0)
        {
            string lvlText = item.UpgradeLevel > 0 ? $"+{item.UpgradeLevel}" : item.UpgradeLevel.ToString();
            Color baseCol = item.UpgradeLevel > 0 ? ColorUpgraded : ColorDegraded;
            Color c = selectable ? baseCol : new Color(baseCol.R, baseCol.G, baseCol.B, 0.35f);
            levelBadge = new BadgeEntry(lvlText, c);
        }

        _badges.SetBadges(topLeftBadge, extraBadge, qtyBadge, levelBadge);
        TooltipText = tooltip ?? "";
        MouseDefaultCursorShape = selectable ? CursorShape.PointingHand : CursorShape.Arrow;
    }

    public void BindSnapshot(GameApp app, RankingItemSnapshot snap, int heroStrength, bool showAsEquipped = false, bool clickable = true)
    {
        Item = null;
        _enabled = clickable;
        _bg.Visible = true;
        Color bgCol = showAsEquipped ? BgEquipped : BgNormal;
        if (snap.BlessedTypeKnown || showAsEquipped)
        {
            bgCol = snap.BlessedType switch
            {
                BlessedType.Cursed => BgCursed,
                BlessedType.Blessed => BgBlessed,
                BlessedType.Divine => BgDivine,
                _ => bgCol
            };
        }
        _bg.Color = bgCol;
        _bg.Modulate = Colors.White;

        ItemDef? def = null;
        bool hasDef = !string.IsNullOrEmpty(snap.DefId) && app.Data.Database.Items.TryGet(snap.DefId, out def);
        Texture2D? itemTex = hasDef
            ? ItemDisplayHelper.ResolveDefIcon(app, def!)
            : PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.Default, 1);
        var trimmed = PixelUiFactory.GetTrimmedTexture(itemTex);
        ApplyCenteredIcon(trimmed ?? itemTex);
        var effects = AllowSwing && hasDef
            ? ItemVisualEffects.Resolve(snap.DefId, snap.EnchantmentId, trimmed != null)
            : default;
        _glowSpec = effects.Glow;
        _iconRect.Material = ItemVisualEffects.GetMaterial(effects);
        _iconRect.Modulate = Colors.White;

        BadgeEntry? topLeftBadge = null;
        if (hasDef)
        {
            bool isGun = def!.Category == ItemCategories.Gun || def.Subcategory == ItemCategories.Gun
                || string.Equals(def.EquipSlot, EquipSlots.SecondaryWeapon, StringComparison.OrdinalIgnoreCase);
            if (ItemDisplayHelper.BuildSlotStatusBadge(def, isGun, snap.IsIdentified, showAsEquipped, snap.Charges, snap.MaxCharges, out var statusCol) is { } statusText)
                topLeftBadge = new BadgeEntry(statusText, statusCol);
        }

        BadgeEntry? qtyBadge = snap.Quantity > 1
            ? new BadgeEntry(snap.Quantity.ToString(), new Color(0.96f, 0.96f, 0.92f))
            : null;

        BadgeEntry? extraBadge = null;
        bool showCorner = hasDef && (snap.IsIdentified || def!.Identifiable != true);
        Texture2D? cornerTex = showCorner ? ItemDisplayHelper.ResolveCornerIconTexture(snap.DefId) : null;
        if (cornerTex != null)
        {
            _badges.SetTopRightIcon(cornerTex, Colors.White);
        }
        else
        {
            _badges.SetTopRightIcon(null);
            if (hasDef && def!.StrengthRequirement > 0)
            {
                int req = def.StrengthRequirement;
                Color c = heroStrength >= req ? new Color(0.95f, 0.96f, 1f) : ColorDegraded;
                extraBadge = new BadgeEntry($":{req}", c);
            }
        }

        BadgeEntry? levelBadge = null;
        if (snap.UpgradeLevel != 0)
        {
            string lvlText = snap.UpgradeLevel > 0 ? $"+{snap.UpgradeLevel}" : snap.UpgradeLevel.ToString();
            Color c = snap.UpgradeLevel > 0 ? ColorUpgraded : ColorDegraded;
            levelBadge = new BadgeEntry(lvlText, c);
        }

        _badges.SetBadges(topLeftBadge, extraBadge, qtyBadge, levelBadge);
        TooltipText = "";
        MouseDefaultCursorShape = clickable ? CursorShape.PointingHand : CursorShape.Arrow;
    }

    public void BindCustomVisual(
        Texture2D? iconTex,
        Texture2D? cornerIcon,
        Color bgColor,
        Color iconTint,
        Color? cornerTint = null,
        bool clickable = true,
        string? qtyBadge = null,
        string? tooltip = null,
        EnchantmentDef? enchantment = null,
        string? itemId = null)
    {
        Item = null;
        _enabled = clickable;
        _bg.Visible = bgColor.A > 0f;
        _bg.Color = bgColor;
        _bg.Modulate = Colors.White;

        var trimmed = PixelUiFactory.GetTrimmedTexture(iconTex);
        ApplyCenteredIcon(trimmed ?? iconTex);
        var effects = ItemVisualEffects.Preview(itemId, enchantment, AllowSwing && trimmed != null);
        _glowSpec = effects.Glow;
        _iconRect.Material = ItemVisualEffects.GetMaterial(effects);
        _iconRect.Modulate = iconTint;

        _badges.Clear();
        if (!string.IsNullOrEmpty(qtyBadge))
            _badges.SetBadges(null, null, new BadgeEntry(qtyBadge, new Color(0.96f, 0.96f, 0.92f, iconTint.A)), null);
        _badges.SetTopRightIcon(cornerIcon, cornerTint ?? Colors.White);
        TooltipText = tooltip ?? "";
        MouseDefaultCursorShape = clickable ? CursorShape.PointingHand : CursorShape.Arrow;
    }

    public override void _Process(double delta)
    {
        if (_glowSpec is not { } spec || !_iconRect.Visible)
        {
            _twinkleDot.Visible = false;
            return;
        }

        _twinkleTimer -= (float)delta;
        if (_twinkleTimer > 0f) return;

        if (_twinkleDot.Visible)
        {
            _twinkleDot.Visible = false;
            _twinkleTimer = 0.55f + (float)Random.Shared.NextDouble() * 0.95f;
        }
        else
        {
            float pad = MathF.Max(4f, _slotSize * 0.22f);
            float span = MathF.Max(2f, _slotSize - pad * 2f);
            _twinkleDot.Position = new Vector2(
                pad + (float)Random.Shared.NextDouble() * span,
                pad + (float)Random.Shared.NextDouble() * span);
            _twinkleDot.Color = spec.GlowColor.Lightened(0.45f);
            _twinkleDot.Visible = true;
            _twinkleTimer = 0.14f;
        }
    }

    public override void _GuiInput(InputEvent @event)
    {
        if (!_enabled || (Item == null && SlotPressed == null)) return;

        if (@event is InputEventMouseButton mb)
        {
            if (mb.ButtonIndex == MouseButton.Left)
            {
                if (mb.Pressed)
                {
                    _pressedLeft = true;
                    _bg.Modulate = new Color(1.5f, 1.5f, 1.5f, 1f);
                }
                else if (_pressedLeft)
                {
                    _pressedLeft = false;
                    _bg.Modulate = Colors.White;
                    if (new Rect2(Vector2.Zero, Size).HasPoint(mb.Position))
                    {
                        if (Item != null)
                            Clicked?.Invoke(Item);
                        else
                            SlotPressed?.Invoke();
                    }
                }
                if (MouseFilter != MouseFilterEnum.Pass) AcceptEvent();
            }
            else if (mb.ButtonIndex == MouseButton.Right && Item != null)
            {
                if (mb.Pressed)
                {
                    _pressedRight = true;
                    _bg.Modulate = new Color(1.5f, 1.5f, 1.5f, 1f);
                }
                else if (_pressedRight)
                {
                    _pressedRight = false;
                    _bg.Modulate = Colors.White;
                    if (new Rect2(Vector2.Zero, Size).HasPoint(mb.Position))
                        RightClicked?.Invoke(Item);
                }
                AcceptEvent();
            }
        }
    }

    public override void _Notification(int what)
    {
        if ((long)what is NotificationMouseExit or NotificationScrollBegin)
        {
            _pressedLeft = false;
            _pressedRight = false;
            _bg.Modulate = Colors.White;
        }
    }

    private void ApplyCenteredIcon(Texture2D? rawTex)
    {
        _iconRect.Texture = rawTex;
        if (rawTex == null)
        {
            _iconRect.Visible = false;
            return;
        }

        Vector2 rawSize = rawTex.GetSize();
        float drawW = rawSize.X * _iconScale;
        float drawH = rawSize.Y * _iconScale;
        // 极端细长 Mod 贴图保护：若超出槽位内边距则整体等比缩入
        float maxDraw = MathF.Max(8f, _slotSize - 4f);
        if (drawW > maxDraw || drawH > maxDraw)
        {
            float factor = MathF.Min(maxDraw / MathF.Max(1f, drawW), maxDraw / MathF.Max(1f, drawH));
            drawW = MathF.Floor(drawW * factor);
            drawH = MathF.Floor(drawH * factor);
        }

        _iconRect.Size = new Vector2(drawW, drawH);
        _iconRect.Position = new Vector2(
            MathF.Floor((_slotSize - drawW) * 0.5f),
            MathF.Floor((_slotSize - drawH) * 0.5f));
        _iconRect.Visible = true;
    }
}
