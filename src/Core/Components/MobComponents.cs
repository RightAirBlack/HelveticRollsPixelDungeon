using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Components;

internal sealed class SleepingAiComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Sleeping) return false;
        if (!mob.Alerted && !mob.Buffs.Any(b => b.Def.IsNegative)
            && !mob.Notices(p.TryGetNumber(BehaviorParameters.DistanceFactor, 1))) return true;

        mob.Notice();
        mob.ActionCost = p.TryGetNumber(BehaviorParameters.WakeCost, 1);
        return true;
    }
}

internal sealed class PassiveAiComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Passive) return false;
        if (mob.RecentlyAttackedBy is { IsAlive: true } attacker && p.TryGetBool(BehaviorParameters.WakeOnDamage, false))
        {
            mob.StartHunting(attacker, mob.LastKnownTarget ?? attacker.Position);
            return false;
        }
        return true;
    }
}

internal sealed class FleeingAiComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State == MobState.Passive) return false;
        bool afraid = mob.Afraid;
        double fraction = p.TryGetNumber(BehaviorParameters.FleeFraction, 0);
        bool lowHp = fraction > 0 && mob.Hp <= mob.MaxHp * fraction;
        if (!afraid && mob.State != MobState.Fleeing &&
            !(mob.State == MobState.Hunting && lowHp && mob.VisibleTarget != null)) return false;

        mob.State = MobState.Fleeing;
        mob.ChargeRemaining = 0;
        var enemy = mob.VisibleTarget;
        if (enemy != null) mob.LastKnownTarget = enemy.Position;
        if (mob.LastKnownTarget is not { } threat)
        {
            if (!afraid) mob.LoseTarget();
            return true;
        }

        int distance = Math.Max(1, (int)mob.Position.ChebyshevDistance(threat));
        if (enemy == null && !afraid && (mob.CurrentTarget == null ||
            1 + mob.Session.Random.NextInt(distance) >= p.TryGetInt(BehaviorParameters.EscapeDistance, 6)))
        {
            mob.LoseTarget();
            return true;
        }
        if (mob.GetFurther(threat) || afraid) return true;
        if (enemy == null) mob.LoseTarget();
        else mob.StartHunting(enemy, enemy.Position);
        return false;
    }
}

internal sealed class HuntingAiComponent : IMobTurnComponent
{
    /// <summary>只向已知位置追击。遭遇阻挡时至多改选一次，避免多个不可达目标之间递归切换。</summary>
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Hunting) return false;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var target = mob.VisibleTarget;
            if (target != null)
            {
                mob.LastKnownTarget = target.Position;
                if (mob.CanReach(target, p.TryGetInt(BehaviorParameters.AttackRange, 1)))
                {
                    mob.ActionCost = mob.Session.Combat.Melee(mob, target);
                    return true;
                }
            }
            if (mob.LastKnownTarget is { } goal && mob.GetCloser(goal)) return true;
            if (attempt == 0 && mob.TryRetarget()) continue;
            if (target == null) mob.LoseTarget();
            break;
        }
        return true;
    }
}

internal sealed class WanderingAiComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Wandering) return false;
        if (mob.Notices(p.TryGetNumber(BehaviorParameters.DistanceFactor, 0.5)))
        {
            mob.Notice();
            return false;
        }

        if (mob.WanderTarget is not { } goal || !mob.GetCloser(goal))
            mob.WanderTarget = mob.ChooseWanderTarget();
        return true;
    }
}

/// <summary>水域回血维护模块：站在水格上时按参数治疗自身（不额外占用行动回合）。</summary>
internal sealed class WaterHealAiComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.Map![mob.Position].IsWater())
        {
            int amount = p.TryGetInt(BehaviorParameters.WaterHeal, p.TryGetInt(BehaviorParameters.Amount, 1));
            if (amount > 0)
                mob.Heal(amount, "water_heal");
        }
        return false;
    }
}

/// <summary>粘咕近身时概率蓄力，半血后更频繁。蓄力期间失去射线或超出范围立即取消并恢复追击。</summary>
internal sealed class GooPumpChargeAiComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        var session = mob.Session;
        var target = mob.VisibleTarget;
        int radius = Math.Min(p.Int(BehaviorParameters.Radius), Math.Max(session.Map.Width, session.Map.Height));
        if (mob.IsCharging)
        {
            if (mob.State != MobState.Hunting || target == null || !mob.CanReach(target, radius))
            {
                mob.ChargeRemaining = 0;
                if (mob.CurrentTarget is { } escaped)
                    session.GameplayEvents.Publish(new CombatEvent(mob.Id, escaped.Id, false, false, 0, "boss.evaded", "pumped_up"));
                return false;
            }
            mob.LastKnownTarget = target.Position;
            if (--mob.ChargeRemaining == 0)
            {
                session.Combat.Strike(mob, target, session.Random.NextInt(p.Int(BehaviorParameters.Min), p.Int(BehaviorParameters.Max) + 1),
                    "pumped_up", messageKey: "boss.stomp");
                mob.ChargeCooldown = p.TryGetInt(BehaviorParameters.Cooldown, 0);
            }
            return true;
        }

        if (mob.ChargeCooldown > 0)
        {
            mob.ChargeCooldown--;
            return false;
        }
        if (mob.State != MobState.Hunting || target == null
            || !mob.CanReach(target, p.TryGetInt(BehaviorParameters.StartRange, radius))) return false;

        double chance = p.TryGetNumber(BehaviorParameters.Chance, 1);
        if (mob.Hp <= mob.MaxHp * p.TryGetNumber(BehaviorParameters.LowHpFraction, 0.5))
            chance = p.TryGetNumber(BehaviorParameters.LowHpChance, chance);
        if (!session.Random.Chance(chance)) return false;

        mob.LastKnownTarget = target.Position;
        mob.ChargeRemaining = p.Int(BehaviorParameters.ChargeTurns);
        session.GameplayEvents.Publish(new BossChargeEvent(mob.Id, mob.Position, radius, mob.ChargeRemaining, "boss.charge"));
        return true;
    }
}

/// <summary>首领死亡时结算击败事件，出口锁保留到玩家实际使用骷髅钥匙。</summary>
internal sealed class DropExitKeyComponent : IMobTurnComponent
{
    public void OnDeath(Mob mob, JsonElement p)
    {
        if (!mob.Map!.IsExitLocked) return;
        mob.Session.DropExitKey(mob.Position);
        mob.Session.GameplayEvents.Publish(new RegionClearedEvent(mob.Map.RegionId, mob.Map.Depth));
    }
}

/// <summary>首领死亡解锁本层下行楼梯并发布通关事件。</summary>
internal sealed class UnlockExitOnDeathComponent : IMobTurnComponent
{
    public void OnDeath(Mob mob, JsonElement p)
    {
        mob.Map!.IsExitLocked = false;
        mob.Session.GameplayEvents.Publish(new RegionClearedEvent(mob.Map.RegionId, mob.Map.Depth));
    }
}

internal sealed class InflictBuffComponent : IMobTurnComponent
{
    public void OnHit(Mob mob, Character target, JsonElement p)
    {
        if (mob.Session.Random.Chance(p.Number(BehaviorParameters.Chance)))
            target.ApplyBuff(p.Text(BehaviorParameters.BuffId));
    }
}

internal sealed class SplitOnHitComponent : IMobTurnComponent
{
    public void OnDamaged(Mob mob, Character attacker, JsonElement p)
    {
        if (mob.Hp < p.Int(BehaviorParameters.MinHp) || !mob.Session.Random.Chance(p.Number(BehaviorParameters.Chance))) return;
        var cells = mob.Position.Neighbors8().Where(q => mob.Session.CanStep(mob, q)
            && mob.Map![q].IsPassable()).ToArray();
        if (cells.Length == 0) return;
        var child = mob.Session.SpawnMob(mob.Def.Id, cells[mob.Session.Random.NextInt(cells.Length)]);
        child.GivesRewards = false;
        child.State = MobState.Hunting;
        child.AlertOnDamage(attacker);
        child.Postpone(1);
        int half = mob.Hp / 2;
        child.Stats.SetBase(BaseStatIds.MaxHp, half);
        child.Stats.SetBase(BaseStatIds.Hp, half);
        mob.Stats.SetBase(BaseStatIds.Hp, mob.Hp - half);
    }
}

internal sealed class BoneBurstComponent : IMobTurnComponent
{
    public void OnDeath(Mob mob, JsonElement p)
    {
        var s = mob.Session;
        s.PresentationEvents.Publish(new SplashVisualEvent(mob.Position, "#E5DACA", 12));
        foreach (var q in mob.Position.Neighbors8())
            if (s.Map.BlockingActorAt(q) is Character { IsAlive: true } victim)
            {
                int damage = (s.Random.NextInt(6, 13) + s.Random.NextInt(6, 13)) / 2;
                victim.Damage(damage - s.Combat.RollDefense(victim) - s.Combat.RollDefense(victim), AttackKinds.Bone, mob);
            }
    }
}

internal sealed class StealComponent : IMobTurnComponent
{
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
        mob.Session.PresentationEvents.Publish(new GameMessageEvent("prison.stolen"));
    }
}

internal sealed class EscapeWithLootComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.CarriedLoot == null) return false;
        var s = mob.Session;
        if (mob.VisibleTarget is { } enemy) mob.LastKnownTarget = enemy.Position;
        if (mob.LastKnownTarget is not { } pos) return false;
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
                ItemComponents.Relocate(mob, escapeSpots[s.Random.NextInt(escapeSpots.Length)]);
            s.PresentationEvents.Publish(new GameMessageEvent("prison.escaped"));
            return true;
        }
        mob.State = MobState.Fleeing;
        if (mob.GetFurther(pos)) mob.ActionCost *= 1.2;
        else if (mob.VisibleTarget is { } target && mob.CanReach(target, 1))
            mob.ActionCost = s.Combat.Melee(mob, target);
        return true;
    }

    public void OnDamaged(Mob mob, Character attacker, JsonElement p)
    {
        if (mob.CarriedLoot != null && mob.State == MobState.Fleeing)
            mob.Session.Drop(mob.Session.CreateItem(BaseItemIds.Gold, 1), mob.Position);
    }
}

internal sealed class ChainPullComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.ChainUsed || mob.Afraid || mob.State != MobState.Hunting || mob.VisibleTarget is not { } enemy
            || mob.Position.ChebyshevDistance(enemy.Position) is < 2 or > 4) return false;
        var s = mob.Session;
        var ray = new Ballistica(s.Map, mob.Position, enemy.Position, BallisticaFlags.Projectile);
        if (ray.CollisionPos != enemy.Position || s.Map[ray.Path[1]] == TerrainType.Chasm) return false;
        foreach (var q in ray.Path.Skip(1).Take(ray.Dist - 1))
        {
            if (!s.Map.IsPassable(q) || s.Map.BlockingActorAt(q) != null) continue;
            mob.ChainUsed = true;
            s.PresentationEvents.Publish(new ChainsVisualEvent(mob.Id, mob.Position, enemy.Position, true));
            ItemComponents.Relocate(enemy, q);
            enemy.ApplyBuff(BaseBuffIds.Cripple, 4);
            s.OnRelocated(enemy, enemy.Position, q);
            return true;
        }
        return false;
    }
}

internal sealed class LightningZapComponent : IMobTurnComponent
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Hunting || mob.Afraid || mob.VisibleTarget is not { } enemy
            || mob.Position.ChebyshevDistance(enemy.Position) < 2) return false;
        var s = mob.Session;
        if (new Ballistica(s.Map, mob.Position, enemy.Position, BallisticaFlags.MagicBolt).CollisionPos != enemy.Position)
            return false;
        mob.LastKnownTarget = enemy.Position;
        double accuracy = mob.Stats.GetFinal(BaseStatIds.Accuracy) * 2;
        bool hit = s.Random.Chance(accuracy / Math.Max(1, accuracy + enemy.Stats.GetFinal(BaseStatIds.Evasion)));
        int damage = hit ? (s.Random.NextInt(3, 11) + s.Random.NextInt(3, 11)) / 2 : 0;
        s.PresentationEvents.Publish(new LightningArcsEvent(mob.Id, [(mob.Position, enemy.Position)]));
        s.GameplayEvents.Publish(new CombatEvent(mob.Id, enemy.Id, hit, false, damage, hit ? "combat.hit" : "combat.miss", AttackKinds.Lightning));
        if (hit) enemy.Damage(damage, AttackKinds.Lightning, mob);
        return true;
    }
}

internal sealed class RaiseSkeletonComponent : IMobTurnComponent
{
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
        if (mob.SummonAt is { } spot)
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
                ItemComponents.Relocate(occupant, choices.MaxBy(q => mob.Position.EuclideanDistanceSquared(q)));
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
            s.PresentationEvents.Publish(new SplashVisualEvent(spot, "#C183E2"));
            return true;
        }
        if (mob.VisibleTarget is not { } target) return false;
        mob.LastKnownTarget = target.Position;
        if (minion != null)
        {
            if (mob.CanSee(minion))
            {
                if (minion.Hp < minion.MaxHp) minion.Heal(5, AttackKinds.Necromancy);
                else if (!minion.Buffs.Any(b => b.Def.Id == BaseBuffIds.Haste)) minion.ApplyBuff(BaseBuffIds.Haste, 3);
                else return false;
                s.PresentationEvents.Publish(new BeamVisualEvent(mob.Id, mob.Position, minion.Position, AttackKinds.Magic, "#AC64DD"));
                return true;
            }
            var teleportSites = target.Position.Neighbors8()
                .Where(q => Free(q) && mob.FieldOfView.Contains(q) && CanReachSummonSite(map, mob.Position, q)).ToArray();
            if (teleportSites.Length == 0) return false;
            var teleportDest = teleportSites.MinBy(q => q.EuclideanDistanceSquared(mob.Position));
            if (!minion.CanReach(target, 1))
            {
                ItemComponents.Relocate(minion, teleportDest);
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
        s.PresentationEvents.Publish(new SplashVisualEvent(dest, "#BA62FA", 12));
        return true;
    }

    private static bool CanReachSummonSite(LevelMap map, GridPoint start, GridPoint goal)
    {
        if (start == goal) return true;
        var visited = new HashSet<GridPoint> { start };
        var queue = new Queue<(GridPoint Pos, int Dist)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (cur, dist) = queue.Dequeue();
            if (dist >= 12) continue;
            foreach (var next in cur.Neighbors8())
            {
                if (!map.Contains(next) || !map.IsPassable(next) || map.Sealed(next) || !visited.Add(next))
                    continue;
                if (next == goal) return true;
                queue.Enqueue((next, dist + 1));
            }
        }
        return false;
    }
}
