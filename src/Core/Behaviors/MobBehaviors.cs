using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Behaviors;

/// <summary>睡眠状态机模块：处于 Sleeping 时等待苏醒；看见英雄或被惊醒后转为追猎并交由后续模块立即行动。</summary>
internal sealed class SleepingAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Sleeping) return false;
        if (!mob.SeesHero && !mob.Alerted) return true;

        mob.Alerted = false;
        mob.State = MobState.Hunting;
        if (mob.SeesHero)
            mob.LastKnownHero = mob.Session.Hero.Position;
        else
            mob.LastKnownHero ??= mob.Session.Hero.Position;
        return false;
    }
}

/// <summary>被动状态机模块：处于 Passive 时保持静止，不主动追击或攻击。</summary>
internal sealed class PassiveAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p) => mob.State == MobState.Passive;
}

/// <summary>低血量撤退模块（参照 SPD Fleeing + nowhereToRun）：血量低于阈值且看见敌人时拉远距离；无路可退时转为追猎迎战。</summary>
internal sealed class FleeLowHpAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        var session = mob.Session;
        var hero = session.Hero;
        if (mob.State == MobState.Fleeing && !mob.SeesHero)
        {
            mob.LastKnownHero = null;
            mob.State = MobState.Wandering;
            return false;
        }

        double fleeFraction = p.TryGetNumber("flee_fraction", 0.2);
        bool shouldFlee = mob.State == MobState.Fleeing
            || (fleeFraction > 0 && mob.Hp <= mob.MaxHp * fleeFraction);
        if (!mob.SeesHero || !shouldFlee) return false;

        var escape = mob.Position.Neighbors8()
            .Where(q => session.CanStep(mob, q)
                && q.ChebyshevDistance(hero.Position) > mob.Position.ChebyshevDistance(hero.Position))
            .OrderByDescending(q => q.EuclideanDistanceSquared(hero.Position))
            .ToArray();
        if (escape.Length > 0)
        {
            mob.State = MobState.Fleeing;
            mob.Walk(escape[0]);
            return true;
        }

        // 无路可退时按 SPD nowhereToRun 转回追猎迎战
        mob.State = MobState.Hunting;
        return false;
    }
}

/// <summary>追猎与近战模块（参照 SPD Hunting）：视野内近战或追向最后目击坐标，失去目标后退回游荡。</summary>
internal sealed class HuntingAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        var session = mob.Session;
        var hero = session.Hero;

        if (mob.SeesHero)
        {
            mob.State = MobState.Hunting;
            mob.LastKnownHero = hero.Position;
        }
        if (mob.State != MobState.Hunting) return false;

        if (mob.SeesHero && session.CanMelee(mob, hero))
        {
            mob.ActionCost = session.Combat.Melee(mob, hero);
            return true;
        }

        if (mob.LastKnownHero is { } goal)
        {
            if (goal != mob.Position)
            {
                mob.Pursue(goal);
                if (mob.Position == goal && !mob.SeesHero)
                {
                    mob.LastKnownHero = null;
                    mob.State = MobState.Wandering;
                }
                return true;
            }

            if (!mob.SeesHero)
            {
                mob.LastKnownHero = null;
                mob.State = MobState.Wandering;
                return false;
            }
        }
        else if (!mob.SeesHero)
        {
            mob.State = MobState.Wandering;
            return false;
        }

        return true;
    }
}

/// <summary>游荡模块（参照 SPD Wandering）：处于 Wandering 时向随机可通行邻格移动，并消耗本回合。</summary>
internal sealed class WanderingAi : IMobBehavior
{
    public bool TakeTurn(Mob mob, JsonElement p)
    {
        if (mob.State != MobState.Wandering) return false;
        var session = mob.Session;
        var steps = mob.Position.Neighbors8().Where(q => session.CanStep(mob, q)).ToArray();
        if (steps.Length > 0)
            mob.Walk(steps[session.Random.NextInt(steps.Length)]);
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
            int amount = p.TryGetInt("water_heal", p.TryGetInt("amount", 1));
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
        var hero = session.Hero;
        int radius = p.Int("radius");

        if (mob.ChargeRemaining > 0)
        {
            if (--mob.ChargeRemaining == 0)
            {
                bool hits = mob.Position.ChebyshevDistance(hero.Position) <= radius && mob.FieldOfView.Contains(hero.Position);
                if (hits)
                    session.Combat.Strike(mob, hero, session.Random.NextInt(p.Int("min"), p.Int("max") + 1),
                        "pumped_up", messageKey: "boss.stomp");
                else
                    session.Events.Publish(new CombatEvent(mob.Id, hero.Id, false, false, 0, "boss.evaded", "pumped_up"));
                mob.ChargeCooldown = p.Int("cooldown");
            }
            return true;
        }

        if (mob.ChargeCooldown > 0) mob.ChargeCooldown--;
        else if (mob.SeesHero && mob.Position.ChebyshevDistance(hero.Position) <= radius)
        {
            mob.ChargeRemaining = p.Int("charge_turns");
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

/// <summary>兼容旧配置或旧 Mod 的组合常规 AI（等价于顺序组合 ai_sleeping -> ai_passive -> ai_flee_low_hp -> ai_hunting -> ai_wandering）。</summary>
internal sealed class StandardAi : IMobBehavior
{
    private static readonly IMobBehavior[] Chain =
    [
        new SleepingAi(),
        new PassiveAi(),
        new FleeLowHpAi(),
        new HuntingAi(),
        new WanderingAi()
    ];

    public bool TakeTurn(Mob mob, JsonElement p)
    {
        foreach (var stage in Chain)
            if (stage.TakeTurn(mob, p)) return true;
        return true;
    }
}

internal sealed class InflictBuff : IMobBehavior
{
    public void OnHit(Mob mob, Character target, JsonElement p)
    {
        if (mob.Session.Random.Chance(p.Number("chance"))) target.ApplyBuff(p.Text("buff_id"));
    }
}

internal sealed class SplitOnHit : IMobBehavior
{
    public void OnDamaged(Mob mob, Character attacker, JsonElement p)
    {
        if (mob.Hp < p.Int("min_hp") || !mob.Session.Random.Chance(p.Number("chance"))) return;
        var cells = mob.Position.Neighbors8().Where(q => mob.Session.CanStep(mob, q)
            && mob.Map![q].IsPassable()).ToArray();
        if (cells.Length == 0) return;
        var child = mob.Session.SpawnMob(mob.Template.Id, cells[mob.Session.Random.NextInt(cells.Length)]);
        child.GivesRewards = false;
        child.State = MobState.Hunting;
        child.LastKnownHero = attacker.Position;
        child.Postpone(1);
        int half = mob.Hp / 2;
        child.Stats.SetBase("base:max_hp", half);
        child.Stats.SetBase("base:hp", half);
        mob.Stats.SetBase("base:hp", mob.Hp - half);
    }
}

/// <summary>兼容旧配置的粘咕 Boss AI（水疗 + 蓄力 + 死亡开梯）。</summary>
internal sealed class GooBoss : IMobBehavior
{
    private static readonly WaterHealAi Heal = new();
    private static readonly GooPumpChargeAi Charge = new();
    private static readonly UnlockExitOnDeath Unlock = new();

    public bool TakeTurn(Mob mob, JsonElement p)
    {
        Heal.TakeTurn(mob, p);
        return Charge.TakeTurn(mob, p);
    }

    public void OnDeath(Mob mob, JsonElement p) => Unlock.OnDeath(mob, p);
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
