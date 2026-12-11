using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Events;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Pathfinding;

namespace HelveticRolls.Core.Behaviors;

internal static class ItemBehaviors
{
    private sealed class Effect(Action<ItemUse, JsonElement> apply, Func<ItemUse, bool>? allowed = null)
        : IItemUseBehavior
    {
        public bool CanUse(ItemUse use, JsonElement p) => allowed?.Invoke(use) ?? true;
        public void Use(ItemUse use, JsonElement p) => apply(use, p);
    }

    internal static bool CanSelectTarget(ItemUse use)
    {
        var target = use.TargetItem!;
        var def = target.Definition;
        bool gear = def.Category is "weapon" or "gun" or "missile" or "armor";
        return use.Item.Definition.TargetFilter switch
        {
            "upgradable" => (gear || def.Category is "wand" or "ring") && !def.Tags.Contains("non_upgradable"),
            "unidentified" => !target.IsIdentified,
            "cursed_or_uncertain" => (gear || def.Category is "wand" or "ring" or "artifact" or "misc_equipment")
                && (target.IsCursed || !target.BlessedTypeKnown || !target.IsIdentified ||
                    target.EnchantmentId is {} id && use.Session.Database.Enchantments.TryGet(id, out var e) && e.IsCurse),
            "transmutable" => HasLooseTarget(use)
                && (gear || def.Category is "ring" or "wand" or "scroll" or "potion" or "artifact")
                && (target.Quantity == 1 || use.Session.Hero.Inventory.Items.Count < use.Session.Hero.Inventory.Capacity)
                && Transmutations(use).Length > 0,
            "enchantable" => gear && Candidates(use, EnchantKind(target)).Length > 0,
            "stylus_target" => def.Category == "armor" && target.IsIdentified && !target.IsCursed
                && Candidates(use, "armor_glyph").Length > 0,
            "augmentable" => gear,
            "unknown_blessing" => !target.BlessedTypeKnown,
            "unidentified_consumable" => !target.IsIdentified && def.Category is "potion" or "scroll" or "ring",
            "wand" => def.Category == "wand",
            "damaged_missile" => target.IsMissile && target.Durability < target.MaxDurability,
            "curse_infusion_target" => (gear || def.Category == "wand") && CursePool(use).Length > 0,
            "alchemize_target" => HasLooseTarget(use) && AlchemyRecipeMatcher.GetEnergyValue(def) > 0,
            null => LegacyTargetAllowed(use),
            _ => false
        };
    }

    private static bool LegacyTargetAllowed(ItemUse use)
    {
        var hooks = use.Session.Behaviors.Bind<IItemUseBehavior>(use.Item.Definition.Behaviors, "use").ToArray();
        return hooks.Any(h => !h.Behavior.CanUse(use with { TargetItem = null }, h.Params))
            && hooks.All(h => h.Behavior.CanUse(use, h.Params));
    }

    private static string EnchantKind(ItemInstance target) =>
        target.Definition.Category == "armor" ? "armor_glyph" : "weapon_enchant";

    internal static void Register(IBehaviorRegistry registry)
    {
        void Add(string id, Action<ItemUse, JsonElement> apply, Func<ItemUse, bool>? allowed = null) =>
            registry.Register<IItemUseBehavior>(id, new Effect(apply, allowed));

        Add("heal_hp", ApplyHealHp);
        Add("restore_hunger", (u, p) => u.Session.Hero.ChangeHunger(p.Number("amount")));
        Add("upgrade_equipment", (u, p) =>
        {
            u.TargetItem!.UpgradeLevel += p.Int("amount");
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 26f, 0.35f, "#66FF88"));
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "upgrade", u.Session.Hero.Position, "meld"));
        }, u => u.TargetItem is {} target && (target.IsMissile || target.Definition.Category == "wand" || Inventory.TrySlot(target, out _)));

        Add("identify_item", (u, _) => u.Session.Identify(u.TargetItem!),
            u => u.TargetItem is { IsIdentified: false } && u.TargetItem != u.Item);

        Add("apply_buff_on_use", ApplyBuffOnUse);

        Add("increase_stat", (u, p) =>
        {
            var stats = u.Session.Hero.Stats;
            string stat = p.Text("stat_id");
            stats.SetBase(stat, stats.GetBase(stat) + p.Number("amount"));
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 8, 22f, 0.35f, "#FFCC55"));
        });

        Add("gain_alchemy_energy", (u, p) => u.Session.Hero.AlchemyEnergy += Math.Max(0, p.Int("amount")));

        Add("drink_waterskin", (u, _) =>
        {
            var hero = u.Session.Hero;
            int perDrop = u.Session.DewHealing;
            int drops = Math.Min(u.Item.Charges, (hero.MaxHp - hero.Hp + perDrop - 1) / perDrop);
            u.Item.Charges -= drops;
            hero.Heal(drops * perDrop, u.Item.Definition.Id);
        }, u => u.Item.Charges > 0 && u.Session.Hero.Hp < u.Session.Hero.MaxHp);

        Add("light_torch", LightTorch, u => u.Session.Database.Buffs.TryGet("base:light", out _));

        Add("steel_handgun_reload", (u, _) =>
        {
            u.Session.Hero.ChangeHunger(-10);
            u.Session.Hero.ApplyBuff("base:mind_vision", 3);
        });

        Add("scroll_remove_curse", ApplyRemoveCurse,
            u => u.TargetItem != null);

        foreach (string action in new[] { "stone_enchantment", "stylus" })
            Add(action, (u, _) => ApplyEnchantment(u, EnchantKind(u.TargetItem!)),
                u => u.TargetItem is {} target && (action == "stylus" ? target.Definition.Category == "armor"
                    : target.Definition.Category is "weapon" or "gun" or "armor" or "missile")
                    && Candidates(u, EnchantKind(target)).Length > 0);

        Add("augment_equipment", ApplyAugmentEquipment,
            u => u.TargetItem != null && u.ChoiceParam != null && IsValidAugmentChoice(u.TargetItem, u.ChoiceParam));

        Add("detect_magic", (u, _) =>
        {
            u.TargetItem!.BlessedTypeKnown = true;
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 8, 18f, 0.3f, "#66CCFF"));
        }, u => u.TargetItem != null && u.TargetItem != u.Item);

        Add("stone_intuition", ApplyStoneIntuition,
            u => u.TargetItem is { IsIdentified: false } && u.TargetItem != u.Item && !string.IsNullOrWhiteSpace(u.ChoiceParam));

        Add("zap_damage", ApplyZapMagicMissile);
        Add("zap_fire", ApplyZapFireblast);
        Add("zap_frost", ApplyZapFrost);
        Add("zap_lightning", ApplyZapLightning);
        Add("zap_blast", ApplyZapBlastWave);
        Add("zap_prismatic", ApplyZapPrismatic);
        Add("zap_regrowth", ApplyZapRegrowth);

        Add("splash_buff", ApplySplashBuff);
        Add("shatter_blob", (u, p) =>
        {
            var center = u.TargetPosition ?? u.Session.Hero.Position;
            string blobId = p.Text("blob_id");
            int vol = Math.Max(4, p.Int("volume"));
            u.Session.SeedBlob(blobId, center, vol);
        });
        Add("seed_gas", (u, p) =>
        {
            var center = u.TargetPosition ?? u.Session.Hero.Position;
            u.Session.SeedBlob("base:toxic_gas", center, p.Int("volume"));
        });
        Add("purify_area", ApplyPurifyArea);
        Add("dragons_breath", ApplyDragonsBreath);

        Add("explosion", ApplyExplosion);
        Add("blink", (u, _) =>
        {
            var destination = u.TargetPosition!.Value;
            var map = u.Session.Map;
            var cells = destination.Neighbors8().OrderBy(q => q.EuclideanDistanceSquared(u.Session.Hero.Position)).Prepend(destination);
            foreach (var cell in cells.Where(q => map.Contains(q) && map.IsPassable(q) && map.BlockingActorAt(q) == null).Take(1))
            {
                Relocate(u.Session.Hero, cell);
                u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "blink", cell, "teleport"));
            }
        });
        Add("teleport", (u, _) =>
        {
            Teleport(u.Session.Hero);
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "teleport", u.Session.Hero.Position, "teleport"));
        });
        Add("phase_shift", (u, _) =>
        {
            if (u.TargetMob is { } mob)
            {
                Teleport(mob);
                u.Session.Events.Publish(new ItemVisualActionEvent(mob.Id, u.Item.Definition.Id, "teleport", mob.Position, "teleport"));
            }
        });
        Add("magic_mapping", ApplyMagicMapping);
        Add("charge_gear", (u, _) =>
        {
            foreach (var item in u.Session.Hero.Inventory.Items.Where(i => i.Definition.Category is "wand" or "artifact" || i.Definition.Subcategory == "wand"))
                if (item.Charges < item.MaxCharges) item.Charges++;
            u.Session.Events.Publish(new SpellSpriteEvent(u.Session.Hero.Id, "charge"));
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "charge", u.Session.Hero.Position, "chargeup"));
        });
        Add("visible_buff", ApplyVisibleBuff);
        Add("blast_visible", ApplyPsionicBlast);
        Add("cleanse", (u, _) =>
        {
            foreach (var buff in u.Session.Hero.Buffs.Where(b => b.Definition.IsNegative).ToArray()) buff.Detach();
            if (u.Item.Definition.Id == "base:potion_purity")
                u.Session.Events.Publish(new SpellSpriteEvent(u.Session.Hero.Id, "purity"));
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 24f, 0.35f, "#FFFFFF"));
        });
        Add("gain_level", (u, _) =>
        {
            u.Session.Hero.GainExperience(u.Session.Hero.ExperienceToNextLevel);
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 12, 28f, 0.45f, "#FFE044"));
        });
        Add("divination", (u, _) =>
        {
            foreach (var item in u.Session.Hero.Inventory.Items.Where(i => !i.IsIdentified && i != u.Item).Take(4).ToArray())
                u.Session.Identify(item);
        });
        Add("resin", (u, _) =>
        {
            u.TargetItem!.UpgradeLevel++;
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 22f, 0.35f, "#66EEFF"));
        }, u => u.TargetItem?.Definition.Category == "wand");
        Add("repair", (u, _) => u.TargetItem!.Durability = u.TargetItem.MaxDurability,
            u => u.TargetItem is { } target && target.Durability < target.MaxDurability);
        Add("curse_infusion", (u, _) =>
        {
            var target = u.TargetItem!;
            target.BlessedType = BlessedType.Cursed;
            target.BlessedTypeKnown = true;
            target.UpgradeLevel++;
            var curses = CursePool(u);
            target.EnchantmentId = curses[u.Session.Random.NextInt(curses.Length)];
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "curse", u.Session.Hero.Position, "cursed"));
        }, u => CursePool(u).Length > 0);
        Add("alchemize", (u, _) =>
        {
            u.Session.Hero.Inventory.Consume(u.TargetItem!);
            u.Session.Hero.AlchemyEnergy++;
        }, HasLooseTarget);
        Add("transmute", (u, _) =>
        {
            var options = Transmutations(u);
            var replacement = u.Session.CreateItem(options[u.Session.Random.NextInt(options.Length)]);
            var inventory = u.Session.Hero.Inventory;
            inventory.Consume(u.TargetItem!);
            inventory.Add(replacement);
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, replacement.Definition.Id, "transmute", u.Session.Hero.Position, "meld"));
        }, u => HasLooseTarget(u) && (u.TargetItem!.Quantity == 1 || u.Session.Hero.Inventory.Items.Count < u.Session.Hero.Inventory.Capacity)
            && Transmutations(u).Length > 0);
        Add("summon", (u, p) =>
        {
            var center = u.TargetPosition ?? u.Session.Hero.Position;
            string mobId = p.Text("mob_id");
            foreach (var cell in center.Neighbors8().Prepend(center).Where(q => u.Session.Map.Contains(q) &&
                u.Session.Map.IsPassable(q) && u.Session.Map.BlockingActorAt(q) == null).Take(p.Int("count")))
            {
                var creature = u.Session.SpawnMob(mobId, cell);
                creature.GivesRewards = false;
                creature.ApplyBuff("base:apparition");
            }
            if (mobId == "base:magic_sheep")
                u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "summon", center, "sheep"));
        });
        Add("flood", ApplyFlood);
        Add("chalice_prick", (u, _) =>
        {
            int dmg = 5 + 3 * u.Item.UpgradeLevel * u.Item.UpgradeLevel;
            u.Session.Hero.Damage(dmg, u.Item.Definition.Id);
            if (u.Session.Hero.IsAlive)
            {
                u.Item.UpgradeLevel++;
                u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 22f, 0.35f, "#FF3344"));
            }
        }, u => u.Item.UpgradeLevel < 10 && u.Session.Hero.Hp > 5 + 3 * u.Item.UpgradeLevel * u.Item.UpgradeLevel);
        Add("cloak_stealth", (u, _) => u.Session.Hero.ApplyBuff("base:invisibility"));
        Add("horn_eat", (u, p) =>
        {
            u.Session.Hero.ChangeHunger(p.Number("amount"));
            u.Session.Events.Publish(new SpellSpriteEvent(u.Session.Hero.Id, "food"));
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "eat", u.Session.Hero.Position, "eat"));
        });
        Add("chains_pull", ApplyChainsPull, CanChainsPull);
        Add("foresight", ApplyForesight);
        Add("sandals_growth", (u, p) =>
        {
            foreach (var pos in u.Session.Hero.Position.Neighbors8())
                if (u.Session.Map.Contains(pos) && u.Session.Map[pos] == TerrainType.Floor) u.Session.Map[pos] = TerrainType.Grass;
            u.Session.Hero.ApplyBuff(p.Text("buff_id"));
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "plant", u.Session.Hero.Position, "plant"));
        });
        Add("mystery_meat_effect", ApplyMysteryMeat);
        Add("carpaccio_effect", ApplyCarpaccio);
        Add("throw_damage", ApplyThrowDamage, u => u.TargetMob != null);
    }

    private static void ApplyHealHp(ItemUse u, JsonElement p)
    {
        var hero = u.Session.Hero;
        hero.Heal(p.Int("amount"), u.Item.Definition.Id);
        if (u.Item.Definition.Id == "base:potion_healing")
        {
            foreach (var buff in hero.Buffs.Where(b => b.Definition.Id is "base:poison" or "base:bleeding" or "base:cripple" or "base:ooze").ToArray())
                buff.Detach();
            u.Session.Events.Publish(new SplashVisualEvent(hero.Position, "#FF5566", 10));
        }
    }

    private static void ApplyBuffOnUse(ItemUse u, JsonElement p)
    {
        string buffId = p.Text("buff_id");
        u.Session.Hero.ApplyBuff(buffId);
        string? spellKey = buffId switch
        {
            "base:haste" or "base:stamina" => "haste",
            "base:mind_vision" => "vision",
            "base:recharging" => "charge",
            "base:arcane_armor" or "base:shield" => "purity",
            _ => null
        };
        if (spellKey != null)
            u.Session.Events.Publish(new SpellSpriteEvent(u.Session.Hero.Id, spellKey));
    }

    private static void ApplyRemoveCurse(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        var target = u.TargetItem!;
        if (target.IsCursed) target.BlessedType = BlessedType.Normal;
        target.BlessedTypeKnown = true;
        if (target.EnchantmentId is { } id && u.Session.Database.Enchantments.TryGet(id, out var enchant) && enchant.IsCurse)
            target.EnchantmentId = null;
        u.Session.Events.Publish(new FlareVisualEvent(hero.Position, 14, 30f, 0.45f, "#FFFFFF"));
        u.Session.Events.Publish(new ItemVisualActionEvent(hero.Id, u.Item.Definition.Id, "cleanse", hero.Position, "secret"));
    }

    private static void ApplyEnchantment(ItemUse u, string kind)
    {
        var pool = Candidates(u, kind);
        string chosen = !string.IsNullOrEmpty(u.ChoiceParam) && pool.Contains(u.ChoiceParam, StringComparer.Ordinal)
            ? u.ChoiceParam!
            : pool[u.Session.Random.NextInt(pool.Length)];
        u.TargetItem!.EnchantmentId = chosen;
        u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 24f, 0.4f, "#88DDFF"));
        u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "enchant", u.Session.Hero.Position, "secret"));
    }

    private static bool IsValidAugmentChoice(ItemInstance target, string choice) =>
        target.Definition.Category == "armor" ? choice is "defense" or "evasion" : choice is "damage" or "speed";

    private static void ApplyAugmentEquipment(ItemUse u, JsonElement _)
    {
        u.TargetItem!.Augment = u.ChoiceParam;
        u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 8, 20f, 0.35f, "#FFCC66"));
        u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "enchant", u.Session.Hero.Position, "meld"));
    }

    private static void ApplyStoneIntuition(ItemUse u, JsonElement _)
    {
        var target = u.TargetItem!;
        if (string.Equals(target.Definition.Id, u.ChoiceParam, StringComparison.Ordinal))
        {
            u.Session.Identify(target);
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 10, 22f, 0.35f, "#88FF88"));
        }
        else
        {
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "operate", u.Session.Hero.Position, "miss"));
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
        u.Session.Events.Publish(new BeamVisualEvent(hero.Id, hero.Position, end, "magic_missile", "#77CCFF"));
        u.TargetMob?.Damage(p.Int("amount") + u.Item.UpgradeLevel * 2 + bonusLvl * 2, "wand", hero);
        if (u.Session.Database.Buffs.TryGet("base:magic_charge", out _))
            hero.ApplyBuff("base:magic_charge", 15);
    }

    private static void ApplyZapFireblast(ItemUse u, JsonElement p)
    {
        var (spent, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var target = u.TargetPosition ?? hero.Position;
        float dist = 4f + spent * 2f;
        float deg = 30f + spent * 20f;
        var cone = new ConeAOE(u.Session.Map, hero.Position, target, dist, deg, BallisticaFlags.MagicBolt);
        u.Session.Events.Publish(new ConeVisualEvent(hero.Id, hero.Position, target, cone.Cells, "fireblast"));

        int lvl = u.Item.UpgradeLevel + bonusLvl;
        int baseDmg = p.Int("amount") * spent + lvl * spent;
        var hitActors = new HashSet<Mob>();
        foreach (var cell in cone.Cells)
        {
            u.Session.SeedBlob("base:fire", cell, 2 + spent);
            if (u.Session.Map.BlockingActorAt(cell) is Mob { IsAlive: true } mob && hitActors.Add(mob))
            {
                mob.Damage(baseDmg, "fire", hero);
                if (!mob.IsAlive) continue;
                mob.ApplyBuff("base:burning", 4 + spent * 2);
                if (spent >= 2 && u.Session.Database.Buffs.TryGet("base:cripple", out _))
                    mob.ApplyBuff("base:cripple", 4);
                if (spent >= 3 && u.Session.Database.Buffs.TryGet("base:paralysis", out _))
                    mob.ApplyBuff("base:paralysis", 2);
            }
        }
    }

    private static void ApplyZapFrost(ItemUse u, JsonElement p)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var end = u.TargetPosition ?? hero.Position;
        u.Session.Events.Publish(new BeamVisualEvent(hero.Id, hero.Position, end, "magic_missile", "#77EEFF"));
        u.Session.Events.Publish(new SplashVisualEvent(end, "#88EEFF", 8));

        if (u.TargetMob is { IsAlive: true } mob)
        {
            int dmg = p.Int("amount") + (u.Item.UpgradeLevel + bonusLvl) * 2;
            bool inWater = u.Session.Map[mob.Position].IsWater();
            if (mob.HasTag("chilled")) dmg = (int)Math.Ceiling(dmg * 0.75);
            if (inWater) dmg = (int)Math.Ceiling(dmg * 1.33);
            mob.Damage(dmg, "frost", hero);
            if (!mob.IsAlive) return;
            if (inWater && u.Session.Database.Buffs.TryGet("base:frozen", out _))
                mob.ApplyBuff("base:frozen", 6);
            else
                mob.ApplyBuff("base:chilled", 8);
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

        u.Session.Events.Publish(new LightningArcsEvent(hero.Id, arcs));
        int lvl = u.Item.UpgradeLevel + bonusLvl;
        int baseDmg = p.Int("amount") + lvl * 2 + 2;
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
        u.Session.Events.Publish(new ExplosionVisualEvent(center, 1, "blast_wave"));

        int baseDmg = p.Int("amount") + (u.Item.UpgradeLevel + bonusLvl) * 2;
        int knockDist = Math.Clamp(2 + (u.Item.UpgradeLevel + bonusLvl) / 2, 2, 5);

        // Push impacted target along wand ray; push adjacent targets radially outward.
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
        u.Session.Events.Publish(new BeamVisualEvent(hero.Id, hero.Position, ray.CollisionPos, "light_ray", "#FFFFBB"));

        // Reveal hidden traps and hidden doors along beam and neighbors.
        var map = u.Session.Map;
        foreach (var cell in ray.SubPath(0, ray.Dist).SelectMany(c => c.Neighbors8().Prepend(c)).Distinct())
        {
            if (!map.Contains(cell)) continue;
            map.Explored[map.Index(cell)] = true;
            if (map[cell] == TerrainType.TrapHidden)
                map[cell] = TerrainType.TrapVisible;
            if (map.TryGetFacilityAt(cell, out var fac) && fac.State == "hidden"
                && fac.Definition.Tags.Contains("door") && fac.Definition.States.ContainsKey("closed"))
                map.SetFacilityState(cell, "closed");
        }

        if (u.TargetMob is { IsAlive: true } mob)
        {
            int dmg = p.Int("amount") + (u.Item.UpgradeLevel + bonusLvl) * 2;
            if (mob.Template.Tags.Contains("undead") || mob.Template.Tags.Contains("demon"))
                dmg = (int)Math.Round(dmg * 1.35);
            mob.Damage(dmg, "light", hero);
            if (mob.IsAlive)
                mob.ApplyBuff("base:blindness", 5 + bonusLvl);
        }
    }

    private static void ApplyZapRegrowth(ItemUse u, JsonElement parameters)
    {
        var (_, bonusLvl) = ParseZapChoice(u.ChoiceParam);
        var hero = u.Session.Hero;
        var target = u.TargetPosition ?? hero.Position;
        float dist = 4f + u.Item.UpgradeLevel + bonusLvl;
        var cone = new ConeAOE(u.Session.Map, hero.Position, target, dist, 50f, BallisticaFlags.MagicBolt);
        u.Session.Events.Publish(new ConeVisualEvent(hero.Id, hero.Position, target, cone.Cells, "regrowth"));

        foreach (var cell in cone.Cells)
        {
            if (u.Session.Map[cell] == TerrainType.Floor)
                u.Session.Map[cell] = u.Session.Random.Chance(0.55) ? TerrainType.HighGrass : TerrainType.Grass;
            if (u.Session.Map.BlockingActorAt(cell) is Mob { IsAlive: true } mob && u.Session.Database.Buffs.TryGet("base:roots", out _))
                mob.ApplyBuff("base:roots", 4 + bonusLvl);
        }
        u.Session.Events.Publish(new ItemVisualActionEvent(hero.Id, u.Item.Definition.Id, "plant", target, "plant"));
    }

    private static void ApplySplashBuff(ItemUse use, JsonElement p)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        string id = use.Item.Definition.Id;

        if (id == "base:potion_liquid_flame")
        {
            use.Session.SeedBlob("base:fire", center, 6);
            return;
        }
        if (id == "base:potion_frost")
        {
            foreach (var q in center.Neighbors8().Prepend(center).Where(use.Session.Map.Contains))
                use.Session.SeedBlob("base:freezing", q, 6);
            return;
        }
        if (id == "base:potion_paralytic_gas")
        {
            use.Session.SeedBlob("base:paralytic_gas", center, 25);
            return;
        }
        if (id == "base:blizzard_brew")
        {
            use.Session.SeedBlob("base:blizzard", center, 24);
            return;
        }
        if (id == "base:infernal_brew")
        {
            use.Session.SeedBlob("base:inferno", center, 24);
            return;
        }

        Splash(use, p.Text("buff_id"), p.Int("radius"));
    }

    private static void ApplyPurifyArea(ItemUse use, JsonElement p)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        int radius = Math.Max(1, p.Int("radius"));
        for (int y = center.Y - radius; y <= center.Y + radius; y++)
            for (int x = center.X - radius; x <= center.X + radius; x++)
            {
                var q = new GridPoint(x, y);
                if (!use.Session.Map.Contains(q)) continue;
                foreach (var blob in use.Session.ActiveBlobs)
                    blob.Clear(q);
            }
        use.Session.Events.Publish(new SplashVisualEvent(center, "#FFFFFF", 12));
    }

    private static void ApplyDragonsBreath(ItemUse use, JsonElement _)
    {
        var hero = use.Session.Hero;
        var nearest = VisibleEnemies(use).OrderBy(m => m.Position.EuclideanDistanceSquared(hero.Position)).FirstOrDefault();
        var aim = nearest?.Position ?? new GridPoint(hero.Position.X + 1, hero.Position.Y);
        var cone = new ConeAOE(use.Session.Map, hero.Position, aim, 5.5f, 60f, BallisticaFlags.MagicBolt);
        use.Session.Events.Publish(new ConeVisualEvent(hero.Id, hero.Position, aim, cone.Cells, "dragons_breath"));
        foreach (var cell in cone.Cells)
        {
            use.Session.SeedBlob("base:fire", cell, 5);
            if (use.Session.Map.BlockingActorAt(cell) is Mob { IsAlive: true } mob)
            {
                mob.Damage(6 + use.Session.Map.Depth, "fire", hero);
                if (mob.IsAlive) mob.ApplyBuff("base:burning", 6);
            }
        }
    }

    private static void ApplyExplosion(ItemUse use, JsonElement p)
    {
        var center = use.TargetPosition ?? use.Session.Hero.Position;
        foreach (var cell in center.Neighbors8().Prepend(center))
        {
            if (!use.Session.Map.Contains(cell)) continue;
            if (use.Session.Map[cell] is TerrainType.ClosedDoor or TerrainType.Barricade)
            {
                if (use.Session.Map.TryGetFacilityAt(cell, out var fac) && fac.Definition.Tags.Contains("door"))
                    use.Session.Map.SetFacilityState(cell, "open");
                use.Session.Map[cell] = TerrainType.Floor;
            }
        }
        AreaDamage(use, p, "blast");
        if (use.Session.Hero.Position.ChebyshevDistance(center) <= 1)
            use.Session.Hero.Damage(p.Int("amount"), "blast");
        use.Session.Events.Publish(new ExplosionVisualEvent(center, 1, "blast_wave"));
    }

    private static void ApplyMagicMapping(ItemUse u, JsonElement _)
    {
        var map = u.Session.Map;
        Array.Fill(map.Explored, true);
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var pos = new GridPoint(x, y);
                if (map[pos] == TerrainType.TrapHidden)
                    map[pos] = TerrainType.TrapVisible;
                if (map.TryGetFacilityAt(pos, out var fac) && fac.State == "hidden"
                    && fac.Definition.Tags.Contains("door") && fac.Definition.States.ContainsKey("closed"))
                    map.SetFacilityState(pos, "closed");
            }
        u.Session.Events.Publish(new SpellSpriteEvent(u.Session.Hero.Id, "map"));
        u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "magic_mapping", u.Session.Hero.Position, "secret"));
    }

    private static void ApplyVisibleBuff(ItemUse u, JsonElement p)
    {
        string buffId = p.Text("buff_id");
        if (u.Item.Definition.Id == "base:scroll_lullaby")
        {
            string targetBuff = u.Session.Database.Buffs.TryGet("base:drowsy", out _) ? "base:drowsy" : buffId;
            u.Session.Hero.ApplyBuff(targetBuff, 5);
            foreach (var mob in VisibleEnemies(u))
                mob.ApplyBuff(targetBuff, 5);
            u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "lullaby", u.Session.Hero.Position, "lullaby"));
            return;
        }

        foreach (var mob in VisibleEnemies(u))
            mob.ApplyBuff(buffId);

        if (u.Item.Definition.Id == "base:scroll_terror")
            u.Session.Events.Publish(new FlareVisualEvent(u.Session.Hero.Position, 14, 34f, 0.45f, "#FF4433"));
    }

    private static void ApplyPsionicBlast(ItemUse u, JsonElement p)
    {
        var hero = u.Session.Hero;
        var enemies = VisibleEnemies(u);
        u.Session.Events.Publish(new ScreenFlashEvent("#FFFFFF", 0.30f));

        int baseDmg = Math.Max(p.Int("amount"), 20 + u.Session.Map.Depth * 4);
        int hitCount = enemies.Length;
        foreach (var mob in enemies)
            mob.Damage(baseDmg, "magic", hero);

        if (hero.IsAlive)
        {
            double reduction = Math.Pow(0.65, hitCount);
            int selfDmg = (int)Math.Round(hero.MaxHp * 0.45 * reduction);
            if (selfDmg > 0) hero.Damage(selfDmg, "magic");
            if (hero.IsAlive) hero.ApplyBuff("base:blindness", Math.Max(2, 6 - hitCount));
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
                if (u.Session.Blobs.TryGetValue("base:fire", out var fire))
                    fire.Clear(cell);
                if (map.BlockingActorAt(cell) is Character actor)
                {
                    actor.OnTerrain(TerrainType.Water);
                    if (actor is Mob mob && mob.IsAlive && cell != center)
                        u.Session.PushActorAlongRay(mob, new Ballistica(map, center, cell, BallisticaFlags.WontStop), 1);
                }
            }
        }
        u.Session.Events.Publish(new SplashVisualEvent(center, "#44AAFF", 12));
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
            u.Session.Events.Publish(new ChainsVisualEvent(hero.Id, hero.Position, mobFrom, PullTarget: true));
        }
        else
        {
            var heroFrom = hero.Position;
            var dest = ray.Path[^1];
            if (!u.Session.Map.IsPassable(dest) || u.Session.Map.BlockingActorAt(dest) != null)
                dest = u.TargetPosition!.Value;
            Relocate(hero, dest);
            u.Session.Events.Publish(new ChainsVisualEvent(hero.Id, heroFrom, dest, PullTarget: false));
        }
        u.Session.Events.Publish(new ItemVisualActionEvent(hero.Id, u.Item.Definition.Id, "chains", hero.Position, "chains"));
    }

    private static void ApplyForesight(ItemUse u, JsonElement p)
    {
        var map = u.Session.Map;
        var center = u.Session.Hero.Position;
        int radius = p.Int("radius");
        var revealed = new List<GridPoint>();
        for (int y = Math.Max(0, center.Y - radius); y <= Math.Min(map.Height - 1, center.Y + radius); y++)
            for (int x = Math.Max(0, center.X - radius); x <= Math.Min(map.Width - 1, center.X + radius); x++)
            {
                var pos = new GridPoint(x, y);
                map.Explored[map.Index(pos)] = true;
                revealed.Add(pos);
                if (map[pos] == TerrainType.TrapHidden) map[pos] = TerrainType.TrapVisible;
                if (map.TryGetFacilityAt(pos, out var facility) && facility.State == "hidden" &&
                    facility.Definition.Tags.Contains("door") && facility.Definition.States.ContainsKey("closed"))
                    map.SetFacilityState(pos, "closed");
            }
        u.Session.Events.Publish(new ConeVisualEvent(u.Session.Hero.Id, center, center, revealed, "scan"));
        u.Session.Events.Publish(new ItemVisualActionEvent(u.Session.Hero.Id, u.Item.Definition.Id, "scan", center, "scan"));
    }

    private static void ApplyMysteryMeat(ItemUse u, JsonElement parameters)
    {
        var hero = u.Session.Hero;
        switch (u.Session.Random.NextInt(4))
        {
            case 0: hero.ApplyBuff("base:burning", 6); break;
            case 1:
                if (u.Session.Database.Buffs.TryGet("base:roots", out _)) hero.ApplyBuff("base:roots", 5);
                else hero.ApplyBuff("base:paralysis", 3);
                break;
            case 2: hero.ApplyBuff("base:poison", 5); break;
            default: hero.ApplyBuff("base:chilled", 8); break;
        }
    }

    private static void ApplyCarpaccio(ItemUse u, JsonElement _)
    {
        var hero = u.Session.Hero;
        switch (u.Session.Random.NextInt(4))
        {
            case 0: hero.ApplyBuff("base:invisibility", 8); break;
            case 1: hero.ApplyBuff("base:barkskin", 8); break;
            case 2:
                foreach (var b in hero.Buffs.Where(b => b.Definition.IsNegative).ToArray()) b.Detach();
                break;
            default: hero.Heal(Math.Max(1, hero.MaxHp / 4), u.Item.Definition.Id); break;
        }
    }

    private static void ApplyThrowDamage(ItemUse u, JsonElement p)
    {
        var mob = u.TargetMob!;
        var session = u.Session;
        var hero = session.Hero;
        var item = u.Item;
        int min = p.Int("min");
        int max = p.Int("max");
        if (!item.IsMissile)
        {
            session.Combat.Ranged(hero, mob, min, max, item.UpgradeLevel, "throw", item);
            return;
        }

        int strengthDifference = (int)hero.Stat("strength") - item.StrengthRequirement;
        double distanceFactor = hero.Position.ChebyshevDistance(mob.Position) == 1 ? 0.5 : 1.5;
        double accuracy = hero.Stat("accuracy") * distanceFactor / Math.Pow(1.5, Math.Max(0, -strengthDifference));
        double evasion = mob.Stat("evasion");
        bool surprise = session.Combat.CanSurprise(hero, mob);
        mob.DoorAmbush = false;
        mob.SeesHero = true;
        mob.State = MobState.Hunting;
        mob.LastKnownHero = hero.Position;
        if (!surprise && (accuracy + evasion <= 0 || !session.Random.Chance(accuracy / (accuracy + evasion))))
        {
            session.Events.Publish(new CombatEvent(hero.Id, mob.Id, false, false, 0, "combat.miss", "throw"));
            return;
        }

        int tier = Math.Max(1, item.Definition.Tier);
        min = Math.Max(0, min + (tier == 1 ? 1 : 2) * item.UpgradeLevel);
        max = Math.Max(min, max + Math.Max(2, tier) * item.UpgradeLevel);
        if (surprise)
            min += (int)Math.Round((max - min) * item.ExtraNumber("surprise_min_ratio"), MidpointRounding.AwayFromZero);
        int Roll(int lo, int hi) => lo + (int)((session.Random.NextFloat() + session.Random.NextFloat()) * 0.5d * (hi - lo + 1));
        double factor = item.Augment switch { "damage" => 1.5, "speed" => 0.7, _ => 1 };
        int damage = (int)Math.Round(Roll(min, max) * factor, MidpointRounding.AwayFromZero);
        if (strengthDifference > 0) damage += Roll(0, strengthDifference);
        int before = mob.Hp;
        u.ProjectileHit = true;
        session.Combat.Strike(hero, mob, damage, "throw", surprise, weapon: item);

        if (!mob.IsAlive || !item.Definition.Extra.TryGetValue("on_hit_buff", out var effect)) return;
        string id = effect.Text("id");
        if (effect.TryGetProperty("damage_factor", out var scale))
        {
            float level = MathF.Round((before - mob.Hp) * scale.GetSingle(), MidpointRounding.AwayFromZero);
            if (level <= 0) return;
            mob.ApplyBuff(id, -1);
            MissileBleeding.SetLevel(mob.Buffs.First(b => b.Definition.Id == id), level);
        }
        else mob.ApplyBuff(id, effect.Int("duration"));
    }

    private static bool HasLooseTarget(ItemUse use) => use.TargetItem is { } item && item != use.Item
        && use.Session.Hero.Inventory.EquippedSlotOf(item) == null;

    private static string[] Transmutations(ItemUse use) => use.Session.Database.Items
        .Where(d => d.Category == use.TargetItem!.Definition.Category && d.Subcategory == use.TargetItem.Definition.Subcategory && d.Id != use.TargetItem.Definition.Id)
        .Select(d => d.Id).Order(StringComparer.Ordinal).ToArray();

    private static string[] CursePool(ItemUse use)
    {
        var kind = use.TargetItem?.Definition.Category switch
        {
            "armor" => "armor_curse",
            "weapon" or "gun" or "missile" or "wand" => "weapon_curse",
            _ => null
        };
        return use.Session.Database.Enchantments.Where(e => e.IsCurse && e.Kind == kind).Select(e => e.Id).Order(StringComparer.Ordinal).ToArray();
    }

    private static Mob[] VisibleEnemies(ItemUse use) => use.Session.Mobs.Where(m =>
        use.Session.Hero.FieldOfView.Contains(m.Position) && !m.Definition.Tags.Contains("summoned")).ToArray();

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
            actor.Session.Events.Publish(new EntityMovedEvent(actor.Id, from, pos));
        }
    }

    private static string[] Candidates(ItemUse u, string kind) => u.Session.Database.Enchantments
        .Where(e => e.Kind == kind && !e.IsCurse && e.Id != u.TargetItem!.EnchantmentId)
        .Select(e => e.Id).Order(StringComparer.Ordinal).ToArray();

    private static void AreaDamage(ItemUse use, JsonElement p, string kind)
    {
        if (use.TargetPosition is not { } center) return;
        foreach (var mob in use.Session.Mobs.Where(m => m.Position.ChebyshevDistance(center) <= 1).ToArray())
            mob.Damage(p.Int("amount") + use.Item.UpgradeLevel, kind, use.Session.Hero);
    }

    private static void LightTorch(ItemUse u, JsonElement p)
    {
        var hero = u.Session.Hero;
        void Remove(string id) => hero.Buffs.FirstOrDefault(b => b.Definition.Id == id)?.Detach();
        if (u.Item.IsCursed && u.Session.Random.Chance(0.20))
        {
            Remove("base:light");
            hero.ApplyBuff("base:blindness");
            return;
        }
        int duration = u.Session.Database.Buffs["base:light"].DefaultDuration;
        double multiplier = u.Item.BlessedType switch
        { BlessedType.Divine => 2, BlessedType.Blessed => 1.4, BlessedType.Cursed => 0.8, _ => 1 };
        hero.ApplyBuff("base:light", (int)Math.Round((duration > 0 ? duration : 200) * multiplier));
        if (u.Item.BlessedType is BlessedType.Blessed or BlessedType.Divine && u.Session.Random.Chance(0.20))
        {
            Remove("base:blindness");
            hero.ApplyBuff("base:mind_vision");
        }
    }
}

internal sealed class OpenAlchemyPot : IFacilityBehavior
{
    public void OnInteract(Character actor, FacilityInstance facility, JsonElement parameters)
    {
        if (actor is Hero hero)
            hero.Session.Events.Publish(new AlchemyPotOpenedEvent(facility.Position, hero.AlchemyEnergy));
    }
}
