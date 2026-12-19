using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    private bool Locked(ItemInstance item) => item.IsCursed && Hero.Inventory.EquippedSlotOf(item) != null;

    private int Equip(ItemInstance item, EquipmentSlot? slot)
    {
        if (!RequireHands()) return 0;
        if (!Hero.Inventory.Equip(item, slot)) return 0;
        if (item.Def.Category == ItemCategories.Ring) RecordUse(item);
        return 1;
    }

    internal void Identify(ItemInstance item)
    {
        bool newlyKnown = IdentificationState.IdentifyType(item.Def.Id);
        if (newlyKnown || !item.IsIdentified)
        {
            item.IsIdentified = true;
            GameplayEvents.Publish(new ItemIdentifiedEvent(item.Id, item.Def.Id));
        }
    }

    private void RecordUse(ItemInstance item)
    {
        if (IdentificationState.GetAppearanceKey(item.Def.Id) != null) Identify(item);
        GameplayEvents.Publish(new ItemUsedEvent(item.Id, item.Def.Id));
    }

    internal int DewHealing => Math.Max(1, (int)Math.Ceiling(Hero.MaxHp * 0.05));

    private int CollectDew(int quantity)
    {
        int drunk = Math.Min(quantity, (Hero.MaxHp - Hero.Hp + DewHealing - 1) / DewHealing);
        Hero.Heal(drunk * DewHealing, BaseItemIds.Dewdrop);
        var skin = Hero.Inventory.Items.FirstOrDefault(i => i.Def.Id == BaseItemIds.Waterskin && i.Charges < i.MaxCharges);
        if (skin == null) return drunk;
        int stored = Math.Min(quantity - drunk, skin.MaxCharges - skin.Charges);
        skin.Charges += stored;
        return drunk + stored;
    }

    private bool RunItemHooks(ItemUse use, string trigger)
    {
        var hooks = ItemComponents.BindItemUses(this, use.Item, trigger).ToArray();
        if (hooks.Length == 0 || hooks.Any(h => !h.Component.CanUse(use, h.Config))) return false;
        foreach (var (comp, p) in hooks) comp.Use(use, p);
        return true;
    }

    private double Reload(string id)
    {
        if (!RequireHands()) return 0;
        if (Hero.Inventory.Find(id) is not { IsGun: true } gun || gun.Charges >= gun.MaxCharges) return 0;
        double delay = gun.ExtraNumber(ItemValueKeys.LoadDelay, 1);
        if (!double.IsFinite(delay) || delay <= 0 || ItemUseCancelled(gun, null)) return 0;
        gun.Charges = gun.MaxCharges;
        RunItemHooks(new(this, gun, null, null), BehaviorTriggers.OnReload);
        PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, gun.Def.Id, "reload", Hero.Position));
        RecordUse(gun);
        return delay;
    }

    private int Fire(string id, GridPoint target, bool gun)
    {
        if (!RequireHands()) return 0;
        if (!Map.Contains(target) || target == Hero.Position || Hero.Inventory.Find(id) is not { } item || item.Charges <= 0)
            return 0;
        if (gun && (!item.IsGun || Hero.Inventory.EquippedSlotOf(item) is not (EquipmentSlot.Weapon or EquipmentSlot.SecondaryWeapon))) return 0;
        if (!gun && item.Def.Category != ItemCategories.Wand && item.Def.Subcategory != ItemCategories.Wand) return 0;

        var flags = gun ? BallisticaFlags.Projectile : BallisticaFlags.MagicBolt;
        var (end, enemy) = Trace(target, flags);
        if (ItemUseCancelled(item, enemy)) return 0;
        enemy ??= RevealMimic(end);

        if (gun)
        {
            item.Charges--;
            if (item.Def.Id == BaseItemIds.Blunderbuss)
            {
                var cone = new ConeAOE(Map, Hero.Position, target, 4.5f, 55f, BallisticaFlags.Projectile);
                PresentationEvents.Publish(new ConeVisualEvent(Hero.Id, Hero.Position, end, cone.Cells, "blunderbuss"));
                PresentationEvents.Publish(new ProjectileFiredEvent(Hero.Id, item.Def.Id, Hero.Position, end, ProjectileKinds.Gun));
                int tier = Math.Max(1, item.Def.Tier);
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
                PresentationEvents.Publish(new ProjectileFiredEvent(Hero.Id, item.Def.Id, Hero.Position, end, ProjectileKinds.Gun));
                if (enemy != null)
                {
                    int tier = Math.Max(1, item.Def.Tier);
                    Combat.Ranged(Hero, enemy, tier, 4 * tier, item.UpgradeLevel, "gun", item);
                }
            }
            RecordUse(item);
            return 1;
        }

        // Wand zapping: fireblast spends up to 3 charges per zap; other wands spend 1 charge.
        int spentCharges = 1;
        if (item.Def.Id == BaseItemIds.WandFireblast)
            spentCharges = Math.Clamp(item.Charges, 1, 3);
        item.Charges -= spentCharges;

        // Apply wand magic charge bonus if active (consumed on zap except when casting magic_missile itself).
        int bonusLvl = 0;
        if (item.Def.Id != BaseItemIds.WandMagicMissile
            && Hero.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.MagicCharge) is { } mc)
        {
            bonusLvl = mc.Remaining > 0 ? Math.Max(1, item.UpgradeLevel + 1) : 1;
            Hero.RemoveBuff(mc);
        }

        PresentationEvents.Publish(new ProjectileFiredEvent(Hero.Id, item.Def.Id, Hero.Position, end, ProjectileKinds.Wand));
        string zapChoice = $"{spentCharges}:{bonusLvl}";
        RunItemHooks(new(this, item, null, enemy) { TargetPosition = end, ChoiceParam = zapChoice }, BehaviorTriggers.Zap);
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
                    if (actor.IsAlive && Database.Buffs.TryGet(BaseBuffIds.Paralysis, out _))
                        actor.ApplyBuff(BaseBuffIds.Paralysis, 2);
                }
                break;
            }
            var prev = actor.Position;
            if (!Map.TryMoveActor(actor, next))
                break;
            actor.OnTerrain(Map[next]);
            GameplayEvents.Publish(new MoveEvent(actor.Id, prev, next));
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
        if (ItemUseCancelled(item, enemy) || !RunItemHooks(new(this, item, null, enemy) { TargetPosition = pos }, BehaviorTriggers.Activate)) return 0;
        if (item.MaxCharges > 0) item.Charges--;
        PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Operate, pos));
        RecordUse(item);
        return 1;
    }

    internal void Recharge(double elapsed)
    {
        TickPendingBoomerangs(elapsed);
        double speed = Hero.Buffs.Any(b => b.Def.Id == BaseBuffIds.Recharging) ? 2 : 1;
        foreach (var ring in Hero.Inventory.AllEquipped.Values.Where(i =>
                     i.Def.Id == BaseItemIds.RingEnergy || i.Def.Tags.Contains(DefTags.EnergyRing)))
            speed += Math.Max(1, 1 + ring.UpgradeLevel);
        foreach (var item in Hero.Inventory.Items)
        {
            if (item.Charges >= item.MaxCharges ||
                item.Def.Category is not (ItemCategories.Wand or ItemCategories.Artifact) && item.Def.Subcategory != ItemCategories.Wand) continue;
            double turns = item.ExtraNumber(ItemValueKeys.RechargeTurns, 20);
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
            || !Database.Items.TryGet(recipe.OutputItemId, out var output) || output.IsDeveloper
            || command.IngredientItemIds == null || command.IngredientItemIds.Count != recipe.Ingredients.Count) return 0;
        var selected = command.IngredientItemIds.Select(Hero.Inventory.Find).ToArray();
        if (selected.Any(i => i == null || i.Def.IsDeveloper || i.Bag != null || Locked(i)) || selected.GroupBy(i => i).Any(g => g.Count() > g.Key!.Quantity)) return 0;
        if (!AlchemyRecipeMatcher.Matches(recipe, selected.Select(i => i!.Def).ToArray())) return 0;
        foreach (var material in selected) Hero.Inventory.Consume(material!);
        Hero.AlchemyEnergy -= recipe.EnergyCost;

        int outputCount = recipe.OutputCount;
        if (output.Id == BaseItemIds.ArcaneResin && selected[0] is { } wandMat)
            outputCount = Math.Max(2, 2 * (1 + Math.Max(0, wandMat.UpgradeLevel)));
        else if (output.Id == BaseItemIds.LiquidMetal && selected[0] is { } missileMat)
            outputCount = Math.Max(2, 5 * Math.Max(1, missileMat.Def.Tier + 1) * (1 << Math.Min(3, Math.Max(0, missileMat.UpgradeLevel))) / 4);

        RunStats.ItemsCrafted += outputCount;
        int batch = output.Stackable ? outputCount : 1;
        for (int i = 0; i < outputCount; i += batch)
        {
            var product = CreateItem(output.Id, batch);
            if (!Hero.Inventory.Add(product)) Drop(product, Hero.Position);
        }
        GameplayEvents.Publish(new AlchemyCraftedEvent(recipe.Id, output.Id, outputCount, Hero.AlchemyEnergy));
        return 1;
    }

    private int Energize(string itemInstanceId)
    {
        if (Hero.Inventory.Find(itemInstanceId) is not { } item) return 0;
        if (item.Def.IsDeveloper || Locked(item) || Hero.Inventory.EquippedSlotOf(item) != null) return 0;
        int gained = AlchemyRecipeMatcher.GetEnergyValue(item.Def);
        if (gained <= 0) return 0;
        if (item.Def.Category is ItemCategories.Potion or ItemCategories.Scroll)
            Identify(item);
        Hero.Inventory.Consume(item);
        Hero.AlchemyEnergy += gained;
        GameplayEvents.Publish(new ItemEnergizedEvent(item.Def.Id, gained, Hero.AlchemyEnergy));
        return 1;
    }
}
