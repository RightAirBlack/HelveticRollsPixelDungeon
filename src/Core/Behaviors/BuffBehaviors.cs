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

internal sealed class Frighten : IBuffBehavior
{
    public void Apply(Character owner, Buff buff, JsonElement p) => owner.Postpone(buff.Remaining);
    public void Tick(Character owner, Buff buff, JsonElement p) => Retreat(owner, buff.Remaining);

    private static void Retreat(Character owner, int turns)
    {
        if (owner is not Mob mob) return;
        var hero = mob.Session.Hero.Position;
        var choices = mob.Position.Neighbors8().Where(q => mob.Session.CanStep(mob, q)
            && q.ChebyshevDistance(hero) > mob.Position.ChebyshevDistance(hero)).OrderByDescending(q => q.EuclideanDistanceSquared(hero));
        foreach (var q in choices.Take(1)) mob.Walk(q);
        mob.State = MobState.Fleeing;
        mob.Postpone(turns);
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
        if (buff.Remaining == 1)
        {
            owner.Damage(owner.Hp, buff.Def.Id);
            return;
        }
        if (owner.Def.Id == BaseActorIds.MirrorImage)
        {
            var foe = owner.Session.Mobs.FirstOrDefault(m => !m.Def.Tags.Contains(DefTags.Summoned)
                && m.Position.ChebyshevDistance(owner.Position) <= 1);
            if (foe == null) return;

            var heroWeapon = owner.Session.Hero.Inventory.Equipped(Items.EquipmentSlot.Weapon);
            int min = heroWeapon != null ? (int)heroWeapon.Def.BaseValues.GetValueOrDefault(ItemValueKeys.AttackMin, 1) : 1;
            int max = heroWeapon != null ? (int)heroWeapon.Def.BaseValues.GetValueOrDefault(ItemValueKeys.AttackMax, 4) : 4;
            int raw = owner.Session.Random.NextInt(Math.Min(min, max), Math.Max(min, max) + 1) + (heroWeapon?.UpgradeLevel ?? 0);
            owner.Session.Combat.Strike(owner, foe, raw, "melee", surprise: false, weapon: heroWeapon);
        }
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
