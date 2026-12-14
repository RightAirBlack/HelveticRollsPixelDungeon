using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Rankings;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.UI;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>UI 物品图标缩放布局模式。</summary>
public enum ItemSpriteScaleMode
{
    /// <summary>按整数像素倍率缩放居中，超出容器内边距时等比缩入。</summary>
    IntegerScale,

    /// <summary>在容器内边距范围内按原始宽高比等比缩放居中。</summary>
    FitContainer
}

/// <summary>
/// 统一 UI 物品精灵控件：收口贴图裁边、像素居中缩放、附魔与摆动着色器材质及闪点粒子生命周期。
/// </summary>
public partial class ItemSpriteControl : Control
{
    private readonly TextureRect _iconRect;
    private readonly ColorRect _twinkleDot;
    private ItemSlotBadgeOverlay? _detailBadge;
    private ItemVisualEffects.ItemTwinkleSpec? _twinkleSpec;
    private float _twinkleTimer;
    private int _iconScale = 1;
    private float _padding;

    public ItemSpriteScaleMode ScaleMode { get; set; } = ItemSpriteScaleMode.FitContainer;

    public int IconScale
    {
        get => _iconScale;
        set
        {
            int next = Math.Max(1, value);
            if (_iconScale == next) return;
            _iconScale = next;
            LayoutIcon();
        }
    }

    public float Padding
    {
        get => _padding;
        set
        {
            float next = MathF.Max(0f, value);
            if (MathF.Abs(_padding - next) < 0.001f) return;
            _padding = next;
            LayoutIcon();
        }
    }

    public bool AllowSwing { get; set; } = true;
    public bool AllowTwinkle { get; set; } = true;
    public bool HasTexture => _iconRect.Texture != null;

    public ItemSpriteControl()
    {
        MouseFilter = MouseFilterEnum.Ignore;

        _iconRect = new TextureRect
        {
            ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
            StretchMode = TextureRect.StretchModeEnum.Scale,
            TextureFilter = TextureFilterEnum.Nearest,
            MouseFilter = MouseFilterEnum.Ignore,
            Visible = false
        };
        AddChild(_iconRect);

        _twinkleDot = new ColorRect
        {
            Size = new Vector2(2f, 2f),
            Visible = false,
            MouseFilter = MouseFilterEnum.Ignore
        };
        AddChild(_twinkleDot);
    }

    /// <summary>详情窗没有外层物品槽，单独在标题图标上叠加已鉴定角标。</summary>
    /// <param name="item">正在检视的物品。</param>
    public void BindItemDetail(ItemInstance item)
    {
        BindItem(item);
        if (ItemDisplayHelper.IsHidden(item.Def, item.IsIdentified) ||
            ItemDisplayHelper.ResolveCornerIconTexture(item.Def.Id) is not { } corner) return;
        if (_detailBadge == null)
        {
            _detailBadge = new ItemSlotBadgeOverlay(1);
            AddChild(_detailBadge);
            _detailBadge.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
        }
        _detailBadge.SetTopRightIcon(corner);
        LayoutIcon();
    }

    /// <summary>绑定实时物品实例，解析当局外观并应用完整物品特效。</summary>
    /// <param name="item">要展示的物品实例。</param>
    /// <param name="tint">可选整体染色与透明度，默认不染色。</param>
    public void BindItem(ItemInstance item, Color? tint = null)
    {
        var raw = ItemDisplayHelper.ResolveItemIcon(GameApp.Instance, item);
        var trimmed = PixelUiFactory.GetTrimmedTexture(raw);
        ApplyVisual(trimmed ?? raw, ItemVisualEffects.Resolve(item, AllowSwing && trimmed != null), tint);
    }

    /// <summary>绑定排行榜物品快照，保持网格与详情的附魔光波一致。</summary>
    /// <param name="snap">排行榜中记录的物品快照。</param>
    /// <param name="tint">可选整体染色与透明度。</param>
    public void BindSnapshot(RankingItemSnapshot snap, Color? tint = null)
    {
        var app = GameApp.Instance;
        ItemDef? def = null;
        bool hasDef = !string.IsNullOrEmpty(snap.DefId) && app.Data.Database.Items.TryGet(snap.DefId, out def);
        Texture2D? itemTex = hasDef
            ? ItemDisplayHelper.ResolveDefIcon(app, def!, snap.AppearanceKey)
            : PixelUiFactory.GetTrimmedItemSheetFrame(SpriteKeys.Default, 1);
        var trimmed = PixelUiFactory.GetTrimmedTexture(itemTex);
        var effects = hasDef
            ? ItemVisualEffects.Resolve(snap.DefId, snap.EnchantmentId, AllowSwing && trimmed != null)
            : default;
        ApplyVisual(trimmed ?? itemTex, effects, tint);
    }

    /// <summary>绑定图鉴或合成预览等静态物品/附魔外观。</summary>
    /// <param name="iconTex">源贴图或占位底图。</param>
    /// <param name="itemId">可选物品定义 ID。</param>
    /// <param name="enchantment">可选附魔定义。</param>
    /// <param name="tint">可选整体染色与透明度。</param>
    /// <param name="trim">是否对源贴图执行透明边裁切。</param>
    public void BindPreview(Texture2D? iconTex, string? itemId = null, EnchantmentDef? enchantment = null, Color? tint = null, bool trim = true)
    {
        var trimmed = trim ? PixelUiFactory.GetTrimmedTexture(iconTex) : null;
        var effects = ItemVisualEffects.Preview(itemId, enchantment, AllowSwing && trimmed != null);
        ApplyVisual(trimmed ?? iconTex, effects, tint);
    }

    /// <summary>绑定无附魔特效的普通贴图（占位轮廓、敌人、楼梯或状态图标）。</summary>
    /// <param name="tex">目标贴图。</param>
    /// <param name="tint">可选染色与透明度。</param>
    /// <param name="trim">是否对贴图执行透明边裁切。</param>
    public void BindPlainTexture(Texture2D? tex, Color? tint = null, bool trim = false)
    {
        var finalTex = trim ? (Texture2D?)PixelUiFactory.GetTrimmedTexture(tex) ?? tex : tex;
        ApplyVisual(finalTex, default, tint);
    }

    /// <summary>清空贴图、材质与闪点状态。</summary>
    public void Clear()
    {
        _detailBadge?.Clear();
        _iconRect.Texture = null;
        _iconRect.Material = null;
        _iconRect.Modulate = Colors.White;
        _iconRect.Visible = false;
        _twinkleSpec = null;
        _twinkleDot.Visible = false;
    }

    public override void _Notification(int what)
    {
        if (what == NotificationResized)
            LayoutIcon();
    }

    public override void _Process(double delta)
    {
        if (!AllowTwinkle || _twinkleSpec is not { } spec || !IsVisibleInTree() || !_iconRect.Visible)
        {
            if (_twinkleDot.Visible) _twinkleDot.Visible = false;
            return;
        }

        _twinkleTimer -= (float)delta;
        if (_twinkleTimer > 0f) return;

        if (_twinkleDot.Visible)
        {
            _twinkleDot.Visible = false;
            _twinkleTimer = 0.55f + (float)Random.Shared.NextDouble() * 0.95f;
            return;
        }

        Vector2 iconSize = _iconRect.Size;
        if (iconSize.X < 2f || iconSize.Y < 2f) return;

        float dotSide = ScaleMode == ItemSpriteScaleMode.IntegerScale
            ? MathF.Max(2f, _iconScale)
            : Math.Clamp(MathF.Round(MathF.Min(iconSize.X, iconSize.Y) / 16f), 2f, 4f);
        _twinkleDot.Size = new Vector2(dotSide, dotSide);

        float margin = MathF.Min(dotSide, MathF.Min(iconSize.X, iconSize.Y) * 0.15f);
        float spanX = MathF.Max(1f, iconSize.X - margin * 2f - dotSide);
        float spanY = MathF.Max(1f, iconSize.Y - margin * 2f - dotSide);
        _twinkleDot.Position = _iconRect.Position + new Vector2(
            margin + (float)Random.Shared.NextDouble() * spanX,
            margin + (float)Random.Shared.NextDouble() * spanY);
        _twinkleDot.Color = spec.Color.Lightened(0.45f);
        _twinkleDot.Visible = true;
        _twinkleTimer = 0.14f;
    }

    private void ApplyVisual(Texture2D? tex, ItemVisualEffects.SpriteEffects effects, Color? tint)
    {
        _detailBadge?.Clear();
        _iconRect.Texture = tex;
        _iconRect.Material = ItemVisualEffects.GetMaterial(effects);
        _iconRect.Modulate = tint ?? Colors.White;
        _twinkleSpec = AllowTwinkle ? effects.Twinkle : null;
        if (_twinkleSpec == null) _twinkleDot.Visible = false;
        LayoutIcon();
    }

    private void LayoutIcon()
    {
        _detailBadge?.SetBasePixelScale(Math.Max(1, MathF.Floor(MathF.Min(Size.X, Size.Y) / 16f)));
        var tex = _iconRect.Texture;
        if (tex == null)
        {
            _iconRect.Visible = false;
            return;
        }

        Vector2 rawSize = tex.GetSize();
        if (rawSize.X <= 0f || rawSize.Y <= 0f)
        {
            _iconRect.Visible = false;
            return;
        }

        Vector2 box = Size.X > 0f && Size.Y > 0f ? Size : CustomMinimumSize;
        if (box.X <= 0f || box.Y <= 0f)
        {
            float fallbackScale = ScaleMode == ItemSpriteScaleMode.IntegerScale ? _iconScale : 1f;
            _iconRect.Size = rawSize * fallbackScale;
            _iconRect.Position = Vector2.Zero;
            _iconRect.Visible = true;
            return;
        }

        float availW = MathF.Max(1f, box.X - _padding * 2f);
        float availH = MathF.Max(1f, box.Y - _padding * 2f);

        float drawW;
        float drawH;
        if (ScaleMode == ItemSpriteScaleMode.IntegerScale)
        {
            drawW = rawSize.X * _iconScale;
            drawH = rawSize.Y * _iconScale;
            if (drawW > availW || drawH > availH)
            {
                float factor = MathF.Min(availW / MathF.Max(1f, drawW), availH / MathF.Max(1f, drawH));
                drawW = MathF.Max(1f, MathF.Floor(drawW * factor));
                drawH = MathF.Max(1f, MathF.Floor(drawH * factor));
            }
        }
        else
        {
            float factor = MathF.Min(availW / rawSize.X, availH / rawSize.Y);
            drawW = MathF.Max(1f, MathF.Round(rawSize.X * factor));
            drawH = MathF.Max(1f, MathF.Round(rawSize.Y * factor));
        }

        _iconRect.Size = new Vector2(drawW, drawH);
        _iconRect.Position = new Vector2(
            MathF.Floor((box.X - drawW) * 0.5f),
            MathF.Floor((box.Y - drawH) * 0.5f));
        _iconRect.Visible = true;
    }
}
