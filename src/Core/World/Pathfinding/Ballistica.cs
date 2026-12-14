using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Pathfinding;

[Flags]
public enum BallisticaFlags
{
    None = 0,
    StopTarget = 1,
    StopChars = 2,
    StopSolid = 4,
    IgnoreSoftSolid = 8,
    StopActor = 16,
    WontStop = None,
    Projectile = StopTarget | StopChars | StopSolid,
    MagicBolt = StopChars | StopSolid,
    FriendlyMagic = StopChars | StopSolid | IgnoreSoftSolid
}

/// <summary>
/// 对照原版 Ballistica.java：沿 Bresenham 直线从起点向目标方向延伸至地图边界或命中条件终止，
/// 为法杖光束、投掷物、抓钩锁链与击退判定提供统一射线几何。
/// </summary>
public sealed class Ballistica
{
    private readonly List<GridPoint> _path = [];

    public GridPoint SourcePos { get; }
    public GridPoint TargetPos { get; }
    public GridPoint CollisionPos { get; private set; }
    public int Dist { get; private set; }
    public IReadOnlyList<GridPoint> Path => _path;

    public Ballistica(LevelMap map, GridPoint from, GridPoint to, BallisticaFlags flags)
    {
        SourcePos = from;
        TargetPos = to;
        Cast(map, from, to, flags);
    }

    public IEnumerable<GridPoint> SubPath(int startIndex, int endInclusive)
    {
        if (_path.Count == 0) yield break;
        int lo = Math.Clamp(startIndex, 0, _path.Count - 1);
        int hi = Math.Clamp(endInclusive, lo, _path.Count - 1);
        for (int i = lo; i <= hi; i++)
            yield return _path[i];
    }

    public GridPoint? NextCellAfterCollision =>
        Dist + 1 < _path.Count ? _path[Dist + 1] : null;

    private void Cast(LevelMap map, GridPoint from, GridPoint to, BallisticaFlags flags)
    {
        if (!map.Contains(from))
        {
            _path.Add(from);
            CollisionPos = from;
            Dist = 0;
            return;
        }

        if (from == to)
        {
            _path.Add(from);
            CollisionPos = from;
            Dist = 0;
            return;
        }

        int w = map.Width;
        int x0 = from.X;
        int y0 = from.Y;
        int x1 = to.X;
        int y1 = to.Y;

        int dx = x1 - x0;
        int dy = y1 - y0;
        int stepX = Math.Sign(dx);
        int stepY = Math.Sign(dy);
        dx = Math.Abs(dx);
        dy = Math.Abs(dy);

        bool stepAIsX = dx >= dy;
        int stepA = stepAIsX ? stepX : stepY;
        int stepB = stepAIsX ? stepY : stepX;
        int dA = stepAIsX ? dx : dy;
        int dB = stepAIsX ? dy : dx;

        int cx = x0;
        int cy = y0;
        int err = dA / 2;

        bool stopTarget = (flags & BallisticaFlags.StopTarget) != 0;
        bool stopChars = (flags & BallisticaFlags.StopChars) != 0 || (flags & BallisticaFlags.StopActor) != 0;
        bool stopSolid = (flags & BallisticaFlags.StopSolid) != 0;
        bool ignoreSoft = (flags & BallisticaFlags.IgnoreSoftSolid) != 0;

        bool hitFound = false;
        _path.Add(from);

        int maxSteps = map.Width * map.Height;
        for (int iter = 0; iter < maxSteps; iter++)
        {
            if (stepAIsX)
            {
                cx += stepA;
                err += dB;
                if (err >= dA)
                {
                    err -= dA;
                    cy += stepB;
                }
            }
            else
            {
                cy += stepA;
                err += dB;
                if (err >= dA)
                {
                    err -= dA;
                    cx += stepB;
                }
            }

            if ((uint)cx >= (uint)w || (uint)cy >= (uint)map.Height)
                break;

            var cell = new GridPoint(cx, cy);
            var terrain = map[cell];
            bool isSoftSolid = terrain is TerrainType.ClosedDoor or TerrainType.HighGrass or TerrainType.Barricade;
            var chest = map.ChestAt(cell);
            bool isHardSolid = !map.IsPassable(cell) && terrain != TerrainType.Chasm && !isSoftSolid && chest == null;

            if (stopSolid && (isHardSolid || (!ignoreSoft && terrain == TerrainType.ClosedDoor) || terrain == TerrainType.Barricade))
            {
                if (!hitFound)
                {
                    // Thrown items land in an ordinary doorway, but stop before a wall or locked door.
                    if (flags == BallisticaFlags.Projectile && map.CanOpenDoor(cell))
                        _path.Add(cell);
                    CollisionPos = _path[^1];
                    Dist = _path.Count - 1;
                    hitFound = true;
                }
                break;
            }

            _path.Add(cell);

            if (!hitFound)
            {
                if ((stopChars && (map.BlockingActorAt(cell) != null || chest?.MimicId != null)) || (stopTarget && cell == to))
                {
                    CollisionPos = cell;
                    Dist = _path.Count - 1;
                    hitFound = true;
                }
            }

            if (isHardSolid)
                break;
        }

        if (!hitFound)
        {
            CollisionPos = _path[^1];
            Dist = _path.Count - 1;
        }
    }
}
