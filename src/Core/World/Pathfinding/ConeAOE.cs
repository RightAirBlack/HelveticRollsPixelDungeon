using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Pathfinding;

/// <summary>
/// 对照原版 ConeAOE.java：以中心射向为轴，在给定张角与最大射程内发射密集射线形成扇形覆盖区域。
/// </summary>
public sealed class ConeAOE
{
    public GridPoint Origin { get; }
    public GridPoint Target { get; }
    public IReadOnlyList<Ballistica> Rays { get; }
    public IReadOnlyList<GridPoint> Cells { get; }

    public ConeAOE(LevelMap map, GridPoint from, GridPoint to, float maxDist, float degrees,
        BallisticaFlags flags = BallisticaFlags.MagicBolt)
    {
        Origin = from;
        Target = to;

        if (!map.Contains(from) || maxDist <= 0f)
        {
            Rays = [];
            Cells = [];
            return;
        }

        double centerAngle = from == to
            ? 0.0
            : Math.Atan2(to.Y - from.Y, to.X - from.X);
        double halfRad = Math.Clamp(degrees, 1f, 360f) * Math.PI / 360.0;

        int rayCount = Math.Max(3, (int)Math.Ceiling(degrees / 1.5f) + 1);
        double probeDist = Math.Max(maxDist * 2.0, 12.0);

        var rays = new List<Ballistica>(rayCount);
        var cellSet = new HashSet<GridPoint>();
        var cells = new List<GridPoint>();
        double maxDistSq = maxDist * maxDist + 0.25;

        for (int i = 0; i < rayCount; i++)
        {
            double t = rayCount == 1 ? 0.5 : i / (double)(rayCount - 1);
            double angle = centerAngle - halfRad + t * (2.0 * halfRad);
            int aimX = (int)Math.Round(from.X + Math.Cos(angle) * probeDist);
            int aimY = (int)Math.Round(from.Y + Math.Sin(angle) * probeDist);
            var aim = new GridPoint(
                Math.Clamp(aimX, 0, Math.Max(0, map.Width - 1)),
                Math.Clamp(aimY, 0, Math.Max(0, map.Height - 1)));

            var ray = new Ballistica(map, from, aim, flags);
            rays.Add(ray);

            for (int k = 1; k <= ray.Dist; k++)
            {
                var p = ray.Path[k];
                if ((double)p.EuclideanDistanceSquared(from) > maxDistSq)
                    break;
                if (cellSet.Add(p))
                    cells.Add(p);
            }
        }

        Rays = rays;
        Cells = cells;
    }
}
