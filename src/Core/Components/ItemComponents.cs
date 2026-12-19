using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Components;

/// <summary>物品使用、投掷、法杖施放、神器激活与装填时的共享上下文。</summary>
public sealed record ItemUse(GameSession Session, ItemInstance Item, ItemInstance? TargetItem, Mob? TargetMob)
{
    internal bool ProjectileHit { get; set; }
    /// <summary>是否为重型回旋镖返航途中对原站位敌人的顺带命中，豁免贴脸命中惩罚。</summary>
    internal bool IsCircleBackHit { get; init; }
    public GridPoint? TargetPosition { get; init; }
    public string? ChoiceParam { get; init; }
}

internal static class ItemComponents
{
    internal static bool MatchesConfiguredTriggers(JsonElement config, string trigger, out bool hasExplicit)
    {
        hasExplicit = false;
        if (config.ValueKind != JsonValueKind.Object) return false;
        if (config.TryGetProperty("triggers", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            hasExplicit = true;
            foreach (var item in arr.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.String) continue;
                string? s = item.GetString();
                if (s == "*" || string.Equals(s, trigger, StringComparison.Ordinal)) return true;
            }
            return false;
        }
        string? configured = config.TryGetString("trigger");
        if (configured != null)
        {
            hasExplicit = true;
            return configured == "*" || string.Equals(configured, trigger, StringComparison.Ordinal);
        }
        return false;
    }

    private sealed class Effect(Action<ItemUse, JsonElement> apply, Func<ItemUse, bool>? allowed = null, string? defaultTrigger = null)
        : IItemUseComponent
    {
        public bool MatchesTrigger(string trigger, JsonElement config)
        {
            bool explicitMatch = MatchesConfiguredTriggers(config, trigger, out bool hasExplicit);
            if (hasExplicit) return explicitMatch;
            return string.Equals(defaultTrigger ?? BehaviorTriggers.Use, trigger, StringComparison.Ordinal);
        }

        public bool CanUse(ItemUse use, JsonElement p) => allowed?.Invoke(use) ?? true;
        public void Use(ItemUse use, JsonElement p) => apply(use, p);
    }

    internal static bool HasUseComponent(ItemDef def) =>
        def.Components.Any(pair => MatchesItemTrigger(pair.Key, pair.Value, BehaviorTriggers.Use));

    /// <summary>判断物品是否配置了落地碎裂（shatter）组件，投掷武器仅含 throw_hit 不属于碎裂消耗品。</summary>
    internal static bool HasShatterComponent(ItemDef def) =>
        def.Components.Any(pair => MatchesItemTrigger(pair.Key, pair.Value, BehaviorTriggers.Shatter));

    internal static bool MatchesItemTrigger(string componentId, JsonElement config, string trigger)
    {
        bool explicitMatch = MatchesConfiguredTriggers(config, trigger, out bool hasExplicit);
        if (hasExplicit) return explicitMatch;
        return componentId switch
        {
            ComponentIds.ThrowDamage => trigger == BehaviorTriggers.ThrowHit,
            ComponentIds.ShatterBlob or ComponentIds.SeedGas => trigger is BehaviorTriggers.Shatter or BehaviorTriggers.Use,
            ComponentIds.Explosion or ComponentIds.Flood or ComponentIds.SplashBuff
                or ComponentIds.Blink or ComponentIds.PhaseShift or ComponentIds.PurifyArea
                or ComponentIds.Summon => trigger is BehaviorTriggers.Shatter or BehaviorTriggers.ThrowHit,
            ComponentIds.SteelHandgunReload => trigger == BehaviorTriggers.OnReload,
            ComponentIds.ZapDamage or ComponentIds.ZapFire or ComponentIds.ZapFrost or ComponentIds.ZapLightning
                or ComponentIds.ZapBlast or ComponentIds.ZapPrismatic or ComponentIds.ZapRegrowth => trigger == BehaviorTriggers.Zap,
            ComponentIds.CloakStealth or ComponentIds.HornEat or ComponentIds.ChainsPull
                or ComponentIds.ChalicePrick or ComponentIds.SandalsGrowth => trigger is BehaviorTriggers.Activate or BehaviorTriggers.Use,
            _ => componentId is not (ComponentIds.ItemStats or ComponentIds.Bag) && trigger == BehaviorTriggers.Use
        };
    }

    internal static IEnumerable<(IItemUseComponent Component, JsonElement Config)> BindItemUses(
        GameSession session, ItemInstance item, string trigger)
    {
        foreach (var (id, cfg) in item.Components.EffectiveComponents)
        {
            if (!session.Components.TryResolve(id, out var comp) || comp is not IItemUseComponent useComp)
                continue;
            bool matched = comp is Effect
                ? MatchesItemTrigger(id, cfg, trigger)
                : useComp.MatchesTrigger(trigger, cfg);
            if (!matched) continue;
            yield return (useComp, cfg);
        }
    }

    internal static bool CanSelectTarget(ItemUse use)
    {
        var target = use.TargetItem!;
        var def = target.Def;
        bool gear = def.IsGear;
        return use.Item.Def.TargetFilter switch
        {
            ItemTargetFilters.Upgradable => def.CanUpgrade,
            ItemTargetFilters.Unidentified => !target.IsIdentified,
            ItemTargetFilters.CursedOrUncertain => def.CanBeCursed
                && (target.IsCursed || !target.BlessedTypeKnown || !target.IsIdentified ||
                    target.EnchantmentId is { } id && use.Session.Database.Enchantments.TryGet(id, out var e) && e.IsCurse),
            ItemTargetFilters.Transmutable => HasLooseTarget(use)
                && (gear || def.Category is ItemCategories.Ring or ItemCategories.Wand
                    or ItemCategories.Scroll or ItemCategories.Potion or ItemCategories.Artifact)
                && Transmutations(use).Length > 0,
            ItemTargetFilters.Enchantable => gear && Candidates(use, EnchantKind(target)).Length > 0,
            ItemTargetFilters.StylusTarget => def.Category == ItemCategories.Armor && target.IsIdentified && !target.IsCursed
                && Candidates(use, EnchantmentKinds.ArmorGlyph).Length > 0,
            ItemTargetFilters.Augmentable => gear,
            ItemTargetFilters.UnknownBlessing => !target.BlessedTypeKnown,
            ItemTargetFilters.UnidentifiedConsumable => !target.IsIdentified
                && def.Category is ItemCategories.Potion or ItemCategories.Scroll or ItemCategories.Ring,
            ItemTargetFilters.Wand => def.Category == ItemCategories.Wand,
            ItemTargetFilters.DamagedMissile => target.IsMissile && target.Durability < target.MaxDurability,
            ItemTargetFilters.CurseInfusionTarget => (gear || def.Category == ItemCategories.Wand) && CursePool(use).Length > 0,
            ItemTargetFilters.AlchemizeTarget => HasLooseTarget(use) && AlchemyRecipeMatcher.GetEnergyValue(def) > 0,
            null => LegacyTargetAllowed(use),
            _ => false
        };
    }

    private static bool LegacyTargetAllowed(ItemUse use)
    {
        var hooks = BindItemUses(use.Session, use.Item, BehaviorTriggers.Use).ToArray();
        return hooks.Any(h => !h.Component.CanUse(use with { TargetItem = null }, h.Config))
            && hooks.All(h => h.Component.CanUse(use, h.Config));
    }

    private static string EnchantKind(ItemInstance target) =>
        target.Def.Category == ItemCategories.Armor ? EnchantmentKinds.ArmorGlyph : EnchantmentKinds.WeaponEnchant;

    internal static void Register(IComponentRegistry registry)
    {
        void Add(string id, Action<ItemUse, JsonElement> apply, Func<ItemUse, bool>? allowed = null, string? defaultTrigger = null) =>
            registry.Register(id, new Effect(apply, allowed, defaultTrigger));

        Add(ComponentIds.HealHp, ApplyHealHp);
        Add(ComponentIds.RestoreHunger, (u, p) => u.Session.Hero.ChangeHunger(p.Number(BehaviorParameters.Amount)));
        Add(ComponentIds.UpgradeEquipment, (u, p) =>
        {
            u.TargetItem!.UpgradeLevel += p.Int(BehaviorParameters.Amount);
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 26f, 0.35f, "#66FF88"));
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "upgrade", u.Session.Hero.Position));
        }, u => u.TargetItem is { } target && (target.IsMissile || target.Def.Category == ItemCategories.Wand || Inventory.TrySlot(target, out _)));

        Add(ComponentIds.IdentifyItem, (u, _) =>
        {
            u.Session.Identify(u.TargetItem!);
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, ItemActionKinds.Identify, u.Session.Hero.Position));
        }, u => u.TargetItem is { IsIdentified: false } && u.TargetItem != u.Item);

        Add(ComponentIds.ApplyBuffOnUse, ApplyBuffOnUse);

        Add(ComponentIds.IncreaseStat, (u, p) =>
        {
            var stats = u.Session.Hero.Stats;
            if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("bonuses", out var bonuses) && bonuses.ValueKind == JsonValueKind.Array)
            {
                foreach (var entry in bonuses.EnumerateArray())
                {
                    string stat = entry.Text(BehaviorParameters.StatId);
                    stats.SetBase(stat, stats.GetBase(stat) + entry.Number(BehaviorParameters.Amount));
                }
            }
            else
            {
                string stat = p.Text(BehaviorParameters.StatId);
                stats.SetBase(stat, stats.GetBase(stat) + p.Number(BehaviorParameters.Amount));
            }
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 8, 22f, 0.35f, "#FFCC55"));
        });

        Add(ComponentIds.GainAlchemyEnergy, (u, p) => u.Session.Hero.AlchemyEnergy += Math.Max(0, p.Int(BehaviorParameters.Amount)));

        Add(ComponentIds.DrinkWaterskin, (u, _) =>
        {
            var hero = u.Session.Hero;
            int perDrop = u.Session.DewHealing;
            int drops = Math.Min(u.Item.Charges, (hero.MaxHp - hero.Hp + perDrop - 1) / perDrop);
            u.Item.Charges -= drops;
            hero.Heal(drops * perDrop, u.Item.Def.Id);
        }, u => u.Item.Charges > 0 && u.Session.Hero.Hp < u.Session.Hero.MaxHp);

        Add(ComponentIds.LightTorch, LightTorch, u => u.Session.Database.Buffs.TryGet(BaseBuffIds.Light, out _));

        Add(ComponentIds.SteelHandgunReload, (u, _) =>
        {
            u.Session.Hero.ChangeHunger(-10);
            u.Session.Hero.ApplyBuff(BaseBuffIds.MindVision, 3);
        });

        Add(ComponentIds.ScrollRemoveCurse, ApplyRemoveCurse, u => u.TargetItem != null);

        foreach (string action in new[] { ComponentIds.StoneEnchantment, ComponentIds.Stylus })
            Add(action, (u, _) => ApplyEnchantment(u, EnchantKind(u.TargetItem!)),
                u => u.TargetItem is { } target && (action == ComponentIds.Stylus ? target.Def.Category == ItemCategories.Armor
                    : target.Def.Category is ItemCategories.Weapon or ItemCategories.Gun or ItemCategories.Armor or ItemCategories.Missile)
                    && Candidates(u, EnchantKind(target)).Length > 0);

        Add(ComponentIds.AugmentEquipment, ApplyAugmentEquipment,
            u => u.TargetItem != null && u.ChoiceParam != null && IsValidAugmentChoice(u.TargetItem, u.ChoiceParam));

        Add(ComponentIds.DetectMagic, (u, _) =>
        {
            u.TargetItem!.BlessedTypeKnown = true;
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 8, 18f, 0.3f, "#66CCFF"));
        }, u => u.TargetItem != null && u.TargetItem != u.Item);

        Add(ComponentIds.StoneIntuition, ApplyStoneIntuition,
            u => u.TargetItem is { IsIdentified: false } && u.TargetItem != u.Item && !string.IsNullOrWhiteSpace(u.ChoiceParam));

        Add(ComponentIds.ZapDamage, ApplyZapMagicMissile);
        Add(ComponentIds.ZapFire, ApplyZapFireblast);
        Add(ComponentIds.ZapFrost, ApplyZapFrost);
        Add(ComponentIds.ZapLightning, ApplyZapLightning);
        Add(ComponentIds.ZapBlast, ApplyZapBlastWave);
        Add(ComponentIds.ZapPrismatic, ApplyZapPrismatic);
        Add(ComponentIds.ZapRegrowth, ApplyZapRegrowth);

        Add(ComponentIds.SplashBuff, ApplySplashBuff);
        Add(ComponentIds.ShatterBlob, (u, p) =>
        {
            var center = u.TargetPosition ?? u.Session.Hero.Position;
            string blobId = p.Text(BehaviorParameters.BlobId);
            int vol = Math.Max(4, p.Int(BehaviorParameters.Volume));
            u.Session.SeedBlob(blobId, center, vol);
        });
        Add(ComponentIds.SeedGas, (u, p) =>
        {
            var center = u.TargetPosition ?? u.Session.Hero.Position;
            u.Session.SeedBlob(BaseBlobIds.ToxicGas, center, p.Int(BehaviorParameters.Volume));
        });
        Add(ComponentIds.PurifyArea, ApplyPurifyArea);
        Add(ComponentIds.DragonsBreath, ApplyDragonsBreath);

        Add(ComponentIds.Explosion, ApplyExplosion);
        Add(ComponentIds.Blink, (u, _) =>
        {
            var destination = u.TargetPosition!.Value;
            var map = u.Session.Map;
            var cells = destination.Neighbors8().OrderBy(q => q.EuclideanDistanceSquared(u.Session.Hero.Position)).Prepend(destination);
            foreach (var cell in cells.Where(q => map.Contains(q) && map.IsPassable(q) && map.BlockingActorAt(q) == null).Take(1))
            {
                Relocate(u.Session.Hero, cell);
                u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "blink", cell, BaseSoundIds.Teleport));
            }
        });
        Add(ComponentIds.Teleport, (u, _) =>
        {
            Teleport(u.Session.Hero);
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "teleport", u.Session.Hero.Position, BaseSoundIds.Teleport));
        });
        Add(ComponentIds.PhaseShift, (u, _) =>
        {
            if (u.TargetMob is { } mob)
            {
                Teleport(mob);
                u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(mob.Id, u.Item.Def.Id, "teleport", mob.Position, BaseSoundIds.Teleport));
            }
        });
        Add(ComponentIds.MagicMapping, ApplyMagicMapping);
        Add(ComponentIds.ChargeGear, (u, _) =>
        {
            foreach (var item in u.Session.Hero.Inventory.Items.Where(i =>
                         i.Def.Category is ItemCategories.Wand or ItemCategories.Artifact || i.Def.Subcategory == ItemCategories.Wand))
                if (item.Charges < item.MaxCharges) item.Charges++;
            u.Session.PresentationEvents.Publish(new SpellSpriteEvent(u.Session.Hero.Id, SpriteKeys.SpellCharge));
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "charge", u.Session.Hero.Position, BaseSoundIds.Chargeup));
        });
        Add(ComponentIds.VisibleBuff, ApplyVisibleBuff);
        Add(ComponentIds.BlastVisible, ApplyPsionicBlast);
        Add(ComponentIds.Retribution, ApplyRetribution);
        Add(ComponentIds.Cleanse, (u, _) =>
        {
            u.Session.Hero.CleanseNegativeBuffs();
            if (u.Item.Def.Id == BaseItemIds.PotionPurity)
            {
                u.Session.Hero.ApplyBuff(BaseBuffIds.GasImmunity);
                u.Session.PresentationEvents.Publish(new SpellSpriteEvent(u.Session.Hero.Id, SpriteKeys.SpellPurity));
            }
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 24f, 0.35f, "#FFFFFF"));
        });
        Add(ComponentIds.GainLevel, (u, _) =>
        {
            u.Session.Hero.GainExperience(u.Session.Hero.ExperienceToNextLevel);
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 12, 28f, 0.45f, "#FFE044"));
        });
        Add(ComponentIds.Divination, (u, _) =>
        {
            foreach (var item in u.Session.Hero.Inventory.Items.Where(i => !i.IsIdentified && i != u.Item).Take(4).ToArray())
                u.Session.Identify(item);
        });
        Add(ComponentIds.Resin, (u, _) =>
        {
            u.TargetItem!.UpgradeLevel++;
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 22f, 0.35f, "#66EEFF"));
        }, u => u.TargetItem?.Def.Category == ItemCategories.Wand);
        Add(ComponentIds.Repair, (u, _) => u.TargetItem!.Durability = u.TargetItem.MaxDurability,
            u => u.TargetItem is { } target && target.Durability < target.MaxDurability);
        Add(ComponentIds.CurseInfusion, (u, _) =>
        {
            var target = u.TargetItem!;
            target.BlessedType = BlessedType.Cursed;
            target.BlessedTypeKnown = true;
            target.UpgradeLevel++;
            var curses = CursePool(u);
            target.EnchantmentId = curses[u.Session.Random.NextInt(curses.Length)];
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "curse", u.Session.Hero.Position, BaseSoundIds.Cursed));
        }, u => CursePool(u).Length > 0);
        Add(ComponentIds.Alchemize, (u, _) =>
        {
            var target = u.TargetItem!;
            if (target.Def.Category is ItemCategories.Potion or ItemCategories.Scroll)
                u.Session.Identify(target);
            u.Session.Hero.Inventory.Consume(target);
            u.Session.Hero.AlchemyEnergy++;
        }, HasLooseTarget);
        Add(ComponentIds.Transmute, (u, _) =>
        {
            var options = Transmutations(u);
            var replacement = u.Session.CreateItem(options[u.Session.Random.NextInt(options.Length)]);
            var inventory = u.Session.Hero.Inventory;
            inventory.Consume(u.TargetItem!);
            inventory.Add(replacement);
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, replacement.Def.Id, "transmute", u.Session.Hero.Position));
        }, u => HasLooseTarget(u) && Transmutations(u).Length > 0);
        Add(ComponentIds.Summon, (u, p) =>
        {
            var center = u.TargetPosition ?? u.Session.Hero.Position;
            string mobId = p.Text(BehaviorParameters.MobId);
            foreach (var cell in center.Neighbors8().Prepend(center).Where(q => u.Session.Map.Contains(q) &&
                u.Session.Map.IsPassable(q) && u.Session.Map.BlockingActorAt(q) == null).Take(p.Int(BehaviorParameters.Count)))
            {
                var creature = u.Session.SpawnMob(mobId, cell);
                creature.GivesRewards = false;
                creature.ApplyBuff(BaseBuffIds.Apparition);
            }
            if (mobId == BaseActorIds.MagicSheep)
                u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "summon", center, BaseSoundIds.Sheep));
        });
        Add(ComponentIds.Flood, ApplyFlood);
        Add(ComponentIds.ChalicePrick, (u, _) =>
        {
            int dmg = 5 + 3 * u.Item.UpgradeLevel * u.Item.UpgradeLevel;
            u.Session.Hero.Damage(dmg, u.Item.Def.Id);
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, ItemActionKinds.Operate, u.Session.Hero.Position, BaseSoundIds.Cursed));
            if (u.Session.Hero.IsAlive)
            {
                u.Item.UpgradeLevel++;
                u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 22f, 0.35f, "#FF3344"));
            }
        }, u => u.Item.UpgradeLevel < 10 && u.Session.Hero.Hp > 5 + 3 * u.Item.UpgradeLevel * u.Item.UpgradeLevel);
        Add(ComponentIds.CloakStealth, (u, _) =>
        {
            u.Session.Hero.ApplyBuff(BaseBuffIds.Invisibility);
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, ItemActionKinds.Operate, u.Session.Hero.Position, BaseSoundIds.Meld));
        });
        Add(ComponentIds.HornEat, (u, p) =>
        {
            u.Session.Hero.ChangeHunger(p.Number(BehaviorParameters.Amount));
            u.Session.PresentationEvents.Publish(new SpellSpriteEvent(u.Session.Hero.Id, SpriteKeys.SpellFood));
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "eat", u.Session.Hero.Position, BaseSoundIds.Eat));
        });
        Add(ComponentIds.ChainsPull, ApplyChainsPull, CanChainsPull);
        Add(ComponentIds.Foresight, ApplyForesight);
        Add(ComponentIds.SandalsGrowth, (u, p) =>
        {
            foreach (var pos in u.Session.Hero.Position.Neighbors8())
                if (u.Session.Map.Contains(pos) && u.Session.Map[pos] == TerrainType.Floor) u.Session.Map[pos] = TerrainType.Grass;
            u.Session.Hero.ApplyBuff(p.Text(BehaviorParameters.BuffId));
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "plant", u.Session.Hero.Position, BaseSoundIds.Plant));
        });
        Add(ComponentIds.MysteryMeatEffect, ApplyMysteryMeat);
        Add(ComponentIds.CarpaccioEffect, ApplyCarpaccio);
        Add(ComponentIds.ThrowDamage, ApplyThrowDamage, u => u.TargetMob != null);
    }

    private static void ApplyHealHp(ItemUse u, JsonElement p)
    {
        var hero = u.Session.Hero;
        hero.Heal(p.Int(BehaviorParameters.Amount), u.Item.Def.Id);
        if (u.Item.Def.Id == BaseItemIds.PotionHealing)
        {
            foreach (var buff in hero.Buffs.Where(b =>
                         b.Def.Id is BaseBuffIds.Poison or BaseBuffIds.Bleeding or BaseBuffIds.Cripple or BaseBuffIds.Ooze).ToArray())
                buff.Detach();
            u.Session.PresentationEvents.Publish(new SplashVisualEvent(hero.Position, "#FF5566", 10));
        }
    }

    private static void ApplyBuffOnUse(ItemUse u, JsonElement p)
    {
        string buffId = p.Text(BehaviorParameters.BuffId);
        u.Session.Hero.ApplyBuff(buffId);
        string? spellKey = buffId switch
        {
            BaseBuffIds.Haste or BaseBuffIds.Stamina => SpriteKeys.SpellHaste,
            BaseBuffIds.MindVision => SpriteKeys.SpellVision,
            BaseBuffIds.Recharging => SpriteKeys.SpellCharge,
            BaseBuffIds.ArcaneArmor or BaseBuffIds.Shield => SpriteKeys.SpellPurity,
            _ => null
        };
        if (spellKey != null)
            u.Session.PresentationEvents.Publish(new SpellSpriteEvent(u.Session.Hero.Id, spellKey));
    }

    private static void ApplyRemoveCurse(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        var target = u.TargetItem!;
        if (target.IsCursed) target.BlessedType = BlessedType.Normal;
        target.BlessedTypeKnown = true;
        if (target.EnchantmentId is { } id && u.Session.Database.Enchantments.TryGet(id, out var enchant) && enchant.IsCurse)
            target.EnchantmentId = null;
        u.Session.PresentationEvents.Publish(new FlareVisualEvent(hero.Position, 14, 30f, 0.45f, "#FFFFFF"));
        u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(hero.Id, u.Item.Def.Id, "cleanse", hero.Position));
    }

    private static void ApplyEnchantment(ItemUse u, string kind)
    {
        var pool = Candidates(u, kind);
        string chosen = !string.IsNullOrEmpty(u.ChoiceParam) && pool.Contains(u.ChoiceParam, StringComparer.Ordinal)
            ? u.ChoiceParam!
            : pool[u.Session.Random.NextInt(pool.Length)];
        u.TargetItem!.EnchantmentId = chosen;
        u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 24f, 0.4f, "#88DDFF"));
        u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "enchant", u.Session.Hero.Position,
            u.Item.Def.Id == BaseItemIds.Stylus ? BaseSoundIds.Burning : null));
    }

    private static bool IsValidAugmentChoice(ItemInstance target, string choice) =>
        target.Def.Category == ItemCategories.Armor ? choice is "defense" or "evasion" : choice is "damage" or "speed";

    private static void ApplyAugmentEquipment(ItemUse u, JsonElement _)
    {
        u.TargetItem!.Augment = u.ChoiceParam;
        u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 8, 20f, 0.35f, "#FFCC66"));
        u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "enchant", u.Session.Hero.Position));
    }

    private static void ApplyStoneIntuition(ItemUse u, JsonElement _)
    {
        var target = u.TargetItem!;
        if (string.Equals(target.Def.Id, u.ChoiceParam, StringComparison.Ordinal))
        {
            u.Session.Identify(target);
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 22f, 0.35f, "#88FF88"));
        }
    }

    private static (int spent, int bonusLvl) ParseZapChoice(string? choice)
    {
        if (string.IsNullOrWhiteSpace(choice)) return (1, 0);
        var parts = choice.Split(':');
        int spent = parts.Length > 0 && int.TryParse(parts[0], out int s) ? Math.Max(1, s) : 1;
        int bonus = parts.Length > 1 && int.TryParse(parts[1], out int b) ? Math.Max(0, b) : 0;
        return (spent, bonus);
    }

    private static void ApplyZapMagicMissile(ItemUse u, JsonElement p)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var end = u.TargetPosition ?? hero.Position;
        u.Session.PresentationEvents.Publish(new BeamVisualEvent(hero.Id, hero.Position, end, "magic_missile", "#77CCFF"));
        u.TargetMob?.Damage(p.Int(BehaviorParameters.Amount) + u.Item.UpgradeLevel * 2 + bonusLvl * 2, "wand", hero);
        if (u.Session.Database.Buffs.TryGet(BaseBuffIds.MagicCharge, out _))
            hero.ApplyBuff(BaseBuffIds.MagicCharge, 15);
    }

    private static void ApplyZapFireblast(ItemUse u, JsonElement p)
    {
        var (spent, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var target = u.TargetPosition ?? hero.Position;
        float dist = 4f + spent * 2f;
        float deg = 30f + spent * 20f;
        var cone = new ConeAOE(u.Session.Map, hero.Position, target, dist, deg, BallisticaFlags.MagicBolt);
        u.Session.PresentationEvents.Publish(new ConeVisualEvent(hero.Id, hero.Position, target, cone.Cells, "fireblast"));

        int lvl = u.Item.UpgradeLevel + bonusLvl;
        int baseDmg = p.Int(BehaviorParameters.Amount) * spent + lvl * spent;
        var hitActors = new HashSet<Mob>();
        foreach (var cell in cone.Cells)
        {
            u.Session.SeedBlob(BaseBlobIds.Fire, cell, 2 + spent);
            if (u.Session.Map.BlockingActorAt(cell) is Mob { IsAlive: true } mob && hitActors.Add(mob))
            {
                mob.Damage(baseDmg, "fire", hero);
                if (!mob.IsAlive) continue;
                mob.ApplyBuff(BaseBuffIds.Burning, 4 + spent * 2);
                if (spent >= 2 && u.Session.Database.Buffs.TryGet(BaseBuffIds.Cripple, out _))
                    mob.ApplyBuff(BaseBuffIds.Cripple, 4);
                if (spent >= 3 && u.Session.Database.Buffs.TryGet(BaseBuffIds.Paralysis, out _))
                    mob.ApplyBuff(BaseBuffIds.Paralysis, 2);
            }
        }
    }

    private static void ApplyZapFrost(ItemUse u, JsonElement p)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var end = u.TargetPosition ?? hero.Position;
        u.Session.PresentationEvents.Publish(new BeamVisualEvent(hero.Id, hero.Position, end, "magic_missile", "#77EEFF"));
        u.Session.PresentationEvents.Publish(new SplashVisualEvent(end, "#88EEFF", 8));

        if (u.TargetMob is { IsAlive: true } mob)
        {
            int dmg = p.Int(BehaviorParameters.Amount) + (u.Item.UpgradeLevel + bonusLvl) * 2;
            bool inWater = u.Session.Map[mob.Position].IsWater();
            if (mob.HasTag(DefTags.Chilled)) dmg = (int)Math.Ceiling(dmg * 0.75);
            if (inWater) dmg = (int)Math.Ceiling(dmg * 1.33);
            mob.Damage(dmg, "frost", hero);
            if (!mob.IsAlive) return;
            if (inWater && u.Session.Database.Buffs.TryGet(BaseBuffIds.Frozen, out _))
                mob.ApplyBuff(BaseBuffIds.Frozen, 6);
            else
                mob.ApplyBuff(BaseBuffIds.Chilled, 8);
        }
    }

    private static void ApplyZapLightning(ItemUse u, JsonElement p)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var start = u.TargetPosition ?? hero.Position;
        var arcs = new List<(GridPoint From, GridPoint To)> { (hero.Position, start) };
        var affectedMobs = new HashSet<Mob>();
        var visitedCells = new HashSet<GridPoint> { start };
        var frontier = new Queue<(GridPoint Pos, int Hop)>();
        frontier.Enqueue((start, 0));

        if (u.Session.Map.BlockingActorAt(start) is Mob firstMob)
            affectedMobs.Add(firstMob);

        while (frontier.Count > 0)
        {
            var (cur, hop) = frontier.Dequeue();
            if (hop >= 3) continue;
            foreach (var n in cur.Neighbors8())
            {
                if (!u.Session.Map.Contains(n) || visitedCells.Contains(n)) continue;
                bool hasMob = u.Session.Map.BlockingActorAt(n) is Mob m && m.IsAlive && !affectedMobs.Contains(m);
                bool wetBridge = u.Session.Map[n].IsWater();
                if (!hasMob && !wetBridge) continue;

                visitedCells.Add(n);
                arcs.Add((cur, n));
                if (u.Session.Map.BlockingActorAt(n) is Mob targetMob)
                    affectedMobs.Add(targetMob);
                frontier.Enqueue((n, hop + 1));
            }
        }

        u.Session.PresentationEvents.Publish(new LightningArcsEvent(hero.Id, arcs));
        int lvl = u.Item.UpgradeLevel + bonusLvl;
        int baseDmg = p.Int(BehaviorParameters.Amount) + lvl * 2 + 2;
        if (hero.Position.ChebyshevDistance(start) <= 1)
            hero.Damage(Math.Max(1, baseDmg / 2), "lightning", hero);

        foreach (var mob in affectedMobs)
        {
            int dmg = u.Session.Map[mob.Position].IsWater() ? (int)Math.Round(baseDmg * 1.5) : baseDmg;
            mob.Damage(dmg, "lightning", hero);
        }
    }

    private static void ApplyZapBlastWave(ItemUse u, JsonElement p)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var center = u.TargetPosition ?? hero.Position;
        u.Session.PresentationEvents.Publish(new ExplosionVisualEvent(center, 1, "blast_wave"));

        int baseDmg = p.Int(BehaviorParameters.Amount) + (u.Item.UpgradeLevel + bonusLvl) * 2;
        int knockDist = Math.Clamp(2 + (u.Item.UpgradeLevel + bonusLvl) / 2, 2, 5);

        if (u.TargetMob is { IsAlive: true } directMob)
        {
            directMob.Damage(baseDmg, "blast", hero);
            if (directMob.IsAlive)
                u.Session.PushActorAlongRay(directMob, new Ballistica(u.Session.Map, hero.Position, directMob.Position, BallisticaFlags.WontStop), knockDist);
        }

        foreach (var cell in center.Neighbors8())
        {
            if (!u.Session.Map.Contains(cell)) continue;
            if (u.Session.Map.BlockingActorAt(cell) is Character actor && actor != u.TargetMob)
            {
                actor.Damage(Math.Max(1, baseDmg * 2 / 3), "blast", hero);
                if (actor.IsAlive)
                    u.Session.PushActorAlongRay(actor, new Ballistica(u.Session.Map, center, actor.Position, BallisticaFlags.WontStop), Math.Max(1, knockDist - 1));
            }
        }
    }

    private static void ApplyZapPrismatic(ItemUse u, JsonElement p)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var target = u.TargetPosition ?? hero.Position;
        var ray = new Ballistica(u.Session.Map, hero.Position, target, BallisticaFlags.MagicBolt);
        u.Session.PresentationEvents.Publish(new BeamVisualEvent(hero.Id, hero.Position, ray.CollisionPos, "light_ray", "#FFFFBB"));

        RevealArea(u.Session, ray.SubPath(0, ray.Dist).SelectMany(c => c.Neighbors8().Prepend(c)).Distinct());

        if (u.TargetMob is { IsAlive: true } mob)
        {
            int dmg = p.Int(BehaviorParameters.Amount) + (u.Item.UpgradeLevel + bonusLvl) * 2;
            if (mob.Def.Tags.Contains(DefTags.Undead) || mob.Def.Tags.Contains(DefTags.Demon))
                dmg = (int)Math.Round(dmg * 1.35);
            mob.Damage(dmg, "light", hero);
            if (mob.IsAlive)
                mob.ApplyBuff(BaseBuffIds.Blindness, 5 + bonusLvl);
        }
    }

    private static void ApplyZapRegrowth(ItemUse u, JsonElement config)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var target = u.TargetPosition ?? hero.Position;
        float dist = 4f + u.Item.UpgradeLevel + bonusLvl;
        var cone = new ConeAOE(u.Session.Map, hero.Position, target, dist, 50f, BallisticaFlags.MagicBolt);
        u.Session.PresentationEvents.Publish(new ConeVisualEvent(hero.Id, hero.Position, target, cone.Cells, "regrowth"));

        foreach (var cell in cone.Cells)
        {
            if (u.Session.Map[cell] == TerrainType.Floor)
                u.Session.Map[cell] = u.Session.Random.Chance(0.55) ? TerrainType.HighGrass : TerrainType.Grass;
            if (u.Session.Map.BlockingActorAt(cell) is Mob { IsAlive: true } mob && u.Session.Database.Buffs.TryGet(BaseBuffIds.Roots, out _))
                mob.ApplyBuff(BaseBuffIds.Roots, 4 + bonusLvl);
        }
        u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(hero.Id, u.Item.Def.Id, "plant", target, BaseSoundIds.Plant));
    }

    private static void ApplySplashBuff(ItemUse use, JsonElement p)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        string id = use.Item.Def.Id;

        if (id == BaseItemIds.PotionLiquidFlame) { use.Session.SeedBlob(BaseBlobIds.Fire, center, 6); return; }
        if (id == BaseItemIds.PotionFrost)
        {
            foreach (var q in center.Neighbors8().Prepend(center).Where(use.Session.Map.Contains))
                use.Session.SeedBlob(BaseBlobIds.Freezing, q, 6);
            return;
        }
        if (id == BaseItemIds.PotionParalyticGas) { use.Session.SeedBlob(BaseBlobIds.ParalyticGas, center, 25); return; }
        if (id == BaseItemIds.BlizzardBrew) { use.Session.SeedBlob(BaseBlobIds.Blizzard, center, 24); return; }
        if (id == BaseItemIds.InfernalBrew) { use.Session.SeedBlob(BaseBlobIds.Inferno, center, 24); return; }

        Splash(use, p.Text(BehaviorParameters.BuffId), p.Int(BehaviorParameters.Radius));
    }

    private static void ApplyPurifyArea(ItemUse use, JsonElement p)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        int radius = Math.Max(1, p.Int(BehaviorParameters.Radius));
        for (int y = center.Y - radius; y <= center.Y + radius; y++)
            for (int x = center.X - radius; x <= center.X + radius; x++)
            {
                var q = new GridPoint(x, y);
                if (!use.Session.Map.Contains(q)) continue;
                foreach (var blob in use.Session.ActiveBlobs)
                    blob.Clear(q);
            }
        use.Session.PresentationEvents.Publish(new SplashVisualEvent(center, "#FFFFFF", 12));
    }

    private static void ApplyDragonsBreath(ItemUse use, JsonElement _)
    {
        var hero = use.Session.Hero;
        var nearest = VisibleEnemies(use).OrderBy(m => m.Position.EuclideanDistanceSquared(hero.Position)).FirstOrDefault();
        var aim = nearest?.Position ?? new GridPoint(hero.Position.X + 1, hero.Position.Y);
        var cone = new ConeAOE(use.Session.Map, hero.Position, aim, 5.5f, 60f, BallisticaFlags.MagicBolt);
        use.Session.PresentationEvents.Publish(new ConeVisualEvent(hero.Id, hero.Position, aim, cone.Cells, "dragons_breath"));
        foreach (var cell in cone.Cells)
        {
            use.Session.SeedBlob(BaseBlobIds.Fire, cell, 5);
            if (use.Session.Map.BlockingActorAt(cell) is Mob { IsAlive: true } mob)
            {
                mob.Damage(6 + use.Session.Map.Depth, "fire", hero);
                if (mob.IsAlive) mob.ApplyBuff(BaseBuffIds.Burning, 6);
            }
        }
    }

    private static void ApplyExplosion(ItemUse use, JsonElement p)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        foreach (var cell in center.Neighbors8().Prepend(center))
        {
            if (!use.Session.Map.Contains(cell)) continue;
            if (use.Session.Map.LockAt(cell) == null && use.Session.Map.BlockAt(cell) == null && use.Session.Map[cell] is TerrainType.ClosedDoor or TerrainType.Barricade)
            {
                if (use.Session.Map.TryGetFacilityAt(cell, out var fac) && fac.Def.Tags.Contains(DefTags.Door))
                    use.Session.Map.SetFacilityState(cell, FacilityStates.Open);
                use.Session.Map[cell] = TerrainType.Floor;
            }
        }
        AreaDamage(use, p, "blast");
        if (use.Session.Hero.Position.ChebyshevDistance(center) <= 1)
            use.Session.Hero.Damage(p.Int(BehaviorParameters.Amount), "blast");
        use.Session.PresentationEvents.Publish(new ExplosionVisualEvent(center, 1, "blast_wave"));
    }

    private static void RevealArea(GameSession session, IEnumerable<GridPoint> cells, bool visibleOnly = false)
    {
        var map = session.Map;
        List<GridPoint> noticed = [];
        foreach (var pos in cells)
        {
            if (!map.Contains(pos)) continue;
            map.Explored[map.Index(pos)] = true;
            if (map.RevealSecret(pos) && (!visibleOnly || session.Hero.FieldOfView.Contains(pos)))
                noticed.Add(pos);
        }
        if (noticed.Count > 0) session.GameplayEvents.Publish(new SecretsRevealedEvent(noticed));
    }

    private static void ApplyMagicMapping(ItemUse u, JsonElement _)
    {
        var map = u.Session.Map;
        RevealArea(u.Session, new GridRect(0, 0, map.Width, map.Height).Points(), visibleOnly: true);
        u.Session.PresentationEvents.Publish(new SpellSpriteEvent(u.Session.Hero.Id, SpriteKeys.SpellMap));
    }

    private static void ApplyVisibleBuff(ItemUse u, JsonElement p)
    {
        string buffId = p.Text(BehaviorParameters.BuffId);
        if (u.Item.Def.Id == BaseItemIds.ScrollLullaby)
        {
            string targetBuff = u.Session.Database.Buffs.TryGet(BaseBuffIds.Drowsy, out _) ? BaseBuffIds.Drowsy : buffId;
            u.Session.Hero.ApplyBuff(targetBuff, 5);
            foreach (var mob in VisibleEnemies(u))
                mob.ApplyBuff(targetBuff, 5);
            u.Session.PresentationEvents.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Def.Id, "lullaby", u.Session.Hero.Position, BaseSoundIds.Lullaby));
            return;
        }

        foreach (var mob in VisibleEnemies(u))
            mob.ApplyBuff(buffId);

        if (u.Item.Def.Id == BaseItemIds.ScrollTerror)
            u.Session.PresentationEvents.Publish(new FlareVisualEvent(u.Session.Hero.Position, 14, 34f, 0.45f, "#FF4433"));
    }

    private static void ApplyRetribution(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        float power = Math.Min(4f, 4.45f * ((hero.MaxHp - hero.Hp) / (float)hero.MaxHp));
        var targets = u.Session.Mobs.Where(m => m.IsAlive && hero.FieldOfView.Contains(m.Position)).ToArray();
        u.Session.PresentationEvents.Publish(new GameMessageEvent("items.scroll_retribution.blast"));
        u.Session.PresentationEvents.Publish(new ScreenFlashEvent("#FFFFFF", 0.30f));
        foreach (var mob in targets)
        {
            int damage = (int)MathF.Floor(mob.MaxHp / 10f + mob.Hp * power * 0.225f + 0.5f);
            mob.Damage(damage, "magic", hero);
            if (mob.IsAlive) mob.ApplyBuff(BaseBuffIds.Blindness);
        }
        hero.ApplyBuff(BaseBuffIds.Weakness);
        hero.ApplyBuff(BaseBuffIds.Blindness);
    }

    private static void ApplyPsionicBlast(ItemUse u, JsonElement p)
    {
        var hero = u.Session.Hero;
        var enemies = VisibleEnemies(u);
        u.Session.PresentationEvents.Publish(new ScreenFlashEvent("#FFFFFF", 0.30f));

        int baseDmg = Math.Max(p.Int(BehaviorParameters.Amount), 20 + u.Session.Map.Depth * 4);
        int hitCount = enemies.Length;
        foreach (var mob in enemies)
            mob.Damage(baseDmg, "magic", hero);

        if (hero.IsAlive)
        {
            double reduction = Math.Pow(0.65, hitCount);
            int selfDmg = (int)Math.Round(hero.MaxHp * 0.45 * reduction);
            if (selfDmg > 0) hero.Damage(selfDmg, "magic");
            if (hero.IsAlive) hero.ApplyBuff(BaseBuffIds.Blindness, Math.Max(2, 6 - hitCount));
        }
    }

    private static void ApplyFlood(ItemUse u, JsonElement _)
    {
        var center = u.TargetPosition!.Value;
        var map = u.Session.Map;
        foreach (var cell in center.Neighbors8().Prepend(center))
        {
            if (!map.Contains(cell)) continue;
            if (map[cell] is TerrainType.Floor or TerrainType.Grass or TerrainType.HighGrass or TerrainType.TrapHidden or TerrainType.TrapVisible)
            {
                map[cell] = TerrainType.Water;
                if (u.Session.Blobs.TryGetValue(BaseBlobIds.Fire, out var fire))
                    fire.Clear(cell);
                if (map.BlockingActorAt(cell) is Character actor)
                {
                    actor.OnTerrain(TerrainType.Water);
                    if (actor is Mob mob && mob.IsAlive && cell != center)
                        u.Session.PushActorAlongRay(mob, new Ballistica(map, center, cell, BallisticaFlags.WontStop), 1);
                }
            }
        }
        u.Session.PresentationEvents.Publish(new SplashVisualEvent(center, "#44AAFF", 12));
    }

    private static bool CanChainsPull(ItemUse u)
    {
        if (u.TargetPosition is not { } pos || !u.Session.Hero.FieldOfView.Contains(pos))
            return false;
        if (u.TargetMob != null)
            return u.Session.Hero.Position.Neighbors8().Any(q => u.Session.Map.Contains(q) && u.Session.Map.IsPassable(q) && u.Session.Map.BlockingActorAt(q) == null);
        return u.Session.Map.IsPassable(pos) && u.Session.Map.BlockingActorAt(pos) == null;
    }

    private static void ApplyChainsPull(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        var ray = new Ballistica(u.Session.Map, hero.Position, u.TargetPosition!.Value, BallisticaFlags.WontStop);
        if (u.TargetMob is { } mob)
        {
            var cell = hero.Position.Neighbors8().First(q => u.Session.Map.Contains(q) && u.Session.Map.IsPassable(q) && u.Session.Map.BlockingActorAt(q) == null);
            var mobFrom = mob.Position;
            Relocate(mob, cell);
            u.Session.PresentationEvents.Publish(new ChainsVisualEvent(hero.Id, hero.Position, mobFrom, PullTarget: true));
        }
        else
        {
            var heroFrom = hero.Position;
            var dest = ray.Path[^1];
            if (!u.Session.Map.IsPassable(dest) || u.Session.Map.BlockingActorAt(dest) != null)
                dest = u.TargetPosition!.Value;
            Relocate(hero, dest);
            u.Session.PresentationEvents.Publish(new ChainsVisualEvent(hero.Id, heroFrom, dest, PullTarget: false));
        }
    }

    private static void ApplyForesight(ItemUse u, JsonElement p)
    {
        var map = u.Session.Map;
        var center = u.Session.Hero.Position;
        int radius = p.Int(BehaviorParameters.Radius);
        var revealed = new GridRect(center.X - radius, center.Y - radius, 2 * radius + 1, 2 * radius + 1)
            .Points().Where(map.Contains).ToArray();
        RevealArea(u.Session, revealed);
        u.Session.PresentationEvents.Publish(new ConeVisualEvent(u.Session.Hero.Id, center, center, revealed, "scan"));
    }

    private static void ApplyMysteryMeat(ItemUse u, JsonElement config)
    {
        var hero = u.Session.Hero;
        switch (u.Session.Random.NextInt(4))
        {
            case 0: hero.ApplyBuff(BaseBuffIds.Burning, 6); break;
            case 1:
                if (u.Session.Database.Buffs.TryGet(BaseBuffIds.Roots, out _)) hero.ApplyBuff(BaseBuffIds.Roots, 5);
                else hero.ApplyBuff(BaseBuffIds.Paralysis, 3);
                break;
            case 2: hero.ApplyBuff(BaseBuffIds.Poison, 5); break;
            default: hero.ApplyBuff(BaseBuffIds.Chilled, 8); break;
        }
    }

    private static void ApplyCarpaccio(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        switch (u.Session.Random.NextInt(4))
        {
            case 0: hero.ApplyBuff(BaseBuffIds.Invisibility, 8); break;
            case 1: hero.ApplyBuff(BaseBuffIds.Barkskin, 8); break;
            case 2: hero.CleanseNegativeBuffs(); break;
            default: hero.Heal(Math.Max(1, hero.MaxHp / 4), u.Item.Def.Id); break;
        }
    }

    private static void ApplyThrowDamage(ItemUse u, JsonElement p)
    {
        var mob = u.TargetMob!;
        var session = u.Session;
        var hero = session.Hero;
        var item = u.Item;
        int min = p.Int(BehaviorParameters.Min);
        int max = p.Int(BehaviorParameters.Max);
        if (!item.IsMissile)
        {
            session.Combat.Ranged(hero, mob, min, max, item.UpgradeLevel, "throw", item);
            return;
        }

        int strengthDifference = (int)hero.Stats.GetFinal(BaseStatIds.Strength) - item.StrengthRequirement;
        double distanceFactor = u.IsCircleBackHit || hero.Position.ChebyshevDistance(mob.Position) != 1 ? 1.5 : 0.5;
        double accuracy = hero.Stats.GetFinal(BaseStatIds.Accuracy) * distanceFactor / Math.Pow(1.5, Math.Max(0, -strengthDifference));
        double evasion = mob.Stats.GetFinal(BaseStatIds.Evasion);
        bool surprise = session.Combat.CanSurprise(hero, mob);
        mob.AlertOnAttack(hero);
        if (!surprise && (accuracy + evasion <= 0 || !session.Random.Chance(accuracy / (accuracy + evasion))))
        {
            session.GameplayEvents.Publish(new CombatEvent(hero.Id, mob.Id, false, false, 0, "combat.miss", "throw"));
            return;
        }

        int tier = Math.Max(1, item.Def.Tier);
        min = Math.Max(0, min + (tier == 1 ? 1 : 2) * item.UpgradeLevel);
        max = Math.Max(min, max + Math.Max(2, tier) * item.UpgradeLevel);
        if (surprise)
            min += (int)Math.Round((max - min) * item.ExtraNumber(ItemValueKeys.SurpriseMinRatio), MidpointRounding.AwayFromZero);
        int Roll(int lo, int hi) => lo + (int)((session.Random.NextFloat() + session.Random.NextFloat()) * 0.5d * (hi - lo + 1));
        double factor = item.Augment switch { "damage" => 1.5, "speed" => 0.7, _ => 1 };
        int damage = (int)Math.Round(Roll(min, max) * factor, MidpointRounding.AwayFromZero);
        if (strengthDifference > 0) damage += Roll(0, strengthDifference);
        int before = mob.Hp;
        u.ProjectileHit = true;
        session.Combat.Strike(hero, mob, damage, "throw", surprise, weapon: item);

        if (!mob.IsAlive || !item.Def.Extra.TryGetValue(ItemValueKeys.OnHitBuff, out var effect)) return;
        string id = effect.Text(ItemValueKeys.Id);
        if (effect.TryGetProperty(ItemValueKeys.DamageFactor, out var scale))
        {
            float level = MathF.Round((before - mob.Hp) * scale.GetSingle(), MidpointRounding.AwayFromZero);
            if (level <= 0) return;
            mob.ApplyBuff(id, -1);
            MissileBleeding.SetLevel(mob.Buffs.First(b => b.Def.Id == id), level);
        }
        else mob.ApplyBuff(id, effect.Int(ItemValueKeys.Duration));
    }

    private static bool HasLooseTarget(ItemUse use) => use.TargetItem is { Bag: null } item && item != use.Item
        && use.Session.Hero.Inventory.EquippedSlotOf(item) == null;

    private static string[] Transmutations(ItemUse use) => use.Session.Database.Items
        .Where(d => d.Category == use.TargetItem!.Def.Category && d.Subcategory == use.TargetItem.Def.Subcategory && d.Id != use.TargetItem.Def.Id)
        .Where(d => !d.IsDeveloper && d.Bag == null && use.Session.Hero.Inventory.CanAdd(
            new ItemInstance(string.Empty, d) { Identification = use.Session.IdentificationState }, use.TargetItem))
        .Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();

    private static string[] CursePool(ItemUse use)
    {
        var kind = use.TargetItem?.Def.Category switch
        {
            ItemCategories.Armor => EnchantmentKinds.ArmorCurse,
            ItemCategories.Weapon or ItemCategories.Gun or ItemCategories.Missile or ItemCategories.Wand => EnchantmentKinds.WeaponCurse,
            _ => null
        };
        return use.Session.Database.Enchantments.Where(e => e.IsCurse && e.Kind == kind).Select(e => e.Id).Order(StringComparer.Ordinal).ToArray();
    }

    private static Mob[] VisibleEnemies(ItemUse use) => use.Session.Mobs.Where(m =>
        use.Session.Hero.FieldOfView.Contains(m.Position) && !m.Def.Tags.Contains(DefTags.Summoned)).ToArray();

    private static void Splash(ItemUse use, string buff, int radius)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        foreach (var mob in use.Session.Mobs.Where(m => m.Position.ChebyshevDistance(center) <= radius).ToArray())
            mob.ApplyBuff(buff);
        if (use.TargetPosition != null && use.Session.Hero.Position.ChebyshevDistance(center) <= radius)
            use.Session.Hero.ApplyBuff(buff);
    }

    private static void Teleport(Character actor)
    {
        var map = actor.Session.Map;
        var cells = Enumerable.Range(0, map.Terrain.Count).Select(i => new GridPoint(i % map.Width, i / map.Width))
            .Where(p => map.IsPassable(p) && map.BlockingActorAt(p) == null).ToArray();
        if (cells.Length > 0) Relocate(actor, cells[actor.Session.Random.NextInt(cells.Length)]);
    }

    internal static void Relocate(Character actor, GridPoint pos)
    {
        var from = actor.Position;
        if (actor.Session.Map.TryMoveActor(actor, pos))
        {
            actor.OnTerrain(actor.Session.Map[pos]);
            actor.Session.GameplayEvents.Publish(new MoveEvent(actor.Id, from, pos));
        }
    }

    private static string[] Candidates(ItemUse u, string kind) => u.Session.Database.Enchantments
        .Where(e => e.Kind == kind && !e.IsCurse && e.Id != u.TargetItem!.EnchantmentId)
        .Select(e => e.Id).Order(StringComparer.Ordinal).ToArray();

    private static void AreaDamage(ItemUse use, JsonElement p, string kind)
    {
        if (use.TargetPosition is not { } center) return;
        foreach (var mob in use.Session.Mobs.Where(m => m.Position.ChebyshevDistance(center) <= 1).ToArray())
            mob.Damage(p.Int(BehaviorParameters.Amount) + use.Item.UpgradeLevel, kind, use.Session.Hero);
    }

    private static void LightTorch(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        void Remove(string id) => hero.Buffs.FirstOrDefault(b => b.Def.Id == id)?.Detach();
        if (u.Item.IsCursed && u.Session.Random.Chance(0.20))
        {
            Remove(BaseBuffIds.Light);
            hero.ApplyBuff(BaseBuffIds.Blindness);
            return;
        }
        int duration = u.Session.Database.Buffs[BaseBuffIds.Light].DefaultDuration;
        double multiplier = u.Item.BlessedType switch
        { BlessedType.Divine => 2, BlessedType.Blessed => 1.4, BlessedType.Cursed => 0.8, _ => 1 };
        int granted = (int)Math.Round((duration > 0 ? duration : 250) * multiplier);
        if (hero.Buffs.FirstOrDefault(b => b.Def.Id == BaseBuffIds.Light) is { } existing)
            granted = Math.Max(existing.Remaining, granted);
        hero.ApplyBuff(BaseBuffIds.Light, granted);
        if (u.Item.BlessedType is BlessedType.Blessed or BlessedType.Divine && u.Session.Random.Chance(0.20))
        {
            Remove(BaseBuffIds.Blindness);
            hero.ApplyBuff(BaseBuffIds.MindVision);
        }
    }
}
