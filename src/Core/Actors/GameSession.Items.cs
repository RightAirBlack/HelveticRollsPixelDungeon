using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Scripting;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Actors;

public sealed partial class GameSession
{
    internal ItemInstance CreateItem(string definitionId, int count = 1) =>
        new($"item-{++_serial:D8}", Database.Items[definitionId], count) { Identification = IdentificationState };

    internal void RollLoot(string table, GridPoint position)
    {
        foreach (var (item, count) in LootRoller.Roll(Database, table, Map.Depth, Random))
        {
            if (item.Stackable) Drop(CreateItem(item.Id, count), position);
            else for (int i = 0; i < count; i++) Drop(CreateItem(item.Id), position);
        }
    }

    private void Drop(ItemInstance item, GridPoint position)
    {
        OpenDoorAt(position);
        _ground.Add(item.Id, item);
        Map.GroundItems.Add(new(item.Id, position));
        Events.Publish(new ItemDroppedEvent(item.Id, item.Definition.Id, position));
    }

    private int PickUp(string? id)
    {
        var floorItem = Map.GroundItems.Find(i => i.Position == Hero.Position && (id == null || i.ItemInstanceId == id));
        if (floorItem == null) return 0;
        var item = _ground[floorItem.ItemInstanceId];
        int collected = item.Definition.Id == "base:dewdrop" ? CollectDew(item.Quantity) : 0;
        bool isGold = item.Definition.Id == "base:gold" || item.Definition.Category == "gold";
        if (collected < item.Quantity)
        {
            item.Quantity -= collected;
            if (!Hero.Inventory.Add(item))
            {
                if (collected == 0) return 0;
                Events.Publish(new ItemPickedUpEvent(item.Id, item.Definition.Id));
                return 1;
            }
        }
        if (isGold) RunStats.GoldCollected += Math.Max(0, item.Quantity);
        _ground.Remove(floorItem.ItemInstanceId);
        Map.GroundItems.Remove(floorItem);
        CloseEmptyDoor(floorItem.Position);
        Events.Publish(new ItemPickedUpEvent(item.Id, item.Definition.Id));
        return 1;
    }

    public bool CanSelectTargetItem(ItemInstance source, ItemInstance target) =>
        Hero.Inventory.Find(source.Id) == source && Hero.Inventory.Find(target.Id) == target && source != target
        && !Locked(source) && ItemBehaviors.CanSelectTarget(new(this, source, target, null));

    private int Use(string id, string? targetId, string? choiceParam = null)
    {
        if (Hero.Inventory.Find(id) is not { } item) return 0;
        if (Locked(item)) return 0;
        var target = targetId == null ? null : Hero.Inventory.Find(targetId);
        if (targetId != null && (target == null || !CanSelectTargetItem(item, target))) return 0;
        if (target == null && item.Definition.TargetFilter != null) return 0;
        if (ItemUseCancelled(item, null)) return 0;
        var context = new ItemUse(this, item, target, null) { ChoiceParam = choiceParam };
        if (!RunItemHooks(context, "use")) return 0;
        RecordUse(item);
        PublishUseItemActionEvent(item);
        if (item.Definition.Category == "food") RunStats.FoodEaten++;
        if (!item.Definition.Behaviors.Any(b => b.BehaviorId == "drink_waterskin")) Hero.Inventory.Consume(item);
        return 1;
    }

    private void PublishUseItemActionEvent(ItemInstance item)
    {
        string cat = item.Definition.Category;
        if (cat == "food")
        {
            Events.Publish(new SpellSpriteEvent(Hero.Id, "food"));
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "eat", Hero.Position, "eat"));
        }
        else if (cat == "potion")
        {
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "drink", Hero.Position, "drink"));
        }
        else if (cat == "scroll")
        {
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "read", Hero.Position, "read"));
        }
        else if (cat is "stone" or "runestone")
        {
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "operate", Hero.Position, "secret"));
        }
        else if (item.Definition.Id == "base:waterskin")
        {
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "drink", Hero.Position, "drink"));
        }
        else
        {
            Events.Publish(new ItemVisualActionEvent(Hero.Id, item.Definition.Id, "operate", Hero.Position, "item"));
        }
    }

    private double Throw(ThrowItemCommand command)
    {
        if (!Map.Contains(command.Target) || command.Target == Hero.Position
            || Hero.Inventory.Find(command.ItemInstanceId) is not { } item) return 0;

        if (Locked(item)) return 0;

        var ray = new Ballistica(Map, Hero.Position, command.Target, BallisticaFlags.Projectile);
        var position = ray.CollisionPos;
        if (position == Hero.Position && ray.Path.Count > 1)
            position = ray.Path[1];
        var enemy = Map.BlockingActorAt(position) as Mob;
        if (enemy is { IsAlive: false }) enemy = null;

        if (ItemUseCancelled(item, enemy)) return 0;

        bool isBomb = item.Definition.Category == "bomb" || item.Definition.Id is "base:bomb" or "base:firebomb" or "base:frost_bomb";
        bool shatters = !isBomb && (item.Definition.Category == "potion"
            || item.Definition.Behaviors.Any(b => b.Trigger == "shatter")
            || (item.Definition.Category is "stone" or "runestone" && item.Definition.Behaviors.Any(b => b.Trigger == "throw_hit")));

        var projectile = item;
        if (item.Quantity > 1) projectile = item.SplitOne($"item-{++_serial:D8}");
        else Hero.Inventory.Remove(item, preserveQuickSlotPlaceholder: true);

        OpenDoorAt(position);
        Events.Publish(new ProjectileFiredEvent(Hero.Id, item.Definition.Id, Hero.Position, position, "throw"));

        bool instant = item.ExtraFlag("instant_after_move") && _heroJustMoved;

        if (isBomb)
        {
            // Light bomb fuse for 2 turns when thrown instead of detonating immediately.
            projectile.FuseRemaining = 2;
            Drop(projectile, position);
            Events.Publish(new ItemVisualActionEvent(Hero.Id, projectile.Definition.Id, "operate", position, "burning"));
            return 1;
        }

        var context = new ItemUse(this, projectile, null, enemy) { TargetPosition = position };
        bool hitEffect = enemy != null && RunItemHooks(context, "throw_hit");

        double returnTurns = projectile.ExtraNumber("boomerang_return_turns");
        if (shatters)
        {
            if (!hitEffect) RunItemHooks(context, "shatter");
            RecordUse(projectile);
            if (projectile.Definition.Category == "potion")
            {
                Events.Publish(new SplashVisualEvent(position, ResolvePotionSplashColor(projectile.Definition.Id), 10));
                Events.Publish(new ItemVisualActionEvent(Hero.Id, projectile.Definition.Id, "shatter", position, "shatter"));
            }
        }
        else if (context.ProjectileHit && projectile.IsMissile &&
            (projectile.Durability -= projectile.DurabilityPerUse) <= 0.001f)
        {
            Events.Publish(new ItemVisualActionEvent(Hero.Id, projectile.Definition.Id, "shatter", position, "shatter"));
        }
        else if (returnTurns > 0)
            _floor.PendingBoomerangs.Add((projectile, position, returnTurns));
        else if (context.ProjectileHit && enemy is { IsAlive: true } && projectile.IsMissile && projectile.ExtraFlag("sticky", true))
            enemy.AttachedMissiles.Add(projectile);
        else
            Drop(projectile, position);

        if (instant) return 0.0001;
        if (!item.IsMissile) return 1;
        int missingStrength = Math.Max(0, item.StrengthRequirement - (int)Hero.Stat("strength"));
        double delay = item.Augment switch { "speed" => 2d / 3, "damage" => 5d / 3, _ => 1 };
        return delay * Math.Pow(1.2, missingStrength) / Math.Max(0.1, Hero.Stat("attack_speed"));
    }

    private (GridPoint, Mob?) Trace(GridPoint target, BallisticaFlags flags = BallisticaFlags.MagicBolt)
    {
        var ray = new Ballistica(Map, Hero.Position, target, flags);
        var position = ray.CollisionPos;
        var enemy = Map.BlockingActorAt(position) as Mob;
        if (enemy is { IsAlive: false }) enemy = null;
        return (position, enemy);
    }

    private bool ItemUseCancelled(ItemInstance item, Mob? target)
    {
        if (ScriptHooks is NullScriptHookDispatcher) return false;
        var ctx = new ItemUseInterceptDto(ScriptEntities.ActorId(Hero.Id), item.Definition.Id,
            target == null ? null : ScriptEntities.ActorId(target.Id));
        ScriptHooks.DispatchBeforeItemUse(ctx);
        return ctx.Cancelled || !Hero.IsAlive;
    }

    internal static string ResolvePotionSplashColor(string id) => id switch
    {
        "base:potion_liquid_flame" or "base:potion_dragons_breath" or "base:infernal_brew" => "#FF7722",
        "base:potion_frost" or "base:blizzard_brew" => "#77DDFF",
        "base:potion_toxic_gas" => "#66DD44",
        "base:potion_paralytic_gas" => "#EECC33",
        "base:potion_levitation" => "#BB66FF",
        "base:potion_healing" or "base:elixir_honeyed_healing" => "#FF4455",
        "base:potion_purity" or "base:potion_cleansing" => "#FFFFFF",
        "base:aqua_brew" => "#3399FF",
        "base:potion_invisibility" or "base:potion_mind_vision" => "#8899EE",
        _ => "#88CCFF"
    };
}
