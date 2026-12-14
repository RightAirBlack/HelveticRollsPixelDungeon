using Godot;
using HelveticRolls.Core.Items;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.UI;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>
/// 2D 地图地面物品统一精灵节点：封装贴图裁边、格子底缘对齐、引信染色、附魔材质与世界粒子闪点。
/// </summary>
public partial class ItemSprite2D : Node2D
{
    private readonly Sprite2D _sprite;
    private ItemVisualEffects.ItemTwinkleSpec? _twinkleSpec;
    private float _twinkleTimer;

    /// <summary>触发世界粒子闪点时的回调（世界坐标、粒子类型）。</summary>
    public Action<Vector2, ParticleKind>? OnEmitTwinkle { get; set; }

    public ItemSprite2D()
    {
        _sprite = new Sprite2D
        {
            Centered = false,
            TextureFilter = TextureFilterEnum.Nearest
        };
        AddChild(_sprite);
    }

    /// <summary>同步地面物品外观、附魔材质与格子对齐偏移。</summary>
    /// <param name="item">地面物品实例。</param>
    /// <param name="tileSizePx">地图单格像素尺寸。</param>
    public void BindItem(ItemInstance item, float tileSizePx)
    {
        _sprite.Modulate = item.FuseRemaining > 0
            ? new Color(1.35f, 0.52f, 0.42f, 1f)
            : Colors.White;

        var effects = ItemVisualEffects.Resolve(item);
        _sprite.Material = ItemVisualEffects.GetMaterial(effects);
        _twinkleSpec = effects.Twinkle;

        var rawTexture = ItemDisplayHelper.ResolveItemIcon(GameApp.Instance, item);
        var texture = (Texture2D?)PixelUiFactory.GetTrimmedTexture(rawTexture) ?? rawTexture;
        _sprite.Texture = texture;
        if (texture == null) return;

        float scale = Math.Min(1f, tileSizePx / (float)Math.Max(texture.GetWidth(), texture.GetHeight()));
        float width = texture.GetWidth() * scale;
        float height = texture.GetHeight() * scale;
        float raise = tileSizePx * (5f / 16f) + Math.Max(0f, tileSizePx / 2f - height);
        _sprite.Scale = Vector2.One * scale;
        _sprite.Position = new Vector2(MathF.Round(-width / 2f), MathF.Round(tileSizePx / 2f - height - raise));
    }

    /// <summary>按原版物品投影将纹理压至四分之一高度，底缘下移半像素。</summary>
    /// <param name="sprite">左上角定位的箱体或物品。</param>
    /// <param name="texture">投影使用的原始纹理。</param>
    /// <returns>随主体绘制在下方的阴影。</returns>
    internal static Sprite2D AttachShadow(Sprite2D sprite, Texture2D texture)
    {
        var shadow = new Sprite2D
        {
            Texture = texture,
            Centered = false,
            ShowBehindParent = true,
            Scale = new Vector2(1f, 0.25f),
            Position = new Vector2(0f, texture.GetHeight() * 0.75f + 0.5f),
            SelfModulate = new Color(0, 0, 0, 0.6f)
        };
        sprite.AddChild(shadow);
        return shadow;
    }

    /// <summary>原版开箱掉落以每秒 100 像素上抛，0.4 秒回落。偏移独立于每回合重绑的格子坐标。</summary>
    /// <param name="onLanded">堆顶物品落地时的视听效果。</param>
    internal void PlayDrop(Action? onLanded)
    {
        if (_sprite.Texture == null) return;
        const float duration = 0.4f;
        var shadow = onLanded != null ? AttachShadow(_sprite, _sprite.Texture) : null;
        var tween = CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            float y = -100f * t * (1f - t / duration);
            _sprite.Offset = new Vector2(0f, y / _sprite.Scale.Y);
            // 原版投影抵消 80% 的垂直位移，保留轻微跟随。
            if (shadow != null) shadow.Offset = _sprite.Offset * (0.2f / shadow.Scale.Y);
        }), 0f, duration, duration);
        if (onLanded != null) tween.TweenCallback(Callable.From(onLanded));
    }

    public override void _Process(double delta)
    {
        if (!Visible || _twinkleSpec is not { } spec || OnEmitTwinkle == null)
            return;

        _twinkleTimer -= (float)delta;
        if (_twinkleTimer > 0f) return;

        _twinkleTimer = 0.45f + (float)Random.Shared.NextDouble() * 0.70f;
        OnEmitTwinkle(Position + _sprite.Offset * _sprite.Scale + new Vector2(0f, -2f), spec.SparkleKind);
    }
}
