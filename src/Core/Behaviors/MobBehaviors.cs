using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Behaviors;

internal sealed class SleepingAi : IMobBehavior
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

internal sealed class PassiveAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Passive) return false;
        if (mob.RecentlyAttackedBy is { IsAlive: true } attacker && p.ValueKind == JsonValueKind.Object
            && p.TryGetProperty(BehaviorParameters.WakeOnDamage, out var wake) && wake.GetBoolean())
        {
            mob.StartHunting(attacker, mob.LastKnownTarget ?? attacker.Position);
            return false;
        }
        return true;
    }
}

internal sealed class FleeingAi : IMobBehavior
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

internal sealed class HuntingAi : IMobBehavior
{
    /// <summary>只向已知位置追击。遭遇阻挡时至多改选一次，避免多个不可达目标之间递归切换。</summary>
    /// <param name="mob">正在追猎的怪物。</param>
    /// <param name="p">本次追猎行为的参数。</param>
    /// <returns>本行为是否消耗本次行动。</returns>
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

internal sealed class WanderingAi : IMobBehavior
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
internal sealed class WaterHealAi : IMobBehavior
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
internal sealed class GooPumpChargeAi : IMobBehavior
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
                    session.Events.Publish(new CombatEvent(mob.Id, escaped.Id, false, false, 0, "boss.evaded", "pumped_up"));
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
        session.Events.Publish(new BossChargeEvent(mob.Id, mob.Position, radius, mob.ChargeRemaining, "boss.charge"));
        return true;
    }
}

/// <summary>首领死亡时结算击败事件，出口锁保留到玩家实际使用骷髅钥匙。</summary>
internal sealed class DropExitKey : IMobBehavior
{
    public void OnDeath(Mob mob, JsonElement p)
    {
        if (!mob.Map!.IsExitLocked) return;
        mob.Session.DropExitKey(mob.Position);
        mob.Session.Events.Publish(new RegionClearedEvent(mob.Map.RegionId, mob.Map.Depth));
    }
}

/// <summary>首领死亡解锁本层下行楼梯并发布通关事件。</summary>
internal sealed class UnlockExitOnDeath : IMobBehavior
{
    public void OnDeath(Mob mob, JsonElement p)
    {
        mob.Map!.IsExitLocked = false;
        mob.Session.Events.Publish(new RegionClearedEvent(mob.Map.RegionId, mob.Map.Depth));
    }
}

internal sealed class InflictBuff : IMobBehavior
{
    public void OnHit(Mob mob, Character target, JsonElement p)
    {
        if (mob.Session.Random.Chance(p.Number(BehaviorParameters.Chance))) target.ApplyBuff(p.Text(BehaviorParameters.BuffId));
    }
}

internal sealed class SplitOnHit : IMobBehavior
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

internal static class MobParameterExtensions
{
    internal static int TryGetInt(this JsonElement p, string key, int fallback) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number
            ? val.GetInt32()
            : fallback;

    internal static double TryGetNumber(this JsonElement p, string key, double fallback) =>
        p.ValueKind == JsonValueKind.Object && p.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.Number
            ? val.GetDouble()
            : fallback;
}
