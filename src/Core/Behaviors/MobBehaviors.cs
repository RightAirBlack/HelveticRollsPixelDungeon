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
        if (!mob.Notices(1) && !mob.Alerted) return true;

        if (mob.VisibleTarget != null || mob.Alerted && mob.LastKnownTarget != null) mob.Notice();
        else mob.State = MobState.Wandering;
        mob.Alerted = false;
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
            mob.State = MobState.Hunting;
            mob.LastKnownTarget = attacker.Position;
            return false;
        }
        return true;
    }
}

internal sealed class FleeingAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        bool afraid = mob.HasTag(DefTags.Terror) || mob.HasTag(DefTags.Terrified) || mob.HasTag(DefTags.Dread);
        bool lowHp = mob.Hp <= mob.MaxHp * p.TryGetNumber(BehaviorParameters.FleeFraction, 0);
        if (mob.State != MobState.Fleeing && !afraid && !(lowHp && mob.VisibleTarget != null))
            return false;

        var enemy = mob.VisibleTarget;
        bool inSight = enemy != null;
        if (enemy != null) mob.LastKnownTarget = enemy.Position;
        if (mob.LastKnownTarget is not { } threat)
        {
            if (mob.State == MobState.Fleeing) mob.State = MobState.Wandering;
            return afraid;
        }
        mob.State = MobState.Fleeing;
        int distance = Math.Max(1, (int)mob.Position.ChebyshevDistance(threat));
        if (!inSight && 1 + mob.Session.Random.NextInt(distance) >= 6)
        {
            mob.LastKnownTarget = null;
            mob.State = MobState.Wandering;
            return true;
        }
        if (mob.GetFurther(threat) || afraid) return true;
        mob.State = inSight ? MobState.Hunting : MobState.Wandering;
        return false;
    }
}

internal sealed class HuntingAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Hunting) return false;
        if (mob.VisibleTarget is { } target)
        {
            mob.LastKnownTarget = target.Position;
            if (mob.Position.ChebyshevDistance(target.Position) <= p.TryGetInt(BehaviorParameters.AttackRange, 1))
                mob.ActionCost = mob.Session.Combat.Melee(mob, target);
            else
                mob.GetCloser(target.Position);
            return true;
        }
        if (mob.LastKnownTarget is { } goal && mob.GetCloser(goal) && mob.Position != goal) return true;
        mob.LastKnownTarget = null;
        mob.State = MobState.Wandering;
        return true;
    }
}

internal sealed class WanderingAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Wandering) return false;
        if (mob.Notices(0.5))
        {
            mob.Notice();
            mob.Alerted = false;
            return false;
        }

        mob.Alerted = false;
        if (mob.WanderTarget == mob.Position) mob.WanderTarget = null;
        mob.WanderTarget ??= mob.ChooseWanderTarget();
        if (mob.WanderTarget is { } goal && !mob.GetCloser(goal)) mob.WanderTarget = null;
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

/// <summary>粘咕泵气蓄力重击模块：在近程范围触发两回合蓄力预警与范围重击。</summary>
internal sealed class GooPumpChargeAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        var session = mob.Session;
        var target = mob.CurrentTarget;
        int radius = p.Int(BehaviorParameters.Radius);

        if (mob.ChargeRemaining > 0)
        {
            if (--mob.ChargeRemaining == 0)
            {
                bool hits = target != null && mob.CanSee(target) && mob.Position.ChebyshevDistance(target.Position) <= radius;
                if (hits)
                    session.Combat.Strike(mob, target!, session.Random.NextInt(p.Int(BehaviorParameters.Min), p.Int(BehaviorParameters.Max) + 1),
                        "pumped_up", messageKey: "boss.stomp");
                else if (target != null)
                    session.Events.Publish(new CombatEvent(mob.Id, target.Id, false, false, 0, "boss.evaded", "pumped_up"));
                mob.ChargeCooldown = p.Int(BehaviorParameters.Cooldown);
            }
            return true;
        }

        if (mob.ChargeCooldown > 0) mob.ChargeCooldown--;
        else if (mob.State == MobState.Hunting && target != null && mob.CanSee(target) && mob.Position.ChebyshevDistance(target.Position) <= radius)
        {
            mob.ChargeRemaining = p.Int(BehaviorParameters.ChargeTurns);
            session.Events.Publish(new BossChargeEvent(mob.Id, mob.Position, radius, mob.ChargeRemaining, "boss.charge"));
            return true;
        }

        return false;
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
