using Godot;
using HelveticRollsPixelDungeon.Bootstrap;

namespace HelveticRollsPixelDungeon.Rendering;

/// <summary>对照原版 Speck.java 的图标型粒子枚举（基于 specks.png 7×7 切帧）。</summary>
public enum SpeckType
{
    Healing = 0,
    Star = 1,
    Light = 2,
    Question = 3,
    Up = 4,
    Scream = 5,
    Bone = 6,
    Wool = 7,
    Rock = 8,
    Note = 9,
    Change = 10,
    Heart = 11,
    Bubble = 12,
    Steam = 13,
    Coin = 14,
    Down = 15,

    Discover = 101,
    Evoke = 102,
    Mask = 103,
    Crown = 104,
    Rattle = 105,
    Jet = 106,
    Toxic = 107,
    Corrosion = 108,
    Paralysis = 109,
    Dust = 110,
    Stench = 111,
    Forge = 112,
    Confusion = 113,
    RedLight = 114,
    Calm = 115,
    Smoke = 116,
    Storm = 117,
    Inferno = 118,
    Blizzard = 119
}

/// <summary>对照原版 effects/particles/*.java 的 23 种像素粒子样式。</summary>
public enum ParticleKind
{
    Blood,
    Leaf,
    Flame,
    Poison,
    Shadow,
    Shaft,
    Spark,
    Elmo,
    Blast,
    Smoke,
    Snow,
    Web,
    Energy,
    Purple,
    Rainbow,
    Earth,
    Corrosion,
    Flow,
    Wind,
    Wool,
    Challenge,
    Pitfall,
    Sacrificial
}

/// <summary>
/// 原版 Pixel Dungeon 统一像素粒子引擎：
/// 单节点 _Process 驱动所有 Speck 图块粒子、23 类 PixelParticle 像素粒子、水面波纹与搜索格，
/// 避免创建大量独立 Tween 节点，保持高帧率与原版质感。
/// </summary>
public partial class PixelParticleSystem : Node2D
{
    private const int SpeckSize = 7;
    private const int MaxParticles = 420;

    private Texture2D? _specksTexture;
    private readonly Dictionary<int, AtlasTexture> _speckFrames = [];
    private readonly List<ParticleState> _particles = [];
    private AtlasTexture? _rippleFrame;

    private sealed class ParticleState
    {
        public required CanvasItem Node { get; init; }
        public Vector2 Position;
        public Vector2 Velocity;
        public Vector2 Accel;
        public float RotationDeg;
        public float AngularSpeedDeg;
        public float Age;
        public float Lifespan;
        public float StartSize;
        public float EndSize;
        public float StartAlpha = 1f;
        public float EndAlpha = 0f;
        public float BaseScale = 1f;
        public Color BaseColor = Colors.White;
        public Color? EndColor;
        public bool Discover;
        public bool Ripple;
        public bool CheckedCell;
        public bool PulsateScale;
        public bool SmoothFadeInOut;
    }

    public override void _Ready()
    {
        TextureFilter = TextureFilterEnum.Nearest;
        _specksTexture = GameApp.Instance.Textures.LoadTexture("res://assets/effects/specks.png");
    }

    public void Clear()
    {
        foreach (var p in _particles)
        {
            if (IsInstanceValid(p.Node))
                p.Node.QueueFree();
        }
        _particles.Clear();
    }

    public override void _Process(double delta)
    {
        float dt = (float)delta;

        for (int i = _particles.Count - 1; i >= 0; i--)
        {
            var p = _particles[i];
            p.Age += dt;
            if (p.Age >= p.Lifespan || !IsInstanceValid(p.Node))
            {
                if (IsInstanceValid(p.Node)) p.Node.QueueFree();
                _particles.RemoveAt(i);
                continue;
            }

            if (p.Age < 0f) continue;
            p.Node.Visible = true;
            float t = Math.Clamp(p.Age / p.Lifespan, 0f, 1f);
            p.Velocity += p.Accel * dt;
            p.Position += p.Velocity * dt;
            p.RotationDeg += p.AngularSpeedDeg * dt;

            float alpha = p.SmoothFadeInOut
                ? Mathf.Sin(t * MathF.PI)
                : Mathf.Lerp(p.StartAlpha, p.EndAlpha, t);

            Color col = p.EndColor is { } ec ? p.BaseColor.Lerp(ec, t) : p.BaseColor;
            col.A *= alpha;

            if (p.Node is Sprite2D spr)
            {
                spr.Position = p.Position;
                spr.RotationDegrees = p.RotationDeg;
                float s = p.PulsateScale ? p.BaseScale * (0.9f + 1.8f * t) : p.BaseScale;
                if (p.Discover) s = Math.Min(t, 1f - t) * 2f;
                else if (p.Ripple) s = t;
                spr.Scale = new Vector2(s, s);
                spr.Modulate = col;
            }
            else if (p.Node is ColorRect rect)
            {
                float sz = Mathf.Max(1f, Mathf.Lerp(p.StartSize, p.EndSize, t));
                if (p.CheckedCell) sz = 16f * alpha;
                rect.Size = new Vector2(sz, sz);
                rect.Position = p.Position - rect.Size * 0.5f;
                rect.Color = col;
            }
        }
    }

    public void EmitSpeck(Vector2 worldPos, SpeckType type, int count = 1)
    {
        for (int i = 0; i < count; i++)
            SpawnOneSpeck(worldPos, type, i);
    }

    public void EmitParticle(Vector2 worldPos, ParticleKind kind, int count, Vector2? dir = null)
    {
        for (int i = 0; i < count; i++)
            SpawnOnePixelParticle(worldPos, kind, dir);
    }

    public void EmitRipple(Vector2 worldPos)
    {
        _rippleFrame ??= new AtlasTexture
        {
            Atlas = GameApp.Instance.Textures.LoadTexture("res://assets/effects/effects.png"),
            Region = new Rect2(0, 0, 16, 16)
        };
        EnsureCapacity();
        var sprite = new Sprite2D { Texture = _rippleFrame, Position = worldPos, Scale = Vector2.Zero };
        AddChild(sprite);
        _particles.Add(new ParticleState { Node = sprite, Position = worldPos, Ripple = true, Lifespan = 0.5f });
    }

    public void EmitCheckedCell(Vector2 tileCenter, float delay)
    {
        EnsureCapacity();
        var blue = Color.FromHtml("55AAFF");
        var size = Vector2.One * (16f * 0.8f);
        var rect = new ColorRect
        {
            Color = new Color(blue, delay > 0 ? 0f : 0.8f), Size = size, Position = tileCenter - size / 2,
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        AddChild(rect);
        _particles.Add(new ParticleState
        {
            Node = rect, Position = tileCenter, CheckedCell = true, BaseColor = blue,
            Age = -delay, StartAlpha = 0.8f, Lifespan = 0.8f
        });
    }

    public void EmitDiscover(Vector2 tileCenter)
    {
        for (int i = 0; i < 4; i++)
            SpawnOneSpeck(tileCenter, SpeckType.Discover, i, i * 0.1f);
    }

    private void SpawnOneSpeck(Vector2 worldPos, SpeckType type, int index, float delay = 0f)
    {
        int frame = type switch
        {
            SpeckType.Discover or SpeckType.RedLight => (int)SpeckType.Light,
            SpeckType.Evoke or SpeckType.Mask or SpeckType.Crown or SpeckType.Forge => (int)SpeckType.Star,
            SpeckType.Rattle => (int)SpeckType.Bone,
            SpeckType.Jet or SpeckType.Toxic or SpeckType.Corrosion or SpeckType.Paralysis
                or SpeckType.Stench or SpeckType.Confusion or SpeckType.Storm or SpeckType.Dust
                or SpeckType.Smoke or SpeckType.Blizzard or SpeckType.Inferno => (int)SpeckType.Steam,
            SpeckType.Calm => (int)SpeckType.Scream,
            _ => (int)type
        };

        var tex = GetSpeckFrame(frame);
        if (tex == null) return;

        EnsureCapacity();
        var spr = new Sprite2D
        {
            Texture = tex,
            Centered = true,
            TextureFilter = TextureFilterEnum.Nearest,
            Position = worldPos
        };
        AddChild(spr);

        var st = new ParticleState
        {
            Node = spr,
            Position = worldPos,
            Lifespan = 1f
        };

        var rng = Random.Shared;
        float Rand(float min, float max) => min + (float)rng.NextDouble() * (max - min);
        Vector2 Polar(float angleRad, float speed) => new(MathF.Cos(angleRad) * speed, MathF.Sin(angleRad) * speed);

        switch (type)
        {
            case SpeckType.Healing:
                st.Position += new Vector2(Rand(-4f, 4f), Rand(-2f, 2f));
                st.Velocity = new Vector2(0f, -20f);
                st.Lifespan = 1f;
                break;

            case SpeckType.Star:
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(16f, 90f));
                st.Accel = new Vector2(0f, 128f);
                st.RotationDeg = Rand(0f, 360f);
                st.AngularSpeedDeg = Rand(-360f, 360f);
                st.Lifespan = 0.85f;
                break;

            case SpeckType.Forge:
                st.Velocity = Polar(Rand(-MathF.PI, 0f), Rand(12f, 64f));
                st.Accel = new Vector2(0f, 128f);
                st.RotationDeg = Rand(0f, 360f);
                st.AngularSpeedDeg = Rand(-360f, 360f);
                st.Lifespan = 0.51f;
                break;

            case SpeckType.Evoke:
                st.Velocity = Polar(Rand(-MathF.PI, 0f), 50f);
                st.Accel = new Vector2(0f, 50f);
                st.RotationDeg = Rand(0f, 360f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                break;

            case SpeckType.Mask:
                st.Velocity = Polar(index * MathF.PI / 5f, 50f);
                st.Accel = -st.Velocity;
                st.RotationDeg = index * 36f;
                st.AngularSpeedDeg = 360f;
                st.Lifespan = 1f;
                break;

            case SpeckType.Crown:
                st.Accel = new Vector2(index % 2 == 0 ? Rand(-512f, -256f) : Rand(256f, 512f), 0f);
                st.AngularSpeedDeg = st.Accel.X < 0 ? -180f : 180f;
                st.Lifespan = 0.5f;
                break;

            case SpeckType.RedLight:
                st.BaseColor = new Color(0.8f, 0f, 0f);
                st.RotationDeg = Rand(0f, 360f);
                st.AngularSpeedDeg = 90f;
                st.Lifespan = 1f;
                break;

            case SpeckType.Light:
                st.RotationDeg = Rand(0f, 360f);
                st.AngularSpeedDeg = 90f;
                st.Lifespan = 1f;
                break;

            case SpeckType.Discover:
                st.RotationDeg = Rand(0f, 360f);
                st.AngularSpeedDeg = 90f;
                st.Lifespan = 0.5f;
                st.Discover = true;
                st.Age = -delay;
                spr.Scale = Vector2.Zero;
                spr.Visible = delay == 0;
                break;

            case SpeckType.Question:
                st.Lifespan = 0.8f;
                break;

            case SpeckType.Up:
                st.Velocity = new Vector2(0f, -20f);
                st.Lifespan = 1f;
                break;

            case SpeckType.Scream:
            case SpeckType.Calm:
                if (type == SpeckType.Calm) st.BaseColor = new Color(0f, 1f, 1f);
                st.PulsateScale = true;
                st.Lifespan = 0.75f;
                break;

            case SpeckType.Bone:
            case SpeckType.Rattle:
                st.Lifespan = 0.2f;
                st.Velocity = new Vector2(Rand(-40f, 40f), -50f);
                st.Accel = new Vector2(0f, 400f);
                st.AngularSpeedDeg = st.Velocity.X * 10f;
                break;

            case SpeckType.Wool:
                st.Lifespan = 0.5f;
                st.Velocity = new Vector2(Rand(-10f, 10f), -20f);
                st.Accel = new Vector2(0f, 40f);
                break;

            case SpeckType.Rock:
                st.Lifespan = 0.5f;
                st.Velocity = new Vector2(Rand(-40f, 40f), -60f);
                st.Accel = new Vector2(0f, 220f);
                break;

            case SpeckType.Note:
                st.BaseColor = ColorFromInt(rng.Next(0x1000000));
                st.AngularSpeedDeg = (rng.Next(2) * 2 - 1) * 30f;
                st.Velocity = new Vector2(0f, -20f);
                st.Lifespan = 1.1f;
                break;

            case SpeckType.Change:
                st.RotationDeg = Rand(0f, 360f);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(0f, 20f));
                st.Lifespan = 1f;
                break;

            case SpeckType.Heart:
                st.BaseColor = ColorFromInt(0xFF0000);
                st.Velocity = new Vector2(Rand(-8f, 8f), -30f);
                st.Accel = new Vector2(0f, 20f);
                st.Lifespan = 0.9f;
                break;

            case SpeckType.Bubble:
                st.Velocity = new Vector2(0f, -15f);
                st.Lifespan = 0.5f;
                break;

            case SpeckType.Steam:
                st.Velocity = new Vector2(Rand(-10f, 10f), Rand(-20f, -10f));
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Coin:
                st.Velocity = new Vector2(Rand(-32f, 32f), Rand(-110f, -70f));
                st.Accel = new Vector2(0f, 400f);
                st.Lifespan = 0.45f;
                st.EndAlpha = 0.4f;
                break;

            case SpeckType.Down:
                st.Velocity = new Vector2(0f, 20f);
                st.Lifespan = 1f;
                break;

            case SpeckType.Toxic:
                st.BaseColor = ColorFromInt(0x50FF60);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Corrosion:
                st.BaseColor = ColorFromInt(0xAAAAAA);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Paralysis:
                st.BaseColor = ColorFromInt(0xFFFF66);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Stench:
                st.BaseColor = ColorFromInt(0x003300);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Confusion:
                st.BaseColor = ColorFromInt(0xFF88FF);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Storm:
                st.BaseColor = ColorFromInt(0x8AD8D8);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Inferno:
                st.BaseColor = ColorFromInt(0xEE7722);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Blizzard:
                st.BaseColor = ColorFromInt(0xFFFFFF);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), 10f);
                st.AngularSpeedDeg = Rand(-180f, 180f);
                st.Lifespan = 1f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Smoke:
                st.BaseColor = ColorFromInt(0x222222);
                st.Velocity = new Vector2(Rand(-10f, 10f), -25f);
                st.AngularSpeedDeg = Rand(-90f, 90f);
                st.Lifespan = 0.8f;
                st.SmoothFadeInOut = true;
                break;

            case SpeckType.Jet:
                st.BaseColor = ColorFromInt(0x88CCFF);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(20f, 48f));
                st.Lifespan = 0.45f;
                break;

            case SpeckType.Dust:
                st.BaseColor = ColorFromInt(0xCCAA88);
                st.Velocity = new Vector2(Rand(-16f, 16f), Rand(-24f, -8f));
                st.Lifespan = 0.65f;
                break;
        }

        _particles.Add(st);
    }

    private void SpawnOnePixelParticle(Vector2 worldPos, ParticleKind kind, Vector2? dir)
    {
        EnsureCapacity();
        var rng = Random.Shared;
        float Rand(float min, float max) => min + (float)rng.NextDouble() * (max - min);
        Vector2 Polar(float angleRad, float speed) => new(MathF.Cos(angleRad) * speed, MathF.Sin(angleRad) * speed);

        var rect = new ColorRect
        {
            Size = new Vector2(2f, 2f),
            MouseFilter = Control.MouseFilterEnum.Ignore
        };
        AddChild(rect);

        var st = new ParticleState
        {
            Node = rect,
            Position = worldPos + new Vector2(Rand(-3f, 3f), Rand(-3f, 3f)),
            Lifespan = 0.45f,
            StartSize = 2f,
            EndSize = 1f,
            BaseColor = Colors.White
        };

        switch (kind)
        {
            case ParticleKind.Blood:
                st.BaseColor = ColorFromInt(0xCC0000);
                Vector2 baseDir = dir ?? Vector2.Zero;
                st.Velocity = baseDir.LengthSquared() > 0.01f
                    ? baseDir.Normalized() * Rand(20f, 48f) + new Vector2(Rand(-14f, 14f), Rand(-18f, 6f))
                    : new Vector2(Rand(-30f, 30f), Rand(-40f, -10f));
                st.Accel = new Vector2(0f, 160f);
                st.Lifespan = 0.4f;
                st.StartSize = 2.5f;
                st.EndSize = 1.5f;
                break;

            case ParticleKind.Leaf:
                st.BaseColor = ColorFromInt(0x004400).Lerp(ColorFromInt(0x88CC44), (float)rng.NextDouble());
                st.Velocity = new Vector2(Rand(-24f, 24f), Rand(-36f, -14f));
                st.Accel = new Vector2(0f, 45f);
                st.Lifespan = Rand(0.55f, 0.9f);
                st.StartSize = 2.5f;
                st.EndSize = 2f;
                break;

            case ParticleKind.Flame:
                st.BaseColor = ColorFromInt(0xFFAA33);
                st.EndColor = ColorFromInt(0xCC2200);
                st.Velocity = new Vector2(Rand(-10f, 10f), Rand(-32f, -18f));
                st.Lifespan = Rand(0.35f, 0.6f);
                st.StartSize = 3f;
                st.EndSize = 0.5f;
                break;

            case ParticleKind.Poison:
                st.BaseColor = ColorFromInt(0x8844FF).Lerp(ColorFromInt(0x44CC55), (float)rng.NextDouble());
                st.Velocity = new Vector2(Rand(-14f, 14f), Rand(-28f, -12f));
                st.Lifespan = 0.65f;
                st.StartSize = 2.5f;
                st.EndSize = 0.5f;
                break;

            case ParticleKind.Shadow:
                st.BaseColor = ColorFromInt(0x110022);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(10f, 24f));
                st.Lifespan = 0.5f;
                st.StartSize = 3.5f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Shaft:
                st.BaseColor = new Color(1f, 0.98f, 0.72f, 0.75f);
                st.Velocity = new Vector2(0f, -12f);
                st.Lifespan = 0.9f;
                st.StartSize = 2.5f;
                st.EndSize = 2f;
                break;

            case ParticleKind.Spark:
                st.BaseColor = ColorFromInt(0xFFFF66);
                st.EndColor = Colors.White;
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(24f, 64f));
                st.Lifespan = 0.35f;
                st.StartSize = 2.5f;
                st.EndSize = 0.5f;
                break;

            case ParticleKind.Elmo:
                st.BaseColor = ColorFromInt(0x22EE66);
                st.EndColor = ColorFromInt(0x114422);
                st.Velocity = new Vector2(Rand(-12f, 12f), Rand(-34f, -16f));
                st.Lifespan = 0.55f;
                st.StartSize = 2.5f;
                st.EndSize = 0.8f;
                break;

            case ParticleKind.Blast:
                st.BaseColor = ColorFromInt(0xFF4400).Lerp(ColorFromInt(0xFFDD44), (float)rng.NextDouble());
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(32f, 80f));
                st.Accel = -st.Velocity * 1.4f;
                st.Lifespan = 0.45f;
                st.StartSize = 3.5f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Smoke:
                st.BaseColor = ColorFromInt(0x333333).Lerp(ColorFromInt(0x777777), (float)rng.NextDouble());
                st.Velocity = new Vector2(Rand(-8f, 8f), Rand(-24f, -12f));
                st.Lifespan = 0.85f;
                st.StartSize = 2f;
                st.EndSize = 4f;
                break;

            case ParticleKind.Snow:
                st.BaseColor = new Color(0.92f, 0.96f, 1f);
                st.Velocity = new Vector2(Rand(-18f, 18f), Rand(16f, 34f));
                st.Lifespan = 0.75f;
                st.StartSize = 2f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Web:
                st.BaseColor = new Color(0.9f, 0.9f, 0.95f, 0.8f);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(6f, 14f));
                st.Lifespan = 0.6f;
                st.StartSize = 1.5f;
                st.EndSize = 1.5f;
                break;

            case ParticleKind.Energy:
                st.BaseColor = ColorFromInt(0x44FFFF);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(20f, 50f));
                st.Lifespan = 0.42f;
                st.StartSize = 2.5f;
                st.EndSize = 0.5f;
                break;

            case ParticleKind.Purple:
                st.BaseColor = ColorFromInt(0xCC55FF);
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(16f, 40f));
                st.Lifespan = 0.5f;
                st.StartSize = 2.5f;
                st.EndSize = 0.5f;
                break;

            case ParticleKind.Rainbow:
                st.BaseColor = ColorFromInt(rng.Next(0x1000000));
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(16f, 42f));
                st.Lifespan = 0.5f;
                st.StartSize = 2.5f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Earth:
                st.BaseColor = ColorFromInt(0x553311).Lerp(ColorFromInt(0x886633), (float)rng.NextDouble());
                st.Velocity = new Vector2(Rand(-28f, 28f), Rand(-50f, -20f));
                st.Accel = new Vector2(0f, 180f);
                st.Lifespan = 0.48f;
                st.StartSize = 3f;
                st.EndSize = 1.5f;
                break;

            case ParticleKind.Corrosion:
                st.BaseColor = ColorFromInt(0x664422).Lerp(ColorFromInt(0x88CC22), (float)rng.NextDouble());
                st.Velocity = Polar(Rand(0f, Mathf.Tau), Rand(8f, 22f));
                st.Lifespan = 0.6f;
                st.StartSize = 2.5f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Flow:
                st.BaseColor = ColorFromInt(0x66BBFF);
                st.Velocity = new Vector2(Rand(-16f, 16f), Rand(-24f, -8f));
                st.Accel = new Vector2(0f, 80f);
                st.Lifespan = 0.45f;
                st.StartSize = 2f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Wind:
                st.BaseColor = new Color(0.85f, 0.95f, 1f, 0.65f);
                st.Velocity = new Vector2(Rand(28f, 64f), Rand(-8f, 8f));
                st.Lifespan = 0.4f;
                st.StartSize = 2f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Wool:
                st.BaseColor = ColorFromInt(0xD8D4C8);
                st.Velocity = new Vector2(Rand(-16f, 16f), Rand(-24f, -8f));
                st.Accel = new Vector2(0f, 36f);
                st.Lifespan = 0.55f;
                st.StartSize = 3f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Challenge:
                st.BaseColor = ColorFromInt(0xFF4444);
                st.EndColor = ColorFromInt(0xFFFF66);
                st.Velocity = new Vector2(Rand(-12f, 12f), Rand(-36f, -18f));
                st.Lifespan = 0.6f;
                st.StartSize = 2.5f;
                st.EndSize = 1f;
                break;

            case ParticleKind.Pitfall:
                st.BaseColor = ColorFromInt(0x2A2A35);
                st.Velocity = new Vector2(Rand(-18f, 18f), Rand(16f, 44f));
                st.Lifespan = 0.5f;
                st.StartSize = 2.5f;
                st.EndSize = 0.5f;
                break;

            case ParticleKind.Sacrificial:
                st.BaseColor = ColorFromInt(0x66CCFF).Lerp(ColorFromInt(0x2266FF), (float)rng.NextDouble());
                st.Velocity = new Vector2(Rand(-10f, 10f), Rand(-34f, -14f));
                st.Lifespan = 0.65f;
                st.StartSize = 2.5f;
                st.EndSize = 0.5f;
                break;
        }

        _particles.Add(st);
    }

    private AtlasTexture? GetSpeckFrame(int frame)
    {
        if (_specksTexture == null) return null;
        if (_speckFrames.TryGetValue(frame, out var cached)) return cached;

        int cols = Math.Max(1, _specksTexture.GetWidth() / SpeckSize);
        int col = frame % cols;
        int row = frame / cols;
        if ((row + 1) * SpeckSize > _specksTexture.GetHeight())
            return null;

        var atlas = new AtlasTexture
        {
            Atlas = _specksTexture,
            Region = new Rect2(col * SpeckSize, row * SpeckSize, SpeckSize, SpeckSize),
            FilterClip = true
        };
        _speckFrames[frame] = atlas;
        return atlas;
    }

    private void EnsureCapacity()
    {
        while (_particles.Count >= MaxParticles)
        {
            var oldest = _particles[0];
            _particles.RemoveAt(0);
            if (IsInstanceValid(oldest.Node))
                oldest.Node.QueueFree();
        }
    }

    private static Color ColorFromInt(int rgb) =>
        new(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
}
