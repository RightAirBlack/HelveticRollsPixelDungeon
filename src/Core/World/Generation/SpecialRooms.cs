using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.World.Generation;

internal enum SpecialKind { Pantry, Store, Library, Laboratory, Vault, Minefield, Well, Pit, Cache, Garden }

/// <summary>按区域内相对层号分配房间。所有楼层重放同一张房表，直接跳层与逐层探索的结果一致。</summary>
internal sealed record RoomSchedule(List<SpecialKind> Kinds, bool Deep, bool Abyss)
{
    internal static RoomSchedule ForFloor(long seed, int index, RoomScheduleDef options)
    {
        var rng = new SeededRandom(seed ^ 0x6A09E667F3BCC909L);
        List<int> depths = [1, 2, 3];
        rng.Shuffle(depths);
        int lab = rng.NextInt(2, 4);
        int well = rng.Chance(options.WellChance) ? rng.NextInt(3) : -2;
        var secrets = depths.Take(2).ToArray();
        rng.Shuffle(depths);
        bool deep = depths.Take(rng.NextInt(1, 3)).Contains(index);
        List<SpecialKind> deck = [SpecialKind.Pantry, SpecialKind.Store, SpecialKind.Library,
            SpecialKind.Vault, SpecialKind.Minefield];
        rng.Shuffle(deck);
        int next = 0;
        for (int i = 0; ; i++)
        {
            List<SpecialKind> kinds = [];
            if (i == lab) kinds.Add(SpecialKind.Laboratory);
            if (i == well) kinds.Add(SpecialKind.Well);
            int count = rng.Chance(options.SecondRoomChance) ? 2 : 1;
            while (kinds.Count < count)
            {
                var kind = deck[next++ % deck.Count];
                if (kind is SpecialKind.Library or SpecialKind.Minefield &&
                    kinds.Any(k => k is SpecialKind.Library or SpecialKind.Minefield)) continue;
                kinds.Add(kind);
            }
            if (i == well + 1) kinds.Add(SpecialKind.Pit);
            if (i == secrets[0]) kinds.Add(SpecialKind.Cache);
            if (i == secrets[1]) kinds.Add(SpecialKind.Garden);
            if (i == index) return new(kinds, deep, i > 0 && rng.Chance(options.AbyssChance));
        }
    }
}

/// <summary>以门所在方向建立局部坐标，房间只负责内部地形、奖励及所需物资，不依赖外面的水渠布局。</summary>
internal sealed class SpecialRooms(LevelMap map, IDefRegistry<FacilityDef>? definitions, List<GridPoint> supplies,
    IRandomSource rng)
{
    /// <summary>为单入口房预留净空。正向朝房内，左右两侧随入口旋转。</summary>
    /// <param name="kind">房间功能。</param>
    /// <param name="room">不含墙的七格方室。</param>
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
                var trap = (RoomTrap)rng.NextInt(3);
                for (int y = -2; y <= 2; y++)
                    for (int x = -3; x <= 3; x++)
                    {
                        var cell = At(x, y);
                        map[cell] = TerrainType.TrapVisible;
                        map.RoomTraps.Add(cell, trap);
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
}
