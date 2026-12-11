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
            || !(armor ? enchant.Kind is "armor_glyph" or "armor_curse" : enchant.Kind is "weapon_enchant" or "weapon_curse")) return damage;
        IEnumerable<BehaviorBinding> bindings = enchant.Behaviors.Count == 0
            ? [new(id.Split(':')[^1])] : enchant.Behaviors;
        var effects = bindings.Where(b => (b.Trigger == null || b.Trigger == "proc" || b.Trigger == (armor ? "damaged" : "hit"))
            && b.BehaviorId switch
            {
                "brimstone" => attackKind is "fire" or "burning" or "base:burning",
                "anti_magic" => attackKind is "magic" or "wand" or "lightning" or "frost" or "light",
                _ => true
            }).ToArray();
        if (effects.Length == 0) return damage;
        var owner = armor ? target : attacker;
        double multiplier = owner is Hero hero ? 1 + hero.Inventory.AllEquipped.Values
            .Where(i => i.Definition.Tags.Contains("arcana_ring") || i.Definition.Id is "base:ring_arcana" or "base:ring_of_arcana" or "base:ring_luck" or "base:ring_of_luck")
            .Sum(i => 0.25 * Math.Max(1, 1 + i.UpgradeLevel)) : 1;
        if (!session.Random.Chance(Math.Clamp(enchant.ProcChance * multiplier, 0, 1))) return damage;
        session.Events.Publish(new EnchantmentTriggeredEvent(attacker.Id, target.Id, id, enchant.Kind));
        foreach (var effect in effects)
        {
            void Buff(Character recipient, string defaultId)
            {
                string buffId = effect.Params is { ValueKind: JsonValueKind.Object } p && p.TryGetProperty("buff_id", out var configured)
                    ? configured.GetString() ?? defaultId : defaultId;
                int? duration = effect.Params is { ValueKind: JsonValueKind.Object } args && args.TryGetProperty("duration", out var turns)
                    ? turns.GetInt32() : null;
                recipient.ApplyBuff(buffId, duration);
            }
            switch (effect.BehaviorId)
            {
                case "blazing": Buff(target, "base:burning"); break;
                case "chilling": Buff(target, "base:chilled"); break;
                case "shocking":
                    foreach (var mob in session.Mobs.Where(m => m != target && m.Position.ChebyshevDistance(target.Position) <= 1).ToArray())
                        mob.Damage(Math.Max(1, damage / 2), "lightning", attacker);
                    break;
                case "vampiric": attacker.Heal(Math.Max(1, damage / 2), id); break;
                case "grim": damage *= 2; break;
                case "elastic":
                    var delta = target.Position - attacker.Position;
                    var pos = target.Position + new GridPoint(Math.Sign(delta.X), Math.Sign(delta.Y));
                    if (session.Map.Contains(pos) && session.Map.IsPassable(pos)) ItemBehaviors.Relocate(target, pos);
                    break;
                case "lucky":
                    if (damage >= target.Hp && target is Mob { Template.LootTableId: {} loot })
                        session.RollLoot(loot, target.Position);
                    break;
                case "annoying":
                    foreach (var mob in session.Mobs)
                    {
                        mob.State = MobState.Hunting;
                        mob.LastKnownHero = session.Hero.Position;
                    }
                    break;
                case "sacrificial": Buff(attacker, "base:bleeding"); break;
                case "polarized": damage = session.Random.Chance(0.5) ? 0 : damage * 2; break;
                case "brimstone":
                    damage = 0;
                    Buff(target, "base:shield");
                    break;
                case "camouflage": Buff(target, "base:invisibility"); break;
                case "viscosity":
                    int deferred = damage / 2;
                    if (deferred > 0)
                    {
                        int pending = target.Buffs.FirstOrDefault(b => b.Definition.Id == "base:deferred_damage")?.Remaining ?? 0;
                        target.ApplyBuff("base:deferred_damage", deferred + pending);
                    }
                    damage -= deferred;
                    break;
                case "thorns":
                    if (attacker == target) break;
                    attacker.Damage(Math.Max(1, damage / 3), id, target);
                    Buff(attacker, "base:bleeding");
                    break;
                case "anti_magic": damage /= 2; break;
                case "swiftness": Buff(target, "base:haste"); break;
                case "metabolism" when target is Hero wearer: wearer.ChangeHunger(-10); break;
                case "displacement":
                    var cells = target.FieldOfView.Where(q => session.Map.IsPassable(q) && session.Map.BlockingActorAt(q) == null)
                        .OrderBy(q => q.Y).ThenBy(q => q.X).ToArray();
                    if (cells.Length > 0) ItemBehaviors.Relocate(target, cells[session.Random.NextInt(cells.Length)]);
                    break;
                case "stench": session.SeedBlob("base:toxic_gas", target.Position, 10); break;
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
