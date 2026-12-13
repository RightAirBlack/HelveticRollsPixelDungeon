using System.Buffers.Binary;
using System.Text.Json;
using System.Text.RegularExpressions;
using HelveticRolls.Core.Items;
using HelveticRolls.Core.Behaviors;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Mods;

namespace HelveticRolls.Core.Tests.Integration;

public sealed class AssetAndLocalizationAuditTests
{
    private static DirectoryInfo FindRepoRoot()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "project.godot"))) root = root.Parent;
        return root ?? throw new DirectoryNotFoundException("未找到工程根目录。");
    }

    [Fact]
    public void ShippedData_HasZeroBrokenReferencesBehaviorsOrMissingTranslations()
    {
        var root = FindRepoRoot();
        string baseDir = Path.Combine(root.FullName, "data", "base");
        var data = new ModLoader(new PhysicalFileProvider()).Load(baseDir, Path.Combine(baseDir, "mods"), "zh_CN");

        Assert.Empty(data.Database.ValidateReferences());

        var registry = BehaviorRegistry.CreateDefault();
        var zh = SewerDataTests.ReadLocale("zh_CN", baseDir);
        var en = SewerDataTests.ReadLocale("en_US", baseDir);
        Assert.Equal(zh.Keys.Order(StringComparer.Ordinal), en.Keys.Order(StringComparer.Ordinal));
        void AssertHasTranslation(string key)
        {
            foreach (var locale in new[] { zh, en })
            {
                Assert.True(locale.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value), key);
                Assert.NotEqual(key, value);
            }
        }

        var db = data.Database;
        Assert.NotEmpty(db.Enchantments);
        Assert.NotEmpty(db.AlchemyRecipes);
        Assert.NotEmpty(db.GuideEntries);
        Assert.NotEmpty(db.Badges);
        Assert.NotEmpty(db.Changelogs);
        foreach (var entry in db.Enchantments.Cast<NamedDef>().Concat(db.Badges))
        {
            AssertHasTranslation(entry.NameKey);
            AssertHasTranslation(entry.DescriptionKey);
        }
        foreach (var guide in db.GuideEntries)
        {
            AssertHasTranslation(guide.TitleKey);
            AssertHasTranslation(guide.BodyKey);
        }
        foreach (var version in db.Changelogs)
        {
            AssertHasTranslation(version.TitleKey);
            AssertHasTranslation(version.SummaryKey);
            Assert.NotEmpty(version.Entries);
            foreach (var card in version.Entries)
            {
                AssertHasTranslation(card.TitleKey);
                AssertHasTranslation(card.BodyKey);
            }
        }
        foreach (var recipe in db.AlchemyRecipes)
        {
            AssertHasTranslation(db.Items[recipe.OutputItemId].NameKey);
            Assert.NotEmpty(recipe.Ingredients);
            Assert.True(recipe.OutputCount > 0 && recipe.EnergyCost >= 0);
        }
        foreach (var aspect in Enum.GetNames<Aspect>())
            AssertHasTranslation("aspect." + JsonNamingPolicy.SnakeCaseLower.ConvertName(aspect));
        foreach (var blessing in Enum.GetNames<BlessedType>())
            AssertHasTranslation("blessing." + blessing.ToLowerInvariant());

        var sheet = db.Sprites["base:items_sheet"];
        var header = File.ReadAllBytes(Path.Combine(root.FullName, sheet.TexturePath["res://".Length..]));
        int columns = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(16)) / sheet.FrameWidth;
        int rows = BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(20)) / sheet.FrameHeight;
        void CheckFrame(string key) => Assert.InRange(sheet.Frames[key], 0, columns * rows - 1);
        // ItemSpriteSheet.java row order. Core's violet and naudhiz keys alias TURQUOISE and NAUDIZ.
        foreach (var (category, first, names) in new[] {
            ("potion", 672, "crimson amber golden jade violet azure indigo magenta bistre charcoal silver ivory"),
            ("scroll", 576, "kaunan sowilo laguz yngvi gyfu raido isaz mannaz naudhiz berkanan odal tiwaz"),
            ("ring", 448, "garnet ruby topaz emerald onyx opal tourmaline sapphire amethyst quartz agate diamond") })
        {
            var keys = names.Split(' ').Select(n => DataCategories.BasePrefix + category + "_" + n).ToArray();
            Assert.Equal(Enumerable.Range(first, 12), keys.Select(k => sheet.Frames[k]));
            foreach (string key in keys)
            {
                CheckFrame(key);
                AssertHasTranslation("appearance." + key);
            }
        }
        foreach (var stat in data.Database.Stats)
            if (!string.IsNullOrWhiteSpace(stat.NameKey)) AssertHasTranslation(stat.NameKey);

        foreach (var region in data.Database.Regions)
        {
            AssertHasTranslation(region.NameKey);
            AssertHasTranslation(region.DescriptionKey);
        }

        foreach (var hero in data.Database.Heroes)
        {
            AssertHasTranslation(hero.NameKey);
            AssertHasTranslation(hero.DescriptionKey);
            foreach (var b in hero.Behaviors)
                Assert.NotNull(registry.Resolve<IHeroSetupBehavior>(b.BehaviorId));
        }

        foreach (var mob in data.Database.Mobs)
        {
            AssertHasTranslation(mob.NameKey);
            AssertHasTranslation(mob.DescriptionKey);
            foreach (var b in mob.Behaviors)
                Assert.NotNull(registry.Resolve<IMobBehavior>(b.BehaviorId));
        }

        foreach (var item in data.Database.Items)
        {
            Assert.Equal(sheet.Id, item.SpriteSheetId);
            CheckFrame(item.IconKey!);
            Assert.False(string.IsNullOrEmpty(item.Subcategory));
            Assert.False(string.IsNullOrEmpty(item.DefaultAction));
            Assert.NotEmpty(item.Aspects);
            AssertHasTranslation(item.NameKey);
            AssertHasTranslation(item.DescriptionKey);
            foreach (var b in item.Behaviors)
                Assert.NotNull(registry.Resolve<IItemUseBehavior>(b.BehaviorId));
        }

        foreach (var buff in data.Database.Buffs)
        {
            AssertHasTranslation(buff.NameKey);
            AssertHasTranslation(buff.DescriptionKey);
            foreach (var b in buff.Behaviors)
                Assert.NotNull(registry.Resolve<IBuffBehavior>(b.BehaviorId));
        }

        foreach (var fac in data.Database.Facilities)
        {
            AssertHasTranslation(fac.NameKey);
            AssertHasTranslation(fac.DescriptionKey);
            foreach (var b in fac.Behaviors)
                Assert.NotNull(registry.Resolve<IFacilityBehavior>(b.BehaviorId));
        }
    }

    [Fact]
    public void ScenesAndGodotLayer_ReferenceExistingPathsAndNeverPassGodotNodeToJint()
    {
        var root = FindRepoRoot();
        string scenesDir = Path.Combine(root.FullName, "scenes");
        var resPattern = new Regex(@"res://([^""\s\)]+)", RegexOptions.CultureInvariant);

        var tscnFiles = Directory.GetFiles(scenesDir, "*.tscn");
        Assert.NotEmpty(tscnFiles);
        foreach (string tscn in tscnFiles)
        {
            string text = File.ReadAllText(tscn);
            foreach (Match match in resPattern.Matches(text))
            {
                string rel = match.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar);
                Assert.True(File.Exists(Path.Combine(root.FullName, rel)), $"{Path.GetFileName(tscn)} 引用了不存在的资源 {match.Value}");
            }
        }

        // 静态安全审计：确保 src/Game 下绝不把 Godot.Node 暴露给 Jint 或直接引用 Jint 引擎。
        foreach (string cs in Directory.GetFiles(Path.Combine(root.FullName, "src", "Game"), "*.cs", SearchOption.AllDirectories))
        {
            string source = File.ReadAllText(cs);
            Assert.DoesNotContain("SetValue(", source, StringComparison.Ordinal);
            Assert.DoesNotContain("using Jint", source, StringComparison.Ordinal);
        }
    }
}
