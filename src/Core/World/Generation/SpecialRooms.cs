using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

internal enum SpecialKind { Pantry, Store, Library, Laboratory, Vault, Minefield, Well, Pit, Cache, Garden, Armory, Gas, Maze }

/// <summary>按区域内相对层号分配房间。所有楼层重放同一张房表，直接跳层与逐层探索的结果一致。</summary>
internal sealed record RoomSchedule(List<SpecialKind> Kinds, bool Deep, bool Abyss)
{
    /// <summary>重放跨区队列。每层只删除当前互斥项，抽中的类型移到全局队尾，重试不改变后续楼层。</summary>
    internal static RoomSchedule ForFloor(long seed, int index, RoomScheduleDef options, bool prison = false)
    {
        if (index is < 0 or > 3) throw new ArgumentOutOfRangeException(nameof(index));
        var rng = new SeededRandom(seed ^ 0x6A09E667F3BCC909L);
        List<SpecialKind> gear = [SpecialKind.Well, SpecialKind.Armory, SpecialKind.Store, SpecialKind.Vault];
        List<SpecialKind> goods = [SpecialKind.Pantry, SpecialKind.Gas, SpecialKind.Library, SpecialKind.Minefield];
        List<SpecialKind> hidden = [SpecialKind.Cache, SpecialKind.Garden, SpecialKind.Maze];
        rng.Shuffle(gear);
        rng.Shuffle(goods);
        rng.Shuffle(hidden);
        var deck = goods.Zip(gear).SelectMany(pair => new[] { pair.First, pair.Second }).ToList();
        List<int> depths = [1, 2, 3];
        rng.Shuffle(depths);
        var deep = depths.Take(rng.NextInt(1, 3)).ToArray();
        bool pit = false;
        SpecialKind Draw(List<SpecialKind> queue, List<SpecialKind> available)
        {
            int rank = rng.NextInt(10) switch { < 6 => 0, < 9 => 1, _ => 2 };
            var pick = available[Math.Min(rank, available.Count - 1)];
            queue.Remove(pick);
            queue.Add(pick);
            return pick;
        }
        static bool Potion(SpecialKind k) => k is SpecialKind.Gas or SpecialKind.Minefield or SpecialKind.Library;
        for (int zone = 0; ; zone++)
        {
            int lab = rng.NextInt(2, 4);
            bool wells = rng.Chance(options.WellChance);
            int secrets = 2 + (zone == 1 && rng.Chance(0.25) ? 1 : 0);
            for (int i = 0; i < 4; i++)
            {
                int count = zone == 0 ? (rng.Chance(options.SecondRoomChance) ? 2 : 1)
                    : rng.NextInt(5) switch { 0 => 1, 4 => 3, _ => 2 };
                List<SpecialKind> kinds = [];
                if (pit) { kinds.Add(SpecialKind.Pit); count++; }
                if (i == lab) kinds.Add(SpecialKind.Laboratory);
                var available = deck.Where(k => !((i == 3 || !wells) && k == SpecialKind.Well)
                    && !(pit && k == SpecialKind.Vault)).ToList();
                while (kinds.Count < count)
                {
                    var kind = Draw(deck, available);
                    kinds.Add(kind);
                    available.Remove(kind);
                    if (Potion(kind)) available.RemoveAll(Potion);
                }
                pit = kinds.Contains(SpecialKind.Well);
                if ((zone > 0 || i > 0) && rng.Chance(secrets / (double)(4 - i)))
                {
                    kinds.Add(Draw(hidden, hidden));
                    secrets--;
                }
                if (zone == (prison ? 1 : 0) && i == index)
                    return new(kinds, !prison && deep.Contains(i), !prison && i > 0 && rng.Chance(options.AbyssChance));
            }
        }
    }
}

/// <summary>以门所在方向建立局部坐标，房间只负责内部地形、奖励及所需物资，不依赖外面的水渠布局。</summary>
internal sealed class SpecialRooms(LevelMap map, IDefRegistry<FacilityDef>? definitions, List<GridPoint> supplies,
    IRandomSource rng)
{
    /// <summary>为单入口房预留净空。正向朝房内，左右两侧随入口旋转。</summary>
    /// <param name="kind">房间功能。</param>
    /// <param name="room">不含墙的房间。</param>
    /// <param name="door">唯一入口。</param>
    /// <returns>外部物资点不足时放弃本次布局。</returns>
    internal bool Paint(SpecialKind kind, GridRect room, GridPoint door)
    {
        map.HasRoomSchedule = true;
        map.ReservedRoomCells.UnionWith(room.Points());
        var d = room.Center - door;
        var forward = new GridPoint(Math.Sign(d.X), Math.Sign(d.Y));
        GridPoint At(int x, int y) => room.Center + new GridPoint(forward.X*y-forward.Y*x, forward.Y*y+forward.X*x);
        void Reward(int x, int y, string? id = null, string? chest = null) => map.RoomDrops.Add(new(At(x,y), id, chest));
        bool Supply(string id)
        {
            if (supplies.Count == 0) return false;
            var p = supplies[^1];
            supplies.RemoveAt(supplies.Count-1);
            map.RoomDrops.Add(new(p, id));
            map.ReservedRoomCells.Add(p);
            return true;
        }

        switch (kind)
        {
            case SpecialKind.Armory:
                map.LockRoom(new(door, room, RoomLockKind.Iron));
                map[At(rng.Chance(0.5) ? -3 : 3, 3)] = TerrainType.Statue;
                List<string> prizes = [ItemCategories.Bomb, ItemCategories.Weapon, ItemCategories.Armor, ItemCategories.Missile];
                rng.Shuffle(prizes);
                var spots = room.Points().Where(map.IsPassable).ToList();
                rng.Shuffle(spots);
                int n = rng.NextInt(2, 4);
                for (int i = 0; i < n; i++)
                    map.RoomDrops.Add(prizes[i] == ItemCategories.Bomb
                        ? new(spots[i], BaseItemIds.Bomb, Quantity: rng.Chance(0.25) ? 2 : 1)
                        : new(spots[i], null, PrizeCategory: prizes[i]));
                return Supply(BaseItemIds.IronKey);
            case SpecialKind.Gas:
                map[room.Center] = TerrainType.Statue;
                map.GasCells.AddRange(room.Points().Where(map.IsPassable));
                var vents = room.InteriorPoints().Where(map.IsPassable).ToList();
                rng.Shuffle(vents);
                foreach (var pos in vents.Take(7)) map.RoomTraps[pos] = RoomTrap.Vent;
                rng.Shuffle(vents);
                var far = vents.Take(8).MaxBy(p => p.EuclideanDistanceSquared(door));
                vents.Remove(far);
                int Gold() => rng.NextInt(10 + map.Depth * 2, 21 + map.Depth * 4);
                map.RoomDrops.Add(new(far, BaseItemIds.Gold, FacilityStates.Remains, Quantity: 2 * Gold()));
                foreach (var pos in vents.Take(2))
                    map.RoomDrops.Add(new(pos, BaseItemIds.Gold, FacilityStates.Closed, Quantity: Gold()));
                return Supply(BaseItemIds.PotionPurity);
            case SpecialKind.Maze:
                map[door] = TerrainType.SecretDoor;
                PaintMaze(room, At(0, -6));
                break;
            case SpecialKind.Pantry:
                Reward(-2, 2, BaseItemIds.Ration);
                Reward(2, 2);
                break;
            case SpecialKind.Store:
                map.LockRoom(new(door, room, RoomLockKind.Iron));
                string? container = rng.Chance(0.5) ? FacilityStates.Closed : null;
                Reward(-2, 2, chest: container);
                Reward(2, 2, chest: container);
                return Supply(BaseItemIds.IronKey);
            case SpecialKind.Library:
                map[door - forward] = TerrainType.Floor;
                map[door] = TerrainType.Barricade;
                Reward(-2, 2, BaseItemIds.ScrollLullaby);
                Reward(2, 2);
                return Supply(BaseItemIds.PotionLiquidFlame);
            case SpecialKind.Minefield:
                // 入口和宝箱各留一整行。中间五行横跨两壁，四个朝向均无斜向缺口。
                RoomTrap? trap = map.RegionId != BaseRegionIds.Prison ? (RoomTrap)rng.NextInt(3)
                    : rng.NextInt(4) switch { 0 => RoomTrap.Gripping, 1 => RoomTrap.PoisonDart, 2 => RoomTrap.Explosive, _ => null };
                for (int y = -2; y <= 2; y++)
                    for (int x = -3; x <= 3; x++)
                    {
                        var cell = At(x, y);
                        map[cell] = trap.HasValue ? TerrainType.TrapVisible : TerrainType.Chasm;
                        if (trap.HasValue) map.RoomTraps.Add(cell, trap.Value);
                        else map.BridgedPits.Add(cell);
                    }
                Reward(0, 3, chest: FacilityStates.Closed);
                return Supply(BaseItemIds.PotionLevitation);
            case SpecialKind.Laboratory:
                if (definitions != null && definitions.TryGet(BaseFacilityIds.AlchemyPot, out var pot))
                    map.AddFacility(new($"lab-{map.Depth}", pot, At(0, 2)));
                Reward(1, 2, BaseItemIds.EnergyCrystal);
                Reward(-1, 2, BaseItemIds.PotionFrost);
                break;
            case SpecialKind.Well:
                for (int y = 0; y <= 2; y++)
                    for (int x = -2; x <= 2; x++) map[At(x,y)] = TerrainType.Chasm;
                map.Well = room;
                map[At(-2,-1)] = map[At(2,-1)] = TerrainType.Statue;
                break;
            case SpecialKind.Pit:
                map.FallTarget = room;
                map.LockRoom(new(door, room, RoomLockKind.Inside));
                Reward(-2, 2);
                Reward(2, 2);
                break;
            case SpecialKind.Vault when rng.Chance(0.5):
                map.LockRoom(new(door, room, RoomLockKind.Iron));
                List<string> categories = [ItemCategories.Wand, ItemCategories.Artifact, ItemCategories.Ring];
                rng.Shuffle(categories);
                map.RoomDrops.Add(new(At(-2, 2), null, FacilityStates.Crystal, categories[0]));
                map.RoomDrops.Add(new(At(2, 2), null, FacilityStates.Crystal, categories[1]));
                return Supply(BaseItemIds.IronKey) && Supply(BaseItemIds.CrystalKey);
            case SpecialKind.Vault:
                for (int i = -3; i <= 3; i++) map[At(i,0)] = TerrainType.Wall;
                for (int i = 1; i <= 3; i++) map[At(0,i)] = TerrainType.Wall;
                foreach (int side in new[] { -1, 1 })
                {
                    var center = At(2*side,2);
                    map.LockRoom(new(At(2*side,0), new(center.X-1, center.Y-1, 3, 3), RoomLockKind.Crystal));
                    Reward(2*side, 1, side < 0 ? BaseItemIds.PotionHealing : BaseItemIds.ScrollEnchantment);
                }
                return Supply(BaseItemIds.CrystalKey);
            case SpecialKind.Cache:
                map[door] = TerrainType.SecretDoor;
                Reward(0, 2, chest: FacilityStates.Closed);
                Reward(1, 2);
                break;
            case SpecialKind.Garden:
                map[door] = TerrainType.SecretDoor;
                foreach (var p in room.BoundaryPoints()) map[p] = TerrainType.HighGrass;
                foreach (var p in room.Center.Neighbors4()) map[p] = TerrainType.Water;
                Reward(0, 0, BaseItemIds.PotionHealing);
                break;
        }
        return true;
    }

    /// <summary>从暗门向内按两格步长回溯挖路。生成树无环，最深的节点即步行最远的奖励点。</summary>
    private void PaintMaze(GridRect room, GridPoint start)
    {
        foreach (var p in room.Points()) map[p] = TerrainType.Wall;
        Stack<GridPoint> stack = new();
        map[start] = TerrainType.Floor;
        stack.Push(start);
        int longest = 0;
        var far = start;
        while (stack.TryPeek(out var here))
        {
            var next = here.Neighbors4().Select(p => p + (p - here))
                .Where(p => room.Contains(p) && map[p] == TerrainType.Wall).ToList();
            if (next.Count == 0) { stack.Pop(); continue; }
            var dest = next[rng.NextInt(next.Count)];
            map[new((here.X + dest.X) / 2, (here.Y + dest.Y) / 2)] = TerrainType.Floor;
            map[dest] = TerrainType.Floor;
            stack.Push(dest);
            if (stack.Count > longest) { longest = stack.Count; far = dest; }
        }
        map.RoomDrops.Add(new(far, null, FacilityStates.Closed,
            rng.Chance(0.5) ? ItemCategories.Armor : ItemCategories.Weapon, Quality: true));
    }
}
