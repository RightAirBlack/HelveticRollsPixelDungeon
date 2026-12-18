using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Actors;

/// <summary>
/// 严格对照原版 Blob.kt：气体、火焰与寒霜等环境效果的 Actor 基类（ActPriority = BlobPriority = -10），
/// 使用 cur/off 双缓冲与包围盒 Area 进行 4 邻域扩散与衰减，并在每回合演进中触发真实地形、物品与角色交互。
/// </summary>
public class Blob : Actor
{
    private readonly GameSession? _session;

    public string BlobTypeId { get; }
    public int Volume { get; protected set; }
    public int[]? Cur { get; protected set; }
    protected int[]? Off { get; set; }
    public GridRect Area { get; protected set; }
    public bool AlwaysVisible { get; set; }
    public LevelMap? Level { get; internal set; }

    public Blob(string id, string blobTypeId, GameSession? session = null)
        : base(id, BlobPriority, blocksMovement: false)
    {
        BlobTypeId = blobTypeId;
        _session = session;
    }

    public override ActorActResult Act(TurnContext context)
    {
        Spend(Tick);

        if (Level == null)
            return ActorActResult.Acted;

        // 净化只清散气体，完好的风口下一轮仍会继续补充。
        if (BlobTypeId == BaseBlobIds.ToxicGas)
            foreach (var trap in Level.AllTraps)
                if (trap.TrapId == BaseTrapIds.Vent && (Cur?[Level.Index(trap.Position)] ?? 0) <= 108) Seed(Level, trap.Position, 12);
        if (Volume > 0 && Cur != null && Off != null)
        {
            if (Area.Width <= 0 || Area.Height <= 0)
                SetupArea();

            Volume = 0;
            Evolve();
            (Cur, Off) = (Off, Cur);
        }
        else if (Area.Width > 0 && Area.Height > 0)
        {
            Area = default;
            if (Cur != null && Off != null)
                Array.Copy(Cur, Off, Cur.Length);
        }

        return ActorActResult.Acted;
    }

    public void SetupArea()
    {
        if (Level == null || Cur == null) return;
        GridRect rect = default;
        bool any = false;
        for (int cell = 0; cell < Cur.Length; cell++)
        {
            if (Cur[cell] == 0) continue;
            var p = new GridPoint(cell % Level.Width, cell / Level.Width);
            rect = any ? UnionPoint(rect, p) : new GridRect(p.X, p.Y, 1, 1);
            any = true;
        }
        Area = any ? rect : default;
    }

    public virtual void Seed(LevelMap level, GridPoint pos, int amount)
    {
        if (!level.Contains(pos) || amount <= 0) return;
        Level = level;
        int length = level.Width * level.Height;
        Cur ??= new int[length];
        Off ??= new int[length];

        int cell = level.Index(pos);
        Cur[cell] += amount;
        Volume += amount;
        Area = Area.Width <= 0 || Area.Height <= 0
            ? new GridRect(pos.X, pos.Y, 1, 1)
            : UnionPoint(Area, pos);
    }

    public void Seed(LevelMap level, int cell, int amount)
    {
        Seed(level, new GridPoint(cell % level.Width, cell / level.Width), amount);
    }

    public virtual void Clear(GridPoint pos)
    {
        if (Level == null || Cur == null || Volume == 0 || !Level.Contains(pos)) return;
        int cell = Level.Index(pos);
        Volume = Math.Max(0, Volume - Cur[cell]);
        Cur[cell] = 0;
    }

    public virtual void FullyClear()
    {
        Volume = 0;
        Area = default;
        if (Level != null)
        {
            int length = Level.Width * Level.Height;
            Cur = new int[length];
            Off = new int[length];
        }
    }

    public int VolumeAt(GridPoint pos)
    {
        if (Level == null || Cur == null || Volume == 0 || !Level.Contains(pos)) return 0;
        return Cur[Level.Index(pos)];
    }

    protected virtual void Evolve()
    {
        if (Level == null || Cur == null || Off == null) return;

        if (BlobTypeId == BaseBlobIds.Fire)
        {
            EvolveFire();
            return;
        }

        if (BlobTypeId == BaseBlobIds.Freezing)
        {
            EvolveFreezing();
            return;
        }

        if (BlobTypeId == BaseBlobIds.Electricity)
        {
            EvolveElectricity();
            return;
        }
        EvolveGas();
    }

    /// <summary>沿连通水格传导电流并同步更新包围盒；仅奇数回合扣血，且未麻痹时才施加麻痹以防连续硬控。</summary>
    private void EvolveElectricity()
    {
        if (Level == null || Cur == null || Off == null) return;
        int length = Level.Width * Level.Height;
        int[] spread = new int[length];
        Queue<GridPoint> queue = new();
        foreach (var p in Area.Points())
        {
            int cell = Level.Index(p);
            if (Cur[cell] <= 0) continue;
            spread[cell] = Cur[cell];
            queue.Enqueue(p);
        }
        while (queue.TryDequeue(out var p))
        {
            if (!Level[p].IsWater()) continue;
            int power = spread[Level.Index(p)];
            foreach (var n in p.Neighbors4())
            {
                if (!Level.Contains(n) || !Level[n].IsWater()) continue;
                int nCell = Level.Index(n);
                if (spread[nCell] >= power) continue;
                spread[nCell] = power;
                queue.Enqueue(n);
            }
        }
        int newLeft = int.MaxValue, newTop = int.MaxValue, newRight = int.MinValue, newBottom = int.MinValue;
        for (int y = 0; y < Level.Height; y++)
        {
            for (int x = 0; x < Level.Width; x++)
            {
                int cell = y * Level.Width + x;
                if (spread[cell] <= 0)
                {
                    Off[cell] = 0;
                    continue;
                }
                int next = spread[cell] - 1;
                Off[cell] = next;
                Volume += next;
                if (next > 0)
                {
                    if (x < newLeft) newLeft = x;
                    if (x > newRight) newRight = x;
                    if (y < newTop) newTop = y;
                    if (y > newBottom) newBottom = y;
                }
                if (Level.BlockingActorAt(new GridPoint(x, y)) is Character { IsAlive: true } target)
                {
                    if (spread[cell] % 2 == 1) target.Damage(1 + Level.Depth / 5, AttackKinds.Lightning);
                    if (target.IsAlive && !target.Buffs.Any(b => b.Def.Id == BaseBuffIds.Paralysis))
                        target.ApplyBuff(BaseBuffIds.Paralysis, 2);
                }
            }
        }
        Area = Volume > 0 ? new GridRect(newLeft, newTop, newRight - newLeft + 1, newBottom - newTop + 1) : default;
    }

    private void EvolveFire()
    {
        if (Level == null || Cur == null || Off == null) return;
        int width = Level.Width;
        int top = Math.Max(1, Area.Y - 1);
        int bottom = Math.Min(Level.Height - 2, Area.Y + Area.Height);
        int left = Math.Max(1, Area.X - 1);
        int right = Math.Min(Level.Width - 2, Area.X + Area.Width);

        int newTop = int.MaxValue, newLeft = int.MaxValue, newRight = int.MinValue, newBottom = int.MinValue;
        var freezingBlob = _session != null && _session.Blobs.TryGetValue(BaseBlobIds.Freezing, out var fb) ? fb : null;

        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                var p = new GridPoint(x, y);
                int cell = Level.Index(p);

                if (Level[p].IsWater() || (freezingBlob != null && freezingBlob.VolumeAt(p) > 0))
                {
                    Off[cell] = 0;
                    continue;
                }

                int fire = 0;
                if (Cur[cell] > 0)
                {
                    fire = Cur[cell] - 1;
                }
                else if (Level[p].IsFlammable())
                {
                    bool adjFire = (x > 0 && Cur[cell - 1] > 0)
                        || (x < width - 1 && Cur[cell + 1] > 0)
                        || (y > 0 && Cur[cell - width] > 0)
                        || (y < Level.Height - 1 && Cur[cell + width] > 0);
                    if (adjFire)
                        fire = 4;
                }

                Off[cell] = fire;
                if (fire > 0)
                {
                    if (y < newTop) newTop = y;
                    if (y + 1 > newBottom) newBottom = y + 1;
                    if (x < newLeft) newLeft = x;
                    if (x + 1 > newRight) newRight = x + 1;
                    Volume += fire;

                    if (fire == 1 && Level[p].IsFlammable())
                    {
                        BurnTerrainCell(p);
                    }

                    _session?.OnFireCellEvolved(p);
                }
            }
        }

        Area = newRight > newLeft && newBottom > newTop
            ? new GridRect(newLeft, newTop, newRight - newLeft, newBottom - newTop)
            : default;
    }

    private void BurnTerrainCell(GridPoint p)
    {
        if (Level == null) return;
        if (Level.LockAt(p) != null || Level.BlockAt(p) != null) return;
        if (Level.TryGetFacilityAt(p, out var fac) && fac.Def.Tags.Contains(DefTags.Door))
        {
            if (fac.Def.States.ContainsKey(FacilityStates.Open))
                Level.SetFacilityState(p, FacilityStates.Open);
            Level[p] = TerrainType.Floor;
        }
        else if (Level[p].IsFlammable())
        {
            Level[p] = TerrainType.Floor;
        }
    }

    private void EvolveFreezing()
    {
        if (Level == null || Cur == null || Off == null) return;
        int top = Math.Max(1, Area.Y);
        int bottom = Math.Min(Level.Height - 2, Area.Y + Area.Height - 1);
        int left = Math.Max(1, Area.X);
        int right = Math.Min(Level.Width - 2, Area.X + Area.Width - 1);

        int newTop = int.MaxValue, newLeft = int.MaxValue, newRight = int.MinValue, newBottom = int.MinValue;
        var fireBlob = _session != null && _session.Blobs.TryGetValue(BaseBlobIds.Fire, out var fb) ? fb : null;

        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                var p = new GridPoint(x, y);
                int cell = Level.Index(p);
                if (Cur[cell] <= 0)
                {
                    Off[cell] = 0;
                    continue;
                }

                if (fireBlob != null && fireBlob.VolumeAt(p) > 0)
                {
                    fireBlob.Clear(p);
                    Off[cell] = 0;
                    continue;
                }

                int next = Cur[cell] - 1;
                Off[cell] = next;
                if (next > 0)
                {
                    if (y < newTop) newTop = y;
                    if (y + 1 > newBottom) newBottom = y + 1;
                    if (x < newLeft) newLeft = x;
                    if (x + 1 > newRight) newRight = x + 1;
                    Volume += next;
                    _session?.OnFreezingCellEvolved(p);
                }
            }
        }

        Area = newRight > newLeft && newBottom > newTop
            ? new GridRect(newLeft, newTop, newRight - newLeft, newBottom - newTop)
            : default;
    }

    private void EvolveGas()
    {
        if (Level == null || Cur == null || Off == null) return;
        int width = Level.Width;
        int top = Math.Max(1, Area.Y - 1);
        int bottom = Math.Min(Level.Height - 2, Area.Y + Area.Height);
        int left = Math.Max(1, Area.X - 1);
        int right = Math.Min(Level.Width - 2, Area.X + Area.Width);

        int newTop = int.MaxValue, newLeft = int.MaxValue, newRight = int.MinValue, newBottom = int.MinValue;

        for (int y = top; y <= bottom; y++)
        {
            for (int x = left; x <= right; x++)
            {
                var p = new GridPoint(x, y);
                int cell = Level.Index(p);
                if (!IsBlockingGas(Level, p))
                {
                    int count = 1;
                    int sum = Cur[cell];

                    if (x > left && !IsBlockingGas(Level, new(x - 1, y))) { sum += Cur[cell - 1]; count++; }
                    if (x < right && !IsBlockingGas(Level, new(x + 1, y))) { sum += Cur[cell + 1]; count++; }
                    if (y > top && !IsBlockingGas(Level, new(x, y - 1))) { sum += Cur[cell - width]; count++; }
                    if (y < bottom && !IsBlockingGas(Level, new(x, y + 1))) { sum += Cur[cell + width]; count++; }

                    int value = sum >= count ? (sum / count) - 1 : 0;
                    Off[cell] = value;

                    if (value > 0)
                    {
                        if (y < newTop) newTop = y;
                        if (y + 1 > newBottom) newBottom = y + 1;
                        if (x < newLeft) newLeft = x;
                        if (x + 1 > newRight) newRight = x + 1;
                        _session?.OnGasCellEvolved(BlobTypeId, p, value);
                    }

                    Volume += value;
                }
                else
                {
                    Off[cell] = 0;
                }
            }
        }

        Area = newRight > newLeft && newBottom > newTop
            ? new GridRect(newLeft, newTop, newRight - newLeft, newBottom - newTop)
            : default;
    }

    private static bool IsBlockingGas(LevelMap level, GridPoint pos) =>
        !level.IsPassable(pos) && level[pos] != TerrainType.Chasm;

    private static GridRect UnionPoint(GridRect rect, GridPoint p)
    {
        int x1 = Math.Min(rect.X, p.X);
        int y1 = Math.Min(rect.Y, p.Y);
        int x2 = (int)Math.Max(rect.RightExclusive, (long)p.X + 1);
        int y2 = (int)Math.Max(rect.BottomExclusive, (long)p.Y + 1);
        return new GridRect(x1, y1, x2 - x1, y2 - y1);
    }
}
