using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Scripting;

namespace HelveticRolls.Core.Combat;

public sealed class CombatResolver(GameSession session, IScriptHookDispatcher? scriptHooks = null)
{
    internal int? FinalDamage(Character? attacker, Character target, int amount, string kind)
    {
        var dispatcher = scriptHooks ?? session.ScriptHooks;
        if (dispatcher is NullScriptHookDispatcher) return Math.Min(target.Hp, amount);
        var ids = session.ScriptEntities;
        var ctx = new DamageInterceptDto(attacker == null ? 0 : ids.ActorId(attacker.Id),
            ids.ActorId(target.Id), amount, kind);
        dispatcher.DispatchBeforeDamage(ctx);
        return ctx.Cancelled || !target.IsAlive ? null : Math.Clamp(ctx.Damage, 0, target.Hp);
    }

    private ItemInstance? Gear(Character actor, EquipmentSlot slot) => (actor as Hero)?.Inventory.Equipped(slot);

    internal bool CanSurprise(Character attacker, Character target) =>
        attacker is Hero && target is Mob mob && (
            attacker.HasTag("invisible")
            || mob.State == MobState.Sleeping
            || mob.DoorAmbush
            || !mob.SeesHero
            || (mob.FieldOfView.Count > 0 && !mob.FieldOfView.Contains(attacker.Position)));

    private static void AlertTarget(Mob mob, GridPoint attackerPos)
    {
        mob.DoorAmbush = false;
        mob.SeesHero = true;
        mob.State = MobState.Hunting;
        mob.LastKnownHero = attackerPos;
    }

    internal double Melee(Character attacker, Character target)
    {
        var weapon = Gear(attacker, EquipmentSlot.Weapon);
        int strength = (int)attacker.Stat("strength");
        int excess = weapon == null ? 0 : strength - weapon.Definition.StrengthRequirement;
        // 每缺一点力量都按装备参数放大耗时、缩减有效命中。伏击跳过命中抽样，仍结算护甲。
        // 普通命中率为 accuracy / (accuracy + evasion)，双方均为零时视为未命中。
        double factor = weapon?.Definition.BaseValues.GetValueOrDefault("understrength_factor", 1) ?? 1;
        double penalty = Math.Pow(factor, Math.Max(0, -excess));
        double accuracy = attacker.Stat("accuracy") / penalty;
        double evasion = target.Stat("evasion");
        var targetArmor = Gear(target, EquipmentSlot.Armor);
        if (targetArmor?.Augment == "evasion") evasion *= 1.25;
        else if (targetArmor?.Augment == "defense") evasion *= 0.80;

        double atkSpeed = attacker.Stat("attack_speed");
        if (weapon?.Augment == "speed") atkSpeed *= 1.45;
        else if (weapon?.Augment == "damage") atkSpeed *= 0.65;

        double cost = penalty / Math.Max(0.1, atkSpeed);
        bool surprise = CanSurprise(attacker, target);
        if (target is Mob alerted)
            AlertTarget(alerted, attacker.Position);

        if (!surprise && (accuracy + evasion == 0 || !session.Random.Chance(accuracy / (accuracy + evasion))))
        {
            session.Events.Publish(new CombatEvent(attacker.Id, target.Id, false, false, 0, "combat.miss", "melee"));
            return cost;
        }

        int damage = Roll(attacker, weapon, "attack", surprise);
        if (weapon?.Augment == "damage") damage = (int)Math.Round(damage * 1.40);
        else if (weapon?.Augment == "speed") damage = (int)Math.Round(damage * 0.72);
        if (excess > 0) damage += session.Random.NextInt(excess + 1);
        Strike(attacker, target, damage, "melee", surprise, weapon: weapon);
        return cost;
    }

    internal void Ranged(Character attacker, Character target, int minDamage, int maxDamage, int upgradeLevel = 0, string kind = "throw", ItemInstance? weapon = null)
    {
        bool surprise = CanSurprise(attacker, target);
        double accuracy = attacker.Stat("accuracy");
        if (kind == "gun" && attacker.Position.ChebyshevDistance(target.Position) == 1) accuracy *= 1.75;
        double evasion = target.Stat("evasion");
        if (target is Mob alerted)
            AlertTarget(alerted, attacker.Position);

        if (!surprise && (accuracy + evasion == 0 || !session.Random.Chance(accuracy / (accuracy + evasion))))
        {
            session.Events.Publish(new CombatEvent(attacker.Id, target.Id, false, false, 0, "combat.miss", kind));
            return;
        }

        int lo = Math.Min(minDamage, maxDamage);
        int hi = Math.Max(minDamage, maxDamage);
        int damage = session.Random.NextInt(lo, hi + 1) + upgradeLevel;
        Strike(attacker, target, damage, kind, surprise, weapon: weapon);
    }

    private int Roll(Character actor, ItemInstance? gear, string stat, bool surprise = false)
    {
        int Bound(string bound) => (int)actor.Stat(stat + "_" + bound)
            + (int)(gear?.Definition.BaseValues.GetValueOrDefault(stat + "_" + bound) ?? 0);
        int min = Bound("min");
        int max = Math.Max(min, Bound("max"));
        if (surprise && gear != null && gear.Definition.BaseValues.TryGetValue("surprise_min_ratio", out double ratio) && ratio > 0)
            min = Math.Clamp(min + (int)Math.Round((max - min) * Math.Clamp(ratio, 0.0, 1.0)), min, max);
        return session.Random.NextInt(min, max + 1) + (gear?.UpgradeLevel ?? 0);
    }

    internal void Strike(Character attacker, Character target, int raw, string kind, bool surprise = false, string? messageKey = null, ItemInstance? weapon = null)
    {
        // 武器在闭区间抽样后加强化和超额力量奖励。防具独立抽取减伤，再叠加强化，
        // 最终伤害下限为零。仅有实际物理伤害才会触发分裂；命中附加效果单独派发。
        var armor = Gear(target, EquipmentSlot.Armor);
        int defense = Roll(target, armor, "defense");
        if (armor?.Augment == "defense") defense = (int)Math.Round(defense * 1.35);
        else if (armor?.Augment == "evasion") defense = (int)Math.Round(defense * 0.70);
        int mitigated = Math.Max(0, raw - defense);
        if (FinalDamage(attacker, target, mitigated, kind) is not int damage) return;
        if (damage > 0)
        {
            damage = EnchantmentBehaviors.Trigger(session, weapon, attacker, target, damage, kind, armor: false);
            if (damage > 0)
                damage = EnchantmentBehaviors.Trigger(session, Gear(target, EquipmentSlot.Armor), attacker, target, damage, kind, armor: true);
            damage = Math.Clamp(damage, 0, target.Hp);
        }
        string key = messageKey ?? (surprise ? "combat.surprise" : "combat.hit");
        session.Events.Publish(new CombatEvent(attacker.Id, target.Id, true, surprise, damage, key, kind));
        target.ApplyDamage(damage, kind, attacker);
        if (!target.IsAlive) return;
        if (target is Mob mob)
        {
            mob.State = MobState.Hunting;
            mob.LastKnownHero = attacker.Position;
            if (damage > 0)
                foreach (var (b, p) in session.Behaviors.Bind<IMobBehavior>(mob.Template.Behaviors, "damaged"))
                    b.OnDamaged(mob, attacker, p);
        }
        if (attacker is Mob source)
            foreach (var (b, p) in session.Behaviors.Bind<IMobBehavior>(source.Template.Behaviors, "hit"))
                b.OnHit(source, target, p);
    }
}
