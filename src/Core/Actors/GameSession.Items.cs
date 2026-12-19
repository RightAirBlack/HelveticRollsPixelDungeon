using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;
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
    internal ItemInstance CreateItem(string defId, int count = 1)
    {
        var item = new ItemInstance($"item-{++_serial:D8}", Database.Items[defId], count) { Identification = IdentificationState };
        item.BindSession(this);
        return item;
    }

    internal void RollLoot(string table, GridPoint position)
    {
        foreach (var item in CreateLoot(table)) Drop(item, position);
    }

    private IEnumerable<ItemInstance> CreateLoot(string table)
    {
        foreach (var (item, count) in LootRoller.Roll(Database, table, Map.Depth, Random))
        {
            if (item.Stackable) yield return CreateItem(item.Id, count);
            else for (int i = 0; i < count; i++) yield return CreateItem(item.Id);
        }
    }

    /// <summary>普通箱和遗骸按原版物品堆处理，最后落入的物品置顶。锁箱上的掉落改落邻格。</summary>
    internal void Drop(ItemInstance item, GridPoint position)
    {
        if (item.Def.IsDeveloper) return;
        if (Map.ChestAt(position) is {} chest)
        {
            if (item.FuseRemaining == 0 && chest is { State: FacilityStates.Closed or FacilityStates.Remains, MimicId: null, Contents: {} contents })
            {
                if (contents.Find(s => s.Quantity <= int.MaxValue - item.Quantity
                        && s.CanStackWith(item)) is {} stack)
                {
                    stack.MergeStack(item);
                    contents.Remove(stack);
                    item = stack;
                }
                contents.Insert(0, item);
                return;
            }
            var beside = position.Neighbors8().Where(p => Map.Contains(p) && Map.IsPassable(p)
                && Map.ChestAt(p) == null).ToArray();
            position = beside.Length == 0 ? (Map.Contains(position) ? position : Map.EntrancePos)
                : beside[Random.NextInt(beside.Length)];
        }
        OpenDoorAt(position);
        _ground.Add(item.Id, item);
        Map.GroundItems.Add(new(item.Id, position));
        GameplayEvents.Publish(new ItemDroppedEvent(item.Id, item.Def.Id, position));
    }

    private int PickUp(string? id)
    {
        var floorItem = Map.GroundItems.Find(i => i.Position == Hero.Position && (id == null || i.ItemInstanceId == id));
        if (floorItem == null) return 0;
        if (!RequireHands()) return 0;
        var item = _ground[floorItem.ItemInstanceId];
        int collected = item.Def.Id == BaseItemIds.Dewdrop ? CollectDew(item.Quantity) : 0;
        if (Map.CollectKey(item.Def.Id, item.Quantity)) collected = item.Quantity;
        bool isGold = item.Def.Id == BaseItemIds.Gold || item.Def.Category == ItemCategories.Gold;
        if (collected < item.Quantity)
        {
            item.Quantity -= collected;
            if (!Hero.Inventory.Add(item))
            {
                if (collected == 0) return 0;
                GameplayEvents.Publish(new ItemPickedUpEvent(item.Id, item.Def.Id, Hero.Id));
                return 1;
            }
        }
        if (isGold) RunStats.GoldCollected += Math.Max(0, item.Quantity);
        _ground.Remove(floorItem.ItemInstanceId);
        Map.GroundItems.Remove(floorItem);
        CloseEmptyDoor(floorItem.Position);
        GameplayEvents.Publish(new ItemPickedUpEvent(item.Id, item.Def.Id, Hero.Id));
        return 1;
    }

    public bool CanSelectTargetItem(ItemInstance source, ItemInstance target) =>
        Hero.Inventory.Find(source.Id) == source && Hero.Inventory.Find(target.Id) == target && source != target
        && !source.Def.IsDeveloper && !target.Def.IsDeveloper && !Locked(source) && ItemComponents.CanSelectTarget(new(this, source, target, null));

    private int Use(string id, string? targetId, string? choiceParam = null)
    {
        if (Hero.Inventory.Find(id) is not { } item) return 0;
        if (item.Def.IsDeveloper || Locked(item) || item.Bag != null) return 0;
        var target = targetId == null ? null : Hero.Inventory.Find(targetId);
        if (targetId != null && (target == null || !CanSelectTargetItem(item, target))) return 0;
        if (target == null && item.Def.TargetFilter != null) return 0;
        if (item.Def.Category == ItemCategories.Food)
        {
            if (!Hero.HasMouth)
            {
                PresentationEvents.Publish(new GameMessageEvent(Localization.T("ui.action.no_mouth")));
                return 0;
            }
        }
        else if (!RequireHands()) return 0;
        if (ItemUseCancelled(item, null)) return 0;
        var context = new ItemUse(this, item, target, null) { ChoiceParam = choiceParam };
        if (!RunItemHooks(context, BehaviorTriggers.Use)) return 0;
        RecordUse(item);
        PublishUseItemActionEvent(item);
        if (item.Def.Category == ItemCategories.Food) RunStats.FoodEaten++;
        if (!item.Components.EffectiveComponents.ContainsKey(ComponentIds.DrinkWaterskin)) Hero.Inventory.Consume(item);
        return 1;
    }

    private void PublishUseItemActionEvent(ItemInstance item)
    {
        string cat = item.Def.Category;
        if (item.Def.Id == BaseItemIds.Torch)
        {
            bool lit = Hero.Buffs.Any(b => b.Def.Id == BaseBuffIds.Light);
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Operate, Hero.Position, lit ? BaseSoundIds.Burning : BaseSoundIds.Cursed));
        }
        else if (cat == ItemCategories.Food)
        {
            PresentationEvents.Publish(new SpellSpriteEvent(Hero.Id, SpriteKeys.SpellFood));
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Eat, Hero.Position, BaseSoundIds.Eat));
        }
        else if (cat == ItemCategories.Potion)
        {
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Drink, Hero.Position, BaseSoundIds.Drink));
        }
        else if (cat == ItemCategories.Scroll)
        {
            string? sound = item.Def.Id switch
            {
                BaseItemIds.ScrollLullaby => null,
                BaseItemIds.ScrollRetribution or BaseItemIds.ScrollPsionicBlast => BaseSoundIds.Blast,
                _ => BaseSoundIds.Read
            };
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Read, Hero.Position, sound));
        }
        else if (cat is ItemCategories.Stone or ItemCategories.Runestone)
        {
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Operate, Hero.Position, BaseSoundIds.Read));
        }
        else if (item.Def.Id == BaseItemIds.Waterskin)
        {
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Drink, Hero.Position, BaseSoundIds.Drink));
        }
        else
        {
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, item.Def.Id, ItemActionKinds.Operate, Hero.Position));
        }
    }

    private double Throw(ThrowItemCommand command)
    {
        if (!Map.Contains(command.Target) || command.Target == Hero.Position
            || Hero.Inventory.Find(command.ItemInstanceId) is not { } item) return 0;

        if (!Hero.Inventory.CanThrow(item)) return 0;
        if (!RequireHands()) return 0;

        var ray = new Ballistica(Map, Hero.Position, command.Target, BallisticaFlags.Projectile);
        var position = ray.CollisionPos;
        if (position == Hero.Position && ray.Path.Count > 1)
            position = ray.Path[1];
        var enemy = Map.BlockingActorAt(position) as Mob;
        if (enemy is { IsAlive: false }) enemy = null;

        if (ItemUseCancelled(item, enemy)) return 0;
        if (item.IsMissile) enemy ??= RevealMimic(position);

        bool isBomb = item.Def.Category == ItemCategories.Bomb || item.Def.Id is BaseItemIds.Bomb or BaseItemIds.Firebomb or BaseItemIds.FrostBomb;
        bool shatters = !isBomb && !item.IsMissile && (item.Def.Category == ItemCategories.Potion
            || ItemComponents.HasShatterComponent(item.Def));

        var projectile = item;
        if (item.Bag == null && item.Quantity > 1) projectile = item.SplitOne($"item-{++_serial:D8}");
        else Hero.Inventory.Remove(item, preserveQuickSlotPlaceholder: true);

        OpenDoorAt(position);
        PresentationEvents.Publish(new ProjectileFiredEvent(Hero.Id, item.Def.Id, Hero.Position, position, ProjectileKinds.Throw, item.Def.Projectile));

        // 容器始终以原实例整体落地，不能进入消耗或碎裂分支。
        if (projectile.Bag != null)
        {
            Drop(projectile, position);
            TryTriggerTrapByThrow(position);
            return 1;
        }

        bool instant = item.ExtraFlag(ItemValueKeys.InstantAfterMove) && _heroJustMoved;

        if (isBomb)
        {
            // Light bomb fuse for 2 turns when thrown instead of detonating immediately.
            projectile.FuseRemaining = 2;
            Drop(projectile, position);
            TryTriggerTrapByThrow(position);
            return 1;
        }

        var context = new ItemUse(this, projectile, null, enemy) { TargetPosition = position };
        bool visible = Hero.FieldOfView.Contains(position);
        bool hitEffect = enemy != null && RunItemHooks(context, BehaviorTriggers.ThrowHit);

        double returnTurns = projectile.ExtraNumber(ItemValueKeys.BoomerangReturnTurns);
        bool circlesBack = false;
        if (shatters)
        {
            // 只有亲眼看到碎裂产生的效果才能认出药水，单纯摔碎瓶子不会揭示类型。
            bool reacted = hitEffect || RunItemHooks(context, BehaviorTriggers.Shatter);
            if (projectile.Def.Category != ItemCategories.Potion || projectile.IsIdentified || (visible && reacted))
                RecordUse(projectile);
            if (projectile.Def.Category == ItemCategories.Potion)
            {
                PresentationEvents.Publish(new SplashVisualEvent(position, ResolvePotionSplashColor(projectile.Def.Id), 10));
                PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, projectile.Def.Id, "shatter", position, BaseSoundIds.Shatter));
            }
        }
        else if (context.ProjectileHit && projectile.IsMissile &&
            (projectile.Durability -= projectile.DurabilityPerUse) <= 0.001f)
        {
            PresentationEvents.Publish(new ItemVisualActionEvent(Hero.Id, projectile.Def.Id, "shatter", position, BaseSoundIds.Shatter));
        }
        else if (enemy != null && returnTurns > 0)
        {
            // 对齐原版 HeavyBoomerang：仅向敌人投掷时进入空中盘旋并记住投出时的原站位；往空地投掷直接落地。
            _floor.PendingBoomerangs.Add(new PendingBoomerang(projectile, position, Hero.Position, returnTurns));
            circlesBack = true;
        }
        else if (context.ProjectileHit && enemy is { IsAlive: true } && projectile.IsMissile && projectile.ExtraFlag(ItemValueKeys.Sticky, true))
            enemy.AttachedMissiles.Add(projectile);
        else
            Drop(projectile, position);

        if (!circlesBack)
            TryTriggerTrapByThrow(position);

        if (instant) return 0.0001;
        if (!item.IsMissile) return 1;
        int missingStrength = Math.Max(0, item.StrengthRequirement - (int)Hero.Stats.GetFinal(BaseStatIds.Strength));
        double delay = item.Augment switch { "speed" => 2d / 3, "damage" => 5d / 3, _ => 1 };
        return delay * Math.Pow(1.2, missingStrength) / Math.Max(0.1, Hero.Stats.GetFinal(BaseStatIds.AttackSpeed));
    }

    private void TryTriggerTrapByThrow(GridPoint position)
    {
        if (Map.TrapAt(position) is { IsActive: true } trap
            && Database.Traps.TryGet(trap.TrapId, out var trapDef) && trapDef.TriggersOnItem)
            TriggerTrap(position, TrapTriggerKinds.Throw, Hero);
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
        var before = new ItemUseEvent(Hero.Id, item.Id, item.Def.Id, target?.Id, EventPhases.Before);
        GameplayEvents.Publish(before);
        return before.Cancelled || !Hero.IsAlive;
    }

    internal static string ResolvePotionSplashColor(string id) => id switch
    {
        BaseItemIds.PotionLiquidFlame or BaseItemIds.PotionDragonsBreath or BaseItemIds.InfernalBrew => "#FF7722",
        BaseItemIds.PotionFrost or BaseItemIds.BlizzardBrew => "#77DDFF",
        BaseItemIds.PotionToxicGas => "#66DD44",
        BaseItemIds.PotionParalyticGas => "#EECC33",
        BaseItemIds.PotionLevitation => "#BB66FF",
        BaseItemIds.PotionHealing or BaseItemIds.ElixirHoneyedHealing => "#FF4455",
        BaseItemIds.PotionPurity or BaseItemIds.PotionCleansing => "#FFFFFF",
        BaseItemIds.AquaBrew => "#3399FF",
        BaseItemIds.PotionInvisibility or BaseItemIds.PotionMindVision => "#8899EE",
        _ => "#88CCFF"
    };
}
