using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    private string? FloorLootTable => Map.HasRoomSchedule &&
        Region.Extra.TryGetValue(RegionKeys.OrdinaryLootTableId, out var table) ? table.GetString() : Region.LootTableId;

    /// <summary>从内外任一扇门操作。先检查整组占位，避免部分关门或关住站在门槛上的角色。</summary>
    private int ToggleBlock(GridPoint target, bool open)
    {
        if (target.ChebyshevDistance(Hero.Position) != 1 || Map.BlockAt(target) is not {} block
            || Map[target] != (open ? TerrainType.ClosedDoor : TerrainType.OpenDoor)) return 0;
        if (!open && block.Gates.Any(g => Map.BlockingActorAt(g.Door) != null ||
            Map.GroundItems.Any(item => item.Position == g.Door)))
        {
            PresentationEvents.Publish(new GameMessageEvent("prison.gate_blocked"));
            return 0;
        }
        foreach (var gate in block.Gates)
        {
            Map[gate.Door] = open ? TerrainType.OpenDoor : TerrainType.ClosedDoor;
            if (open)
                foreach (var mob in Mobs.Where(m => gate.Cell.Contains(m.Position) && m.State == MobState.Sleeping))
                    mob.Alerted = true;
        }
        GameplayEvents.Publish(new CellBlockChangedEvent(target, open));
        return 1;
    }

    /// <summary>按权重洗牌轮换，优先从本轮名单安排囚犯，保证他们占用普通怪物名额。</summary>
    private void PopulatePrison(List<GridPoint> sites, int minimum)
    {
        Map.MobLimit = minimum + Random.NextInt(3);
        if (Map.LargeFloor) Map.MobLimit = (int)Math.Ceiling(Map.MobLimit * 1.33);
        RefillRotation();
        int left = Map.MobLimit;
        foreach (var block in Map.CellBlocks)
        {
            var gates = block.Gates.Where(g => g.Cell.Center.ChebyshevDistance(Map.EntrancePos) > 8).ToList();
            Random.Shuffle(gates);
            bool ranged = false;
            int count = Map.Depth == 6 ? 1 : Random.NextInt(1, 3);
            foreach (var gate in gates.Take(count))
            {
                if (left <= 1) break;
                int index = Map.SpawnRotation.FindIndex(id => id switch
                {
                    BaseActorIds.Dm100 or BaseActorIds.Necromancer => Map.Depth >= 8 && !ranged,
                    _ => Map.Depth != 6 || id == BaseActorIds.Skeleton
                });
                if (index < 0) break;
                string id = Map.SpawnRotation[index];
                Map.SpawnRotation.RemoveAt(index);
                ranged |= id is BaseActorIds.Dm100 or BaseActorIds.Necromancer;
                SpawnMob(id, gate.Cell.Center);
                left--;
            }
        }

        var rooms = Map.Rooms.Select(r => sites.Where(r.Contains).ToList()).Where(s => s.Count > 0).ToList();
        while (left > 0 && rooms.Count > 0)
        {
            Random.Shuffle(rooms);
            foreach (var room in rooms)
            {
                int count = Math.Min(room.Count, Random.Chance(0.25) ? 2 : 1);
                for (int i = 0; i < count && left > 0; i++)
                {
                    SpawnMob(NextPatrolMob(), room[^1]);
                    room.RemoveAt(room.Count - 1);
                    left--;
                }
                if (left == 0) break;
            }
            rooms.RemoveAll(r => r.Count == 0);
        }
    }

    private void RefillRotation()
    {
        foreach (var entry in Region.SpawnTable.Where(e => e.MinDepth <= Map.Depth && Map.Depth <= e.MaxDepth))
            Map.SpawnRotation.AddRange(Enumerable.Repeat(entry.MobId, entry.Weight));
        Random.Shuffle(Map.SpawnRotation);
    }

    private string NextPatrolMob()
    {
        if (Map.SpawnRotation.Count == 0) RefillRotation();
        var id = Map.SpawnRotation[^1];
        Map.SpawnRotation.RemoveAt(Map.SpawnRotation.Count - 1);
        return id;
    }

    /// <summary>以调度器时间计时，切层时平移下次检查时刻。只从当前可达的远端普通区补一只巡逻怪。</summary>
    private void CheckPatrol()
    {
        if (!Hero.IsAlive || Map.MobLimit <= 0 || Hero.Time < Map.PatrolTime) return;
        Map.PatrolTime += Map.PatrolInterval;
        if (Mobs.Count(m => m.Faction == Faction.Enemy && m.GivesRewards) >= Map.MobLimit) return;
        var distance = AStarPathfinder.BuildDistanceMap(Map, [Hero.Position],
            p => Map.IsPassable(p) || Map.CanOpenDoor(p));
        var sites = Map.PatrolSites.Where(p => distance[Map.Index(p)] is >= 12 and < int.MaxValue
            && !Hero.FieldOfView.Contains(p) && Map.IsPassable(p) && !Map[p].IsTrap()
            && !Map.HasFacilityAt(p) && Map.BlockingActorAt(p) == null).ToList();
        if (sites.Count == 0) { Map.PatrolTime = Hero.Time + 1; return; }
        var mob = SpawnMob(NextPatrolMob(), sites[Random.NextInt(sites.Count)]);
        mob.State = MobState.Wandering;
    }
}
