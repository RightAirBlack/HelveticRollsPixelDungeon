using HelveticRolls.Core.Stats;

namespace HelveticRolls.Core.Data;

public sealed record DataDiagnostic(string Code, string Category, string EntityId, string SourceModId,
    string Field, string TargetCategory, string? TargetId);

public sealed record GameDatabase(
    IDefRegistry<StatDef> Stats,
    IDefRegistry<RegionDef> Regions,
    IDefRegistry<HeroDef> Heroes,
    IDefRegistry<MobDef> Mobs,
    IDefRegistry<ItemDef> Items,
    IDefRegistry<BuffDef> Buffs,
    IDefRegistry<LootTableDef> LootTables,
    IDefRegistry<SpriteSheetDef> Sprites)
{
    public IDefRegistry<EnchantmentDef> Enchantments { get; init; } = new DefRegistry<EnchantmentDef>([]);
    public IDefRegistry<AlchemyRecipeDef> AlchemyRecipes { get; init; } = new DefRegistry<AlchemyRecipeDef>([]);
    public IDefRegistry<GuideEntryDef> GuideEntries { get; init; } = new DefRegistry<GuideEntryDef>([]);
    public IDefRegistry<BadgeDef> Badges { get; init; } = new DefRegistry<BadgeDef>([]);
    public IDefRegistry<ChangelogVersionDef> Changelogs { get; init; } = new DefRegistry<ChangelogVersionDef>([]);
    public IDefRegistry<FacilityDef> Facilities { get; init; } = new DefRegistry<FacilityDef>([]);

    /// <summary>在所有数据包合并后检查跨定义引用，允许目标来自后加载的数据包。</summary>
    /// <returns>包含来源和字段位置的全部诊断。引用均有效时返回空列表。</returns>
    public IReadOnlyList<DataDiagnostic> ValidateReferences()
    {
        List<DataDiagnostic> errors = [];
        void Check<T>(string category, Def owner, string source, string field,
            string targetCategory, IDefRegistry<T> registry, string? target) where T : Def
        {
            if (target is null || !registry.TryGet(target, out _))
                errors.Add(new("missing_reference", category, owner.Id, source, field, targetCategory, target));
        }

        foreach (var region in Regions)
        {
            var source = Regions.SourceModId(region.Id);
            if (region.Generation is {} generation)
                foreach (var (role, facility) in generation.SpecialRoomFacilities)
                    Check(DataCategories.Regions, region, source, $"generation.special_room_facilities.{role}",
                        DataCategories.Facilities, Facilities, facility);
            if (region.BossMobId is {} boss)
                Check(DataCategories.Regions, region, source, "boss_mob_id", DataCategories.Mobs, Mobs, boss);
            if (region.LootTableId is {} loot)
                Check(DataCategories.Regions, region, source, "loot_table_id", DataCategories.LootTables, LootTables, loot);
            for (int i = 0; i < region.SpawnTable.Count; i++)
                Check(DataCategories.Regions, region, source, $"spawn_table[{i}].mob_id", DataCategories.Mobs, Mobs, region.SpawnTable[i].MobId);
        }

        void ActorReferences(ActorDef actor, string category, string source)
        {
            foreach (var id in actor.BaseStats.Keys)
                Check(category, actor, source, $"base_stats.{id}", DataCategories.Stats, Stats, id);
            if (actor.SpriteSheetId is {} sprite)
                Check(category, actor, source, "sprite_sheet_id", DataCategories.Sprites, Sprites, sprite);
        }

        foreach (var hero in Heroes)
        {
            var source = Heroes.SourceModId(hero.Id);
            ActorReferences(hero, DataCategories.Heroes, source);
            foreach (var id in hero.PerLevelStats.Keys)
                Check(DataCategories.Heroes, hero, source, $"per_level_stats.{id}", DataCategories.Stats, Stats, id);
            for (int i = 0; i < hero.StartingEquipment.Count; i++)
                Check(DataCategories.Heroes, hero, source, $"starting_equipment[{i}]", DataCategories.Items, Items, hero.StartingEquipment[i]);
            for (int i = 0; i < hero.StartingInventory.Count; i++)
                Check(DataCategories.Heroes, hero, source, $"starting_inventory[{i}]", DataCategories.Items, Items, hero.StartingInventory[i]);
            for (int i = 0; i < hero.QuickSlots.Count; i++)
                if (hero.QuickSlots[i] is {} item)
                    Check(DataCategories.Heroes, hero, source, $"quick_slots[{i}]", DataCategories.Items, Items, item);
        }

        foreach (var mob in Mobs)
        {
            var source = Mobs.SourceModId(mob.Id);
            ActorReferences(mob, DataCategories.Mobs, source);
            if (mob.LootTableId is {} loot)
                Check(DataCategories.Mobs, mob, source, "loot_table_id", DataCategories.LootTables, LootTables, loot);
        }

        foreach (var item in Items)
        {
            var source = Items.SourceModId(item.Id);
            if (item.DefaultEnchantmentId is {} enchantment)
                Check(DataCategories.Items, item, source, "default_enchantment_id", DataCategories.Enchantments, Enchantments, enchantment);
            foreach (var id in item.StatBonuses.Keys)
                Check(DataCategories.Items, item, source, $"stat_bonuses.{id}", DataCategories.Stats, Stats, id);
            if (item.SpriteSheetId is {} sprite)
                Check(DataCategories.Items, item, source, "sprite_sheet_id", DataCategories.Sprites, Sprites, sprite);
        }

        foreach (var recipe in AlchemyRecipes)
        {
            string source = AlchemyRecipes.SourceModId(recipe.Id);
            Check(DataCategories.AlchemyRecipes, recipe, source, "output_item_id", DataCategories.Items, Items, recipe.OutputItemId);
            for (int i = 0; i < recipe.Ingredients.Count; i++)
            {
                string ingredient = recipe.Ingredients[i];
                if (!ingredient.StartsWith(AlchemyIngredients.CategoryPrefix, StringComparison.Ordinal)
                    && !ingredient.StartsWith(AlchemyIngredients.TagPrefix, StringComparison.Ordinal))
                    Check(DataCategories.AlchemyRecipes, recipe, source, $"ingredients[{i}]", DataCategories.Items, Items, ingredient);
            }
        }

        foreach (var facility in Facilities)
        {
            string source = Facilities.SourceModId(facility.Id);
            void CheckFrame(string spriteId, string frame, string field)
            {
                if (Sprites.TryGet(spriteId, out var sprite) && !sprite.Frames.ContainsKey(frame))
                    errors.Add(new("missing_reference", DataCategories.Facilities, facility.Id, source, field, spriteId, frame));
            }

            Check(DataCategories.Facilities, facility, source, "sprite_id", DataCategories.Sprites, Sprites, facility.SpriteId);
            CheckFrame(facility.SpriteId, facility.DefaultFrame, "default_frame");
            foreach (var (name, state) in facility.States)
            {
                if (state.SpriteId is {} spriteId)
                    Check(DataCategories.Facilities, facility, source, $"states.{name}.sprite_id", DataCategories.Sprites, Sprites, spriteId);
                CheckFrame(state.SpriteId ?? facility.SpriteId, state.Frame ?? facility.DefaultFrame, $"states.{name}.frame");
            }
        }

        foreach (var buff in Buffs)
            for (int i = 0; i < buff.Modifiers.Count; i++)
                Check(DataCategories.Buffs, buff, Buffs.SourceModId(buff.Id), $"modifiers[{i}].stat_id",
                    DataCategories.Stats, Stats, buff.Modifiers[i].StatId);

        foreach (var table in LootTables)
        {
            var source = LootTables.SourceModId(table.Id);
            for (int i = 0; i < table.Entries.Count; i++)
            {
                var entry = table.Entries[i];
                if ((entry.ItemId is null) == (entry.TableId is null))
                    errors.Add(new("invalid_loot_target", DataCategories.LootTables, table.Id, source,
                        $"entries[{i}]", $"{DataCategories.Items}|{DataCategories.LootTables}", null));
                if (entry.ItemId is {} item)
                    Check(DataCategories.LootTables, table, source, $"entries[{i}].item_id", DataCategories.Items, Items, item);
                if (entry.TableId is {} child)
                    Check(DataCategories.LootTables, table, source, $"entries[{i}].table_id", DataCategories.LootTables, LootTables, child);
            }
        }
        return errors.AsReadOnly();
    }
}
