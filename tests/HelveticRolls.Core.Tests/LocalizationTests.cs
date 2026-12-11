using HelveticRolls.Core.Data;
using HelveticRolls.Core.Localization;
using HelveticRolls.Core.Mods;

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
    [InlineData("<dmg>1<heal>2</heal>3</dmg>", "[b]1[i]2[/i]3[/b]")]
    [InlineData("<dmg>[b]<heal>x", "[b][lb]b[rb][i]x[/i][/b]")]
    [InlineData("<dmg>x</heal>y</dmg>", "[b]x</heal>y[/b]")]
    [InlineData("<unknown>z</unknown> [x]", "<unknown>z</unknown> [lb]x[rb]")]
    [InlineData("</dmg> << []", "</dmg> << [lb][rb]")]
    public void StylesHandleNestingMalformedTagsAndLiteralBrackets(string input, string output)
    {
        var data = TestPacks.Load(
            ("base/richtext/styles.json", """[{"id":"dmg","open":"[b]","close":"[/b]"}]"""),
            ("mods/fonts/mod.json", """{"id":"fonts"}"""),
            ("mods/fonts/richtext/extra.json", """{"id":"heal","open":"[i]","close":"[/i]"}"""));
        Assert.Equal(output, data.RichText.FormatToBbCode(input));
    }

    [Fact]
    public void ShippedUtf8DataLoadsThroughThePhysicalProviderAndFormatsACombatMessage()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "data");
        var data = new ModLoader(new PhysicalFileProvider()).Load(Path.Combine(directory, "base"), Path.Combine(directory, "mods"));
        Assert.Empty(data.Database.ValidateReferences());
        string[] ids = ["max_hp", "hp", "strength", "accuracy", "evasion", "attack_min", "attack_max", "defense_min",
            "defense_max", "move_speed", "attack_speed", "view_distance", "max_hunger", "hunger", "exp", "level"];
        foreach (var id in ids) Assert.True(data.Database.Stats.TryGet("base:" + id, out _));
        foreach (var id in new[] { "dmg", "heal", "item", "warn", "mob", "info" })
            Assert.True(data.Styles.TryGet(id, out _));

        var args = new { attacker = "战士", target = "下水道老鼠", damage = 5 };
        Assert.Equal("战士击中[color=#FF9999]下水道老鼠[/color]，造成[color=#FF5555][b]5[/b][/color]点伤害。",
            data.RichText.FormatToBbCode(data.Localization.T("combat.hit", args)));
        Assert.Equal("生命", data.Localization.T(data.Database.Stats["base:hp"].NameKey));
        data.Localization.SetLocale("en_US");
        Assert.Equal("Health", data.Localization.T(data.Database.Stats["base:hp"].NameKey));
        Assert.All(data.Database.Stats, stat => Assert.NotEqual(stat.NameKey, data.Localization.T(stat.NameKey)));
    }
}
