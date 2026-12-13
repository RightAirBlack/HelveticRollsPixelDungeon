using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Behaviors;

internal sealed class WashableDamageOverTime : IBuffBehavior
{
    // 入水时立即洗掉渗液，水中的攻击即使附着渗液也会在同一动作清洗，先于下一次扣血。
    public void OnTerrain(Character owner, Buff buff, TerrainType terrain, JsonElement p)
    {
        if (terrain.IsWater()) owner.RemoveBuff(buff);
    }
    public void Tick(Character owner, Buff buff, JsonElement p) => owner.Damage(p.Int(BehaviorParameters.Damage), buff.Def.Id);
}

internal sealed class Bleeding : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p) =>
        owner.Damage(Math.Max(0, p.Int(BehaviorParameters.Initial) - (buff.Age - 1) * p.Int(BehaviorParameters.Decay)), buff.Def.Id);
}

internal sealed class Poison : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p) => owner.Damage(p.Int(BehaviorParameters.Damage), buff.Def.Id);
}

internal sealed class EnforcedSleep : IBuffBehavior
{
    public void Apply(Character owner, Buff buff, JsonElement p) => owner.Postpone(buff.Remaining);
    public void Tick(Character owner, Buff buff, JsonElement p) => owner.Postpone(buff.Remaining);
}

/// <summary>恐惧只切换状态。移动由怪物回合结算，避免 Buff 独立计时带来额外步数。</summary>
internal sealed class Frighten : IBuffBehavior
{
    public void Apply(Character owner, Buff buff, JsonElement p)
    {
        if (owner is not Mob { State: not MobState.Passive } mob) return;
        mob.State = MobState.Fleeing;
        mob.ChargeRemaining = 0;
        if (mob.Faction == Faction.Enemy)
        {
            mob.CurrentTarget = mob.Session.Hero;
            mob.LastKnownTarget = mob.Session.Hero.Position;
        }
    }

    public void Remove(Character owner, Buff buff, JsonElement p)
    {
        if (owner is not Mob { State: MobState.Fleeing, IsAlive: true } mob || mob.Afraid) return;
        mob.RefreshVision();
        if (mob.VisibleTarget is { } target) mob.StartHunting(target, target.Position);
        else mob.LoseTarget();
    }
}

internal sealed class SenseMobs : IBuffBehavior
{
    public void Apply(Character owner, Buff buff, JsonElement p) => Reveal(owner);
    public void Tick(Character owner, Buff buff, JsonElement p) => Reveal(owner);

    private static void Reveal(Character owner)
    {
        if (owner is not Hero) return;
        var map = owner.Session.Map;
        foreach (var mob in owner.Session.Mobs) map.Explored[map.Index(mob.Position)] = true;
    }
}

internal sealed class Apparition : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p)
    {
        if (buff.Remaining == 1) owner.Damage(owner.Hp, buff.Def.Id);
    }
}

internal sealed class Starvation : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p)
    {
        if (buff.Age % p.Int(BehaviorParameters.Interval) == 0) owner.Damage(p.Int(BehaviorParameters.Damage), buff.Def.Id);
    }
}

internal sealed class Regeneration : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p)
    {
        if (buff.Age % p.Int(BehaviorParameters.Interval) == 0 && !owner.HasTag(p.Text(BehaviorParameters.BlockedByTag)))
        {
            int bonus = owner is Hero hero ? hero.Inventory.AllEquipped.Values
                .Where(i => i.Def.Behaviors.Any(b => b.BehaviorId == BehaviorIds.ChalicePrick)).Sum(i => i.UpgradeLevel) : 0;
            owner.Heal(p.Int(BehaviorParameters.Amount) + bonus, buff.Def.Id);
        }
    }
}

internal sealed class DeferredDamage : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p) => owner.Damage(1, buff.Def.Id);
}

internal sealed class FrozenBuff : IBuffBehavior
{
    public void Apply(Character owner, Buff buff, JsonElement p)
    {
        if (owner.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Burning) is { } burn)
            owner.RemoveBuff(burn);
        owner.Postpone(buff.Remaining);
    }

    public void Tick(Character owner, Buff buff, JsonElement p) => owner.Postpone(buff.Remaining);
}

internal sealed class DrowsyBuff : IBuffBehavior
{
    public void Remove(Character owner, Buff buff, JsonElement p)
    {
        if (!owner.IsAlive) return;
        int sleepTurns = p.TryGetProperty(BehaviorParameters.SleepDuration, out var el) && el.TryGetInt32(out int v) ? v : 8;
        if (owner.Session.Database.Buffs.TryGet(BaseBuffIds.Sleep, out _))
            owner.ApplyBuff(BaseBuffIds.Sleep, sleepTurns);
    }
}

internal sealed class WellFedBuff : IBuffBehavior
{
    public void Tick(Character owner, Buff buff, JsonElement p)
    {
        int interval = p.TryGetProperty(BehaviorParameters.HealInterval, out var el) && el.TryGetInt32(out int v) ? Math.Max(1, v) : 18;
        if (buff.Age > 0 && buff.Age % interval == 0)
            owner.Heal(1, buff.Def.Id);
    }
}
