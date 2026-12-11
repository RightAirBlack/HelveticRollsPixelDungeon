using HelveticRolls.Core.Commands;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests;

public class DungeonInventoryTests
{
    [Fact]
    public void FullPackAcceptsMatchingStacksAndFailedPickupKeepsFloorItemAndTime()
    {
        // 2 件装备 + 石堆 + 17 把匕首恰好占满基础战士的 20 格。
        var game = DungeonScenario.Start(inventory: new[] { "throwing_stone", "throwing_stone" }
            .Concat(Enumerable.Repeat("dagger", 17)).ToArray(),
            layout: m => m[new(3, 4)] = TerrainType.HighGrass,
            patch: files => files["mods/test/regions/grass.json"] = """
                {"id":"base:sewers","merge_mode":"patch","extra":{"grass_drop_chance":1}}
                """);
        var inventory = game.Hero.Inventory;
        var stone = game.Item("throwing_stone");
        Assert.Equal(inventory.Capacity, inventory.Items.Count);
        Assert.Equal(4, inventory.QuickSlots.Count);
        Assert.True(inventory.Bind(2, stone.Id));
        Assert.True(game.Execute(new ThrowItemCommand(stone.Id, new(3, 4))));
        Assert.True(game.Execute(new MoveCommand(new(1, 0))));
        Assert.Equal(TerrainType.Grass, game.Map[game.Hero.Position]);
        var tossed = game.Map.GroundItems.Single(i => game.GroundItem(i.ItemInstanceId).Definition.Id == stone.Definition.Id);
        Assert.True(game.Execute(new PickUpCommand(tossed.ItemInstanceId)));
        Assert.Equal(2, stone.Quantity);
        Assert.Equal(stone.Id, inventory.QuickSlots[2]);
        var forage = Assert.Single(game.Map.GroundItems);
        double time = game.Scheduler.Time;
        Assert.False(game.Execute(new PickUpCommand(forage.ItemInstanceId)));
        Assert.Equal(time, game.Scheduler.Time);
        Assert.Same(forage, Assert.Single(game.Map.GroundItems));
        Assert.True(game.Execute(new DropItemCommand(stone.Id)));
        Assert.Null(inventory.QuickSlots[2]);
        Assert.True(game.Execute(new PickUpCommand(forage.ItemInstanceId)));
    }

    [Fact]
    public void IdentifySelectsPickedUpUnknownEquipmentAndRejectsRepeatWithoutConsumption()
    {
        var game = DungeonScenario.Start(inventory: ["scroll_identify", "scroll_identify"],
            layout: m => m.ItemPlacementCandidates.Add(m.EntrancePos),
            patch: files =>
            {
                files["mods/test/regions/treasure.json"] = """
                    {"id":"base:sewers","merge_mode":"patch","extra":{"item_counts":[1,1,1,1,0]}}
                    """;
                files["mods/test/loot_tables/treasure.json"] = """
                    {"id":"base:sewer_loot","entries":[{"item_id":"base:hand_axe"}]}
                    """;
            });
        Assert.True(game.Execute(new PickUpCommand()));
        var target = game.Item("hand_axe");
        var scroll = game.Item("scroll_identify");
        Assert.False(target.IsIdentified);
        Assert.True(game.Execute(new UseItemOnCommand(scroll.Id, target.Id)));
        Assert.True(target.IsIdentified);
        Assert.False(game.Execute(new UseItemOnCommand(scroll.Id, target.Id)));
        Assert.Equal(1, scroll.Quantity);
    }
}
