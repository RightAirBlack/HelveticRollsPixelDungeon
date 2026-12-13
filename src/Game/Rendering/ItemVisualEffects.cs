using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>
/// 物品染色脉动与粒子特效解析及材质缓存。
/// </summary>
public static class ItemVisualEffects
{
    public readonly record struct ItemGlowSpec(Color GlowColor, float Period);

    public readonly record struct ItemTwinkleSpec(Color Color, ParticleKind SparkleKind);

    public readonly record struct SpriteEffects(ItemGlowSpec? Glow, SwingComponentDef? Swing, ItemTwinkleSpec? Twinkle = null);

    private static Shader? _spriteShader;
    private static readonly Dictionary<(ItemGlowSpec? Glow, SwingComponentDef? Swing), ShaderMaterial> MaterialCache = [];

    internal static void ClearMaterials() => MaterialCache.Clear();

    public static SpriteEffects Resolve(ItemInstance item, bool allowSwing = false) =>
        Resolve(item.Def.Id, item.EnchantmentId, allowSwing);

    /// <summary>实例和排行榜快照按相同的物品与附魔 ID 解析特效。</summary>
    /// <param name="itemId">物品定义 ID。</param>
    /// <param name="enchantmentId">实际附魔 ID。</param>
    /// <param name="allowSwing">仅背包和详情中的独立裁图允许摆动。</param>
    /// <returns>当前显示位置可用的组件。</returns>
    public static SpriteEffects Resolve(string itemId, string? enchantmentId, bool allowSwing)
    {
        var db = Bootstrap.GameApp.Instance.Data.Database;
        var enchantment = enchantmentId != null && db.Enchantments.TryGet(enchantmentId, out var def) ? def : null;
        return Preview(itemId, enchantment, allowSwing);
    }

    /// <summary>物品指定的摆动优先于附魔默认摆动，附魔闪光独立合并。</summary>
    /// <param name="itemId">图鉴附魔占位图没有物品 ID。</param>
    /// <param name="enchantment">有效附魔或图鉴中已解锁的附魔。</param>
    /// <param name="allowSwing">是否允许对独立贴图投影。</param>
    /// <returns>供材质缓存使用的组件组合。</returns>
    public static SpriteEffects Preview(string? itemId, EnchantmentDef? enchantment, bool allowSwing)
    {
        if (itemId == null && enchantment == null) return default;
        var db = Bootstrap.GameApp.Instance.Data.Database;
        SpriteEffectDef? own = null;
        SpriteEffectDef? enchantEffect = null;
        if (itemId != null) db.SpriteEffects.TryGet(itemId, out own);
        if (enchantment != null && !db.EnchantmentEffects.TryGet(enchantment.Id, out enchantEffect))
            db.EnchantmentEffects.TryGet(SpriteEffectIds.DefaultEnchantment, out enchantEffect);

        SwingComponentDef? SwingOf(SpriteEffectDef? effect)
        {
            if (effect != null)
                foreach (var id in effect.Components)
                    if (db.SwingComponents.TryGet(id, out var swing)) return swing;
            return null;
        }

        bool HasComponent(string id) =>
            own?.Components.Contains(id) == true || enchantEffect?.Components.Contains(id) == true;

        ItemGlowSpec? glow = null;
        if (enchantment != null && HasComponent(SpriteEffectIds.EnchantmentGlow))
            glow = new ItemGlowSpec(Color.FromString(enchantment.ColorHex, Colors.White),
                enchantment.IsCurse ? 0.9f : 1.15f);

        ItemTwinkleSpec? twinkle = null;
        if (HasComponent(SpriteEffectIds.TwinkleSparkle))
            twinkle = enchantment != null
                ? new ItemTwinkleSpec(Color.FromString(enchantment.ColorHex, Colors.White),
                    enchantment.IsCurse ? ParticleKind.Shadow : ParticleKind.Spark)
                : new ItemTwinkleSpec(new Color(1f, 0.94f, 0.72f), ParticleKind.Spark);

        return new SpriteEffects(glow, allowSwing ? SwingOf(own) ?? SwingOf(enchantEffect) : null, twinkle);
    }

    /// <summary>绕裁图中心投影像素薄片，按屏幕像素覆盖率混合正面与侧面。仅在挂载附魔闪光时叠加颜色。</summary>
    /// <param name="effects">按显示位置过滤后的组件。</param>
    /// <returns>同参数共享材质，无着色器组件时返回空值以清除旧材质。</returns>
    public static ShaderMaterial? GetMaterial(SpriteEffects effects)
    {
        if (effects.Glow == null && effects.Swing == null) return null;
        var key = (effects.Glow, effects.Swing);
        if (MaterialCache.TryGetValue(key, out var cached)) return cached;

        _spriteShader ??= new Shader
        {
            Code = """
                   shader_type canvas_item;
                   uniform vec4 glow_color = vec4(1.0, 1.0, 1.0, 1.0);
                   uniform float glow_period = 1.0;

                   uniform bool glow = false;
                   uniform bool swing = false;
                   uniform float swing_period = 3.0;
                   uniform float swing_amplitude = 0.0;
                   uniform float phase_warp = 0.0;
                   varying float angle;
                   varying vec4 tint;

                   void vertex() {
                       tint = COLOR;
                       // 双频调制保持左右对称，正值加快经过正面，端点仍自然减速。
                       float t = TAU * (mod(TIME, swing_period) / swing_period);
                       angle = swing_amplitude * sin(t + phase_warp * sin(2.0 * t));
                   }

                   vec4 column_color(sampler2D atlas, float col, float width, float y) {
                       if (col < 0.0 || col >= width) return vec4(0.0);
                       return texture(atlas, vec2((col + 0.5) / width, y));
                   }

                   void fragment() {
                       vec4 tex;
                       if (swing) {
                           float width = 1.0 / TEXTURE_PIXEL_SIZE.x;
                           float depth = min(1.0, width * 0.25);
                           float side = depth * tan(angle);
                           // 为厚度预留最大投影宽度，避免薄片刚离开正面时边缘被裁掉。
                           float span = length(vec2(width, depth)) / cos(angle);
                           float center = (UV.x - 0.5) * span + (width - side) * 0.5;
                           float footprint = max(fwidth(center), 0.0001);
                           float left = center - footprint * 0.5;
                           float right = center + footprint * 0.5;
                           vec4 sum = vec4(0.0);
                           // 转角小于 45°，侧面最多伸入相邻一列。按交叠长度积分，避免细线整列跳变。
                           for (float col = floor(left); col < right; col += 1.0) {
                               float lo = max(left, col);
                               float hi = min(right, col + 1.0);
                               vec4 pixel = column_color(TEXTURE, col, width, UV.y);
                               float coverage = hi - lo;
                               if (pixel.a == 0.0) {
                                   float edge = side > 0.0 ? col + 1.0 - side : col - side;
                                   coverage = side > 0.0 ? hi - max(lo, edge) : min(hi, edge) - lo;
                                   if (coverage <= 0.0) continue;
                                   pixel = column_color(TEXTURE, col + sign(side), width, UV.y);
                                   pixel.rgb *= 0.56;
                               }
                               sum += vec4(pixel.rgb * pixel.a, pixel.a) * coverage;
                           }
                           tex = vec4(sum.rgb / max(sum.a, 0.00001), clamp(sum.a / footprint, 0.0, 1.0));
                       } else {
                           tex = texture(TEXTURE, UV);
                       }
                       if (glow) {
                           // 复刻原版 ItemSprite：以 2 * period 为完整往返周期的三角波，在 0 ~ 0.6 之间平滑混入附魔色。
                           float wave = abs(fract(TIME / max(0.1, glow_period * 2.0)) * 2.0 - 1.0) * 0.6;
                           tex.rgb = mix(tex.rgb, glow_color.rgb, wave);
                       }
                       COLOR = tex * tint;
                   }
                   """
        };

        var mat = new ShaderMaterial { Shader = _spriteShader };
        if (effects.Swing is { } swing)
        {
            mat.SetShaderParameter("swing", true);
            mat.SetShaderParameter("swing_period", swing.Period);
            mat.SetShaderParameter("swing_amplitude", Mathf.DegToRad(swing.AngleDegrees));
            mat.SetShaderParameter("phase_warp", swing.PhaseWarp);
        }
        mat.SetShaderParameter("glow", effects.Glow.HasValue);
        if (effects.Glow is { } spec)
        {
            mat.SetShaderParameter("glow_color", spec.GlowColor);
            mat.SetShaderParameter("glow_period", spec.Period);
        }
        MaterialCache[key] = mat;
        return mat;
    }
}
