using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    private bool Locked(ItemInstance item) => item.IsCursed && Hero.Inventory.EquippedSlotOf(item) != null;

    private int Equip(ItemInstance item, EquipmentSlot? slot)
    {
        if (!Hero.Inventory.Equip(item, slot)) return 0;
        _heroJustMoved = false;
        if (item.Definition.Category == "ring") RecordUse(item);
        return 1;
    }

    internal void Identify(ItemInstance item)
    {
        bool newlyKnown = IdentificationState.IdentifyType(item.Definition.Id);
        if (newlyKnown || !item.IsIdentified)
        {
            item.IsIdentified = true;
            Events.Publish(new ItemIdentifiedEvent(item.Id, item.Definition.Id));
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "identify", Hero.Position, "secret"));
        }
    }

    private void RecordUse(ItemInstance item)
    {
        if (IdentificationState.GetAppearanceKey(item.Definition.Id) != null) Identify(item);
        Events.Publish(new ItemUsedEvent(item.Id, item.Definition.Id));
    }

    internal int DewHealing => Math.Max(1, (int)Math.Ceiling(Hero.MaxHp * 0.05));

    private int CollectDew(int quantity)
    {
        int drunk = Math.Min(quantity, (Hero.MaxHp - Hero.Hp + DewHealing - 1) / DewHealing);
        Hero.Heal(drunk * DewHealing, "base:dewdrop");
        var skin = Hero.Inventory.Items.FirstOrDefault(i => i.Definition.Id == "base:waterskin" && i.Charges < i.MaxCharges);
        if (skin == null) return drunk;
        int stored = Math.Min(quantity - drunk, skin.MaxCharges - skin.Charges);
        skin.Charges += stored;
        return drunk + stored;
    }

    private bool RunItemHooks(ItemUse use, string trigger)
    {
        var hooks = Behaviors.Bind<IItemUseBehavior>(use.Item.Definition.Behaviors, trigger).ToArray();
        if (hooks.Length == 0 || hooks.Any(h => !h.Behavior.CanUse(use, h.Params))) return false;
        foreach (var (behavior, p) in hooks) behavior.Use(use, p);
        return true;
    }

    private double Reload(string id)
    {
        if (Hero.Inventory.Find(id) is not { IsGun: true } gun || gun.Charges >= gun.MaxCharges) return 0;
        double delay = gun.ExtraNumber("load_delay", 1);
        if (!double.IsFinite(delay) || delay <= 0 || ItemUseCancelled(gun, null)) return 0;
        _heroJustMoved = false;
        gun.Charges = gun.MaxCharges;
        RunItemHooks(new(this, gun, null, null), "on_reload");
        Events.Publish(new ItemVisualActionEvent(Hero.Id, gun.Definition.Id, "reload", Hero.Position, "item"));
        RecordUse(gun);
        return delay;
    }

    private int Fire(string id, GridPoint target, bool gun)
    {
        if (!Map.Contains(target) || target == Hero.Position || Hero.Inventory.Find(id) is not { } item || item.Charges <= 0)
            return 0;
        if (gun && (!item.IsGun || Hero.Inventory.EquippedSlotOf(item) is not (EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon))) return 0;
        if (!gun && item.Definition.Category != "wand" && item.Definition.Subcategory != "wand") return 0;

        var flags = gun ? BallisticaFlags.Projectile : BallisticaFlags.MagicBolt;
        var (end, enemy) = Trace(target, flags);
        if (ItemUseCancelled(item, enemy)) return 0;
        _heroJustMoved = false;

        if (gun)
        {
            item.Charges--;
            if (item.Definition.Id == "base:blunderbuss")
            {
                var cone = new ConeAOE(Map, Hero.Position, target, 4.5f, 55f, BallisticaFlags.Projectile);
                Events.Publish(new ConeVisualEvent(Hero.Id, Hero.Position, end, cone.Cells, "blunderbuss"));
                Events.Publish(new ProjectileFiredEvent(Hero.Id, item.Definition.Id, Hero.Position, end, "gun"));
                int tier = Math.Max(1, item.Definition.Tier);
                var hitMobs = cone.Cells.Select(Map.BlockingActorAt).OfType<Mob>().Where(m => m.IsAlive).Distinct().ToArray();
                foreach (var mob in hitMobs)
                {
                    Combat.Ranged(Hero, mob, tier, 5 * tier, item.UpgradeLevel, "gun", item);
                    if (mob.IsAlive)
                        PushActorAlongRay(mob, new Ballistica(Map, Hero.Position, mob.Position, BallisticaFlags.WontStop), 1);
                }
            }
            else
            {
                Events.Publish(new ProjectileFiredEvent(Hero.Id, item.Definition.Id, Hero.Position, end, "gun"));
                if (enemy != null)
                {
                    int tier = Math.Max(1, item.Definition.Tier);
                    Combat.Ranged(Hero, enemy, tier, 4 * tier, item.UpgradeLevel, "gun", item);
                }
            }
            RecordUse(item);
            return 1;
        }

        // Wand zapping: fireblast spends up to 3 charges per zap; other wands spend 1 charge.
        int spentCharges = 1;
        if (item.Definition.Id == "base:wand_fireblast")
            spentCharges = Math.Clamp(item.Charges, 1, 3);
        item.Charges -= spentCharges;

        // Apply wand magic charge bonus if active (consumed on zap except when casting magic_missile itself).
        int bonusLvl = 0;
        if (item.Definition.Id != "base:wand_magic_missile"
            && Hero.Buffs.FirstOrDefault(b => b.Definition.Id == "base:magic_charge") is { } mc)
        {
            bonusLvl = mc.Remaining > 0 ? Math.Max(1, item.UpgradeLevel + 1) : 1;
            Hero.RemoveBuff(mc);
        }

        Events.Publish(new ProjectileFiredEvent(Hero.Id, item.Definition.Id, Hero.Position, end, "wand"));
        string zapChoice = $"{spentCharges}:{bonusLvl}";
        RunItemHooks(new(this, item, null, enemy) { TargetPosition = end, ChoiceParam = zapChoice }, "zap");
        RecordUse(item);
        return 1;
    }

    internal void PushActorAlongRay(Character actor, Ballistica ray, int maxDistance)
    {
        if (!actor.IsAlive || maxDistance <= 0) return;
        int idx = -1;
        for (int i = 0; i < ray.Path.Count; i++)
        {
            if (ray.Path[i] == actor.Position)
            {
                idx = i;
                break;
            }
        }
        if (idx < 0) return;

        for (int step = 1; step <= maxDistance; step++)
        {
            int nextIdx = idx + step;
            if (nextIdx >= ray.Path.Count)
                break;
            var next = ray.Path[nextIdx];
            if (!Map.IsPassable(next) || Map.BlockingActorAt(next) != null)
            {
                // Slamming into a wall deals bonus knockback damage and applies brief paralysis.
                if (!Map.IsPassable(next))
                {
                    actor.Damage(Math.Max(2, 2 + Map.Depth / 2), "blast", Hero);
                    if (actor.IsAlive && Database.Buffs.TryGet("base:paralysis", out _))
                        actor.ApplyBuff("base:paralysis", 2);
                }
                break;
            }
            var prev = actor.Position;
            if (!Map.TryMoveActor(actor, next))
                break;
            actor.OnTerrain(Map[next]);
            Events.Publish(new EntityMovedEvent(actor.Id, prev, next));
        }
    }

    private int Activate(ActivateArtifactCommand command)
    {
        if (Hero.Inventory.Find(command.ItemInstanceId) is not { } item || !Inventory.TrySlot(item, out var slot)
            || slot != EquipmentSlot.Artifact || Hero.Inventory.EquippedSlotOf(item) == null
            || item.MaxCharges > 0 && item.Charges == 0) return 0;
        var pos = command.Target ?? Hero.Position;
        if (!Map.Contains(pos)) return 0;
        var enemy = Map.BlockingActorAt(pos) as Mob;
        if (ItemUseCancelled(item, enemy) || !RunItemHooks(new(this, item, null, enemy) { TargetPosition = pos }, "activate")) return 0;
        _heroJustMoved = false;
        if (item.MaxCharges > 0) item.Charges--;
        Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "operate", pos, "item"));
        RecordUse(item);
        return 1;
    }

    internal void Recharge(double elapsed)
    {
        double speed = Hero.Buffs.Any(b => b.Definition.Id == "base:recharging") ? 2 : 1;
        foreach (var ring in Hero.Inventory.AllEquipped.Values.Where(i => i.Definition.Id is "base:ring_energy" or "base:ring_of_energy" || i.Definition.Tags.Contains("energy_ring")))
            speed += Math.Max(1, 1 + ring.UpgradeLevel);
        foreach (var item in Hero.Inventory.Items)
        {
            if (item.Charges >= item.MaxCharges || item.Definition.Category is not ("wand" or "artifact") && item.Definition.Subcategory != "wand") continue;
            double turns = item.ExtraNumber("recharge_turns", 20);
            if (turns <= 0) continue;
            item.PartialCharge += speed * elapsed / turns;
            int gained = (int)Math.Floor(item.PartialCharge + 1e-10);
            item.Charges += Math.Min(item.MaxCharges - item.Charges, gained);
            item.PartialCharge = item.Charges == item.MaxCharges ? 0 : Math.Max(0, item.PartialCharge - gained);
        }
    }

    private int Craft(CraftAlchemyCommand command)
    {
        if (!Database.AlchemyRecipes.TryGet(command.RecipeId, out var recipe) || recipe.EnergyCost < 0
            || Hero.AlchemyEnergy < recipe.EnergyCost || recipe.OutputCount <= 0
            || !Database.Items.TryGet(recipe.OutputItemId, out var output)
            || command.IngredientItemIds == null || command.IngredientItemIds.Count != recipe.Ingredients.Count) return 0;
        var selected = command.IngredientItemIds.Select(Hero.Inventory.Find).ToArray();
        if (selected.Any(i => i == null || Locked(i)) || selected.GroupBy(i => i).Any(g => g.Count() > g.Key!.Quantity)) return 0;
        if (!AlchemyRecipeMatcher.Matches(recipe, selected.Select(i => i!.Definition).ToArray())) return 0;
        foreach (var material in selected) Hero.Inventory.Consume(material!);
        Hero.AlchemyEnergy -= recipe.EnergyCost;

        int outputCount = recipe.OutputCount;
        if (output.Id == "base:arcane_resin" && selected[0] is { } wandMat)
            outputCount = Math.Max(2, 2 * (1 + Math.Max(0, wandMat.UpgradeLevel)));
        else if (output.Id == "base:liquid_metal" && selected[0] is { } missileMat)
            outputCount = Math.Max(2, 5 * Math.Max(1, missileMat.Definition.Tier + 1) * (1 << Math.Min(3, Math.Max(0, missileMat.UpgradeLevel))) / 4);

        RunStats.ItemsCrafted += outputCount;
        int batch = output.Stackable ? outputCount : 1;
        for (int i = 0; i < outputCount; i += batch)
        {
            var product = CreateItem(output.Id, batch);
            if (!Hero.Inventory.Add(product)) Drop(product, Hero.Position);
        }
        Events.Publish(new AlchemyCraftedEvent(recipe.Id, output.Id, outputCount, Hero.AlchemyEnergy));
        return 1;
    }

    private int Energize(string itemInstanceId)
    {
        if (Hero.Inventory.Find(itemInstanceId) is not { } item) return 0;
        if (Locked(item) || Hero.Inventory.EquippedSlotOf(item) != null) return 0;
        int gained = AlchemyRecipeMatcher.GetEnergyValue(item.Definition);
        if (gained <= 0) return 0;
        Hero.Inventory.Consume(item);
        Hero.AlchemyEnergy += gained;
        Events.Publish(new ItemEnergizedEvent(item.Definition.Id, gained, Hero.AlchemyEnergy));
        return 1;
    }
}
