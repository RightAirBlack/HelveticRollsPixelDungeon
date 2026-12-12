using System.Text.Json;
using HelveticRolls.Core.Data;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Mods;
using static HelveticRolls.Core.Data.RichTextConstants;

namespace HelveticRolls.Core.Tests;

public class LocalizationTests
{
    [Fact]
    public void OverridesFlattenPerKeyAndFallbackWorksForPartialAndUnknownLocales()
    {
        var data = TestPacks.Load(
            ("base/i18n/zh_CN.json", """{"ui":{"start":"开始","back":"返回"},"hello":"你好，{name}"}"""),
            ("base/i18n/en_US.json", """{"ui":{"start":"Start","quit":"Quit"},"hello":"Hi, {name}"}"""),
            ("mods/a/mod.json", """{"id":"a"}"""),
            ("mods/a/i18n/zh_CN.json", """{"ui.start":"启程"}"""),
            ("mods/b/mod.json", """{"id":"b","dependencies":["a"]}"""),
            ("mods/b/i18n/zh_CN.json", """[{"ui":{"start":"进入"}},{"ui.save":"存档"}]"""));
        ILocalizationService loc = data.Localization;
        List<string> changes = [];
        loc.LanguageChanged += changes.Add;
        Assert.Equal("进入", loc.T("ui.start"));
        Assert.Equal("返回", loc.T("ui.back"));
        Assert.Equal("存档", loc.T("ui.save"));
        Assert.Equal("Quit", loc.T("ui.quit"));
        Assert.Equal("你好，战士", loc.T("hello", new { name = "战士" }));
        loc.SetLocale("en_US");
        loc.SetLocale("en_US");
        Assert.Equal("Start", loc.T("ui.start"));
        Assert.Equal("Hi, {name}", loc.T("hello", new { other = true }));
        loc.SetLocale("fr_FR");
        Assert.Equal("Hi, Ada", loc.T("hello", new Dictionary<string, string> { ["name"] = "Ada" }));
        Assert.Equal("missing.{name}", loc.T("missing.{name}", new { name = "untouched" }));
        Assert.Equal(new[] { "en_US", "fr_FR" }, changes);
    }

    [Theory]
    [InlineData($"[{StyleDmg}]1[{StyleHeal}]2[/{StyleHeal}]3[/{StyleDmg}]",
        $"[{Bold}]1[{Italic}]2[/{Italic}]3[/{Bold}]")]
    [InlineData($@"[{StyleDmg}]\[{Bold}\][{StyleHeal}]x",
        $"[{Bold}]{BbLeftBracket}{Bold}{BbRightBracket}[{Italic}]x[/{Italic}][/{Bold}]")]
    [InlineData($"[{StyleDmg}]x[/{StyleHeal}]y[/{StyleDmg}]",
        $"[{Bold}]x{BbLeftBracket}/{StyleHeal}{BbRightBracket}y[/{Bold}]")]
    [InlineData(@"[unknown]z[/unknown] \[x\]",
        $"{BbLeftBracket}unknown{BbRightBracket}z{BbLeftBracket}/unknown{BbRightBracket} {BbLeftBracket}x{BbRightBracket}")]
    [InlineData($"[/{StyleDmg}] << []", $"{BbLeftBracket}/{StyleDmg}{BbRightBracket} << {BbLeftBracket}{BbRightBracket}")]
    public void StylesHandleNestingMalformedTagsAndLiteralBrackets(string input, string output)
    {
        var data = TestPacks.Load(
            ($"{DataCategories.BaseNamespace}/{DataCategories.RichText}/styles.json",
                $$"""[{"id":"{{StyleDmg}}","open":"[{{Bold}}]","close":"[/{{Bold}}]"}]"""),
            ($"{DataCategories.Mods}/fonts/mod.json", """{"id":"fonts"}"""),
            ($"{DataCategories.Mods}/fonts/{DataCategories.RichText}/extra.json",
                $$"""{"id":"{{StyleHeal}}","open":"[{{Italic}}]","close":"[/{{Italic}}]"}"""));
        Assert.Equal(output, data.RichText.FormatToBbCode(input));
    }

    [Fact]
    public void ShippedUtf8DataLoadsThroughThePhysicalProviderAndFormatsACombatMessage()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "data");
        var data = new ModLoader(new PhysicalFileProvider()).Load(Path.Combine(directory, DataCategories.BaseNamespace),
            Path.Combine(directory, DataCategories.Mods));
        Assert.Empty(data.Database.ValidateReferences());
        string[] ids = [BaseStatIds.MaxHp, BaseStatIds.Hp, BaseStatIds.Strength, BaseStatIds.Accuracy, BaseStatIds.Evasion,
            BaseStatIds.AttackMin, BaseStatIds.AttackMax, BaseStatIds.DefenseMin, BaseStatIds.DefenseMax, BaseStatIds.MoveSpeed,
            BaseStatIds.AttackSpeed, BaseStatIds.ViewDistance, BaseStatIds.MaxHunger, BaseStatIds.Hunger, BaseStatIds.Exp, BaseStatIds.Level];
        foreach (var id in ids) Assert.True(data.Database.Stats.TryGet(id, out _));
        foreach (var id in new[] { StyleDmg, StyleHeal, StyleItem, StyleWarn, StyleMob, StyleInfo })
            Assert.True(data.Styles.TryGet(id, out _));

        var args = new { attacker = "战士", target = "下水道老鼠", damage = 5 };
        Assert.Equal($"战士击中[{Color}=#FF9999]下水道老鼠[/{Color}]，造成[{Color}=#FF5555][{Bold}]5[/{Bold}][/{Color}]点伤害。",
            data.RichText.FormatToBbCode("$combat.hit", data.Localization, args));
        Assert.Equal("生命", data.Localization.T(data.Database.Stats[BaseStatIds.Hp].NameKey));
        data.Localization.SetLocale("en_US");
        Assert.Equal("Health", data.Localization.T(data.Database.Stats[BaseStatIds.Hp].NameKey));
        Assert.All(data.Database.Stats, stat => Assert.NotEqual(stat.NameKey, data.Localization.T(stat.NameKey)));
    }

    [Fact]
    public void FlatNestedAndHybridKeysResolveEquivalentlyAndSupportGetEntries()
    {
        const string json = """
            {
              "a.b.c": "flat",
              "nested": { "b": { "c": "nested_val" } },
              "hybrid_left.mid": { "leaf": "left_val" },
              "hybrid_right": { "mid.leaf": "right_val" },
              "empty": {}
            }
            """;
        var parsed = JsonLocalizationService.Parse(json);
        Assert.Equal(4, parsed.Count);
        Assert.Equal("flat", parsed["a.b.c"]);
        Assert.Equal("nested_val", parsed["nested.b.c"]);
        Assert.Equal("left_val", parsed["hybrid_left.mid.leaf"]);
        Assert.Equal("right_val", parsed["hybrid_right.mid.leaf"]);

        var service = new JsonLocalizationService("zh_CN");
        service.MergeJson("zh_CN", json);
        Assert.Equal("flat", service.T("a.b.c"));
        Assert.Equal("nested_val", service.T("nested.b.c"));
        Assert.Equal("left_val", service.T("hybrid_left.mid.leaf"));
        Assert.Equal("right_val", service.T("hybrid_right.mid.leaf"));
        Assert.Equal(parsed, service.GetEntries("zh_CN"));
        Assert.Empty(service.GetEntries("en_US"));
    }

    [Fact]
    public void CrossObjectOverridesWorkAcrossArraysAndMods()
    {
        var data = TestPacks.Load(
            ("base/i18n/zh_CN.json", """{"a":{"b":{"c":"base"}}}"""),
            ("mods/a/mod.json", """{"id":"a"}"""),
            ("mods/a/i18n/zh_CN.json", """{"a.b.c":"mod_a"}"""),
            ("mods/b/mod.json", """{"id":"b","dependencies":["a"]}"""),
            ("mods/b/i18n/zh_CN.json", """[{"a.b":{"c":"arr_1"}},{"a":{"b.c":"arr_2"}}]"""));

        Assert.Equal("arr_2", data.Localization.T("a.b.c"));

        var parsedArray = JsonLocalizationService.Parse("""[{"a.b.c":"1"},{"a":{"b":{"c":"2"}}}]""");
        Assert.Equal("2", parsedArray["a.b.c"]);
    }

    [Theory]
    [InlineData("""{"a.b.c":"1","a":{"b":{"c":"2"}}}""")]
    [InlineData("""{"a.b":{"c":"1"},"a":{"b.c":"2"}}""")]
    public void DuplicateKeyWithinSameObjectThrowsJsonException(string json)
    {
        Assert.Throws<JsonException>(() => JsonLocalizationService.Parse(json));
    }

    [Fact]
    public void DuplicateKeyWithinSameObjectThroughModLoaderThrowsInvalidDataException()
    {
        Assert.Throws<InvalidDataException>(() => TestPacks.Load(
            ("base/i18n/zh_CN.json", """{"a.b.c":"1","a":{"b":{"c":"2"}}}""")));
    }

    [Theory]
    [InlineData("""{"":"x"}""")]
    [InlineData("""{".a":"x"}""")]
    [InlineData("""{"a.":"x"}""")]
    [InlineData("""{"a..b":"x"}""")]
    [InlineData("""{"a. .b":"x"}""")]
    [InlineData("""{"a. b":"x"}""")]
    [InlineData("""{"a ":{"b":"x"}}""")]
    [InlineData("""{"a":{"":"x"}}""")]
    [InlineData("""{"a.b":123}""")]
    [InlineData("""{"a.b":true}""")]
    [InlineData("""{"a.b":null}""")]
    [InlineData("""{"a.b":["x"]}""")]
    public void InvalidKeysOrNonStringLeavesThrowJsonException(string json)
    {
        Assert.Throws<JsonException>(() => JsonLocalizationService.Parse(json));
    }

    [Fact]
    public void ParseAndMergeJsonSupportCommentsAndTrailingCommas()
    {
        const string json = """
            {
              // comment
              "a.b": {
                "c": "ok",
              },
            }
            """;
        var parsed = JsonLocalizationService.Parse(json);
        Assert.Equal("ok", parsed["a.b.c"]);

        var service = new JsonLocalizationService("zh_CN");
        service.MergeJson("zh_CN", json);
        Assert.Equal("ok", service.T("a.b.c"));
    }
}
