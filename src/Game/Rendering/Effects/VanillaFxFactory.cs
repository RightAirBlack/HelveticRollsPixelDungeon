using Godot;
using HelveticRolls.Core.Data;
using HelveticRollsPixelDungeon.Bootstrap;
using HelveticRollsPixelDungeon.UI;

namespace HelveticRollsPixelDungeon.Rendering.Effects;

/// <summary>
/// 严格对照原版 Effects.java / MissileSprite.java / MagicMissile.java / SpellSprite.java /
/// Lightning.java / Beam.java / Flare.java / Chains.java / Splash.java 的特效工厂。
/// </summary>
public sealed class VanillaFxFactory
{
    private const float MissileSpeedPxPerSec = 240f;

    private Texture2D? _effectsTex;
    private Texture2D? _spellIconsTex;
    private readonly Dictionary<string, AtlasTexture> _effectRegions = new(StringComparer.Ordinal);
    private readonly Dictionary<int, AtlasTexture> _spellFrames = [];

    private static readonly Dictionary<string, Rect2> VanillaEffectRects = new(StringComparer.Ordinal)
    {
        ["ripple"] = new Rect2(0, 0, 16, 16),
        ["lightning"] = new Rect2(16, 0, 16, 8),
        ["wound"] = new Rect2(16, 8, 16, 8),
        ["exclamation"] = new Rect2(0, 16, 6, 9),
        ["chain"] = new Rect2(6, 16, 5, 6),
        ["ethereal_chain"] = new Rect2(11, 16, 5, 6),
        ["death_ray"] = new Rect2(16, 16, 16, 8),
        ["light_ray"] = new Rect2(16, 23, 16, 8),
        ["health_ray"] = new Rect2(16, 30, 16, 8)
    };

    private static readonly Dictionary<string, int> SpellIconIndices = new(StringComparer.Ordinal)
    {
        ["food"] = 0,
        ["map"] = 1,
        ["charge"] = 2,
        ["berserk"] = 3,
        ["ankh"] = 4,
        ["haste"] = 5,
        ["vision"] = 6,
        ["purity"] = 7
    };

    private AtlasTexture? GetEffectRegion(string key)
    {
        if (_effectRegions.TryGetValue(key, out var cached)) return cached;
        if (!VanillaEffectRects.TryGetValue(key, out var rect)) return null;
        _effectsTex ??= GameApp.Instance.Textures.LoadTexture("res://assets/effects/effects.png");
        if (_effectsTex == null) return null;
        var atlas = new AtlasTexture { Atlas = _effectsTex, Region = rect };
        _effectRegions[key] = atlas;
        return atlas;
    }

    private AtlasTexture? GetSpellFrame(string key)
    {
        if (!SpellIconIndices.TryGetValue(key, out int idx)) return null;
        if (_spellFrames.TryGetValue(idx, out var cached)) return cached;
        _spellIconsTex ??= GameApp.Instance.Textures.LoadTexture("res://assets/effects/spell_icons.png");
        if (_spellIconsTex == null) return null;
        var atlas = new AtlasTexture { Atlas = _spellIconsTex, Region = new Rect2(idx * 16, 0, 16, 16) };
        _spellFrames[idx] = atlas;
        return atlas;
    }

    public float SpawnMissileFlight(Node2D fxLayer, string itemDefId, Vector2 from, Vector2 to, Action? onArrived = null)
    {
        var app = GameApp.Instance;
        float dist = from.DistanceTo(to);
        float duration = Math.Clamp(dist / MissileSpeedPxPerSec, 0.10f, 0.34f);

        Texture2D? tex = null;
        if (app.Data.Database.Items.TryGet(itemDefId, out var def))
            tex = ItemDisplayHelper.ResolveDefIcon(app, def);

        var root = new Node2D { Position = from, ZIndex = 12 };
        var visual = new Sprite2D
        {
            Texture = tex,
            Centered = true,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Scale = new Vector2(0.92f, 0.92f)
        };
        if (tex == null)
        {
            var fallback = new ColorRect
            {
                Color = new Color(0.95f, 0.92f, 0.78f),
                Position = new Vector2(-2f, -2f),
                Size = new Vector2(4f, 4f),
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            root.AddChild(fallback);
        }
        else
        {
            root.AddChild(visual);
        }

        float angularDegPerSec = ResolveAngularSpeedDeg(itemDefId);
        float flightAngleDeg = Mathf.RadToDeg(MathF.Atan2(to.Y - from.Y, to.X - from.X));
        if (angularDegPerSec == 0f)
            visual.RotationDegrees = flightAngleDeg + 135f;

        fxLayer.AddChild(root);

        float arcHeight = Math.Clamp(dist * 0.14f, 3f, 14f);
        var tween = fxLayer.CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(root)) return;
            Vector2 pos = from.Lerp(to, t);
            float lift = 4f * arcHeight * t * (1f - t);
            root.Position = pos - new Vector2(0f, lift);
            if (angularDegPerSec > 0f && GodotObject.IsInstanceValid(visual))
                visual.RotationDegrees = angularDegPerSec * duration * t;
        }), 0f, 1f, duration);

        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(root))
                root.QueueFree();
            onArrived?.Invoke();
        }));

        return duration;
    }

    private static float ResolveAngularSpeedDeg(string itemDefId) => itemDefId switch
    {
        BaseItemIds.ThrowingKnife or BaseItemIds.Kunai or BaseItemIds.Javelin or BaseItemIds.FlintlockPistol
            or BaseItemIds.SteelHandgun or BaseItemIds.Blunderbuss => 0f,
        BaseItemIds.Bolas or BaseItemIds.HeavyBoomerang => 1440f,
        BaseItemIds.Shuriken => 2160f,
        _ => 720f
    };

    public float SpawnMagicMissile(Node2D fxLayer, PixelParticleSystem particles, string itemDefId, Vector2 from, Vector2 to, string kind, Action? onArrived = null)
    {
        float dist = from.DistanceTo(to);
        float duration = Math.Clamp(dist / 260f, 0.10f, 0.28f);

        (Color coreColor, ParticleKind trailKind) = ResolveMagicBoltStyle(itemDefId, kind);

        var head = new Node2D { Position = from, ZIndex = 12 };
        var glow = new ColorRect
        {
            Color = new Color(coreColor, 0.95f),
            Position = new Vector2(-2.5f, -2.5f),
            Size = new Vector2(5f, 5f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        var core = new ColorRect
        {
            Color = Colors.White,
            Position = new Vector2(-1.5f, -1.5f),
            Size = new Vector2(3f, 3f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        head.AddChild(glow);
        head.AddChild(core);
        fxLayer.AddChild(head);

        int emittedSteps = 0;
        Vector2 flightDir = dist > 0.01f ? (to - from).Normalized() : Vector2.Right;
        var tween = fxLayer.CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(head)) return;
            head.Position = from.Lerp(to, t);
            int targetStep = (int)(t * 10f);
            while (emittedSteps < targetStep)
            {
                emittedSteps++;
                particles.EmitParticle(head.Position, trailKind, 2, -flightDir * 0.4f);
            }
        }), 0f, 1f, duration);

        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(head))
                head.QueueFree();
            particles.EmitParticle(to, trailKind, 7);
            onArrived?.Invoke();
        }));

        return duration;
    }

    private static (Color, ParticleKind) ResolveMagicBoltStyle(string itemDefId, string kind)
    {
        if (kind == "gun")
            return (new Color(1f, 0.92f, 0.48f), ParticleKind.Spark);
        return itemDefId switch
        {
            BaseItemIds.WandFireblast => (new Color(1f, 0.48f, 0.15f), ParticleKind.Flame),
            BaseItemIds.WandFrost => (new Color(0.50f, 0.90f, 1f), ParticleKind.Snow),
            BaseItemIds.WandLightning => (new Color(0.75f, 0.88f, 1f), ParticleKind.Spark),
            BaseItemIds.WandBlastWave => (new Color(0.85f, 0.80f, 0.70f), ParticleKind.Blast),
            BaseItemIds.WandPrismaticLight => (new Color(1f, 0.98f, 0.72f), ParticleKind.Rainbow),
            BaseItemIds.WandRegrowth => (new Color(0.45f, 0.95f, 0.42f), ParticleKind.Leaf),
            _ => (new Color(0.55f, 0.86f, 1f), ParticleKind.Energy)
        };
    }

    public float SpawnBeam(Node2D fxLayer, Vector2 from, Vector2 to, string beamKind, Color tint)
    {
        string regionKey = beamKind switch
        {
            "death_ray" => "death_ray",
            "health_ray" => "health_ray",
            _ => "light_ray"
        };
        var tex = GetEffectRegion(regionKey);
        if (tex == null) return 0.16f;

        Vector2 delta = to - from;
        float length = MathF.Max(8f, delta.Length());
        var sprite = new Sprite2D
        {
            Texture = tex,
            Centered = false,
            Offset = new Vector2(0f, -4f),
            Position = from,
            Rotation = delta.Angle(),
            Scale = new Vector2(length / 16f, 1.15f),
            Modulate = tint,
            ZIndex = 13,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        fxLayer.AddChild(sprite);

        const float duration = 0.28f;
        var tween = fxLayer.CreateTween();
        tween.TweenProperty(sprite, "modulate:a", 0f, duration).SetTrans(Tween.TransitionType.Quad);
        tween.Parallel().TweenProperty(sprite, "scale:y", 0.2f, duration);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(sprite)) sprite.QueueFree();
        }));
        return 0.16f;
    }

    public float SpawnLightning(Node2D fxLayer, PixelParticleSystem particles, IReadOnlyList<(Vector2 From, Vector2 To)> arcs)
    {
        var tex = GetEffectRegion("lightning");
        if (tex == null || arcs.Count == 0) return 0.16f;

        var container = new Node2D { ZIndex = 14 };
        fxLayer.AddChild(container);

        foreach (var (a, b) in arcs)
        {
            Vector2 delta = b - a;
            float len = MathF.Max(6f, delta.Length());
            var spr = new Sprite2D
            {
                Texture = tex,
                Centered = false,
                Offset = new Vector2(0f, -4f),
                Position = a,
                Rotation = delta.Angle(),
                Scale = new Vector2(len / 16f, 1f),
                Modulate = new Color(0.85f, 0.94f, 1f, 1f),
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            container.AddChild(spr);
            particles.EmitParticle(b, ParticleKind.Spark, 4);
        }

        var tween = fxLayer.CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(container)) return;
            foreach (Node child in container.GetChildren())
            {
                if (child is Sprite2D s)
                {
                    s.FlipV = Random.Shared.Next(2) == 0;
                    s.Modulate = new Color(0.85f, 0.95f, 1f, 1f - t);
                }
            }
        }), 0f, 1f, 0.24f);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(container)) container.QueueFree();
        }));
        return 0.16f;
    }

    public void SpawnBlastWave(Node2D fxLayer, PixelParticleSystem particles, Vector2 center, string kind)
    {
        var ringTex = GetEffectRegion("ripple");
        Color tint = kind switch
        {
            "firebomb" => new Color(1f, 0.55f, 0.20f, 0.95f),
            "frost_bomb" => new Color(0.60f, 0.92f, 1f, 0.95f),
            "bomb" => new Color(1f, 0.85f, 0.45f, 0.95f),
            _ => new Color(0.92f, 0.88f, 0.82f, 0.90f)
        };

        if (ringTex != null)
        {
            var ring = new Sprite2D
            {
                Texture = ringTex,
                Centered = true,
                Position = center,
                Scale = new Vector2(0.4f, 0.4f),
                Modulate = tint,
                ZIndex = 13,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            fxLayer.AddChild(ring);

            var tween = fxLayer.CreateTween();
            tween.TweenProperty(ring, "scale", new Vector2(3.2f, 3.2f), 0.26f).SetTrans(Tween.TransitionType.Quad).SetEase(Tween.EaseType.Out);
            tween.Parallel().TweenProperty(ring, "modulate:a", 0f, 0.26f);
            tween.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(ring)) ring.QueueFree();
            }));
        }

        ParticleKind pKind = kind switch
        {
            "firebomb" => ParticleKind.Flame,
            "frost_bomb" => ParticleKind.Snow,
            _ => ParticleKind.Blast
        };
        particles.EmitParticle(center, pKind, 14);
        particles.EmitParticle(center, ParticleKind.Smoke, 8);
    }

    public float SpawnChains(Node2D fxLayer, Vector2 from, Vector2 to)
    {
        var linkTex = GetEffectRegion("ethereal_chain") ?? GetEffectRegion("chain");
        if (linkTex == null) return 0.18f;

        Vector2 delta = to - from;
        float dist = MathF.Max(6f, delta.Length());
        int count = Math.Clamp((int)MathF.Ceiling(dist / 5f), 2, 32);
        float angle = delta.Angle();

        var container = new Node2D { ZIndex = 13 };
        var links = new List<Sprite2D>(count);
        for (int i = 0; i < count; i++)
        {
            var s = new Sprite2D
            {
                Texture = linkTex,
                Centered = true,
                Position = from,
                Rotation = angle,
                Modulate = new Color(0.75f, 0.92f, 1f, 0.95f),
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            container.AddChild(s);
            links.Add(s);
        }
        fxLayer.AddChild(container);

        const float outDur = 0.16f;
        const float backDur = 0.14f;
        var tween = fxLayer.CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(container)) return;
            for (int i = 0; i < links.Count; i++)
            {
                float frac = (i + 1f) / links.Count * t;
                links[i].Position = from.Lerp(to, frac);
            }
        }), 0f, 1f, outDur);
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(container)) return;
            float inv = 1f - t;
            for (int i = 0; i < links.Count; i++)
            {
                float frac = (i + 1f) / links.Count * inv;
                links[i].Position = from.Lerp(to, frac);
                links[i].Modulate = new Color(0.75f, 0.92f, 1f, inv);
            }
        }), 0f, 1f, backDur);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(container)) container.QueueFree();
        }));
        return outDur;
    }

    public void SpawnSplash(Node2D fxLayer, Vector2 center, Color color, int count = 8)
    {
        for (int i = 0; i < count; i++)
        {
            float angle = (float)(Random.Shared.NextDouble() * Math.PI * 2.0);
            float speed = 18f + (float)Random.Shared.NextDouble() * 34f;
            Vector2 vel = new(MathF.Cos(angle) * speed, MathF.Sin(angle) * speed - 18f);
            float sz = Random.Shared.Next(2, 4);
            var drop = new ColorRect
            {
                Color = color,
                Size = new Vector2(sz, sz),
                Position = center - new Vector2(sz * 0.5f, sz * 0.5f),
                ZIndex = 12,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            fxLayer.AddChild(drop);

            float life = 0.24f + (float)Random.Shared.NextDouble() * 0.16f;
            var tween = fxLayer.CreateTween();
            tween.TweenMethod(Callable.From<float>(t =>
            {
                if (!GodotObject.IsInstanceValid(drop)) return;
                float elapsed = t * life;
                Vector2 p = center + vel * elapsed + new Vector2(0f, 70f * elapsed * elapsed);
                drop.Position = p;
                drop.Color = new Color(color.R, color.G, color.B, 1f - t);
            }), 0f, 1f, life);
            tween.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(drop)) drop.QueueFree();
            }));
        }
    }

    public void SpawnSpellSprite(Node2D fxLayer, Vector2 actorHeadPos, string iconKey)
    {
        var tex = GetSpellFrame(iconKey);
        if (tex == null) return;

        var spr = new Sprite2D
        {
            Texture = tex,
            Centered = true,
            Position = actorHeadPos + new Vector2(0f, -12f),
            Scale = new Vector2(1.4f, 1.4f),
            Modulate = new Color(1f, 1f, 1f, 0f),
            ZIndex = 15,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        fxLayer.AddChild(spr);

        // Vanilla SpellSprite timing: FADE_IN 0.2s -> STATIC 0.8s -> FADE_OUT 0.4s.
        var tween = fxLayer.CreateTween();
        tween.TweenProperty(spr, "modulate:a", 1f, 0.2f);
        tween.Parallel().TweenProperty(spr, "scale", Vector2.One, 0.2f);
        tween.TweenInterval(0.8f);
        tween.TweenProperty(spr, "modulate:a", 0f, 0.4f);
        tween.Parallel().TweenProperty(spr, "position:y", spr.Position.Y - 6f, 0.4f);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(spr)) spr.QueueFree();
        }));
    }

    public void SpawnWorldFlare(Node2D fxLayer, Vector2 center, int rays, float radius, float duration, Color color)
    {
        int rayCount = Math.Clamp(rays, 4, 24);
        var holder = new Node2D { Position = center, ZIndex = 13 };
        for (int i = 0; i < rayCount; i++)
        {
            float angle = i * MathF.PI * 2f / rayCount;
            var ray = new ColorRect
            {
                Color = new Color(color.R, color.G, color.B, 0.85f),
                Size = new Vector2(radius, 2f),
                Position = new Vector2(0f, -1f),
                PivotOffset = new Vector2(0f, 1f),
                Rotation = angle,
                MouseFilter = Control.MouseFilterEnum.Ignore
            };
            holder.AddChild(ray);
        }
        fxLayer.AddChild(holder);

        var tween = fxLayer.CreateTween();
        tween.TweenProperty(holder, "scale", new Vector2(1.25f, 1.25f), duration).SetEase(Tween.EaseType.Out);
        tween.Parallel().TweenProperty(holder, "rotation", 0.6f, duration);
        tween.Parallel().TweenProperty(holder, "modulate:a", 0f, duration);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(holder)) holder.QueueFree();
        }));
    }

    public void SpawnConeFx(PixelParticleSystem particles, IReadOnlyList<Vector2> cellCenters, string coneKind)
    {
        ParticleKind kind = coneKind switch
        {
            "fireblast" or "dragons_breath" => ParticleKind.Flame,
            "regrowth" => ParticleKind.Leaf,
            "blunderbuss" => ParticleKind.Smoke,
            _ => ParticleKind.Energy
        };

        int perCell = coneKind is "scan" ? 1 : 3;
        foreach (var center in cellCenters)
        {
            if (coneKind == "scan")
                particles.EmitCheckedCell(center, 0.05f);
            else
                particles.EmitParticle(center, kind, perCell);
            if (coneKind == "blunderbuss")
                particles.EmitParticle(center, ParticleKind.Spark, 2);
        }
    }

    public void SpawnScreenFlash(Node hostNode, Color color, float duration)
    {
        var layer = new CanvasLayer { Layer = 100 };
        var rect = new ColorRect
        {
            Color = new Color(color.R, color.G, color.B, 0.72f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        rect.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        layer.AddChild(rect);
        hostNode.AddChild(layer);

        var tween = hostNode.CreateTween();
        tween.TweenProperty(rect, "color:a", 0f, Math.Clamp(duration, 0.10f, 0.60f)).SetTrans(Tween.TransitionType.Quad);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(layer)) layer.QueueFree();
        }));
    }
}
