using Godot;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRollsPixelDungeon.Rendering.Effects;

/// <summary>
/// 环境 Blob 与已点燃炸弹引信的持续粒子渲染器：
/// 每隔约 0.14s 在英雄可见视野内为活跃的火焰、毒气、麻痹毒气、迷乱毒气、寒霜、暴风雪与炼狱火海
/// 发射对应的原版 Speck/PixelParticle，并在点燃的地面炸弹上持续冒出红光火花。
/// </summary>
public sealed class BlobRenderer
{
    private const float EmitInterval = 0.14f;
    private float _timer;

    public void Reset() => _timer = 0f;

    public void Tick(double delta, GameSession? session, PixelParticleSystem particles, Func<GridPoint, Vector2> gridToWorldCenter)
    {
        if (session == null) return;
        _timer -= (float)delta;
        if (_timer > 0f) return;
        _timer = EmitInterval;

        var fov = session.Hero.FieldOfView;
        var map = session.Map;

        foreach (var blob in session.ActiveBlobs)
        {
            if (blob.Volume <= 0 || blob.Cur == null) continue;
            var area = blob.Area;
            if (area.Width <= 0 || area.Height <= 0) continue;

            for (int y = area.Y; y < area.Y + area.Height; y++)
            {
                for (int x = area.X; x < area.X + area.Width; x++)
                {
                    var p = new GridPoint(x, y);
                    if (!map.Contains(p) || !fov.Contains(p)) continue;
                    int vol = blob.VolumeAt(p);
                    if (vol <= 0) continue;

                    // Keep density crisp without saturating the 420-particle budget.
                    if (Random.Shared.NextDouble() > 0.55) continue;
                    Vector2 world = gridToWorldCenter(p) + new Vector2(
                        (float)(Random.Shared.NextDouble() * 10.0 - 5.0),
                        (float)(Random.Shared.NextDouble() * 8.0 - 4.0));

                    EmitForBlob(blob.BlobTypeId, world, particles);
                }
            }
        }

        // Pulsing red sparks on any lit-fuse ground bomb in sight.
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

    private static void EmitForBlob(string blobTypeId, Vector2 worldPos, PixelParticleSystem particles)
    {
        switch (blobTypeId)
        {
            case BaseBlobIds.Electricity:
                particles.EmitSpeck(worldPos, SpeckType.Star, 1);
                break;
            case BaseBlobIds.Fire:
                particles.EmitParticle(worldPos, ParticleKind.Flame, 2);
                break;
            case BaseBlobIds.Inferno:
                particles.EmitSpeck(worldPos, SpeckType.Inferno, 1);
                particles.EmitParticle(worldPos, ParticleKind.Flame, 1);
                break;
            case BaseBlobIds.ToxicGas:
                particles.EmitSpeck(worldPos, SpeckType.Toxic, 1);
                break;
            case BaseBlobIds.ParalyticGas:
                particles.EmitSpeck(worldPos, SpeckType.Paralysis, 1);
                break;
            case BaseBlobIds.ConfusionGas:
                particles.EmitSpeck(worldPos, SpeckType.Confusion, 1);
                break;
            case BaseBlobIds.Freezing:
                particles.EmitParticle(worldPos, ParticleKind.Snow, 2);
                break;
            case BaseBlobIds.Blizzard:
                particles.EmitSpeck(worldPos, SpeckType.Blizzard, 1);
                particles.EmitParticle(worldPos, ParticleKind.Snow, 1);
                break;
            default:
                particles.EmitSpeck(worldPos, SpeckType.Smoke, 1);
                break;
        }
    }
}
