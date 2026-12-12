using Godot;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>
/// 物品染色脉动与粒子特效解析及材质缓存。
/// </summary>
public static class ItemVisualEffects
{
    public readonly record struct ItemGlowSpec(Color GlowColor, float Period, ParticleKind? SparkleKind);

    private static Shader? _glowShader;
    private static readonly Dictionary<(uint Rgba, int PeriodMs), ShaderMaterial> MaterialCache = [];

    public static ItemGlowSpec? Resolve(ItemInstance item)
    {
        var def = item.Def;
        if (def.Extra.TryGetValue(ItemValueKeys.GlowColor, out var colorEl) && colorEl.GetString() is { Length: > 0 } hex)
        {
            Color col = Color.FromHtml(hex);
            float period = 1.0f;
            if (def.Extra.TryGetValue(ItemValueKeys.GlowPeriod, out var pEl) && pEl.TryGetSingle(out float p))
                period = MathF.Max(0.25f, p);

            ParticleKind? kind = null;
            if (def.Extra.TryGetValue(ItemValueKeys.GlowParticle, out var pkEl)
                && pkEl.GetString() is { } pkName
                && Enum.TryParse<ParticleKind>(pkName, ignoreCase: true, out var parsedKind))
            {
                kind = parsedKind;
            }
            return new ItemGlowSpec(col, period, kind);
        }

        // 未在 extra 显式配置时，按强化正负提供附魔/诅咒默认辉光。
        if (item.UpgradeLevel > 0)
            return new ItemGlowSpec(new Color(0.55f, 0.92f, 1f), 1.15f, ParticleKind.Spark);

        if (item.UpgradeLevel < 0)
            return new ItemGlowSpec(new Color(0.75f, 0.12f, 0.85f), 0.9f, ParticleKind.Shadow);

        return null;
    }

    public static ShaderMaterial GetGlowMaterial(ItemGlowSpec spec)
    {
        var key = (spec.GlowColor.ToRgba32(), (int)MathF.Round(spec.Period * 1000f));
        if (MaterialCache.TryGetValue(key, out var cached))
            return cached;

        _glowShader ??= new Shader
        {
            Code = """
                   shader_type canvas_item;
                   uniform vec4 glow_color = vec4(1.0, 1.0, 1.0, 1.0);
                   uniform float glow_period = 1.0;

                   void fragment() {
                       vec4 tex = texture(TEXTURE, UV) * COLOR;
                       float wave = abs(fract(TIME / max(0.1, glow_period * 2.0)) * 2.0 - 1.0) * 0.6;
                       vec3 rgb = tex.rgb * (1.0 - wave) + glow_color.rgb * wave;
                       COLOR = vec4(rgb, tex.a);
                   }
                   """
        };

        var mat = new ShaderMaterial { Shader = _glowShader };
        mat.SetShaderParameter("glow_color", spec.GlowColor);
        mat.SetShaderParameter("glow_period", spec.Period);
        MaterialCache[key] = mat;
        return mat;
    }
}
