using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

public sealed record DataDiagnostic(string Code, string Category, string EntityId, string SourceModId,
    string Field, string TargetCategory, string? TargetId);

public sealed record GameDatabase(
    IDataRegistry<StatDefinition> Stats,
    IDataRegistry<RegionDefinition> Regions,
    IDataRegistry<HeroDefinition> Heroes,
    IDataRegistry<MobDefinition> Mobs,
    IDataRegistry<ItemDefinition> Items,
    IDataRegistry<BuffDefinition> Buffs,
    IDataRegistry<LootTableDefinition> LootTables,
    IDataRegistry<SpriteSheetDefinition> Sprites)
{
    public IDataRegistry<EnchantmentDefinition> Enchantments { get; init; } = new DataRegistry<EnchantmentDefinition>([]);
    public IDataRegistry<AlchemyRecipeDefinition> AlchemyRecipes { get; init; } = new DataRegistry<AlchemyRecipeDefinition>([]);
    public IDataRegistry<GuideEntryDefinition> GuideEntries { get; init; } = new DataRegistry<GuideEntryDefinition>([]);
    public IDataRegistry<BadgeDefinition> Badges { get; init; } = new DataRegistry<BadgeDefinition>([]);
    public IDataRegistry<ChangelogVersionDefinition> Changelogs { get; init; } = new DataRegistry<ChangelogVersionDefinition>([]);
    public IDataRegistry<FacilityDefinition> Facilities { get; init; } = new DataRegistry<FacilityDefinition>([]);

    /// <summary>在所有覆盖完成后检查最终快照，允许引用后加载的包；一次返回所有缺失引用。</summary>
    public IReadOnlyList<DataDiagnostic> ValidateReferences()
    {
        List<DataDiagnostic> errors = [];
        void Check<T>(string category, Definition owner, string source, string field,
            string targetCategory, IDataRegistry<T> registry, string? target) where T : Definition
        {
            if (target is null || !registry.TryGet(target, out _))
                errors.Add(new("missing_reference", category, owner.Id, source, field, targetCategory, target));
        }

        foreach (var region in Regions)
        {
            var source = Regions.SourceModId(region.Id);
            if (region.BossMobId is {} boss)
                Check("regions", region, source, "boss_mob_id", "mobs", Mobs, boss);
            if (region.LootTableId is {} loot)
                Check("regions", region, source, "loot_table_id", "loot_tables", LootTables, loot);
            for (int i = 0; i < region.SpawnTable.Count; i++)
                Check("regions", region, source, $"spawn_table[{i}].mob_id", "mobs", Mobs, region.SpawnTable[i].MobId);
        }

        void ActorReferences(ActorDefinition actor, string category, string source)
        {
            foreach (var id in actor.BaseStats.Keys)
                Check(category, actor, source, $"base_stats.{id}", "stats", Stats, id);
            if (actor.SpriteSheetId is {} sprite)
                Check(category, actor, source, "sprite_sheet_id", "sprites", Sprites, sprite);
        }

        foreach (var hero in Heroes)
        {
            var source = Heroes.SourceModId(hero.Id);
            ActorReferences(hero, "heroes", source);
            foreach (var id in hero.PerLevelStats.Keys)
                Check("heroes", hero, source, $"per_level_stats.{id}", "stats", Stats, id);
            for (int i = 0; i < hero.StartingEquipment.Count; i++)
                Check("heroes", hero, source, $"starting_equipment[{i}]", "items", Items, hero.StartingEquipment[i]);
            for (int i = 0; i < hero.StartingInventory.Count; i++)
                Check("heroes", hero, source, $"starting_inventory[{i}]", "items", Items, hero.StartingInventory[i]);
            for (int i = 0; i < hero.QuickSlots.Count; i++)
                if (hero.QuickSlots[i] is {} item)
                    Check("heroes", hero, source, $"quick_slots[{i}]", "items", Items, item);
        }

        foreach (var mob in Mobs)
        {
            var source = Mobs.SourceModId(mob.Id);
            ActorReferences(mob, "mobs", source);
            if (mob.LootTableId is {} loot)
                Check("mobs", mob, source, "loot_table_id", "loot_tables", LootTables, loot);
        }

        foreach (var item in Items)
        {
            var source = Items.SourceModId(item.Id);
            if (item.DefaultEnchantmentId is {} enchantment)
                Check("items", item, source, "default_enchantment_id", "enchantments", Enchantments, enchantment);
            foreach (var id in item.StatBonuses.Keys)
                Check("items", item, source, $"stat_bonuses.{id}", "stats", Stats, id);
            if (item.SpriteSheetId is {} sprite)
                Check("items", item, source, "sprite_sheet_id", "sprites", Sprites, sprite);
        }

        foreach (var recipe in AlchemyRecipes)
        {
            string source = AlchemyRecipes.SourceModId(recipe.Id);
            Check("alchemy_recipes", recipe, source, "output_item_id", "items", Items, recipe.OutputItemId);
            for (int i = 0; i < recipe.Ingredients.Count; i++)
            {
                string ingredient = recipe.Ingredients[i];
                if (!ingredient.StartsWith("category:", StringComparison.Ordinal) && !ingredient.StartsWith("tag:", StringComparison.Ordinal))
                    Check("alchemy_recipes", recipe, source, $"ingredients[{i}]", "items", Items, ingredient);
            }
        }

        foreach (var facility in Facilities)
        {
            string source = Facilities.SourceModId(facility.Id);
            void CheckFrame(string spriteId, string frame, string field)
            {
                if (Sprites.TryGet(spriteId, out var sprite) && !sprite.Frames.ContainsKey(frame))
                    errors.Add(new("missing_reference", "facilities", facility.Id, source, field, spriteId, frame));
            }

            Check("facilities", facility, source, "sprite_id", "sprites", Sprites, facility.SpriteId);
            CheckFrame(facility.SpriteId, facility.DefaultFrame, "default_frame");
            foreach (var (name, state) in facility.States)
            {
                if (state.SpriteId is {} spriteId)
                    Check("facilities", facility, source, $"states.{name}.sprite_id", "sprites", Sprites, spriteId);
                CheckFrame(state.SpriteId ?? facility.SpriteId, state.Frame ?? facility.DefaultFrame, $"states.{name}.frame");
            }
        }

        foreach (var buff in Buffs)
            for (int i = 0; i < buff.Modifiers.Count; i++)
                Check("buffs", buff, Buffs.SourceModId(buff.Id), $"modifiers[{i}].stat_id",
                    "stats", Stats, buff.Modifiers[i].StatId);

        foreach (var table in LootTables)
        {
            var source = LootTables.SourceModId(table.Id);
            for (int i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if ((entry.ItemId is null) == (entry.TableId is null))
                    errors.Add(new("invalid_loot_target", "loot_tables", table.Id, source,
                        $"entries[{i}]", "items|loot_tables", null));
                if (entry.ItemId is {} item)
                    Check("loot_tables", table, source, $"entries[{i}].item_id", "items", Items, item);
                if (entry.TableId is {} child)
                    Check("loot_tables", table, source, $"entries[{i}].table_id", "loot_tables", LootTables, child);
            }
        }
        return errors.AsReadOnly();
    }
}
