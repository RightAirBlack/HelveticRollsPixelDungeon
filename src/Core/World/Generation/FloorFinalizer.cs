using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>三套区域布局共用的主路连通检查、解谜物资采集与楼层收尾管线。</summary>
internal static class FloorFinalizer
{
    /// <summary>从入口沿可行走或可自由开启的门执行 4 邻 BFS，返回不依赖钥匙或暗门的主路可达格集合。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <returns>主路可达的坐标集合。</returns>
    internal static HashSet<GridPoint> ReachableOpen(LevelMap map)
    {
        HashSet<GridPoint> seen = [map.EntrancePos];
        Queue<GridPoint> queue = new(seen);
        while (queue.TryDequeue(out var p))
            foreach (var q in p.Neighbors4())
                if (map.Contains(q) && (map.IsPassable(q) || map.CanOpenDoor(q)) && seen.Add(q)) queue.Enqueue(q);
        return seen;
    }

    /// <summary>从指定候选域采集可安全投放解谜物资的格点，排除机关、设施、保留格及出入口，并洗牌返回。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="candidates">原始候选坐标集合。</param>
    /// <param name="rng">用于打乱候选顺序的随机流。</param>
    /// <param name="reachable">可选的主路可达集，传入时要求落点在其中。</param>
    /// <param name="filter">可选的附加过滤条件。</param>
    /// <returns>已洗牌的安全解谜物资落点列表。</returns>
    internal static List<GridPoint> CollectSupplySites(LevelMap map, IEnumerable<GridPoint> candidates, IRandomSource rng,
        HashSet<GridPoint>? reachable = null, Func<GridPoint, bool>? filter = null)
    {
        var sites = candidates.Distinct().Where(p => map.IsPassable(p) && !map[p].IsTrap() && !map.HasFacilityAt(p)
            && !map.ReservedRoomCells.Contains(p) && p != map.EntrancePos && p != map.ExitPos
            && (reachable == null || reachable.Contains(p)) && (filter == null || filter(p))).ToList();
        rng.Shuffle(sites);
        return sites;
    }

    /// <summary>统一执行楼层感觉绘制、投放点发现、保留格剔除与怪物密度系数计算。</summary>
    /// <param name="map">目标楼层地图。</param>
    /// <param name="region">区域定义。</param>
    /// <param name="rng">布局随机流。</param>
    /// <param name="ordinary">普通房间范围列表。</param>
    /// <param name="banks">水渠保护岸边格集合。</param>
    /// <param name="excludeItem">额外的物品投放排除规则。</param>
    /// <param name="excludeMonster">额外的刷怪点排除规则。</param>
    /// <param name="keepPedestalItems">是否保留基座地形上的物品投放候选。</param>
    /// <param name="scalePopulation">是否按通行面积与区域密度计算人口倍率。</param>
    internal static void FinalizeFloor(LevelMap map, RegionDef region, IRandomSource rng, List<GridRect> ordinary,
        HashSet<GridPoint>? banks = null, Func<GridPoint, bool>? excludeItem = null,
        Func<GridPoint, bool>? excludeMonster = null, bool keepPedestalItems = false, bool scalePopulation = true,
        bool scatterOrdinaryTraps = true)
    {
        FeelingPainter.Paint(map, region, rng, ordinary, banks, scatterOrdinaryTraps);
        LevelFeatures.FindPlacements(map, region);
        map.MonsterSpawnCandidates.RemoveAll(p => map.ReservedRoomCells.Contains(p) || excludeMonster?.Invoke(p) == true);
        map.ItemPlacementCandidates.RemoveAll(p => (map.ReservedRoomCells.Contains(p)
            && (!keepPedestalItems || map[p] != TerrainType.Pedestal)) || excludeItem?.Invoke(p) == true);
        if (!scalePopulation) return;
        double density = Math.Clamp(region.Generation?.DensityScale ?? 0.35, 0, 1);
        map.PopulationMultiplier = 1 + Math.Clamp((Math.Sqrt(map.Terrain.Count(t => t.IsPassable()) / 300.0) - 1)
            * density, 0, 0.5);
    }
}
