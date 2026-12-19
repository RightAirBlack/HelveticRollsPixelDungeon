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
    private static readonly CanvasItemMaterial AdditiveMaterial = new()
    {
        BlendMode = CanvasItemMaterial.BlendModeEnum.Add
    };

    private static AtlasTexture? GetEffectRegion(string key) =>
        GameApp.Instance.Textures.GetNamedFrame(GameApp.Instance.Data.Database.Sprites[BaseVisualIds.Effects], key);

    private static AtlasTexture? GetSpellFrame(string key) =>
        GameApp.Instance.Textures.GetNamedFrame(GameApp.Instance.Data.Database.Sprites[BaseVisualIds.SpellIcons], key);

    /// <summary>伏击感叹号留在命中瞬间的精灵中心，独立于目标移动和死亡，在一秒内收缩并淡出。</summary>
    /// <param name="actorLayer">当前楼层的角色层，切层时一并清理。</param>
    /// <param name="center">命中位置在角色层中的坐标。</param>
    public void SpawnSurprise(Node2D actorLayer, Vector2 center)
    {
        if (GetEffectRegion(SpriteKeys.FxExclamation) is not { } texture) return;
        var mark = new Sprite2D
        {
            Texture = texture,
            Position = center,
            ZIndex = 1,
            Scale = new Vector2(1.25f, 2f),
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        actorLayer.AddChild(mark);
        var tween = mark.CreateTween();
        tween.TweenMethod(Callable.From<float>(remaining =>
        {
            mark.Scale = new Vector2(1f + remaining / 4f, 1f + remaining);
            mark.Modulate = new Color(1f, 1f, 1f, MathF.Sqrt(remaining));
        }), 1f, 0f, 1f);
        tween.TweenCallback(Callable.From(mark.QueueFree));
    }

    /// <summary>按基准速度 240 px/s 与速度倍率计算直线飞行耗时，不做长距离上限截断。</summary>
    /// <param name="distancePx">起止点像素距离。</param>
    /// <param name="speedScale">相对基准速度的倍率。</param>
    /// <returns>飞行持续时间（秒）。</returns>
    public static float CalculateMissileDuration(float distancePx, float speedScale = 1f)
    {
        float speed = MissileSpeedPxPerSec * MathF.Max(0.1f, speedScale);
        return MathF.Max(0.06f, distancePx / speed);
    }

    /// <summary>生成沿直线匀速飞行的投掷物/飞镖精灵；支持贴图校准角、向左水平翻转及接力启动延迟。</summary>
    /// <param name="fxLayer">特效图层节点。</param>
    /// <param name="itemDefId">物品 ID 或物品图集命名帧键。</param>
    /// <param name="from">起点世界坐标。</param>
    /// <param name="to">终点世界坐标。</param>
    /// <param name="appearanceKey">未鉴定时使用的外观覆盖键。</param>
    /// <param name="visual">可选飞行视觉配置，未传时从物品定义或默认配置解析。</param>
    /// <param name="startDelaySec">起飞前等待秒数（用于投掷落地后再发射的陷阱接力）。</param>
    /// <param name="fadeIn">是否在飞行期间从全透明渐显至不透明（对齐原版回旋镖返航表现）。</param>
    /// <param name="onArrived">抵达终点时的回调。</param>
    /// <returns>本次飞行的单段持续时间（秒）。</returns>
    public float SpawnMissileFlight(Node2D fxLayer, string itemDefId, Vector2 from, Vector2 to, string? appearanceKey,
        ProjectileVisualDef? visual = null, float startDelaySec = 0f, bool fadeIn = false, Action? onArrived = null)
    {
        var app = GameApp.Instance;
        ItemDef? itemDef = null;
        bool hasItemDef = app.Data.Database.Items.TryGet(itemDefId, out itemDef);
        var cfg = visual ?? (hasItemDef ? itemDef?.Projectile : null) ?? ProjectileVisualDef.Default;
        float dist = from.DistanceTo(to);
        float duration = CalculateMissileDuration(dist, cfg.SpeedScale);

        Texture2D? tex = null;
        if (hasItemDef && itemDef != null)
            tex = ItemDisplayHelper.ResolveDefIcon(app, itemDef, appearanceKey);
        else if (app.Data.Database.Sprites.TryGet(BaseVisualIds.ItemsSheet, out var itemsSheet) && itemsSheet.HasFrame(itemDefId))
            tex = app.Textures.GetNamedFrame(itemsSheet, itemDefId);

        bool delayed = startDelaySec > 0.005f;
        var root = new Node2D { Position = from, ZIndex = 12, Visible = !delayed };
        var visualSprite = new Sprite2D
        {
            Texture = tex,
            Centered = true,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest,
            Scale = Vector2.One,
            Modulate = fadeIn ? new Color(1f, 1f, 1f, 0f) : Colors.White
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
            root.AddChild(visualSprite);
        }

        Vector2 delta = to - from;
        float flightAngleDeg = delta.LengthSquared() > 1e-4f ? Mathf.RadToDeg(MathF.Atan2(delta.Y, delta.X)) : 0f;
        bool flipLeft = cfg.FlipLeft && delta.X < 0f;
        visualSprite.FlipH = flipLeft;

        // 默认贴图头部朝右上（-45°），向右飞加 SpriteAngleOffset，向左翻转后需镜像校准并反转角速度。
        float startAngleDeg = flipLeft
            ? flightAngleDeg + 180f - cfg.SpriteAngleOffset
            : flightAngleDeg + cfg.SpriteAngleOffset;
        float angularSpeed = flipLeft ? -cfg.AngularSpeed : cfg.AngularSpeed;
        visualSprite.RotationDegrees = startAngleDeg;

        fxLayer.AddChild(root);

        var tween = fxLayer.CreateTween();
        if (delayed)
        {
            tween.TweenInterval(startDelaySec);
            tween.TweenCallback(Callable.From(() =>
            {
                if (GodotObject.IsInstanceValid(root))
                    root.Visible = true;
            }));
        }

        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(root)) return;
            root.Position = from.Lerp(to, t);
            if (MathF.Abs(angularSpeed) > 0.01f && GodotObject.IsInstanceValid(visualSprite))
                visualSprite.RotationDegrees = startAngleDeg + angularSpeed * duration * t;
            if (fadeIn && GodotObject.IsInstanceValid(visualSprite))
                visualSprite.Modulate = new Color(1f, 1f, 1f, t);
        }), 0f, 1f, duration);

        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(root))
                root.QueueFree();
            onArrived?.Invoke();
        }));

        return duration;
    }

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
        if (kind == ProjectileKinds.Gun)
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

    /// <summary>生成激光束特效，视觉时长与叠加混合模式对齐原版 Beam.java（DeathRay 0.5s / HealthRay 0.75s / LightRay 1.0s）。</summary>
    public float SpawnBeam(Node2D fxLayer, Vector2 from, Vector2 to, string beamKind, Color tint)
    {
        string regionKey = beamKind switch
        {
            "death_ray" => SpriteKeys.FxDeathRay,
            "health_ray" => SpriteKeys.FxHealthRay,
            _ => SpriteKeys.FxLightRay
        };
        var tex = GetEffectRegion(regionKey);
        if (tex == null) return 0.16f;

        Vector2 delta = to - from;
        float length = MathF.Max(8f, delta.Length());
        float texW = MathF.Max(1f, tex.GetWidth());
        float texH = MathF.Max(1f, tex.GetHeight());
        var sprite = new Sprite2D
        {
            Texture = tex,
            Centered = false,
            Offset = new Vector2(0f, -texH * 0.5f),
            Position = from,
            Rotation = delta.Angle(),
            Scale = new Vector2(length / texW, 1f),
            Modulate = tint,
            Material = AdditiveMaterial,
            ZIndex = 13,
            TextureFilter = CanvasItem.TextureFilterEnum.Nearest
        };
        fxLayer.AddChild(sprite);

        float duration = beamKind switch
        {
            "death_ray" => 0.50f,
            "health_ray" => 0.75f,
            _ => 1.00f
        };
        var tween = fxLayer.CreateTween();
        tween.TweenMethod(Callable.From<float>(p =>
        {
            if (!GodotObject.IsInstanceValid(sprite)) return;
            sprite.Modulate = new Color(tint.R, tint.G, tint.B, tint.A * p);
            sprite.Scale = new Vector2(sprite.Scale.X, p);
        }), 1f, 0f, duration);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(sprite)) sprite.QueueFree();
        }));
        return 0.16f;
    }

    /// <summary>生成闪电弧特效，按原版 Lightning.java 的 0.30s、两段中点随机抖动及叠加高亮绘制。</summary>
    public float SpawnLightning(Node2D fxLayer, PixelParticleSystem particles, IReadOnlyList<(Vector2 From, Vector2 To)> arcs)
    {
        var tex = GetEffectRegion(SpriteKeys.FxLightning);
        if (tex == null || arcs.Count == 0) return 0.16f;

        var container = new Node2D { ZIndex = 14 };
        fxLayer.AddChild(container);

        float texW = MathF.Max(1f, tex.GetWidth());
        float texH = MathF.Max(1f, tex.GetHeight());
        var arcPairs = new List<(Vector2 Start, Vector2 End, Sprite2D Arc1, Sprite2D Arc2)>(arcs.Count);

        foreach (var (a, b) in arcs)
        {
            var arc1 = new Sprite2D
            {
                Texture = tex,
                Centered = false,
                Offset = new Vector2(0f, -texH * 0.5f),
                Position = a,
                Modulate = new Color(0.85f, 0.94f, 1f, 1f),
                Material = AdditiveMaterial,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            var arc2 = new Sprite2D
            {
                Texture = tex,
                Centered = false,
                Offset = new Vector2(0f, -texH * 0.5f),
                Modulate = new Color(0.85f, 0.94f, 1f, 1f),
                Material = AdditiveMaterial,
                TextureFilter = CanvasItem.TextureFilterEnum.Nearest
            };
            container.AddChild(arc1);
            container.AddChild(arc2);
            arcPairs.Add((a, b, arc1, arc2));
            particles.EmitParticle(b, ParticleKind.Spark, 4);
        }

        void UpdateArcSegments(float alpha)
        {
            var col = new Color(0.85f, 0.95f, 1f, alpha);
            foreach (var (start, end, arc1, arc2) in arcPairs)
            {
                Vector2 mid = (start + end) * 0.5f + new Vector2(
                    (float)(Random.Shared.NextDouble() * 8.0 - 4.0),
                    (float)(Random.Shared.NextDouble() * 8.0 - 4.0));
                Vector2 d1 = mid - start;
                arc1.Position = start;
                arc1.Rotation = d1.Angle();
                arc1.Scale = new Vector2(MathF.Max(2f, d1.Length()) / texW, 1f);
                arc1.Modulate = col;

                Vector2 d2 = end - mid;
                arc2.Position = mid;
                arc2.Rotation = d2.Angle();
                arc2.Scale = new Vector2(MathF.Max(2f, d2.Length()) / texW, 1f);
                arc2.Modulate = col;
            }
        }

        UpdateArcSegments(1f);

        const float duration = 0.30f;
        var tween = fxLayer.CreateTween();
        tween.TweenMethod(Callable.From<float>(t =>
        {
            if (!GodotObject.IsInstanceValid(container)) return;
            UpdateArcSegments(1f - t);
        }), 0f, 1f, duration);
        tween.TweenCallback(Callable.From(() =>
        {
            if (GodotObject.IsInstanceValid(container)) container.QueueFree();
        }));
        return 0.16f;
    }

    public void SpawnBlastWave(Node2D fxLayer, PixelParticleSystem particles, Vector2 center, string kind)
    {
        var ringTex = GetEffectRegion(SpriteKeys.FxRipple);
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
        var linkTex = GetEffectRegion(SpriteKeys.FxEtherealChain) ?? GetEffectRegion(SpriteKeys.FxChain);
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

    /// <summary>为地图事件生成以局部原点为中心的渐隐光束。</summary>
    /// <param name="rays">射线数。</param>
    /// <param name="radius">局部像素半径。</param>
    /// <param name="color">中心颜色。</param>
    /// <returns>由调用方挂载并控制旋转与生命周期的光芒节点。</returns>
    private static Node2D CreateFlare(int rays, float radius, Color color)
    {
        int count = Math.Clamp(rays, 4, 24);
        var holder = new Node2D();
        var edge = new Color(color, 0f);
        float halfWidth = radius * MathF.Tan(MathF.PI * 0.42f / count);
        for (int i = 0; i < count; i++)
        {
            holder.AddChild(new Polygon2D
            {
                Polygon = [Vector2.Zero, new Vector2(radius, -halfWidth), new Vector2(radius, halfWidth)],
                VertexColors = [color, edge, edge],
                Rotation = i * MathF.Tau / count
            });
        }
        return holder;
    }

    public void SpawnWorldFlare(Node2D fxLayer, Vector2 center, int rays, float radius, float duration, Color color)
    {
        var holder = CreateFlare(rays, radius, color);
        holder.Position = center;
        holder.ZIndex = 13;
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
