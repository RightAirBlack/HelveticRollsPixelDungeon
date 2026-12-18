using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Components;

/// <summary>
/// 统一事件驱动附魔组件：
/// 穿戴装备时通过 EnchantmentDef 的 ComponentHost 自动绑定到宿主角色 ID，
/// 在 <see cref="GameplayEventIds.Damage"/> Before 阶段按武器（Attacker）或护甲（Target）角色结算触发。
/// </summary>
internal sealed class EnchantmentProcComponent(string effectId, bool isArmor) : IGameplayComponent
{
    public IReadOnlyList<ComponentEventSubscription> EventSubscriptions { get; } =
        [new(GameplayEventIds.Damage, EventPhases.Before, isArmor ? EventRoles.Target : EventRoles.Attacker,
            isArmor ? EventPriority.Late + 10 : EventPriority.Late)];

    public void OnEvent(ComponentEventContext context)
    {
        if (context.Event is not DamageEvent dmg || dmg.Cancelled || dmg.Damage <= 0) return;
        if (context.Host.Def is not EnchantmentDef enchant) return;

        if (isArmor)
        {
            if (enchant.Kind is not (EnchantmentKinds.ArmorGlyph or EnchantmentKinds.ArmorCurse)) return;
            if (!IsArmorTriggerAllowed(effectId, dmg.DamageType)) return;
        }
        else
        {
            if (enchant.Kind is not (EnchantmentKinds.WeaponEnchant or EnchantmentKinds.WeaponCurse)) return;
            if (dmg.DamageType != "melee") return;
        }

        var session = context.Session;
        var attacker = string.IsNullOrEmpty(dmg.AttackerId) ? null : session.FindCharacter(dmg.AttackerId);
        var target = session.FindCharacter(dmg.TargetId);
        if (target == null) return;
        attacker ??= target;

        var owner = isArmor ? target : attacker;
        double multiplier = owner is Hero hero ? 1 + hero.Inventory.AllEquipped.Values
            .Where(i => i.Def.Tags.Contains(DefTags.ArcanaRing)
                || i.Def.Id is BaseItemIds.RingArcana or BaseItemIds.RingOfArcana or BaseItemIds.RingLuck or BaseItemIds.RingOfLuck)
            .Sum(i => 0.25 * Math.Max(1, 1 + i.UpgradeLevel)) : 1;

        if (!session.Random.Chance(Math.Clamp(enchant.ProcChance * multiplier, 0, 1))) return;

        session.GameplayEvents.Publish(new EnchantmentTriggeredEvent(attacker.Id, target.Id, enchant.Id, enchant.Kind));
        dmg.Damage = Math.Max(0, ApplyEffect(session, context.Config, attacker, target, dmg.Damage, enchant.Id));
    }

    private static bool IsArmorTriggerAllowed(string id, string kind) => id switch
    {
        ComponentIds.Brimstone => kind is "fire" or "burning" or BaseBuffIds.Burning,
        ComponentIds.AntiMagic => kind is "magic" or "wand" or "lightning" or "frost" or "light",
        _ => kind is "melee" or "throw" or "gun" or "pumped_up" or "magic" or "wand" or "lightning" or "fire" or "burning" or BaseBuffIds.Burning or "frost" or "light"
    };

    private int ApplyEffect(GameSession session, JsonElement p, Character attacker, Character target, int damage, string enchantId)
    {
        void Buff(Character recipient, string defaultId)
        {
            string buffId = p.TryGetString(BehaviorParameters.BuffId, defaultId)!;
            int? duration = p.ValueKind == JsonValueKind.Object && p.TryGetProperty(BehaviorParameters.Duration, out var turns)
                && turns.TryGetInt32(out int d) ? d : null;
            recipient.ApplyBuff(buffId, duration);
        }

        switch (effectId)
        {
            case ComponentIds.Blazing: Buff(target, BaseBuffIds.Burning); break;
            case ComponentIds.Chilling: Buff(target, BaseBuffIds.Chilled); break;
            case ComponentIds.Shocking:
                foreach (var mob in session.Mobs.Where(m => m != target && m.Position.ChebyshevDistance(target.Position) <= 1).ToArray())
                    mob.Damage(Math.Max(1, damage / 2), "lightning", attacker);
                break;
            case ComponentIds.Vampiric: attacker.Heal(Math.Max(1, damage / 2), enchantId); break;
            case ComponentIds.Grim: damage *= 2; break;
            case ComponentIds.Elastic:
                var delta = target.Position - attacker.Position;
                var pos = target.Position + new GridPoint(Math.Sign(delta.X), Math.Sign(delta.Y));
                if (session.Map.Contains(pos) && session.Map.IsPassable(pos)) ItemComponents.Relocate(target, pos);
                break;
            case ComponentIds.Lucky:
                if (damage >= target.Hp && target is Mob { Def.LootTableId: { } loot })
                    session.RollLoot(loot, target.Position);
                break;
            case ComponentIds.Annoying:
                foreach (var mob in session.Mobs)
                    if (mob.Faction == Faction.Enemy) mob.Beckon(session.Hero.Position);
                break;
            case ComponentIds.Sacrificial: Buff(attacker, BaseBuffIds.Bleeding); break;
            case ComponentIds.Polarized: damage = session.Random.Chance(0.5) ? 0 : damage * 2; break;
            case ComponentIds.Brimstone:
                damage = 0;
                Buff(target, BaseBuffIds.Shield);
                break;
            case ComponentIds.Camouflage: Buff(target, BaseBuffIds.Invisibility); break;
            case ComponentIds.Viscosity:
                int deferred = damage / 2;
                if (deferred > 0)
                {
                    int pending = target.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.DeferredDamage)?.Remaining ?? 0;
                    target.ApplyBuff(BaseBuffIds.DeferredDamage, deferred + pending);
                }
                damage -= deferred;
                break;
            case ComponentIds.Thorns:
                if (attacker == target) break;
                attacker.Damage(Math.Max(1, damage / 3), enchantId, target);
                Buff(attacker, BaseBuffIds.Bleeding);
                break;
            case ComponentIds.AntiMagic: damage /= 2; break;
            case ComponentIds.Swiftness: Buff(target, BaseBuffIds.Haste); break;
            case ComponentIds.Metabolism when target is Hero wearer: wearer.ChangeHunger(-10); break;
            case ComponentIds.Displacement:
                var cells = target.FieldOfView.Where(q => session.Map.IsPassable(q) && session.Map.BlockingActorAt(q) == null)
                    .OrderBy(q => q.Y).ThenBy(q => q.X).ToArray();
                if (cells.Length > 0) ItemComponents.Relocate(target, cells[session.Random.NextInt(cells.Length)]);
                break;
            case ComponentIds.Stench: session.SeedBlob(BaseBlobIds.ToxicGas, target.Position, 10); break;
        }
        return damage;
    }
}
