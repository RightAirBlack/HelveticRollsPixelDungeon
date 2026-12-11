using System.Text.Json;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Common;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Mods;
using HelveticRolls.Core.World;
using HelveticRolls.Core.World.Generation;

namespace HelveticRolls.Core.Tests;

internal static class DungeonScenario
{
    internal static string Pack => Path.Combine(AppContext.BaseDirectory, "data", "base");
    internal static LoadedGameData Shipped() => new ModLoader(new PhysicalFileProvider()).Load(Pack, Pack + "/mods");

    private sealed class Arena(Action<LevelMap>? layout, GridPoint spawn) : ILevelGenerator
    {
        public void Generate(LevelMap map, RegionDefinition region, IRandomSource random)
        {
            foreach (var p in new GridRect(1, 1, map.Width - 2, map.Height - 2).Points()) map[p] = TerrainType.Floor;
            map.PlaceStairs(new(2, 4), new(2, 5));
            map.IsExitLocked = map.Depth == region.BossDepth;
            map.MonsterSpawnCandidates.Add(spawn);
            layout?.Invoke(map);
        }
    }

    // 测试包只替换场地、遭遇和初始背包。其余行为、数值、掉落和本地化通过正式 ModLoader 合并。
    internal static GameSession Start(string? enemy = null, GridPoint? spawn = null, string[]? inventory = null,
        bool boss = false, Action<LevelMap>? layout = null, Action<Dictionary<string, string>>? patch = null)
    {
        var files = Directory.GetFiles(Pack, "*.json", SearchOption.AllDirectories)
            .ToDictionary(p => "base/" + Path.GetRelativePath(Pack, p).Replace('\\', '/'), File.ReadAllText);
        files["mods/test/mod.json"] = """{"id":"test"}""";
        int count = enemy == null ? 0 : 1;
        files["mods/test/regions/r.json"] = JsonSerializer.Serialize(new
        {
            id = "base:sewers", merge_mode = "patch", min_depth = boss ? 5 : 1,
            map_size = new { min_width = 12, max_width = 12, min_height = 9, max_height = 9 },
            spawn_table = new[] { new { mob_id = "base:" + (enemy ?? "marsupial_rat"), weight = 1, min_depth = 1, max_depth = 4 } },
            extra = new { generator_id = "arena", boss_generator_id = "arena", mob_counts = new[] { count, count, count, count, 1 },
                item_counts = new int[5] }
        });
        if (inventory != null)
            files["mods/test/heroes/h.json"] = JsonSerializer.Serialize(new
            {
                id = "base:warrior", merge_mode = "patch", starting_inventory = inventory.Select(i => "base:" + i),
                quick_slots = Array.Empty<string>()
            });
        patch?.Invoke(files);
        var data = new ModLoader(new InMemoryFileProvider(files)).Load("base", "mods");
        var generators = new LevelGeneratorRegistry();
        generators.Register("arena", new Arena(layout, spawn ?? new(4, 4)));
        return new(data.Database, data.Localization, 42, generators: generators);
    }

    internal static ItemInstance Item(this GameSession game, string id) =>
        game.Hero.Inventory.Items.Single(i => i.Definition.Id == "base:" + id);
}
