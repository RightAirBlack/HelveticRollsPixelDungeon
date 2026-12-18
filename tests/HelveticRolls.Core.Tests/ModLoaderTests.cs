using HelveticRolls.Core.Data;

namespace HelveticRolls.Core.Tests;

public class ModLoaderTests
{
    [Fact]
    public void ReadyPackagesSortByOrderThenOrdinalIdEvenWhenNewDependencyBecomesReady()
    {
        var data = TestPacks.Load(
            ("mods/third/mod.json", """{"id":"z","dependencies":["base"]}"""),
            ("mods/first/mod.json", """{"id":"a"}"""),
            ("mods/later/mod.json", """{"id":"child","load_order":-10,"dependencies":["a"]}"""),
            ("mods/early/mod.json", """{"id":"early","load_order":-5}"""),
            ("mods/off/mod.json", """{"id":"off","enabled":false,"dependencies":["missing"]}"""),
            ("mods/off/stats/invalid.json", "invalid"));
        Assert.Equal(new[] { "base", "early", "a", "child", "z" }, data.LoadedMods.Select(m => m.Id));
    }

    [Fact]
    public void MissingDisabledDependencyNamesItsDependent()
    {
        var error = Assert.Throws<InvalidDataException>(() => TestPacks.Load(
            ("mods/a/mod.json", """{"id":"a","dependencies":["library"]}"""),
            ("mods/lib/mod.json", """{"id":"library","enabled":false}""")));
        Assert.Contains("Mod a", error.Message);
        Assert.Contains("library", error.Message);
    }

    [Fact]
    public void CycleReportsTheClosedPathWithoutBlockedDescendants()
    {
        var error = Assert.Throws<InvalidDataException>(() => TestPacks.Load(
            ("mods/a/mod.json", """{"id":"a","dependencies":["b"]}"""),
            ("mods/b/mod.json", """{"id":"b","dependencies":["c"]}"""),
            ("mods/c/mod.json", """{"id":"c","dependencies":["b"]}""")));
        Assert.Contains("b -> c -> b", error.Message);
    }

    [Fact]
    public void PatchMergesNestedObjectsReplacesArraysAndTracksTheLastAuthor()
    {
        var data = TestPacks.Load(
            ("base/regions/zones.json", """
            [
              // Mod 作者可以保留注释与尾逗号。
              {"id":"base:cave","name_key":"old","bgm_id":"music","tags":["wet","dark"],
               "extra":{"terrain":{"grass":2,"water":3},"count":7}},
              {"id":"base:other","name_key":"other"},
            ]
            """),
            ("mods/world/mod.json", """{"id":"world"}"""),
            ("mods/world/regions/inner/a.json", """
            {"id":"base:cave","merge_mode":"patch","bgm_id":null,"tags":["cold"],"extra":{"terrain":{"water":8}}}
            """),
            ("mods/world/regions/inner/z.json", """
            {"id":"base:cave","merge_mode":"patch","extra":{"terrain":{"water":9}}}
            """),
            ("mods/world/regions/new.json", """{"id":"world:ice","merge_mode":"patch"}"""));
        var regions = data.Database.Regions;
        var cave = regions["base:cave"];
        Assert.Equal("old", cave.NameKey);
        Assert.Null(cave.BgmId);
        Assert.Equal(2, cave.Extra["terrain"].GetProperty("grass").GetInt32());
        Assert.Equal(9, cave.Extra["terrain"].GetProperty("water").GetInt32());
        Assert.Equal(7, cave.Extra["count"].GetInt32());
        Assert.Equal(cave, Assert.Single(regions.WithTag("cold")));
        Assert.Empty(regions.WithTag("wet"));
        Assert.Equal("world", regions.SourceModId(cave.Id));
        Assert.Equal("base", regions.SourceModId("base:other"));
        Assert.True(regions.TryGet("world:ice", out _));
        Assert.Equal(3, regions.Count);
    }

    [Theory]
    [InlineData("""{"id":"base:rat","components":{"base:experience_reward":{"amount":6}}}""")]
    [InlineData("""{"id":"base:rat","merge_mode":"replace","components":{"base:experience_reward":{"amount":6}}}""")]
    public void ReplaceDiscardsOmittedFields(string replacement)
    {
        var data = TestPacks.Load(
            ("base/mobs/rat.json", """{"id":"base:rat","tags":["organic"],"description":{"name_key":"rat"},"components":{"base:experience_reward":{"amount":1}}}"""),
            ("mods/x/mod.json", """{"id":"x"}"""), ("mods/x/mobs/rat.json", replacement));
        var rat = data.Database.Mobs["base:rat"];
        Assert.Equal(6, rat.Experience);
        Assert.Empty(rat.Tags);
        Assert.Empty(rat.NameKey);
    }

    [Theory]
    [InlineData("""{"id":"base:x","merge_mode":"unknown"}""")]
    [InlineData("""{"id":"short"}""")]
    [InlineData("""{"id":"base:x","tags":null}""")]
    [InlineData("""{"id":"base:x","components":[null]}""")]
    [InlineData("""{"id":"base:x","components":{"missing_namespace":{}}}""")]
    [InlineData("[123]")]
    [InlineData("{broken")]
    public void InvalidContentIdentifiesItsFile(string json)
    {
        var error = Assert.Throws<InvalidDataException>(() => TestPacks.Load(("base/items/bad.json", json)));
        Assert.Contains("base/items/bad.json", error.Message);
    }
}
