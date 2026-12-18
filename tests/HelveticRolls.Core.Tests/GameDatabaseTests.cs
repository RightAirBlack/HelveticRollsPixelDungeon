using System.Text.Json;
using HelveticRolls.Core.Components;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Tests;

public class GameDatabaseTests
{
    [Fact]
    public void DiagnosticIdentifiesOwnerSourceFieldAndMissingTargetAcrossRegistries()
    {
        var db = TestPacks.Load(
            ("base/regions/r.json", """{"id":"base:r","boss_mob_id":"base:boss","loot_table_id":"base:loot"}"""),
            ("mods/world/mod.json", """{"id":"world"}"""),
            ("mods/world/regions/r.json", """
            {"id":"base:r","merge_mode":"patch","spawn_table":[{"mob_id":"world:rat","min_depth":1,"max_depth":4,"weight":2}]}
            """),
            ("base/heroes/h.json", """
            {"id":"base:h",
             "description":{"sprite_sheet_id":"base:sheet"},
             "components":{
               "base:stats":{"base":{"base:hp":1}},
               "base:per_level_stats":{"base:hp":2},
               "base:starting_loadout":{"equipment":["base:sword"],"inventory":["base:bag"],"quick_slots":[null,"base:bag"]}
             }}
            """),
            ("base/buffs/b.json", """
            {"id":"base:b",
             "components":{"base:stat_modifiers":{"modifiers":[{"source_id":"base:b","stat_id":"base:hp","operation":"Flat","value":1}]}}}
            """),
            ("base/items/i.json", """{"id":"base:i","components":{"base:item_stats":{"stat_bonuses":{"base:hp":2}}}}"""),
            ("base/mobs/boss.json", """{"id":"base:boss","components":{"base:loot_table":{"table_id":"base:loot"}}}"""),
            ("base/loot_tables/nested.json", """
            {"id":"base:loot","entries":[{"table_id":"world:child"},{"item_id":"world:coin"},{},{"table_id":"base:loot","item_id":"base:i"}]}
            """)).Database;

        var errors = db.ValidateReferences();
        Assert.Contains(new DataDiagnostic("missing_reference","regions","base:r","world","spawn_table[0].mob_id","mobs","world:rat"), errors);
        Assert.Equal(6, errors.Count(e => e.Category == "heroes"));
        Assert.Contains(errors, e => e.Field == "modifiers[0].stat_id" && e.TargetId == "base:hp");
        Assert.Contains(errors, e => e.Field == "stat_bonuses.base:hp");
        Assert.Contains(errors, e => e.Field == "entries[0].table_id" && e.TargetId == "world:child");
        Assert.Contains(errors, e => e.Field == "entries[1].item_id" && e.TargetId == "world:coin");
        Assert.Equal(2, errors.Count(e => e.Code == "invalid_loot_target"));
        Assert.Equal(13, errors.Count);
    }

    [Fact]
    public void CrossPackReferencesAndComponentConfigsResolveAfterMerging()
    {
        var db = TestPacks.Load(
            ("base/loot_tables/base.json", """{"id":"base:loot","entries":[{"table_id":"mod:extra","weight":2}]}"""),
            ("mods/x/mod.json", """{"id":"mod"}"""),
            ("mods/x/loot_tables/extra.json", """
            {"id":"mod:extra","entries":[{"item_id":"mod:leaf","min_count":2,"max_count":4,"min_depth":1,"max_depth":3}]}
            """),
            ("mods/x/items/leaf.json", """
            {"id":"mod:leaf",
             "description":{"category":"food","stackable":true,"sprite_sheet_id":"mod:icons","icon_key":"mod:leaf"},
             "components":{"mod:heal":{"trigger":"use","amount":3}}}
            """),
            ("mods/x/sprites/icons.json", """
            {"id":"mod:icons","frame_width":16,"frame_height":16,"texture_path":"res://items.png",
             "frame_columns":2,"frames":{"mod:leaf":[0,1]},"animations":{"idle":{"frames":[0,1],"fps":4}}}
            """)).Database;
        Assert.Empty(db.ValidateReferences());
        Assert.Equal(2, db.Sprites["mod:icons"].Frames["mod:leaf"]);
        Assert.Equal(4, db.Sprites["mod:icons"].Animations["idle"].Fps);
        Assert.Equal(3, db.LootTables["mod:extra"].Entries[0].MaxDepth);
        var (componentId, cfg) = Assert.Single(db.Items["mod:leaf"].Components);
        Assert.Equal("mod:heal", componentId);
        var registry = new ComponentRegistry();
        registry.Register("mod:heal", new ProbeComponent());
        List<int> received = [];
        Assert.True(registry.Resolve<ProbeComponent>(componentId) != null);
        received.Add(cfg.GetProperty("amount").GetInt32());
        Assert.Equal("use", cfg.GetProperty("trigger").GetString());
        Assert.Equal(3, Assert.Single(received));
    }

    private sealed class ProbeComponent : IGameplayComponent;
}
