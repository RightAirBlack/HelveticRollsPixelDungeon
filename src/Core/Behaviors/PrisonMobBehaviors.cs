using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Behaviors;

internal sealed class BoneBurst : IMobBehavior
{
    /// <summary>骨爆按八邻格分别结算两次护甲，连锁死亡时跳过已死的角色。</summary>
    public void OnDeath(Mob mob, JsonElement p)
    {
        var s = mob.Session;
        s.Events.Publish(new SplashVisualEvent(mob.Position, "#E5DACA", 12));
        foreach (var q in mob.Position.Neighbors8())
            if (s.Map.BlockingActorAt(q) is Character { IsAlive: true } victim)
            {
                int damage = (s.Random.NextInt(6, 13) + s.Random.NextInt(6, 13)) / 2;
                victim.Damage(damage - s.Combat.RollDefense(victim) - s.Combat.RollDefense(victim), AttackKinds.Bone, mob);
            }
    }
}

internal sealed class Steal : IMobBehavior
{
    /// <summary>只抽一次主背包条目。药剂堆叠后无法辨别来源，统一保护解题药剂。</summary>
    public void OnHit(Mob mob, Character target, JsonElement p)
    {
        if (target is not Hero hero || !mob.IsAlive || mob.CarriedLoot != null) return;
        var inventory = hero.Inventory;
        var contents = inventory.Backpack.Items;
        if (contents.Count == 0) return;
        var item = contents[mob.Session.Random.NextInt(contents.Count)];
        if (item.Bag != null || !inventory.CanDrop(item) || inventory.EquippedSlotOf(item) != null
            || item.UpgradeLevel > 0 || item.Def.Tags.Contains(DefTags.Unique)
            || item.Def.Category == ItemCategories.Artifact || item.Def.Id is BaseItemIds.Amulet or BaseItemIds.Waterskin
                or BaseItemIds.BrokenSeal or BaseItemIds.PotionLevitation or BaseItemIds.PotionLiquidFlame
                or BaseItemIds.PotionPurity or BaseItemIds.IronKey or BaseItemIds.GoldenKey
                or BaseItemIds.CrystalKey or BaseItemIds.SkeletonKey) return;
        if (item.Quantity > 1) item = item.SplitOne($"item-{mob.Session.NextSerial():D8}");
        else inventory.Remove(item);
        mob.CarriedLoot = [item];
        mob.State = MobState.Fleeing;
        mob.LastKnownTarget = target.Position;
        mob.Session.Events.Publish(new GameMessageEvent("prison.stolen"));
    }
}

internal sealed class EscapeWithLoot : IMobBehavior
{
    /// <summary>失去追兵并离开英雄视野后才有机会销赃。被堵在死角时仍会还击。</summary>
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.CarriedLoot == null) return false;
        var s = mob.Session;
        if (mob.VisibleTarget is {} enemy) mob.LastKnownTarget = enemy.Position;
        if (mob.LastKnownTarget is not {} pos) return false;
        int distance = (int)mob.Position.ChebyshevDistance(s.Hero.Position);
        if (mob.VisibleTarget == null && !s.Hero.FieldOfView.Contains(mob.Position)
            && distance >= 6 && s.Random.NextInt(distance) >= 5)
        {
            mob.CarriedLoot = null;
            mob.LoseTarget();
            var escapeSpots = s.Map.MonsterSpawnCandidates.Where(q => !s.Hero.FieldOfView.Contains(q)
                && s.Map.IsPassable(q) && !s.Map[q].IsTrap() && !s.Map.Sealed(q)
                && s.Map.BlockingActorAt(q) == null).ToArray();
            if (escapeSpots.Length > 0)
                ItemBehaviors.Relocate(mob, escapeSpots[s.Random.NextInt(escapeSpots.Length)]);
            s.Events.Publish(new GameMessageEvent("prison.escaped"));
            return true;
        }
        mob.State = MobState.Fleeing;
        if (mob.GetFurther(pos)) mob.ActionCost *= 1.2;
        else if (mob.VisibleTarget is {} target && mob.CanReach(target, 1))
            mob.ActionCost = s.Combat.Melee(mob, target);
        return true;
    }

    public void OnDamaged(Mob mob, Character attacker, JsonElement p)
    {
        if (mob.CarriedLoot != null && mob.State == MobState.Fleeing)
            mob.Session.Drop(mob.Session.CreateItem(BaseItemIds.Gold, 1), mob.Position);
    }
}

internal sealed class ChainPull : IMobBehavior
{
    /// <summary>锁链只在射线畅通且能拉近目标时消耗，落点沿射线从狱卒身前寻找。</summary>
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.ChainUsed || mob.Afraid || mob.State != MobState.Hunting || mob.VisibleTarget is not {} enemy
            || mob.Position.ChebyshevDistance(enemy.Position) is < 2 or > 4) return false;
        var s = mob.Session;
        var ray = new Ballistica(s.Map, mob.Position, enemy.Position, BallisticaFlags.Projectile);
        if (ray.CollisionPos != enemy.Position || s.Map[ray.Path[1]] == TerrainType.Chasm) return false;
        foreach (var q in ray.Path.Skip(1).Take(ray.Dist-1))
        {
            if (!s.Map.IsPassable(q) || s.Map.BlockingActorAt(q) != null) continue;
            mob.ChainUsed = true;
            var from = enemy.Position;
            s.Events.Publish(new ChainsVisualEvent(mob.Id, mob.Position, enemy.Position, true));
            ItemBehaviors.Relocate(enemy, q);
            enemy.ApplyBuff(BaseBuffIds.Cripple, 4);
            s.OnRelocated(enemy, from, q);
            return true;
        }
        return false;
    }
}

internal sealed class LightningZap : IMobBehavior
{
    /// <summary>相邻时交给普通近战，远处要求魔法弹道命中，电击不扣物理护甲。</summary>
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Hunting || mob.Afraid || mob.VisibleTarget is not {} enemy
            || mob.Position.ChebyshevDistance(enemy.Position) < 2) return false;
        var s = mob.Session;
        if (new Ballistica(s.Map, mob.Position, enemy.Position, BallisticaFlags.MagicBolt).CollisionPos != enemy.Position)
            return false;
        mob.LastKnownTarget = enemy.Position;
        double accuracy = mob.Stats.GetFinal(BaseStatIds.Accuracy) * 2;
        bool hit = s.Random.Chance(accuracy / Math.Max(1, accuracy + enemy.Stats.GetFinal(BaseStatIds.Evasion)));
        int damage = hit ? (s.Random.NextInt(3, 11) + s.Random.NextInt(3, 11)) / 2 : 0;
        s.Events.Publish(new LightningArcsEvent(mob.Id, [(mob.Position, enemy.Position)]));
        s.Events.Publish(new CombatEvent(mob.Id, enemy.Id, hit, false, damage, hit ? "combat.hit" : "combat.miss", AttackKinds.Lightning));
        if (hit) enemy.Damage(damage, AttackKinds.Lightning, mob);
        return true;
    }
}

internal sealed class RaiseSkeleton : IMobBehavior
{
    /// <summary>每名死灵法师只绑定一只骷髅，首次预告一回合，补召两回合。召唤格被占时先尝试推开。</summary>
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.Afraid || mob.State != MobState.Hunting)
        {
            mob.SummonAt = null;
            mob.SummonDelay = 0;
            return false;
        }
        var s = mob.Session;
        var map = s.Map;
        bool Free(GridPoint q) => map.Contains(q) && map.IsPassable(q) && map.BlockingActorAt(q) == null
            && !map[q].IsTrap() && !map.Sealed(q);
        var minion = s.Mobs.FirstOrDefault(m => m.SummonerId == mob.Id && m.IsAlive);
        if (mob.SummonAt is {} spot)
        {
            if (--mob.SummonDelay > 0) return true;
            if (!map.IsPassable(spot)) { mob.SummonAt = null; return true; }
            if (map.BlockingActorAt(spot) is Character occupant)
            {
                var choices = spot.Neighbors8().Where(Free).ToArray();
                if (choices.Length == 0)
                {
                    if (occupant.Faction != mob.Faction) occupant.Damage(s.Random.NextInt(2, 11), AttackKinds.Magic, mob);
                    mob.SummonDelay = 1;
                    return true;
                }
                ItemBehaviors.Relocate(occupant, choices.MaxBy(q => mob.Position.EuclideanDistanceSquared(q)));
            }
            mob.SummonAt = null;
            if (!Free(spot)) return true;
            minion = s.SpawnMob(BaseActorIds.Skeleton, spot);
            minion.SummonerId = mob.Id;
            minion.GivesRewards = false;
            minion.Stats.SetBase(BaseStatIds.Hp, Math.Min(20, minion.MaxHp));
            minion.StartHunting(s.Hero, mob.LastKnownTarget ?? spot);
            minion.Postpone(1);
            mob.HasSummoned = true;
            s.Events.Publish(new SplashVisualEvent(spot, "#C183E2"));
            return true;
        }
        if (mob.VisibleTarget is not {} target) return false;
        mob.LastKnownTarget = target.Position;
        if (minion != null)
        {
            if (mob.CanSee(minion))
            {
                if (minion.Hp < minion.MaxHp) minion.Heal(5, AttackKinds.Necromancy);
                else if (!minion.Buffs.Any(b => b.Def.Id == BaseBuffIds.Haste)) minion.ApplyBuff(BaseBuffIds.Haste, 3);
                else return false;
                s.Events.Publish(new BeamVisualEvent(mob.Id, mob.Position, minion.Position, AttackKinds.Magic, "#AC64DD"));
                return true;
            }
            var teleportSites = target.Position.Neighbors8()
                .Where(q => Free(q) && mob.FieldOfView.Contains(q) && CanReachSummonSite(map, mob.Position, q)).ToArray();
            if (teleportSites.Length == 0) return false;
            var teleportDest = teleportSites.MinBy(q => q.EuclideanDistanceSquared(mob.Position));
            if (!minion.CanReach(target, 1))
            {
                ItemBehaviors.Relocate(minion, teleportDest);
                minion.Postpone(1);
            }
            return true;
        }
        if (mob.Position.ChebyshevDistance(target.Position) > 4) return false;
        var sites = target.Position.Neighbors8()
            .Where(q => Free(q) && mob.FieldOfView.Contains(q) && CanReachSummonSite(map, mob.Position, q)).ToArray();
        if (sites.Length == 0) return false;
        var dest = sites.MinBy(q => q.EuclideanDistanceSquared(mob.Position));
        mob.SummonAt = dest;
        mob.SummonDelay = mob.HasSummoned ? 2 : 1;
        s.Events.Publish(new SplashVisualEvent(dest, "#BA62FA", 12));
        return true;
    }

    /// <summary>有界可达性检查，防止死灵法师隔墙、铁栏或深渊跨障召唤与瞬移。</summary>
    /// <param name="map">当前楼层地图。</param>
    /// <param name="start">死灵法师所在位置。</param>
    /// <param name="goal">候选召唤点。</param>
    /// <returns>12 步内存在不穿封闭锁格的可达路径时返回 true。</returns>
    private static bool CanReachSummonSite(LevelMap map, GridPoint start, GridPoint goal)
    {
        if (start == goal) return true;
        HashSet<GridPoint> visited = [start];
        Queue<(GridPoint Point, int Steps)> queue = new([(start, 0)]);
        while (queue.TryDequeue(out var current))
        {
            if (current.Steps >= 12) continue;
            foreach (var next in current.Point.Neighbors8())
            {
                if (next == goal) return true;
                if (!map.Contains(next) || !map.IsPassable(next) || map.Sealed(next) || !visited.Add(next)) continue;
                queue.Enqueue((next, current.Steps + 1));
            }
        }
        return false;
    }

    public void OnDeath(Mob mob, JsonElement p)
    {
        foreach (var child in mob.Session.Mobs.Where(m => m.SummonerId == mob.Id && m.IsAlive).ToArray())
            child.ApplyDamage(child.Hp, AttackKinds.Necromancy);
    }
}
