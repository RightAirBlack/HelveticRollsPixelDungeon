using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.Rendering.Effects;

/// <summary>每种 Blob 独立计时。普通与发光粒子分批绘制，避免大面积气体挤掉战斗特效。</summary>
public sealed class BlobRenderer
{
    private readonly Dictionary<string, float> _elapsed = [];
    private readonly List<Particle> _live = [];
    private readonly Node2D _normal = new() { Name = "Blobs", ZIndex = 6 };
    private readonly Node2D _light = new() { Name = "GlowingBlobs", ZIndex = 6 };
    private float _fuseTimer;

    private readonly record struct Particle(string Id, bool Additive, Texture2D? Frame, Color Color,
        Vector2 Origin, Vector2 Velocity, float Angle, float Spin, float Lifetime, float Age);

    public void AttachTo(Node2D renderer)
    {
        _light.Material = new CanvasItemMaterial { BlendMode = CanvasItemMaterial.BlendModeEnum.Add };
        renderer.AddChild(_normal);
        renderer.AddChild(_light);
        _normal.Draw += () => Draw(_normal, false);
        _light.Draw += () => Draw(_light, true);
    }

    public void Reset()
    {
        _elapsed.Clear();
        _live.Clear();
        _normal.QueueRedraw();
        _light.QueueRedraw();
        _fuseTimer = 0;
    }

    /// <summary>按原版发射器保留余时，低帧率时补发仍然存活的粒子。清散后已有粒子自然消退。</summary>
    public void Tick(double delta, GameSession? session, PixelParticleSystem particles, Func<GridPoint, Vector2> gridToWorldCenter)
    {
        if (session == null) return;
        float dt = (float)delta;
        int previous = _live.Count;
        int kept = 0;
        for (int i = 0; i < previous; i++)
        {
            var particle = _live[i];
            float age = particle.Age + dt;
            if (age < particle.Lifetime) _live[kept++] = particle with { Age = age };
        }
        _live.RemoveRange(kept, previous - kept);

        var map = session.Map;
        var fov = session.Hero.FieldOfView;
        var sheet = session.Database.Sprites[BaseVisualIds.Specks];
        foreach (var blob in session.ActiveBlobs)
        {
            string id = blob.BlobTypeId;
            if (blob.Volume <= 0 || blob.Cur == null || !sheet.BlobParticles.TryGetValue(id, out var style)) continue;
            if (!_elapsed.TryGetValue(id, out float elapsed)) elapsed = Random.Shared.NextSingle() * style.Interval;
            elapsed += dt;
            float remainder = _elapsed[id] = elapsed % style.Interval;
            int pulses = (int)MathF.Min(MathF.Floor(elapsed / style.Interval), MathF.Ceiling(style.MaxLife / style.Interval));
            if (pulses == 0) continue;
            var frame = style.Frame == null ? null : Bootstrap.GameApp.Instance.Textures.GetNamedFrame(sheet, style.Frame);
            if (style.Frame != null && frame == null) continue;
            Color color = Color.FromHtml(style.Color);
            // 每一轮都覆盖所有有效格。随机位置在整格内均匀分布，邻格气团的边缘可以自然重叠。
            foreach (var cell in blob.Area.Points())
            {
                if (!map.Contains(cell) || !blob.AlwaysVisible && !fov.Contains(cell) || blob.VolumeAt(cell) <= 0) continue;
                var center = gridToWorldCenter(cell);
                for (int i = pulses - 1; i >= 0; i--)
                    Emit(id, style, frame, color, center, remainder + i * style.Interval);
            }
        }
        if (previous != 0 || _live.Count != 0)
        {
            _normal.QueueRedraw();
            _light.QueueRedraw();
        }

        _fuseTimer -= dt;
        if (_fuseTimer > 0) return;
        _fuseTimer = 0.14f;
        foreach (var gi in map.GroundItems)
        {
            if (!fov.Contains(gi.Position)) continue;
            var inst = session.GroundItem(gi.ItemInstanceId);
            if (inst.FuseRemaining <= 0) continue;

            Vector2 center = gridToWorldCenter(gi.Position) + new Vector2(0f, -4f);
            particles.EmitParticle(center, ParticleKind.Flame, 2);
            particles.EmitParticle(center, ParticleKind.Spark, 1);
        }
    }

    private static float Range(float min, float max) => Mathf.Lerp(min, max, Random.Shared.NextSingle());

    /// <summary>气团的扩散由格子浓度决定，单个气团只旋转和膨胀。火花与雪粒各自保留初速度。</summary>
    private void Emit(string id, BlobParticleDef style, Texture2D? frame, Color color, Vector2 center, float age)
    {
        float life = Range(style.MinLife, style.MaxLife);
        if (age >= life) return;
        var origin = center + new Vector2(Range(-0.5f, 0.5f), Range(-0.5f, 0.5f)) * DungeonRenderer.TileSizePx;
        float spin = Range(style.MinSpin, style.MaxSpin);
        var velocity = Vector2.Zero;
        switch (id)
        {
            case BaseBlobIds.ConfusionGas:
                color = new Color(Random.Shared.Next(256) / 255f, Random.Shared.Next(256) / 255f,
                    Random.Shared.Next(128, 256) / 255f);
                break;
            case BaseBlobIds.Blizzard or BaseBlobIds.Inferno:
                if (Random.Shared.Next(2) == 0) spin = -spin;
                break;
            case BaseBlobIds.Freezing:
                velocity.Y = Range(5, 8);
                origin -= velocity * life;
                break;
            case BaseBlobIds.Electricity:
                velocity = Vector2.FromAngle(-Range(0, Mathf.Pi)) * Range(20, 40);
                break;
        }
        _live.Add(new(id, style.Additive, frame, color, origin, velocity, Range(0, Mathf.Tau), Mathf.DegToRad(spin), life, age));
    }

    /// <summary>复现 Speck 的平方根淡入淡出曲线及各类像素粒子的尺寸、加速度和亮度。</summary>
    private void Draw(Node2D layer, bool additive)
    {
        foreach (var p in _live)
        {
            if (p.Additive != additive) continue;
            float t = p.Age / p.Lifetime;
            var color = p.Color;
            if (p.Frame is {} frame)
            {
                color.A *= MathF.Sqrt(0.5f * MathF.Min(t, 1 - t));
                layer.DrawSetTransform(p.Origin, p.Angle + p.Spin * p.Age, Vector2.One * (1 + t));
                layer.DrawTexture(frame, -frame.GetSize() * 0.5f, color);
                layer.DrawSetTransform(Vector2.Zero);
                continue;
            }

            var position = p.Origin + p.Velocity * p.Age;
            float size = 1;
            switch (p.Id)
            {
                case BaseBlobIds.Fire:
                    position.Y -= 40 * p.Age * p.Age;
                    size = 4 * (1 - t);
                    color.A *= MathF.Min(1, 5 * t);
                    break;
                case BaseBlobIds.Freezing:
                    color.A *= 1.5f * MathF.Min(t, 1 - t);
                    break;
                case BaseBlobIds.Electricity:
                    position.Y += 25 * p.Age * p.Age;
                    size = Range(0, 5 * (1 - t));
                    break;
            }
            layer.DrawRect(new Rect2(position - Vector2.One * (size / 2), Vector2.One * size), color);
        }
    }
}
