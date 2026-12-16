using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World;

public enum LevelFeeling { None, Chasm, Water, Grass, Dark, Large, Traps, Secrets }
public enum RoomLockKind { Iron, Crystal, Inside }
public enum RoomTrap { Gripping, Teleport, Flock, Chilling, Shocking, Toxic, Burning, PoisonDart,
    Alarm, Ooze, Confusion, Summoning, Gateway, Geyser, Explosive, Vent, WornDart }
internal record RoomDrop(GridPoint Position, string? Item, string? ChestState = null, string? PrizeCategory = null,
    int Quantity = 1, bool Quality = false);
public sealed record CellGate(GridPoint Door, GridRect Cell);
public sealed record CellBlock(List<CellGate> Gates);
public sealed record RoomLock(GridPoint Door, GridRect Interior, RoomLockKind Kind);

public sealed partial class LevelMap
{
    public List<CellBlock> CellBlocks { get; } = [];
    public CellBlock? BlockAt(GridPoint p) => CellBlocks.Find(b => b.Gates.Any(g => g.Door == p));
    internal Dictionary<GridPoint, GridPoint> Gateways { get; } = [];
    internal HashSet<GridPoint> BridgedPits { get; } = [];
    internal List<GridPoint> GasCells { get; } = [];
    internal List<GridPoint> PatrolSites { get; } = [];
    internal List<string> SpawnRotation { get; } = [];
    internal int MobLimit { get; set; }
    internal double PatrolTime { get; set; }
    internal Dictionary<GridPoint, RoomTrap> RoomTraps { get; } = [];
    public RoomTrap? TrapAt(GridPoint pos) => RoomTraps.TryGetValue(pos, out var kind) ? kind : null;
    internal bool HasKeys => IronKeys + GoldenKeys + CrystalKeys + SkeletonKeys > 0;
    public int GoldenKeys { get; internal set; }
    public int SkeletonKeys { get; internal set; }
    public int IronKeys { get; internal set; }
    public int CrystalKeys { get; internal set; }
    public GridRect? FallTarget { get; internal set; }
    public GridRect? Well { get; internal set; }
    internal List<RoomLock> RoomLocks { get; } = [];
    internal List<RoomDrop> RoomDrops { get; } = [];
    internal List<(GridPoint Position, string MobId)> RoomMobs { get; } = [];
    internal bool HasRoomSchedule { get; set; }
    public LevelFeeling Feeling { get; internal init; }
    internal bool LargeFloor => Feeling == LevelFeeling.Large;
    internal double PatrolInterval => Feeling == LevelFeeling.Dark ? 100.0 / 3 : 50;

    /// <summary>箱子会挡路，周围需有完整绕行空间。已排定但尚未实例化的箱子同样按占位处理。</summary>
    internal bool CanPlaceChest(GridPoint pos) => IsPassable(pos) && !HasFacilityAt(pos) && !this[pos].IsTrap()
        && pos.Neighbors8().All(p => Contains(p) && IsPassable(p) && !this[p].IsTrap()
            && !RoomDrops.Any(d => d.ChestState != null && d.Position == p));

    /// <summary>所有取得途径都只计入当前楼层，钥匙永远不挤占背包。</summary>
    internal bool CollectKey(string id, int count)
    {
        switch (id)
        {
            case BaseItemIds.IronKey: IronKeys += count; break;
            case BaseItemIds.GoldenKey: GoldenKeys += count; break;
            case BaseItemIds.CrystalKey: CrystalKeys += count; break;
            case BaseItemIds.SkeletonKey: SkeletonKeys += count; break;
            default: return false;
        }
        return true;
    }

    public RoomLock? LockAt(GridPoint p) => RoomLocks.Find(l => l.Door == p);
    internal bool Sealed(GridPoint p) => RoomLocks.Any(l => l.Interior.Contains(p));

    internal void LockRoom(RoomLock entry)
    {
        RoomLocks.Add(entry);
        this[entry.Door] = TerrainType.ClosedDoor;
        SetFacilityState(entry.Door, entry.Kind == RoomLockKind.Crystal ? FacilityStates.Crystal : FacilityStates.Locked);
    }
}
