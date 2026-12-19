using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    public bool HasEarlierKeys => _floors.Any(pair => pair.Key < Map.Depth && pair.Value.Map.HasKeys);

    internal void DropExitKey(GridPoint position) => Drop(CreateItem(BaseItemIds.SkeletonKey), position);

    private int UnlockExit()
    {
        if (Map.SkeletonKeys == 0) return 0;
        if (!RequireHands()) return 0;
        Map.SkeletonKeys--;
        Map.IsExitLocked = false;
        GameplayEvents.Publish(new LockOpenedEvent(Map.ExitPos));
        return 1;
    }

    /// <summary>只在普通房抽拟态。箱子四周保留绕行空间，金钥匙从本次掉落以外的普通空格取位。</summary>
    /// <param name="cells">已打乱且排除了特殊房和解谜物资的投放点。</param>
    /// <param name="count">本层原定掉落份数。</param>
    /// <param name="table">普通掉落表。</param>
    private void PlaceFloorLoot(List<GridPoint> cells, int count, string table)
    {
        double chestChance = Region.Generation?.RoomSchedule.ChestChance ?? 0.75;
        cells.RemoveAll(p => Map.HasFacilityAt(p) || Map.BlockingActorAt(p) != null);
        // 原版恶魔大厅逐层压低基础视距，每层独立投放两支火把，黑暗感觉不会再额外发放。
        if (Map.RegionId == BaseRegionIds.Halls)
        {
            for (int i = 0; i < 2 && cells.Count > 0; i++)
            {
                var torch = CreateItem(BaseItemIds.Torch);
                torch.BlessedType = Random.NextInt(20) switch
                {
                    0 => BlessedType.Cursed, <= 3 => BlessedType.Blessed,
                    >= 18 => BlessedType.Divine, _ => BlessedType.Normal
                };
                torch.BlessedTypeKnown = true;
                Drop(torch, cells[^1]);
                cells.RemoveAt(cells.Count - 1);
            }
        }
        // 原版大层额外发放一份食物，独立于普通掉落与拟态抽签。
        if (Map.LargeFloor && cells.Count > 0)
        {
            Drop(CreateItem(Random.NextInt(5) == 0 ? BaseItemIds.Pasty : BaseItemIds.Ration), cells[^1]);
            cells.RemoveAt(cells.Count - 1);
        }
        for (int i = 0; i < count && cells.Count > 0; i++)
        {
            var items = CreateLoot(table).ToList();
            if (items.Count == 0) continue;
            var def = items[0].Def;
            float roll = Random.NextFloat();
            bool mimic = roll < Math.Min(0.05, chestChance) && Map.Depth > 1;
            bool locked = !mimic && cells.Count > count - i && (def.Category == ItemCategories.Artifact
                ? Random.Chance(0.5) : def.CanUpgrade && Random.Chance(0.25));
            // 先抽容器再选位置，边墙和门口附近的空地不会稀释生成率。
            int index = roll < chestChance || locked ? cells.FindIndex(Map.CanPlaceChest) : -1;
            var pos = cells[Math.Max(index, 0)];
            cells.RemoveAt(Math.Max(index, 0));
            if (index >= 0)
            {
                bool golden = locked && Map.Depth > 1 && Random.Chance(0.1);
                string? monster = golden ? BaseActorIds.GoldenMimic : mimic ? BaseActorIds.Mimic : null;
                if (monster != null) items.AddRange(CreateLoot(table));
                PlaceChest(pos, items, locked ? FacilityStates.Locked : FacilityStates.Closed, monster);
                if (locked && !golden)
                {
                    Drop(CreateItem(BaseItemIds.GoldenKey), cells[^1]);
                    cells.RemoveAt(cells.Count - 1);
                }
            }
            else foreach (var item in items) Drop(item, pos);
        }
    }

    /// <summary>特殊房直接指定容器，不进入普通掉落的拟态抽签。水晶箱先按类别确定实物，检视只透露类别。</summary>
    private void PlaceRoomLoot(RoomDrop drop)
    {
        List<ItemInstance> items;
        if (drop.PrizeCategory != null)
        {
            var pool = Database.Items.Where(d => d.Category == drop.PrizeCategory && !d.IsDeveloper)
                .OrderBy(d => d.Id, StringComparer.Ordinal).ToArray();
            if (pool.Length == 0) return;
            if (drop.PrizeCategory is ItemCategories.Armor or ItemCategories.Weapon or ItemCategories.Missile)
            {
                int zone = (Map.Depth - 1) / 5 + (drop.Quality ? 1 : 0);
                int roll = Random.NextInt(100);
                int tier = zone switch
                {
                    0 => roll < 20 ? 1 : roll < 90 ? 2 : 3,
                    1 => roll < 25 ? 2 : roll < 75 ? 3 : roll < 95 ? 4 : 5,
                    _ => roll < 40 ? 3 : roll < 90 ? 4 : 5
                };
                int delta = pool.Min(d => Math.Abs(d.Tier - tier));
                pool = pool.Where(d => Math.Abs(d.Tier - tier) == delta).ToArray();
            }
            var prize = CreateItem(pool[Random.NextInt(pool.Length)].Id);
            if (drop.Quality)
            {
                prize.BlessedType = Random.Chance(0.07) ? BlessedType.Blessed : BlessedType.Normal;
                prize.BlessedTypeKnown = true;
                if (Random.NextInt(3) == 0) prize.UpgradeLevel++;
            }
            items = [prize];
        }
        else if (drop.Item != null) items = [CreateItem(drop.Item, drop.Quantity)];
        else if (FloorLootTable is {} table) items = CreateLoot(table).ToList();
        else return;

        if (drop.ChestState != null) PlaceChest(drop.Position, items, drop.ChestState);
        else foreach (var item in items) Drop(item, drop.Position);
    }

    private void PlaceChest(GridPoint pos, List<ItemInstance> items, string state, string? mimic = null)
    {
        var chest = new FacilityInstance($"chest-{Map.Depth}-{pos.X}-{pos.Y}", Database.Facilities[BaseFacilityIds.Chest], pos, state)
        {
            Contents = items,
            MimicId = mimic
        };
        if (!Map.AddFacility(chest)) throw new InvalidOperationException("Chest placement cell is occupied.");
        chest.BindSession(this);
    }

    /// <summary>拟态先于锁判定。真箱只有成功开锁才扣钥匙，物品在箱子移除后原地落下。</summary>
    private int OpenChest(FacilityInstance chest, bool confirmed = false)
    {
        if (!RequireHands()) return 0;
        if (chest.MimicId != null)
            return RevealMimic(chest.Position, ambush: true) != null ? 1 : 0;
        switch (chest.State)
        {
            case FacilityStates.Locked when Map.GoldenKeys > 0: Map.GoldenKeys--; break;
            case FacilityStates.Crystal when confirmed && Map.CrystalKeys > 0: Map.CrystalKeys--; break;
            case FacilityStates.Closed: break;
            case FacilityStates.Remains: break;
            default: return 0;
        }
        EmptyChest(chest);
        GameplayEvents.Publish(new LockOpenedEvent(chest.Position, isChest: true, playUnlockSound: chest.State != FacilityStates.Remains));
        return 1;
    }

    /// <summary>先撤销容器占位，再逐件落地，避免物品重新进入原箱。</summary>
    private void EmptyChest(FacilityInstance chest)
    {
        Map.RemoveFacility(chest.Position);
        if (chest.Contents != null)
            foreach (var item in chest.Contents) Drop(item, chest.Position);
    }

    /// <summary>将伪装设施替换成追猎者。手动开箱的必中突袭占用怪物本次行动，远程揭露没有突袭。</summary>
    /// <param name="pos">实际命中格。</param>
    /// <param name="ambush">是否徒手打开。</param>
    /// <returns>揭露后的怪物，普通箱或空地返回空。</returns>
    private Mob? RevealMimic(GridPoint pos, bool ambush = false)
    {
        if (Map.ChestAt(pos) is not { MimicId: {} id } chest || Map.BlockingActorAt(pos) != null) return null;
        Map.RemoveFacility(pos);
        var mob = SpawnMob(id, pos);
        mob.CarriedLoot = chest.Contents;
        int level = id == BaseActorIds.GoldenMimic ? (int)Math.Round(Map.Depth * 1.33) : Map.Depth;
        var stats = mob.Stats;
        stats.SetBase(BaseStatIds.MaxHp, mob.MaxHp * (1 + level));
        stats.SetBase(BaseStatIds.Hp, mob.MaxHp);
        stats.SetBase(BaseStatIds.Accuracy, stats.GetBase(BaseStatIds.Accuracy) + level);
        stats.SetBase(BaseStatIds.Evasion, stats.GetBase(BaseStatIds.Evasion) + level / 2);
        stats.SetBase(BaseStatIds.AttackMin, stats.GetBase(BaseStatIds.AttackMin) + level);
        stats.SetBase(BaseStatIds.AttackMax, stats.GetBase(BaseStatIds.AttackMax) + 2 * level);
        mob.StartHunting(Hero, Hero.Position);
        GameplayEvents.Publish(new MimicRevealedEvent(pos));
        if (ambush)
        {
            mob.Spend(1);
            if (!Hero.HasTag(DefTags.Invisible))
                Combat.Strike(mob, Hero, (int)stats.GetFinal(BaseStatIds.AttackMax), "melee", surprise: true);
        }
        return mob;
    }
}
