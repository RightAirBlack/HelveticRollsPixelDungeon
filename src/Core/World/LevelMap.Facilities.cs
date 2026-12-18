using System.Diagnostics.CodeAnalysis;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World.Fov;

namespace HelveticRolls.Core.World;

public sealed partial class LevelMap
{
    private sealed record Placement(FacilityInstance Facility, TerrainType Ground);
    private readonly IDefRegistry<FacilityDef>? _defs;
    private readonly IDefRegistry<TrapDef>? _trapDefs;
    internal IDefRegistry<TrapDef>? TrapDefs => _trapDefs;
    private readonly Dictionary<GridPoint, Placement> _facilities = [];
    private readonly Dictionary<string, HashSet<FacilityInstance>> _byDef = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<FacilityInstance>> _byTag = new(StringComparer.Ordinal);

    public bool TryGetFacilityAt(GridPoint pos, [NotNullWhen(true)] out FacilityInstance? facility)
    {
        facility = _facilities.GetValueOrDefault(pos)?.Facility;
        return facility != null;
    }

    public bool HasFacilityAt(GridPoint pos) => _facilities.ContainsKey(pos);
    public IEnumerable<FacilityInstance> Facilities => _facilities.Values.Select(p => p.Facility);
    public FacilityInstance? ChestAt(GridPoint pos) =>
        TryGetFacilityAt(pos, out var f) && f.IsChest ? f : null;

    public IReadOnlyList<FacilityInstance> GetFacilitiesByDef(string defId) =>
        _byDef.TryGetValue(defId, out var matches) ? matches.ToArray() : [];

    public IReadOnlyList<FacilityInstance> GetFacilitiesByTag(string tag) =>
        _byTag.TryGetValue(tag, out var matches) ? matches.ToArray() : [];

    public IReadOnlyList<FacilityInstance> GetFacilitiesInRect(GridRect rect)
    {
        int left = Math.Clamp(rect.X, 0, Width), top = Math.Clamp(rect.Y, 0, Height);
        int right = (int)Math.Clamp(rect.RightExclusive, left, Width);
        int bottom = (int)Math.Clamp(rect.BottomExclusive, top, Height);
        if (left == right || top == bottom) return [];
        if ((long)(right - left) * (bottom - top) > _facilities.Count)
            return _facilities.Values.Where(p => rect.Contains(p.Facility.Position)).Select(p => p.Facility).ToArray();

        List<FacilityInstance> found = [];
        for (int y = top; y < bottom; y++)
            for (int x = left; x < right; x++)
                if (TryGetFacilityAt(new(x, y), out var facility)) found.Add(facility);
        return found;
    }

    /// <summary>按直线距离查找，仅遍历已登记的设施；等距时选靠上、再靠左的一项。</summary>
    public FacilityInstance? FindNearestFacility(GridPoint origin, Func<FacilityInstance, bool>? predicate = null) =>
        _facilities.Values.Select(p => p.Facility).Where(f => predicate == null || predicate(f))
            .MinBy(f => (origin.EuclideanDistanceSquared(f.Position), f.Position.Y, f.Position.X));

    public bool AddFacility(FacilityInstance facility)
    {
        ArgumentNullException.ThrowIfNull(facility);
        GridPoint pos = facility.Position;
        if (!Contains(pos) || facility.Map != null || HasFacilityAt(pos)) return false;
        bool wasOpaque = BlocksVision(pos);
        Attach(facility, this[pos]);
        RefreshVisibility(pos, wasOpaque);
        return true;
    }

    /// <summary>读档恢复专用：保留原本的底层地面地形并重建设施索引，不重算迷雾。</summary>
    internal void RestoreFacility(FacilityInstance facility, TerrainType underlyingGround)
    {
        ArgumentNullException.ThrowIfNull(facility);
        Attach(facility, underlyingGround);
    }

    public bool RemoveFacility(GridPoint pos)
    {
        if (!_facilities.TryGetValue(pos, out var placement)) return false;
        bool wasOpaque = BlocksVision(pos);
        Detach(placement);
        RefreshVisibility(pos, wasOpaque);
        return true;
    }

    /// <summary>切换设施状态并同步地形投影；横向门保留朝向，遮挡变化时刷新视野。</summary>
    /// <param name="pos">设施所在的地图坐标。</param>
    /// <param name="state">目标状态名。</param>
    /// <returns>该坐标存在设施并已应用目标状态时返回 true。</returns>
    public bool SetFacilityState(GridPoint pos, string state)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(state);
        if (!_facilities.TryGetValue(pos, out var placement)) return false;
        bool wasOpaque = BlocksVision(pos);
        if (placement.Facility.Def.Id == BaseFacilityIds.Door && (state is FacilityStates.Open or FacilityStates.Closed)
            && placement.Facility.State.StartsWith(FacilityStates.SidewaysPrefix, StringComparison.Ordinal))
            state = FacilityStates.SidewaysPrefix + state;
        placement.Facility.TransitionState(state);
        _terrain[Index(pos)] = TerrainWithFacility(placement);
        RefreshVisibility(pos, wasOpaque);
        return true;
    }

    // 坐标、定义和标签始终在同一处登记/注销。重复标签只登记一次，最后一个实例移除时回收空桶。
    // 状态不改变定义、标签或坐标，因此切换状态只需更新地形投影与视野。
    private void Attach(FacilityInstance facility, TerrainType ground)
    {
        var placement = new Placement(facility, ground);
        _facilities.Add(facility.Position, placement);
        facility.Map = this;
        IndexIn(_byDef, facility.Def.Id);
        foreach (string tag in facility.Def.Tags) IndexIn(_byTag, tag);
        _terrain[Index(facility.Position)] = TerrainWithFacility(placement);

        void IndexIn(Dictionary<string, HashSet<FacilityInstance>> index, string key)
        {
            if (!index.TryGetValue(key, out var entries)) index.Add(key, entries = []);
            entries.Add(facility);
        }
    }

    private void Detach(Placement placement)
    {
        var facility = placement.Facility;
        facility.Components.UnbindScope();
        _facilities.Remove(facility.Position);
        facility.Map = null;
        RemoveFrom(_byDef, facility.Def.Id);
        foreach (string tag in facility.Def.Tags.Distinct()) RemoveFrom(_byTag, tag);
        _terrain[Index(facility.Position)] = placement.Ground;

        void RemoveFrom(Dictionary<string, HashSet<FacilityInstance>> index, string key)
        {
            var entries = index[key];
            entries.Remove(facility);
            if (entries.Count == 0) index.Remove(key);
        }
    }

    /// <summary>暗门在搜索前呈现为墙，存档保留其真实地形。</summary>
    public TerrainType GroundAt(GridPoint pos) =>
        this[pos] == TerrainType.SecretDoor ? TerrainType.Wall : SavedGroundAt(pos);

    /// <summary>在指定位置放置陷阱实例并同步地形与危险索引；若原格有设施则先拆离。</summary>
    /// <param name="pos">目标坐标。</param>
    /// <param name="trapId">陷阱定义 ID。</param>
    /// <param name="visible">是否对玩家显形。</param>
    /// <param name="active">是否处于可触发的激活状态（如毒气排口为 false）。</param>
    /// <param name="gatewayTarget">可选的传送门固定目标点。</param>
    public void PlaceTrap(GridPoint pos, string trapId, bool visible, bool active = true, GridPoint? gatewayTarget = null)
    {
        if (!Contains(pos) || BlockAt(pos) != null) return;
        bool wasOpaque = BlocksVision(pos);
        if (_facilities.TryGetValue(pos, out var prior)) Detach(prior);
        int index = Index(pos);
        _traps.Remove(pos);
        if (active)
        {
            _terrain[index] = visible ? TerrainType.TrapVisible : TerrainType.TrapHidden;
            _traps.Add(pos);
        }
        else
        {
            _terrain[index] = TerrainType.Floor;
        }
        _trapInstances[pos] = new TrapInstance(pos, trapId, visible, active, gatewayTarget);
        RefreshVisibility(pos, wasOpaque);
    }

    /// <summary>使陷阱失效并改回普通地板，但保留陷阱实例用于渲染灰色已失效图案。</summary>
    /// <param name="pos">陷阱所在坐标。</param>
    /// <returns>成功使激活陷阱失效时返回 true。</returns>
    public bool DisarmTrap(GridPoint pos)
    {
        if (!Contains(pos) || !_trapInstances.TryGetValue(pos, out var trap)) return false;
        trap.IsActive = false;
        trap.IsVisible = true;
        _traps.Remove(pos);
        if (_terrain[Index(pos)].IsTrap()) _terrain[Index(pos)] = TerrainType.Floor;
        return true;
    }

    /// <summary>彻底清除坐标上的陷阱实例与危险标记。</summary>
    public bool RemoveTrap(GridPoint pos)
    {
        if (!_trapInstances.Remove(pos)) return false;
        _traps.Remove(pos);
        if (Contains(pos) && _terrain[Index(pos)].IsTrap()) _terrain[Index(pos)] = TerrainType.Floor;
        return true;
    }

    /// <summary>读档重建地图陷阱实例（保持已还原的底层地形）。</summary>
    internal void RestoreTrap(TrapInstance trap)
    {
        _trapInstances[trap.Position] = trap;
        if (trap.IsActive && Contains(trap.Position))
        {
            _terrain[Index(trap.Position)] = trap.IsVisible ? TerrainType.TrapVisible : TerrainType.TrapHidden;
            _traps.Add(trap.Position);
        }
    }

    /// <summary>搜索和探测法术共用暗门、隐藏设施与陷阱的显形规则，重复探测不再提示。</summary>
    internal bool RevealSecret(GridPoint pos)
    {
        if (this[pos] == TerrainType.SecretDoor) this[pos] = TerrainType.ClosedDoor;
        else if (this[pos] == TerrainType.TrapHidden)
        {
            this[pos] = TerrainType.TrapVisible;
            if (_trapInstances.TryGetValue(pos, out var trap)) trap.IsVisible = true;
        }
        else if (TryGetFacilityAt(pos, out var door) && door.State == FacilityStates.Hidden &&
            door.IsDoor && door.Def.States.ContainsKey(FacilityStates.Closed))
            return SetFacilityState(pos, FacilityStates.Closed);
        else return false;
        return true;
    }

    internal TerrainType SavedGroundAt(GridPoint pos) =>
        _facilities.TryGetValue(pos, out var p) ? p.Ground : this[pos];
    public bool IsPassable(GridPoint pos) => _facilities.TryGetValue(pos, out var p)
        ? p.Ground.IsPassable() && !p.Facility.IsBlockingMovement : this[pos].IsPassable();
    public bool BlocksVision(GridPoint pos) => _facilities.TryGetValue(pos, out var p)
        ? p.Ground.BlocksVision() || p.Facility.IsBlockingVision : this[pos].BlocksVision();
    internal bool CanOpenDoor(GridPoint pos) => this[pos] == TerrainType.ClosedDoor && LockAt(pos) == null && BlockAt(pos) == null &&
        (!_facilities.TryGetValue(pos, out var p) || (p.Facility.State is FacilityStates.Closed or FacilityStates.SidewaysClosed) &&
            p.Facility.Def.IsInteractable && p.Ground.IsPassable());

    private static TerrainType TerrainWithFacility(Placement p) => p.Facility.Def.Id switch
    {
        BaseFacilityIds.Door => p.Facility.State is FacilityStates.Open or FacilityStates.SidewaysOpen ? TerrainType.OpenDoor : TerrainType.ClosedDoor,
        BaseFacilityIds.HighGrass => p.Facility.State is FacilityStates.Trampled or FacilityStates.TrampledAlt ? TerrainType.Grass : TerrainType.HighGrass,
        BaseFacilityIds.Statue => TerrainType.Statue,
        BaseFacilityIds.Barricade => TerrainType.Barricade,
        _ => p.Ground
    };

    /// <summary>地图写入和笔刷预览共用地形对应的设施定义与初始状态。</summary>
    /// <param name="tile">待放置的地形。</param>
    /// <returns>裸地面没有设施编号，空状态表示使用设施默认值。</returns>
    public static (string? Id, string? State) TerrainFacility(TerrainType tile) =>
        tile switch
        {
            TerrainType.ClosedDoor => (BaseFacilityIds.Door, FacilityStates.Closed),
            TerrainType.OpenDoor => (BaseFacilityIds.Door, FacilityStates.Open),
            TerrainType.HighGrass => (BaseFacilityIds.HighGrass, FacilityStates.Intact),
            // 旧地形的雕像是可躲避 Goo 攻击的遮挡柱；直接摆放的雕像使用数据包的默认状态。
            TerrainType.Statue => (BaseFacilityIds.Statue, FacilityStates.Pillar),
            TerrainType.Barricade => (BaseFacilityIds.Barricade, null),
            _ => (null, null)
        };

    private void SetTerrain(GridPoint pos, TerrainType tile)
    {
        int index = Index(pos);
        if (tile is not (TerrainType.OpenDoor or TerrainType.ClosedDoor) && BlockAt(pos) != null) return;
        if (tile == TerrainType.TrapVisible && this[pos] == TerrainType.TrapHidden && _trapInstances.TryGetValue(pos, out var existingTrap))
            existingTrap.IsVisible = true;
        else
            _trapInstances.Remove(pos);
        // 旧生成器按格写地形。将设施格建立在地板/草地上，保留既有地形读法和实例身份。
        var (id, state) = TerrainFacility(tile);
        bool wasOpaque = BlocksVision(pos);
        if (_facilities.TryGetValue(pos, out var prior))
        {
            // 地面法术不能抹掉未开启的箱子及其内容。
            if (prior.Facility.IsChest && tile is TerrainType.Water or TerrainType.Grass or TerrainType.HighGrass) return;
            if (prior.Facility.Def.Id == id ||
                tile == TerrainType.Grass && prior.Facility.Def.Id == BaseFacilityIds.HighGrass)
            {
                SetFacilityState(pos, tile == TerrainType.Grass ? FacilityStates.Trampled : state ?? prior.Facility.Def.DefaultState);
                return;
            }
            Detach(prior);
        }
        _traps.Remove(pos);
        if (tile.IsTrap()) _traps.Add(pos);
        _terrain[index] = tile;
        if (id != null && _defs != null && _defs.TryGet(id, out var def))
            Attach(new($"{Depth}:{pos.X},{pos.Y}", def, pos, state),
                tile == TerrainType.HighGrass ? TerrainType.Grass : TerrainType.Floor);
        RefreshVisibility(pos, wasOpaque);
    }

    internal (GridPoint Origin, int Radius)? LastView { get; set; }
    internal long VisionRevision { get; private set; }
    internal IReadOnlySet<GridPoint> CurrentView { get; set; } = new HashSet<GridPoint>();

    private void RefreshVisibility(GridPoint pos, bool wasOpaque)
    {
        // 门开启或草被踩平后，通行直接读取新状态。遮挡变化只重算已观察过的当前视野，
        // 保留 Explored 历史；生成阶段尚无观察者，不提前揭开迷雾。
        if (wasOpaque == BlocksVision(pos)) return;
        VisionRevision++;
        if (LastView is {} view)
            ShadowcastFov.Compute(this, view.Origin, view.Radius);
    }
}
