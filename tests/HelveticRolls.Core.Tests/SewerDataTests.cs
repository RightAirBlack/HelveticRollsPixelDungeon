using System.Text.Json;
using System.Text.RegularExpressions;
using HelveticRolls.Core.Actors;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Tests;

public class SewerDataTests
{
    [Fact]
    public void PhysicalPackResolvesEveryDefinitionBehaviorParameterAndBothLocalesIndependently()
    {
        var db = DungeonScenario.Shipped().Database;
        var registry = BehaviorRegistry.CreateDefault();
        Assert.Empty(db.ValidateReferences());
        var hero = Assert.Single(db.Heroes);
        var region = Assert.Single(db.Regions);
        Assert.Equal("base:warrior", hero.Id);
        Assert.Equal("sewer_boss", region.Extra["boss_generator_id"].GetString());
        Assert.Equal("base:goo", region.BossMobId);
        Assert.Equal((1, 5, 5), (region.MinDepth, region.MaxDepth, region.BossDepth));
        Assert.True(db.LootTables.TryGet(region.Extra["grass_table_id"].GetString()!, out _));
        for (int depth = 1; depth < region.BossDepth; depth++)
            Assert.Contains(region.SpawnTable, e => depth >= e.MinDepth && depth <= e.MaxDepth && e.Weight > 0);

        void Validate<T>(IEnumerable<BehaviorBinding> bindings) where T : class
        {
            foreach (var binding in bindings)
            {
                Assert.NotNull(registry.Resolve<T>(binding.BehaviorId));
                foreach (var param in binding.Params!.Value.EnumerateObject())
                {
                    if (param.Name.EndsWith("buff_id")) Assert.True(db.Buffs.TryGet(param.Value.GetString()!, out _));
                    if (param.Name == "stat_id") Assert.True(db.Stats.TryGet(param.Value.GetString()!, out _));
                }
            }
        }
        Validate<IHeroSetupBehavior>(hero.Behaviors);
        Validate<IMobBehavior>(db.Mobs.SelectMany(m => m.Behaviors));
        Validate<IItemUseBehavior>(db.Items.SelectMany(i => i.Behaviors));
        Validate<IBuffBehavior>(db.Buffs.SelectMany(b => b.Behaviors));

        // 直接检查各自文件，避免英文回退掩盖中文遗漏；两种语言还必须保留相同的命名占位符。
        var zh = ReadLocale("zh_CN");
        var en = ReadLocale("en_US");
        Assert.Equal(zh.Keys.Order(), en.Keys.Order());
        var definitions = db.Regions.Cast<NamedDefinition>().Concat(db.Heroes).Concat(db.Mobs)
            .Concat(db.Items).Concat(db.Buffs).Concat(db.Facilities);
        var required = definitions.SelectMany(d => new[] { d.NameKey, d.DescriptionKey })
            .Concat(db.Stats.Select(s => s.NameKey)).Concat(["combat.hit", "combat.miss", "combat.surprise",
                "hunger.satiated", "hunger.hungry", "hunger.starving", "boss.charge", "boss.stomp", "boss.evaded",
                "log.cleared", "log.level", "log.heal", "log.item", "ui.playing", "ui.victory", "ui.game_over",
                "ui.inventory", "ui.equip", "ui.unequip", "ui.use", "ui.throw", "ui.drop", "ui.pick_up",
                "ui.ascend", "ui.descend", "ui.search", "ui.wait", "ui.quick_slots", "ui.target_item"]);
        foreach (string key in required)
        {
            Assert.False(string.IsNullOrWhiteSpace(zh[key]));
            Assert.False(string.IsNullOrWhiteSpace(en[key]));
            static string[] Slots(string value) => Regex.Matches(value, @"\{\w+\}").Select(m => m.Value).Order().ToArray();
            Assert.Equal(Slots(zh[key]), Slots(en[key]));
        }
    }

    internal static Dictionary<string, string> ReadLocale(string locale, string? pack = null)
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(pack ?? DungeonScenario.Pack, "i18n", locale + ".json")));
        Dictionary<string, string> entries = [];
        Flatten("", document.RootElement);
        return entries;

        void Flatten(string prefix, JsonElement node)
        {
            foreach (var field in node.EnumerateObject())
            {
                if (field.Value.ValueKind == JsonValueKind.Object) Flatten(prefix + field.Name + ".", field.Value);
                else entries.Add(prefix + field.Name, field.Value.GetString()!);
            }
        }
    }
}
