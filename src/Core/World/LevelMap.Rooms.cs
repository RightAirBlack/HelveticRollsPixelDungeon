using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World;

public enum RoomLockKind { Iron, Crystal, Inside }
public enum RoomTrap { Gripping, Teleport, Flock }
internal record RoomDrop(GridPoint Position, string? Item, string? ChestState = null, string? PrizeCategory = null);
public sealed record RoomLock(GridPoint Door, GridRect Interior, RoomLockKind Kind);

public sealed partial class LevelMap
{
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
    internal bool HasRoomSchedule { get; set; }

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
