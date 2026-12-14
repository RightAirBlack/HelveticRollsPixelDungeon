using HelveticRolls.Core.Common;

namespace HelveticRolls.Core.World.Generation;

public static class MapConnectivityValidator
{
    public static bool IsConnected(LevelMap map)
    {
        if (map[map.EntrancePos] != TerrainType.Entrance || map[map.ExitPos] != TerrainType.Exit) return false;
        // 按四方向验证更严格；关门可通过开门进入。锁梯只限制换层，不影响站立。
        HashSet<GridPoint> reached = [map.EntrancePos];
        Queue<GridPoint> frontier = new();
        frontier.Enqueue(map.EntrancePos);
        while (frontier.TryDequeue(out var current))
            foreach (var p in current.Neighbors4())
                if (map.Contains(p) && Traversable(p) && reached.Add(p)) frontier.Enqueue(p);
        return reached.Count == new GridRect(0, 0, map.Width, map.Height).Points().Count(Traversable);

        // 此处只检查几何连通性。带谜题的楼层另行验证不消耗道具的楼梯路线。
        bool Traversable(GridPoint p) => map.IsPassable(p) || map.CanOpenDoor(p) || map[p] == TerrainType.SecretDoor
            || map.LockAt(p) != null || map.BlockAt(p) != null || map.HasRoomSchedule && map[p] == TerrainType.Barricade
            || map.BridgedPits.Contains(p);
    }
}
