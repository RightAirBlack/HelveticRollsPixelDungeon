using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World;

public sealed record GroundItem(string ItemInstanceId, GridPoint Position);

public sealed partial class LevelMap
{
    private readonly TerrainType[] _terrain;
    private readonly HashSet<GridPoint> _traps = [];
    private readonly Dictionary<GridPoint, List<Actor>> _occupants = [];
    public int Width { get; }
    public int Height { get; }
    public string RegionId { get; }
    public int Depth { get; }
    public long Seed { get; }
    public IReadOnlyList<TerrainType> Terrain { get; }
    public bool[] Explored { get; }
    public bool[] Visible { get; }
    public GridPoint EntrancePos { get; private set; }
    public GridPoint ExitPos { get; private set; }
    // 锁约束下楼指令，出口格本身仍可站立。
    public bool IsExitLocked { get; set; }
    public List<GridRect> Rooms { get; } = [];
    public List<GridPoint> MonsterSpawnCandidates { get; } = [];
    public List<GridPoint> ItemPlacementCandidates { get; } = [];
    public List<GroundItem> GroundItems { get; } = [];
    public IReadOnlyCollection<GridPoint> Traps => _traps;

    public LevelMap(int width, int height, string regionId, int depth, long seed,
        IDataRegistry<FacilityDefinition>? facilities = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        (Width, Height, RegionId, Depth, Seed) = (width, height, regionId, depth, seed);
        _definitions = facilities;
        _terrain = new TerrainType[checked(width * height)];
        Terrain = Array.AsReadOnly(_terrain);
        Explored = new bool[_terrain.Length];
        Visible = new bool[_terrain.Length];
    }

    public bool Contains(GridPoint p) => (uint)p.X < Width && (uint)p.Y < Height;
    public int Index(GridPoint p) => Contains(p) ? p.Y * Width + p.X : throw new ArgumentOutOfRangeException(nameof(p));
    public TerrainType this[GridPoint p]
    {
        get => _terrain[Index(p)];
        set => SetTerrain(p, value);
    }

    public void PlaceStairs(GridPoint entrance, GridPoint exit)
    {
        if (entrance == exit || !Contains(entrance) || !Contains(exit))
            throw new ArgumentException("Stairs must occupy two different cells.");
        if (this[EntrancePos] == TerrainType.Entrance) this[EntrancePos] = TerrainType.Floor;
        if (this[ExitPos] == TerrainType.Exit) this[ExitPos] = TerrainType.Floor;
        this[EntrancePos = entrance] = TerrainType.Entrance;
        this[ExitPos = exit] = TerrainType.Exit;
    }

    /// <summary>读档重建地图时直接写入原始地面与探索标志，不触发设施自动派生。</summary>
    internal void RestoreTerrainAndExplored(IReadOnlyList<TerrainType> terrain, IReadOnlyList<bool> explored,
        GridPoint entrance, GridPoint exit, bool isExitLocked)
    {
        if (terrain.Count != _terrain.Length || explored.Count != Explored.Length)
            throw new InvalidDataException("Saved map dimensions do not match the terrain array length.");
        _traps.Clear();
        for (int i = 0; i < _terrain.Length; i++)
        {
            _terrain[i] = terrain[i];
            Explored[i] = explored[i];
            Visible[i] = false;
            if (terrain[i].IsTrap()) _traps.Add(new(i % Width, i / Width));
        }
        EntrancePos = entrance;
        ExitPos = exit;
        IsExitLocked = isExitLocked;
    }

    public Actor? BlockingActorAt(GridPoint p) => _occupants.TryGetValue(p, out var actors)
        ? actors.Find(a => a.BlocksMovement) : null;
    public IReadOnlyList<Actor> ActorsAt(GridPoint p) => _occupants.TryGetValue(p, out var actors)
        ? actors.AsReadOnly() : Array.Empty<Actor>();

    public bool TryPlaceActor(Actor actor, GridPoint p)
    {
        if (actor.Map != null || !CanOccupy(actor, p)) return false;
        if (!_occupants.TryGetValue(p, out var actors)) _occupants[p] = actors = [];
        actors.Add(actor);
        actor.Map = this;
        actor.Position = p;
        return true;
    }

    public bool TryMoveActor(Actor actor, GridPoint p)
    {
        if (actor.Map != this || !Contains(p)) return false;
        if (p == actor.Position) return true;
        if (!CanOccupy(actor, p)) return false;
        RemoveActor(actor);
        return TryPlaceActor(actor, p);
    }

    private bool CanOccupy(Actor actor, GridPoint p) => Contains(p)
        && (!actor.BlocksMovement || IsPassable(p) && BlockingActorAt(p) == null);

    public bool RemoveActor(Actor actor)
    {
        if (actor.Map != this) return false;
        var actors = _occupants[actor.Position];
        actors.Remove(actor);
        if (actors.Count == 0) _occupants.Remove(actor.Position);
        actor.Map = null;
        return true;
    }
}
