using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

/// <summary>以门所在方向建立局部坐标，房间只负责内部地形、奖励及所需物资，不依赖外面的水渠布局。</summary>
internal sealed class SpecialRooms(LevelMap map, IDefRegistry<FacilityDef>? definitions, List<GridPoint> supplies,
    IRandomSource rng, RoomCatalog catalog)
{
    /// <summary>为单入口房预留净空。正向朝房内，左右两侧随入口旋转。</summary>
    /// <param name="def">房间功能。</param>
    /// <param name="room">不含墙的房间。</param>
    /// <param name="door">唯一入口。</param>
    /// <returns>外部物资点不足时放弃本次布局。</returns>
    internal bool Paint(RoomDef def, GridRect room, GridPoint door)
    {
        map.HasRoomSchedule = true;
        map.ReservedRoomCells.UnionWith(room.Points());
        var d = room.Center - door;
        var forward = new GridPoint(Math.Sign(d.X), Math.Sign(d.Y));
        GridPoint At(int x, int y) => room.Center + new GridPoint(forward.X*y-forward.Y*x, forward.Y*y+forward.X*x);
        void Reward(int x, int y, string? id = null, string? chest = null) => map.RoomDrops.Add(new(At(x,y), id, chest));
        bool Supply(string id, int quantity = 1, bool chest = false)
        {
            if (supplies.Count == 0) return false;
            int index = chest ? supplies.FindLastIndex(map.CanPlaceChest) : supplies.Count - 1;
            // 缺少能绕行的箱位时仍保证解法落地。
            if (index < 0) { index = supplies.Count - 1; chest = false; }
            var p = supplies[index];
            supplies.RemoveAt(index);
            map.RoomDrops.Add(new(p, id, chest ? FacilityStates.Closed : null, Quantity: quantity));
            map.ReservedRoomCells.Add(p);
            return true;
        }

        if (def.Pool == RoomPool.Secret) map[door] = TerrainType.SecretDoor;
        else if (def.Pool == RoomPool.Pit)
        {
            map.FallTarget = room;
            map.LockRoom(new(door, room, RoomLockKind.Inside));
        }
        else if (def.Entrance == RoomEntrance.Iron)
        {
            map.LockRoom(new(door, room, RoomLockKind.Iron));
            if (!Supply(BaseItemIds.IronKey)) return false;
        }
        else if (def.Entrance == RoomEntrance.Barricade)
        {
            map[door - forward] = TerrainType.Floor;
            map[door] = TerrainType.Barricade;
        }
        var requests = RoomPattern.Paint(catalog, map, def, room, door, definitions, rng);
        foreach (var supply in requests)
            if (!Supply(supply.ItemId, supply.Quantity, supply.Chest)) return false;

        switch (def.Painter)
        {
            case RoomPainter.Pattern:
                break;
            case RoomPainter.Armory:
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
                break;
            case RoomPainter.Gas:
                map[room.Center] = TerrainType.Statue;
                map.GasCells.AddRange(room.Points().Where(map.IsPassable));
                var vents = room.InteriorPoints().Where(map.IsPassable).ToList();
                rng.Shuffle(vents);
                foreach (var pos in vents.Take(7)) map.PlaceTrap(pos, BaseTrapIds.Vent, visible: true, active: false);
                rng.Shuffle(vents);
                var far = vents.Take(8).MaxBy(p => p.EuclideanDistanceSquared(door));
                vents.Remove(far);
                int Gold() => rng.NextInt(10 + map.Depth * 2, 21 + map.Depth * 4);
                map.RoomDrops.Add(new(far, BaseItemIds.Gold, FacilityStates.Remains, Quantity: 2 * Gold()));
                foreach (var pos in vents.Take(2))
                    map.RoomDrops.Add(new(pos, BaseItemIds.Gold, FacilityStates.Closed, Quantity: Gold()));
                break;
            case RoomPainter.Maze:
                PaintMaze(room, At(0, -6));
                break;
            case RoomPainter.Store:
                string? container = rng.Chance(0.5) ? FacilityStates.Closed : null;
                Reward(-2, 2, chest: container);
                Reward(2, 2, chest: container);
                break;
            case RoomPainter.Minefield:
                // 入口和宝箱各留一整行。中间五行横跨两壁，四个朝向均无斜向缺口。
                var variant = def.Minefields.FirstOrDefault(m => m.RegionId == map.RegionId)
                    ?? def.Minefields.Single(m => m.RegionId == null);
                int choice = rng.NextInt(variant.Traps.Count + (variant.Chasm ? 1 : 0));
                string? trapId = choice < variant.Traps.Count ? variant.Traps[choice] : null;
                for (int y = -2; y <= 2; y++)
                    for (int x = -3; x <= 3; x++)
                    {
                        var cell = At(x, y);
                        if (trapId != null)
                            map.PlaceTrap(cell, trapId, visible: true);
                        else
                        {
                            map[cell] = TerrainType.Chasm;
                            map.BridgedPits.Add(cell);
                        }
                    }
                Reward(0, 3, chest: FacilityStates.Closed);
                break;
            case RoomPainter.Well:
                for (int y = 0; y <= 2; y++)
                    for (int x = -2; x <= 2; x++) map[At(x,y)] = TerrainType.Chasm;
                map.Well = room;
                map[At(-2,-1)] = map[At(2,-1)] = TerrainType.Statue;
                break;
            case RoomPainter.Vault when rng.Chance(0.5):
                map.LockRoom(new(door, room, RoomLockKind.Iron));
                List<string> categories = [ItemCategories.Wand, ItemCategories.Artifact, ItemCategories.Ring];
                rng.Shuffle(categories);
                map.RoomDrops.Add(new(At(-2, 2), null, FacilityStates.Crystal, categories[0]));
                map.RoomDrops.Add(new(At(2, 2), null, FacilityStates.Crystal, categories[1]));
                return Supply(BaseItemIds.IronKey) && Supply(BaseItemIds.CrystalKey);
            case RoomPainter.Vault:
                for (int i = -3; i <= 3; i++) map[At(i,0)] = TerrainType.Wall;
                for (int i = 1; i <= 3; i++) map[At(0,i)] = TerrainType.Wall;
                foreach (int side in new[] { -1, 1 })
                {
                    var center = At(2*side,2);
                    map.LockRoom(new(At(2*side,0), new(center.X-1, center.Y-1, 3, 3), RoomLockKind.Crystal));
                    Reward(2*side, 1, side < 0 ? BaseItemIds.PotionHealing : BaseItemIds.ScrollEnchantment);
                }
                return Supply(BaseItemIds.CrystalKey);
            default:
                throw new InvalidDataException($"Unsupported special room painter {def.Painter}.");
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
