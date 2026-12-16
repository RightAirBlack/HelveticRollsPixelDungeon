using System.Text.Json;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Scripting;

namespace HelveticRolls.Core.World.Generation;

/// <summary>生成调用独占脚本上下文。独立调用生成器时从同一份内嵌基础房表读取，游戏会话使用合并后的注册表。</summary>
internal sealed class RoomCatalog(GameDatabase? database = null, ModScriptHost? scripts = null)
{
    private static readonly Lazy<IDefRegistry<RoomDef>> BuiltIns = new(() =>
    {
        using var stream = typeof(RoomCatalog).Assembly.GetManifestResourceStream("DefaultRooms.json")
            ?? throw new InvalidDataException("Missing default room definitions.");
        var rooms = JsonSerializer.Deserialize<RoomDef[]>(stream, DefJson.Options)!;
        foreach (var room in rooms)
        {
            room.Validate();
            RoomPattern.ValidateStatic(room, null);
        }
        return new DefRegistry<RoomDef>(rooms.Select(r => (r, DataCategories.BaseNamespace)));
    });

    internal GameDatabase? Database => database;
    internal ModScriptHost? Scripts => scripts;
    internal IDefRegistry<RoomDef> Definitions => database?.Rooms ?? BuiltIns.Value;

    /// <summary>普通房留一圈原地面保证入口互通，原生布局画笔自己维护通路。</summary>
    internal RoomDef? Ordinary(LevelMap map, GridRect room, IRandomSource rng)
    {
        var choices = Definitions.Where(d => d.Pool == RoomPool.Ordinary && d.Eligible(map.RegionId, map.Depth)
            && (d.Painter != RoomPainter.Pattern || d.Size <= Math.Min(room.Width, room.Height) - 2))
            .Select(d => (d, d.Weight)).ToArray();
        return choices.Length == 0 ? null : rng.PickWeighted(choices);
    }
}

/// <summary>按局种子重放跨区房表。只修改临时队列，重试、读档和开发者直接跳层均不改变后续房型。</summary>
internal sealed record RoomSchedule(List<RoomDef> Specials, bool Deep, LevelFeeling Feeling)
{
    internal bool Large => Feeling == LevelFeeling.Large;

    /// <summary>每个普通层独立抽一次，七种感觉各占一签，剩下七签为空。房表重放与布局重试不消耗这条随机流。</summary>
    private static LevelFeeling RollFeeling(long seed, int depth)
    {
        if (depth <= 1) return LevelFeeling.None;
        var rng = new SeededRandom(seed ^ (0x53B912A43FAC6D1L * depth));
        int roll = rng.NextInt(14);
        return roll < 7 ? (LevelFeeling)(roll + 1) : LevelFeeling.None;
    }

    private static readonly string[] Zones =
        [BaseRegionIds.Sewers, BaseRegionIds.Prison, BaseRegionIds.Cave, BaseRegionIds.City, BaseRegionIds.Halls];

    internal static RoomSchedule ForFloor(RoomCatalog catalog, RegionDef region, long seed, int depth)
    {
        int index = depth - region.MinDepth;
        if (index is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(depth));
        var rng = new SeededRandom(seed ^ 0x6A09E667F3BCC909L);
        var all = catalog.Definitions.Where(d => d.Weight > 0).ToList();
        List<RoomDef> Queue(RoomPool pool)
        {
            var remaining = all.Where(d => d.Pool == pool).ToList();
            if (remaining.All(d => d.Weight == 1)) { rng.Shuffle(remaining); return remaining; }
            List<RoomDef> result = [];
            while (remaining.Count > 0)
            {
                var def = rng.PickWeighted(remaining.Select(d => (d, d.Weight)).ToArray());
                result.Add(def);
                remaining.Remove(def);
            }
            return result;
        }
        var gear = Queue(RoomPool.Equipment);
        var goods = Queue(RoomPool.Consumable);
        var hidden = Queue(RoomPool.Secret);
        List<RoomDef> deck = [];
        for (int i = 0; i < Math.Max(goods.Count, gear.Count); i++)
        {
            if (i < goods.Count) deck.Add(goods[i]);
            if (i < gear.Count) deck.Add(gear[i]);
        }
        List<int> depths = [1, 2, 3];
        rng.Shuffle(depths);
        var deep = depths.Take(rng.NextInt(1, 3)).ToArray();
        RoomDef? Pick(IEnumerable<RoomDef> candidates)
        {
            var choices = candidates.Select(d => (d, d.Weight)).ToArray();
            return choices.Length switch { 0 => null, 1 => choices[0].d, _ => rng.PickWeighted(choices) };
        }
        RoomDef? pit = null;
        RoomDef Draw(List<RoomDef> queue, List<RoomDef> available)
        {
            int rank = rng.NextInt(10) switch { < 6 => 0, < 9 => 1, _ => 2 };
            var pick = available[Math.Min(rank, available.Count - 1)];
            queue.Remove(pick);
            queue.Add(pick);
            return pick;
        }
        string[] zoneOrder = catalog.Database?.Regions is {} regions && regions.TryGet(region.Id, out _)
            ? regions.OrderBy(r => r.MinDepth).ThenBy(r => r.Id, StringComparer.Ordinal).Select(r => r.Id).ToArray()
            : Zones;
        int target = Math.Max(0, Array.IndexOf(zoneOrder, region.Id));
        for (int zone = 0; zone <= target; zone++)
        {
            string regionId = zone == target ? region.Id : zoneOrder[zone];
            RegionDef? current = zone == target ? region :
                catalog.Database?.Regions.TryGet(regionId, out var prior) == true ? prior : null;
            int min = current?.MinDepth ?? 1 + zone * 5;
            var options = current?.Generation?.RoomSchedule ?? new();
            if (options.ChestChance is < 0 or > 1)
                throw new InvalidDataException($"{regionId}: Invalid chest probability.");
            int lab = rng.NextInt(2, 4);
            bool wells = rng.Chance(options.WellChance);
            int secrets = 2 + (rng.Chance(zone * 0.25) ? 1 : 0);
            for (int i = 0; i < 4; i++)
            {
                bool Eligible(RoomDef d) => d.Eligible(regionId, min+i);
                var feeling = RollFeeling(seed, min+i);
                int count = feeling == LevelFeeling.Large ? (zone == 0 ? 3 : 4) : zone switch
                {
                    0 => rng.Chance(options.SecondRoomChance) ? 2 : 1,
                    1 => rng.NextInt(5) switch { 0 => 1, 4 => 3, _ => 2 },
                    _ => rng.Chance(zone switch { 2 => 0.2, 3 => 1.0 / 3, _ => 0.5 }) ? 3 : 2
                };
                List<RoomDef> rooms = [];
                bool Compatible(RoomDef d) => Eligible(d) && !rooms.Any(r => r.Id == d.Id ||
                    r.ExclusiveGroup != null && r.ExclusiveGroup == d.ExclusiveGroup);
                if (pit != null) { rooms.Add(pit); count++; pit = null; }
                if (i == lab && Pick(all.Where(d => d.Pool == RoomPool.Laboratory && Compatible(d))) is {} labDef)
                    rooms.Add(labDef);
                var nextPit = wells && i < 3 ? Pick(all.Where(d =>
                    d.Pool == RoomPool.Pit && d.Eligible(regionId, min+i+1))) : null;
                while (rooms.Count < count)
                {
                    var available = deck.Where(d => Compatible(d) && (d.Painter != RoomPainter.Well || nextPit != null)).ToList();
                    if (available.Count == 0) break;
                    var def = Draw(deck, available);
                    rooms.Add(def);
                    if (def.Painter == RoomPainter.Well)
                    {
                        pit = nextPit;
                        nextPit = null;
                    }
                }
                int secretCount = feeling == LevelFeeling.Secrets ? 1 : 0;
                if ((zone > 0 || i > 0) && rng.Chance(Math.Min(1, secrets / (double)(4 - i))))
                {
                    secretCount++;
                    secrets--;
                }
                for (int n = 0; n < secretCount; n++)
                {
                    var candidates = hidden.Where(Compatible).ToList();
                    if (candidates.Count > 0) rooms.Add(Draw(hidden, candidates));
                }
                if (zone == target && i == index)
                    return new(rooms, zone == 0 && deep.Contains(i), feeling);
            }
        }
        throw new InvalidOperationException("Missing room schedule for requested depth.");
    }
}
