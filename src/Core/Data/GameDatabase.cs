using HelveticRolls.Core.Intrinsics;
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
    public SpriteSheetDef TerrainSheet(RegionDef? region) => Sprites[region?.TerrainThemeId ?? BaseVisualIds.SewersTerrain];

    public IDefRegistry<SwingComponentDef> SwingComponents { get; init; } = new DefRegistry<SwingComponentDef>([]);
    public IDefRegistry<SpriteEffectDef> SpriteEffects { get; init; } = new DefRegistry<SpriteEffectDef>([]);
    public IDefRegistry<SpriteEffectDef> EnchantmentEffects { get; init; } = new DefRegistry<SpriteEffectDef>([]);
    public IDefRegistry<MusicDef> Music { get; init; } = new DefRegistry<MusicDef>([]);
    public IDefRegistry<SoundDef> Sounds { get; init; } = new DefRegistry<SoundDef>([]);
    public IDefRegistry<UiIconDef> UiIcons { get; init; } = new DefRegistry<UiIconDef>([]);
    public IDefRegistry<EnchantmentDef> Enchantments { get; init; } = new DefRegistry<EnchantmentDef>([]);
    public IDefRegistry<AlchemyRecipeDef> AlchemyRecipes { get; init; } = new DefRegistry<AlchemyRecipeDef>([]);
    public IDefRegistry<GuideEntryDef> GuideEntries { get; init; } = new DefRegistry<GuideEntryDef>([]);
    public IDefRegistry<BadgeDef> Badges { get; init; } = new DefRegistry<BadgeDef>([]);
    public IDefRegistry<ChangelogVersionDef> Changelogs { get; init; } = new DefRegistry<ChangelogVersionDef>([]);
    public IDefRegistry<FacilityDef> Facilities { get; init; } = new DefRegistry<FacilityDef>([]);
    public IDefRegistry<RoomDef> Rooms { get; init; } = new DefRegistry<RoomDef>([]);
    public IDefRegistry<TrapDef> Traps { get; init; } = new DefRegistry<TrapDef>([]);
    public IDefRegistry<IntrinsicDef> Intrinsics { get; init; } = new DefRegistry<IntrinsicDef>([]);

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

        foreach (var effect in SpriteEffects)
            Check(DataCategories.SpriteEffects, effect, SpriteEffects.SourceModId(effect.Id),
                "id", DataCategories.Items, Items, effect.Id);

        foreach (var effect in EnchantmentEffects)
            if (effect.Id != SpriteEffectIds.DefaultEnchantment)
                Check(DataCategories.EnchantmentEffects, effect, EnchantmentEffects.SourceModId(effect.Id),
                    "id", DataCategories.Enchantments, Enchantments, effect.Id);

        foreach (var room in Rooms)
        {
            var source = Rooms.SourceModId(room.Id);
            foreach (var id in room.Regions)
                Check(DataCategories.Rooms, room, source, "regions", DataCategories.Regions, Regions, id);
            foreach (var variant in room.Minefields)
            {
                if (variant.RegionId != null)
                    Check(DataCategories.Rooms, room, source, "minefields.region_id", DataCategories.Regions, Regions, variant.RegionId);
                for (int i = 0; i < variant.Traps.Count; i++)
                    Check(DataCategories.Rooms, room, source, $"minefields.traps[{i}]", DataCategories.Traps, Traps, variant.Traps[i]);
            }
            foreach (var supply in room.DefaultSupplies)
                Check(DataCategories.Rooms, room, source, "supplies.item_id", DataCategories.Items, Items, supply.ItemId);
            foreach (var cell in room.Cells)
            {
                if (cell.Trap != null)
                    Check(DataCategories.Rooms, room, source, "cells.trap", DataCategories.Traps, Traps, cell.Trap);
                if (cell.ItemId != null)
                    Check(DataCategories.Rooms, room, source, "cells.item_id", DataCategories.Items, Items, cell.ItemId);
                if (cell.MobId != null)
                    Check(DataCategories.Rooms, room, source, "cells.mob_id", DataCategories.Mobs, Mobs, cell.MobId);
                if (cell.FacilityId != null)
                    Check(DataCategories.Rooms, room, source, "cells.facility_id", DataCategories.Facilities, Facilities, cell.FacilityId);
            }
        }

        foreach (var region in Regions)
        {
            var source = Regions.SourceModId(region.Id);
            if (region.BgmId is { } bgm)
                Check(DataCategories.Regions, region, source, "bgm_id", DataCategories.Music, Music, bgm);
            if (region.Extra.TryGetValue(RegionKeys.BossBgmId, out var track) && track.GetString() is { } bossMusic)
                Check(DataCategories.Regions, region, source, RegionKeys.BossBgmId, DataCategories.Music, Music, bossMusic);
            if (region.NextRegionId is { } next)
            {
                Check(DataCategories.Regions, region, source, "next_region_id", DataCategories.Regions, Regions, next);
                if (Regions.TryGet(next, out var target) && target.MinDepth != (long)region.MaxDepth + 1)
                    errors.Add(new("invalid_depth_range", DataCategories.Regions, region.Id, source,
                        "next_region_id", DataCategories.Regions, next));
            }
            if (region.TerrainThemeId is { } theme)
                Check(DataCategories.Regions, region, source, "terrain_theme_id", DataCategories.Sprites, Sprites, theme);
            if (region.Generation is {} generation)
                foreach (var (role, facility) in generation.SpecialRoomFacilities)
                    Check(DataCategories.Regions, region, source, $"generation.special_room_facilities.{role}",
                        DataCategories.Facilities, Facilities, facility);
            if (region.BossMobId is {} boss)
                Check(DataCategories.Regions, region, source, "boss_mob_id", DataCategories.Mobs, Mobs, boss);
            if (region.Extra.TryGetValue(RegionKeys.OrdinaryLootTableId, out var normal) && normal.GetString() is {} normalId)
                Check(DataCategories.Regions, region, source, RegionKeys.OrdinaryLootTableId, DataCategories.LootTables, LootTables, normalId);
            if (region.LootTableId is {} loot)
                Check(DataCategories.Regions, region, source, "loot_table_id", DataCategories.LootTables, LootTables, loot);
            for (int i = 0; i < region.SpawnTable.Count; i++)
                Check(DataCategories.Regions, region, source, $"spawn_table[{i}].mob_id", DataCategories.Mobs, Mobs, region.SpawnTable[i].MobId);
            for (int i = 0; i < region.TrapPool.Count; i++)
                Check(DataCategories.Regions, region, source, $"trap_pool[{i}].trap_id", DataCategories.Traps, Traps, region.TrapPool[i].TrapId);
        }

        foreach (var trap in Traps)
        {
            var source = Traps.SourceModId(trap.Id);
            Check(DataCategories.Traps, trap, source, "sprite_sheet_id", DataCategories.Sprites, Sprites, trap.SpriteSheetId);
            if (Sprites.TryGet(trap.SpriteSheetId, out var sheet))
            {
                if (!sheet.HasFrame(trap.ActiveFrame))
                    errors.Add(new("missing_reference", DataCategories.Traps, trap.Id, source, "active_frame", trap.SpriteSheetId, trap.ActiveFrame));
                if (!sheet.HasFrame(trap.SpentFrame))
                    errors.Add(new("missing_reference", DataCategories.Traps, trap.Id, source, "spent_frame", trap.SpriteSheetId, trap.SpentFrame));
            }
            if (trap.SoundId is { } soundId)
                Check(DataCategories.Traps, trap, source, "sound_id", DataCategories.Sounds, Sounds, soundId);
            if (trap.SecondarySoundId is { } secondarySoundId)
                Check(DataCategories.Traps, trap, source, "secondary_sound_id", DataCategories.Sounds, Sounds, secondarySoundId);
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
            for (int i = 0; i < hero.StartingKnownItems.Count; i++)
                Check(DataCategories.Heroes, hero, source, $"starting_known_items[{i}]", DataCategories.Items, Items, hero.StartingKnownItems[i]);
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
            if (item.IdentificationBaseId is { } regular)
                Check(DataCategories.Items, item, source, "identification_base_id", DataCategories.Items, Items, regular);
            if (item.DefaultEnchantmentId is {} enchantment)
                Check(DataCategories.Items, item, source, "default_enchantment_id", DataCategories.Enchantments, Enchantments, enchantment);
            foreach (var id in item.StatBonuses.Keys)
                Check(DataCategories.Items, item, source, $"stat_bonuses.{id}", DataCategories.Stats, Stats, id);
            if (item.SpriteSheetId is {} sprite)
                Check(DataCategories.Items, item, source, "sprite_sheet_id", DataCategories.Sprites, Sprites, sprite);
            if (item.CornerSpriteSheetId is { } corner)
                Check(DataCategories.Items, item, source, "corner_sprite_sheet_id", DataCategories.Sprites, Sprites, corner);
            if (item.CornerIconKey is { } icon && Sprites.TryGet(item.CornerSpriteSheetId ?? BaseVisualIds.ItemIconsSheet, out var corners)
                && !corners.HasFrame(icon))
                errors.Add(new("missing_reference", DataCategories.Items, item.Id, source, "corner_icon_key", corners.Id, icon));
            if (item.IconKey is { } key && Sprites.TryGet(item.SpriteSheetId ?? BaseVisualIds.ItemsSheet, out var sheet)
                && !sheet.HasFrame(key))
                errors.Add(new("missing_reference", DataCategories.Items, item.Id, source, "icon_key", sheet.Id, key));
        }

        foreach (var badge in Badges)
        {
            string source = Badges.SourceModId(badge.Id);
            string id = badge.SpriteSheetId ?? BaseVisualIds.Badges;
            if (badge.SpriteSheetId != null || badge.IconKey != null)
                Check(DataCategories.Badges, badge, source, "sprite_sheet_id", DataCategories.Sprites, Sprites, id);
            if (badge.IconKey is { } key && Sprites.TryGet(id, out var sheet) && !sheet.HasFrame(key))
                errors.Add(new("missing_reference", DataCategories.Badges, badge.Id, source, "icon_key", id, key));
        }

        foreach (var buff in Buffs)
        {
            string source = Buffs.SourceModId(buff.Id);
            if (buff.SpriteSheetId is { } sprite)
                Check(DataCategories.Buffs, buff, source, "sprite_sheet_id", DataCategories.Sprites, Sprites, sprite);
            if (buff.IconKey is { } key && Sprites.TryGet(buff.SpriteSheetId ?? BaseVisualIds.BuffIcons, out var icons)
                && !icons.HasFrame(key))
                errors.Add(new("missing_reference", DataCategories.Buffs, buff.Id, source, "icon_key", icons.Id, key));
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

        foreach (var theme in Sprites)
        {
            foreach (var (key, target) in theme.FacilitySprites)
            {
                string field = $"facility_sprites.{key}";
                string source = Sprites.SourceModId(theme.Id);
                Check(DataCategories.Sprites, theme, source, field, DataCategories.Sprites, Sprites, key);
                Check(DataCategories.Sprites, theme, source, field, DataCategories.Sprites, Sprites, target);
                if (Sprites.TryGet(key, out var original) && Sprites.TryGet(target, out var replacement))
                    foreach (string frame in original.Frames.Keys.Except(replacement.Frames.Keys))
                        errors.Add(new("missing_reference", DataCategories.Sprites, theme.Id, source, field, target, frame));
            }
        }

        foreach (var facility in Facilities)
        {
            string source = Facilities.SourceModId(facility.Id);
            void CheckFrame(string spriteId, string frame, string field)
            {
                if (Sprites.TryGet(spriteId, out var sprite) && !sprite.HasFrame(frame))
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

        void CheckEntityIntrinsics(string category, EntityDef entity, string source)
        {
            if (entity is ActorDef actor)
                foreach (var key in actor.BaseIntrinsics.Keys)
                    Check(category, entity, source, $"intrinsics.base.{key}", DataCategories.Intrinsics, Intrinsics, key);
            if (entity.Components.TryGetValue(ComponentIds.IntrinsicModifiers, out var rootCfg))
            {
                var mods = ComponentConfigReader.ReadIntrinsicModifiersFromConfig(rootCfg);
                for (int i = 0; i < mods.Count; i++)
                    Check(category, entity, source, $"intrinsic_modifiers[{i}].intrinsic_id", DataCategories.Intrinsics, Intrinsics, mods[i].IntrinsicId);
            }
            foreach (var (groupId, groupMap) in entity.ComponentGroups)
            {
                if (!groupMap.TryGetValue(ComponentIds.IntrinsicModifiers, out var grpCfg)) continue;
                var mods = ComponentConfigReader.ReadIntrinsicModifiersFromConfig(grpCfg);
                for (int i = 0; i < mods.Count; i++)
                    Check(category, entity, source, $"component_groups.{groupId}.intrinsic_modifiers[{i}].intrinsic_id",
                        DataCategories.Intrinsics, Intrinsics, mods[i].IntrinsicId);
            }
        }
        foreach (var hero in Heroes) CheckEntityIntrinsics(DataCategories.Heroes, hero, Heroes.SourceModId(hero.Id));
        foreach (var mob in Mobs) CheckEntityIntrinsics(DataCategories.Mobs, mob, Mobs.SourceModId(mob.Id));
        foreach (var buff in Buffs) CheckEntityIntrinsics(DataCategories.Buffs, buff, Buffs.SourceModId(buff.Id));
        foreach (var item in Items) CheckEntityIntrinsics(DataCategories.Items, item, Items.SourceModId(item.Id));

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
