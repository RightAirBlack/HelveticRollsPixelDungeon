using System.Text.Json.Nodes;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Commands;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.Save;
using HelveticRolls.Core.World;

namespace HelveticRolls.Core.Tests.Save;

public sealed class SaveSystemTests
{
    private sealed class InMemorySaveStorage : ISaveStorage
    {
        public Dictionary<string, string> Files { get; } = new(StringComparer.Ordinal);
        public bool Exists(string path) => Files.ContainsKey(path);
        public string ReadText(string path) => Files[path];
        public void WriteText(string path, string content) => Files[path] = content;
        public void Delete(string path) => Files.Remove(path);
    }

    [Fact]
    public void RoomRectangles_RoundTripIncludingEmptyRoom()
    {
        var data = DungeonScenario.Shipped();
        using var game = new GameSession(data, seed: 77);
        game.Map.Rooms.Add(new GridRect(0, 0, 0, 0));
        game.Map.Rooms.Add(new GridRect(2, 3, 4, 5));
        var storage = new InMemorySaveStorage();
        var manager = new SaveManager("saves", storage);

        Assert.True(manager.Save(1, game));
        var slot = Assert.Single(manager.ListSlots(), s => s.Exists);
        Assert.False(slot.IsCorrupted, slot.ErrorMessage);
        var json = JsonNode.Parse(storage.Files[manager.SlotPath(1)])!;
        var rooms = json["floors"]![0]!["rooms"]!.AsArray();
        Assert.All(rooms, room => Assert.Equal(new[] { "height", "width", "x", "y" },
            room!.AsObject().Select(p => p.Key).Order()));

        var load = manager.Load(1, data);
        Assert.True(load.Success, load.ErrorMessage);
        using var restored = load.Session!;
        Assert.Equal(game.Map.Rooms.ToArray(), restored.Map.Rooms.ToArray());
    }

    [Theory]
    [InlineData(null, 0)]
    [InlineData("cloth_armor", 1)]
    [InlineData("leather_armor", 2)]
    [InlineData("mail_armor", 3)]
    public void SlotSummary_UsesCurrentStatsAndFallsBackToLegacyEquipmentAndBaseStats(string? armor, int tier)
    {
        using var game = DungeonScenario.Start(inventory: ["leather_armor", "mail_armor"]);
        var hero = game.Hero;
        if (armor == null)
            Assert.True(game.Execute(new UnequipItemCommand(game.Item("cloth_armor").Id)));
        else if (armor != "cloth_armor")
            Assert.True(game.Execute(new EquipItemCommand(game.Item(armor).Id)));
        hero.Stats.SetBase("base:hp", 7);
        hero.Stats.SetBase("base:exp", 3);
        var storage = new InMemorySaveStorage();
        var manager = new SaveManager("saves", storage);
        Assert.True(manager.Save(1, game));
        var slot = manager.ListSlots()[0];
        Assert.Equal(tier, slot.ArmorTier);
        Assert.Equal((hero.Hp, hero.MaxHp, (int)hero.Stats.GetFinal("base:strength"), hero.Experience,
            hero.ExperienceToNextLevel, 42L),
            (slot.Hp, slot.MaxHp, slot.Strength, slot.Experience, slot.ExperienceToNextLevel, slot.Seed));

        string path = manager.SlotPath(1);
        var json = JsonNode.Parse(storage.Files[path])!.AsObject();
        json["armor_tier"] = 0;
        storage.Files[path] = json.ToJsonString();
        Assert.Equal(0, manager.ListSlots()[0].ArmorTier);
        Assert.True(json.Remove("armor_tier"));
        storage.Files[path] = json.ToJsonString();
        Assert.Equal(tier, manager.ListSlots()[0].ArmorTier);

        foreach (string key in new[] { "hp", "max_hp", "strength", "exp", "max_exp" })
            Assert.True(json.Remove(key));
        storage.Files[path] = json.ToJsonString();
        slot = manager.ListSlots()[0];
        Assert.False(slot.IsCorrupted, slot.ErrorMessage);
        Assert.Equal(tier, slot.ArmorTier);
        Assert.Equal((7, (int)hero.Stats.GetBase("base:max_hp"), (int)hero.Stats.GetBase("base:strength"), 3),
            (slot.Hp, slot.MaxHp, slot.Strength, slot.Experience));
    }

    [Fact]
    public void RoundTrip_PreservesHeroFloorsFacilitiesMobsInventoryAndRng()
    {
        var data = DungeonScenario.Shipped();
        var storage = new InMemorySaveStorage();
        var manager = new SaveManager("saves", storage);

        using var original = new GameSession(data, seed: 20261210);
        // 第 1 层：使用或调整快捷栏、拾取/吃东西、移动一步触发迷雾变化。
        var startPos = original.Hero.Position;
        var stepCell = startPos.Neighbors8().First(p => original.Map.IsPassable(p) && original.Map.BlockingActorAt(p) == null);
        Assert.True(original.Execute(new MoveCommand(stepCell - startPos)));

        // 在第 1 层手动放置并修改一个可交互设施 CustomState，验证 Facility 状态持久化。
        var statuePos = original.Map.MonsterSpawnCandidates.FirstOrDefault(p => !original.Map.HasFacilityAt(p) && p != original.Hero.Position);
        if (statuePos != default)
        {
            var statue = new FacilityInstance("test-statue-1", data.Database.Facilities["base:statue"], statuePos);
            statue.CustomState["inspected"] = true;
            statue.CustomState["charges"] = 3L;
            Assert.True(original.Map.AddFacility(statue));
        }

        // 移动到第 1 层下楼梯并下到第 2 层。
        Assert.True(original.Execute(new MoveToCommand(original.Map.ExitPos)));
        if (original.Hero.Position == original.Map.ExitPos)
            Assert.True(original.Execute(new DescendCommand()));
        int savedDepth = original.Map.Depth;
        Assert.True(savedDepth >= 1);

        // 吃一口干粮让饥饿值与行动数发生变化，再存档到槽位 2。
        var ration = original.Hero.Inventory.Items.First(i => i.Definition.Id == "base:ration");
        original.Execute(new UseItemCommand(ration.Id));
        original.Hero.Stats.SetBase("base:hp", original.Hero.MaxHp - 4);

        int expectedHp = original.Hero.Hp;
        int expectedLevel = original.Hero.Level;
        var expectedPos = original.Hero.Position;
        int expectedInvCount = original.Hero.Inventory.Items.Count;
        long expectedActions = original.Actions;
        // 保存后再对比两端下一次抽样的随机数是否一致，验证 RNG 状态完整还原。
        Assert.True(manager.Save(2, original, data.LoadedMods));

        int expectedNextRollAfterSave = original.Random.NextInt(10000);
        int exploredCount = original.Map.Explored.Count(b => b);
        var expectedMobs = original.Mobs.Select(m => (Id: m.Id, DefId: m.Definition.Id, m.Position, m.Hp)).OrderBy(x => x.Id).ToList();

        var loaded = manager.Load(2, data);
        Assert.True(loaded.Success, loaded.ErrorMessage);
        Assert.Empty(loaded.Warnings);
        using var restored = loaded.Session!;

        Assert.Equal(savedDepth, restored.Map.Depth);
        Assert.Equal(expectedHp, restored.Hero.Hp);
        Assert.Equal(expectedLevel, restored.Hero.Level);
        Assert.Equal(expectedPos, restored.Hero.Position);
        Assert.Equal(expectedInvCount, restored.Hero.Inventory.Items.Count);
        Assert.Equal(expectedActions, restored.Actions);
        Assert.Equal(exploredCount, restored.Map.Explored.Count(b => b));
        Assert.Equal(expectedNextRollAfterSave, restored.Random.NextInt(10000));

        var actualMobs = restored.Mobs.Select(m => (Id: m.Id, DefId: m.Definition.Id, m.Position, m.Hp)).OrderBy(x => x.Id).ToList();
        Assert.Equal(expectedMobs, actualMobs);
        Assert.NotNull(restored.Hero.Inventory.Equipped(EquipmentSlot.Weapon));
        Assert.NotNull(restored.Hero.Inventory.Equipped(EquipmentSlot.Armor));

        // 切回第 1 层确认历史楼层与其中的 FacilityInstance CustomState 同样完好恢复。
        if (savedDepth > 1 && statuePos != default)
        {
            Assert.True(restored.Execute(new MoveToCommand(restored.Map.EntrancePos)));
            if (restored.Hero.Position == restored.Map.EntrancePos)
                Assert.True(restored.Execute(new AscendCommand()));
            Assert.True(restored.Map.TryGetFacilityAt(statuePos, out var restoredStatue));
            Assert.Equal("test-statue-1", restoredStatue.Id);
            Assert.Equal(true, restoredStatue.CustomState["inspected"]);
            Assert.Equal(3L, restoredStatue.CustomState["charges"]);
        }
    }

    [Fact]
    public void Permadeath_DeletesBoundSlotWhenHeroDies()
    {
        var storage = new InMemorySaveStorage();
        var manager = new SaveManager("saves", storage);
        using var game = DungeonScenario.Start(enemy: "marsupial_rat", spawn: new GridPoint(3, 4));
        manager.BindPermadeath(game, 1);

        Assert.True(manager.Save(1, game));
        Assert.Single(manager.ListSlots(), s => s.Exists);

        // 脱掉护甲并将血量压到 1，站在原地等待鼠鼠攻击致死触发 Permadeath。
        if (game.Hero.Inventory.Equipped(EquipmentSlot.Armor) is {} armor)
            game.Execute(new UnequipItemCommand(armor.Id));
        game.Hero.Stats.SetBase("base:hp", 1);
        for (int i = 0; i < 30 && game.State == SessionState.Playing; i++)
            game.Execute(new WaitCommand());

        Assert.Equal(SessionState.GameOver, game.State);
        Assert.DoesNotContain(manager.ListSlots(), s => s.Exists);
    }

    [Fact]
    public void LoadAndListSlots_ReportModWarningsAndHandleCorruptedJson()
    {
        var data = DungeonScenario.Shipped();
        var storage = new InMemorySaveStorage();
        var manager = new SaveManager("saves", storage);

        using var game = new GameSession(data, seed: 77);
        var savedMods = new[]
        {
            new ModManifest { Id = "base", Version = "0.0.9" },
            new ModManifest { Id = "removed_mod", Version = "1.2.0" }
        };
        Assert.True(manager.Save(3, game, savedMods));
        storage.Files[manager.SlotPath(4)] = "{ broken json !!!";

        var slots = manager.ListSlots();
        Assert.Equal(4, slots.Count);
        Assert.True(slots[2].Exists && !slots[2].IsCorrupted);
        Assert.True(slots[3].Exists && slots[3].IsCorrupted);

        var loadResult = manager.Load(3, data);
        Assert.True(loadResult.Success);
        loadResult.Session?.Dispose();
        Assert.Contains(loadResult.Warnings, w => w.Code == "mod_version_changed" && w.ModId == "base");
        Assert.Contains(loadResult.Warnings, w => w.Code == "mod_missing" && w.ModId == "removed_mod");
    }
}
