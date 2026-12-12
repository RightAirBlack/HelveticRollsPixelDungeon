using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;

namespace HelveticRolls.Core.Behaviors;

public interface IEnchantmentBehavior
{
    int OnProc(ItemInstance gear, Character attacker, Character target, int damage, string attackKind, JsonElement parameters);
}

internal static class EnchantmentBehaviors
{
    internal static int Trigger(GameSession session, ItemInstance? gear, Character attacker, Character target,
        int damage, string attackKind, bool armor)
    {
        if (gear?.EnchantmentId is not {} id || !session.Database.Enchantments.TryGet(id, out var enchant)
            || !(armor
                ? enchant.Kind is EnchantmentKinds.ArmorGlyph or EnchantmentKinds.ArmorCurse
                : enchant.Kind is EnchantmentKinds.WeaponEnchant or EnchantmentKinds.WeaponCurse)) return damage;
        IEnumerable<BehaviorBinding> bindings = enchant.Behaviors.Count == 0
            ? [new(id.Split(':')[^1])] : enchant.Behaviors;
        var effects = bindings.Where(b => (b.Trigger == null || b.Trigger == BehaviorTriggers.Proc
                || b.Trigger == (armor ? BehaviorTriggers.Damaged : BehaviorTriggers.Hit))
            && b.BehaviorId switch
            {
                BehaviorIds.Brimstone => attackKind is "fire" or "burning" or BaseBuffIds.Burning,
                BehaviorIds.AntiMagic => attackKind is "magic" or "wand" or "lightning" or "frost" or "light",
                _ => true
            }).ToArray();
        if (effects.Length == 0) return damage;
        var owner = armor ? target : attacker;
        double multiplier = owner is Hero hero ? 1 + hero.Inventory.AllEquipped.Values
            .Where(i => i.Def.Tags.Contains(DefTags.ArcanaRing)
                || i.Def.Id is BaseItemIds.RingArcana or BaseItemIds.RingOfArcana or BaseItemIds.RingLuck or BaseItemIds.RingOfLuck)
            .Sum(i => 0.25 * Math.Max(1, 1 + i.UpgradeLevel)) : 1;
        if (!session.Random.Chance(Math.Clamp(enchant.ProcChance * multiplier, 0, 1))) return damage;
        session.Events.Publish(new EnchantmentTriggeredEvent(attacker.Id, target.Id, id, enchant.Kind));
        foreach (var effect in effects)
        {
            void Buff(Character recipient, string defaultId)
            {
                string buffId = effect.Params is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty(BehaviorParameters.BuffId, out var configured)
                    ? configured.GetString() ?? defaultId : defaultId;
                int? duration = effect.Params is { ValueKind: JsonValueKind.Object } args && args.TryGetProperty(BehaviorParameters.Duration, out var turns)
                    ? turns.GetInt32() : null;
                recipient.ApplyBuff(buffId, duration);
            }
            switch (effect.BehaviorId)
            {
                case BehaviorIds.Blazing: Buff(target, BaseBuffIds.Burning); break;
                case BehaviorIds.Chilling: Buff(target, BaseBuffIds.Chilled); break;
                case BehaviorIds.Shocking:
                    foreach (var mob in session.Mobs.Where(m => m != target && m.Position.ChebyshevDistance(target.Position) <= 1).ToArray())
                        mob.Damage(Math.Max(1, damage / 2), "lightning", attacker);
                    break;
                case BehaviorIds.Vampiric: attacker.Heal(Math.Max(1, damage / 2), id); break;
                case BehaviorIds.Grim: damage *= 2; break;
                case BehaviorIds.Elastic:
                    var delta = target.Position - attacker.Position;
                    var pos = target.Position + new GridPoint(Math.Sign(delta.X), Math.Sign(delta.Y));
                    if (session.Map.Contains(pos) && session.Map.IsPassable(pos)) ItemBehaviors.Relocate(target, pos);
                    break;
                case BehaviorIds.Lucky:
                    if (damage >= target.Hp && target is Mob { Def.LootTableId: {} loot })
                        session.RollLoot(loot, target.Position);
                    break;
                case BehaviorIds.Annoying:
                    foreach (var mob in session.Mobs)
                    {
                        mob.State = MobState.Hunting;
                        mob.LastKnownHero = session.Hero.Position;
                    }
                    break;
                case BehaviorIds.Sacrificial: Buff(attacker, BaseBuffIds.Bleeding); break;
                case BehaviorIds.Polarized: damage = session.Random.Chance(0.5) ? 0 : damage * 2; break;
                case BehaviorIds.Brimstone:
                    damage = 0;
                    Buff(target, BaseBuffIds.Shield);
                    break;
                case BehaviorIds.Camouflage: Buff(target, BaseBuffIds.Invisibility); break;
                case BehaviorIds.Viscosity:
                    int deferred = damage / 2;
                    if (deferred > 0)
                    {
                        int pending = target.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.DeferredDamage)?.Remaining ?? 0;
                        target.ApplyBuff(BaseBuffIds.DeferredDamage, deferred + pending);
                    }
                    damage -= deferred;
                    break;
                case BehaviorIds.Thorns:
                    if (attacker == target) break;
                    attacker.Damage(Math.Max(1, damage / 3), id, target);
                    Buff(attacker, BaseBuffIds.Bleeding);
                    break;
                case BehaviorIds.AntiMagic: damage /= 2; break;
                case BehaviorIds.Swiftness: Buff(target, BaseBuffIds.Haste); break;
                case BehaviorIds.Metabolism when target is Hero wearer: wearer.ChangeHunger(-10); break;
                case BehaviorIds.Displacement:
                    var cells = target.FieldOfView.Where(q => session.Map.IsPassable(q) && session.Map.BlockingActorAt(q) == null)
                        .OrderBy(q => q.Y).ThenBy(q => q.X).ToArray();
                    if (cells.Length > 0) ItemBehaviors.Relocate(target, cells[session.Random.NextInt(cells.Length)]);
                    break;
                case BehaviorIds.Stench: session.SeedBlob(BaseBlobIds.ToxicGas, target.Position, 10); break;
                default:
                    if (enchant.Behaviors.Count > 0)
                        damage = session.Behaviors.Resolve<IEnchantmentBehavior>(effect.BehaviorId)
                            .OnProc(gear, attacker, target, damage, attackKind, effect.Params.GetValueOrDefault());
                    break;
            }
        }
        return damage;
    }
}
