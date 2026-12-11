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
        Events.Publish(new ItemPickedUpEvent(item.Id, item.Definition.Id));
        return 1;
    }

    private int Use(string id, string? targetId, string? choiceParam = null)
    {
        if (Hero.Inventory.Find(id) is not { } item) return 0;
        if (Locked(item)) return 0;
        var target = targetId == null ? null : Hero.Inventory.Find(targetId);
        if (targetId != null && target == null) return 0;
        if (ItemUseCancelled(item, null)) return 0;
        var context = new ItemUse(this, item, target, null) { ChoiceParam = choiceParam };
        if (!RunItemHooks(context, "use")) return 0;
        _heroJustMoved = false;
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

        var projectile = item.Quantity == 1 ? item : RestoreItem(SaveItem(item) with
        { Id = $"item-{++_serial:D8}", Quantity = 1 }, Save.SaveConstants.CurrentSaveVersion);
        if (item.Quantity > 1) item.Quantity--;
        else Hero.Inventory.Remove(item);

        Events.Publish(new ProjectileFiredEvent(Hero.Id, item.Definition.Id, Hero.Position, position, "throw"));

        bool instantShuriken = item.Definition.Id == "base:shuriken" && _heroJustMoved;
        _heroJustMoved = false;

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
        else if (projectile.Definition.Id == "base:heavy_boomerang")
        {
            _floor.PendingBoomerangs.Add((projectile, position, 2));
        }
        else if (enemy != null && enemy.IsAlive && projectile.Definition.Category == "missile"
            && (projectile.MaxDurability <= 0 || --projectile.Durability > 0))
        {
            enemy.AttachedMissiles.Add(projectile);
        }
        else if (enemy == null || projectile.MaxDurability <= 0 || --projectile.Durability > 0)
        {
            Drop(projectile, position);
        }

        // Instant shuriken takes effectively 0 turns while still advancing Actions so UI updates.
        return instantShuriken ? 0.0001 : 1;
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
